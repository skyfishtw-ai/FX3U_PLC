using System.IO.Ports;

namespace Fx3uPlcMonitor.Communication;

/// <summary>
/// 三菱 PLC FX3U 獨立序列埠通訊類別（9600 bps, 7 Data Bits, Even Parity, 1 Stop Bit）。
/// </summary>
public sealed class Fx3uSerialClient : IFx3uPlcClient
{
    public const int DefaultBaudRate = 9600;
    public const int DefaultDataBits = 7;
    public const Parity DefaultParity = Parity.Even;
    public const StopBits DefaultStopBits = StopBits.One;

    private readonly object _syncRoot = new();
    private SerialPort? _serialPort;
    private bool _disposed;

    public int ReadTimeoutMs { get; set; } = 1000;
    public int WriteTimeoutMs { get; set; } = 1000;
    public bool VerifyResponseChecksum { get; set; } = true;

    public bool IsConnected
    {
        get
        {
            lock (_syncRoot)
            {
                return _serialPort is { IsOpen: true };
            }
        }
    }

    public string PortName
    {
        get
        {
            lock (_syncRoot)
            {
                return _serialPort?.PortName ?? string.Empty;
            }
        }
    }

    public event Action<string, byte[]>? FrameTransmitted;
    public event Action<string, byte[]>? FrameReceived;

    /// <summary>
    /// 取得本機目前可用的序列埠名稱清單。
    /// </summary>
    public static string[] GetAvailablePorts()
    {
        return SerialPort.GetPortNames()
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>
    /// 開啟並連接指定的序列埠（固定使用 9600, 7, Even, 1）。
    /// </summary>
    public void Connect(string portName)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (string.IsNullOrWhiteSpace(portName))
        {
            throw new ArgumentException("請指定有效的序列埠名稱（例如 COM3）。", nameof(portName));
        }

        lock (_syncRoot)
        {
            ClosePortInternal();

            var port = new SerialPort(portName.Trim(), DefaultBaudRate, DefaultParity, DefaultDataBits, DefaultStopBits)
            {
                ReadTimeout = ReadTimeoutMs,
                WriteTimeout = WriteTimeoutMs,
                Handshake = Handshake.None,
                DtrEnable = true,
                RtsEnable = true
            };

            port.Open();
            port.DiscardInBuffer();
            port.DiscardOutBuffer();
            _serialPort = port;
        }
    }

    /// <summary>
    /// 中斷序列埠連線。
    /// </summary>
    public void Disconnect()
    {
        lock (_syncRoot)
        {
            ClosePortInternal();
        }
    }

    /// <summary>
    /// 讀取 Y0~Y7 與 Y10~Y17 目前 ON/OFF 狀態（回傳長度 16 之陣列）。
    /// </summary>
    public bool[] ReadY0ToY17()
    {
        byte[] command = Fx3uProtocol.BuildReadY0ToY17Command();
        byte[] response = ExchangeReadFrame("讀取 Y0~Y17", command);
        return Fx3uProtocol.ParseBitStatesResponse(response, VerifyResponseChecksum);
    }

    /// <summary>
    /// 讀取 X0~X7 與 X10~X17 目前 ON/OFF 狀態（回傳長度 16 之陣列）。
    /// </summary>
    public bool[] ReadX0ToX17()
    {
        byte[] command = Fx3uProtocol.BuildReadX0ToX17Command();
        byte[] response = ExchangeReadFrame("讀取 X0~X17", command);
        return Fx3uProtocol.ParseBitStatesResponse(response, VerifyResponseChecksum);
    }

    /// <summary>
    /// 強制設定指定 Y 接點為 ON 或 OFF（pointIndex: 0~7 對應 Y0~Y7，8~15 對應 Y10~Y17）。
    /// </summary>
    public void ForceY(int pointIndex, bool turnOn)
    {
        string pointName = Fx3uProtocol.GetPointName("Y", pointIndex);
        string actionName = $"強制 {pointName} {(turnOn ? "ON" : "OFF")}";
        byte[] command = Fx3uProtocol.BuildForceYCommand(pointIndex, turnOn);

        byte ackByte = ExchangeForceCommand(actionName, command);
        if (ackByte == Fx3uProtocol.Nak)
        {
            throw new IOException($"PLC 拒絕指令（NAK 0x15）：{actionName}");
        }

        if (ackByte != Fx3uProtocol.Ack)
        {
            throw new InvalidDataException($"PLC 回傳非預期回應碼 0x{ackByte:X2}（預期 ACK 0x06）：{actionName}");
        }
    }

    /// <summary>
    /// 依據目前讀取到的 Y 狀態進行反向切換：目前 OFF 則送 ON，目前 ON 則送 OFF。
    /// </summary>
    public bool ToggleY(int pointIndex, bool currentReadState)
    {
        bool targetState = !currentReadState;
        ForceY(pointIndex, targetState);
        return targetState;
    }

    private byte[] ExchangeReadFrame(string operationName, byte[] command)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        byte[] response = new byte[Fx3uProtocol.ReadResponseLength];

        lock (_syncRoot)
        {
            SerialPort port = EnsureConnectedPort();
            port.DiscardInBuffer();
            port.Write(command, 0, command.Length);

            int totalRead = ReadExactBytes(port, response, Fx3uProtocol.ReadResponseLength);
            if (totalRead < Fx3uProtocol.ReadResponseLength)
            {
                throw new TimeoutException($"等待 PLC 回傳超時（已收到 {totalRead}/{Fx3uProtocol.ReadResponseLength} bytes）。");
            }
        }

        FrameTransmitted?.Invoke(operationName, command);
        FrameReceived?.Invoke(operationName, response);
        return response;
    }

    private byte ExchangeForceCommand(string operationName, byte[] command)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        byte[] buffer = new byte[1];

        lock (_syncRoot)
        {
            SerialPort port = EnsureConnectedPort();
            port.DiscardInBuffer();
            port.Write(command, 0, command.Length);

            int read = ReadExactBytes(port, buffer, 1);
            if (read == 0)
            {
                throw new TimeoutException($"等待 PLC 確認回應（ACK/NAK）超時：{operationName}");
            }
        }

        FrameTransmitted?.Invoke(operationName, command);
        FrameReceived?.Invoke(operationName, buffer);
        return buffer[0];
    }

    private static int ReadExactBytes(SerialPort port, byte[] buffer, int expectedCount)
    {
        int offset = 0;
        while (offset < expectedCount)
        {
            int bytesRead = port.Read(buffer, offset, expectedCount - offset);
            if (bytesRead <= 0)
            {
                break;
            }

            offset += bytesRead;
        }

        return offset;
    }

    private SerialPort EnsureConnectedPort()
    {
        if (_serialPort is not { IsOpen: true })
        {
            throw new InvalidOperationException("尚未連接 PLC 序列埠，請先執行 Connect()。");
        }

        return _serialPort;
    }

    private void ClosePortInternal()
    {
        if (_serialPort is null)
        {
            return;
        }

        try
        {
            if (_serialPort.IsOpen)
            {
                _serialPort.Close();
            }
        }
        finally
        {
            _serialPort.Dispose();
            _serialPort = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        lock (_syncRoot)
        {
            ClosePortInternal();
            _disposed = true;
        }
    }
}
