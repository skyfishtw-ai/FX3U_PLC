using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Fx3uPlcMonitor.Communication;
using Fx3uPlcMonitor.Station5;
using Fx3uPlcMonitor.Twin;
using Xunit;

namespace Fx3uPlcMonitor.Tests;

public class TwinWebSocketServerTests
{
    private static string CreateTempWebRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), $"fx3u-twin-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "vendor", "three"));
        File.WriteAllText(
            Path.Combine(root, "index.html"),
            "<!doctype html><html><head><title>3D Twin</title></head><body><script type=\"module\" src=\"/twin.js\"></script></body></html>",
            Encoding.UTF8);
        File.WriteAllText(
            Path.Combine(root, "twin.js"),
            "export const ready = true;",
            Encoding.UTF8);
        File.WriteAllText(
            Path.Combine(root, "twin.css"),
            "body { margin: 0; }",
            Encoding.UTF8);
        File.WriteAllText(
            Path.Combine(root, "vendor", "three", "three.module.min.js"),
            "export const REVISION = '170';",
            Encoding.UTF8);
        return root;
    }

    private static async Task<string> ReceiveTextFrameAsync(ClientWebSocket ws, CancellationToken ct)
    {
        byte[] buffer = new byte[8192];
        using var ms = new MemoryStream();
        while (true)
        {
            ValueWebSocketReceiveResult result = await ws.ReceiveAsync(buffer.AsMemory(), ct);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                throw new WebSocketException("WebSocket unexpectedly closed before receiving frame.");
            }

            if (result.Count > 0)
            {
                ms.Write(buffer, 0, result.Count);
            }

            if (result.EndOfMessage)
            {
                return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
            }
        }
    }

    private static async Task SendTextFrameAsync(ClientWebSocket ws, string json, CancellationToken ct)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        await ws.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, endOfMessage: true, ct);
    }

    [Fact]
    public async Task StaticFileServer_ServesIndexHtmlAndThreeModuleWithCorrectMimeTypes()
    {
        string webRoot = CreateTempWebRoot();
        try
        {
            await using var server = new TwinWebSocketServer(preferredPort: 0, webRootPath: webRoot);
            server.Start();

            using var http = new HttpClient { BaseAddress = new Uri(server.HttpUrl) };
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

            HttpResponseMessage indexResp = await http.GetAsync("/", cts.Token);
            Assert.Equal(HttpStatusCode.OK, indexResp.StatusCode);
            Assert.Equal("text/html", indexResp.Content.Headers.ContentType?.MediaType);
            string indexBody = await indexResp.Content.ReadAsStringAsync(cts.Token);
            Assert.Contains("3D Twin", indexBody);

            HttpResponseMessage threeResp = await http.GetAsync("/vendor/three/three.module.min.js", cts.Token);
            Assert.Equal(HttpStatusCode.OK, threeResp.StatusCode);
            Assert.Equal("application/javascript", threeResp.Content.Headers.ContentType?.MediaType);
            string threeBody = await threeResp.Content.ReadAsStringAsync(cts.Token);
            Assert.Contains("REVISION", threeBody);

            HttpResponseMessage cssResp = await http.GetAsync("/twin.css", cts.Token);
            Assert.Equal(HttpStatusCode.OK, cssResp.StatusCode);
            Assert.Equal("text/css", cssResp.Content.Headers.ContentType?.MediaType);

            HttpResponseMessage missingResp = await http.GetAsync("/does-not-exist.js", cts.Token);
            Assert.Equal(HttpStatusCode.NotFound, missingResp.StatusCode);

            using var rawClient = new TcpClient();
            await rawClient.ConnectAsync(IPAddress.Loopback, server.Port, cts.Token);
            using NetworkStream rawStream = rawClient.GetStream();
            byte[] reqBytes = Encoding.ASCII.GetBytes(
                "GET /../Fx3uPlcMonitor.deps.json HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n");
            await rawStream.WriteAsync(reqBytes, cts.Token);
            await rawStream.FlushAsync(cts.Token);

            using var reader = new StreamReader(rawStream, Encoding.ASCII);
            string? statusLine = await reader.ReadLineAsync(cts.Token);
            Assert.NotNull(statusLine);
            Assert.Contains("403 Forbidden", statusLine);
        }
        finally
        {
            Directory.Delete(webRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Start_WhenPreferredPortIsOccupied_FallsBackToAvailableLoopbackPort()
    {
        using var blocker = new TcpListener(IPAddress.Loopback, 0);
        blocker.Start();
        int occupiedPort = ((IPEndPoint)blocker.LocalEndpoint).Port;

        await using var server = new TwinWebSocketServer(preferredPort: occupiedPort);
        server.Start();

        Assert.True(server.IsRunning);
        Assert.NotEqual(occupiedPort, server.Port);
        Assert.True(server.Port > 0);
        Assert.Equal($"http://127.0.0.1:{server.Port}/", server.HttpUrl);
        Assert.Equal($"ws://127.0.0.1:{server.Port}/ws", server.WebSocketUrl);
    }

    [Fact]
    public async Task WebSocketBroadcast_ReceivesPlcStateUnder100Ms_AndSupportsMultipleClients()
    {
        string webRoot = CreateTempWebRoot();
        try
        {
            await using var server = new TwinWebSocketServer(preferredPort: 0, webRootPath: webRoot);
            server.Start();

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var ws1 = new ClientWebSocket();
            using var ws2 = new ClientWebSocket();

            await ws1.ConnectAsync(new Uri(server.WebSocketUrl), cts.Token);
            await ws2.ConnectAsync(new Uri(server.WebSocketUrl), cts.Token);

            // 等待伺服器完成兩個 WebSocket 註冊
            DateTime waitDeadline = DateTime.UtcNow.AddSeconds(2);
            while (server.ConnectedClientCount < 2 && DateTime.UtcNow < waitDeadline)
            {
                await Task.Delay(10, cts.Token);
            }
            Assert.Equal(2, server.ConnectedClientCount);

            var mock = new MockFx3uClient();
            mock.Connect("MOCK");
            mock.InsertTestWorkpiece(Q2WorkpieceType.SquareAluminum);
            var q2 = new Q2StateMachine();
            bool[] x = mock.ReadX0ToX17();
            bool[] y = mock.ReadY0ToY17();
            q2.Update(x, y, DateTime.UtcNow);

            TwinPlcStateSnapshot snapshot = TwinPlcStateSnapshot.FromQ2State(
                q2,
                x,
                y,
                connected: true,
                isSimulation: true,
                pollLatencyMs: 6.4);

            var sw = Stopwatch.StartNew();
            await server.BroadcastStateAsync(snapshot, cts.Token);
            string json1 = await ReceiveTextFrameAsync(ws1, cts.Token);
            string json2 = await ReceiveTextFrameAsync(ws2, cts.Token);
            sw.Stop();

            Assert.True(sw.Elapsed.TotalMilliseconds < 100, $"WebSocket 推播往返延遲過高：{sw.Elapsed.TotalMilliseconds:0.##} ms");
            Assert.True(server.LastBroadcastLatencyMs < 100);

            TwinPlcStateSnapshot? decoded1 = JsonSerializer.Deserialize<TwinPlcStateSnapshot>(json1, TwinJsonOptions.Default);
            TwinPlcStateSnapshot? decoded2 = JsonSerializer.Deserialize<TwinPlcStateSnapshot>(json2, TwinJsonOptions.Default);

            Assert.NotNull(decoded1);
            Assert.NotNull(decoded2);
            Assert.Equal("plcState", decoded1!.Type);
            Assert.True(decoded1.Connected);
            Assert.True(decoded1.IsSimulation);
            Assert.Equal(16, decoded1.X.Length);
            Assert.Equal(16, decoded1.Y.Length);
            Assert.True(decoded1.Workpiece.HasWorkpiece);
            Assert.Equal("SquareAluminum", decoded1.Workpiece.WorkpieceType);
            Assert.Equal((int)Q2TargetSlot.Slot2_P1, decoded1.Workpiece.TargetSlot);
            Assert.Equal(decoded1.Phase, decoded2!.Phase);
        }
        finally
        {
            Directory.Delete(webRoot, recursive: true);
        }
    }

    [Fact]
    public async Task WebSocketForceY_HandlesAllowedAndEmergencyInterlockDenied_AndLogsTxRxPackets()
    {
        string webRoot = CreateTempWebRoot();
        try
        {
            var mock = new MockFx3uClient();
            mock.Connect("MOCK");
            var q2 = new Q2StateMachine();
            var packetLogs = new ConcurrentQueue<TwinPacketLogEntry>();

            await using var server = new TwinWebSocketServer(preferredPort: 0, webRootPath: webRoot);
            server.PacketLogged += entry => packetLogs.Enqueue(entry);
            server.ForceYHandler = req =>
            {
                bool[] x = mock.ReadX0ToX17();
                bool[] y = mock.ReadY0ToY17();
                bool targetOn = string.Equals(req.Type, "toggleY", StringComparison.OrdinalIgnoreCase)
                    ? !y[req.PointIndex]
                    : req.TurnOn;

                Station5CommandResult res = q2.RequestManualOutput(req.PointIndex, targetOn, x, y, DateTime.UtcNow);
                if (res.Accepted)
                {
                    foreach (YOutputCommand cmd in res.Commands)
                    {
                        mock.ForceY(cmd.PointIndex, cmd.TurnOn);
                    }
                }

                return Task.FromResult(new TwinCommandAck
                {
                    Type = "commandAck",
                    Accepted = res.Accepted,
                    PointIndex = req.PointIndex,
                    TurnOn = targetOn,
                    Message = res.Message,
                    TimestampUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                });
            };
            server.Start();

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var ws = new ClientWebSocket();
            await ws.ConnectAsync(new Uri(server.WebSocketUrl), cts.Token);

            // 1. 正常允許手動強制 Y15 (RL) ON
            string allowReqJson = JsonSerializer.Serialize(new TwinForceYRequest
            {
                Type = "forceY",
                PointIndex = MechatronicsQ2Map.Y15_RL,
                TurnOn = true
            }, TwinJsonOptions.Default);

            await SendTextFrameAsync(ws, allowReqJson, cts.Token);
            string allowAckJson = await ReceiveTextFrameAsync(ws, cts.Token);
            TwinCommandAck? allowAck = JsonSerializer.Deserialize<TwinCommandAck>(allowAckJson, TwinJsonOptions.Default);

            Assert.NotNull(allowAck);
            Assert.Equal("commandAck", allowAck!.Type);
            Assert.True(allowAck.Accepted, allowAck.Message);
            Assert.Equal(MechatronicsQ2Map.Y15_RL, allowAck.PointIndex);
            Assert.True(allowAck.TurnOn);
            Assert.True(mock.ReadY0ToY17()[MechatronicsQ2Map.Y15_RL]);

            // 2. 觸發實體急停 X17 (NC = false) 後再送出 forceY -> 必須遭 C# 互鎖拒絕
            mock.SetSimulatedInputX(MechatronicsQ2Map.X17_EMS, false);
            string denyReqJson = JsonSerializer.Serialize(new TwinForceYRequest
            {
                Type = "forceY",
                PointIndex = MechatronicsQ2Map.Y0_A,
                TurnOn = true
            }, TwinJsonOptions.Default);

            await SendTextFrameAsync(ws, denyReqJson, cts.Token);
            string denyAckJson = await ReceiveTextFrameAsync(ws, cts.Token);
            TwinCommandAck? denyAck = JsonSerializer.Deserialize<TwinCommandAck>(denyAckJson, TwinJsonOptions.Default);

            Assert.NotNull(denyAck);
            Assert.Equal("commandAck", denyAck!.Type);
            Assert.False(denyAck.Accepted);
            Assert.Contains("急停", denyAck.Message);
            Assert.False(mock.ReadY0ToY17()[MechatronicsQ2Map.Y0_A]);

            // 3. 驗證 ping -> pong 延遲量測
            await SendTextFrameAsync(ws, "{\"type\":\"ping\",\"timestampUtcMs\":123456789}", cts.Token);
            string pongJson = await ReceiveTextFrameAsync(ws, cts.Token);
            TwinPongMessage? pong = JsonSerializer.Deserialize<TwinPongMessage>(pongJson, TwinJsonOptions.Default);
            Assert.NotNull(pong);
            Assert.Equal("pong", pong!.Type);
            Assert.Equal(123456789, pong.TimestampUtcMs);

            // 4. 驗證 PacketLogged 同時記錄 TX 與 RX
            TwinPacketLogEntry[] logs = packetLogs.ToArray();
            Assert.Contains(logs, l => l.Direction == "RX" && l.MessageType == "forceY");
            Assert.Contains(logs, l => l.Direction == "TX" && l.MessageType == "commandAck");
            Assert.Contains(logs, l => l.Direction == "RX" && l.MessageType == "ping");
            Assert.Contains(logs, l => l.Direction == "TX" && l.MessageType == "pong");
        }
        finally
        {
            Directory.Delete(webRoot, recursive: true);
        }
    }
}
