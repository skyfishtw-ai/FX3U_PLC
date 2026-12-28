using System.IO.Ports;
using System.Net.Sockets;
using System.Text;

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
    private readonly object _epsonLock = new();
    private SerialPort? _serialPort;
    private TcpClient? _epsonTcpClient;
    private StreamWriter? _epsonWriter;
    private bool _disposed;

    public int ReadTimeoutMs { get; set; } = 1000;
    public int WriteTimeoutMs { get; set; } = 1000;
    public bool VerifyResponseChecksum { get; set; } = true;

    /// <summary>是否在連接 FX3U 序列埠時同步啟動 Epson 手臂連線控制。</summary>
    public bool EnableEpsonRobotLink { get; set; } = true;
    public string EpsonHost { get; set; } = "127.0.0.1";
    public int EpsonCommandPort { get; set; } = 18401;

    public bool IsEpsonConnected
    {
        get
        {
            lock (_epsonLock)
            {
                return _epsonTcpClient is { Connected: true };
            }
        }
    }

    public event Action<string>? EpsonLogMessage;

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

        if (EnableEpsonRobotLink)
        {
            ConnectEpsonRobot();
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

        DisconnectEpsonRobot();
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

        DisconnectEpsonRobot();
    }

    /// <summary>
    /// 連線至 Epson RC+ 7.0 手臂控制器／模擬器指令埠（作為進料連動控制）。
    /// </summary>
    public bool ConnectEpsonRobot(string? host = null, int? port = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        string targetHost = string.IsNullOrWhiteSpace(host) ? EpsonHost : host.Trim();
        int targetPort = port ?? EpsonCommandPort;

        lock (_epsonLock)
        {
            DisconnectEpsonRobotInternal();
            try
            {
                var client = new TcpClient();
                IAsyncResult ar = client.BeginConnect(targetHost, targetPort, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(TimeSpan.FromMilliseconds(800)))
                {
                    client.Close();
                    EpsonLogMessage?.Invoke($"[Fx3uSerialClient -> Epson] 待機中：尚未偵測到 Epson 主動監聽 ({targetHost}:{targetPort})，將透過 Bridge (18400) 雙向連動。");
                    return false;
                }

                client.EndConnect(ar);
                _epsonTcpClient = client;
                _epsonWriter = new StreamWriter(client.GetStream(), new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
                _epsonWriter.WriteLine("START_FEED");
                EpsonLogMessage?.Invoke($"[Fx3uSerialClient -> Epson] 已連線至 Epson 手臂 ({targetHost}:{targetPort}) 並送出進料啟動指令。");
                return true;
            }
            catch (Exception ex)
            {
                EpsonLogMessage?.Invoke($"[Fx3uSerialClient -> Epson] 無法直連 {targetHost}:{targetPort} ({ex.Message})，改由 Bridge (18400) 連動。");
                return false;
            }
        }
    }

    /// <summary>
    /// 中斷 Epson 手臂 TCP 連線。
    /// </summary>
    public void DisconnectEpsonRobot()
    {
        lock (_epsonLock)
        {
            DisconnectEpsonRobotInternal();
        }
    }

    /// <summary>
    /// 送出進料指令給 Epson 手臂（AUTO / RED / SILVER / BLUE）。
    /// </summary>
    public bool RequestEpsonFeed(string workpieceType = "AUTO")
    {
        lock (_epsonLock)
        {
            if (_epsonTcpClient is not { Connected: true } || _epsonWriter is null)
            {
                return false;
            }

            try
            {
                string cmd = string.Equals(workpieceType, "AUTO", StringComparison.OrdinalIgnoreCase)
                    ? "START_FEED"
                    : $"FEED:{workpieceType.Trim().ToUpperInvariant()}";
                _epsonWriter.WriteLine(cmd);
                EpsonLogMessage?.Invoke($"[Fx3uSerialClient -> Epson] 送出進料指令：{cmd}");
                return true;
            }
            catch (Exception ex)
            {
                EpsonLogMessage?.Invoke($"[Fx3uSerialClient -> Epson] 送出進料指令失敗：{ex.Message}");
                DisconnectEpsonRobotInternal();
                return false;
            }
        }
    }

    private void DisconnectEpsonRobotInternal()
    {
        try { _epsonWriter?.Dispose(); } catch { }
        try { _epsonTcpClient?.Close(); } catch { }
        _epsonWriter = null;
        _epsonTcpClient = null;
    }
}
