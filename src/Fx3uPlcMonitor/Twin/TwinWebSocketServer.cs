using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Fx3uPlcMonitor.Communication;

namespace Fx3uPlcMonitor.Twin;

/// <summary>
/// 無需系統管理員權限的本地 HTTP + RFC 6455 WebSocket 伺服器。
/// 提供 <c>wwwroot</c> 靜態 3D 網頁資產與 <c>/ws</c> 全雙工即時狀態推播及手動強制控制通道。
/// </summary>
public sealed class TwinWebSocketServer : IDisposable, IAsyncDisposable
{
    public const int DefaultPort = 18300;
    private const string WebSocketMagicGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
    private const int MaxHttpHeaderBytes = 16 * 1024;
    private const int MaxPacketHistory = 500;

    private readonly int _preferredPort;
    private readonly string _webRootPath;
    private readonly string _webRootPrefix;
    private readonly ConcurrentDictionary<string, ClientConnection> _clients = new(StringComparer.Ordinal);
    private readonly Queue<TwinPacketLogEntry> _packetHistory = new();
    private readonly Lock _historyLock = new();
    private readonly Lock _lifecycleLock = new();

    private TcpListener? _listener;
    private TcpListener? _httpsListener;
    private X509Certificate2? _serverCert;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoopTask;
    private Task? _httpsAcceptLoopTask;
    private TwinPlcStateSnapshot? _latestSnapshot;
    private long _clientSeq;
    private volatile bool _isRunning;
    private volatile bool _disposed;
    private double _lastBroadcastLatencyMs;

    public TwinWebSocketServer(int preferredPort = DefaultPort, string? webRootPath = null)
    {
        if (preferredPort < 0 || preferredPort > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(preferredPort), "連接埠必須介於 0 ~ 65535。");
        }

        _preferredPort = preferredPort;
        _webRootPath = Path.GetFullPath(webRootPath ?? Path.Combine(AppContext.BaseDirectory, "wwwroot"));
        _webRootPrefix = _webRootPath.EndsWith(Path.DirectorySeparatorChar)
            ? _webRootPath
            : _webRootPath + Path.DirectorySeparatorChar;
    }

    /// <summary>實際綁定的 Loopback 連接埠。</summary>
    public int Port { get; private set; }

    /// <summary>實際綁定的 HTTPS/WSS 網路連接埠。</summary>
    public int HttpsPort { get; private set; }

    /// <summary>本地 3D 數位孿生 HTTP 入口網址。</summary>
    public string HttpUrl => Port > 0 ? $"http://127.0.0.1:{Port}/" : string.Empty;

    /// <summary>網路連線 3D 數位孿生 HTTPS 入口網址。</summary>
    public string HttpsUrl => HttpsPort > 0 ? $"https://{GetLocalLanIp()}:{HttpsPort}/" : string.Empty;

    /// <summary>本地 WebSocket 端點網址。</summary>
    public string WebSocketUrl => Port > 0 ? $"ws://127.0.0.1:{Port}/ws" : string.Empty;

    /// <summary>伺服器是否正在執行中。</summary>
    public bool IsRunning => _isRunning;

    /// <summary>目前線上 WebSocket 客戶端連線數。</summary>
    public int ConnectedClientCount => _clients.Count;

    /// <summary>最近一次 <see cref="BroadcastStateAsync"/> 推播耗時（毫秒）。</summary>
    public double LastBroadcastLatencyMs => Volatile.Read(ref _lastBroadcastLatencyMs);

    /// <summary>最近一次推播的 PLC 狀態快照。</summary>
    public TwinPlcStateSnapshot? LatestSnapshot => Volatile.Read(ref _latestSnapshot);

    /// <summary>
    /// 收到前端 <c>forceY</c> / <c>toggleY</c> 指令時呼叫的非同步處理委派（由 C# 端執行急停互鎖與 PLC 寫入）。
    /// </summary>
    public Func<TwinForceYRequest, Task<TwinCommandAck>>? ForceYHandler { get; set; }

    /// <summary>
    /// 事件型式的 <c>forceY</c> / <c>toggleY</c> 處理掛鉤（若 <see cref="ForceYHandler"/> 未設定則改用此事件）。
    /// </summary>
    public event Func<TwinForceYRequest, Task<TwinCommandAck>>? ForceYRequested;

    /// <summary>
    /// 收到前端 <c>simFeed</c>（離線模擬手動進料）指令時的處理委派與事件。
    /// </summary>
    public Func<TwinSimFeedRequest, Task<TwinCommandAck>>? SimFeedHandler { get; set; }
    public event Func<TwinSimFeedRequest, Task<TwinCommandAck>>? SimFeedRequested;

    /// <summary>
    /// 收到前端 <c>stRst</c>（啟動/復歸 X16 脈衝）指令時的處理委派與事件。
    /// </summary>
    public Func<Task<TwinCommandAck>>? StartResetHandler { get; set; }
    public event Func<Task<TwinCommandAck>>? StartResetRequested;

    /// <summary>
    /// 收到前端 <c>epsonFeed</c>（數位孿生頁面觸發 Epson 手臂進料）指令時的處理委派與事件。
    /// </summary>
    public Func<TwinEpsonFeedRequest, Task<TwinCommandAck>>? EpsonFeedHandler { get; set; }
    public event Func<TwinEpsonFeedRequest, Task<TwinCommandAck>>? EpsonFeedRequested;

    /// <summary>
    /// WebSocket 雙向封包紀錄事件（包含 [WS TX] 與 [WS RX]）。
    /// </summary>
    public event Action<TwinPacketLogEntry>? PacketLogged;

    /// <summary>
    /// 線上 WebSocket 客戶端數量變更事件。
    /// </summary>
    public event Action<int>? ClientCountChanged;

    /// <summary>
    /// 啟動本地 HTTP + WebSocket 伺服器；若預設連接埠被佔用則自動退回系統配置之可用連接埠。
    /// </summary>
    public void Start()
    {
        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_isRunning)
            {
                return;
            }

            TcpListener listener = StartListenerWithFallback(IPAddress.Loopback, _preferredPort);
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            _listener = listener;
            _cts = new CancellationTokenSource();
            _isRunning = true;
            _acceptLoopTask = Task.Run(() => AcceptLoopAsync(listener, useTls: false, _cts.Token));

            try
            {
                _serverCert ??= CreateSelfSignedCertificate();
                int preferredHttpsPort = _preferredPort > 0 ? _preferredPort + 1 : 0;
                TcpListener httpsListener = StartListenerWithFallback(IPAddress.Any, preferredHttpsPort);
                HttpsPort = ((IPEndPoint)httpsListener.LocalEndpoint).Port;
                _httpsListener = httpsListener;
                _httpsAcceptLoopTask = Task.Run(() => AcceptLoopAsync(httpsListener, useTls: true, _cts.Token));
            }
            catch
            {
                HttpsPort = 0;
            }
        }
    }

    public async Task BroadcastEpsonLogAsync(string message, CancellationToken cancellationToken = default)
    {
        if (!_isRunning || _disposed || _clients.IsEmpty)
        {
            return;
        }

        var logMsg = new TwinEpsonLogMessage
        {
            Type = "epsonLog",
            TimestampUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Message = message
        };
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(logMsg, TwinJsonOptions.Default);

        List<Task> sendTasks = [];
        foreach (KeyValuePair<string, ClientConnection> pair in _clients)
        {
            ClientConnection client = pair.Value;
            if (client.Socket.State == WebSocketState.Open)
            {
                sendTasks.Add(SendPayloadSafeAsync(client, payload, cancellationToken));
            }
        }

        if (sendTasks.Count > 0)
        {
            await Task.WhenAll(sendTasks).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 廣播最新 PLC 狀態快照至所有已連線 WebSocket 客戶端，並量測推播延遲。
    /// </summary>
    public async Task BroadcastStateAsync(TwinPlcStateSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Volatile.Write(ref _latestSnapshot, snapshot);

        if (!_isRunning || _disposed)
        {
            return;
        }

        var sw = Stopwatch.StartNew();
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(snapshot, TwinJsonOptions.Default);

        if (_clients.IsEmpty)
        {
            sw.Stop();
            Volatile.Write(ref _lastBroadcastLatencyMs, Math.Round(sw.Elapsed.TotalMilliseconds, 3));
            return;
        }

        List<Task> sendTasks = [];
        foreach (KeyValuePair<string, ClientConnection> pair in _clients)
        {
            ClientConnection client = pair.Value;
            if (client.Socket.State == WebSocketState.Open)
            {
                sendTasks.Add(SendPayloadSafeAsync(client, payload, cancellationToken));
            }
        }

        if (sendTasks.Count > 0)
        {
            await Task.WhenAll(sendTasks).ConfigureAwait(false);
        }

        sw.Stop();
        double latencyMs = Math.Round(sw.Elapsed.TotalMilliseconds, 3);
        Volatile.Write(ref _lastBroadcastLatencyMs, latencyMs);

        string summary = $"plcState phase={snapshot.Phase} ems={snapshot.IsEmergencyActive} " +
                         $"poll={snapshot.PollLatencyMs:0.##}ms tx={latencyMs:0.##}ms clients={sendTasks.Count}";
        RecordPacket("TX", $"all({sendTasks.Count})", "plcState", summary, string.Empty);
    }

    /// <summary>
    /// 取得最近的雙向 WebSocket 封包紀錄副本。
    /// </summary>
    public IReadOnlyList<TwinPacketLogEntry> GetPacketHistory(int maxCount = 200)
    {
        if (maxCount <= 0)
        {
            return [];
        }

        lock (_historyLock)
        {
            TwinPacketLogEntry[] items = _packetHistory.ToArray();
            if (items.Length <= maxCount)
            {
                return items;
            }

            return items[^maxCount..];
        }
    }

    /// <summary>
    /// 停止伺服器並關閉所有 WebSocket 連線。
    /// </summary>
    public async Task StopAsync()
    {
        TcpListener? listener;
        CancellationTokenSource? cts;
        Task? acceptTask;

        lock (_lifecycleLock)
        {
            if (!_isRunning)
            {
                return;
            }

            _isRunning = false;
            listener = _listener;
            cts = _cts;
            acceptTask = _acceptLoopTask;
            _listener = null;
            _cts = null;
            _acceptLoopTask = null;
        }

        try
        {
            cts?.Cancel();
        }
        catch
        {
            // 忽略取消例外
        }

        try
        {
            listener?.Stop();
        }
        catch
        {
            // 忽略停止監聽例外
        }

        await CloseAllClientsAsync().ConfigureAwait(false);

        if (acceptTask is not null)
        {
            try
            {
                await acceptTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch
            {
                // 忽略背景接收結束時的取消或逾時
            }
        }

        cts?.Dispose();
    }

    public void Stop()
    {
        StopAsync().GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await StopAsync().ConfigureAwait(false);
    }

    private static TcpListener StartListenerWithFallback(IPAddress address, int preferredPort)
    {
        if (preferredPort > 0)
        {
            var preferred = new TcpListener(address, preferredPort);
            try
            {
                preferred.Start();
                return preferred;
            }
            catch (SocketException)
            {
                try
                {
                    preferred.Stop();
                }
                catch
                {
                    // 忽略清理例外
                }
            }
        }

        var fallback = new TcpListener(address, 0);
        fallback.Start();
        return fallback;
    }

    private async Task AcceptLoopAsync(TcpListener listener, bool useTls, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient tcpClient;
            try
            {
                tcpClient = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                if (ct.IsCancellationRequested)
                {
                    break;
                }

                await Task.Delay(50, ct).ConfigureAwait(false);
                continue;
            }

            _ = Task.Run(() => HandleTcpConnectionAsync(tcpClient, useTls, ct), CancellationToken.None);
        }
    }

    private async Task HandleTcpConnectionAsync(TcpClient tcpClient, bool useTls, CancellationToken serverCt)
    {
        tcpClient.NoDelay = true;
        bool handedOffToWebSocket = false;

        try
        {
            Stream stream = tcpClient.GetStream();
            using var handshakeTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(serverCt);
            handshakeTimeoutCts.CancelAfter(TimeSpan.FromSeconds(10));

            if (useTls && _serverCert is not null)
            {
                var sslStream = new SslStream(stream, leaveInnerStreamOpen: false);
                await sslStream.AuthenticateAsServerAsync(_serverCert, clientCertificateRequired: false, checkCertificateRevocation: false)
                    .WaitAsync(handshakeTimeoutCts.Token)
                    .ConfigureAwait(false);
                stream = sslStream;
            }

            HttpRequestHead? request = await ReadHttpRequestHeadAsync(stream, handshakeTimeoutCts.Token).ConfigureAwait(false);
            if (request is null)
            {
                return;
            }

            if (request.Path.Equals("/ws", StringComparison.OrdinalIgnoreCase))
            {
                if (!TryValidateWebSocketHandshake(request, out string acceptKey))
                {
                    await WritePlainResponseAsync(stream, 400, "Bad Request", "Invalid WebSocket upgrade request.", handshakeTimeoutCts.Token)
                        .ConfigureAwait(false);
                    return;
                }

                await WriteWebSocketUpgradeResponseAsync(stream, acceptKey, handshakeTimeoutCts.Token).ConfigureAwait(false);
                handedOffToWebSocket = true;
                await RunWebSocketClientSessionAsync(tcpClient, stream, serverCt).ConfigureAwait(false);
                return;
            }

            await HandleStaticHttpRequestAsync(stream, request, handshakeTimeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // 伺服器停止或握手逾時
        }
        catch (IOException)
        {
            // 客戶端提前中斷連線
        }
        catch (SocketException)
        {
            // 網路連線異常
        }
        finally
        {
            if (!handedOffToWebSocket)
            {
                tcpClient.Dispose();
            }
        }
    }

    private async Task HandleStaticHttpRequestAsync(Stream stream, HttpRequestHead request, CancellationToken ct)
    {
        if (!request.Method.Equals("GET", StringComparison.OrdinalIgnoreCase) &&
            !request.Method.Equals("HEAD", StringComparison.OrdinalIgnoreCase))
        {
            await WritePlainResponseAsync(stream, 405, "Method Not Allowed", "Only GET and HEAD are supported.", ct)
                .ConfigureAwait(false);
            return;
        }

        string rawPath = Uri.UnescapeDataString(request.Path);
        if (rawPath == "/")
        {
            rawPath = "/index.html";
        }

        string relative = rawPath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative))
        {
            await WritePlainResponseAsync(stream, 403, "Forbidden", "Forbidden path.", ct).ConfigureAwait(false);
            return;
        }

        string fullPath = Path.GetFullPath(Path.Combine(_webRootPath, relative));
        if (!fullPath.StartsWith(_webRootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            await WritePlainResponseAsync(stream, 403, "Forbidden", "Path traversal denied.", ct).ConfigureAwait(false);
            return;
        }

        if (!File.Exists(fullPath))
        {
            await WritePlainResponseAsync(stream, 404, "Not Found", $"File not found: {request.Path}", ct).ConfigureAwait(false);
            return;
        }

        byte[] content = await File.ReadAllBytesAsync(fullPath, ct).ConfigureAwait(false);
        string mimeType = GetMimeType(fullPath);

        string headers =
            $"HTTP/1.1 200 OK\r\n" +
            $"Content-Type: {mimeType}\r\n" +
            $"Content-Length: {content.Length}\r\n" +
            $"Cache-Control: no-store, must-revalidate\r\n" +
            $"Connection: close\r\n" +
            $"\r\n";

        byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
        await stream.WriteAsync(headerBytes, ct).ConfigureAwait(false);
        if (request.Method.Equals("GET", StringComparison.OrdinalIgnoreCase))
        {
            await stream.WriteAsync(content, ct).ConfigureAwait(false);
        }

        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private async Task RunWebSocketClientSessionAsync(TcpClient tcpClient, Stream stream, CancellationToken ct)
    {
        string clientId = $"ws-{Interlocked.Increment(ref _clientSeq)}";
        using WebSocket ws = WebSocket.CreateFromStream(
            stream,
            isServer: true,
            subProtocol: null,
            keepAliveInterval: TimeSpan.FromSeconds(15));

        var connection = new ClientConnection(clientId, tcpClient, ws);
        _clients[clientId] = connection;
        NotifyClientCountChanged();

        try
        {
            TwinPlcStateSnapshot? latest = Volatile.Read(ref _latestSnapshot);
            if (latest is not null)
            {
                byte[] initialPayload = JsonSerializer.SerializeToUtf8Bytes(latest, TwinJsonOptions.Default);
                await SendPayloadSafeAsync(connection, initialPayload, ct).ConfigureAwait(false);
                RecordPacket("TX", clientId, "plcState", $"initial plcState phase={latest.Phase}", string.Empty);
            }

            await ReceiveLoopAsync(connection, ct).ConfigureAwait(false);
        }
        finally
        {
            RemoveClient(clientId);
            connection.Dispose();
        }
    }

    private async Task ReceiveLoopAsync(ClientConnection client, CancellationToken ct)
    {
        byte[] buffer = new byte[4096];
        using var ms = new MemoryStream();

        while (!ct.IsCancellationRequested && client.Socket.State == WebSocketState.Open)
        {
            ms.SetLength(0);
            ValueWebSocketReceiveResult result;

            try
            {
                do
                {
                    result = await client.Socket.ReceiveAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        if (client.Socket.State == WebSocketState.CloseReceived)
                        {
                            await client.SendLock.WaitAsync(ct).ConfigureAwait(false);
                            try
                            {
                                await client.Socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Closing", ct)
                                    .ConfigureAwait(false);
                            }
                            finally
                            {
                                client.SendLock.Release();
                            }
                        }

                        return;
                    }

                    if (result.Count > 0)
                    {
                        ms.Write(buffer, 0, result.Count);
                    }
                }
                while (!result.EndOfMessage);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (WebSocketException)
            {
                break;
            }
            catch (IOException)
            {
                break;
            }

            if (result.MessageType != WebSocketMessageType.Text || ms.Length == 0)
            {
                continue;
            }

            string json = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
            await HandleInboundJsonAsync(client, json, ct).ConfigureAwait(false);
        }
    }

    private async Task HandleInboundJsonAsync(ClientConnection client, string json, CancellationToken ct)
    {
        string? messageType = null;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                RecordPacket("RX", client.ClientId, "invalid", "非 JSON 物件封包", json);
                return;
            }

            if (doc.RootElement.TryGetProperty("type", out JsonElement typeEl) &&
                typeEl.ValueKind == JsonValueKind.String)
            {
                messageType = typeEl.GetString();
            }
        }
        catch (JsonException ex)
        {
            RecordPacket("RX", client.ClientId, "parseError", $"JSON 解析失敗: {ex.Message}", json);
            return;
        }

        if (string.Equals(messageType, "ping", StringComparison.OrdinalIgnoreCase))
        {
            TwinPingMessage? ping = JsonSerializer.Deserialize<TwinPingMessage>(json, TwinJsonOptions.Default);
            long clientTs = ping?.TimestampUtcMs ?? 0;
            RecordPacket("RX", client.ClientId, "ping", $"ping ts={clientTs}", json);

            var pong = new TwinPongMessage
            {
                Type = "pong",
                TimestampUtcMs = clientTs,
                ServerTimestampUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };
            await SendObjectAsync(client, pong, "pong", $"pong ts={clientTs}", ct).ConfigureAwait(false);
            return;
        }

        if (string.Equals(messageType, "forceY", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(messageType, "toggleY", StringComparison.OrdinalIgnoreCase))
        {
            TwinForceYRequest? req = JsonSerializer.Deserialize<TwinForceYRequest>(json, TwinJsonOptions.Default);
            if (req is null)
            {
                return;
            }

            RecordPacket(
                "RX",
                client.ClientId,
                req.Type,
                $"{req.Type} Y{Convert.ToString(req.PointIndex, 8)}({req.PointIndex}) -> {(req.TurnOn ? "ON" : "OFF")}",
                json);

            TwinCommandAck ack = await ExecuteForceYRequestAsync(req).ConfigureAwait(false);
            await SendObjectAsync(
                    client,
                    ack,
                    "commandAck",
                    $"commandAck accepted={ack.Accepted} point={ack.PointIndex} turnOn={ack.TurnOn} msg=\"{ack.Message}\"",
                    ct)
                .ConfigureAwait(false);
            return;
        }

        if (string.Equals(messageType, "simFeed", StringComparison.OrdinalIgnoreCase))
        {
            TwinSimFeedRequest? req = JsonSerializer.Deserialize<TwinSimFeedRequest>(json, TwinJsonOptions.Default);
            if (req is null)
            {
                return;
            }

            RecordPacket("RX", client.ClientId, "simFeed", $"simFeed workpiece={req.WorkpieceType}", json);
            TwinCommandAck ack = await ExecuteSimFeedRequestAsync(req).ConfigureAwait(false);
            await SendObjectAsync(
                    client,
                    ack,
                    "commandAck",
                    $"commandAck accepted={ack.Accepted} msg=\"{ack.Message}\"",
                    ct)
                .ConfigureAwait(false);
            return;
        }

        if (string.Equals(messageType, "stRst", StringComparison.OrdinalIgnoreCase))
        {
            RecordPacket("RX", client.ClientId, "stRst", "stRst (X16 啟動/復歸)", json);
            TwinCommandAck ack = await ExecuteStartResetRequestAsync().ConfigureAwait(false);
            await SendObjectAsync(
                    client,
                    ack,
                    "commandAck",
                    $"commandAck accepted={ack.Accepted} msg=\"{ack.Message}\"",
                    ct)
                .ConfigureAwait(false);
            return;
        }

        if (string.Equals(messageType, "epsonFeed", StringComparison.OrdinalIgnoreCase))
        {
            TwinEpsonFeedRequest? req = JsonSerializer.Deserialize<TwinEpsonFeedRequest>(json, TwinJsonOptions.Default);
            if (req is null)
            {
                return;
            }

            RecordPacket("RX", client.ClientId, "epsonFeed", $"epsonFeed cmd={req.Command}", json);
            TwinCommandAck ack = await ExecuteEpsonFeedRequestAsync(req).ConfigureAwait(false);
            await SendObjectAsync(
                    client,
                    ack,
                    "commandAck",
                    $"commandAck accepted={ack.Accepted} msg=\"{ack.Message}\"",
                    ct)
                .ConfigureAwait(false);
            return;
        }

        RecordPacket("RX", client.ClientId, messageType ?? "unknown", $"未支援封包型別: {messageType ?? "(none)"}", json);
    }

    private async Task<TwinCommandAck> ExecuteForceYRequestAsync(TwinForceYRequest req)
    {
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (req.PointIndex < 0 || req.PointIndex >= Fx3uProtocol.PointCount)
        {
            return new TwinCommandAck
            {
                Type = "commandAck",
                Accepted = false,
                PointIndex = req.PointIndex,
                TurnOn = req.TurnOn,
                Message = $"無效的 Y 點位索引：{req.PointIndex}（必須介於 0 ~ 15）。",
                TimestampUtcMs = nowMs
            };
        }

        Func<TwinForceYRequest, Task<TwinCommandAck>>? handler = ForceYHandler ?? ForceYRequested;
        if (handler is null)
        {
            return new TwinCommandAck
            {
                Type = "commandAck",
                Accepted = false,
                PointIndex = req.PointIndex,
                TurnOn = req.TurnOn,
                Message = "尚未註冊 C# 端 ForceYHandler，無法執行輸出控制。",
                TimestampUtcMs = nowMs
            };
        }

        try
        {
            TwinCommandAck ack = await handler(req).ConfigureAwait(false);
            return ack.TimestampUtcMs > 0
                ? ack
                : ack with { TimestampUtcMs = nowMs };
        }
        catch (Exception ex)
        {
            return new TwinCommandAck
            {
                Type = "commandAck",
                Accepted = false,
                PointIndex = req.PointIndex,
                TurnOn = req.TurnOn,
                Message = $"執行 ForceY 失敗：{ex.Message}",
                TimestampUtcMs = nowMs
            };
        }
    }

    private async Task<TwinCommandAck> ExecuteSimFeedRequestAsync(TwinSimFeedRequest req)
    {
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Func<TwinSimFeedRequest, Task<TwinCommandAck>>? handler = SimFeedHandler ?? SimFeedRequested;
        if (handler is null)
        {
            return new TwinCommandAck
            {
                Type = "commandAck",
                Accepted = false,
                PointIndex = -1,
                Message = "尚未註冊 C# 端 SimFeedHandler。",
                TimestampUtcMs = nowMs
            };
        }

        try
        {
            TwinCommandAck ack = await handler(req).ConfigureAwait(false);
            return ack.TimestampUtcMs > 0 ? ack : ack with { TimestampUtcMs = nowMs };
        }
        catch (Exception ex)
        {
            return new TwinCommandAck
            {
                Type = "commandAck",
                Accepted = false,
                PointIndex = -1,
                Message = $"模擬進料失敗：{ex.Message}",
                TimestampUtcMs = nowMs
            };
        }
    }

    private async Task SendObjectAsync<T>(
        ClientConnection client,
        T payloadObject,
        string messageType,
        string summary,
        CancellationToken ct)
    {
        string rawJson = JsonSerializer.Serialize(payloadObject, TwinJsonOptions.Default);
        byte[] bytes = Encoding.UTF8.GetBytes(rawJson);
        await SendPayloadSafeAsync(client, bytes, ct).ConfigureAwait(false);
        RecordPacket("TX", client.ClientId, messageType, summary, rawJson);
    }

    private async Task SendPayloadSafeAsync(ClientConnection client, ReadOnlyMemory<byte> utf8Json, CancellationToken ct)
    {
        if (client.Socket.State != WebSocketState.Open)
        {
            return;
        }

        bool lockAcquired = false;
        try
        {
            await client.SendLock.WaitAsync(ct).ConfigureAwait(false);
            lockAcquired = true;

            if (client.Socket.State == WebSocketState.Open)
            {
                await client.Socket.SendAsync(utf8Json, WebSocketMessageType.Text, endOfMessage: true, ct)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // 取消傳送
        }
        catch (Exception) when (lockAcquired)
        {
            // 客戶端已斷線或傳送失敗，移除連線
            RemoveClient(client.ClientId);
            client.Dispose();
        }
        catch (ObjectDisposedException)
        {
            // 連線已釋放
        }
        finally
        {
            if (lockAcquired)
            {
                try
                {
                    client.SendLock.Release();
                }
                catch (ObjectDisposedException)
                {
                    // 忽略已釋放之號誌
                }
            }
        }
    }

    private void RemoveClient(string clientId)
    {
        if (_clients.TryRemove(clientId, out _))
        {
            NotifyClientCountChanged();
        }
    }

    private void NotifyClientCountChanged()
    {
        int count = _clients.Count;
        try
        {
            ClientCountChanged?.Invoke(count);
        }
        catch
        {
            // 避免訂閱者例外影響伺服器執行緒
        }
    }

    private void RecordPacket(string direction, string clientId, string messageType, string summary, string rawJson)
    {
        var entry = new TwinPacketLogEntry(
            DateTime.UtcNow,
            direction,
            clientId,
            messageType,
            summary,
            rawJson);

        lock (_historyLock)
        {
            _packetHistory.Enqueue(entry);
            while (_packetHistory.Count > MaxPacketHistory)
            {
                _packetHistory.Dequeue();
            }
        }

        try
        {
            PacketLogged?.Invoke(entry);
        }
        catch
        {
            // 避免 UI 紀錄回呼例外影響推播執行
        }
    }

    private async Task CloseAllClientsAsync()
    {
        KeyValuePair<string, ClientConnection>[] snapshot = _clients.ToArray();
        _clients.Clear();

        foreach (KeyValuePair<string, ClientConnection> pair in snapshot)
        {
            ClientConnection client = pair.Value;
            try
            {
                if (client.Socket.State == WebSocketState.Open)
                {
                    using var closeCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
                    await client.Socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Server stopping", closeCts.Token)
                        .ConfigureAwait(false);
                }
            }
            catch
            {
                // 忽略關閉失敗
            }
            finally
            {
                client.Dispose();
            }
        }

        if (snapshot.Length > 0)
        {
            NotifyClientCountChanged();
        }
    }

    private static async Task<HttpRequestHead?> ReadHttpRequestHeadAsync(Stream stream, CancellationToken ct)
    {
        byte[] buffer = new byte[MaxHttpHeaderBytes];
        byte[] singleByte = new byte[1];
        int totalRead = 0;

        while (totalRead < MaxHttpHeaderBytes)
        {
            int n = await stream.ReadAsync(singleByte.AsMemory(0, 1), ct).ConfigureAwait(false);
            if (n == 0)
            {
                return null;
            }

            buffer[totalRead++] = singleByte[0];
            if (totalRead >= 4 &&
                buffer[totalRead - 4] == (byte)'\r' &&
                buffer[totalRead - 3] == (byte)'\n' &&
                buffer[totalRead - 2] == (byte)'\r' &&
                buffer[totalRead - 1] == (byte)'\n')
            {
                break;
            }
        }

        if (totalRead < 4 ||
            buffer[totalRead - 4] != (byte)'\r' ||
            buffer[totalRead - 3] != (byte)'\n' ||
            buffer[totalRead - 2] != (byte)'\r' ||
            buffer[totalRead - 1] != (byte)'\n')
        {
            return null;
        }

        string rawHead = Encoding.ASCII.GetString(buffer, 0, totalRead);
        string[] lines = rawHead.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
        {
            return null;
        }

        string[] requestLine = lines[0].Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (requestLine.Length < 2)
        {
            return null;
        }

        string method = requestLine[0].Trim();
        string target = requestLine[1].Trim();
        int queryIdx = target.IndexOf('?');
        string path = queryIdx >= 0 ? target[..queryIdx] : target;

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < lines.Length; i++)
        {
            int colon = lines[i].IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            string name = lines[i][..colon].Trim();
            string value = lines[i][(colon + 1)..].Trim();
            headers[name] = value;
        }

        return new HttpRequestHead(method, path, headers);
    }

    private static bool TryValidateWebSocketHandshake(HttpRequestHead request, out string acceptKey)
    {
        acceptKey = string.Empty;
        if (!request.Method.Equals("GET", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!request.Headers.TryGetValue("Upgrade", out string? upgrade) ||
            !HeaderContainsToken(upgrade, "websocket"))
        {
            return false;
        }

        if (!request.Headers.TryGetValue("Connection", out string? connection) ||
            !HeaderContainsToken(connection, "Upgrade"))
        {
            return false;
        }

        if (!request.Headers.TryGetValue("Sec-WebSocket-Key", out string? secKey) ||
            string.IsNullOrWhiteSpace(secKey))
        {
            return false;
        }

        byte[] hash = SHA1.HashData(Encoding.ASCII.GetBytes(secKey.Trim() + WebSocketMagicGuid));
        acceptKey = Convert.ToBase64String(hash);
        return true;
    }

    private static bool HeaderContainsToken(string? headerValue, string token)
    {
        if (string.IsNullOrWhiteSpace(headerValue))
        {
            return false;
        }

        foreach (string part in headerValue.Split(','))
        {
            if (part.Trim().Equals(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static async Task WriteWebSocketUpgradeResponseAsync(Stream stream, string acceptKey, CancellationToken ct)
    {
        string response =
            "HTTP/1.1 101 Switching Protocols\r\n" +
            "Connection: Upgrade\r\n" +
            "Upgrade: websocket\r\n" +
            $"Sec-WebSocket-Accept: {acceptKey}\r\n" +
            "\r\n";

        byte[] bytes = Encoding.ASCII.GetBytes(response);
        await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async Task WritePlainResponseAsync(
        Stream stream,
        int statusCode,
        string statusText,
        string body,
        CancellationToken ct)
    {
        byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
        string headers =
            $"HTTP/1.1 {statusCode} {statusText}\r\n" +
            "Content-Type: text/plain; charset=utf-8\r\n" +
            $"Content-Length: {bodyBytes.Length}\r\n" +
            "Connection: close\r\n" +
            "\r\n";

        byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
        await stream.WriteAsync(headerBytes, ct).ConfigureAwait(false);
        await stream.WriteAsync(bodyBytes, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static string GetMimeType(string filePath)
    {
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext switch
        {
            ".html" or ".htm" => "text/html; charset=utf-8",
            ".js" or ".mjs" => "application/javascript; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".json" => "application/json; charset=utf-8",
            ".svg" => "image/svg+xml",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".ico" => "image/x-icon",
            ".wasm" => "application/wasm",
            _ => "application/octet-stream"
        };
    }

    private sealed record HttpRequestHead(string Method, string Path, Dictionary<string, string> Headers);

    private sealed class ClientConnection(string clientId, TcpClient tcpClient, WebSocket socket) : IDisposable
    {
        private int _disposed;

        public string ClientId { get; } = clientId;
        public TcpClient TcpClient { get; } = tcpClient;
        public WebSocket Socket { get; } = socket;
        public SemaphoreSlim SendLock { get; } = new(1, 1);

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                Socket.Dispose();
            }
            catch
            {
                // 忽略釋放例外
            }

            try
            {
                TcpClient.Dispose();
            }
            catch
            {
                // 忽略釋放例外
            }

            SendLock.Dispose();
        }
    }

    private async Task<TwinCommandAck> ExecuteStartResetRequestAsync()
    {
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Func<Task<TwinCommandAck>>? handler = StartResetHandler ?? StartResetRequested;
        if (handler is null)
        {
            return new TwinCommandAck
            {
                Accepted = false,
                PointIndex = 14,
                TurnOn = false,
                Message = "未註冊 ST/RST 處理器。",
                TimestampUtcMs = nowMs
            };
        }

        try
        {
            return await handler().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return new TwinCommandAck
            {
                Accepted = false,
                PointIndex = 14,
                TurnOn = false,
                Message = $"ST/RST 執行失敗：{ex.Message}",
                TimestampUtcMs = nowMs
            };
        }
    }

    private async Task<TwinCommandAck> ExecuteEpsonFeedRequestAsync(TwinEpsonFeedRequest req)
    {
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Func<TwinEpsonFeedRequest, Task<TwinCommandAck>>? handler = EpsonFeedHandler ?? EpsonFeedRequested;
        if (handler is null)
        {
            return new TwinCommandAck
            {
                Accepted = false,
                Message = "未註冊 Epson 手臂進料處理器。",
                TimestampUtcMs = nowMs
            };
        }

        try
        {
            return await handler(req).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return new TwinCommandAck
            {
                Accepted = false,
                Message = $"Epson 手臂指令執行失敗：{ex.Message}",
                TimestampUtcMs = nowMs
            };
        }
    }

    private static string GetLocalLanIp()
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0);
            socket.Connect("8.8.8.8", 65530);
            if (socket.LocalEndPoint is IPEndPoint endPoint)
            {
                return endPoint.Address.ToString();
            }
        }
        catch
        {
            // 離線或無對外路由時退回主機名稱或 127.0.0.1
        }
        return "127.0.0.1";
    }

    private static X509Certificate2 CreateSelfSignedCertificate()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(
            "CN=Fx3uPlcMonitor-Twin",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);

        var sanBuilder = new SubjectAlternativeNameBuilder();
        sanBuilder.AddDnsName("localhost");
        sanBuilder.AddIpAddress(IPAddress.Loopback);
        if (IPAddress.TryParse(GetLocalLanIp(), out IPAddress? lanIp))
        {
            sanBuilder.AddIpAddress(lanIp);
        }
        req.CertificateExtensions.Add(sanBuilder.Build());

        DateTimeOffset now = DateTimeOffset.UtcNow;
        using X509Certificate2 ephemeral = req.CreateSelfSigned(now.AddDays(-1), now.AddYears(5));
        return X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pfx), null);
    }
}
