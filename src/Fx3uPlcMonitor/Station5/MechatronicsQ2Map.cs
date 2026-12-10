using System.Collections.ObjectModel;
using Fx3uPlcMonitor.Communication;

namespace Fx3uPlcMonitor.Station5;

/// <summary>
/// 單一 PLC I/O 點位的中繼描述資訊。
/// </summary>
public sealed record IoPointDescriptor(
    int Index,
    string PlcAddress,
    string HardwareSymbol,
    string ChineseName,
    bool IsAssigned);

/// <summary>
/// 機電整合丙級第二題（原第五題規格 E5：重量判別與整列分類）完整 X0~X17 與 Y0~Y17 點位常數與中文名稱對照表。
/// 線性索引 0~7 對應八進位 0~7，索引 8~15 對應八進位 10~17。
/// </summary>
public static class MechatronicsQ2Map
{
    // INPUT (X0 ~ X17)
    public const int X0_a0 = 0;       // a0: 頂料缸上端點
    public const int X1_b1 = 1;       // b1: 水平缸前端點
    public const int X2_b0 = 2;       // b0: 水平缸後端點
    public const int X3_c1 = 3;       // c1: 垂直缸下端點
    public const int X4_c0 = 4;       // c0: 垂直缸上端點
    public const int X5_p0 = 5;       // p0: 出料格位 0 感測器
    public const int X6_p1 = 6;       // p1: 出料格位 1 或 2 感測器
    public const int X7_p2 = 7;       // p2: 出料格位 3 感測器
    public const int X10_s0 = 8;      // s0: 重量判別模組進料感測器
    public const int X11_s1 = 9;      // s1: 重量判別感測器(上)*
    public const int X12_s2 = 10;     // s2: 重量判別感測器(下)*
    public const int X13_COS1 = 11;   // COS1: *復歸模式(OFF) / 工作模式(ON)
    public const int X14_COS2_L = 12; // COS2_L: *單一循環 / 指定功能(換位)
    public const int X15_COS2_R = 13; // COS2_R: *單一循環 / 連續循環
    public const int X16_ST_RST = 14; // ST/RST: 啟動鈕 / 復歸鈕
    public const int X17_EMS = 15;    // EMS: 緊急停止開關(NC: 正常ON, 觸發OFF)

    // OUTPUT (Y0 ~ Y17)
    public const int Y0_A = 0;        // A: 頂料缸下降
    public const int Y1_BPlus = 1;    // B+: 水平缸前進
    public const int Y2_BMinus = 2;   // B-: 水平缸後退
    public const int Y3_C = 3;        // C: 垂直缸下降
    public const int Y4_Reserved = 4; // 保留
    public const int Y5_R1 = 5;       // R1: 整列盤馬達前進 M+
    public const int Y6_R2 = 6;       // R2: 整列盤馬達後退 M-
    public const int Y7_Reserved = 7; // 保留
    public const int Y10_DPlus = 8;   // D+: 夾爪閉合
    public const int Y11_DMinus = 9;  // D-: 夾爪打開
    public const int Y12_Reserved = 10;
    public const int Y13_Reserved = 11;
    public const int Y14_Reserved = 12;
    public const int Y15_RL = 13;     // RL: 紅燈（運轉燈）
    public const int Y16_YL = 14;     // YL: 黃燈（復歸燈）
    public const int Y17_GL = 15;     // GL: 綠燈（待機燈）

    /// <summary>
    /// X0 ~ X17 完整點位對照清單（共 16 點）。
    /// </summary>
    public static IReadOnlyList<IoPointDescriptor> Inputs { get; } = Array.AsReadOnly(
    [
        new IoPointDescriptor(X0_a0, "X0", "a0", "頂料缸上端點", true),
        new IoPointDescriptor(X1_b1, "X1", "b1", "水平缸前端點", true),
        new IoPointDescriptor(X2_b0, "X2", "b0", "水平缸後端點", true),
        new IoPointDescriptor(X3_c1, "X3", "c1", "垂直缸下端點", true),
        new IoPointDescriptor(X4_c0, "X4", "c0", "垂直缸上端點", true),
        new IoPointDescriptor(X5_p0, "X5", "p0", "出料格位 0 感測器", true),
        new IoPointDescriptor(X6_p1, "X6", "p1", "出料格位 1 或 2 感測器", true),
        new IoPointDescriptor(X7_p2, "X7", "p2", "出料格位 3 感測器", true),
        new IoPointDescriptor(X10_s0, "X10", "s0", "重量判別模組進料感測器", true),
        new IoPointDescriptor(X11_s1, "X11", "s1", "重量判別感測器(上)*", true),
        new IoPointDescriptor(X12_s2, "X12", "s2", "重量判別感測器(下)*", true),
        new IoPointDescriptor(X13_COS1, "X13", "COS1", "復歸模式/工作模式", true),
        new IoPointDescriptor(X14_COS2_L, "X14", "COS2_L", "單一循環/指定功能", true),
        new IoPointDescriptor(X15_COS2_R, "X15", "COS2_R", "單一循環/連續循環", true),
        new IoPointDescriptor(X16_ST_RST, "X16", "ST/RST", "啟動鈕/復歸鈕", true),
        new IoPointDescriptor(X17_EMS, "X17", "EMS(NC)", "緊急停止開關(NC)", true)
    ]);

    /// <summary>
    /// Y0 ~ Y17 完整點位對照清單（共 16 點）。
    /// </summary>
    public static IReadOnlyList<IoPointDescriptor> Outputs { get; } = Array.AsReadOnly(
    [
        new IoPointDescriptor(Y0_A, "Y0", "A", "頂料缸下降", true),
        new IoPointDescriptor(Y1_BPlus, "Y1", "B+", "水平缸前進", true),
        new IoPointDescriptor(Y2_BMinus, "Y2", "B-", "水平缸後退", true),
        new IoPointDescriptor(Y3_C, "Y3", "C", "垂直缸下降", true),
        new IoPointDescriptor(Y4_Reserved, "Y4", "", "保留", false),
        new IoPointDescriptor(Y5_R1, "Y5", "R1", "整列盤馬達前進 M+", true),
        new IoPointDescriptor(Y6_R2, "Y6", "R2", "整列盤馬達後退 M-", true),
        new IoPointDescriptor(Y7_Reserved, "Y7", "", "保留", false),
        new IoPointDescriptor(Y10_DPlus, "Y10", "D+", "夾爪閉合", true),
        new IoPointDescriptor(Y11_DMinus, "Y11", "D-", "夾爪打開", true),
        new IoPointDescriptor(Y12_Reserved, "Y12", "", "保留", false),
        new IoPointDescriptor(Y13_Reserved, "Y13", "", "保留", false),
        new IoPointDescriptor(Y14_Reserved, "Y14", "", "保留", false),
        new IoPointDescriptor(Y15_RL, "Y15", "RL", "紅燈（運轉燈）", true),
        new IoPointDescriptor(Y16_YL, "Y16", "YL", "黃燈（復歸燈）", true),
        new IoPointDescriptor(Y17_GL, "Y17", "GL", "綠燈（待機燈）", true)
    ]);

    public static IReadOnlyDictionary<int, IoPointDescriptor> InputByIndex { get; } =
        new ReadOnlyDictionary<int, IoPointDescriptor>(Inputs.ToDictionary(p => p.Index));

    public static IReadOnlyDictionary<int, IoPointDescriptor> OutputByIndex { get; } =
        new ReadOnlyDictionary<int, IoPointDescriptor>(Outputs.ToDictionary(p => p.Index));

    public static IoPointDescriptor GetInputDescriptor(int pointIndex)
    {
        ValidatePointIndex(pointIndex);
        return Inputs[pointIndex];
    }

    public static IoPointDescriptor GetOutputDescriptor(int pointIndex)
    {
        ValidatePointIndex(pointIndex);
        return Outputs[pointIndex];
    }

    public static string GetInputName(int pointIndex) => GetInputDescriptor(pointIndex).ChineseName;

    public static string GetOutputName(int pointIndex) => GetOutputDescriptor(pointIndex).ChineseName;

    public static string GetInputSymbol(int pointIndex) => GetInputDescriptor(pointIndex).HardwareSymbol;

    public static string GetOutputSymbol(int pointIndex) => GetOutputDescriptor(pointIndex).HardwareSymbol;

    public static bool IsOutputAssigned(int pointIndex) => GetOutputDescriptor(pointIndex).IsAssigned;

    public static string GetInputDisplayLabel(int pointIndex)
    {
        IoPointDescriptor d = GetInputDescriptor(pointIndex);
        return $"{d.PlcAddress} ({d.HardwareSymbol}) {d.ChineseName}";
    }

    public static string GetOutputDisplayLabel(int pointIndex)
    {
        IoPointDescriptor d = GetOutputDescriptor(pointIndex);
        return d.IsAssigned
            ? $"{d.PlcAddress} ({d.HardwareSymbol}) {d.ChineseName}"
            : $"{d.PlcAddress} ({d.ChineseName})";
    }

    private static void ValidatePointIndex(int pointIndex)
    {
        if (pointIndex is < 0 or >= Fx3uProtocol.PointCount)
        {
            throw new ArgumentOutOfRangeException(nameof(pointIndex), pointIndex, "點位索引必須介於 0 到 15 之間。");
        }
    }
}
