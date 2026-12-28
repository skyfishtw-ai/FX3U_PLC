using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Fx3uPlcMonitor.Station5;
using Fx3uPlcMonitor.Twin;
using Xunit;

namespace Fx3uPlcMonitor.Tests;

public class EpsonRcBridgeServerTests
{
    [Fact]
    public async Task BridgeServer_AcceptsClient_TracksConnection_AndExchangesCommands()
    {
        using var server = new EpsonRcBridgeServer(0);
        var fedTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.WorkpieceFed += (wpType, raw) =>
        {
            fedTcs.TrySetResult($"{wpType}:{raw}");
            return Task.FromResult(true);
        };

        server.Start();
        Assert.True(server.Port > 0);
        Assert.False(server.IsEpsonClientConnected);

        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", server.Port);
        using NetworkStream stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

        string? hello = await reader.ReadLineAsync();
        Assert.Equal("HELLO:READY", hello);
        Assert.True(server.IsEpsonClientConnected);

        // 驗證 Snapshot 序列化包含 epsonConnected: true
        var q2 = new Q2StateMachine();
        var snapshot = TwinPlcStateSnapshot.FromQ2State(q2, new bool[16], new bool[16], true, true, 0.2) with
        {
            EpsonConnected = server.IsEpsonClientConnected,
            EpsonServerPort = server.Port,
            EpsonEndpoint = server.ClientEndpoint
        };
        string json = JsonSerializer.Serialize(snapshot, TwinJsonOptions.Default);
        Assert.Contains("\"epsonConnected\":true", json);

        // Server 主動送出進料指令給 Epson
        bool sent = await server.SendCommandToEpsonAsync("FEED:RED");
        Assert.True(sent);
        string? cmdToEpson = await reader.ReadLineAsync();
        Assert.Equal("FEED:RED", cmdToEpson);

        // Epson 回報進料完成
        await writer.WriteLineAsync("FEED:RED");
        string? ackFromServer = await reader.ReadLineAsync();
        Assert.Equal("OK:FEED:RED", ackFromServer);
        Assert.Equal("RoundAluminum:RED", await fedTcs.Task);
    }
}
