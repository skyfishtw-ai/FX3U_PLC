namespace Fx3uPlcMonitor.Station5;

public sealed record WorkpieceInfo(
    int Code,
    bool HasWorkpiece,
    string ColorName,
    string PostureName,
    WorkpieceClassification Classification,
    TargetTraySlot TargetSlot);

/// <summary>
/// 依據 X10 (s0)、X11 (s1)、X12 (s2) 三點感測器組合，判別工件顏色、姿勢狀態與良品/分流分類。
/// </summary>
public static class WorkpieceClassifier
{
    public static WorkpieceInfo Classify(ReadOnlySpan<bool> xStates, Station5Config config)
    {
        if (xStates.Length <= Station5Io.X12_Sensor2)
        {
            throw new ArgumentException("X 狀態陣列長度不足 16 點。", nameof(xStates));
        }

        return Classify(
            xStates[Station5Io.X10_Sensor0],
            xStates[Station5Io.X11_Sensor1],
            xStates[Station5Io.X12_Sensor2],
            config);
    }

    public static WorkpieceInfo Classify(bool s0, bool s1, bool s2, Station5Config config)
    {
        int code = (s0 ? 1 : 0) | (s1 ? 2 : 0) | (s2 ? 4 : 0);

        if (config.Rules.TryGetValue(code, out WorkpieceRule? rule))
        {
            return new WorkpieceInfo(
                rule.Code,
                rule.HasWorkpiece,
                rule.ColorName,
                rule.PostureName,
                rule.Classification,
                rule.TargetSlot);
        }

        return new WorkpieceInfo(code, false, "未定義", "未知", WorkpieceClassification.None, TargetTraySlot.Slot0_P0);
    }
}
