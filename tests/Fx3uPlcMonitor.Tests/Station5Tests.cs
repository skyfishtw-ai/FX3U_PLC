using Fx3uPlcMonitor.Communication;
using Fx3uPlcMonitor.Station5;
using Xunit;

namespace Fx3uPlcMonitor.Tests;

public class Station5Tests
{
    private static bool[] CreateOriginInputs(bool cos1WorkMode = true, bool emsNormal = true)
    {
        bool[] x = new bool[Fx3uProtocol.PointCount];
        x[Station5Io.X0_TopCylUp] = true;
        x[Station5Io.X2_HorizCylBack] = true;
        x[Station5Io.X4_VertCylUp] = true;
        x[Station5Io.X5_Slot0] = true;
        x[Station5Io.X13_Cos1WorkMode] = cos1WorkMode;
        x[Station5Io.X17_EmsNc] = emsNormal;
        return x;
    }

    [Theory]
    [InlineData(false, false, false, false, "無工件", WorkpieceClassification.None, TargetTraySlot.Slot0_P0)]
    [InlineData(true, false, false, true, "白色", WorkpieceClassification.Good, TargetTraySlot.Slot0_P0)]
    [InlineData(false, true, false, true, "黑色", WorkpieceClassification.Divert, TargetTraySlot.Slot3_P2)]
    [InlineData(true, true, false, true, "白色", WorkpieceClassification.PostureAdjust, TargetTraySlot.Slot1Or2_P1)]
    [InlineData(false, false, true, true, "金屬/異色", WorkpieceClassification.Divert, TargetTraySlot.Slot3_P2)]
    [InlineData(true, false, true, true, "白色", WorkpieceClassification.Good, TargetTraySlot.Slot0_P0)]
    [InlineData(false, true, true, true, "黑色", WorkpieceClassification.Divert, TargetTraySlot.Slot3_P2)]
    [InlineData(true, true, true, true, "白色", WorkpieceClassification.PostureAdjust, TargetTraySlot.Slot1Or2_P1)]
    public void WorkpieceClassifier_3BitCombinations_ClassifyColorPostureAndSlot(
        bool s0, bool s1, bool s2,
        bool expectedHasWork, string expectedColor, WorkpieceClassification expectedClass, TargetTraySlot expectedSlot)
    {
        var config = new Station5Config();
        WorkpieceInfo info = WorkpieceClassifier.Classify(s0, s1, s2, config);

        Assert.Equal(expectedHasWork, info.HasWorkpiece);
        Assert.Equal(expectedColor, info.ColorName);
        Assert.Equal(expectedClass, info.Classification);
        Assert.Equal(expectedSlot, info.TargetSlot);
    }

    [Fact]
    public void EmergencyStop_DualInterlock_BlocksOperationsAndTurnsOffOutputs()
    {
        var sm = new Station5StateMachine();
        bool[] x = CreateOriginInputs(cos1WorkMode: true, emsNormal: true);
        bool[] y = new bool[Fx3uProtocol.PointCount];
        y[Station5Io.Y1_HorizCylForward] = true;
        y[Station5Io.Y5_TrayForward] = true;
        y[Station5Io.Y15_RedLight] = true;

        DateTime t0 = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

        // 1. 觸發實體 EMS (X17 NC 變為 false)
        x[Station5Io.X17_EmsNc] = false;
        IReadOnlyList<YOutputCommand> cmds = sm.Update(x, y, t0);

        Assert.True(sm.IsEmergencyActive);
        Assert.True(sm.PhysicalEmsTripped);
        Assert.Equal(Station5Phase.Step22_EmergencyStop, sm.Phase);
        Assert.Contains(cmds, c => c.PointIndex == Station5Io.Y1_HorizCylForward && !c.TurnOn);
        Assert.Contains(cmds, c => c.PointIndex == Station5Io.Y5_TrayForward && !c.TurnOn);
        Assert.Contains(cmds, c => c.PointIndex == Station5Io.Y15_RedLight && !c.TurnOn);

        // 2. 實體急停時同時鎖定手動輸出與自動啟動
        Station5CommandResult manualRes = sm.RequestManualOutput(Station5Io.Y1_HorizCylForward, true, x, y, t0);
        Assert.False(manualRes.Accepted);

        // 3. 觸發軟體急停，即使實體尚未復位也不允許清除軟體急停
        sm.TriggerSoftwareEms(x, y, t0);
        Assert.False(sm.TryClearSoftwareEms(x, out _));

        // 4. 實體急停恢復 ON 後，始可清除軟體急停並回到需復歸狀態
        x[Station5Io.X17_EmsNc] = true;
        Assert.True(sm.TryClearSoftwareEms(x, out _));
        Assert.False(sm.IsEmergencyActive);
        Assert.Equal(Station5Phase.NeedsOriginReturn, sm.Phase);
    }

    [Fact]
    public void PanelCos1Interlock_EnforcesModeMatching()
    {
        var sm = new Station5StateMachine();
        DateTime t0 = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

        // COS1 在工作模式 (true) 時，禁止啟動原點復歸
        bool[] xWork = CreateOriginInputs(cos1WorkMode: true, emsNormal: true);
        Station5CommandResult returnRes = sm.RequestOriginReturn(xWork, t0);
        Assert.False(returnRes.Accepted);

        // 切至復歸模式 (false) 時，允許原點復歸
        bool[] xReturn = CreateOriginInputs(cos1WorkMode: false, emsNormal: true);
        Assert.True(sm.RequestOriginReturn(xReturn, t0).Accepted);
    }

    [Fact]
    public void ManualOutput_DoubleSolenoid_EnforcesMutualExclusion()
    {
        var sm = new Station5StateMachine();
        bool[] x = CreateOriginInputs();
        bool[] y = new bool[Fx3uProtocol.PointCount];
        y[Station5Io.Y2_HorizCylBackward] = true; // 目前 B- 為 ON

        DateTime t0 = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        Station5CommandResult res = sm.RequestManualOutput(Station5Io.Y1_HorizCylForward, true, x, y, t0);

        Assert.True(res.Accepted);
        Assert.Equal(2, res.Commands.Count);
        Assert.Equal((Station5Io.Y2_HorizCylBackward, false), (res.Commands[0].PointIndex, res.Commands[0].TurnOn));
        Assert.Equal((Station5Io.Y1_HorizCylForward, true), (res.Commands[1].PointIndex, res.Commands[1].TurnOn));
    }

    [Fact]
    public void SimulatedOriginReturnAndAutoCycle_CountsGoodAndDivertCorrectly()
    {
        using var sim = new Fx3uSimulatedClient();
        sim.Connect("SIM");

        var config = new Station5Config
        {
            SensorSettleDelay = TimeSpan.FromMilliseconds(50),
            GripperActionDelay = TimeSpan.FromMilliseconds(50)
        };
        var sm = new Station5StateMachine(config);
        DateTime now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

        // 1. 切至 COS1 復歸模式執行原點復歸
        sim.SetSimulatedPanelSwitches(cos1WorkMode: false, cos2Special: false, cos2Continuous: false, emsNormal: true);
        bool[] x = sim.ReadX0ToX17();
        bool[] y = sim.ReadY0ToY17();
        Assert.True(sm.RequestOriginReturn(x, now).Accepted);

        now = RunSimulationUntil(sim, sm, now, () => sm.Phase == Station5Phase.Step1_Standby);
        Assert.True(sm.HasCompletedOriginReturn);

        // 2. 切回 COS1 工作模式，放入白色正姿（良品）執行單一循環
        sim.SetSimulatedPanelSwitches(cos1WorkMode: true, cos2Special: false, cos2Continuous: false, emsNormal: true);
        sim.SetSimulatedWorkpiece(s0: true, s1: false, s2: false);
        x = sim.ReadX0ToX17();
        Assert.True(sm.RequestStartAuto(AutoCycleMode.SingleCycle, x, now).Accepted);

        now = RunSimulationUntil(sim, sm, now, () => sm.Phase == Station5Phase.Step1_Standby);
        Assert.Equal(1, sm.GoodCount);
        Assert.Equal(0, sm.DivertCount);

        // 3. 放入黑料（分流）再執行一次單一循環
        sim.SetSimulatedWorkpiece(s0: false, s1: true, s2: false);
        x = sim.ReadX0ToX17();
        Assert.True(sm.RequestStartAuto(AutoCycleMode.SingleCycle, x, now).Accepted);

        RunSimulationUntil(sim, sm, now, () => sm.Phase == Station5Phase.Step1_Standby);
        Assert.Equal(1, sm.GoodCount);
        Assert.Equal(1, sm.DivertCount);
    }

    private static DateTime RunSimulationUntil(
        Fx3uSimulatedClient sim,
        Station5StateMachine sm,
        DateTime startTime,
        Func<bool> stopCondition)
    {
        DateTime now = startTime;
        for (int step = 0; step < 80; step++)
        {
            now = now.AddMilliseconds(40);
            bool[] x = sim.ReadX0ToX17();
            bool[] y = sim.ReadY0ToY17();
            IReadOnlyList<YOutputCommand> cmds = sm.Update(x, y, now);
            foreach (YOutputCommand cmd in cmds)
            {
                sim.ForceY(cmd.PointIndex, cmd.TurnOn);
            }

            if (stopCondition())
            {
                return now;
            }
        }

        throw new TimeoutException($"模擬流程未於預期步數內完成，目前階段：{sm.Phase}");
    }
}
