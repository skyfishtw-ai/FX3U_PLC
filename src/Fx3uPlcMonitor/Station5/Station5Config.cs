namespace Fx3uPlcMonitor.Station5;

/// <summary>
/// 機電整合丙級第五題（顏色辨別與姿勢調整）X0~X17 與 Y0~Y17 接點索引常數定義。
/// 索引 0~7 對應 0~7，索引 8~15 對應 10~17。
/// </summary>
public static class Station5Io
{
    // INPUT (X0 ~ X17)
    public const int X0_TopCylUp = 0;         // a0: 頂料缸上端點
    public const int X1_HorizCylFront = 1;    // b1: 水平缸前端點
    public const int X2_HorizCylBack = 2;     // b0: 水平缸後端點
    public const int X3_VertCylDown = 3;      // c1: 垂直缸下端點
    public const int X4_VertCylUp = 4;        // c0: 垂直缸上端點
    public const int X5_Slot0 = 5;            // p0: 出料格位 0
    public const int X6_Slot1Or2 = 6;         // p1: 出料格位 1 或 2
    public const int X7_Slot3 = 7;            // p2: 出料格位 3
    public const int X10_Sensor0 = 8;         // s0: 三點組合判別 1（進料/特徵）
    public const int X11_Sensor1 = 9;         // s1: 三點組合判別 2（顏色）
    public const int X12_Sensor2 = 10;        // s2: 三點組合判別 3（姿勢）
    public const int X13_Cos1WorkMode = 11;   // COS1: 復歸模式(OFF)/工作模式(ON)
    public const int X14_Cos2Special = 12;    // COS2_L: 單一循環/指定功能
    public const int X15_Cos2Continuous = 13; // COS2_R: 單一循環/連續循環
    public const int X16_StartReset = 14;     // ST/RST: 啟動/復歸按鈕
    public const int X17_EmsNc = 15;          // EMS: 緊急停止開關(NC: 正常ON, 急停OFF)

    // OUTPUT (Y0 ~ Y17)
    public const int Y0_TopCylDown = 0;       // A: 頂料缸下降 (或雙線圈 A+)
    public const int Y1_HorizCylForward = 1;  // B+: 水平缸前進
    public const int Y2_HorizCylBackward = 2; // B-: 水平缸後退
    public const int Y3_VertCylDown = 3;      // C: 垂直缸下降 (或雙線圈 C+)
    public const int Y4_AuxTopUpOrFlip = 4;   // 預留: 頂料上升 A- 或姿勢翻轉缸
    public const int Y5_TrayForward = 5;      // R1: 整列盤馬達前進 M+
    public const int Y6_TrayBackward = 6;     // R2: 整列盤馬達後退 M-
    public const int Y7_AuxVertUpOrDivert = 7;// 預留: 垂直上升 C- 或分流缸
    public const int Y10_GripperClose = 8;    // D+: 夾爪閉合
    public const int Y11_GripperOpen = 9;     // D-: 夾爪打開
    public const int Y15_RedLight = 13;       // RL: 紅燈（運轉中）
    public const int Y16_YellowLight = 14;    // YL: 黃燈（復歸閃爍）
    public const int Y17_GreenLight = 15;     // GL: 綠燈（待機）
}

public enum WorkpieceClassification
{
    None,
    Good,
    PostureAdjust,
    Divert
}

public enum TargetTraySlot
{
    Slot0_P0,
    Slot1Or2_P1,
    Slot3_P2
}

public sealed record WorkpieceRule(
    int Code,
    bool HasWorkpiece,
    string ColorName,
    string PostureName,
    WorkpieceClassification Classification,
    TargetTraySlot TargetSlot);

/// <summary>
/// 第五題可調式點位與判別組態（包含 Y0/Y3 單雙線圈選項與 X10/X11/X12 三點組合真值表）。
/// </summary>
public sealed class Station5Config
{
    public bool UseDoubleSolenoidForA { get; set; }
    public bool UseDoubleSolenoidForC { get; set; }
    public bool UsePostureFlipOnY4 { get; set; }

    /// <summary>
    /// 是否於自動/復歸啟動時嚴格互鎖實體面板 COS1 (X13) 狀態。
    /// </summary>
    public bool RequirePanelCos1Interlock { get; set; } = true;

    public TimeSpan SensorSettleDelay { get; set; } = TimeSpan.FromMilliseconds(1200);
    public TimeSpan GripperActionDelay { get; set; } = TimeSpan.FromMilliseconds(1000);
    public TimeSpan PostureFlipDelay { get; set; } = TimeSpan.FromMilliseconds(800);
    public TimeSpan YellowBlinkHalfPeriod { get; set; } = TimeSpan.FromMilliseconds(500);

    public Dictionary<int, WorkpieceRule> Rules { get; } = CreateDefaultRules();

    public static Dictionary<int, WorkpieceRule> CreateDefaultRules()
    {
        return new Dictionary<int, WorkpieceRule>
        {
            [0b000] = new(0b000, false, "無工件", "無", WorkpieceClassification.None, TargetTraySlot.Slot0_P0),
            [0b001] = new(0b001, true, "白色", "正姿", WorkpieceClassification.Good, TargetTraySlot.Slot0_P0),
            [0b010] = new(0b010, true, "黑色", "正姿", WorkpieceClassification.Divert, TargetTraySlot.Slot3_P2),
            [0b011] = new(0b011, true, "白色", "反姿", WorkpieceClassification.PostureAdjust, TargetTraySlot.Slot1Or2_P1),
            [0b100] = new(0b100, true, "金屬/異色", "正姿", WorkpieceClassification.Divert, TargetTraySlot.Slot3_P2),
            [0b101] = new(0b101, true, "白色", "正姿", WorkpieceClassification.Good, TargetTraySlot.Slot0_P0),
            [0b110] = new(0b110, true, "黑色", "反姿", WorkpieceClassification.Divert, TargetTraySlot.Slot3_P2),
            [0b111] = new(0b111, true, "白色", "反姿", WorkpieceClassification.PostureAdjust, TargetTraySlot.Slot1Or2_P1)
        };
    }

    public static string GetSlotDisplayName(TargetTraySlot slot) => slot switch
    {
        TargetTraySlot.Slot0_P0 => "格位 0 (p0)",
        TargetTraySlot.Slot1Or2_P1 => "格位 1/2 (p1)",
        TargetTraySlot.Slot3_P2 => "格位 3 (p2)",
        _ => "-"
    };
}
