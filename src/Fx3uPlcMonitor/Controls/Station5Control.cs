using Fx3uPlcMonitor.Communication;
using Fx3uPlcMonitor.Station5;

namespace Fx3uPlcMonitor.Controls;

/// <summary>
/// 機電整合丙級第五題（E5 重量判別與整列分類）專用人機操作與監視分頁控制項。
/// </summary>
public sealed class Station5Control : UserControl
{
    private readonly Label _lblEmsBanner = new();
    private readonly Label _lblColorValue = new();
    private readonly Label _lblColorSub = new();
    private readonly Label _lblPostureValue = new();
    private readonly Label _lblPostureSub = new();
    private readonly Label _lblStepValue = new();
    private readonly Label _lblStepMessage = new();
    private readonly Label _lblGoodCount = new();
    private readonly Label _lblDivertCount = new();
    private readonly Label _lblSlotCounts = new();

    private readonly ComboBox _cboAutoMode = new();
    private readonly Button _btnStartAuto = new();
    private readonly Button _btnOriginReturn = new();
    private readonly Button _btnManualMode = new();
    private readonly Button _btnSoftEms = new();
    private readonly Button _btnClearSoftEms = new();
    private readonly Button _btnResetCounts = new();

    private readonly CheckBox _chkCos1Interlock = new();
    private readonly CheckBox _chkCos2Interlock = new();

    private readonly Dictionary<int, LedIndicator> _xSensorLeds = new();
    private readonly Dictionary<int, LedIndicator> _yLightLeds = new();
    private readonly Dictionary<int, Button> _manualButtons = new();
    private readonly bool[] _lastYStates = new bool[Fx3uProtocol.PointCount];

    private readonly GroupBox _grpSimHelper = new();
    private readonly Button _btnSimRoundAl = new();
    private readonly Button _btnSimSquarePlastic = new();
    private readonly Button _btnSimSquareAl = new();
    private readonly Button _btnSimClearWork = new();
    private readonly CheckBox _chkSimCos1Work = new();
    private readonly CheckBox _chkSimEmsNormal = new();
    private readonly ComboBox _cboSimCos2Mode = new();
    private readonly Button _btnSimStRstPulse = new();

    private bool _suppressSimEvents;

    public event Action<Q2CycleMode>? StartAutoRequested;
    public event Action? OriginReturnRequested;
    public event Action? ManualModeRequested;
    public event Action? SoftwareEmsTriggered;
    public event Action? SoftwareEmsCleared;
    public event Action? ResetCountersRequested;
    public event Action<int, bool>? ManualOutputToggled;
    public event Action<bool, bool>? ConfigChanged;
    public event Action<Q2WorkpieceType>? SimWorkpieceSelected;
    public event Action<bool, Q2CycleMode, bool>? SimPanelChanged;
    public event Action? SimStartResetPulsed;
    public event Action? OpenSequenceFlowRequested;

    public Station5Control()
    {
        BackColor = Color.FromArgb(241, 245, 249);
        Padding = new Padding(8);
        AutoScroll = true;
        BuildLayout();
    }

    public void UpdateView(
        bool connected,
        bool isSimulation,
        ReadOnlySpan<bool> xStates,
        ReadOnlySpan<bool> yStates,
        Q2StateMachine sm)
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        if (InvokeRequired)
        {
            if (!IsHandleCreated)
            {
                return;
            }

            bool[] xCopy = xStates.ToArray();
            bool[] yCopy = yStates.ToArray();
            try
            {
                Invoke(() =>
                {
                    if (!IsDisposed && !Disposing)
                    {
                        UpdateViewCore(connected, isSimulation, xCopy, yCopy, sm);
                    }
                });
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }

            return;
        }

        UpdateViewCore(connected, isSimulation, xStates, yStates, sm);
    }

    private void UpdateViewCore(
        bool connected,
        bool isSimulation,
        ReadOnlySpan<bool> xStates,
        ReadOnlySpan<bool> yStates,
        Q2StateMachine sm)
    {
        yStates[..Fx3uProtocol.PointCount].CopyTo(_lastYStates);

        // 1. 雙重急停橫幅與鎖定
        bool emsActive = sm.IsEmergencyActive;
        if (emsActive)
        {
            _lblEmsBanner.BackColor = Color.FromArgb(220, 38, 38);
            _lblEmsBanner.ForeColor = Color.White;
            string reason = (sm.PhysicalEmsTripped, sm.SoftwareEmsLatched) switch
            {
                (true, true) => "實體急停 (X17=OFF) 與軟體急停皆已觸發 — 輸出全面鎖定（未解除前 ST/RST 無效）",
                (true, false) => "實體急停開關 (X17=OFF) 已觸發 — 輸出全面鎖定（解除後須執行原點復歸）",
                _ => "軟體急停已觸發 — 輸出全面鎖定（解除後須執行原點復歸）"
            };
            string gripperNote = sm.IsGripperClosed ? "｜夾爪維持夾持不可掉落" : string.Empty;
            _lblEmsBanner.Text = $"⚠ {reason}{gripperNote}";
        }
        else if (!connected)
        {
            _lblEmsBanner.BackColor = Color.FromArgb(226, 232, 240);
            _lblEmsBanner.ForeColor = Color.FromArgb(51, 65, 85);
            _lblEmsBanner.Text = "未連線至 PLC — 請先於上方工具列連線（或啟用離線模擬 MockFx3uClient）";
        }
        else if (sm.HasCompletedOriginReturn)
        {
            _lblEmsBanner.BackColor = Color.FromArgb(220, 252, 231);
            _lblEmsBanner.ForeColor = Color.FromArgb(21, 128, 61);
            _lblEmsBanner.Text = "● 安全互鎖正常 (X17=ON) — 原點就緒，可執行自動循環或手動單動";
        }
        else
        {
            _lblEmsBanner.BackColor = Color.FromArgb(254, 243, 199);
            _lblEmsBanner.ForeColor = Color.FromArgb(146, 64, 14);
            _lblEmsBanner.Text = "● 安全互鎖正常 (X17=ON) — 尚未完成原點復歸，請先執行「原點復歸」";
        }

        // 2. 工件顏色/材質、姿勢狀態、步進階段與計數
        Q2WorkpieceInfo wp = sm.DisplayWorkpiece;
        _lblColorValue.Text = sm.MaterialDisplayName;
        _lblColorValue.ForeColor = wp.WorkpieceType switch
        {
            Q2WorkpieceType.RoundAluminum => Color.FromArgb(22, 163, 74),
            Q2WorkpieceType.SquarePlastic => Color.FromArgb(37, 99, 235),
            Q2WorkpieceType.SquareAluminum => Color.FromArgb(217, 119, 6),
            _ => Color.FromArgb(100, 116, 139)
        };

        if (wp.HasWorkpiece)
        {
            Q2TargetSlot slot = Q2StateMachine.ResolveTargetSlot(wp.WorkpieceType, sm.ActiveMode);
            _lblColorSub.Text = $"{sm.ColorDisplayName} → {Q2Config.GetSlotDisplayName(slot)}";
        }
        else
        {
            _lblColorSub.Text = wp.HasFeedSensor
                ? "進料感測 s0=ON，等待重量判別..."
                : "等待進料感測 (X10 s0 / X11 s1 / X12 s2)";
        }

        _lblPostureValue.Text = sm.PostureStatusText;
        _lblPostureValue.ForeColor = emsActive
            ? Color.FromArgb(220, 38, 38)
            : sm.IsGripperClosed
                ? Color.FromArgb(37, 99, 235)
                : Color.FromArgb(15, 23, 42);
        _lblPostureSub.Text =
            $"s2s1s0={(xStates[MechatronicsQ2Map.X12_s2] ? 1 : 0)}{(xStates[MechatronicsQ2Map.X11_s1] ? 1 : 0)}{(xStates[MechatronicsQ2Map.X10_s0] ? 1 : 0)}｜夾爪:{(sm.IsGripperClosed ? "閉合" : "打開")}";

        _lblStepValue.Text = sm.StepDisplayText;
        _lblStepMessage.Text = sm.LastStatusMessage;
        _lblGoodCount.Text = sm.GoodCount.ToString();
        _lblDivertCount.Text = sm.DivertCount.ToString();
        _lblSlotCounts.Text = $"格0:{sm.Slot0Count}  格2:{sm.Slot2Count}  格3:{sm.Slot3Count}  (總:{sm.TotalProcessedCount})";

        // 3. 感測器與燈號更新
        foreach (var (idx, led) in _xSensorLeds)
        {
            led.IsOn = xStates[idx];
        }

        foreach (var (idx, led) in _yLightLeds)
        {
            led.IsOn = yStates[idx];
        }

        // 4. 按鈕啟用與互鎖狀態
        bool isRunning = sm.Phase is not (
            Q2Phase.NeedsOriginReturn or
            Q2Phase.Step1_Standby or
            Q2Phase.ManualMode or
            Q2Phase.Step22_EmergencyStop);

        _btnStartAuto.Enabled = connected && !emsActive && !isRunning;
        _btnOriginReturn.Enabled = connected && !emsActive && !isRunning;
        _btnManualMode.Enabled = connected && !emsActive && !isRunning;
        _btnSoftEms.Enabled = connected;
        _btnClearSoftEms.Enabled = connected && sm.SoftwareEmsLatched && !sm.PhysicalEmsTripped;

        bool manualAllowed = connected && !emsActive && !isRunning;
        foreach (var (yIdx, btn) in _manualButtons)
        {
            btn.Enabled = manualAllowed;
            bool isOn = yStates[yIdx];
            string baseText = (string)btn.Tag!;
            btn.Text = $"{baseText} ({(isOn ? "ON" : "OFF")})";
            btn.BackColor = isOn ? Color.FromArgb(220, 252, 231) : Color.FromArgb(226, 232, 240);
            btn.ForeColor = isOn ? Color.FromArgb(21, 128, 61) : Color.FromArgb(30, 41, 59);
        }

        // 5. 模擬工具區同步
        _grpSimHelper.Enabled = connected && isSimulation;
        if (isSimulation)
        {
            _suppressSimEvents = true;
            _chkSimCos1Work.Checked = xStates[MechatronicsQ2Map.X13_COS1];
            _chkSimEmsNormal.Checked = xStates[MechatronicsQ2Map.X17_EMS];
            _cboSimCos2Mode.SelectedIndex = Q2StateMachine.ReadPanelCycleMode(xStates) switch
            {
                Q2CycleMode.ContinuousCycle => 1,
                Q2CycleMode.SpecialSwap => 2,
                _ => 0
            };
            _suppressSimEvents = false;
        }
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 124));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 224));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        // 0. EMS 橫幅
        _lblEmsBanner.Dock = DockStyle.Fill;
        _lblEmsBanner.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        _lblEmsBanner.TextAlign = ContentAlignment.MiddleCenter;
        _lblEmsBanner.BackColor = Color.FromArgb(226, 232, 240);
        _lblEmsBanner.Text = "未連線至 PLC";
        root.Controls.Add(_lblEmsBanner, 0, 0);

        // 1. 狀態總覽卡片列
        var kpiPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
            Margin = new Padding(0, 6, 0, 6)
        };
        for (int i = 0; i < 4; i++)
        {
            kpiPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
        }

        kpiPanel.Controls.Add(CreateCard("工件顏色 / 材質", _lblColorValue, _lblColorSub, smallTitle: true), 0, 0);
        kpiPanel.Controls.Add(CreateCard("姿勢與夾持狀態", _lblPostureValue, _lblPostureSub, smallTitle: true), 1, 0);
        kpiPanel.Controls.Add(CreateCard("目前步進階段", _lblStepValue, _lblStepMessage, smallTitle: true), 2, 0);
        kpiPanel.Controls.Add(CreateCounterCard(), 3, 0);
        root.Controls.Add(kpiPanel, 0, 1);

        // 2. 控制操作 + 實體面板開關與塔燈
        var midPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 6)
        };
        midPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        midPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));

        midPanel.Controls.Add(CreateControlGroup(), 0, 0);
        midPanel.Controls.Add(CreatePanelAndLightsGroup(), 1, 0);
        root.Controls.Add(midPanel, 0, 2);

        // 3. 感測器監視 + 手動氣壓缸操作
        var bottomPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1
        };
        bottomPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52F));
        bottomPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48F));

        bottomPanel.Controls.Add(CreateMachineSensorsGroup(), 0, 0);
        bottomPanel.Controls.Add(CreateManualCylindersGroup(), 1, 0);
        root.Controls.Add(bottomPanel, 0, 3);

        Controls.Add(root);
    }

    private static Panel CreateCard(string title, Label mainValue, Label subValue, bool smallTitle = false)
    {
        var card = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(4),
            Padding = new Padding(10, 6, 10, 6)
        };

        var lblTitle = new Label
        {
            Text = title,
            Dock = DockStyle.Top,
            Height = 20,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            ForeColor = Color.FromArgb(100, 116, 139)
        };

        mainValue.Dock = DockStyle.Fill;
        mainValue.Font = new Font("Segoe UI", smallTitle ? 12F : 15F, FontStyle.Bold);
        mainValue.TextAlign = ContentAlignment.MiddleLeft;
        mainValue.Text = "—";

        subValue.Dock = DockStyle.Bottom;
        subValue.Height = 22;
        subValue.Font = new Font("Segoe UI", 8.5F);
        subValue.ForeColor = Color.FromArgb(71, 85, 105);
        subValue.Text = "—";

        card.Controls.Add(mainValue);
        card.Controls.Add(subValue);
        card.Controls.Add(lblTitle);
        return card;
    }

    private Panel CreateCounterCard()
    {
        var card = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(4),
            Padding = new Padding(10, 6, 10, 4)
        };

        var header = new Panel { Dock = DockStyle.Top, Height = 24 };
        var lblTitle = new Label
        {
            Text = "良品 / 分流及格位計數",
            Dock = DockStyle.Left,
            Width = 175,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            ForeColor = Color.FromArgb(100, 116, 139),
            TextAlign = ContentAlignment.MiddleLeft
        };
        _btnResetCounts.Text = "歸零";
        _btnResetCounts.Dock = DockStyle.Right;
        _btnResetCounts.Width = 52;
        _btnResetCounts.Font = new Font("Segoe UI", 8.5F);
        _btnResetCounts.Click += (_, _) => ResetCountersRequested?.Invoke();
        header.Controls.Add(lblTitle);
        header.Controls.Add(_btnResetCounts);

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 3
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 24F));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 26F));

        _lblGoodCount.Text = "0";
        _lblGoodCount.Dock = DockStyle.Fill;
        _lblGoodCount.Font = new Font("Segoe UI", 16F, FontStyle.Bold);
        _lblGoodCount.ForeColor = Color.FromArgb(22, 163, 74);
        _lblGoodCount.TextAlign = ContentAlignment.MiddleCenter;

        _lblDivertCount.Text = "0";
        _lblDivertCount.Dock = DockStyle.Fill;
        _lblDivertCount.Font = new Font("Segoe UI", 16F, FontStyle.Bold);
        _lblDivertCount.ForeColor = Color.FromArgb(217, 119, 6);
        _lblDivertCount.TextAlign = ContentAlignment.MiddleCenter;

        var lblGoodCap = new Label { Text = "良品數", Dock = DockStyle.Fill, Font = new Font("Segoe UI", 8.5F), TextAlign = ContentAlignment.TopCenter, ForeColor = Color.FromArgb(71, 85, 105) };
        var lblDivCap = new Label { Text = "分流數", Dock = DockStyle.Fill, Font = new Font("Segoe UI", 8.5F), TextAlign = ContentAlignment.TopCenter, ForeColor = Color.FromArgb(71, 85, 105) };

        _lblSlotCounts.Text = "格0:0  格2:0  格3:0  (總:0)";
        _lblSlotCounts.Dock = DockStyle.Fill;
        _lblSlotCounts.Font = new Font("Segoe UI", 8.5F, FontStyle.Bold);
        _lblSlotCounts.ForeColor = Color.FromArgb(51, 65, 85);
        _lblSlotCounts.TextAlign = ContentAlignment.MiddleCenter;

        grid.Controls.Add(_lblGoodCount, 0, 0);
        grid.Controls.Add(_lblDivertCount, 1, 0);
        grid.Controls.Add(lblGoodCap, 0, 1);
        grid.Controls.Add(lblDivCap, 1, 1);
        grid.Controls.Add(_lblSlotCounts, 0, 2);
        grid.SetColumnSpan(_lblSlotCounts, 2);

        card.Controls.Add(grid);
        card.Controls.Add(header);
        return card;
    }

    private GroupBox CreateControlGroup()
    {
        var grp = new GroupBox
        {
            Text = "模式控制與雙重急停互鎖",
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            Margin = new Padding(4),
            Padding = new Padding(10)
        };

        var panel = new Panel { Dock = DockStyle.Fill };

        var lblMode = new Label { Text = "自動模式:", Location = new Point(4, 10), AutoSize = true, Font = new Font("Segoe UI", 9F) };
        _cboAutoMode.DropDownStyle = ComboBoxStyle.DropDownList;
        _cboAutoMode.Font = new Font("Segoe UI", 9F);
        _cboAutoMode.Location = new Point(74, 7);
        _cboAutoMode.Size = new Size(168, 24);
        _cboAutoMode.Items.AddRange(["單一循環", "連續循環", "指定功能 (換位)"]);
        _cboAutoMode.SelectedIndex = 0;

        var btnOpenFlow = new Button
        {
            Text = "動作流程 / Log 視窗",
            BackColor = Color.FromArgb(15, 118, 110),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            Location = new Point(250, 5),
            Size = new Size(134, 28)
        };
        btnOpenFlow.FlatAppearance.BorderSize = 0;
        btnOpenFlow.Click += (_, _) => OpenSequenceFlowRequested?.Invoke();

        _btnStartAuto.Text = "啟動自動";
        _btnStartAuto.BackColor = Color.FromArgb(22, 163, 74);
        _btnStartAuto.ForeColor = Color.White;
        _btnStartAuto.FlatStyle = FlatStyle.Flat;
        _btnStartAuto.Location = new Point(4, 42);
        _btnStartAuto.Size = new Size(112, 36);
        _btnStartAuto.Click += (_, _) =>
        {
            Q2CycleMode mode = _cboAutoMode.SelectedIndex switch
            {
                1 => Q2CycleMode.ContinuousCycle,
                2 => Q2CycleMode.SpecialSwap,
                _ => Q2CycleMode.SingleCycle
            };
            StartAutoRequested?.Invoke(mode);
        };

        _btnOriginReturn.Text = "原點復歸";
        _btnOriginReturn.BackColor = Color.FromArgb(37, 99, 235);
        _btnOriginReturn.ForeColor = Color.White;
        _btnOriginReturn.FlatStyle = FlatStyle.Flat;
        _btnOriginReturn.Location = new Point(124, 42);
        _btnOriginReturn.Size = new Size(112, 36);
        _btnOriginReturn.Click += (_, _) => OriginReturnRequested?.Invoke();

        _btnManualMode.Text = "手動模式";
        _btnManualMode.BackColor = Color.FromArgb(71, 85, 105);
        _btnManualMode.ForeColor = Color.White;
        _btnManualMode.FlatStyle = FlatStyle.Flat;
        _btnManualMode.Location = new Point(244, 42);
        _btnManualMode.Size = new Size(106, 36);
        _btnManualMode.Click += (_, _) => ManualModeRequested?.Invoke();

        _btnSoftEms.Text = "軟體急停 (EMS)";
        _btnSoftEms.BackColor = Color.FromArgb(220, 38, 38);
        _btnSoftEms.ForeColor = Color.White;
        _btnSoftEms.FlatStyle = FlatStyle.Flat;
        _btnSoftEms.Location = new Point(4, 88);
        _btnSoftEms.Size = new Size(168, 38);
        _btnSoftEms.Click += (_, _) => SoftwareEmsTriggered?.Invoke();

        _btnClearSoftEms.Text = "解除軟體急停";
        _btnClearSoftEms.BackColor = Color.FromArgb(245, 158, 11);
        _btnClearSoftEms.ForeColor = Color.White;
        _btnClearSoftEms.FlatStyle = FlatStyle.Flat;
        _btnClearSoftEms.Location = new Point(180, 88);
        _btnClearSoftEms.Size = new Size(170, 38);
        _btnClearSoftEms.Click += (_, _) => SoftwareEmsCleared?.Invoke();

        _chkCos1Interlock.Text = "互鎖實體 COS1(X13)";
        _chkCos1Interlock.Checked = true;
        _chkCos1Interlock.AutoSize = true;
        _chkCos1Interlock.Font = new Font("Segoe UI", 8.5F);
        _chkCos1Interlock.Location = new Point(4, 140);
        _chkCos1Interlock.CheckedChanged += OnConfigCheckboxChanged;

        _chkCos2Interlock.Text = "互鎖實體 COS2(X14/X15)";
        _chkCos2Interlock.Checked = false;
        _chkCos2Interlock.AutoSize = true;
        _chkCos2Interlock.Font = new Font("Segoe UI", 8.5F);
        _chkCos2Interlock.Location = new Point(165, 140);
        _chkCos2Interlock.CheckedChanged += OnConfigCheckboxChanged;

        panel.Controls.AddRange([
            lblMode, _cboAutoMode, btnOpenFlow,
            _btnStartAuto, _btnOriginReturn, _btnManualMode,
            _btnSoftEms, _btnClearSoftEms,
            _chkCos1Interlock, _chkCos2Interlock
        ]);
        grp.Controls.Add(panel);
        return grp;
    }

    private Control CreatePanelAndLightsGroup()
    {
        var container = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(4)
        };
        container.RowStyles.Add(new RowStyle(SizeType.Percent, 46F));
        container.RowStyles.Add(new RowStyle(SizeType.Percent, 54F));

        var grpLights = new GroupBox
        {
            Text = "實體面板開關 (X13~X17) 與塔燈 (Y15~Y17)",
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            Padding = new Padding(4)
        };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true };
        AddLedToFlow(flow, _xSensorLeds, MechatronicsQ2Map.X13_COS1, "COS1");
        AddLedToFlow(flow, _xSensorLeds, MechatronicsQ2Map.X14_COS2_L, "COS2_L");
        AddLedToFlow(flow, _xSensorLeds, MechatronicsQ2Map.X15_COS2_R, "COS2_R");
        AddLedToFlow(flow, _xSensorLeds, MechatronicsQ2Map.X16_ST_RST, "ST/RST");
        AddLedToFlow(flow, _xSensorLeds, MechatronicsQ2Map.X17_EMS, "EMS(NC)");
        AddLedToFlow(flow, _yLightLeds, MechatronicsQ2Map.Y15_RL, "RL紅");
        AddLedToFlow(flow, _yLightLeds, MechatronicsQ2Map.Y16_YL, "YL黃");
        AddLedToFlow(flow, _yLightLeds, MechatronicsQ2Map.Y17_GL, "GL綠");
        grpLights.Controls.Add(flow);

        _grpSimHelper.Text = "離線模擬測試面板（MockFx3uClient：投入三種工件與面板模擬）";
        _grpSimHelper.Dock = DockStyle.Fill;
        _grpSimHelper.BackColor = Color.White;
        _grpSimHelper.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        _grpSimHelper.Enabled = false;

        var simLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(2)
        };
        simLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 52F));
        simLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 48F));

        var workpieceFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true };
        ConfigureSimBtn(_btnSimRoundAl, "圓形鋁料(輕)", () => SimWorkpieceSelected?.Invoke(Q2WorkpieceType.RoundAluminum));
        ConfigureSimBtn(_btnSimSquarePlastic, "方形塑料(中)", () => SimWorkpieceSelected?.Invoke(Q2WorkpieceType.SquarePlastic));
        ConfigureSimBtn(_btnSimSquareAl, "方形鋁料(重)", () => SimWorkpieceSelected?.Invoke(Q2WorkpieceType.SquareAluminum));
        ConfigureSimBtn(_btnSimClearWork, "清空工件", () => SimWorkpieceSelected?.Invoke(Q2WorkpieceType.None));
        workpieceFlow.Controls.AddRange([_btnSimRoundAl, _btnSimSquarePlastic, _btnSimSquareAl, _btnSimClearWork]);

        var panelFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true };
        _chkSimCos1Work.Text = "COS1工作";
        _chkSimCos1Work.AutoSize = true;
        _chkSimCos1Work.Font = new Font("Segoe UI", 8.5F);
        _chkSimCos1Work.Margin = new Padding(2, 6, 6, 2);
        _chkSimCos1Work.CheckedChanged += OnSimPanelControlsChanged;

        _chkSimEmsNormal.Text = "EMS正常(NC)";
        _chkSimEmsNormal.AutoSize = true;
        _chkSimEmsNormal.Font = new Font("Segoe UI", 8.5F);
        _chkSimEmsNormal.Margin = new Padding(2, 6, 6, 2);
        _chkSimEmsNormal.CheckedChanged += OnSimPanelControlsChanged;

        _cboSimCos2Mode.DropDownStyle = ComboBoxStyle.DropDownList;
        _cboSimCos2Mode.Font = new Font("Segoe UI", 8.5F);
        _cboSimCos2Mode.Width = 104;
        _cboSimCos2Mode.Margin = new Padding(2, 3, 6, 2);
        _cboSimCos2Mode.Items.AddRange(["COS2:單一", "COS2:連續", "COS2:換位"]);
        _cboSimCos2Mode.SelectedIndex = 0;
        _cboSimCos2Mode.SelectedIndexChanged += OnSimPanelControlsChanged;

        ConfigureSimBtn(_btnSimStRstPulse, "觸發ST/RST", () => SimStartResetPulsed?.Invoke());

        panelFlow.Controls.AddRange([_chkSimCos1Work, _chkSimEmsNormal, _cboSimCos2Mode, _btnSimStRstPulse]);

        simLayout.Controls.Add(workpieceFlow, 0, 0);
        simLayout.Controls.Add(panelFlow, 0, 1);
        _grpSimHelper.Controls.Add(simLayout);

        container.Controls.Add(grpLights, 0, 0);
        container.Controls.Add(_grpSimHelper, 0, 1);
        return container;
    }

    private GroupBox CreateMachineSensorsGroup()
    {
        var grp = new GroupBox
        {
            Text = "氣壓缸極限、格位與重量判別感測器 (X0 ~ X12)",
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            Margin = new Padding(4),
            Padding = new Padding(8)
        };

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 6,
            RowCount = 2
        };
        for (int c = 0; c < 6; c++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 16.66F));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));

        (int index, string label)[] sensors =
        [
            (MechatronicsQ2Map.X0_a0, "a0頂上"),
            (MechatronicsQ2Map.X1_b1, "b1水前"),
            (MechatronicsQ2Map.X2_b0, "b0水後"),
            (MechatronicsQ2Map.X3_c1, "c1垂下"),
            (MechatronicsQ2Map.X4_c0, "c0垂上"),
            (MechatronicsQ2Map.X5_p0, "p0格0"),
            (MechatronicsQ2Map.X6_p1, "p1格1/2"),
            (MechatronicsQ2Map.X7_p2, "p2格3"),
            (MechatronicsQ2Map.X10_s0, "s0進料"),
            (MechatronicsQ2Map.X11_s1, "s1重上"),
            (MechatronicsQ2Map.X12_s2, "s2重下")
        ];

        for (int i = 0; i < sensors.Length; i++)
        {
            var (idx, label) = sensors[i];
            var led = new LedIndicator
            {
                Text = label,
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                Margin = new Padding(3)
            };
            _xSensorLeds[idx] = led;
            grid.Controls.Add(led, i % 6, i / 6);
        }

        grp.Controls.Add(grid);
        return grp;
    }

    private GroupBox CreateManualCylindersGroup()
    {
        var grp = new GroupBox
        {
            Text = "手動氣壓缸 / 馬達單動控制（自動/急停時互鎖）",
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            Margin = new Padding(4),
            Padding = new Padding(8)
        };

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 4
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        for (int r = 0; r < 4; r++) grid.RowStyles.Add(new RowStyle(SizeType.Percent, 25F));

        (int yIndex, string title)[] actuators =
        [
            (MechatronicsQ2Map.Y0_A, "Y0 頂料下降 A"),
            (MechatronicsQ2Map.Y3_C, "Y3 垂直下降 C"),
            (MechatronicsQ2Map.Y1_BPlus, "Y1 水平前進 B+"),
            (MechatronicsQ2Map.Y2_BMinus, "Y2 水平後退 B-"),
            (MechatronicsQ2Map.Y5_R1, "Y5 整列前進 R1"),
            (MechatronicsQ2Map.Y6_R2, "Y6 整列後退 R2"),
            (MechatronicsQ2Map.Y10_DPlus, "Y10 夾爪閉合 D+"),
            (MechatronicsQ2Map.Y11_DMinus, "Y11 夾爪打開 D-")
        ];

        for (int i = 0; i < actuators.Length; i++)
        {
            var (yIdx, title) = actuators[i];
            var btn = new Button
            {
                Text = $"{title} (OFF)",
                Tag = title,
                Dock = DockStyle.Fill,
                Margin = new Padding(3),
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                FlatStyle = FlatStyle.Flat,
                Enabled = false,
                BackColor = Color.FromArgb(226, 232, 240)
            };
            btn.FlatAppearance.BorderColor = Color.FromArgb(148, 163, 184);
            btn.Click += (_, _) =>
            {
                bool targetOn = !_lastYStates[yIdx];
                ManualOutputToggled?.Invoke(yIdx, targetOn);
            };
            _manualButtons[yIdx] = btn;
            grid.Controls.Add(btn, i % 2, i / 2);
        }

        grp.Controls.Add(grid);
        return grp;
    }

    private void OnConfigCheckboxChanged(object? sender, EventArgs e)
    {
        ConfigChanged?.Invoke(
            _chkCos1Interlock.Checked,
            _chkCos2Interlock.Checked);
    }

    private void OnSimPanelControlsChanged(object? sender, EventArgs e)
    {
        if (_suppressSimEvents)
        {
            return;
        }

        Q2CycleMode cos2Mode = _cboSimCos2Mode.SelectedIndex switch
        {
            1 => Q2CycleMode.ContinuousCycle,
            2 => Q2CycleMode.SpecialSwap,
            _ => Q2CycleMode.SingleCycle
        };

        SimPanelChanged?.Invoke(_chkSimCos1Work.Checked, cos2Mode, _chkSimEmsNormal.Checked);
    }

    private static void AddLedToFlow(FlowLayoutPanel flow, Dictionary<int, LedIndicator> map, int index, string label)
    {
        var led = new LedIndicator
        {
            Text = label,
            Size = new Size(56, 52),
            Font = new Font("Segoe UI", 8F, FontStyle.Bold),
            Margin = new Padding(2)
        };
        map[index] = led;
        flow.Controls.Add(led);
    }

    private static void ConfigureSimBtn(Button btn, string text, Action onClick)
    {
        btn.Text = text;
        btn.AutoSize = true;
        btn.Font = new Font("Segoe UI", 8.5F);
        btn.Margin = new Padding(2);
        btn.Click += (_, _) => onClick();
    }
}
