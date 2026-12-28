using System.Globalization;
using System.Text;
using Fx3uPlcMonitor.Station5;

namespace Fx3uPlcMonitor.Communication;

/// <summary>
/// 機電整合丙級第二題（E5）專屬離線模擬 PLC 客戶端，支援三種測試工件投入、
/// 面板開關（COS1/COS2_L/COS2_R/ST_RST/EMS）與氣壓缸/夾爪/整列盤格位極限動態回饋。
/// </summary>
public sealed class MockFx3uClient : IFx3uPlcClient
{
    private readonly object _syncRoot = new();
    private readonly bool[] _yStates = new bool[Fx3uProtocol.PointCount];
    private readonly bool[] _xStates = new bool[Fx3uProtocol.PointCount];

    private int _trayPosition; // 0 = p0 (格位0), 1 = p1 (格位1/2), 2 = p2 (格位3)
    private int _traySubTick;

    public bool IsConnected { get; private set; }
    public string PortName => IsConnected ? "MOCK (第二題模擬 PLC)" : string.Empty;

    /// <summary>
    /// 整列盤每移動一個格位所需的物理步進次數（預設 1，互動模式可設 4 呈現平滑移動）。
    /// </summary>
    public int TicksPerTraySlot { get; set; } = 1;

    /// <summary>
    /// 是否於每次讀取 X0~X17 時自動依 Y 輸出更新氣壓缸與整列盤極限回饋。
    /// </summary>
    public bool EnablePhysics { get; set; } = true;

    /// <summary>
    /// 當夾爪夾持並於進料端上升時（b1 + c0 + 夾持閉合），是否自動清除進料感測器 s0/s1/s2。
    /// </summary>
    public bool AutoClearWorkpieceOnPick { get; set; } = true;

    /// <summary>
    /// 雙線圈夾爪目前機械狀態（true = 夾持閉合，false = 打開；急停斷電時維持原狀態）。
    /// </summary>
    public bool IsGripperClosed { get; private set; }

    /// <summary>
    /// 整列盤目前位置索引：0=p0(格位0), 1=p1(格位2), 2=p2(格位3)。
    /// </summary>
    public int TrayPositionIndex
    {
        get
        {
            lock (_syncRoot)
            {
                return _trayPosition;
            }
        }
    }

    public Q2TargetSlot CurrentTraySlot => TrayPositionIndex switch
    {
        0 => Q2TargetSlot.Slot0_P0,
        1 => Q2TargetSlot.Slot2_P1,
        _ => Q2TargetSlot.Slot3_P2
    };

    public event Action<string, byte[]>? FrameTransmitted;
    public event Action<string, byte[]>? FrameReceived;

    public void Connect(string portName)
    {
        lock (_syncRoot)
        {
            Array.Clear(_yStates);
            Array.Clear(_xStates);

            // 初始化於機械原點 (a0, b0, c0, p0)，COS1=工作模式，EMS(NC)=正常ON
            _xStates[MechatronicsQ2Map.X0_a0] = true;
            _xStates[MechatronicsQ2Map.X2_b0] = true;
            _xStates[MechatronicsQ2Map.X4_c0] = true;
            _xStates[MechatronicsQ2Map.X5_p0] = true;
            _xStates[MechatronicsQ2Map.X13_COS1] = true;
            _xStates[MechatronicsQ2Map.X17_EMS] = true;

            _trayPosition = 0;
            _traySubTick = 0;
            IsGripperClosed = false;
            IsConnected = true;
        }
    }

    public void Disconnect()
    {
        lock (_syncRoot)
        {
            IsConnected = false;
        }
    }

    public bool[] ReadY0ToY17()
    {
        byte[] command = Fx3uProtocol.BuildReadY0ToY17Command();
        byte[] response;

        lock (_syncRoot)
        {
            EnsureConnected();
            response = EncodeStateResponse(_yStates);
        }

        FrameTransmitted?.Invoke("讀取 Y0~Y17", command);
        FrameReceived?.Invoke("讀取 Y0~Y17", response);
        return Fx3uProtocol.ParseBitStatesResponse(response, verifyChecksum: true);
    }

    public bool[] ReadX0ToX17()
    {
        byte[] command = Fx3uProtocol.BuildReadX0ToX17Command();
        byte[] response;

        lock (_syncRoot)
        {
            EnsureConnected();
            if (EnablePhysics)
            {
                StepPhysicsLocked();
            }

            response = EncodeStateResponse(_xStates);
        }

        FrameTransmitted?.Invoke("讀取 X0~X17", command);
        FrameReceived?.Invoke("讀取 X0~X17", response);
        return Fx3uProtocol.ParseBitStatesResponse(response, verifyChecksum: true);
    }

    public void ForceY(int pointIndex, bool turnOn)
    {
        string pointName = Fx3uProtocol.GetPointName("Y", pointIndex);
        string actionName = $"強制 {pointName} {(turnOn ? "ON" : "OFF")}";
        byte[] command = Fx3uProtocol.BuildForceYCommand(pointIndex, turnOn);
        byte[] ack = [Fx3uProtocol.Ack];

        lock (_syncRoot)
        {
            EnsureConnected();
            _yStates[pointIndex] = turnOn;

            // 即時更新雙線圈夾爪機械狀態；兩線圈皆 OFF 時保持原狀態
            if (_yStates[MechatronicsQ2Map.Y10_DPlus] && !_yStates[MechatronicsQ2Map.Y11_DMinus])
            {
                IsGripperClosed = true;
            }
            else if (_yStates[MechatronicsQ2Map.Y11_DMinus] && !_yStates[MechatronicsQ2Map.Y10_DPlus])
            {
                IsGripperClosed = false;
            }
        }

        FrameTransmitted?.Invoke(actionName, command);
        FrameReceived?.Invoke(actionName, ack);
    }

    public bool ToggleY(int pointIndex, bool currentReadState)
    {
        bool targetState = !currentReadState;
        ForceY(pointIndex, targetState);
        return targetState;
    }

    /// <summary>
    /// 投入三種測試工件之一（或清除進料）。
    /// </summary>
    public void InsertTestWorkpiece(Q2WorkpieceType workpieceType)
    {
        switch (workpieceType)
        {
            case Q2WorkpieceType.RoundAluminum:
                SetSimulatedWorkpiece(s0: true, s1: true, s2: false);
                break;
            case Q2WorkpieceType.SquarePlastic:
                SetSimulatedWorkpiece(s0: true, s1: true, s2: true);
                break;
            case Q2WorkpieceType.SquareAluminum:
                SetSimulatedWorkpiece(s0: true, s1: false, s2: true);
                break;
            default:
                SetSimulatedWorkpiece(s0: false, s1: false, s2: false);
                break;
        }
    }

    public void ClearWorkpiece() => SetSimulatedWorkpiece(false, false, false);

    public void SetSimulatedWorkpiece(bool s0, bool s1, bool s2)
    {
        lock (_syncRoot)
        {
            _xStates[MechatronicsQ2Map.X10_s0] = s0;
            _xStates[MechatronicsQ2Map.X11_s1] = s1;
            _xStates[MechatronicsQ2Map.X12_s2] = s2;
        }
    }

    public void SetSimulatedInputX(int pointIndex, bool isOn)
    {
        if (pointIndex is < 0 or >= Fx3uProtocol.PointCount)
        {
            throw new ArgumentOutOfRangeException(nameof(pointIndex));
        }

        lock (_syncRoot)
        {
            _xStates[pointIndex] = isOn;
        }
    }

    public void SetPanelSwitches(
        bool cos1WorkMode,
        bool cos2LeftSpecial,
        bool cos2RightContinuous,
        bool startResetPressed,
        bool emsNormal)
    {
        lock (_syncRoot)
        {
            _xStates[MechatronicsQ2Map.X13_COS1] = cos1WorkMode;
            _xStates[MechatronicsQ2Map.X14_COS2_L] = cos2LeftSpecial;
            _xStates[MechatronicsQ2Map.X15_COS2_R] = cos2RightContinuous;
            _xStates[MechatronicsQ2Map.X16_ST_RST] = startResetPressed;
            _xStates[MechatronicsQ2Map.X17_EMS] = emsNormal;
        }
    }

    public void SetCos1WorkMode(bool workMode) => SetSimulatedInputX(MechatronicsQ2Map.X13_COS1, workMode);

    public void SetCos2Mode(Q2CycleMode mode)
    {
        lock (_syncRoot)
        {
            _xStates[MechatronicsQ2Map.X14_COS2_L] = mode == Q2CycleMode.SpecialSwap;
            _xStates[MechatronicsQ2Map.X15_COS2_R] = mode == Q2CycleMode.ContinuousCycle;
        }
    }

    public void SetStartResetButton(bool pressed) => SetSimulatedInputX(MechatronicsQ2Map.X16_ST_RST, pressed);

    public void SetEmsNormal(bool emsNormal) => SetSimulatedInputX(MechatronicsQ2Map.X17_EMS, emsNormal);

    /// <summary>
    /// 手動推進一步模擬機構物理回饋（通常於 ReadX0ToX17 自動執行）。
    /// </summary>
    public void StepPhysics()
    {
        lock (_syncRoot)
        {
            StepPhysicsLocked();
        }
    }

    private void StepPhysicsLocked()
    {
        bool emsNormal = _xStates[MechatronicsQ2Map.X17_EMS];
        bool prevC1 = _xStates[MechatronicsQ2Map.X3_c1];

        // 1. 頂料缸 A (單線圈 Y0=下降；斷電或 EMS 即回上端 a0)
        bool aDown = emsNormal && _yStates[MechatronicsQ2Map.Y0_A];
        _xStates[MechatronicsQ2Map.X0_a0] = !aDown;

        // 2. 垂直缸 C (單線圈 Y3=下降；斷電或 EMS 即回上端 c0)
        bool cDown = emsNormal && _yStates[MechatronicsQ2Map.Y3_C];
        _xStates[MechatronicsQ2Map.X3_c1] = cDown;
        _xStates[MechatronicsQ2Map.X4_c0] = !cDown;

        // 3. 水平缸 B (雙線圈 Y1=B+, Y2=B-；EMS 切斷動力保持當前位置)
        if (emsNormal)
        {
            if (_yStates[MechatronicsQ2Map.Y1_BPlus] && !_yStates[MechatronicsQ2Map.Y2_BMinus])
            {
                _xStates[MechatronicsQ2Map.X2_b0] = false;
                _xStates[MechatronicsQ2Map.X1_b1] = true;
            }
            else if (_yStates[MechatronicsQ2Map.Y2_BMinus] && !_yStates[MechatronicsQ2Map.Y1_BPlus])
            {
                _xStates[MechatronicsQ2Map.X1_b1] = false;
                _xStates[MechatronicsQ2Map.X2_b0] = true;
            }
        }

        // 4. 夾爪 D (雙線圈 Y10=D+, Y11=D-；兩者皆 OFF 或 EMS 時維持原夾持狀態不掉落)
        if (emsNormal)
        {
            if (_yStates[MechatronicsQ2Map.Y10_DPlus] && !_yStates[MechatronicsQ2Map.Y11_DMinus])
            {
                IsGripperClosed = true;
            }
            else if (_yStates[MechatronicsQ2Map.Y11_DMinus] && !_yStates[MechatronicsQ2Map.Y10_DPlus])
            {
                IsGripperClosed = false;
            }
        }

        // 5. 若於進料端夾持後將垂直缸升起至 c0，清除進料感測器模擬工件已被取離
        if (AutoClearWorkpieceOnPick
            && prevC1
            && !_xStates[MechatronicsQ2Map.X3_c1]
            && _xStates[MechatronicsQ2Map.X4_c0]
            && _xStates[MechatronicsQ2Map.X1_b1]
            && IsGripperClosed)
        {
            _xStates[MechatronicsQ2Map.X10_s0] = false;
            _xStates[MechatronicsQ2Map.X11_s1] = false;
            _xStates[MechatronicsQ2Map.X12_s2] = false;
        }

        // 6. 整列盤馬達 R1 (Y5 前進) / R2 (Y6 後退)；EMS 觸發時馬達立即停止
        int ticksPerSlot = Math.Max(1, TicksPerTraySlot);
        int maxTick = ticksPerSlot * 2;
        if (emsNormal)
        {
            if (_yStates[MechatronicsQ2Map.Y5_R1] && !_yStates[MechatronicsQ2Map.Y6_R2])
            {
                if (_traySubTick < maxTick)
                {
                    _traySubTick++;
                }
            }
            else if (_yStates[MechatronicsQ2Map.Y6_R2] && !_yStates[MechatronicsQ2Map.Y5_R1])
            {
                if (_traySubTick > 0)
                {
                    _traySubTick--;
                }
            }
        }

        _trayPosition = _traySubTick / ticksPerSlot;
        bool atExactSlot = (_traySubTick % ticksPerSlot) == 0;
        _xStates[MechatronicsQ2Map.X5_p0] = atExactSlot && _trayPosition == 0;
        _xStates[MechatronicsQ2Map.X6_p1] = atExactSlot && _trayPosition == 1;
        _xStates[MechatronicsQ2Map.X7_p2] = atExactSlot && _trayPosition == 2;
    }

    private void EnsureConnected()
    {
        if (!IsConnected)
        {
            throw new InvalidOperationException("模擬 PLC 尚未連線。");
        }
    }

    private static byte[] EncodeStateResponse(bool[] states)
    {
        int n0 = PackNibble(states, 4);
        int n1 = PackNibble(states, 0);
        int n2 = PackNibble(states, 12);
        int n3 = PackNibble(states, 8);

        string ascii = string.Create(4, (n0, n1, n2, n3), static (span, v) =>
        {
            span[0] = ToHexChar(v.n0);
            span[1] = ToHexChar(v.n1);
            span[2] = ToHexChar(v.n2);
            span[3] = ToHexChar(v.n3);
        });

        return Fx3uProtocol.BuildFrame(Encoding.ASCII.GetBytes(ascii));
    }

    private static int PackNibble(bool[] states, int offset)
    {
        int value = 0;
        for (int bit = 0; bit < 4; bit++)
        {
            if (states[offset + bit])
            {
                value |= 1 << bit;
            }
        }

        return value;
    }

    private static char ToHexChar(int nibble) =>
        nibble.ToString("X1", CultureInfo.InvariantCulture)[0];

    public void Dispose()
    {
        Disconnect();
    }
}
