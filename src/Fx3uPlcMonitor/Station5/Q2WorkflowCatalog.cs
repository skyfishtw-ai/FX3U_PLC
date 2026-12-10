namespace Fx3uPlcMonitor.Station5;

public enum Q2WorkflowKind
{
    OriginReturn,
    SingleCycle,
    ContinuousCycle,
    SpecialSwap
}

public sealed record Q2WorkflowStepDefinition(
    int Order,
    Q2Phase Phase,
    string StepCode,
    string Title,
    string ActuatorsAndLights,
    string TransitionCondition);

/// <summary>
/// 條列機電整合丙級第五題四種模式（賦歸、單一、連續、指定）之完整動作步驟與條件對照。
/// </summary>
public static class Q2WorkflowCatalog
{
    private static readonly IReadOnlyList<Q2WorkflowStepDefinition> OriginReturnSteps =
    [
        new(1, Q2Phase.NeedsOriginReturn, "待復歸", "等待原點復歸啟動", "RL 滅、GL 滅；確認急停已解除", "COS1 切至復歸模式 (OFF)，按下 ST/RST (X16) 或介面原點復歸"),
        new(2, Q2Phase.Step23_ReturnOpenGripper, "Step 23", "原點復歸：夾爪打開與上升復歸", "Y0(A)=OFF、Y3(C)=OFF、Y11(D-)=ON、YL(Y16) 0.5s 閃爍", "延時 T3 (1.0s) 且 a0(X0)=ON、c0(X4)=ON"),
        new(3, Q2Phase.Step24_ReturnHorizBack, "Step 24", "原點復歸：水平缸縮回 B-", "Y11(D-)=OFF、Y2(B-)=ON、YL(Y16) 0.5s 閃爍", "水平缸後端點 b0(X2)=ON 到位"),
        new(4, Q2Phase.Step25_ReturnTrayHome, "Step 25", "原點復歸：整列盤退回格位 0", "Y2(B-)=OFF、Y6(R2+)=ON、YL(Y16) 0.5s 閃爍", "出料格位 0 感測 p0(X5)=ON 到位"),
        new(5, Q2Phase.Step26_ReturnComplete, "Step 26", "原點確認與指示燈切換", "Y6(R2+)=OFF、YL(Y16)=OFF、GL(Y17)=ON", "確認四軸原點 a0 && b0 && c0 && p0 全數到位"),
        new(6, Q2Phase.Step1_Standby, "Step 01", "原點待機完成", "GL(Y17)=ON、RL(Y15)=OFF、YL(Y16)=OFF", "可切至 COS1 工作模式啟動作業")
    ];

    private static readonly IReadOnlyList<Q2WorkflowStepDefinition> SingleCycleSteps =
        BuildAutoCycleSteps(Q2WorkflowKind.SingleCycle);

    private static readonly IReadOnlyList<Q2WorkflowStepDefinition> ContinuousCycleSteps =
        BuildAutoCycleSteps(Q2WorkflowKind.ContinuousCycle);

    private static readonly IReadOnlyList<Q2WorkflowStepDefinition> SpecialSwapSteps =
        BuildAutoCycleSteps(Q2WorkflowKind.SpecialSwap);

    public static IReadOnlyList<Q2WorkflowStepDefinition> GetSteps(Q2WorkflowKind kind) => kind switch
    {
        Q2WorkflowKind.OriginReturn => OriginReturnSteps,
        Q2WorkflowKind.SingleCycle => SingleCycleSteps,
        Q2WorkflowKind.ContinuousCycle => ContinuousCycleSteps,
        Q2WorkflowKind.SpecialSwap => SpecialSwapSteps,
        _ => SingleCycleSteps
    };

    public static Q2WorkflowKind ResolveActiveWorkflowKind(Q2Phase phase, Q2CycleMode activeMode)
    {
        if (phase is Q2Phase.NeedsOriginReturn
            or Q2Phase.Step23_ReturnOpenGripper
            or Q2Phase.Step24_ReturnHorizBack
            or Q2Phase.Step25_ReturnTrayHome
            or Q2Phase.Step26_ReturnComplete)
        {
            return Q2WorkflowKind.OriginReturn;
        }

        return activeMode switch
        {
            Q2CycleMode.ContinuousCycle => Q2WorkflowKind.ContinuousCycle,
            Q2CycleMode.SpecialSwap => Q2WorkflowKind.SpecialSwap,
            _ => Q2WorkflowKind.SingleCycle
        };
    }

    private static IReadOnlyList<Q2WorkflowStepDefinition> BuildAutoCycleSteps(Q2WorkflowKind kind)
    {
        string step9TrayRule = kind == Q2WorkflowKind.SpecialSwap
            ? "Y5(R1+)=ON（換位：圓鋁→p0格0、方塑→p1格2、方鋁→p2格3）"
            : "Y5(R1+)=ON（標準：圓鋁→p0格0、方塑→p2格3、方鋁→p1格2）";

        string step15Desc = kind switch
        {
            Q2WorkflowKind.SingleCycle => "更新良品/分流與格位計數；單一循環結束，RL 滅、GL 亮回到 Step 01",
            Q2WorkflowKind.ContinuousCycle => "更新計數；若有進料 s0 直接回 Step 02，否則進入等待進料（切回單一則停止）",
            Q2WorkflowKind.SpecialSwap => "更新換位計數；若有進料 s0 直接回 Step 02，否則進入等待進料（切回單一則停止）",
            _ => "更新計數"
        };

        var steps = new List<Q2WorkflowStepDefinition>
        {
            new(1, Q2Phase.Step1_Standby, "Step 01", "原點待機（工作模式準備）", "GL(Y17)=ON、RL(Y15)=OFF", "原點就緒 + 進料感測 s0/s1/s2 有工件 + COS1=ON + 按下啟動"),
            new(2, Q2Phase.Step2_TopDownAndClassify, "Step 02", "頂料缸下降 A / 料件判別", "GL=OFF、RL(Y15)=ON、Y0(A)=ON", "進料延時 T1 (1.2s) 完成並鎖存 s1/s2 工件種類與目標格位"),
            new(3, Q2Phase.Step3_TopUp, "Step 03", "頂料缸上升復歸", "Y0(A)=OFF", "頂料缸上端點 a0(X0)=ON 到位"),
            new(4, Q2Phase.Step4_HorizExtend, "Step 04", "水平缸前進 B+ 至取料位", "Y2(B-)=OFF、Y1(B+)=ON", "水平缸前端點 b1(X1)=ON 到位後停止 B+"),
            new(5, Q2Phase.Step5_VertDownPick, "Step 05", "垂直缸下降 C 準備夾取", "Y1(B+)=OFF、Y3(C)=ON", "垂直缸下端點 c1(X3)=ON 到位"),
            new(6, Q2Phase.Step6_GripperClose, "Step 06", "夾爪閉合 D+ 夾持工件", "Y11(D-)=OFF、Y10(D+)=ON", "計時 T2 (1.0s) 完成後停止 D+（雙線圈維持夾持）"),
            new(7, Q2Phase.Step7_VertUpPick, "Step 07", "垂直缸上升帶起工件", "Y10(D+)=OFF、Y3(C)=OFF", "垂直缸上端點 c0(X4)=ON 到位"),
            new(8, Q2Phase.Step8_HorizRetract, "Step 08", "水平缸後退 B- 移回中軸", "Y2(B-)=ON", "水平缸後端點 b0(X2)=ON 到位後停止 B-"),
            new(9, Q2Phase.Step9_TrayAdvance, "Step 09", "整列盤前進 R1+ 至目標格位", step9TrayRule, "目標格位感測器 (p0/p1/p2) 到位後停止 R1"),
            new(10, Q2Phase.Step10_VertDownPlace, "Step 10", "垂直缸下降 C 至出料格位", "Y5(R1+)=OFF、Y3(C)=ON", "垂直缸下端點 c1(X3)=ON 到位"),
            new(11, Q2Phase.Step11_GripperOpen, "Step 11", "夾爪打開 D- 釋放工件", "Y10(D+)=OFF、Y11(D-)=ON", "計時 T3 (1.0s) 完成後停止 D-"),
            new(12, Q2Phase.Step13_VertUpPlace, "Step 13", "垂直缸上升脫離格位", "Y11(D-)=OFF、Y3(C)=OFF", "垂直缸上端點 c0(X4)=ON 到位"),
            new(13, Q2Phase.Step14_TrayRetract, "Step 14", "整列盤後退 R2+ 回原點", "Y6(R2+)=ON", "格位 0 感測 p0(X5)=ON 到位後停止 R2"),
            new(14, Q2Phase.Step15_CompleteAndCount, "Step 15", "模式判別與計數統計", step15Desc, kind == Q2WorkflowKind.SingleCycle ? "返回 Step 01 原點待機" : "依進料感測續跑 Step 02 或進入等待進料")
        };

        if (kind is Q2WorkflowKind.ContinuousCycle or Q2WorkflowKind.SpecialSwap)
        {
            steps.Add(new(15, Q2Phase.Step15_WaitingNextFeed, "Step 15+", "連續/換位待機：等待下一工件", "RL(Y15)=ON、GL(Y17)=OFF", "偵測到下一進料 s0 進入 Step 02；或 COS2 切回單一回到 Step 01"));
        }

        return steps;
    }
}
