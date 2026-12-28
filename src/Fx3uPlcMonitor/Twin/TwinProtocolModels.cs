using System.Text.Json;
using System.Text.Json.Serialization;
using Fx3uPlcMonitor.Communication;
using Fx3uPlcMonitor.Station5;

namespace Fx3uPlcMonitor.Twin;

/// <summary>
/// 3D 數位孿生 WebSocket 通訊共用 JSON 序列化設定（camelCase、大小寫不敏感反序列化）。
/// </summary>
public static class TwinJsonOptions
{
    public static JsonSerializerOptions Default { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}

/// <summary>
/// 工件感測與目標格位快照（隨 <see cref="TwinPlcStateSnapshot"/> 推播至前端）。
/// </summary>
public sealed record TwinWorkpieceSnapshot
{
    public bool HasWorkpiece { get; init; }
    public string WorkpieceType { get; init; } = nameof(Q2WorkpieceType.None);
    public string MaterialName { get; init; } = "無工件";
    public string ColorName { get; init; } = "無";
    public string PostureText { get; init; } = "無";
    public int TargetSlot { get; init; }
}

/// <summary>
/// 分揀加工計數統計快照。
/// </summary>
public sealed record TwinCountsSnapshot
{
    public int Good { get; init; }
    public int Divert { get; init; }
    public int Slot0 { get; init; }
    public int Slot2 { get; init; }
    public int Slot3 { get; init; }
    public int Total { get; init; }
}

/// <summary>
/// PLC 狀態雙向推播封包（Server -> Client，"type": "plcState"）。
/// </summary>
public sealed record TwinPlcStateSnapshot
{
    public string Type { get; init; } = "plcState";
    public long TimestampUtcMs { get; init; }
    public double PollLatencyMs { get; init; }
    public bool Connected { get; init; }
    public bool IsSimulation { get; init; }
    public bool[] X { get; init; } = new bool[Fx3uProtocol.PointCount];
    public bool[] Y { get; init; } = new bool[Fx3uProtocol.PointCount];
    public string Phase { get; init; } = nameof(Q2Phase.NeedsOriginReturn);
    public int PhaseCode { get; init; }
    public string StepText { get; init; } = string.Empty;
    public string ActiveMode { get; init; } = nameof(Q2CycleMode.SingleCycle);
    public bool IsEmergencyActive { get; init; }
    public bool PhysicalEmsTripped { get; init; }
    public bool SoftwareEmsLatched { get; init; }
    public bool IsGripperClosed { get; init; }
    public bool EpsonConnected { get; init; }
    public int EpsonServerPort { get; init; } = EpsonRcBridgeServer.DefaultPort;
    public string EpsonEndpoint { get; init; } = string.Empty;
    public TwinWorkpieceSnapshot Workpiece { get; init; } = new();
    public TwinCountsSnapshot Counts { get; init; } = new();

    /// <summary>
    /// 依據 <see cref="Q2StateMachine"/> 與最新 X0~X17 / Y0~Y17 陣列建立推播快照。
    /// </summary>
    public static TwinPlcStateSnapshot FromQ2State(
        Q2StateMachine q2,
        ReadOnlySpan<bool> xStates,
        ReadOnlySpan<bool> yStates,
        bool connected,
        bool isSimulation,
        double pollLatencyMs,
        long? timestampUtcMs = null)
    {
        ArgumentNullException.ThrowIfNull(q2);
        if (xStates.Length < Fx3uProtocol.PointCount)
        {
            throw new ArgumentException("X 狀態陣列長度必須為 16。", nameof(xStates));
        }

        if (yStates.Length < Fx3uProtocol.PointCount)
        {
            throw new ArgumentException("Y 狀態陣列長度必須為 16。", nameof(yStates));
        }

        Q2WorkpieceInfo wp = q2.DisplayWorkpiece;
        Q2TargetSlot resolvedSlot = wp.HasWorkpiece
            ? Q2StateMachine.ResolveTargetSlot(wp.WorkpieceType, q2.ActiveMode)
            : wp.DefaultSlot;

        return new TwinPlcStateSnapshot
        {
            Type = "plcState",
            TimestampUtcMs = timestampUtcMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            PollLatencyMs = Math.Round(Math.Max(0, pollLatencyMs), 2),
            Connected = connected,
            IsSimulation = isSimulation,
            X = xStates[..Fx3uProtocol.PointCount].ToArray(),
            Y = yStates[..Fx3uProtocol.PointCount].ToArray(),
            Phase = q2.Phase.ToString(),
            PhaseCode = (int)q2.Phase,
            StepText = q2.StepDisplayText,
            ActiveMode = q2.ActiveMode.ToString(),
            IsEmergencyActive = q2.IsEmergencyActive,
            PhysicalEmsTripped = q2.PhysicalEmsTripped,
            SoftwareEmsLatched = q2.SoftwareEmsLatched,
            IsGripperClosed = q2.IsGripperClosed,
            Workpiece = new TwinWorkpieceSnapshot
            {
                HasWorkpiece = wp.HasWorkpiece,
                WorkpieceType = wp.WorkpieceType.ToString(),
                MaterialName = wp.MaterialName,
                ColorName = wp.ColorName,
                PostureText = q2.PostureStatusText,
                TargetSlot = (int)resolvedSlot
            },
            Counts = new TwinCountsSnapshot
            {
                Good = q2.GoodCount,
                Divert = q2.DivertCount,
                Slot0 = q2.Slot0Count,
                Slot2 = q2.Slot2Count,
                Slot3 = q2.Slot3Count,
                Total = q2.TotalProcessedCount
            }
        };
    }
}

/// <summary>
/// 前端手動強制/切換 Y 接點指令（Client -> Server，"type": "forceY" / "toggleY"）。
/// </summary>
public sealed record TwinForceYRequest
{
    public string Type { get; init; } = "forceY";
    public int PointIndex { get; init; }
    public bool TurnOn { get; init; }
}

/// <summary>
/// C# 端執行急停互鎖與 PLC 寫入後的確認回傳封包（Server -> Client，"type": "commandAck"）。
/// </summary>
public sealed record TwinCommandAck
{
    public string Type { get; init; } = "commandAck";
    public bool Accepted { get; init; }
    public int PointIndex { get; init; }
    public bool TurnOn { get; init; }
    public string Message { get; init; } = string.Empty;
    public long TimestampUtcMs { get; init; }
}

/// <summary>
/// 離線模擬手動進料請求（Client -> Server，"type": "simFeed"）。
/// </summary>
public sealed record TwinSimFeedRequest
{
    public string Type { get; init; } = "simFeed";
    public string WorkpieceType { get; init; } = nameof(Q2WorkpieceType.None);
}

/// <summary>
/// 數位孿生頁面觸發 Epson 手臂進料請求（Client -> Server，"type": "epsonFeed"）。
/// </summary>
public sealed record TwinEpsonFeedRequest
{
    public string Type { get; init; } = "epsonFeed";
    public string Command { get; init; } = "START_FEED";
}

/// <summary>
/// Epson 獨立連線日誌推播封包（Server -> Client，"type": "epsonLog"）。
/// </summary>
public sealed record TwinEpsonLogMessage
{
    public string Type { get; init; } = "epsonLog";
    public long TimestampUtcMs { get; init; }
    public string Message { get; init; } = string.Empty;
}

/// <summary>
/// 延遲量測 Ping 封包（Client -> Server，"type": "ping"）。
/// </summary>
public sealed record TwinPingMessage
{
    public string Type { get; init; } = "ping";
    public long TimestampUtcMs { get; init; }
}

/// <summary>
/// 延遲量測 Pong 回應封包（Server -> Client，"type": "pong"）。
/// </summary>
public sealed record TwinPongMessage
{
    public string Type { get; init; } = "pong";
    public long TimestampUtcMs { get; init; }
    public long ServerTimestampUtcMs { get; init; }
}

/// <summary>
/// WebSocket 雙向封包收發紀錄項目（供 UI 檢視 [WS TX] / [WS RX] 紀錄）。
/// </summary>
public sealed record TwinPacketLogEntry(
    DateTime TimestampUtc,
    string Direction,
    string ClientId,
    string MessageType,
    string Summary,
    string RawJson)
{
    public string FormatLine() =>
        $"[{TimestampUtc.ToLocalTime():HH:mm:ss.fff}] [WS {Direction}] ({ClientId}) {Summary}";

    public override string ToString() => FormatLine();
}
