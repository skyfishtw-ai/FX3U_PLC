using System.Globalization;
using System.Text;
using Fx3uPlcMonitor.Station5;

namespace Fx3uPlcMonitor.Communication;

/// <summary>
/// 離線測試用模擬 PLC 客戶端，依真實 FX3U 封包格式回傳 Y/X 狀態，並模擬第五題機台氣壓缸與整列盤極限回饋。
/// </summary>
public sealed class Fx3uSimulatedClient : IFx3uPlcClient
{
    private readonly object _syncRoot = new();
    private readonly bool[] _yStates = new bool[Fx3uProtocol.PointCount];
    private readonly bool[] _xStates = new bool[Fx3uProtocol.PointCount];

    private int _trayPosition; // 0 = p0 (格位0), 1 = p1 (格位1/2), 2 = p2 (格位3)

    public bool IsConnected { get; private set; }
    public string PortName => IsConnected ? "SIM (離線模擬)" : string.Empty;

    public bool EnableStation5Physics { get; set; } = true;

    public event Action<string, byte[]>? FrameTransmitted;
    public event Action<string, byte[]>? FrameReceived;

    public void Connect(string portName)
    {
        lock (_syncRoot)
        {
            Array.Clear(_yStates);
            Array.Clear(_xStates);

            // 預設為機台原點狀態 + EMS(NC) 正常 + COS1 工作模式
            _xStates[Station5Io.X0_TopCylUp] = true;      // a0
            _xStates[Station5Io.X2_HorizCylBack] = true;  // b0
            _xStates[Station5Io.X4_VertCylUp] = true;     // c0
            _xStates[Station5Io.X5_Slot0] = true;         // p0
            _xStates[Station5Io.X13_Cos1WorkMode] = true; // 工作模式
            _xStates[Station5Io.X17_EmsNc] = true;        // EMS NC 正常
            _trayPosition = 0;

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
            if (EnableStation5Physics)
            {
                StepMachinePhysicsLocked();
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

    public void SetSimulatedWorkpiece(bool s0, bool s1, bool s2)
    {
        lock (_syncRoot)
        {
            _xStates[Station5Io.X10_Sensor0] = s0;
            _xStates[Station5Io.X11_Sensor1] = s1;
            _xStates[Station5Io.X12_Sensor2] = s2;
        }
    }

    public void SetSimulatedPanelSwitches(bool cos1WorkMode, bool cos2Special, bool cos2Continuous, bool emsNormal)
    {
        lock (_syncRoot)
        {
            _xStates[Station5Io.X13_Cos1WorkMode] = cos1WorkMode;
            _xStates[Station5Io.X14_Cos2Special] = cos2Special;
            _xStates[Station5Io.X15_Cos2Continuous] = cos2Continuous;
            _xStates[Station5Io.X17_EmsNc] = emsNormal;
        }
    }

    private void StepMachinePhysicsLocked()
    {
        // 頂料缸 A (Y0=下降, Y4=若雙線圈則為上升; 單線圈放開即回上端 a0)
        bool aDown = _yStates[Station5Io.Y0_TopCylDown];
        _xStates[Station5Io.X0_TopCylUp] = !aDown;

        // 水平缸 B (Y1=B+, Y2=B-)
        if (_yStates[Station5Io.Y1_HorizCylForward] && !_yStates[Station5Io.Y2_HorizCylBackward])
        {
            _xStates[Station5Io.X2_HorizCylBack] = false;
            _xStates[Station5Io.X1_HorizCylFront] = true;
        }
        else if (_yStates[Station5Io.Y2_HorizCylBackward] && !_yStates[Station5Io.Y1_HorizCylForward])
        {
            _xStates[Station5Io.X1_HorizCylFront] = false;
            _xStates[Station5Io.X2_HorizCylBack] = true;
        }

        // 垂直缸 C (Y3=下降; 單線圈放開即回上端 c0)
        if (_yStates[Station5Io.Y3_VertCylDown])
        {
            _xStates[Station5Io.X4_VertCylUp] = false;
            _xStates[Station5Io.X3_VertCylDown] = true;
        }
        else
        {
            _xStates[Station5Io.X3_VertCylDown] = false;
            _xStates[Station5Io.X4_VertCylUp] = true;
        }

        // 整列盤馬達 R1(Y5 前進) / R2(Y6 後退)
        if (_yStates[Station5Io.Y5_TrayForward] && !_yStates[Station5Io.Y6_TrayBackward])
        {
            if (_trayPosition < 2)
            {
                _trayPosition++;
            }
        }
        else if (_yStates[Station5Io.Y6_TrayBackward] && !_yStates[Station5Io.Y5_TrayForward])
        {
            if (_trayPosition > 0)
            {
                _trayPosition--;
            }
        }

        _xStates[Station5Io.X5_Slot0] = _trayPosition == 0;
        _xStates[Station5Io.X6_Slot1Or2] = _trayPosition == 1;
        _xStates[Station5Io.X7_Slot3] = _trayPosition == 2;
    }

    private void EnsureConnected()
    {
        if (!IsConnected)
            throw new InvalidOperationException("模擬 PLC 尚未連線。");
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
