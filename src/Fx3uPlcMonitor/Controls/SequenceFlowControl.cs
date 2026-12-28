using Fx3uPlcMonitor.Station5;

namespace Fx3uPlcMonitor.Controls;

/// <summary>
/// 機電整合丙級第五題動作流程與動作 Log 共用控制項。
/// 可內嵌於主視窗分頁或由獨立視窗承載，即時標示四種模式步驟與動作紀錄。
/// </summary>
public sealed class SequenceFlowControl : UserControl
{
    private readonly Label _lblModeBadge = new();
    private readonly Label _lblCurrentStep = new();
    private readonly Label _lblCurrentDetail = new();
    private readonly CheckBox _chkAutoSwitchTab = new();
    private readonly Button _btnOpenWindow = new();

    private readonly TabControl _tabFlows = new();
    private readonly Dictionary<Q2WorkflowKind, ListView> _flowLists = new();
    private readonly Dictionary<Q2WorkflowKind, TabPage> _flowTabs = new();

    private readonly TextBox _txtActionLog = new();
    private readonly CheckBox _chkAutoScroll = new();
    private readonly Label _lblLogCount = new();
    private readonly Button _btnClearActionLog = new();

    private readonly SourceCodeTracker _sourceTracker = new();
    private readonly TabControl _tabSourceCode = new();
    private readonly RichTextBox _rtbCSharpCode = new();
    private readonly RichTextBox _rtbJsCode = new();
    private readonly Label _lblCodeTrackingInfo = new();

    private int _actionLogCount;
    private Q2Phase? _lastHighlightedPhase;
    private Q2WorkflowKind? _lastAutoSwitchedKind;
    private SourceHighlightRange _lastCsRange;
    private SourceHighlightRange _lastJsRange;

    public event Action? ClearActionLogRequested;
    public event Action? OpenWindowRequested;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool ShowOpenWindowButton
    {
        get => _btnOpenWindow.Visible;
        set => _btnOpenWindow.Visible = value;
    }

    public SequenceFlowControl()
    {
        BackColor = Color.FromArgb(241, 245, 249);
        BuildLayout();
        PopulateAllWorkflowLists();
        PopulateSourceViewers();
    }

    public void SetInitialActionLogs(IReadOnlyList<string> logs)
    {
        string[] snapshot = logs.ToArray();
        InvokeOnUiThread(() =>
        {
            _txtActionLog.Clear();
            _actionLogCount = 0;
            if (snapshot.Length > 0)
            {
                _txtActionLog.Text = string.Join(Environment.NewLine, snapshot) + Environment.NewLine;
                _actionLogCount = snapshot.Length;
                if (_chkAutoScroll.Checked)
                {
                    _txtActionLog.SelectionStart = _txtActionLog.TextLength;
                    _txtActionLog.ScrollToCaret();
                }
            }

            _lblLogCount.Text = $"共 {_actionLogCount} 筆";
        });
    }

    public void AppendActionLog(string formattedLine)
    {
        InvokeOnUiThread(() =>
        {
            if (_txtActionLog.TextLength > 40000)
            {
                _txtActionLog.Clear();
                _actionLogCount = 0;
            }

            _txtActionLog.AppendText(formattedLine + Environment.NewLine);
            _actionLogCount++;
            _lblLogCount.Text = $"共 {_actionLogCount} 筆";

            if (_chkAutoScroll.Checked)
            {
                _txtActionLog.SelectionStart = _txtActionLog.TextLength;
                _txtActionLog.ScrollToCaret();
            }
        });
    }

    public void ClearActionLogDisplay()
    {
        InvokeOnUiThread(() =>
        {
            _txtActionLog.Clear();
            _actionLogCount = 0;
            _lblLogCount.Text = "共 0 筆";
        });
    }

    public void UpdateState(Q2StateMachine sm)
    {
        Q2Phase phase = sm.Phase;
        Q2CycleMode activeMode = sm.ActiveMode;
        bool isEms = sm.IsEmergencyActive;
        string stepText = sm.GetStepDisplayText();
        string statusMsg = sm.LastStatusMessage;
        string material = sm.MaterialDisplayName;
        string posture = sm.PostureStatusText;
        int goodCount = sm.GoodCount;
        int divertCount = sm.DivertCount;

        InvokeOnUiThread(() =>
        {
            Q2WorkflowKind activeKind = Q2WorkflowCatalog.ResolveActiveWorkflowKind(phase, activeMode);
            string modeText = isEms
                ? "緊急停止鎖定 (EMS)"
                : phase == Q2Phase.ManualMode
                    ? "手動單動模式"
                    : activeKind switch
                    {
                        Q2WorkflowKind.OriginReturn => "賦歸模式 (原點復歸)",
                        Q2WorkflowKind.ContinuousCycle => "連續循環模式",
                        Q2WorkflowKind.SpecialSwap => "指定功能 (換位模式)",
                        _ => "單一循環模式"
                    };

            _lblModeBadge.Text = modeText;
            if (isEms)
            {
                _lblModeBadge.BackColor = Color.FromArgb(220, 38, 38);
                _lblModeBadge.ForeColor = Color.White;
            }
            else if (phase == Q2Phase.Step1_Standby)
            {
                _lblModeBadge.BackColor = Color.FromArgb(22, 163, 74);
                _lblModeBadge.ForeColor = Color.White;
            }
            else if (phase is Q2Phase.NeedsOriginReturn or Q2Phase.ManualMode)
            {
                _lblModeBadge.BackColor = Color.FromArgb(71, 85, 105);
                _lblModeBadge.ForeColor = Color.White;
            }
            else
            {
                _lblModeBadge.BackColor = Color.FromArgb(37, 99, 235);
                _lblModeBadge.ForeColor = Color.White;
            }

            _lblCurrentStep.Text = $"目前所在步驟：{stepText}";
            _lblCurrentDetail.Text =
                $"狀態：{statusMsg} ｜ 工件：{material} ｜ 姿勢：{posture} ｜ 良品={goodCount} / 分流={divertCount}";

            if (_chkAutoSwitchTab.Checked
                && _flowTabs.TryGetValue(activeKind, out TabPage? targetTab)
                && _lastAutoSwitchedKind != activeKind)
            {
                _tabFlows.SelectedTab = targetTab;
                _lastAutoSwitchedKind = activeKind;
            }

            HighlightStepLists(phase, activeKind, isEms);
            UpdateSourceCodeHighlights(phase);
            _lastHighlightedPhase = phase;
        });
    }

    private void HighlightStepLists(Q2Phase currentPhase, Q2WorkflowKind activeKind, bool isEms)
    {
        foreach (var (kind, listView) in _flowLists)
        {
            IReadOnlyList<Q2WorkflowStepDefinition> steps = Q2WorkflowCatalog.GetSteps(kind);
            int currentRowIndex = -1;
            for (int i = 0; i < steps.Count; i++)
            {
                if (steps[i].Phase == currentPhase)
                {
                    currentRowIndex = i;
                    break;
                }
            }

            listView.BeginUpdate();
            try
            {
                for (int i = 0; i < listView.Items.Count; i++)
                {
                    ListViewItem item = listView.Items[i];
                    bool isActiveFlow = kind == activeKind;

                    if (isEms && isActiveFlow && i == 0)
                    {
                        item.Text = "⚠ 急停中斷";
                        item.BackColor = Color.FromArgb(254, 226, 226);
                        item.ForeColor = Color.FromArgb(185, 28, 28);
                        item.Font = new Font(listView.Font, FontStyle.Bold);
                    }
                    else if (currentRowIndex == i && (isActiveFlow || currentPhase == Q2Phase.Step1_Standby))
                    {
                        item.Text = "▶ 目前步驟";
                        item.BackColor = isActiveFlow
                            ? Color.FromArgb(220, 252, 231)
                            : Color.FromArgb(219, 234, 254);
                        item.ForeColor = isActiveFlow
                            ? Color.FromArgb(21, 128, 61)
                            : Color.FromArgb(29, 78, 216);
                        item.Font = new Font(listView.Font, FontStyle.Bold);

                        if (isActiveFlow && _lastHighlightedPhase != currentPhase)
                        {
                            item.EnsureVisible();
                        }
                    }
                    else if (isActiveFlow && currentRowIndex > i)
                    {
                        item.Text = "✓ 已完成";
                        item.BackColor = Color.FromArgb(248, 250, 252);
                        item.ForeColor = Color.FromArgb(100, 116, 139);
                        item.Font = new Font(listView.Font, FontStyle.Regular);
                    }
                    else
                    {
                        item.Text = "○ 待執行";
                        item.BackColor = Color.White;
                        item.ForeColor = Color.FromArgb(30, 41, 59);
                        item.Font = new Font(listView.Font, FontStyle.Regular);
                    }
                }
            }
            finally
            {
                listView.EndUpdate();
            }
        }
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(10)
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 86));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 62F));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 38F));

        // 1. 頂部目前步驟指示列
        var statusPanel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(10, 8, 10, 8),
            Margin = new Padding(0, 0, 0, 8)
        };

        var topRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 36,
            ColumnCount = 4,
            RowCount = 1
        };
        topRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180));
        topRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        topRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        topRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _lblModeBadge.Text = "待機中";
        _lblModeBadge.Dock = DockStyle.Fill;
        _lblModeBadge.Margin = new Padding(0, 2, 10, 2);
        _lblModeBadge.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        _lblModeBadge.TextAlign = ContentAlignment.MiddleCenter;
        _lblModeBadge.BackColor = Color.FromArgb(71, 85, 105);
        _lblModeBadge.ForeColor = Color.White;

        _lblCurrentStep.Text = "目前所在步驟：待機 (尚未原點復歸)";
        _lblCurrentStep.Dock = DockStyle.Fill;
        _lblCurrentStep.Font = new Font("Segoe UI", 12F, FontStyle.Bold);
        _lblCurrentStep.ForeColor = Color.FromArgb(15, 23, 42);
        _lblCurrentStep.TextAlign = ContentAlignment.MiddleLeft;

        _chkAutoSwitchTab.Text = "自動追蹤目前模式分頁";
        _chkAutoSwitchTab.Checked = true;
        _chkAutoSwitchTab.AutoSize = true;
        _chkAutoSwitchTab.Anchor = AnchorStyles.Right;
        _chkAutoSwitchTab.Margin = new Padding(6, 7, 10, 2);
        _chkAutoSwitchTab.Font = new Font("Segoe UI", 9F, FontStyle.Bold);

        _btnOpenWindow.Text = "獨立視窗開啟";
        _btnOpenWindow.BackColor = Color.FromArgb(15, 118, 110);
        _btnOpenWindow.ForeColor = Color.White;
        _btnOpenWindow.FlatStyle = FlatStyle.Flat;
        _btnOpenWindow.FlatAppearance.BorderSize = 0;
        _btnOpenWindow.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        _btnOpenWindow.Size = new Size(112, 28);
        _btnOpenWindow.Margin = new Padding(0, 3, 0, 2);
        _btnOpenWindow.Visible = true;
        _btnOpenWindow.Click += (_, _) => OpenWindowRequested?.Invoke();

        topRow.Controls.Add(_lblModeBadge, 0, 0);
        topRow.Controls.Add(_lblCurrentStep, 1, 0);
        topRow.Controls.Add(_chkAutoSwitchTab, 2, 0);
        topRow.Controls.Add(_btnOpenWindow, 3, 0);

        _lblCurrentDetail.Text = "系統就緒，等待連線或執行動作...";
        _lblCurrentDetail.Dock = DockStyle.Fill;
        _lblCurrentDetail.Font = new Font("Segoe UI", 9.5F);
        _lblCurrentDetail.ForeColor = Color.FromArgb(71, 85, 105);
        _lblCurrentDetail.TextAlign = ContentAlignment.MiddleLeft;

        statusPanel.Controls.Add(_lblCurrentDetail);
        statusPanel.Controls.Add(topRow);
        root.Controls.Add(statusPanel, 0, 0);

        // 2. 四種流程分頁清單
        _tabFlows.Dock = DockStyle.Fill;
        _tabFlows.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        _tabFlows.Padding = new Point(12, 5);
        _tabFlows.Margin = new Padding(0, 0, 0, 8);

        AddFlowTab(Q2WorkflowKind.OriginReturn, "1. 賦歸流程 (原點復歸)");
        AddFlowTab(Q2WorkflowKind.SingleCycle, "2. 單一循環");
        AddFlowTab(Q2WorkflowKind.ContinuousCycle, "3. 連續循環");
        AddFlowTab(Q2WorkflowKind.SpecialSwap, "4. 指定功能 (換位)");

        // 2. 中段左右分割：左側四模式流程步驟，右側即時程式碼反白 (C# & JS)
        var midSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            Margin = new Padding(0, 0, 0, 8),
            SplitterWidth = 6
        };
        midSplit.Panel1.Controls.Add(_tabFlows);
        midSplit.Panel2.Controls.Add(CreateSourceViewerGroup());
        midSplit.SizeChanged += (_, _) =>
        {
            if (midSplit.Width > 360)
            {
                midSplit.SplitterDistance = (int)(midSplit.Width * 0.56);
            }
        };
        root.Controls.Add(midSplit, 0, 1);

        // 3. 動作 Log 區塊
        var grpActionLog = new GroupBox
        {
            Text = "動作 Log（步驟切換、氣壓缸／馬達動作與急停紀錄）",
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            Padding = new Padding(8)
        };

        var logToolbar = new Panel { Dock = DockStyle.Top, Height = 30 };

        _chkAutoScroll.Text = "自動捲動至最新";
        _chkAutoScroll.Checked = true;
        _chkAutoScroll.AutoSize = true;
        _chkAutoScroll.Font = new Font("Segoe UI", 9F);
        _chkAutoScroll.Location = new Point(4, 5);

        _lblLogCount.Text = "共 0 筆";
        _lblLogCount.AutoSize = true;
        _lblLogCount.Font = new Font("Segoe UI", 9F);
        _lblLogCount.ForeColor = Color.FromArgb(100, 116, 139);
        _lblLogCount.Location = new Point(150, 6);

        _btnClearActionLog.Text = "清除動作 Log";
        _btnClearActionLog.Font = new Font("Segoe UI", 9F);
        _btnClearActionLog.Size = new Size(106, 25);
        _btnClearActionLog.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _btnClearActionLog.Location = new Point(logToolbar.ClientSize.Width - _btnClearActionLog.Width - 2, 2);
        _btnClearActionLog.Click += (_, _) =>
        {
            _txtActionLog.Clear();
            _actionLogCount = 0;
            _lblLogCount.Text = "共 0 筆";
            ClearActionLogRequested?.Invoke();
        };

        logToolbar.Controls.AddRange([_chkAutoScroll, _lblLogCount, _btnClearActionLog]);

        _txtActionLog.BackColor = Color.FromArgb(15, 23, 42);
        _txtActionLog.ForeColor = Color.FromArgb(187, 247, 208);
        _txtActionLog.Dock = DockStyle.Fill;
        _txtActionLog.Font = new Font("Consolas", 9.5F);
        _txtActionLog.Multiline = true;
        _txtActionLog.ReadOnly = true;
        _txtActionLog.ScrollBars = ScrollBars.Vertical;

        grpActionLog.Controls.Add(_txtActionLog);
        grpActionLog.Controls.Add(logToolbar);
        root.Controls.Add(grpActionLog, 0, 2);

        Controls.Add(root);
    }

    private void AddFlowTab(Q2WorkflowKind kind, string title)
    {
        var tab = new TabPage(title)
        {
            BackColor = Color.White,
            Padding = new Padding(6)
        };

        var lv = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            HeaderStyle = ColumnHeaderStyle.Nonclickable,
            Font = new Font("Segoe UI", 9.5F)
        };

        lv.Columns.Add("執行狀態", 110);
        lv.Columns.Add("步驟", 85);
        lv.Columns.Add("動作名稱", 215);
        lv.Columns.Add("輸出 / 指示燈狀態", 280);
        lv.Columns.Add("轉移 / 完成條件", 280);

        tab.Controls.Add(lv);
        _tabFlows.TabPages.Add(tab);
        _flowTabs[kind] = tab;
        _flowLists[kind] = lv;
    }

    private void PopulateAllWorkflowLists()
    {
        foreach (var (kind, lv) in _flowLists)
        {
            lv.Items.Clear();
            foreach (Q2WorkflowStepDefinition step in Q2WorkflowCatalog.GetSteps(kind))
            {
                var item = new ListViewItem("○ 待執行");
                item.SubItems.Add(step.StepCode);
                item.SubItems.Add(step.Title);
                item.SubItems.Add(step.ActuatorsAndLights);
                item.SubItems.Add(step.TransitionCondition);
                item.Tag = step.Phase;
                lv.Items.Add(item);
            }
        }
    }

    private void InvokeOnUiThread(Action action)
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

            try
            {
                Invoke(() =>
                {
                    if (!IsDisposed && !Disposing)
                    {
                        action();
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

        action();
    }

    private GroupBox CreateSourceViewerGroup()
    {
        var grp = new GroupBox
        {
            Text = "即時程式碼執行反白 (C# / JavaScript)",
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            Padding = new Padding(6)
        };

        _lblCodeTrackingInfo.Dock = DockStyle.Top;
        _lblCodeTrackingInfo.Height = 24;
        _lblCodeTrackingInfo.Font = new Font("Segoe UI", 8.5F, FontStyle.Bold);
        _lblCodeTrackingInfo.ForeColor = Color.FromArgb(29, 78, 216);
        _lblCodeTrackingInfo.Text = "C# Q2StateMachine.cs / JS twin.js";

        _tabSourceCode.Dock = DockStyle.Fill;
        _tabSourceCode.Font = new Font("Segoe UI", 9F, FontStyle.Bold);

        var tabCs = new TabPage("C# (Q2StateMachine.cs)");
        ConfigureCodeRichTextBox(_rtbCSharpCode);
        tabCs.Controls.Add(_rtbCSharpCode);

        var tabJs = new TabPage("JavaScript (twin.js)");
        ConfigureCodeRichTextBox(_rtbJsCode);
        tabJs.Controls.Add(_rtbJsCode);

        _tabSourceCode.TabPages.Add(tabCs);
        _tabSourceCode.TabPages.Add(tabJs);

        grp.Controls.Add(_tabSourceCode);
        grp.Controls.Add(_lblCodeTrackingInfo);
        return grp;
    }

    private static void ConfigureCodeRichTextBox(RichTextBox rtb)
    {
        rtb.Dock = DockStyle.Fill;
        rtb.ReadOnly = true;
        rtb.WordWrap = false;
        rtb.Font = new Font("Consolas", 9F);
        rtb.BackColor = Color.FromArgb(15, 23, 42);
        rtb.ForeColor = Color.FromArgb(226, 232, 240);
        rtb.ScrollBars = RichTextBoxScrollBars.Both;
        rtb.HideSelection = false;
    }

    private void PopulateSourceViewers()
    {
        FillCodeBox(_rtbCSharpCode, _sourceTracker.CSharpLines);
        FillCodeBox(_rtbJsCode, _sourceTracker.JavaScriptLines);
        UpdateSourceCodeHighlights(Q2Phase.NeedsOriginReturn);
    }

    private static void FillCodeBox(RichTextBox rtb, string[] lines)
    {
        if (lines.Length == 0)
        {
            rtb.Text = "// 找不到原始碼檔案";
            return;
        }

        var formatted = new string[lines.Length];
        for (int i = 0; i < lines.Length; i++)
        {
            formatted[i] = $"{i + 1,4} | {lines[i]}";
        }

        rtb.Text = string.Join("\n", formatted);
    }

    private void UpdateSourceCodeHighlights(Q2Phase phase)
    {
        SourceHighlightRange csRange = _sourceTracker.GetCSharpHighlight(phase);
        SourceHighlightRange jsRange = _sourceTracker.GetJavaScriptHighlight(phase);

        if (csRange != _lastCsRange)
        {
            ApplyLineHighlight(_rtbCSharpCode, _lastCsRange, csRange);
            _lastCsRange = csRange;
        }

        if (jsRange != _lastJsRange)
        {
            ApplyLineHighlight(_rtbJsCode, _lastJsRange, jsRange);
            _lastJsRange = jsRange;
        }

        _lblCodeTrackingInfo.Text =
            $"C# L{csRange.StartLine}~{csRange.EndLine} ({csRange.Description}) ｜ JS L{jsRange.StartLine}~{jsRange.EndLine} ({jsRange.Description})";
    }

    private static void ApplyLineHighlight(RichTextBox rtb, SourceHighlightRange previous, SourceHighlightRange next)
    {
        if (rtb.Lines.Length == 0)
        {
            return;
        }

        if (previous.StartLine > 0)
        {
            PaintLineRange(rtb, previous.StartLine, previous.EndLine, Color.FromArgb(15, 23, 42), Color.FromArgb(226, 232, 240));
        }

        PaintLineRange(rtb, next.StartLine, next.EndLine, Color.FromArgb(254, 240, 138), Color.FromArgb(15, 23, 42));

        int firstChar = rtb.GetFirstCharIndexFromLine(Math.Clamp(next.StartLine - 1, 0, Math.Max(0, rtb.Lines.Length - 1)));
        if (firstChar >= 0)
        {
            rtb.SelectionStart = firstChar;
            rtb.SelectionLength = 0;
            rtb.ScrollToCaret();
        }
    }

    private static void PaintLineRange(RichTextBox rtb, int startLine, int endLine, Color backColor, Color foreColor)
    {
        int maxLine = rtb.Lines.Length - 1;
        if (maxLine < 0)
        {
            return;
        }

        int sIdx = Math.Clamp(startLine - 1, 0, maxLine);
        int eIdx = Math.Clamp(endLine - 1, sIdx, maxLine);

        int startChar = rtb.GetFirstCharIndexFromLine(sIdx);
        int endLineFirst = rtb.GetFirstCharIndexFromLine(eIdx);
        int length = (endLineFirst + rtb.Lines[eIdx].Length) - startChar;
        if (startChar >= 0 && length > 0)
        {
            rtb.Select(startChar, length);
            rtb.SelectionBackColor = backColor;
            rtb.SelectionColor = foreColor;
        }
    }
}
