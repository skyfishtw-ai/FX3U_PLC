using Fx3uPlcMonitor.Communication;

namespace Fx3uPlcMonitor.Station5;

public enum Station5Phase
{
    NeedsOriginReturn = 0,
    Step1_Standby = 1,
    Step2_TopDownAndClassify = 2,
    Step3_TopUp = 3,
    Step4_HorizExtend = 4,
    Step5_VertDownPick = 5,
    Step6_GripperClose = 6,
    Step7_VertUpPick = 7,
    Step8_HorizRetract = 8,
    Step8B_PostureFlip = 85,
    Step9_TrayAdvance = 9,
    Step10_VertDownPlace = 10,
    Step11_GripperOpen = 11,
    Step13_VertUpPlace = 13,
    Step14_TrayRetract = 14,
    Step15_CompleteAndCount = 15,
    Step22_EmergencyStop = 22,
    Step23_ReturnOpenGripper = 23,
    Step24_ReturnHorizBack = 24,
    Step25_ReturnTrayHome = 25,
    Step26_ReturnComplete = 26,
    ManualMode = 90
}

public enum AutoCycleMode
{
    SingleCycle,
    ContinuousCycle,
    PostureSpecialFunc
}

public readonly record struct YOutputCommand(int PointIndex, bool TurnOn, string Reason);

public readonly record struct Station5CommandResult(bool Accepted, string Message, IReadOnlyList<YOutputCommand> Commands);

/// <summary>
/// 機電整合丙級第五題（顏色辨別與姿勢調整）PC 端步進狀態機，負責急停互鎖、原點復歸、自動流程與良品/分流計數。
/// </summary>
public sealed class Station5StateMachine
{
    private DateTime _phaseEnteredUtc;
    private DateTime _lastBlinkToggleUtc;
    private bool _yellowBlinkOn;
    private bool _prevPhysicalStartReset;
    private bool _hasPrevPhysicalStartReset;

    public Station5Config Config { get; }

    public Station5Phase Phase { get; private set; } = Station5Phase.NeedsOriginReturn;
    public AutoCycleMode ActiveAutoMode { get; private set; } = AutoCycleMode.SingleCycle;

    public bool SoftwareEmsLatched { get; private set; }
    public bool PhysicalEmsTripped { get; private set; }
    public bool IsEmergencyActive => SoftwareEmsLatched || PhysicalEmsTripped;

    public bool HasCompletedOriginReturn { get; private set; }

    public WorkpieceInfo LiveSensorWorkpiece { get; private set; }
    public WorkpieceInfo? LatchedWorkpiece { get; private set; }

    public int GoodCount { get; private set; }
    public int DivertCount { get; private set; }
    public string LastStatusMessage { get; private set; } = "系統待命中，請先執行原點復歸。";

    public Station5StateMachine(Station5Config? config = null)
    {
        Config = config ?? new Station5Config();
        LiveSensorWorkpiece = WorkpieceClassifier.Classify(false, false, false, Config);
        _phaseEnteredUtc = DateTime.UtcNow;
        _lastBlinkToggleUtc = _phaseEnteredUtc;
    }

    public static bool IsAtOrigin(ReadOnlySpan<bool> xStates)
    {
        return xStates[Station5Io.X0_TopCylUp]
            && xStates[Station5Io.X2_HorizCylBack]
            && xStates[Station5Io.X4_VertCylUp]
            && xStates[Station5Io.X5_Slot0];
    }

    public string GetStepDisplayText() => Phase switch
    {
        Station5Phase.NeedsOriginReturn => "待機 (尚未原點復歸)",
        Station5Phase.Step1_Standby => "Step 01 - 原點待機中 (GL 亮)",
        Station5Phase.Step2_TopDownAndClassify => "Step 02 - 頂料缸下降 A / 顏色與姿勢判別 (T1)",
        Station5Phase.Step3_TopUp => "Step 03 - 頂料缸上升等待 a0",
        Station5Phase.Step4_HorizExtend => "Step 04 - 水平缸伸出 B+ 等待 b1",
        Station5Phase.Step5_VertDownPick => "Step 05 - 垂直缸下降 C 等待 c1",
        Station5Phase.Step6_GripperClose => "Step 06 - 夾爪閉合 D+ (T2)",
        Station5Phase.Step7_VertUpPick => "Step 07 - 垂直缸上升等待 c0",
        Station5Phase.Step8_HorizRetract => "Step 08 - 水平缸縮回 B- 等待 b0",
        Station5Phase.Step8B_PostureFlip => "Step 08B - 姿勢調整缸翻轉校正 (Y4)",
        Station5Phase.Step9_TrayAdvance => "Step 09 - 整列盤前進 R1+ 至目標格位",
        Station5Phase.Step10_VertDownPlace => "Step 10 - 垂直缸下降 C 放料等待 c1",
        Station5Phase.Step11_GripperOpen => "Step 11 - 夾爪打開 D- (T3)",
        Station5Phase.Step13_VertUpPlace => "Step 13 - 垂直缸上升等待 c0",
        Station5Phase.Step14_TrayRetract => "Step 14 - 整列盤後退 R2+ 回原點 p0",
        Station5Phase.Step15_CompleteAndCount => "Step 15 - 循環完成與良品/分流計數",
        Station5Phase.Step22_EmergencyStop => "Step 22 - 緊急停止鎖定中 (EMS)",
        Station5Phase.Step23_ReturnOpenGripper => "Step 23 - 原點復歸：夾爪打開 D- (T3)",
        Station5Phase.Step24_ReturnHorizBack => "Step 24 - 原點復歸：水平缸縮回 B-",
        Station5Phase.Step25_ReturnTrayHome => "Step 25 - 原點復歸：整列盤退回 p0",
        Station5Phase.Step26_ReturnComplete => "Step 26 - 原點復歸完成",
        Station5Phase.ManualMode => "手動單動模式",
        _ => Phase.ToString()
    };

    public void ResetCounters()
    {
        GoodCount = 0;
        DivertCount = 0;
    }

    public IReadOnlyList<YOutputCommand> TriggerSoftwareEms(ReadOnlySpan<bool> currentX, ReadOnlySpan<bool> currentY, DateTime utcNow)
    {
        SoftwareEmsLatched = true;
        HasCompletedOriginReturn = false;
        LatchedWorkpiece = null;
        TransitionTo(Station5Phase.Step22_EmergencyStop, utcNow, "軟體急停已觸發，切斷所有輸出！");

        var commands = new List<YOutputCommand>();
        bool[] desiredY = currentY.ToArray();
        ApplyEmergencyOutputs(commands, currentX, desiredY, "軟體急停");
        return commands;
    }

    public bool TryClearSoftwareEms(ReadOnlySpan<bool> currentX, out string message)
    {
        PhysicalEmsTripped = !currentX[Station5Io.X17_EmsNc];
        if (PhysicalEmsTripped)
        {
            message = "實體緊急停止開關 (X17) 尚未復位（目前為 OFF），無法解除急停！";
            return false;
        }

        SoftwareEmsLatched = false;
        if (Phase == Station5Phase.Step22_EmergencyStop)
        {
            Phase = Station5Phase.NeedsOriginReturn;
            HasCompletedOriginReturn = false;
            LastStatusMessage = "急停已解除，請先執行原點復歸。";
        }

        message = LastStatusMessage;
        return true;
    }

    public Station5CommandResult RequestOriginReturn(ReadOnlySpan<bool> currentX, DateTime utcNow)
    {
        PhysicalEmsTripped = !currentX[Station5Io.X17_EmsNc];
        if (IsEmergencyActive)
        {
            return new Station5CommandResult(false, "急停狀態中，請先確認實體 X17 為 ON 並解除軟體急停。", []);
        }

        if (Config.RequirePanelCos1Interlock && currentX[Station5Io.X13_Cos1WorkMode])
        {
            return new Station5CommandResult(false, "實體面板 COS1 (X13) 目前在「工作模式」，請切回「復歸模式 (OFF)」後再啟動原點復歸。", []);
        }

        HasCompletedOriginReturn = false;
        LatchedWorkpiece = null;
        _yellowBlinkOn = true;
        _lastBlinkToggleUtc = utcNow;
        TransitionTo(Station5Phase.Step23_ReturnOpenGripper, utcNow, "開始執行原點復歸...");
        return new Station5CommandResult(true, LastStatusMessage, []);
    }

    public Station5CommandResult RequestStartAuto(AutoCycleMode mode, ReadOnlySpan<bool> currentX, DateTime utcNow)
    {
        PhysicalEmsTripped = !currentX[Station5Io.X17_EmsNc];
        if (IsEmergencyActive)
        {
            return new Station5CommandResult(false, "急停狀態中，禁止啟動自動流程。", []);
        }

        if (Config.RequirePanelCos1Interlock && !currentX[Station5Io.X13_Cos1WorkMode])
        {
            return new Station5CommandResult(false, "實體面板 COS1 (X13) 目前在「復歸模式」，請切至「工作模式 (ON)」後再啟動自動。", []);
        }

        if (!HasCompletedOriginReturn || !IsAtOrigin(currentX))
        {
            return new Station5CommandResult(false, "機台尚未完成原點復歸或不在原點位置 (a0/b0/c0/p0)，請先執行原點復歸。", []);
        }

        WorkpieceInfo detected = WorkpieceClassifier.Classify(currentX, Config);
        if (!detected.HasWorkpiece)
        {
            return new Station5CommandResult(false, "進料感測區無工件（X10/X11/X12 判別為無工件），請先置入工件。", []);
        }

        ActiveAutoMode = mode;
        LatchedWorkpiece = detected;
        TransitionTo(Station5Phase.Step2_TopDownAndClassify, utcNow, "啟動自動循環：頂料缸下降與顏色/姿勢感測...");
        return new Station5CommandResult(true, LastStatusMessage, []);
    }

    public Station5CommandResult RequestManualMode(ReadOnlySpan<bool> currentX, DateTime utcNow)
    {
        PhysicalEmsTripped = !currentX[Station5Io.X17_EmsNc];
        if (IsEmergencyActive)
        {
            return new Station5CommandResult(false, "急停狀態中，無法切換手動模式。", []);
        }

        if (IsAutoOrReturnRunning())
        {
            return new Station5CommandResult(false, "自動或原點復歸運轉中，請等待停止或先急停後再切換手動模式。", []);
        }

        TransitionTo(Station5Phase.ManualMode, utcNow, "已切換至手動單動模式。");
        return new Station5CommandResult(true, LastStatusMessage, []);
    }

    public Station5CommandResult RequestManualOutput(
        int pointIndex,
        bool turnOn,
        ReadOnlySpan<bool> currentX,
        ReadOnlySpan<bool> currentY,
        DateTime utcNow)
    {
        PhysicalEmsTripped = !currentX[Station5Io.X17_EmsNc];
        if (IsEmergencyActive)
        {
            return new Station5CommandResult(false, "急停狀態中，所有手動 Y 輸出已鎖定。", []);
        }

        if (IsAutoOrReturnRunning())
        {
            return new Station5CommandResult(false, "自動或原點復歸進行中，禁止手動強制 Y 接點。", []);
        }

        if (Phase != Station5Phase.ManualMode)
        {
            Phase = Station5Phase.ManualMode;
        }

        var commands = new List<YOutputCommand>();
        bool[] desiredY = currentY.ToArray();
        string pointName = Fx3uProtocol.GetPointName("Y", pointIndex);

        if (turnOn)
        {
            int? opposite = GetOppositeCoilIndex(pointIndex);
            if (opposite is int oppIdx && desiredY[oppIdx])
            {
                string oppName = Fx3uProtocol.GetPointName("Y", oppIdx);
                SetOutput(commands, desiredY, oppIdx, false, $"雙線圈互斥關閉 {oppName}");
            }
        }

        SetOutput(commands, desiredY, pointIndex, turnOn, $"手動設定 {pointName} {(turnOn ? "ON" : "OFF")}");
        LastStatusMessage = $"手動執行：{pointName} {(turnOn ? "ON" : "OFF")}";
        _phaseEnteredUtc = utcNow;
        return new Station5CommandResult(true, LastStatusMessage, commands);
    }

    /// <summary>
    /// 於每次 PLC 輪詢讀取 X/Y 完成後呼叫，推進狀態機並回傳需寫入 PLC 的 Y 指令清單。
    /// </summary>
    public IReadOnlyList<YOutputCommand> Update(ReadOnlySpan<bool> currentX, ReadOnlySpan<bool> currentY, DateTime utcNow)
    {
        if (currentX.Length < Fx3uProtocol.PointCount || currentY.Length < Fx3uProtocol.PointCount)
        {
            throw new ArgumentException("X/Y 狀態陣列長度必須為 16。");
        }

        var commands = new List<YOutputCommand>();
        bool[] desiredY = currentY.ToArray();

        LiveSensorWorkpiece = WorkpieceClassifier.Classify(currentX, Config);
        bool prevPhysicalTrip = PhysicalEmsTripped;
        PhysicalEmsTripped = !currentX[Station5Io.X17_EmsNc];

        // 1. 雙重急停互鎖（最高優先權）
        if (IsEmergencyActive)
        {
            if (Phase != Station5Phase.Step22_EmergencyStop || (!prevPhysicalTrip && PhysicalEmsTripped))
            {
                HasCompletedOriginReturn = false;
                LatchedWorkpiece = null;
                TransitionTo(
                    Station5Phase.Step22_EmergencyStop,
                    utcNow,
                    PhysicalEmsTripped ? "實體急停開關 (X17) 觸發！系統鎖定。" : "軟體急停觸發！系統鎖定。");
            }

            ApplyEmergencyOutputs(commands, currentX, desiredY, "急停安全輸出");
            UpdateEdgeMemory(currentX);
            return commands;
        }

        // 若原本因實體急停停機且實體開關已復位（同時無軟體急停），轉為等待原點復歸
        if (Phase == Station5Phase.Step22_EmergencyStop && !IsEmergencyActive)
        {
            TransitionTo(Station5Phase.NeedsOriginReturn, utcNow, "實體急停已復位，請執行原點復歸。");
        }

        // 2. 偵測實體面板 ST/RST (X16) 上升緣觸發
        bool physicalStRst = currentX[Station5Io.X16_StartReset];
        bool stRstRisingEdge = _hasPrevPhysicalStartReset && !_prevPhysicalStartReset && physicalStRst;
        UpdateEdgeMemory(currentX);

        if (stRstRisingEdge && !IsAutoOrReturnRunning())
        {
            if (!currentX[Station5Io.X13_Cos1WorkMode])
            {
                RequestOriginReturn(currentX, utcNow);
            }
            else
            {
                AutoCycleMode panelMode = currentX[Station5Io.X15_Cos2Continuous]
                    ? AutoCycleMode.ContinuousCycle
                    : currentX[Station5Io.X14_Cos2Special]
                        ? AutoCycleMode.PostureSpecialFunc
                        : AutoCycleMode.SingleCycle;
                RequestStartAuto(panelMode, currentX, utcNow);
            }
        }

        // 3. 依目前步進狀態執行動作
        TimeSpan elapsed = utcNow - _phaseEnteredUtc;
        switch (Phase)
        {
            case Station5Phase.NeedsOriginReturn:
                SetOutput(commands, desiredY, Station5Io.Y15_RedLight, false, "未復歸熄滅紅燈");
                SetOutput(commands, desiredY, Station5Io.Y17_GreenLight, false, "未復歸熄滅綠燈");
                break;

            case Station5Phase.Step1_Standby:
                SetOutput(commands, desiredY, Station5Io.Y15_RedLight, false, "待機滅紅燈");
                SetOutput(commands, desiredY, Station5Io.Y16_YellowLight, false, "待機滅黃燈");
                SetOutput(commands, desiredY, Station5Io.Y17_GreenLight, true, "待機亮綠燈");
                break;

            case Station5Phase.Step2_TopDownAndClassify:
                SetOutput(commands, desiredY, Station5Io.Y17_GreenLight, false, "運轉滅綠燈");
                SetOutput(commands, desiredY, Station5Io.Y15_RedLight, true, "運轉亮紅燈");
                EnsureSingleOrDouble(commands, desiredY, Station5Io.Y0_TopCylDown, Station5Io.Y4_AuxTopUpOrFlip, Config.UseDoubleSolenoidForA, activateMain: true, "頂料缸下降 A");

                if (elapsed >= Config.SensorSettleDelay)
                {
                    WorkpieceInfo classified = WorkpieceClassifier.Classify(currentX, Config);
                    if (classified.HasWorkpiece)
                    {
                        LatchedWorkpiece = classified;
                    }
                    TransitionTo(Station5Phase.Step3_TopUp, utcNow, $"判別結果：{LatchedWorkpiece?.ColorName ?? "未知"} / {LatchedWorkpiece?.PostureName ?? "未知"}，頂料缸上升...");
                }
                break;

            case Station5Phase.Step3_TopUp:
                EnsureSingleOrDouble(commands, desiredY, Station5Io.Y0_TopCylDown, Station5Io.Y4_AuxTopUpOrFlip, Config.UseDoubleSolenoidForA, activateMain: false, "頂料缸上升");
                if (currentX[Station5Io.X0_TopCylUp])
                {
                    if (Config.UseDoubleSolenoidForA)
                    {
                        SetOutput(commands, desiredY, Station5Io.Y4_AuxTopUpOrFlip, false, "頂料缸上端到位停止 A-");
                    }
                    TransitionTo(Station5Phase.Step4_HorizExtend, utcNow, "水平缸伸出 B+...");
                }
                break;

            case Station5Phase.Step4_HorizExtend:
                SetPairedOutput(commands, desiredY, Station5Io.Y1_HorizCylForward, Station5Io.Y2_HorizCylBackward, true, "水平缸伸出 B+");
                if (currentX[Station5Io.X1_HorizCylFront])
                {
                    SetOutput(commands, desiredY, Station5Io.Y1_HorizCylForward, false, "水平缸前端到位停止 B+");
                    TransitionTo(Station5Phase.Step5_VertDownPick, utcNow, "垂直缸下降夾取 C...");
                }
                break;

            case Station5Phase.Step5_VertDownPick:
                EnsureSingleOrDouble(commands, desiredY, Station5Io.Y3_VertCylDown, Station5Io.Y7_AuxVertUpOrDivert, Config.UseDoubleSolenoidForC, activateMain: true, "垂直缸下降 C");
                if (currentX[Station5Io.X3_VertCylDown])
                {
                    TransitionTo(Station5Phase.Step6_GripperClose, utcNow, "夾爪閉合 D+...");
                }
                break;

            case Station5Phase.Step6_GripperClose:
                SetPairedOutput(commands, desiredY, Station5Io.Y10_GripperClose, Station5Io.Y11_GripperOpen, true, "夾爪閉合 D+");
                if (elapsed >= Config.GripperActionDelay)
                {
                    TransitionTo(Station5Phase.Step7_VertUpPick, utcNow, "夾持完成，垂直缸上升...");
                }
                break;

            case Station5Phase.Step7_VertUpPick:
                EnsureSingleOrDouble(commands, desiredY, Station5Io.Y3_VertCylDown, Station5Io.Y7_AuxVertUpOrDivert, Config.UseDoubleSolenoidForC, activateMain: false, "垂直缸上升");
                if (currentX[Station5Io.X4_VertCylUp])
                {
                    if (Config.UseDoubleSolenoidForC)
                    {
                        SetOutput(commands, desiredY, Station5Io.Y7_AuxVertUpOrDivert, false, "垂直缸上端到位停止 C-");
                    }
                    TransitionTo(Station5Phase.Step8_HorizRetract, utcNow, "水平缸縮回 B-...");
                }
                break;

            case Station5Phase.Step8_HorizRetract:
                SetPairedOutput(commands, desiredY, Station5Io.Y2_HorizCylBackward, Station5Io.Y1_HorizCylForward, true, "水平缸縮回 B-");
                if (currentX[Station5Io.X2_HorizCylBack])
                {
                    SetOutput(commands, desiredY, Station5Io.Y2_HorizCylBackward, false, "水平缸後端到位停止 B-");
                    if (Config.UsePostureFlipOnY4
                        && !Config.UseDoubleSolenoidForA
                        && LatchedWorkpiece?.Classification == WorkpieceClassification.PostureAdjust)
                    {
                        TransitionTo(Station5Phase.Step8B_PostureFlip, utcNow, "執行姿勢翻轉調整 (Y4)...");
                    }
                    else
                    {
                        TransitionTo(Station5Phase.Step9_TrayAdvance, utcNow, "整列盤前進至目標格位...");
                    }
                }
                break;

            case Station5Phase.Step8B_PostureFlip:
                SetOutput(commands, desiredY, Station5Io.Y4_AuxTopUpOrFlip, true, "姿勢調整缸作動 Y4");
                if (elapsed >= Config.PostureFlipDelay)
                {
                    SetOutput(commands, desiredY, Station5Io.Y4_AuxTopUpOrFlip, false, "姿勢調整完成復歸 Y4");
                    TransitionTo(Station5Phase.Step9_TrayAdvance, utcNow, "姿勢調整完成，整列盤前進至目標格位...");
                }
                break;

            case Station5Phase.Step9_TrayAdvance:
                TargetTraySlot targetSlot = ResolveTargetSlot();
                if (IsSlotSensorReached(currentX, targetSlot))
                {
                    SetOutput(commands, desiredY, Station5Io.Y5_TrayForward, false, "整列盤到達目標格位停止 R1");
                    TransitionTo(Station5Phase.Step10_VertDownPlace, utcNow, $"已到達 {Station5Config.GetSlotDisplayName(targetSlot)}，垂直缸下降放料...");
                }
                else
                {
                    SetPairedOutput(commands, desiredY, Station5Io.Y5_TrayForward, Station5Io.Y6_TrayBackward, true, "整列盤前進 R1+");
                }
                break;

            case Station5Phase.Step10_VertDownPlace:
                EnsureSingleOrDouble(commands, desiredY, Station5Io.Y3_VertCylDown, Station5Io.Y7_AuxVertUpOrDivert, Config.UseDoubleSolenoidForC, activateMain: true, "垂直缸下降放料 C");
                if (currentX[Station5Io.X3_VertCylDown])
                {
                    TransitionTo(Station5Phase.Step11_GripperOpen, utcNow, "夾爪打開 D- 放料...");
                }
                break;

            case Station5Phase.Step11_GripperOpen:
                SetPairedOutput(commands, desiredY, Station5Io.Y11_GripperOpen, Station5Io.Y10_GripperClose, true, "夾爪打開 D-");
                if (elapsed >= Config.GripperActionDelay)
                {
                    SetOutput(commands, desiredY, Station5Io.Y11_GripperOpen, false, "夾爪打開延時完成停止 D-");
                    TransitionTo(Station5Phase.Step13_VertUpPlace, utcNow, "垂直缸上升復歸...");
                }
                break;

            case Station5Phase.Step13_VertUpPlace:
                EnsureSingleOrDouble(commands, desiredY, Station5Io.Y3_VertCylDown, Station5Io.Y7_AuxVertUpOrDivert, Config.UseDoubleSolenoidForC, activateMain: false, "垂直缸上升");
                if (currentX[Station5Io.X4_VertCylUp])
                {
                    if (Config.UseDoubleSolenoidForC)
                    {
                        SetOutput(commands, desiredY, Station5Io.Y7_AuxVertUpOrDivert, false, "垂直缸上端到位停止 C-");
                    }
                    TransitionTo(Station5Phase.Step14_TrayRetract, utcNow, "整列盤後退 R2+ 回原點 p0...");
                }
                break;

            case Station5Phase.Step14_TrayRetract:
                if (currentX[Station5Io.X5_Slot0])
                {
                    SetOutput(commands, desiredY, Station5Io.Y6_TrayBackward, false, "整列盤回到格位 0 停止 R2");
                    TransitionTo(Station5Phase.Step15_CompleteAndCount, utcNow, "循環完成，更新良品/分流計數...");
                }
                else
                {
                    SetPairedOutput(commands, desiredY, Station5Io.Y6_TrayBackward, Station5Io.Y5_TrayForward, true, "整列盤後退 R2+");
                }
                break;

            case Station5Phase.Step15_CompleteAndCount:
                if (LatchedWorkpiece?.Classification == WorkpieceClassification.Divert)
                {
                    DivertCount++;
                }
                else if (LatchedWorkpiece is { HasWorkpiece: true })
                {
                    GoodCount++;
                }

                bool continueLoop = ActiveAutoMode == AutoCycleMode.ContinuousCycle && LiveSensorWorkpiece.HasWorkpiece;
                if (continueLoop)
                {
                    LatchedWorkpiece = LiveSensorWorkpiece;
                    TransitionTo(Station5Phase.Step2_TopDownAndClassify, utcNow, "連續循環：進行下一工件判別...");
                }
                else
                {
                    LatchedWorkpiece = null;
                    SetOutput(commands, desiredY, Station5Io.Y15_RedLight, false, "循環結束滅紅燈");
                    SetOutput(commands, desiredY, Station5Io.Y17_GreenLight, true, "循環結束亮綠燈");
                    TransitionTo(Station5Phase.Step1_Standby, utcNow, $"作業完成！良品={GoodCount}，分流={DivertCount}。");
                }
                break;

            case Station5Phase.Step23_ReturnOpenGripper:
                SetOutput(commands, desiredY, Station5Io.Y15_RedLight, false, "復歸滅紅燈");
                SetOutput(commands, desiredY, Station5Io.Y17_GreenLight, false, "復歸滅綠燈");
                UpdateYellowBlink(commands, desiredY, utcNow);
                EnsureSingleOrDouble(commands, desiredY, Station5Io.Y0_TopCylDown, Station5Io.Y4_AuxTopUpOrFlip, Config.UseDoubleSolenoidForA, activateMain: false, "復歸頂料缸上升");
                EnsureSingleOrDouble(commands, desiredY, Station5Io.Y3_VertCylDown, Station5Io.Y7_AuxVertUpOrDivert, Config.UseDoubleSolenoidForC, activateMain: false, "復歸垂直缸上升");
                SetPairedOutput(commands, desiredY, Station5Io.Y11_GripperOpen, Station5Io.Y10_GripperClose, true, "復歸夾爪打開 D-");

                if (elapsed >= Config.GripperActionDelay)
                {
                    SetOutput(commands, desiredY, Station5Io.Y11_GripperOpen, false, "復歸夾爪打開完成");
                    TransitionTo(Station5Phase.Step24_ReturnHorizBack, utcNow, "原點復歸：水平缸縮回 B-...");
                }
                break;

            case Station5Phase.Step24_ReturnHorizBack:
                UpdateYellowBlink(commands, desiredY, utcNow);
                if (currentX[Station5Io.X2_HorizCylBack])
                {
                    SetOutput(commands, desiredY, Station5Io.Y2_HorizCylBackward, false, "水平缸已回後端停止 B-");
                    TransitionTo(Station5Phase.Step25_ReturnTrayHome, utcNow, "原點復歸：整列盤退回格位 0...");
                }
                else
                {
                    SetPairedOutput(commands, desiredY, Station5Io.Y2_HorizCylBackward, Station5Io.Y1_HorizCylForward, true, "復歸水平缸縮回 B-");
                }
                break;

            case Station5Phase.Step25_ReturnTrayHome:
                UpdateYellowBlink(commands, desiredY, utcNow);
                if (currentX[Station5Io.X5_Slot0])
                {
                    SetOutput(commands, desiredY, Station5Io.Y6_TrayBackward, false, "整列盤已回格位 0 停止 R2");
                    TransitionTo(Station5Phase.Step26_ReturnComplete, utcNow, "原點檢查中...");
                }
                else
                {
                    SetPairedOutput(commands, desiredY, Station5Io.Y6_TrayBackward, Station5Io.Y5_TrayForward, true, "復歸整列盤退回 R2+");
                }
                break;

            case Station5Phase.Step26_ReturnComplete:
                if (IsAtOrigin(currentX))
                {
                    if (Config.UseDoubleSolenoidForA)
                    {
                        SetOutput(commands, desiredY, Station5Io.Y4_AuxTopUpOrFlip, false, "復歸完成關閉 A-");
                    }
                    if (Config.UseDoubleSolenoidForC)
                    {
                        SetOutput(commands, desiredY, Station5Io.Y7_AuxVertUpOrDivert, false, "復歸完成關閉 C-");
                    }

                    SetOutput(commands, desiredY, Station5Io.Y16_YellowLight, false, "復歸完成滅黃燈");
                    SetOutput(commands, desiredY, Station5Io.Y17_GreenLight, true, "復歸完成亮綠燈");
                    HasCompletedOriginReturn = true;
                    TransitionTo(Station5Phase.Step1_Standby, utcNow, "原點復歸完成，系統待機中。");
                }
                else
                {
                    UpdateYellowBlink(commands, desiredY, utcNow);
                }
                break;
        }

        return commands;
    }

    private bool IsAutoOrReturnRunning() => Phase is
        Station5Phase.Step2_TopDownAndClassify or
        Station5Phase.Step3_TopUp or
        Station5Phase.Step4_HorizExtend or
        Station5Phase.Step5_VertDownPick or
        Station5Phase.Step6_GripperClose or
        Station5Phase.Step7_VertUpPick or
        Station5Phase.Step8_HorizRetract or
        Station5Phase.Step8B_PostureFlip or
        Station5Phase.Step9_TrayAdvance or
        Station5Phase.Step10_VertDownPlace or
        Station5Phase.Step11_GripperOpen or
        Station5Phase.Step13_VertUpPlace or
        Station5Phase.Step14_TrayRetract or
        Station5Phase.Step15_CompleteAndCount or
        Station5Phase.Step23_ReturnOpenGripper or
        Station5Phase.Step24_ReturnHorizBack or
        Station5Phase.Step25_ReturnTrayHome or
        Station5Phase.Step26_ReturnComplete;

    private TargetTraySlot ResolveTargetSlot()
    {
        if (LatchedWorkpiece is null)
        {
            return TargetTraySlot.Slot0_P0;
        }

        if (ActiveAutoMode == AutoCycleMode.PostureSpecialFunc && LatchedWorkpiece.Classification == WorkpieceClassification.PostureAdjust)
        {
            return TargetTraySlot.Slot0_P0;
        }

        return LatchedWorkpiece.TargetSlot;
    }

    private static bool IsSlotSensorReached(ReadOnlySpan<bool> x, TargetTraySlot slot) => slot switch
    {
        TargetTraySlot.Slot0_P0 => x[Station5Io.X5_Slot0],
        TargetTraySlot.Slot1Or2_P1 => x[Station5Io.X6_Slot1Or2],
        TargetTraySlot.Slot3_P2 => x[Station5Io.X7_Slot3],
        _ => x[Station5Io.X5_Slot0]
    };

    private void ApplyEmergencyOutputs(List<YOutputCommand> commands, ReadOnlySpan<bool> currentX, bool[] desiredY, string reasonPrefix)
    {
        // 急停時切斷馬達、水平缸、夾爪與所有指示燈，垂直缸/頂料缸關閉下降輸出使其上升
        int[] forceOffIndices =
        [
            Station5Io.Y0_TopCylDown,
            Station5Io.Y1_HorizCylForward,
            Station5Io.Y2_HorizCylBackward,
            Station5Io.Y3_VertCylDown,
            Station5Io.Y4_AuxTopUpOrFlip,
            Station5Io.Y5_TrayForward,
            Station5Io.Y6_TrayBackward,
            Station5Io.Y10_GripperClose,
            Station5Io.Y11_GripperOpen,
            Station5Io.Y15_RedLight,
            Station5Io.Y16_YellowLight,
            Station5Io.Y17_GreenLight
        ];

        foreach (int idx in forceOffIndices)
        {
            SetOutput(commands, desiredY, idx, false, $"{reasonPrefix}關閉 {Fx3uProtocol.GetPointName("Y", idx)}");
        }

        if (Config.UseDoubleSolenoidForC && !currentX[Station5Io.X4_VertCylUp])
        {
            SetOutput(commands, desiredY, Station5Io.Y7_AuxVertUpOrDivert, true, $"{reasonPrefix}雙線圈上升垂直缸");
        }
        else
        {
            SetOutput(commands, desiredY, Station5Io.Y7_AuxVertUpOrDivert, false, $"{reasonPrefix}關閉 Y7");
        }
    }

    private void UpdateYellowBlink(List<YOutputCommand> commands, bool[] desiredY, DateTime utcNow)
    {
        if (utcNow - _lastBlinkToggleUtc >= Config.YellowBlinkHalfPeriod)
        {
            _yellowBlinkOn = !_yellowBlinkOn;
            _lastBlinkToggleUtc = utcNow;
        }

        SetOutput(commands, desiredY, Station5Io.Y16_YellowLight, _yellowBlinkOn, "原點復歸黃燈閃爍");
    }

    private static void EnsureSingleOrDouble(
        List<YOutputCommand> commands,
        bool[] desiredY,
        int mainIndex,
        int returnIndex,
        bool isDoubleSolenoid,
        bool activateMain,
        string reason)
    {
        if (isDoubleSolenoid)
        {
            if (activateMain)
            {
                SetPairedOutput(commands, desiredY, mainIndex, returnIndex, true, reason);
            }
            else
            {
                SetPairedOutput(commands, desiredY, returnIndex, mainIndex, true, reason);
            }
        }
        else
        {
            SetOutput(commands, desiredY, mainIndex, activateMain, reason);
        }
    }

    private static void SetPairedOutput(
        List<YOutputCommand> commands,
        bool[] desiredY,
        int targetIndex,
        int oppositeIndex,
        bool turnOn,
        string reason)
    {
        if (turnOn && desiredY[oppositeIndex])
        {
            SetOutput(commands, desiredY, oppositeIndex, false, $"{reason}（互斥關閉對向）");
        }

        SetOutput(commands, desiredY, targetIndex, turnOn, reason);
    }

    private static void SetOutput(List<YOutputCommand> commands, bool[] desiredY, int index, bool state, string reason)
    {
        if (desiredY[index] == state)
        {
            return;
        }

        desiredY[index] = state;
        commands.Add(new YOutputCommand(index, state, reason));
    }

    private int? GetOppositeCoilIndex(int pointIndex) => pointIndex switch
    {
        Station5Io.Y1_HorizCylForward => Station5Io.Y2_HorizCylBackward,
        Station5Io.Y2_HorizCylBackward => Station5Io.Y1_HorizCylForward,
        Station5Io.Y5_TrayForward => Station5Io.Y6_TrayBackward,
        Station5Io.Y6_TrayBackward => Station5Io.Y5_TrayForward,
        Station5Io.Y10_GripperClose => Station5Io.Y11_GripperOpen,
        Station5Io.Y11_GripperOpen => Station5Io.Y10_GripperClose,
        Station5Io.Y0_TopCylDown when Config.UseDoubleSolenoidForA => Station5Io.Y4_AuxTopUpOrFlip,
        Station5Io.Y4_AuxTopUpOrFlip when Config.UseDoubleSolenoidForA => Station5Io.Y0_TopCylDown,
        Station5Io.Y3_VertCylDown when Config.UseDoubleSolenoidForC => Station5Io.Y7_AuxVertUpOrDivert,
        Station5Io.Y7_AuxVertUpOrDivert when Config.UseDoubleSolenoidForC => Station5Io.Y3_VertCylDown,
        _ => null
    };

    private void TransitionTo(Station5Phase nextPhase, DateTime utcNow, string message)
    {
        Phase = nextPhase;
        _phaseEnteredUtc = utcNow;
        LastStatusMessage = message;
    }

    private void UpdateEdgeMemory(ReadOnlySpan<bool> currentX)
    {
        _prevPhysicalStartReset = currentX[Station5Io.X16_StartReset];
        _hasPrevPhysicalStartReset = true;
    }
}
