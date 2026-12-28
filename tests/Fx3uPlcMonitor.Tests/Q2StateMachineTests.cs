using Fx3uPlcMonitor.Communication;
using Fx3uPlcMonitor.Station5;
using Xunit;

namespace Fx3uPlcMonitor.Tests;

public class Q2StateMachineTests
{
    private static Q2Config CreateFastConfig() => new()
    {
        RequirePanelCos1Interlock = true,
        RequirePanelCos2Interlock = false,
        SensorSettleDelay = TimeSpan.FromMilliseconds(80),
        GripperActionDelay = TimeSpan.FromMilliseconds(80),
        YellowBlinkHalfPeriod = TimeSpan.FromMilliseconds(500)
    };

    private static void ApplyCommands(MockFx3uClient sim, IReadOnlyList<YOutputCommand> commands)
    {
        foreach (YOutputCommand cmd in commands)
        {
            sim.ForceY(cmd.PointIndex, cmd.TurnOn);
        }
    }

    private static DateTime RunSimulationUntil(
        MockFx3uClient sim,
        Q2StateMachine sm,
        DateTime startTime,
        Func<bool> stopCondition,
        TimeSpan? stepInterval = null,
        int maxSteps = 120,
        Action<Q2StateMachine, bool[], bool[]>? onAfterStep = null)
    {
        DateTime now = startTime;
        TimeSpan dt = stepInterval ?? TimeSpan.FromMilliseconds(40);

        for (int step = 0; step < maxSteps; step++)
        {
            now = now.Add(dt);
            bool[] x = sim.ReadX0ToX17();
            bool[] y = sim.ReadY0ToY17();
            IReadOnlyList<YOutputCommand> cmds = sm.Update(x, y, now);
            ApplyCommands(sim, cmds);

            if (onAfterStep is not null)
            {
                onAfterStep(sm, x, sim.ReadY0ToY17());
            }

            if (stopCondition())
            {
                return now;
            }
        }

        throw new TimeoutException($"模擬流程未於 {maxSteps} 步內達成條件，目前階段：{sm.Phase}");
    }

    private static DateTime PerformOriginReturn(
        MockFx3uClient sim,
        Q2StateMachine sm,
        DateTime startTime)
    {
        sim.SetCos1WorkMode(false);
        bool[] x = sim.ReadX0ToX17();
        Station5CommandResult res = sm.RequestOriginReturn(x, startTime);
        Assert.True(res.Accepted, res.Message);

        return RunSimulationUntil(
            sim,
            sm,
            startTime,
            () => sm.Phase == Q2Phase.Step1_Standby);
    }

    [Fact]
    public void MechatronicsQ2Map_ConstantsAndDescriptors_MatchE5Spec()
    {
        Assert.Equal(16, MechatronicsQ2Map.Inputs.Count);
        Assert.Equal(16, MechatronicsQ2Map.Outputs.Count);

        Assert.Equal(0, MechatronicsQ2Map.X0_a0);
        Assert.Equal(5, MechatronicsQ2Map.X5_p0);
        Assert.Equal(6, MechatronicsQ2Map.X6_p1);
        Assert.Equal(7, MechatronicsQ2Map.X7_p2);
        Assert.Equal(8, MechatronicsQ2Map.X10_s0);
        Assert.Equal(9, MechatronicsQ2Map.X11_s1);
        Assert.Equal(10, MechatronicsQ2Map.X12_s2);
        Assert.Equal(11, MechatronicsQ2Map.X13_COS1);
        Assert.Equal(12, MechatronicsQ2Map.X14_COS2_L);
        Assert.Equal(13, MechatronicsQ2Map.X15_COS2_R);
        Assert.Equal(14, MechatronicsQ2Map.X16_ST_RST);
        Assert.Equal(15, MechatronicsQ2Map.X17_EMS);

        Assert.Equal(0, MechatronicsQ2Map.Y0_A);
        Assert.Equal(3, MechatronicsQ2Map.Y3_C);
        Assert.Equal(5, MechatronicsQ2Map.Y5_R1);
        Assert.Equal(6, MechatronicsQ2Map.Y6_R2);
        Assert.Equal(8, MechatronicsQ2Map.Y10_DPlus);
        Assert.Equal(9, MechatronicsQ2Map.Y11_DMinus);
        Assert.Equal(13, MechatronicsQ2Map.Y15_RL);
        Assert.Equal(14, MechatronicsQ2Map.Y16_YL);
        Assert.Equal(15, MechatronicsQ2Map.Y17_GL);

        Assert.True(MechatronicsQ2Map.IsOutputAssigned(MechatronicsQ2Map.Y0_A));
        Assert.False(MechatronicsQ2Map.IsOutputAssigned(MechatronicsQ2Map.Y4_Reserved));
        Assert.False(MechatronicsQ2Map.IsOutputAssigned(MechatronicsQ2Map.Y7_Reserved));
        Assert.False(MechatronicsQ2Map.IsOutputAssigned(MechatronicsQ2Map.Y12_Reserved));
        Assert.Equal("EMS(NC)", MechatronicsQ2Map.GetInputSymbol(MechatronicsQ2Map.X17_EMS));
    }

    [Theory]
    [InlineData(false, false, false, Q2WorkpieceType.None, false, false, "無工件", Q2TargetSlot.Slot0_P0)]
    [InlineData(true, false, false, Q2WorkpieceType.None, false, true, "待判別工件", Q2TargetSlot.Slot0_P0)]
    [InlineData(true, true, false, Q2WorkpieceType.RoundAluminum, true, true, "圓形鋁料", Q2TargetSlot.Slot0_P0)]
    [InlineData(true, true, true, Q2WorkpieceType.SquarePlastic, true, true, "方形塑料", Q2TargetSlot.Slot3_P2)]
    [InlineData(true, false, true, Q2WorkpieceType.SquareAluminum, true, true, "方形鋁料", Q2TargetSlot.Slot2_P1)]
    public void Q2WorkpieceClassifier_S0S1S2Combinations_ClassifyMaterialWeightAndDefaultSlot(
        bool s0,
        bool s1,
        bool s2,
        Q2WorkpieceType expectedType,
        bool expectedHasWorkpiece,
        bool expectedHasFeedSensor,
        string expectedMaterialName,
        Q2TargetSlot expectedDefaultSlot)
    {
        Q2WorkpieceInfo info = Q2WorkpieceClassifier.Classify(s0, s1, s2);

        Assert.Equal(expectedType, info.WorkpieceType);
        Assert.Equal(expectedHasWorkpiece, info.HasWorkpiece);
        Assert.Equal(expectedHasFeedSensor, info.HasFeedSensor);
        Assert.Equal(expectedMaterialName, info.MaterialName);
        Assert.Equal(expectedDefaultSlot, info.DefaultSlot);

        if (expectedHasWorkpiece)
        {
            Q2WorkpieceInfo twoArgInfo = Q2WorkpieceClassifier.Classify(s1, s2);
            Assert.Equal(expectedType, twoArgInfo.WorkpieceType);
            Assert.Equal(expectedDefaultSlot, twoArgInfo.DefaultSlot);
        }
    }

    [Theory]
    [InlineData(Q2WorkpieceType.RoundAluminum, Q2CycleMode.SingleCycle, Q2TargetSlot.Slot0_P0)]
    [InlineData(Q2WorkpieceType.RoundAluminum, Q2CycleMode.ContinuousCycle, Q2TargetSlot.Slot0_P0)]
    [InlineData(Q2WorkpieceType.RoundAluminum, Q2CycleMode.SpecialSwap, Q2TargetSlot.Slot0_P0)]
    [InlineData(Q2WorkpieceType.SquarePlastic, Q2CycleMode.SingleCycle, Q2TargetSlot.Slot3_P2)]
    [InlineData(Q2WorkpieceType.SquarePlastic, Q2CycleMode.ContinuousCycle, Q2TargetSlot.Slot3_P2)]
    [InlineData(Q2WorkpieceType.SquarePlastic, Q2CycleMode.SpecialSwap, Q2TargetSlot.Slot2_P1)]
    [InlineData(Q2WorkpieceType.SquareAluminum, Q2CycleMode.SingleCycle, Q2TargetSlot.Slot2_P1)]
    [InlineData(Q2WorkpieceType.SquareAluminum, Q2CycleMode.ContinuousCycle, Q2TargetSlot.Slot2_P1)]
    [InlineData(Q2WorkpieceType.SquareAluminum, Q2CycleMode.SpecialSwap, Q2TargetSlot.Slot3_P2)]
    public void ResolveTargetSlot_NormalAndSpecialSwapModes_MapsExpectedSlot(
        Q2WorkpieceType workpieceType,
        Q2CycleMode mode,
        Q2TargetSlot expectedSlot)
    {
        Assert.Equal(expectedSlot, Q2StateMachine.ResolveTargetSlot(workpieceType, mode));
    }

    [Fact]
    public void MockFx3uClient_InsertThreeWorkpiecesAndPhysicsLinkage_UpdatesSensorsAndLimits()
    {
        using var sim = new MockFx3uClient();
        sim.Connect("MOCK");

        Assert.True(sim.IsConnected);
        Assert.Equal(0, sim.TrayPositionIndex);
        Assert.Equal(Q2TargetSlot.Slot0_P0, sim.CurrentTraySlot);
        Assert.False(sim.IsGripperClosed);

        bool[] initX = sim.ReadX0ToX17();
        Assert.True(initX[MechatronicsQ2Map.X0_a0]);
        Assert.True(initX[MechatronicsQ2Map.X2_b0]);
        Assert.True(initX[MechatronicsQ2Map.X4_c0]);
        Assert.True(initX[MechatronicsQ2Map.X5_p0]);
        Assert.True(initX[MechatronicsQ2Map.X13_COS1]);
        Assert.True(initX[MechatronicsQ2Map.X17_EMS]);

        // 1. 投入三種工件驗證 s0/s1/s2 感測器組合
        sim.InsertTestWorkpiece(Q2WorkpieceType.RoundAluminum);
        bool[] roundX = sim.ReadX0ToX17();
        Assert.True(roundX[MechatronicsQ2Map.X10_s0]);
        Assert.True(roundX[MechatronicsQ2Map.X11_s1]);
        Assert.False(roundX[MechatronicsQ2Map.X12_s2]);

        sim.InsertTestWorkpiece(Q2WorkpieceType.SquarePlastic);
        bool[] plasticX = sim.ReadX0ToX17();
        Assert.True(plasticX[MechatronicsQ2Map.X10_s0]);
        Assert.True(plasticX[MechatronicsQ2Map.X11_s1]);
        Assert.True(plasticX[MechatronicsQ2Map.X12_s2]);

        sim.InsertTestWorkpiece(Q2WorkpieceType.SquareAluminum);
        bool[] squareAlX = sim.ReadX0ToX17();
        Assert.True(squareAlX[MechatronicsQ2Map.X10_s0]);
        Assert.False(squareAlX[MechatronicsQ2Map.X11_s1]);
        Assert.True(squareAlX[MechatronicsQ2Map.X12_s2]);

        // 2. 頂料缸 A 與水平缸 B、垂直缸 C 極限聯動
        sim.ForceY(MechatronicsQ2Map.Y0_A, true);
        Assert.False(sim.ReadX0ToX17()[MechatronicsQ2Map.X0_a0]);
        sim.ForceY(MechatronicsQ2Map.Y0_A, false);
        Assert.True(sim.ReadX0ToX17()[MechatronicsQ2Map.X0_a0]);

        sim.ForceY(MechatronicsQ2Map.Y1_BPlus, true);
        bool[] extendedX = sim.ReadX0ToX17();
        Assert.True(extendedX[MechatronicsQ2Map.X1_b1]);
        Assert.False(extendedX[MechatronicsQ2Map.X2_b0]);

        sim.ForceY(MechatronicsQ2Map.Y3_C, true);
        bool[] downX = sim.ReadX0ToX17();
        Assert.True(downX[MechatronicsQ2Map.X3_c1]);
        Assert.False(downX[MechatronicsQ2Map.X4_c0]);

        // 3. 夾爪閉合後上升回 c0：雙線圈斷電仍維持夾持，且自動清除進料感測器
        sim.ForceY(MechatronicsQ2Map.Y10_DPlus, true);
        Assert.True(sim.IsGripperClosed);
        sim.ForceY(MechatronicsQ2Map.Y10_DPlus, false);
        Assert.True(sim.IsGripperClosed);

        sim.ForceY(MechatronicsQ2Map.Y3_C, false);
        bool[] pickedUpX = sim.ReadX0ToX17();
        Assert.True(pickedUpX[MechatronicsQ2Map.X4_c0]);
        Assert.False(pickedUpX[MechatronicsQ2Map.X10_s0]);
        Assert.False(pickedUpX[MechatronicsQ2Map.X11_s1]);
        Assert.False(pickedUpX[MechatronicsQ2Map.X12_s2]);

        // 4. 整列盤 R1 前進與 R2 後退之格位極限聯動 (p0 -> p1 -> p2 -> p1 -> p0)
        sim.ForceY(MechatronicsQ2Map.Y5_R1, true);
        bool[] slot2X = sim.ReadX0ToX17();
        Assert.Equal(1, sim.TrayPositionIndex);
        Assert.Equal(Q2TargetSlot.Slot2_P1, sim.CurrentTraySlot);
        Assert.False(slot2X[MechatronicsQ2Map.X5_p0]);
        Assert.True(slot2X[MechatronicsQ2Map.X6_p1]);
        Assert.False(slot2X[MechatronicsQ2Map.X7_p2]);

        bool[] slot3X = sim.ReadX0ToX17();
        Assert.Equal(2, sim.TrayPositionIndex);
        Assert.Equal(Q2TargetSlot.Slot3_P2, sim.CurrentTraySlot);
        Assert.False(slot3X[MechatronicsQ2Map.X6_p1]);
        Assert.True(slot3X[MechatronicsQ2Map.X7_p2]);

        sim.ForceY(MechatronicsQ2Map.Y5_R1, false);
        sim.ForceY(MechatronicsQ2Map.Y6_R2, true);
        Assert.True(sim.ReadX0ToX17()[MechatronicsQ2Map.X6_p1]);
        Assert.True(sim.ReadX0ToX17()[MechatronicsQ2Map.X5_p0]);
        Assert.Equal(0, sim.TrayPositionIndex);
        Assert.Equal(Q2TargetSlot.Slot0_P0, sim.CurrentTraySlot);
    }

    [Fact]
    public void AutoSingleCycle_ThreeWorkpieces_RoutesToExpectedSlotsAndCountsCorrectly()
    {
        using var sim = new MockFx3uClient();
        sim.Connect("MOCK");
        var sm = new Q2StateMachine(CreateFastConfig());
        DateTime now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

        now = PerformOriginReturn(sim, sm, now);
        Assert.True(sm.HasCompletedOriginReturn);
        Assert.True(sim.ReadY0ToY17()[MechatronicsQ2Map.Y17_GL]);

        sim.SetCos1WorkMode(true);
        sim.SetCos2Mode(Q2CycleMode.SingleCycle);

        // 1. 圓形鋁料(輕) s1=1, s2=0 -> 格位 0 (p0)
        sim.InsertTestWorkpiece(Q2WorkpieceType.RoundAluminum);
        Q2TargetSlot? roundPlacedSlot = null;
        Assert.True(sm.RequestStartAuto(Q2CycleMode.SingleCycle, sim.ReadX0ToX17(), now).Accepted);
        now = RunSimulationUntil(
            sim,
            sm,
            now,
            () => sm.Phase == Q2Phase.Step1_Standby,
            onAfterStep: (state, _, _) =>
            {
                if (state.Phase == Q2Phase.Step10_VertDownPlace)
                {
                    roundPlacedSlot = sim.CurrentTraySlot;
                }
            });
        Assert.Equal(Q2TargetSlot.Slot0_P0, roundPlacedSlot);
        Assert.Equal(1, sm.GoodCount);
        Assert.Equal(0, sm.DivertCount);
        Assert.Equal(1, sm.Slot0Count);
        Assert.Equal(1, sm.RoundAluminumCount);

        // 2. 方形塑料(中) s1=1, s2=1 -> 格位 3 (p2)
        sim.InsertTestWorkpiece(Q2WorkpieceType.SquarePlastic);
        Q2TargetSlot? plasticPlacedSlot = null;
        Assert.True(sm.RequestStartAuto(Q2CycleMode.SingleCycle, sim.ReadX0ToX17(), now).Accepted);
        now = RunSimulationUntil(
            sim,
            sm,
            now,
            () => sm.Phase == Q2Phase.Step1_Standby,
            onAfterStep: (state, _, _) =>
            {
                if (state.Phase == Q2Phase.Step10_VertDownPlace)
                {
                    plasticPlacedSlot = sim.CurrentTraySlot;
                }
            });
        Assert.Equal(Q2TargetSlot.Slot3_P2, plasticPlacedSlot);
        Assert.Equal(1, sm.GoodCount);
        Assert.Equal(1, sm.DivertCount);
        Assert.Equal(1, sm.Slot3Count);
        Assert.Equal(1, sm.SquarePlasticCount);

        // 3. 方形鋁料(重) s1=0, s2=1 -> 格位 2 (p1)
        sim.InsertTestWorkpiece(Q2WorkpieceType.SquareAluminum);
        Q2TargetSlot? squareAlPlacedSlot = null;
        Assert.True(sm.RequestStartAuto(Q2CycleMode.SingleCycle, sim.ReadX0ToX17(), now).Accepted);
        RunSimulationUntil(
            sim,
            sm,
            now,
            () => sm.Phase == Q2Phase.Step1_Standby,
            onAfterStep: (state, _, _) =>
            {
                if (state.Phase == Q2Phase.Step10_VertDownPlace)
                {
                    squareAlPlacedSlot = sim.CurrentTraySlot;
                }
            });
        Assert.Equal(Q2TargetSlot.Slot2_P1, squareAlPlacedSlot);
        Assert.Equal(1, sm.GoodCount);
        Assert.Equal(2, sm.DivertCount);
        Assert.Equal(1, sm.Slot0Count);
        Assert.Equal(1, sm.Slot2Count);
        Assert.Equal(1, sm.Slot3Count);
        Assert.Equal(1, sm.RoundAluminumCount);
        Assert.Equal(1, sm.SquarePlasticCount);
        Assert.Equal(1, sm.SquareAluminumCount);
        Assert.Equal(3, sm.TotalProcessedCount);
    }

    [Fact]
    public void AutoSpecialSwapMode_SwapsSquarePlasticAndSquareAluminumSlotsAndStopsWhenSwitchedToSingle()
    {
        using var sim = new MockFx3uClient();
        sim.Connect("MOCK");
        var sm = new Q2StateMachine(CreateFastConfig());
        DateTime now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

        now = PerformOriginReturn(sim, sm, now);

        sim.SetCos1WorkMode(true);
        sim.SetCos2Mode(Q2CycleMode.SpecialSwap);

        // 換位模式：方形塑料 -> 格位 2 (p1)
        sim.InsertTestWorkpiece(Q2WorkpieceType.SquarePlastic);
        Q2TargetSlot? plasticSwapSlot = null;
        Assert.True(sm.RequestStartAuto(Q2CycleMode.SpecialSwap, sim.ReadX0ToX17(), now).Accepted);
        now = RunSimulationUntil(
            sim,
            sm,
            now,
            () => sm.Phase == Q2Phase.Step15_WaitingNextFeed,
            onAfterStep: (state, _, _) =>
            {
                if (state.Phase == Q2Phase.Step10_VertDownPlace)
                {
                    plasticSwapSlot = sim.CurrentTraySlot;
                }
            });
        Assert.Equal(Q2TargetSlot.Slot2_P1, plasticSwapSlot);
        Assert.Equal(1, sm.Slot2Count);
        Assert.Equal(0, sm.Slot3Count);
        Assert.Equal(1, sm.SquarePlasticCount);

        // 連續待機中投入方形鋁料 -> 換位至格位 3 (p2)
        sim.InsertTestWorkpiece(Q2WorkpieceType.SquareAluminum);
        Q2TargetSlot? squareAlSwapSlot = null;
        now = RunSimulationUntil(
            sim,
            sm,
            now,
            () => sm.Phase == Q2Phase.Step15_WaitingNextFeed,
            onAfterStep: (state, _, _) =>
            {
                if (state.Phase == Q2Phase.Step10_VertDownPlace)
                {
                    squareAlSwapSlot = sim.CurrentTraySlot;
                }
            });
        Assert.Equal(Q2TargetSlot.Slot3_P2, squareAlSwapSlot);
        Assert.Equal(1, sm.Slot2Count);
        Assert.Equal(1, sm.Slot3Count);
        Assert.Equal(2, sm.DivertCount);
        Assert.Equal(1, sm.SquareAluminumCount);

        // 切回 COS2 單一循環中位 -> 回到 Step1_Standby
        sim.SetCos2Mode(Q2CycleMode.SingleCycle);
        RunSimulationUntil(sim, sm, now, () => sm.Phase == Q2Phase.Step1_Standby);
        bool[] finalY = sim.ReadY0ToY17();
        Assert.False(finalY[MechatronicsQ2Map.Y15_RL]);
        Assert.True(finalY[MechatronicsQ2Map.Y17_GL]);
    }

    [Fact]
    public void PhysicalEms_InterruptsRunningCycle_CutsOutputsKeepsGripperClosedAndRequiresOriginReturn()
    {
        using var sim = new MockFx3uClient();
        sim.Connect("MOCK");
        var sm = new Q2StateMachine(CreateFastConfig());
        DateTime now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

        now = PerformOriginReturn(sim, sm, now);

        sim.SetCos1WorkMode(true);
        sim.SetCos2Mode(Q2CycleMode.SingleCycle);
        sim.InsertTestWorkpiece(Q2WorkpieceType.SquarePlastic);
        Assert.True(sm.RequestStartAuto(Q2CycleMode.SingleCycle, sim.ReadX0ToX17(), now).Accepted);

        // 運轉至 Step9_TrayAdvance 且整列盤馬達 R1 正在前進、夾爪夾持閉合中
        now = RunSimulationUntil(
            sim,
            sm,
            now,
            () => sm.Phase == Q2Phase.Step9_TrayAdvance && sim.ReadY0ToY17()[MechatronicsQ2Map.Y5_R1]);

        Assert.True(sm.IsGripperClosed);
        Assert.True(sim.IsGripperClosed);
        Assert.True(sim.ReadY0ToY17()[MechatronicsQ2Map.Y5_R1]);
        Assert.True(sim.ReadY0ToY17()[MechatronicsQ2Map.Y15_RL]);

        // 1. 觸發實體急停 X17 (NC) = OFF
        sim.SetEmsNormal(false);
        now = now.AddMilliseconds(40);
        IReadOnlyList<YOutputCommand> emsCmds = sm.Update(sim.ReadX0ToX17(), sim.ReadY0ToY17(), now);
        ApplyCommands(sim, emsCmds);

        Assert.True(sm.IsEmergencyActive);
        Assert.True(sm.PhysicalEmsTripped);
        Assert.Equal(Q2Phase.Step22_EmergencyStop, sm.Phase);
        Assert.False(sm.HasCompletedOriginReturn);

        // 馬達、下降閥、所有氣壓缸與指示燈切斷，夾爪雙線圈亦切斷但維持夾持不可掉落
        bool[] yDuringEms = sim.ReadY0ToY17();
        Assert.False(yDuringEms[MechatronicsQ2Map.Y0_A]);
        Assert.False(yDuringEms[MechatronicsQ2Map.Y1_BPlus]);
        Assert.False(yDuringEms[MechatronicsQ2Map.Y2_BMinus]);
        Assert.False(yDuringEms[MechatronicsQ2Map.Y3_C]);
        Assert.False(yDuringEms[MechatronicsQ2Map.Y5_R1]);
        Assert.False(yDuringEms[MechatronicsQ2Map.Y6_R2]);
        Assert.False(yDuringEms[MechatronicsQ2Map.Y10_DPlus]);
        Assert.False(yDuringEms[MechatronicsQ2Map.Y11_DMinus]);
        Assert.False(yDuringEms[MechatronicsQ2Map.Y15_RL]);
        Assert.False(yDuringEms[MechatronicsQ2Map.Y16_YL]);
        Assert.False(yDuringEms[MechatronicsQ2Map.Y17_GL]);

        Assert.True(sm.IsGripperClosed);
        Assert.True(sim.IsGripperClosed);
        Assert.Contains("夾爪維持夾持", sm.PostureStatusText);

        // 2. 未解除急停前：RequestOriginReturn / RequestStartAuto / 手動輸出 / 面板 ST_RST 皆無效
        bool[] xEms = sim.ReadX0ToX17();
        Assert.False(sm.RequestOriginReturn(xEms, now).Accepted);
        Assert.False(sm.RequestStartAuto(Q2CycleMode.SingleCycle, xEms, now).Accepted);
        Assert.False(sm.RequestManualMode(xEms, now).Accepted);
        Assert.False(sm.RequestManualOutput(MechatronicsQ2Map.Y5_R1, true, xEms, yDuringEms, now).Accepted);
        Assert.False(sm.RequestManualOutput(MechatronicsQ2Map.Y11_DMinus, true, xEms, yDuringEms, now).Accepted);

        // 面板 ST/RST 上升緣（分別測試復歸與工作位置）均不可解除或啟動
        sim.SetCos1WorkMode(false);
        sim.SetStartResetButton(true);
        now = now.AddMilliseconds(40);
        sm.Update(sim.ReadX0ToX17(), sim.ReadY0ToY17(), now);
        Assert.Equal(Q2Phase.Step22_EmergencyStop, sm.Phase);
        sim.SetStartResetButton(false);
        now = now.AddMilliseconds(40);
        sm.Update(sim.ReadX0ToX17(), sim.ReadY0ToY17(), now);

        sim.SetCos1WorkMode(true);
        sim.SetStartResetButton(true);
        now = now.AddMilliseconds(40);
        sm.Update(sim.ReadX0ToX17(), sim.ReadY0ToY17(), now);
        Assert.Equal(Q2Phase.Step22_EmergencyStop, sm.Phase);
        sim.SetStartResetButton(false);
        now = now.AddMilliseconds(40);
        sm.Update(sim.ReadX0ToX17(), sim.ReadY0ToY17(), now);

        // 3. 解除實體急停 X17 = ON -> 進入 NeedsOriginReturn，仍保持夾持，未復歸前不可啟動自動
        sim.SetEmsNormal(true);
        now = now.AddMilliseconds(40);
        ApplyCommands(sim, sm.Update(sim.ReadX0ToX17(), sim.ReadY0ToY17(), now));

        Assert.False(sm.IsEmergencyActive);
        Assert.Equal(Q2Phase.NeedsOriginReturn, sm.Phase);
        Assert.False(sm.HasCompletedOriginReturn);
        Assert.True(sm.IsGripperClosed);
        Assert.True(sim.IsGripperClosed);

        Assert.False(sm.RequestStartAuto(Q2CycleMode.SingleCycle, sim.ReadX0ToX17(), now).Accepted);

        // 面板在 COS1=工作模式按 ST/RST 亦無法啟動自動
        sim.SetStartResetButton(true);
        now = now.AddMilliseconds(40);
        sm.Update(sim.ReadX0ToX17(), sim.ReadY0ToY17(), now);
        Assert.Equal(Q2Phase.NeedsOriginReturn, sm.Phase);
        sim.SetStartResetButton(false);
        now = now.AddMilliseconds(40);
        sm.Update(sim.ReadX0ToX17(), sim.ReadY0ToY17(), now);

        // 4. 切至復歸模式完成原點復歸（打開夾爪 -> 退回 p0），始可重啟自動循環
        now = PerformOriginReturn(sim, sm, now);
        Assert.True(sm.HasCompletedOriginReturn);
        Assert.False(sm.IsGripperClosed);
        Assert.False(sim.IsGripperClosed);
        Assert.Equal(0, sim.TrayPositionIndex);

        sim.SetCos1WorkMode(true);
        sim.InsertTestWorkpiece(Q2WorkpieceType.RoundAluminum);
        Assert.True(sm.RequestStartAuto(Q2CycleMode.SingleCycle, sim.ReadX0ToX17(), now).Accepted);
        RunSimulationUntil(sim, sm, now, () => sm.Phase == Q2Phase.Step1_Standby);
        Assert.Equal(1, sm.GoodCount);
    }

    [Fact]
    public void SoftwareEms_InterruptsDownSolenoidAndDualInterlockRequiresOriginReturnWithYellowBlink()
    {
        using var sim = new MockFx3uClient();
        sim.Connect("MOCK");
        var sm = new Q2StateMachine(CreateFastConfig());
        DateTime now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

        now = PerformOriginReturn(sim, sm, now);

        sim.SetCos1WorkMode(true);
        sim.InsertTestWorkpiece(Q2WorkpieceType.SquareAluminum);
        Assert.True(sm.RequestStartAuto(Q2CycleMode.SingleCycle, sim.ReadX0ToX17(), now).Accepted);

        // 運轉至 Step6_GripperClose：垂直缸下降閥 Y3_C=ON 且夾爪剛閉合
        now = RunSimulationUntil(
            sim,
            sm,
            now,
            () => sm.Phase == Q2Phase.Step6_GripperClose && sim.IsGripperClosed);

        Assert.True(sim.ReadY0ToY17()[MechatronicsQ2Map.Y3_C]);
        Assert.True(sim.ReadY0ToY17()[MechatronicsQ2Map.Y15_RL]);

        // 1. 觸發軟體急停
        IReadOnlyList<YOutputCommand> swEmsCmds = sm.TriggerSoftwareEms(sim.ReadX0ToX17(), sim.ReadY0ToY17(), now);
        ApplyCommands(sim, swEmsCmds);

        Assert.True(sm.SoftwareEmsLatched);
        Assert.True(sm.IsEmergencyActive);
        Assert.Equal(Q2Phase.Step22_EmergencyStop, sm.Phase);
        Assert.False(sm.HasCompletedOriginReturn);

        bool[] yAfterSwEms = sim.ReadY0ToY17();
        Assert.False(yAfterSwEms[MechatronicsQ2Map.Y3_C]);
        Assert.False(yAfterSwEms[MechatronicsQ2Map.Y10_DPlus]);
        Assert.False(yAfterSwEms[MechatronicsQ2Map.Y15_RL]);
        Assert.True(sm.IsGripperClosed);
        Assert.True(sim.IsGripperClosed);

        // 2. 雙重互鎖驗證：若實體急停亦為 OFF，無法單獨解除軟體急停
        sim.SetEmsNormal(false);
        Assert.False(sm.TryClearSoftwareEms(sim.ReadX0ToX17(), out _));
        Assert.True(sm.IsEmergencyActive);

        // 實體急停恢復 ON 後，軟體急停未清除前仍處於急停鎖定
        sim.SetEmsNormal(true);
        now = now.AddMilliseconds(40);
        sm.Update(sim.ReadX0ToX17(), sim.ReadY0ToY17(), now);
        Assert.True(sm.IsEmergencyActive);
        Assert.False(sm.RequestOriginReturn(sim.ReadX0ToX17(), now).Accepted);

        // 清除軟體急停 -> 回到 NeedsOriginReturn，直接啟動自動應失敗
        Assert.True(sm.TryClearSoftwareEms(sim.ReadX0ToX17(), out _));
        Assert.False(sm.IsEmergencyActive);
        Assert.Equal(Q2Phase.NeedsOriginReturn, sm.Phase);
        Assert.False(sm.RequestStartAuto(Q2CycleMode.SingleCycle, sim.ReadX0ToX17(), now).Accepted);

        // 3. 執行原點復歸並驗證黃燈 Y16_YL 0.5s 閃爍切換，完成後即可再次自動運轉
        sim.SetCos1WorkMode(false);
        Assert.True(sm.RequestOriginReturn(sim.ReadX0ToX17(), now).Accepted);

        now = now.AddMilliseconds(40);
        ApplyCommands(sim, sm.Update(sim.ReadX0ToX17(), sim.ReadY0ToY17(), now));
        Assert.True(sim.ReadY0ToY17()[MechatronicsQ2Map.Y16_YL]);

        now = now.AddMilliseconds(500);
        ApplyCommands(sim, sm.Update(sim.ReadX0ToX17(), sim.ReadY0ToY17(), now));
        Assert.False(sim.ReadY0ToY17()[MechatronicsQ2Map.Y16_YL]);

        now = RunSimulationUntil(sim, sm, now, () => sm.Phase == Q2Phase.Step1_Standby);
        Assert.True(sm.HasCompletedOriginReturn);
        Assert.False(sim.ReadY0ToY17()[MechatronicsQ2Map.Y16_YL]);
        Assert.True(sim.ReadY0ToY17()[MechatronicsQ2Map.Y17_GL]);

        sim.SetCos1WorkMode(true);
        sim.InsertTestWorkpiece(Q2WorkpieceType.SquareAluminum);
        Assert.True(sm.RequestStartAuto(Q2CycleMode.SingleCycle, sim.ReadX0ToX17(), now).Accepted);
        RunSimulationUntil(sim, sm, now, () => sm.Phase == Q2Phase.Step1_Standby);
        Assert.Equal(1, sm.Slot2Count);
        Assert.Equal(1, sm.SquareAluminumCount);
    }

    [Fact]
    public void Q2WorkflowCatalog_AllFourModes_CoverAllRunningPhasesAndOrder()
    {
        Q2WorkflowKind[] kinds =
        [
            Q2WorkflowKind.OriginReturn,
            Q2WorkflowKind.SingleCycle,
            Q2WorkflowKind.ContinuousCycle,
            Q2WorkflowKind.SpecialSwap
        ];

        foreach (Q2WorkflowKind kind in kinds)
        {
            IReadOnlyList<Q2WorkflowStepDefinition> steps = Q2WorkflowCatalog.GetSteps(kind);
            Assert.NotEmpty(steps);
            for (int i = 0; i < steps.Count; i++)
            {
                Assert.Equal(i + 1, steps[i].Order);
                Assert.False(string.IsNullOrWhiteSpace(steps[i].StepCode));
                Assert.False(string.IsNullOrWhiteSpace(steps[i].Title));
                Assert.False(string.IsNullOrWhiteSpace(steps[i].ActuatorsAndLights));
                Assert.False(string.IsNullOrWhiteSpace(steps[i].TransitionCondition));
            }
        }

        // 確認賦歸所有步驟皆存在於 OriginReturn
        IReadOnlyList<Q2WorkflowStepDefinition> originSteps = Q2WorkflowCatalog.GetSteps(Q2WorkflowKind.OriginReturn);
        Assert.Contains(originSteps, s => s.Phase == Q2Phase.Step23_ReturnOpenGripper);
        Assert.Contains(originSteps, s => s.Phase == Q2Phase.Step24_ReturnHorizBack);
        Assert.Contains(originSteps, s => s.Phase == Q2Phase.Step25_ReturnTrayHome);
        Assert.Contains(originSteps, s => s.Phase == Q2Phase.Step26_ReturnComplete);

        // 確認連續/換位包含 Step15_WaitingNextFeed
        Assert.Contains(Q2WorkflowCatalog.GetSteps(Q2WorkflowKind.ContinuousCycle), s => s.Phase == Q2Phase.Step15_WaitingNextFeed);
        Assert.Contains(Q2WorkflowCatalog.GetSteps(Q2WorkflowKind.SpecialSwap), s => s.Phase == Q2Phase.Step15_WaitingNextFeed);

        Assert.Equal(Q2WorkflowKind.OriginReturn, Q2WorkflowCatalog.ResolveActiveWorkflowKind(Q2Phase.Step24_ReturnHorizBack, Q2CycleMode.SingleCycle));
        Assert.Equal(Q2WorkflowKind.SpecialSwap, Q2WorkflowCatalog.ResolveActiveWorkflowKind(Q2Phase.Step9_TrayAdvance, Q2CycleMode.SpecialSwap));
    }

    [Fact]
    public void MultiTickMockClient_EmsAtSlot3_OriginReturnAlwaysReturnsToP0()
    {
        using var sim = new MockFx3uClient { TicksPerTraySlot = 4 };
        sim.Connect("MOCK");

        var config = new Q2Config
        {
            SensorSettleDelay = TimeSpan.FromMilliseconds(50),
            GripperActionDelay = TimeSpan.FromMilliseconds(50)
        };
        var sm = new Q2StateMachine(config);
        DateTime now = new(2026, 12, 17, 5, 0, 0, DateTimeKind.Utc);

        // 先完成原點復歸
        sim.SetCos1WorkMode(false);
        Assert.True(sm.RequestOriginReturn(sim.ReadX0ToX17(), now).Accepted);
        now = RunSimulationUntil(sim, sm, now, () => sm.Phase == Q2Phase.Step1_Standby);

        // 投入方形塑料(中 -> p2/格位3)，走到 Step10 已抵達 p2 時觸發急停
        sim.SetCos1WorkMode(true);
        sim.InsertTestWorkpiece(Q2WorkpieceType.SquarePlastic);
        Assert.True(sm.RequestStartAuto(Q2CycleMode.SingleCycle, sim.ReadX0ToX17(), now).Accepted);
        now = RunSimulationUntil(sim, sm, now, () => sm.Phase == Q2Phase.Step10_VertDownPlace);
        Assert.True(sim.ReadX0ToX17()[MechatronicsQ2Map.X7_p2]);

        ApplyCommands(sim, sm.TriggerSoftwareEms(sim.ReadX0ToX17(), sim.ReadY0ToY17(), now));
        Assert.Equal(Q2Phase.Step22_EmergencyStop, sm.Phase);
        Assert.True(sm.TryClearSoftwareEms(sim.ReadX0ToX17(), out _));

        // 切換 COS1 復歸後，必須完整退回 P0 (X5_p0 = true)
        sim.SetCos1WorkMode(false);
        Assert.True(sm.RequestOriginReturn(sim.ReadX0ToX17(), now).Accepted);
        RunSimulationUntil(sim, sm, now, () => sm.Phase == Q2Phase.Step1_Standby);

        bool[] finalX = sim.ReadX0ToX17();
        Assert.True(finalX[MechatronicsQ2Map.X5_p0]);
        Assert.False(finalX[MechatronicsQ2Map.X6_p1]);
        Assert.False(finalX[MechatronicsQ2Map.X7_p2]);
        Assert.Equal(0, sim.TrayPositionIndex);
    }

    [Fact]
    public void SourceCodeTracker_LoadsCSharpAndJsAndHighlightsExecutingPhases()
    {
        var tracker = new SourceCodeTracker();
        Assert.NotEmpty(tracker.CSharpLines);
        Assert.NotEmpty(tracker.JavaScriptLines);

        Q2Phase[] phases =
        [
            Q2Phase.Step2_TopDownAndClassify,
            Q2Phase.Step9_TrayAdvance,
            Q2Phase.Step22_EmergencyStop,
            Q2Phase.Step25_ReturnTrayHome,
            Q2Phase.Step26_ReturnComplete,
            Q2Phase.ManualMode
        ];

        foreach (Q2Phase phase in phases)
        {
            SourceHighlightRange cs = tracker.GetCSharpHighlight(phase);
            SourceHighlightRange js = tracker.GetJavaScriptHighlight(phase);

            Assert.InRange(cs.StartLine, 1, tracker.CSharpLines.Length);
            Assert.InRange(cs.EndLine, cs.StartLine, tracker.CSharpLines.Length);
            Assert.InRange(js.StartLine, 1, tracker.JavaScriptLines.Length);
            Assert.InRange(js.EndLine, js.StartLine, tracker.JavaScriptLines.Length);
        }
    }
}
