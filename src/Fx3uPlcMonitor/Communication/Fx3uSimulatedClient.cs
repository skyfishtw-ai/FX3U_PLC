using System.Globalization;
using System.Text;

namespace Fx3uPlcMonitor.Communication;

/// <summary>
/// 離線測試用模擬 PLC 客戶端，依真實 FX3U 封包格式回傳 Y/X 狀態並處理 Force Y 指令。
/// </summary>
public sealed class Fx3uSimulatedClient : IFx3uPlcClient
{
    private readonly object _syncRoot = new();
    private readonly bool[] _yStates = new bool[Fx3uProtocol.PointCount];
    private readonly bool[] _xStates = new bool[Fx3uProtocol.PointCount];

    public bool IsConnected { get; private set; }
    public string PortName => IsConnected ? "SIM (離線模擬)" : string.Empty;

    public event Action<string, byte[]>? FrameTransmitted;
    public event Action<string, byte[]>? FrameReceived;

    public void Connect(string portName)
    {
        lock (_syncRoot)
        {
            // 預設模擬部分 X 輸入訊號（例如 X0、X2、X4、X6、X12、X17 ON），方便離線展示
            Array.Clear(_xStates);
            _xStates[0] = true;
            _xStates[2] = true;
            _xStates[4] = true;
            _xStates[6] = true;
            _xStates[10] = true; // X12
            _xStates[15] = true; // X17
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
