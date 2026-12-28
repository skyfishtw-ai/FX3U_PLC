using Fx3uPlcMonitor.Communication;

namespace Fx3uPlcMonitor.Station5;

/// <summary>
/// 機電整合丙級第二題工件種類（依重量判別感測器 s1、s2 組合）。
/// </summary>
public enum Q2WorkpieceType
{
    None = 0,
    RoundAluminum = 1,  // 圓形鋁料（輕）：s1=1, s2=0 -> 格位 0 (p0)
    SquarePlastic = 2,  // 方形塑料（中）：s1=1, s2=1 -> 格位 3 (p2)（換位時至格位 2 / p1）
    SquareAluminum = 3  // 方形鋁料（重）：s1=0, s2=1 -> 格位 2 (p1)（換位時至格位 3 / p2）
}

/// <summary>
/// 出料目標格位。
/// </summary>
public enum Q2TargetSlot
{
    Slot0_P0 = 0, // 格位 0 (p0 / X5)
    Slot2_P1 = 2, // 格位 2 (p1 / X6)
    Slot3_P2 = 3  // 格位 3 (p2 / X7)
}

/// <summary>
/// 工作模式（對應 COS2 三段切換開關）。
/// </summary>
public enum Q2CycleMode
{
    SingleCycle,     // 單一循環（COS2 中位：COS2_L=0, COS2_R=0）
    ContinuousCycle, // 連續循環（COS2 右切：COS2_R=1）
    SpecialSwap      // 指定功能換位（COS2 左切：COS2_L=1）
}

/// <summary>
/// 步進狀態機階段（對照 04.流程圖.png 步進編號）。
/// </summary>
public enum Q2Phase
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
    Step9_TrayAdvance = 9,
    Step10_VertDownPlace = 10,
    Step11_GripperOpen = 11,
    Step13_VertUpPlace = 13,
    Step14_TrayRetract = 14,
    Step15_CompleteAndCount = 15,
    Step15_WaitingNextFeed = 16,
    Step22_EmergencyStop = 22,
    Step23_ReturnOpenGripper = 23,
    Step24_ReturnHorizBack = 24,
    Step25_ReturnTrayHome = 25,
    Step26_ReturnComplete = 26,
    ManualMode = 90
}

/// <summary>
/// 工件感測判別結果。
/// </summary>
public sealed record Q2WorkpieceInfo(
    Q2WorkpieceType WorkpieceType,
    bool HasWorkpiece,
    bool HasFeedSensor,
    string MaterialName,
    string ColorName,
    string WeightClass,
    string PostureDescription,
    Q2TargetSlot DefaultSlot);

/// <summary>
/// 依 X10 (s0)、X11 (s1)、X12 (s2) 判別三種工件與預設出料格位。
/// </summary>
public static class Q2WorkpieceClassifier
{
    public static Q2WorkpieceInfo Classify(ReadOnlySpan<bool> xStates)
    {
        if (xStates.Length <= MechatronicsQ2Map.X12_s2)
        {
            throw new ArgumentException("X 狀態陣列長度不足 16 點。", nameof(xStates));
        }

        return Classify(
            xStates[MechatronicsQ2Map.X10_s0],
            xStates[MechatronicsQ2Map.X11_s1],
            xStates[MechatronicsQ2Map.X12_s2]);
    }

    public static Q2WorkpieceInfo Classify(bool s1, bool s2) => Classify(s1 || s2, s1, s2);

    public static Q2WorkpieceInfo Classify(bool s0, bool s1, bool s2)
    {
        return (s1, s2) switch
        {
            (true, false) => new Q2WorkpieceInfo(
                Q2WorkpieceType.RoundAluminum,
                HasWorkpiece: true,
                HasFeedSensor: s0,
                MaterialName: "圓形鋁料",
                ColorName: "銀色 / 鋁料",
                WeightClass: "輕",
                PostureDescription: "圓柱正位",
                DefaultSlot: Q2TargetSlot.Slot0_P0),

            (true, true) => new Q2WorkpieceInfo(
                Q2WorkpieceType.SquarePlastic,
                HasWorkpiece: true,
                HasFeedSensor: s0,
                MaterialName: "方形塑料",
                ColorName: "白色 / 塑料",
                WeightClass: "中",
                PostureDescription: "方形正位",
                DefaultSlot: Q2TargetSlot.Slot3_P2),

            (false, true) => new Q2WorkpieceInfo(
                Q2WorkpieceType.SquareAluminum,
                HasWorkpiece: true,
                HasFeedSensor: s0,
                MaterialName: "方形鋁料",
                ColorName: "銀色 / 鋁料",
                WeightClass: "重",
                PostureDescription: "方形正位",
                DefaultSlot: Q2TargetSlot.Slot2_P1),

            (false, false) => new Q2WorkpieceInfo(
                Q2WorkpieceType.None,
                HasWorkpiece: false,
                HasFeedSensor: s0,
                MaterialName: s0 ? "待判別工件" : "無工件",
                ColorName: s0 ? "進料感測中" : "無",
                WeightClass: "無",
                PostureDescription: s0 ? "進料待秤重" : "無",
                DefaultSlot: Q2TargetSlot.Slot0_P0)
        };
    }
}

/// <summary>
/// 機電整合丙級第二題時序與互鎖組態。
/// </summary>
public sealed class Q2Config
{
    public bool RequirePanelCos1Interlock { get; set; } = true;
    public bool RequirePanelCos2Interlock { get; set; }
    public TimeSpan SensorSettleDelay { get; set; } = TimeSpan.FromMilliseconds(1200);
    public TimeSpan GripperActionDelay { get; set; } = TimeSpan.FromMilliseconds(1000);
    public TimeSpan YellowBlinkHalfPeriod { get; set; } = TimeSpan.FromMilliseconds(500);

    public static string GetSlotDisplayName(Q2TargetSlot slot) => slot switch
    {
        Q2TargetSlot.Slot0_P0 => "格位 0 (p0)",
        Q2TargetSlot.Slot2_P1 => "格位 2 (p1)",
        Q2TargetSlot.Slot3_P2 => "格位 3 (p2)",
        _ => "-"
    };
}

/// <summary>
/// 機電整合丙級第二題（E5）PC 端步進狀態機，整合三種工件判別、手動/自動/換位/原點復歸與雙重急停互鎖。
/// </summary>
public sealed class Q2StateMachine
{
    private DateTime _phaseEnteredUtc;
    private DateTime _lastBlinkToggleUtc;
    private bool _yellowBlinkOn;
    private bool _prevPhysicalStartReset;
    private bool _hasPrevPhysicalStartReset;
    private bool _prevPanelCos2Continuous;
    private bool _prevPanelCos2Special;
    private bool _hasPrevPanelCos2;

    public Q2Config Config { get; }

    public Q2Phase Phase { get; private set; } = Q2Phase.NeedsOriginReturn;
    public Q2CycleMode ActiveMode { get; private set; } = Q2CycleMode.SingleCycle;

    public bool SoftwareEmsLatched { get; private set; }
    public bool PhysicalEmsTripped { get; private set; }
    public bool IsEmergencyActive => SoftwareEmsLatched || PhysicalEmsTripped;

    public bool HasCompletedOriginReturn { get; private set; }
    public bool IsGripperClosed { get; private set; }

    public Q2WorkpieceInfo LiveWorkpiece { get; private set; }
    public Q2WorkpieceInfo? LatchedWorkpiece { get; private set; }
    public Q2WorkpieceInfo DisplayWorkpiece => LatchedWorkpiece ?? LiveWorkpiece;

    public string MaterialDisplayName => DisplayWorkpiece.HasWorkpiece
        ? $"{DisplayWorkpiece.MaterialName} ({DisplayWorkpiece.WeightClass})"
        : DisplayWorkpiece.MaterialName;

    public string ColorDisplayName => DisplayWorkpiece.ColorName;

    public string PostureStatusText
    {
        get
        {
            if (IsEmergencyActive)
            {
                return IsGripperClosed ? "急停鎖定（夾爪維持夾持不可掉落）" : "急停鎖定（夾爪打開）";
            }

            if (IsGripperClosed)
            {
                return "夾爪夾持搬送中";
            }

            return Phase switch
            {
                Q2Phase.Step2_TopDownAndClassify or Q2Phase.Step3_TopUp => "重量判別中",
                Q2Phase.Step23_ReturnOpenGripper or Q2Phase.Step24_ReturnHorizBack or Q2Phase.Step25_ReturnTrayHome or Q2Phase.Step26_ReturnComplete => "原點復歸動作中",
                Q2Phase.ManualMode => "手動單動中",
                _ => DisplayWorkpiece.PostureDescription
            };
        }
    }

    public string StepDisplayText => GetStepDisplayText();

    // 計數屬性：良品（圓形鋁料 / 格位0）、分流（方形塑料與方形鋁料 / 格位2,3）及各格位與材質明細
    public int GoodCount { get; private set; }
    public int DivertCount { get; private set; }
    public int Slot0Count { get; private set; }
    public int Slot2Count { get; private set; }
    public int Slot3Count { get; private set; }
    public int RoundAluminumCount { get; private set; }
    public int SquarePlasticCount { get; private set; }
    public int SquareAluminumCount { get; private set; }
    public int TotalProcessedCount => RoundAluminumCount + SquarePlasticCount + SquareAluminumCount;

    public string LastStatusMessage { get; private set; } = "系統待命中，請先執行原點復歸。";

    public Q2StateMachine(Q2Config? config = null)
    {
        Config = config ?? new Q2Config();
        LiveWorkpiece = Q2WorkpieceClassifier.Classify(false, false, false);
        _phaseEnteredUtc = DateTime.UtcNow;
        _lastBlinkToggleUtc = _phaseEnteredUtc;
    }

    public static bool IsAtOrigin(ReadOnlySpan<bool> xStates)
    {
        if (xStates.Length < Fx3uProtocol.PointCount)
        {
            throw new ArgumentException("X 狀態陣列長度必須為 16。", nameof(xStates));
        }

        return xStates[MechatronicsQ2Map.X0_a0]
            && xStates[MechatronicsQ2Map.X2_b0]
            && xStates[MechatronicsQ2Map.X4_c0]
            && xStates[MechatronicsQ2Map.X5_p0];
    }

    public static Q2TargetSlot ResolveTargetSlot(Q2WorkpieceType workpieceType, Q2CycleMode mode)
    {
        return (workpieceType, mode) switch
        {
            (Q2WorkpieceType.RoundAluminum, _) => Q2TargetSlot.Slot0_P0,
            (Q2WorkpieceType.SquarePlastic, Q2CycleMode.SpecialSwap) => Q2TargetSlot.Slot2_P1,
            (Q2WorkpieceType.SquarePlastic, _) => Q2TargetSlot.Slot3_P2,
            (Q2WorkpieceType.SquareAluminum, Q2CycleMode.SpecialSwap) => Q2TargetSlot.Slot3_P2,
            (Q2WorkpieceType.SquareAluminum, _) => Q2TargetSlot.Slot2_P1,
            _ => Q2TargetSlot.Slot0_P0
        };
    }

    public string GetStepDisplayText() => Phase switch
    {
        Q2Phase.NeedsOriginReturn => "待機 (尚未原點復歸)",
        Q2Phase.Step1_Standby => "Step 01 - 原點待機中 (GL 亮)",
        Q2Phase.Step2_TopDownAndClassify => "Step 02 - 頂料缸下降 A / 重量料件判別 (T1)",
        Q2Phase.Step3_TopUp => "Step 03 - 頂料缸上升等待 a0",
        Q2Phase.Step4_HorizExtend => "Step 04 - 水平缸伸出 B+ 等待 b1",
        Q2Phase.Step5_VertDownPick => "Step 05 - 垂直缸下降 C 等待 c1",
        Q2Phase.Step6_GripperClose => "Step 06 - 夾爪閉合 D+ (T2)",
        Q2Phase.Step7_VertUpPick => "Step 07 - 垂直缸上升等待 c0",
        Q2Phase.Step8_HorizRetract => "Step 08 - 水平缸縮回 B- 等待 b0",
        Q2Phase.Step9_TrayAdvance => "Step 09 - 整列盤前進 R1+ 至目標格位",
        Q2Phase.Step10_VertDownPlace => "Step 10 - 垂直缸下降 C 放料等待 c1",
        Q2Phase.Step11_GripperOpen => "Step 11 - 夾爪打開 D- (T3)",
        Q2Phase.Step13_VertUpPlace => "Step 13 - 垂直缸上升等待 c0",
        Q2Phase.Step14_TrayRetract => "Step 14 - 整列盤後退 R2+ 回原點 p0",
        Q2Phase.Step15_CompleteAndCount => "Step 15 - 模式判別與計數統計",
        Q2Phase.Step15_WaitingNextFeed => "Step 15 - 連續/換位待機：等待進料 s0",
        Q2Phase.Step22_EmergencyStop => "Step 22 - 緊急停止鎖定中 (EMS)",
        Q2Phase.Step23_ReturnOpenGripper => "Step 23 - 原點復歸：夾爪打開 D- (T3)",
        Q2Phase.Step24_ReturnHorizBack => "Step 24 - 原點復歸：水平缸縮回 B-",
        Q2Phase.Step25_ReturnTrayHome => "Step 25 - 原點復歸：整列盤退回 p0",
        Q2Phase.Step26_ReturnComplete => "Step 26 - 原點復歸完成",
        Q2Phase.ManualMode => "手動單動模式",
        _ => Phase.ToString()
    };

    public void ResetCounters()
    {
        GoodCount = 0;
        DivertCount = 0;
        Slot0Count = 0;
        Slot2Count = 0;
        Slot3Count = 0;
        RoundAluminumCount = 0;
        SquarePlasticCount = 0;
        SquareAluminumCount = 0;
    }

    public IReadOnlyList<YOutputCommand> TriggerSoftwareEms(ReadOnlySpan<bool> currentX, ReadOnlySpan<bool> currentY, DateTime utcNow)
    {
        ValidateIoLengths(currentX, currentY);
        SoftwareEmsLatched = true;
        HasCompletedOriginReturn = false;
        LatchedWorkpiece = null;
        TransitionTo(Q2Phase.Step22_EmergencyStop, utcNow, "軟體急停已觸發！切斷馬達與下降電磁閥，夾爪維持原狀態。");

        var commands = new List<YOutputCommand>();
        bool[] desiredY = currentY.ToArray();
        ApplyEmergencyOutputs(commands, desiredY, "軟體急停");
        return commands;
    }

    public bool TryClearSoftwareEms(ReadOnlySpan<bool> currentX, out string message)
    {
        ValidateXLength(currentX);
        PhysicalEmsTripped = !currentX[MechatronicsQ2Map.X17_EMS];
        if (PhysicalEmsTripped)
        {
            message = "實體緊急停止開關 (X17 NC) 尚未復位（目前為 OFF），無法解除急停！";
            return false;
        }

        SoftwareEmsLatched = false;
        if (Phase == Q2Phase.Step22_EmergencyStop)
        {
            Phase = Q2Phase.NeedsOriginReturn;
            HasCompletedOriginReturn = false;
            LastStatusMessage = "急停已解除，必須先執行原點復歸才可啟動自動。";
        }

        message = LastStatusMessage;
        return true;
    }

    public Station5CommandResult RequestOriginReturn(ReadOnlySpan<bool> currentX, DateTime utcNow)
    {
        ValidateXLength(currentX);
        PhysicalEmsTripped = !currentX[MechatronicsQ2Map.X17_EMS];
        if (IsEmergencyActive)
        {
            return new Station5CommandResult(false, "急停狀態中，未解除急停前 ST/RST 無效。", []);
        }

        if (Config.RequirePanelCos1Interlock && currentX[MechatronicsQ2Map.X13_COS1])
        {
            return new Station5CommandResult(false, "COS1 (X13) 目前在「工作模式 (ON)」，請切回「復歸模式 (OFF)」後再啟動原點復歸。", []);
        }

        if (IsAutoOrReturnRunning())
        {
            return new Station5CommandResult(false, "流程運轉中，無法重複啟動原點復歸。", []);
        }

        HasCompletedOriginReturn = false;
        LatchedWorkpiece = null;
        _yellowBlinkOn = true;
        _lastBlinkToggleUtc = utcNow;
        TransitionTo(Q2Phase.Step23_ReturnOpenGripper, utcNow, "開始原點復歸：夾爪打開 D- (黃燈 0.5s 閃爍)...");
        return new Station5CommandResult(true, LastStatusMessage, []);
    }

    public Station5CommandResult RequestStartAuto(Q2CycleMode mode, ReadOnlySpan<bool> currentX, DateTime utcNow)
    {
        ValidateXLength(currentX);
        PhysicalEmsTripped = !currentX[MechatronicsQ2Map.X17_EMS];
        if (IsEmergencyActive)
        {
            return new Station5CommandResult(false, "急停狀態中，禁止啟動自動流程。", []);
        }

        if (Config.RequirePanelCos1Interlock && !currentX[MechatronicsQ2Map.X13_COS1])
        {
            return new Station5CommandResult(false, "COS1 (X13) 目前在「復歸模式 (OFF)」，請切至「工作模式 (ON)」後再啟動自動。", []);
        }

        if (Config.RequirePanelCos2Interlock)
        {
            Q2CycleMode panelMode = ReadPanelCycleMode(currentX);
            if (panelMode != mode)
            {
                return new Station5CommandResult(false, $"面板 COS2 目前設定為 {panelMode}，與要求模式 {mode} 不符。", []);
            }
        }

        if (!HasCompletedOriginReturn || !IsAtOrigin(currentX))
        {
            return new Station5CommandResult(false, "機台尚未完成原點復歸或不在機械原點 (a0/b0/c0/p0)，請先執行原點復歸。", []);
        }

        if (IsAutoOrReturnRunning())
        {
            return new Station5CommandResult(false, "自動或原點復歸流程運轉中。", []);
        }

        Q2WorkpieceInfo detected = Q2WorkpieceClassifier.Classify(currentX);
        if (!detected.HasWorkpiece && !detected.HasFeedSensor)
        {
            return new Station5CommandResult(false, "進料感測區無工件（s0/s1/s2 皆為 OFF），請先投入測試工件。", []);
        }

        ActiveMode = mode;
        LatchedWorkpiece = detected.HasWorkpiece ? detected : null;
        TransitionTo(Q2Phase.Step2_TopDownAndClassify, utcNow, $"啟動自動 ({FormatModeName(mode)})：頂料缸下降 A 與重量判別...");
        return new Station5CommandResult(true, LastStatusMessage, []);
    }

    public Station5CommandResult RequestManualMode(ReadOnlySpan<bool> currentX, DateTime utcNow)
    {
        ValidateXLength(currentX);
        PhysicalEmsTripped = !currentX[MechatronicsQ2Map.X17_EMS];
        if (IsEmergencyActive)
        {
            return new Station5CommandResult(false, "急停狀態中，無法切換手動模式。", []);
        }

        if (IsAutoOrReturnRunning())
        {
            return new Station5CommandResult(false, "自動或原點復歸運轉中，禁止切換手動模式。", []);
        }

        TransitionTo(Q2Phase.ManualMode, utcNow, "已切換至手動單動模式。");
        return new Station5CommandResult(true, LastStatusMessage, []);
    }

    public Station5CommandResult RequestManualOutput(
        int pointIndex,
        bool turnOn,
        ReadOnlySpan<bool> currentX,
        ReadOnlySpan<bool> currentY,
        DateTime utcNow)
    {
        ValidateIoLengths(currentX, currentY);
        PhysicalEmsTripped = !currentX[MechatronicsQ2Map.X17_EMS];
        if (IsEmergencyActive)
        {
            return new Station5CommandResult(false, "急停狀態中，所有手動輸出已鎖定。", []);
        }

        if (IsAutoOrReturnRunning())
        {
            return new Station5CommandResult(false, "自動或原點復歸進行中，禁止手動強制 Y 接點。", []);
        }

        if (Phase != Q2Phase.ManualMode)
        {
            Phase = Q2Phase.ManualMode;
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
        if (pointIndex == MechatronicsQ2Map.Y10_DPlus && turnOn)
        {
            IsGripperClosed = true;
        }
        else if (pointIndex == MechatronicsQ2Map.Y11_DMinus && turnOn)
        {
            IsGripperClosed = false;
        }

        LastStatusMessage = $"手動執行：{MechatronicsQ2Map.GetOutputDisplayLabel(pointIndex)} {(turnOn ? "ON" : "OFF")}";
        _phaseEnteredUtc = utcNow;
        return new Station5CommandResult(true, LastStatusMessage, commands);
    }

    /// <summary>
    /// 於每次輪詢讀取 X/Y 後推進步進狀態機，並回傳需要更新的 Y 指令清單。
    /// </summary>
    public IReadOnlyList<YOutputCommand> Update(ReadOnlySpan<bool> currentX, ReadOnlySpan<bool> currentY, DateTime utcNow)
    {
        ValidateIoLengths(currentX, currentY);

        var commands = new List<YOutputCommand>();
        bool[] desiredY = currentY.ToArray();

        LiveWorkpiece = Q2WorkpieceClassifier.Classify(currentX);
        bool prevPhysicalTrip = PhysicalEmsTripped;
        PhysicalEmsTripped = !currentX[MechatronicsQ2Map.X17_EMS];

        // 若實體夾爪輸出正在作動，更新夾爪保持狀態
        if (currentY[MechatronicsQ2Map.Y10_DPlus] && !currentY[MechatronicsQ2Map.Y11_DMinus])
        {
            IsGripperClosed = true;
        }
        else if (currentY[MechatronicsQ2Map.Y11_DMinus] && !currentY[MechatronicsQ2Map.Y10_DPlus])
        {
            IsGripperClosed = false;
        }

        // 1. 雙重急停互鎖（最高優先權）
        if (IsEmergencyActive)
        {
            if (Phase != Q2Phase.Step22_EmergencyStop || (!prevPhysicalTrip && PhysicalEmsTripped))
            {
                HasCompletedOriginReturn = false;
                LatchedWorkpiece = null;
                TransitionTo(
                    Q2Phase.Step22_EmergencyStop,
                    utcNow,
                    PhysicalEmsTripped
                        ? "實體急停開關 (X17=OFF) 觸發！切斷馬達與下降閥，夾爪維持夾持。"
                        : "軟體急停已觸發！切斷馬達與下降閥，夾爪維持夾持。");
            }

            ApplyEmergencyOutputs(commands, desiredY, "急停安全輸出");
            UpdateEdgeMemory(currentX);
            return commands;
        }

        // 實體急停恢復 ON（且無軟體急停鎖定）後，仍須先原點復歸才可啟動自動
        if (Phase == Q2Phase.Step22_EmergencyStop && !IsEmergencyActive)
        {
            TransitionTo(Q2Phase.NeedsOriginReturn, utcNow, "急停已解除，請先執行原點復歸。");
        }

        // 偵測面板 COS2 若在運轉中從連續/換位切回單一循環（中位），完成本循環即停機
        bool cos2L = currentX[MechatronicsQ2Map.X14_COS2_L];
        bool cos2R = currentX[MechatronicsQ2Map.X15_COS2_R];
        if (_hasPrevPanelCos2
            && (_prevPanelCos2Continuous || _prevPanelCos2Special)
            && !cos2L && !cos2R
            && (ActiveMode == Q2CycleMode.ContinuousCycle || ActiveMode == Q2CycleMode.SpecialSwap))
        {
            ActiveMode = Q2CycleMode.SingleCycle;
        }

        // 2. 偵測實體面板 ST/RST (X16) 上升緣
        bool physicalStRst = currentX[MechatronicsQ2Map.X16_ST_RST];
        bool stRstRisingEdge = _hasPrevPhysicalStartReset && !_prevPhysicalStartReset && physicalStRst;
        UpdateEdgeMemory(currentX);

        if (stRstRisingEdge && !IsAutoOrReturnRunning())
        {
            if (!currentX[MechatronicsQ2Map.X13_COS1])
            {
                RequestOriginReturn(currentX, utcNow);
            }
            else
            {
                Q2CycleMode panelMode = ReadPanelCycleMode(currentX);
                RequestStartAuto(panelMode, currentX, utcNow);
            }
        }

        // 3. 步進狀態推進
        TimeSpan elapsed = utcNow - _phaseEnteredUtc;
        switch (Phase)
        {
            case Q2Phase.NeedsOriginReturn:
                SetOutput(commands, desiredY, MechatronicsQ2Map.Y15_RL, false, "未復歸熄滅紅燈 RL");
                SetOutput(commands, desiredY, MechatronicsQ2Map.Y17_GL, false, "未復歸熄滅綠燈 GL");
                break;

            case Q2Phase.Step1_Standby:
                SetOutput(commands, desiredY, MechatronicsQ2Map.Y15_RL, false, "待機滅紅燈 RL");
                SetOutput(commands, desiredY, MechatronicsQ2Map.Y16_YL, false, "待機滅黃燈 YL");
                SetOutput(commands, desiredY, MechatronicsQ2Map.Y17_GL, true, "待機亮綠燈 GL");
                break;

            case Q2Phase.Step2_TopDownAndClassify:
                SetOutput(commands, desiredY, MechatronicsQ2Map.Y17_GL, false, "運轉滅綠燈 GL");
                SetOutput(commands, desiredY, MechatronicsQ2Map.Y15_RL, true, "運轉亮紅燈 RL");
                SetOutput(commands, desiredY, MechatronicsQ2Map.Y0_A, true, "頂料缸下降 A");

                if (elapsed >= Config.SensorSettleDelay)
                {
                    Q2WorkpieceInfo classified = Q2WorkpieceClassifier.Classify(currentX);
                    if (classified.HasWorkpiece)
                    {
                        LatchedWorkpiece = classified;
                    }

                    if (LatchedWorkpiece is { HasWorkpiece: true })
                    {
                        Q2TargetSlot slot = ResolveTargetSlot(LatchedWorkpiece.WorkpieceType, ActiveMode);
                        TransitionTo(
                            Q2Phase.Step3_TopUp,
                            utcNow,
                            $"判別：{LatchedWorkpiece.MaterialName}({LatchedWorkpiece.WeightClass}) → {Q2Config.GetSlotDisplayName(slot)}，頂料缸上升...");
                    }
                }
                break;

            case Q2Phase.Step3_TopUp:
                SetOutput(commands, desiredY, MechatronicsQ2Map.Y0_A, false, "頂料缸上升 A OFF");
                if (currentX[MechatronicsQ2Map.X0_a0])
                {
                    TransitionTo(Q2Phase.Step4_HorizExtend, utcNow, "頂料缸上端到位 a0，水平缸伸出 B+...");
                }
                break;

            case Q2Phase.Step4_HorizExtend:
                SetPairedOutput(commands, desiredY, MechatronicsQ2Map.Y1_BPlus, MechatronicsQ2Map.Y2_BMinus, true, "水平缸前進 B+");
                if (currentX[MechatronicsQ2Map.X1_b1])
                {
                    SetOutput(commands, desiredY, MechatronicsQ2Map.Y1_BPlus, false, "水平缸前端到位 b1 停止 B+");
                    TransitionTo(Q2Phase.Step5_VertDownPick, utcNow, "垂直缸下降 C 取料...");
                }
                break;

            case Q2Phase.Step5_VertDownPick:
                SetOutput(commands, desiredY, MechatronicsQ2Map.Y3_C, true, "垂直缸下降 C");
                if (currentX[MechatronicsQ2Map.X3_c1])
                {
                    TransitionTo(Q2Phase.Step6_GripperClose, utcNow, "夾爪閉合 D+ (T2)...");
                }
                break;

            case Q2Phase.Step6_GripperClose:
                SetPairedOutput(commands, desiredY, MechatronicsQ2Map.Y10_DPlus, MechatronicsQ2Map.Y11_DMinus, true, "夾爪閉合 D+");
                IsGripperClosed = true;
                if (elapsed >= Config.GripperActionDelay)
                {
                    SetOutput(commands, desiredY, MechatronicsQ2Map.Y10_DPlus, false, "夾爪閉合保持停止 D+");
                    TransitionTo(Q2Phase.Step7_VertUpPick, utcNow, "夾持完成，垂直缸上升...");
                }
                break;

            case Q2Phase.Step7_VertUpPick:
                SetOutput(commands, desiredY, MechatronicsQ2Map.Y3_C, false, "垂直缸上升 C OFF");
                if (currentX[MechatronicsQ2Map.X4_c0])
                {
                    TransitionTo(Q2Phase.Step8_HorizRetract, utcNow, "垂直缸上端到位 c0，水平缸縮回 B-...");
                }
                break;

            case Q2Phase.Step8_HorizRetract:
                SetPairedOutput(commands, desiredY, MechatronicsQ2Map.Y2_BMinus, MechatronicsQ2Map.Y1_BPlus, true, "水平缸後退 B-");
                if (currentX[MechatronicsQ2Map.X2_b0])
                {
                    SetOutput(commands, desiredY, MechatronicsQ2Map.Y2_BMinus, false, "水平缸後端到位 b0 停止 B-");
                    TransitionTo(Q2Phase.Step9_TrayAdvance, utcNow, "整列盤前進 R1+ 至目標格位...");
                }
                break;

            case Q2Phase.Step9_TrayAdvance:
            {
                Q2TargetSlot targetSlot = ResolveTargetSlot(LatchedWorkpiece?.WorkpieceType ?? Q2WorkpieceType.RoundAluminum, ActiveMode);
                if (IsSlotSensorReached(currentX, targetSlot))
                {
                    SetOutput(commands, desiredY, MechatronicsQ2Map.Y5_R1, false, "整列盤到達目標格位停止 R1");
                    TransitionTo(
                        Q2Phase.Step10_VertDownPlace,
                        utcNow,
                        $"已到達 {Q2Config.GetSlotDisplayName(targetSlot)}，垂直缸下降 C 放料...");
                }
                else
                {
                    SetPairedOutput(commands, desiredY, MechatronicsQ2Map.Y5_R1, MechatronicsQ2Map.Y6_R2, true, "整列盤前進 R1+");
                }
                break;
            }

            case Q2Phase.Step10_VertDownPlace:
                SetOutput(commands, desiredY, MechatronicsQ2Map.Y3_C, true, "垂直缸下降放料 C");
                if (currentX[MechatronicsQ2Map.X3_c1])
                {
                    TransitionTo(Q2Phase.Step11_GripperOpen, utcNow, "夾爪打開 D- (T3)...");
                }
                break;

            case Q2Phase.Step11_GripperOpen:
                SetPairedOutput(commands, desiredY, MechatronicsQ2Map.Y11_DMinus, MechatronicsQ2Map.Y10_DPlus, true, "夾爪打開 D-");
                IsGripperClosed = false;
                if (elapsed >= Config.GripperActionDelay)
                {
                    SetOutput(commands, desiredY, MechatronicsQ2Map.Y11_DMinus, false, "夾爪打開完成停止 D-");
                    TransitionTo(Q2Phase.Step13_VertUpPlace, utcNow, "放料完成，垂直缸上升...");
                }
                break;

            case Q2Phase.Step13_VertUpPlace:
                SetOutput(commands, desiredY, MechatronicsQ2Map.Y3_C, false, "垂直缸上升 C OFF");
                if (currentX[MechatronicsQ2Map.X4_c0])
                {
                    TransitionTo(Q2Phase.Step14_TrayRetract, utcNow, "整列盤後退 R2+ 回原點 p0...");
                }
                break;

            case Q2Phase.Step14_TrayRetract:
                if (currentX[MechatronicsQ2Map.X5_p0])
                {
                    SetOutput(commands, desiredY, MechatronicsQ2Map.Y6_R2, false, "整列盤回原點 p0 停止 R2");
                    TransitionTo(Q2Phase.Step15_CompleteAndCount, utcNow, "單件循環完成，統計計數...");
                }
                else
                {
                    SetPairedOutput(commands, desiredY, MechatronicsQ2Map.Y6_R2, MechatronicsQ2Map.Y5_R1, true, "整列盤後退 R2+");
                }
                break;

            case Q2Phase.Step15_CompleteAndCount:
            {
                if (LatchedWorkpiece is { HasWorkpiece: true } completed)
                {
                    Q2TargetSlot placedSlot = ResolveTargetSlot(completed.WorkpieceType, ActiveMode);
                    RecordWorkpieceCount(completed.WorkpieceType, placedSlot);
                }

                LatchedWorkpiece = null;
                bool isContinuousMode = ActiveMode is Q2CycleMode.ContinuousCycle or Q2CycleMode.SpecialSwap;
                if (isContinuousMode)
                {
                    if (LiveWorkpiece.HasWorkpiece || LiveWorkpiece.HasFeedSensor)
                    {
                        LatchedWorkpiece = LiveWorkpiece.HasWorkpiece ? LiveWorkpiece : null;
                        TransitionTo(Q2Phase.Step2_TopDownAndClassify, utcNow, "連續/換位循環：偵測下一進料，延時判別中...");
                    }
                    else
                    {
                        TransitionTo(Q2Phase.Step15_WaitingNextFeed, utcNow, "連續/換位待機：請投入下一工件 (s0) 或切回單一循環結束。");
                    }
                }
                else
                {
                    SetOutput(commands, desiredY, MechatronicsQ2Map.Y15_RL, false, "循環結束滅紅燈 RL");
                    SetOutput(commands, desiredY, MechatronicsQ2Map.Y17_GL, true, "循環結束亮綠燈 GL");
                    TransitionTo(Q2Phase.Step1_Standby, utcNow, $"作業完成！總計={TotalProcessedCount}（良品={GoodCount}，分流={DivertCount}）。");
                }
                break;
            }

            case Q2Phase.Step15_WaitingNextFeed:
                SetOutput(commands, desiredY, MechatronicsQ2Map.Y15_RL, true, "連續待機保持亮紅燈 RL");
                SetOutput(commands, desiredY, MechatronicsQ2Map.Y17_GL, false, "連續待機滅綠燈 GL");

                if (ActiveMode == Q2CycleMode.SingleCycle)
                {
                    SetOutput(commands, desiredY, MechatronicsQ2Map.Y15_RL, false, "切回單一循環滅紅燈 RL");
                    SetOutput(commands, desiredY, MechatronicsQ2Map.Y17_GL, true, "切回單一循環亮綠燈 GL");
                    TransitionTo(Q2Phase.Step1_Standby, utcNow, "已切回單一循環，回到原點待機。");
                }
                else if (LiveWorkpiece.HasWorkpiece || LiveWorkpiece.HasFeedSensor)
                {
                    LatchedWorkpiece = LiveWorkpiece.HasWorkpiece ? LiveWorkpiece : null;
                    TransitionTo(Q2Phase.Step2_TopDownAndClassify, utcNow, "偵測到進料工件，延時 1~2 秒開始判別...");
                }
                break;

            case Q2Phase.Step23_ReturnOpenGripper:
                SetOutput(commands, desiredY, MechatronicsQ2Map.Y15_RL, false, "復歸滅紅燈 RL");
                SetOutput(commands, desiredY, MechatronicsQ2Map.Y17_GL, false, "復歸滅綠燈 GL");
                SetOutput(commands, desiredY, MechatronicsQ2Map.Y0_A, false, "復歸頂料缸上升 A OFF");
                SetOutput(commands, desiredY, MechatronicsQ2Map.Y3_C, false, "復歸垂直缸上升 C OFF");
                UpdateYellowBlink(commands, desiredY, utcNow);
                SetPairedOutput(commands, desiredY, MechatronicsQ2Map.Y11_DMinus, MechatronicsQ2Map.Y10_DPlus, true, "原點復歸夾爪打開 D-");
                IsGripperClosed = false;

                if (elapsed >= Config.GripperActionDelay
                    && currentX[MechatronicsQ2Map.X0_a0]
                    && currentX[MechatronicsQ2Map.X4_c0])
                {
                    SetOutput(commands, desiredY, MechatronicsQ2Map.Y11_DMinus, false, "原點復歸夾爪打開完成");
                    TransitionTo(Q2Phase.Step24_ReturnHorizBack, utcNow, "原點復歸：水平缸縮回 B-...");
                }
                break;

            case Q2Phase.Step24_ReturnHorizBack:
                UpdateYellowBlink(commands, desiredY, utcNow);
                if (currentX[MechatronicsQ2Map.X2_b0])
                {
                    SetOutput(commands, desiredY, MechatronicsQ2Map.Y2_BMinus, false, "水平缸後端到位 b0 停止 B-");
                    TransitionTo(Q2Phase.Step25_ReturnTrayHome, utcNow, "原點復歸：整列盤退回 p0...");
                }
                else
                {
                    SetPairedOutput(commands, desiredY, MechatronicsQ2Map.Y2_BMinus, MechatronicsQ2Map.Y1_BPlus, true, "原點復歸水平缸縮回 B-");
                }
                break;

            case Q2Phase.Step25_ReturnTrayHome:
                UpdateYellowBlink(commands, desiredY, utcNow);
                if (currentX[MechatronicsQ2Map.X5_p0])
                {
                    SetOutput(commands, desiredY, MechatronicsQ2Map.Y6_R2, false, "整列盤回原點 p0 停止 R2");
                    TransitionTo(Q2Phase.Step26_ReturnComplete, utcNow, "原點確認中...");
                }
                else
                {
                    SetPairedOutput(commands, desiredY, MechatronicsQ2Map.Y6_R2, MechatronicsQ2Map.Y5_R1, true, "原點復歸整列盤退回 R2+");
                }
                break;

            case Q2Phase.Step26_ReturnComplete:
                if (IsAtOrigin(currentX))
                {
                    SetOutput(commands, desiredY, MechatronicsQ2Map.Y16_YL, false, "原點復歸完成滅黃燈 YL");
                    SetOutput(commands, desiredY, MechatronicsQ2Map.Y17_GL, true, "原點復歸完成亮綠燈 GL");
                    HasCompletedOriginReturn = true;
                    TransitionTo(Q2Phase.Step1_Standby, utcNow, "原點復歸完成，系統待機中。");
                }
                else if (!currentX[MechatronicsQ2Map.X2_b0])
                {
                    UpdateYellowBlink(commands, desiredY, utcNow);
                    TransitionTo(Q2Phase.Step24_ReturnHorizBack, utcNow, "偵測水平缸未回 b0，重新縮回 B-...");
                }
                else if (!currentX[MechatronicsQ2Map.X5_p0])
                {
                    UpdateYellowBlink(commands, desiredY, utcNow);
                    TransitionTo(Q2Phase.Step25_ReturnTrayHome, utcNow, "偵測整列盤未回 p0，重新退回 R2+...");
                }
                else
                {
                    UpdateYellowBlink(commands, desiredY, utcNow);
                }
                break;
        }

        return commands;
    }

    public static Q2CycleMode ReadPanelCycleMode(ReadOnlySpan<bool> xStates)
    {
        if (xStates[MechatronicsQ2Map.X14_COS2_L])
        {
            return Q2CycleMode.SpecialSwap;
        }

        if (xStates[MechatronicsQ2Map.X15_COS2_R])
        {
            return Q2CycleMode.ContinuousCycle;
        }

        return Q2CycleMode.SingleCycle;
    }

    private void RecordWorkpieceCount(Q2WorkpieceType type, Q2TargetSlot slot)
    {
        switch (type)
        {
            case Q2WorkpieceType.RoundAluminum:
                RoundAluminumCount++;
                GoodCount++;
                break;
            case Q2WorkpieceType.SquarePlastic:
                SquarePlasticCount++;
                DivertCount++;
                break;
            case Q2WorkpieceType.SquareAluminum:
                SquareAluminumCount++;
                DivertCount++;
                break;
        }

        switch (slot)
        {
            case Q2TargetSlot.Slot0_P0:
                Slot0Count++;
                break;
            case Q2TargetSlot.Slot2_P1:
                Slot2Count++;
                break;
            case Q2TargetSlot.Slot3_P2:
                Slot3Count++;
                break;
        }
    }

    private bool IsAutoOrReturnRunning() => Phase is
        Q2Phase.Step2_TopDownAndClassify or
        Q2Phase.Step3_TopUp or
        Q2Phase.Step4_HorizExtend or
        Q2Phase.Step5_VertDownPick or
        Q2Phase.Step6_GripperClose or
        Q2Phase.Step7_VertUpPick or
        Q2Phase.Step8_HorizRetract or
        Q2Phase.Step9_TrayAdvance or
        Q2Phase.Step10_VertDownPlace or
        Q2Phase.Step11_GripperOpen or
        Q2Phase.Step13_VertUpPlace or
        Q2Phase.Step14_TrayRetract or
        Q2Phase.Step15_CompleteAndCount or
        Q2Phase.Step15_WaitingNextFeed or
        Q2Phase.Step23_ReturnOpenGripper or
        Q2Phase.Step24_ReturnHorizBack or
        Q2Phase.Step25_ReturnTrayHome or
        Q2Phase.Step26_ReturnComplete;

    private static bool IsSlotSensorReached(ReadOnlySpan<bool> xStates, Q2TargetSlot slot) => slot switch
    {
        Q2TargetSlot.Slot0_P0 => xStates[MechatronicsQ2Map.X5_p0],
        Q2TargetSlot.Slot2_P1 => xStates[MechatronicsQ2Map.X6_p1],
        Q2TargetSlot.Slot3_P2 => xStates[MechatronicsQ2Map.X7_p2],
        _ => xStates[MechatronicsQ2Map.X5_p0]
    };

    private static void ApplyEmergencyOutputs(List<YOutputCommand> commands, bool[] desiredY, string reasonPrefix)
    {
        // 急停時切斷馬達(R1/R2)、氣壓缸(A/B+/B-/C)、燈號(RL/YL/GL)與夾爪電磁閥(D+/D-)
        // D+/D- 為雙線圈閥，同時斷電可保持急停前的夾持閉合狀態不掉落
        int[] forceOffIndices =
        [
            MechatronicsQ2Map.Y0_A,
            MechatronicsQ2Map.Y1_BPlus,
            MechatronicsQ2Map.Y2_BMinus,
            MechatronicsQ2Map.Y3_C,
            MechatronicsQ2Map.Y5_R1,
            MechatronicsQ2Map.Y6_R2,
            MechatronicsQ2Map.Y10_DPlus,
            MechatronicsQ2Map.Y11_DMinus,
            MechatronicsQ2Map.Y15_RL,
            MechatronicsQ2Map.Y16_YL,
            MechatronicsQ2Map.Y17_GL
        ];

        foreach (int idx in forceOffIndices)
        {
            SetOutput(commands, desiredY, idx, false, $"{reasonPrefix}關閉 {MechatronicsQ2Map.GetOutputDisplayLabel(idx)}");
        }
    }

    private void UpdateYellowBlink(List<YOutputCommand> commands, bool[] desiredY, DateTime utcNow)
    {
        if (utcNow - _lastBlinkToggleUtc >= Config.YellowBlinkHalfPeriod)
        {
            _yellowBlinkOn = !_yellowBlinkOn;
            _lastBlinkToggleUtc = utcNow;
        }

        SetOutput(commands, desiredY, MechatronicsQ2Map.Y16_YL, _yellowBlinkOn, "原點復歸黃燈 0.5s 閃爍");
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

    private static int? GetOppositeCoilIndex(int pointIndex) => pointIndex switch
    {
        MechatronicsQ2Map.Y1_BPlus => MechatronicsQ2Map.Y2_BMinus,
        MechatronicsQ2Map.Y2_BMinus => MechatronicsQ2Map.Y1_BPlus,
        MechatronicsQ2Map.Y5_R1 => MechatronicsQ2Map.Y6_R2,
        MechatronicsQ2Map.Y6_R2 => MechatronicsQ2Map.Y5_R1,
        MechatronicsQ2Map.Y10_DPlus => MechatronicsQ2Map.Y11_DMinus,
        MechatronicsQ2Map.Y11_DMinus => MechatronicsQ2Map.Y10_DPlus,
        _ => null
    };

    private static string FormatModeName(Q2CycleMode mode) => mode switch
    {
        Q2CycleMode.SingleCycle => "單一循環",
        Q2CycleMode.ContinuousCycle => "連續循環",
        Q2CycleMode.SpecialSwap => "指定功能換位",
        _ => mode.ToString()
    };

    private void TransitionTo(Q2Phase nextPhase, DateTime utcNow, string message)
    {
        Phase = nextPhase;
        _phaseEnteredUtc = utcNow;
        LastStatusMessage = message;
    }

    private void UpdateEdgeMemory(ReadOnlySpan<bool> currentX)
    {
        _prevPhysicalStartReset = currentX[MechatronicsQ2Map.X16_ST_RST];
        _hasPrevPhysicalStartReset = true;
        _prevPanelCos2Special = currentX[MechatronicsQ2Map.X14_COS2_L];
        _prevPanelCos2Continuous = currentX[MechatronicsQ2Map.X15_COS2_R];
        _hasPrevPanelCos2 = true;
    }

    private static void ValidateXLength(ReadOnlySpan<bool> currentX)
    {
        if (currentX.Length < Fx3uProtocol.PointCount)
        {
            throw new ArgumentException("X 狀態陣列長度必須為 16。", nameof(currentX));
        }
    }

    private static void ValidateIoLengths(ReadOnlySpan<bool> currentX, ReadOnlySpan<bool> currentY)
    {
        ValidateXLength(currentX);
        if (currentY.Length < Fx3uProtocol.PointCount)
        {
            throw new ArgumentException("Y 狀態陣列長度必須為 16。", nameof(currentY));
        }
    }
}
