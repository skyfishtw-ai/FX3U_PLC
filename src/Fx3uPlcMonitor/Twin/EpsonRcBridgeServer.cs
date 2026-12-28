using System.Net;
using System.Net.Sockets;
using System.Text;
using Fx3uPlcMonitor.Station5;

namespace Fx3uPlcMonitor.Twin;

/// <summary>
/// Epson RC+ 7.0 TCP/IP 橋接伺服器（預設連接埠 18400）。
/// 接收 SPEL+ 傳來的 <c>FEED:RED</c>、<c>FEED:SILVER</c>、<c>FEED:BLUE</c> 指令，
/// 並通知 C# 數位孿生將工件投入入料倉並繼續分揀動作。
/// </summary>
public sealed class EpsonRcBridgeServer : IDisposable
{
    public const int DefaultPort = 18400;

    private readonly int _port;
    private readonly object _writerLock = new();
    private readonly object _logLock = new();
    private readonly string _logFilePath;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptTask;
    private Task? _dummyWatchTask;
    private StreamWriter? _activeWriter;
    private string _clientEndpoint = string.Empty;
    private volatile bool _dummyConnected;
    private long _dummySendOffset;
    private readonly string _dummyProjectDir;
    private volatile bool _disposed;

    public EpsonRcBridgeServer(int port = DefaultPort, string? logFilePath = null, string? dummyProjectDir = null)
    {
        _port = port;
        _logFilePath = logFilePath ?? Path.Combine(AppContext.BaseDirectory, "logs", "epson_bridge.log");
        _dummyProjectDir = dummyProjectDir ?? @"C:\EpsonRC70\Simulator\C4 Sample\Project";
    }

    public string LogFilePath => _logFilePath;

    public int Port { get; private set; }
    public bool IsRunning { get; private set; }
    public string ClientEndpoint
    {
        get
        {
            lock (_writerLock)
            {
                return _clientEndpoint;
            }
        }
    }
    public bool IsEpsonClientConnected
    {
        get
        {
            lock (_writerLock)
            {
                return _activeWriter is not null || _dummyConnected;
            }
        }
    }

    public event Func<Q2WorkpieceType, string, Task<bool>>? WorkpieceFed;
    public event Action<string>? LogMessage;
    public event Action<bool>? ConnectionChanged;

    /// <summary>
    /// 主動送出指令給已連線的 Epson RC+ 7.0 模擬器／控制器（例如 START_FEED、FEED:RED）。
    /// </summary>
    public async Task<bool> SendCommandToEpsonAsync(string command)
    {
        StreamWriter? writer;
        bool useDummy;
        lock (_writerLock)
        {
            writer = _activeWriter;
            useDummy = writer is null && _dummyConnected;
        }

        if (writer is not null)
        {
            try
            {
                await writer.WriteLineAsync(command).ConfigureAwait(false);
                EmitLog($"[TX -> Epson] {command}");
                return true;
            }
            catch (Exception ex)
            {
                EmitLog($"[TX 失敗] {command}: {ex.Message}");
                return false;
            }
        }

        if (useDummy)
        {
            return WriteDummyReadLine(command);
        }

        return false;
    }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsRunning) return;

        var listener = new TcpListener(IPAddress.Any, _port);
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _listener = listener;
        _cts = new CancellationTokenSource();
        IsRunning = true;
        _acceptTask = Task.Run(() => AcceptLoopAsync(listener, _cts.Token));
        if (Directory.Exists(_dummyProjectDir))
        {
            string sendFile = Path.Combine(_dummyProjectDir, "DummySend201.dat");
            if (File.Exists(sendFile))
            {
                _dummySendOffset = new FileInfo(sendFile).Length;
            }
            _dummyWatchTask = Task.Run(() => WatchDummyFilesLoopAsync(_cts.Token));
        }
        EmitLog($"TCP 伺服器已啟動，監聽 Port={Port}（Log 檔：{_logFilePath}）");
    }

    /// <summary>
    /// 停止 Epson 手臂連線伺服器。
    /// </summary>
    public void Stop()
    {
        if (!IsRunning) return;
        IsRunning = false;
        _dummyConnected = false;
        _cts?.Cancel();
        try { _listener?.Stop(); } catch { }
        lock (_writerLock)
        {
            try { _activeWriter?.Dispose(); } catch { }
            _activeWriter = null;
            _clientEndpoint = string.Empty;
        }
        ConnectionChanged?.Invoke(false);
        EmitLog("Epson 手臂連線伺服器已停止。");
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                TcpClient client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                _ = Task.Run(() => HandleClientAsync(client, ct), CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch
            {
                await Task.Delay(50, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                using NetworkStream stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
                using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

                string remote = client.Client.RemoteEndPoint?.ToString() ?? "unknown";
                lock (_writerLock)
                {
                    _activeWriter = writer;
                    _clientEndpoint = remote;
                }

                ConnectionChanged?.Invoke(true);
                EmitLog($"機械手臂控制器已連線 ({remote})");
                await writer.WriteLineAsync("HELLO:READY").ConfigureAwait(false);
                EmitLog("[TX -> Epson] HELLO:READY");

                while (!ct.IsCancellationRequested)
                {
                    string? line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                    if (line is null)
                    {
                        EmitLog($"機械手臂控制器已中斷連線 ({remote})");
                        break;
                    }

                    string cmd = line.Trim().ToUpperInvariant();
                    if (string.IsNullOrEmpty(cmd)) continue;
                    EmitLog($"[RX <- Epson] {cmd}");

                    if (cmd.StartsWith("FEED:", StringComparison.Ordinal))
                    {
                        string arg = cmd["FEED:".Length..].Trim();
                        Q2WorkpieceType wpType = arg switch
                        {
                            "RED" => Q2WorkpieceType.RoundAluminum,     // 紅色圓形
                            "SILVER" => Q2WorkpieceType.SquareAluminum, // 銀色金屬
                            "BLUE" => Q2WorkpieceType.SquarePlastic,    // 藍色塑膠
                            _ => Q2WorkpieceType.RoundAluminum
                        };

                        bool ok = WorkpieceFed is not null && await WorkpieceFed.Invoke(wpType, arg).ConfigureAwait(false);
                        await writer.WriteLineAsync(ok ? $"OK:FEED:{arg}" : $"ERR:FEED:{arg}").ConfigureAwait(false);
                    }
                    else if (cmd == "EPSON:ONLINE")
                    {
                        await writer.WriteLineAsync("HELLO:READY").ConfigureAwait(false);
                    }
                    else if (cmd == "EPSON:OFFLINE")
                    {
                        EmitLog($"機械手臂控制器通知離線 ({remote})");
                        break;
                    }
                    else if (cmd == "PING")
                    {
                        await writer.WriteLineAsync("PONG").ConfigureAwait(false);
                    }
                    else
                    {
                        await writer.WriteLineAsync($"ERR:UNKNOWN:{cmd}").ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (IOException)
            {
            }
            finally
            {
                lock (_writerLock)
                {
                    _activeWriter = null;
                    _clientEndpoint = string.Empty;
                }
                ConnectionChanged?.Invoke(false);
            }
        }
    }

    private async Task WatchDummyFilesLoopAsync(CancellationToken ct)
    {
        string sendFile = Path.Combine(_dummyProjectDir, "DummySend201.dat");
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (File.Exists(sendFile))
                {
                    using var fs = new FileStream(sendFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    if (fs.Length < _dummySendOffset)
                    {
                        _dummySendOffset = 0;
                    }

                    if (fs.Length > _dummySendOffset)
                    {
                        fs.Seek(_dummySendOffset, SeekOrigin.Begin);
                        using var sr = new StreamReader(fs, Encoding.ASCII, leaveOpen: true);
                        string? line;
                        while ((line = await sr.ReadLineAsync(ct).ConfigureAwait(false)) is not null)
                        {
                            string cmd = line.Trim().ToUpperInvariant();
                            if (!string.IsNullOrEmpty(cmd))
                            {
                                await HandleDummyCommandAsync(cmd).ConfigureAwait(false);
                            }
                        }
                        _dummySendOffset = fs.Position;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // 忽略短暫檔案鎖定
            }

            await Task.Delay(100, ct).ConfigureAwait(false);
        }
    }

    private async Task HandleDummyCommandAsync(string cmd)
    {
        EmitLog($"[RX <- Epson(Dummy201)] {cmd}");
        if (cmd == "EPSON:ONLINE")
        {
            lock (_writerLock)
            {
                _dummyConnected = true;
                _clientEndpoint = "VirtualC4 (Dummy201)";
            }
            ConnectionChanged?.Invoke(true);
            EmitLog("虛擬控制器已透過 Dummy201 連線 (VirtualC4)");
            WriteDummyReadLine("HELLO:READY");
            return;
        }

        if (cmd == "EPSON:OFFLINE")
        {
            lock (_writerLock)
            {
                _dummyConnected = false;
                if (_activeWriter is null)
                {
                    _clientEndpoint = string.Empty;
                }
            }
            ConnectionChanged?.Invoke(false);
            EmitLog("虛擬控制器已離線 (Dummy201)");
            return;
        }

        if (cmd.StartsWith("FEED:", StringComparison.Ordinal))
        {
            string arg = cmd["FEED:".Length..].Trim();
            Q2WorkpieceType wpType = arg switch
            {
                "RED" => Q2WorkpieceType.RoundAluminum,
                "SILVER" => Q2WorkpieceType.SquareAluminum,
                "BLUE" => Q2WorkpieceType.SquarePlastic,
                _ => Q2WorkpieceType.RoundAluminum
            };
            bool ok = WorkpieceFed is not null && await WorkpieceFed.Invoke(wpType, arg).ConfigureAwait(false);
            WriteDummyReadLine(ok ? $"OK:FEED:{arg}" : $"ERR:FEED:{arg}");
        }
    }

    private bool WriteDummyReadLine(string command)
    {
        try
        {
            string readFile = Path.Combine(_dummyProjectDir, "DummyRead201.dat");
            using var fs = new FileStream(readFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            using var sw = new StreamWriter(fs, Encoding.ASCII);
            sw.Write(command + "\r\n");
            sw.Flush();
            EmitLog($"[TX -> Epson(Dummy201)] {command}");
            return true;
        }
        catch (Exception ex)
        {
            EmitLog($"[TX 失敗(Dummy201)] {command}: {ex.Message}");
            return false;
        }
    }

    private void EmitLog(string message)
    {
        string formatted = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [EpsonBridge] {message}";
        try
        {
            lock (_logLock)
            {
                string? dir = Path.GetDirectoryName(_logFilePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.AppendAllText(_logFilePath, formatted + Environment.NewLine, Encoding.UTF8);
            }
        }
        catch
        {
            // 忽略檔案寫入例外
        }

        LogMessage?.Invoke($"[Epson RC+ 7.0] {message}");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        IsRunning = false;
        _cts?.Cancel();
        try { _listener?.Stop(); } catch { }
        _cts?.Dispose();
    }
}
