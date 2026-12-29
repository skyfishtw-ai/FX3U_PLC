using System.Diagnostics;
using Fx3uPlcMonitor.Communication;
using Fx3uPlcMonitor.Controls;
using Fx3uPlcMonitor.Forms;
using Fx3uPlcMonitor.Station5;
using Fx3uPlcMonitor.Twin;

namespace Fx3uPlcMonitor;

public sealed partial class MainForm : Form
{
    private readonly LedIndicator[] _xLeds = new LedIndicator[Fx3uProtocol.PointCount];
    private readonly LedIndicator[] _yLeds = new LedIndicator[Fx3uProtocol.PointCount];
    private readonly Button[] _yButtons = new Button[Fx3uProtocol.PointCount];

    // 畫面上記錄目前讀取到的 Y / X 狀態
    private readonly bool[] _currentYStates = new bool[Fx3uProtocol.PointCount];
    private readonly bool[] _currentXStates = new bool[Fx3uProtocol.PointCount];

    private readonly SemaphoreSlim _ioGate = new(1, 1);
    private readonly Q2StateMachine _q2 = new();
    private readonly ToolTip _pointToolTip = new();
    private readonly List<string> _actionLogs = [];
    private readonly TwinWebSocketServer _twinServer = new();
    private readonly EpsonRcBridgeServer _epsonBridge = new();
    private SequenceFlowForm? _sequenceFlowForm;
    private IFx3uPlcClient? _plcClient;
    private bool _isPollingInBackground;
    private volatile bool _logPollingFrames;
    private volatile bool _isClosing;
    private double _lastPollLatencyMs;

    public MainForm()
    {
        InitializeComponent();
        _logPollingFrames = chkLogPolling.Checked;
        BuildPointMatrix();
        WireStation5Events();
        WireSequenceFlowControlEvents();
        WireRestApiEvents();
        RefreshAvailablePorts();
        ApplyStatesToUi(_currentXStates, _currentYStates);
        StartTwinWebSocketServer();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        twinWebViewControl.EnsureNavigated();
        _ = BroadcastCurrentStateAsync(0);
    }

    private void BuildPointMatrix()
    {
        for (int i = 0; i < Fx3uProtocol.PointCount; i++)
        {
            int index = i;
            var led = new LedIndicator
            {
                Text = Fx3uProtocol.GetPointName("X", i),
                Dock = DockStyle.Fill,
                Margin = new Padding(4)
            };
            _pointToolTip.SetToolTip(led, MechatronicsQ2Map.GetInputDisplayLabel(i));

            led.Click += (_, _) =>
            {
                bool next = !_currentXStates[index];
                if (_plcClient is MockFx3uClient mock && mock.IsConnected)
                {
                    mock.SetSimulatedInputX(index, next);
                    _ = PollOnceAsync();
                }
                else if (_plcClient is Fx3uSimulatedClient sim && sim.IsConnected)
                {
                    sim.SetSimulatedInputX(index, next);
                    _ = PollOnceAsync();
                }
            };

            _xLeds[i] = led;
            tblInputsX.Controls.Add(led, i % 8, i / 8);
        }

        for (int i = 0; i < Fx3uProtocol.PointCount; i++)
        {
            int index = i;
            string pointName = Fx3uProtocol.GetPointName("Y", i);
            string pointTip = MechatronicsQ2Map.GetOutputDisplayLabel(i);

            var cellPanel = new Panel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(4),
                BackColor = Color.FromArgb(248, 250, 252),
                BorderStyle = BorderStyle.FixedSingle
            };

            var led = new LedIndicator
            {
                Text = pointName,
                Location = new Point(28, 4),
                Size = new Size(58, 48),
                Anchor = AnchorStyles.Top
            };
            _pointToolTip.SetToolTip(led, pointTip);

            var btn = new Button
            {
                Text = $"{pointName} (OFF)",
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                Enabled = false,
                Dock = DockStyle.Bottom,
                Height = 32,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(226, 232, 240),
                ForeColor = Color.FromArgb(30, 41, 59),
                Tag = index
            };
            btn.FlatAppearance.BorderColor = Color.FromArgb(148, 163, 184);
            _pointToolTip.SetToolTip(btn, pointTip);
            btn.Click += async (_, _) => await ToggleOutputPointAsync(index);

            cellPanel.SizeChanged += (_, _) =>
            {
                led.Left = Math.Max(0, (cellPanel.ClientSize.Width - led.Width) / 2);
            };

            cellPanel.Controls.Add(led);
            cellPanel.Controls.Add(btn);

            _yLeds[i] = led;
            _yButtons[i] = btn;
            tblOutputsY.Controls.Add(cellPanel, i % 8, i / 8);
        }
    }

    private void WireStation5Events()
    {
        station5Control.StartAutoRequested += async mode =>
        {
            if (_plcClient is MockFx3uClient mock && mock.IsConnected)
            {
                mock.SetCos1WorkMode(true);
                if (_q2.Config.RequirePanelCos2Interlock)
                {
                    mock.SetCos2Mode(mode);
                }
                _currentXStates[MechatronicsQ2Map.X13_COS1] = true;
            }

            Station5CommandResult res = _q2.RequestStartAuto(mode, _currentXStates, DateTime.UtcNow);
            AppendLog($"[第五題] {res.Message}");
            AppendActionLog(res.Accepted ? "啟動自動" : "互鎖阻擋", res.Message);
            if (!res.Accepted)
            {
                MessageBox.Show(this, res.Message, "無法啟動自動", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            await PollOnceAsync();
        };

        station5Control.OriginReturnRequested += async () =>
        {
            if (_plcClient is MockFx3uClient mock && mock.IsConnected)
            {
                mock.SetCos1WorkMode(false);
                _currentXStates[MechatronicsQ2Map.X13_COS1] = false;
            }

            Station5CommandResult res = _q2.RequestOriginReturn(_currentXStates, DateTime.UtcNow);
            AppendLog($"[第五題] {res.Message}");
            AppendActionLog(res.Accepted ? "原點復歸" : "互鎖阻擋", res.Message);
            if (!res.Accepted)
            {
                MessageBox.Show(this, res.Message, "無法原點復歸", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            await PollOnceAsync();
        };

        station5Control.ManualModeRequested += () =>
        {
            Station5CommandResult res = _q2.RequestManualMode(_currentXStates, DateTime.UtcNow);
            AppendLog($"[第五題] {res.Message}");
            AppendActionLog(res.Accepted ? "模式切換" : "互鎖阻擋", res.Message);
            if (!res.Accepted)
            {
                MessageBox.Show(this, res.Message, "無法切換手動", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            ApplyStatesToUi(_currentXStates, _currentYStates);
            _ = BroadcastCurrentStateAsync(_lastPollLatencyMs);
        };

        station5Control.SoftwareEmsTriggered += async () => await TriggerGlobalEmsAsync();

        station5Control.SoftwareEmsCleared += () =>
        {
            bool cleared = _q2.TryClearSoftwareEms(_currentXStates, out string msg);
            AppendLog($"[急停解除] {msg}");
            AppendActionLog(cleared ? "急停解除" : "急停互鎖", msg);
            if (!cleared)
            {
                MessageBox.Show(this, msg, "急停互鎖", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            ApplyStatesToUi(_currentXStates, _currentYStates);
            _ = BroadcastCurrentStateAsync(_lastPollLatencyMs);
        };

        station5Control.ResetCountersRequested += () =>
        {
            _q2.ResetCounters();
            AppendLog("[第五題] 已歸零良品、分流及各格位計數。");
            AppendActionLog("計數歸零", "良品、分流及格位計數已歸零。");
            ApplyStatesToUi(_currentXStates, _currentYStates);
            _ = BroadcastCurrentStateAsync(_lastPollLatencyMs);
        };

        station5Control.ManualOutputToggled += async (yIdx, turnOn) =>
        {
            Station5CommandResult res = _q2.RequestManualOutput(yIdx, turnOn, _currentXStates, _currentYStates, DateTime.UtcNow);
            AppendLog($"[第五題手動] {res.Message}");
            AppendActionLog(res.Accepted ? "手動操作" : "互鎖阻擋", res.Message);
            if (!res.Accepted)
            {
                MessageBox.Show(this, res.Message, "操作被互鎖", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            await ExecuteQ2CommandsAsync(res.Commands);
        };

        station5Control.OpenSequenceFlowRequested += ShowSequenceFlowWindow;

        station5Control.ConfigChanged += (cos1Interlock, cos2Interlock) =>
        {
            _q2.Config.RequirePanelCos1Interlock = cos1Interlock;
            _q2.Config.RequirePanelCos2Interlock = cos2Interlock;
            AppendLog($"[組態更新] COS1互鎖={cos1Interlock}, COS2互鎖={cos2Interlock}");
        };

        station5Control.SimWorkpieceSelected += async workpieceType =>
        {
            if (_plcClient is MockFx3uClient mock && mock.IsConnected)
            {
                mock.InsertTestWorkpiece(workpieceType);
                string label = workpieceType switch
                {
                    Q2WorkpieceType.RoundAluminum => "圓形鋁料 (輕: s1=1, s2=0)",
                    Q2WorkpieceType.SquarePlastic => "方形塑料 (中: s1=1, s2=1)",
                    Q2WorkpieceType.SquareAluminum => "方形鋁料 (重: s1=0, s2=1)",
                    _ => "清空工件 (s0=0, s1=0, s2=0)"
                };
                AppendLog($"[離線模擬] 投入測試工件：{label}");
                await PollOnceAsync();
            }
        };

        station5Control.SimPanelChanged += async (cos1Work, cos2Mode, emsNormal) =>
        {
            if (_plcClient is MockFx3uClient mock && mock.IsConnected)
            {
                mock.SetCos1WorkMode(cos1Work);
                mock.SetCos2Mode(cos2Mode);
                mock.SetEmsNormal(emsNormal);
                AppendLog($"[離線模擬] 面板開關 COS1={(cos1Work ? "工作" : "復歸")}, COS2={cos2Mode}, EMS(NC)={(emsNormal ? "正常ON" : "觸發OFF")}");
                await PollOnceAsync();
            }
        };

        station5Control.SimStartResetPulsed += async () =>
        {
            if (_plcClient is MockFx3uClient mock && mock.IsConnected)
            {
                AppendLog("[離線模擬] 按下實體面板 ST/RST (X16) 脈衝");
                mock.SetStartResetButton(true);
                await PollOnceAsync();

                if (_plcClient == mock && mock.IsConnected)
                {
                    mock.SetStartResetButton(false);
                    await PollOnceAsync();
                }
            }
        };
    }

    private void WireSequenceFlowControlEvents()
    {
        sequenceFlowControl.OpenWindowRequested += ShowSequenceFlowWindow;
        sequenceFlowControl.ClearActionLogRequested += () =>
        {
            _actionLogs.Clear();
            _sequenceFlowForm?.ClearActionLogDisplay();
        };
    }

    private void WireRestApiEvents()
    {
        restApiControl.LogMessage += OnRestApiLogMessage;
        restApiControl.PlcStatusSummaryProvider = BuildPlcStatusSummaryForAi;
    }

    private void OnRestApiLogMessage(string message)
    {
        if (_isClosing || IsDisposed || Disposing)
        {
            return;
        }

        AppendLog($"[REST API] {message}");
    }

    private string BuildPlcStatusSummaryForAi()
    {
        bool connected = _plcClient?.IsConnected == true;
        bool isSim = _plcClient is MockFx3uClient or Fx3uSimulatedClient;
        string connText = !connected ? "未連線" : isSim ? "離線模擬" : "實機連線";

        var activeX = new List<string>();
        var activeY = new List<string>();
        for (int i = 0; i < Fx3uProtocol.PointCount; i++)
        {
            if (_currentXStates[i]) activeX.Add(Fx3uProtocol.GetPointName("X", i));
            if (_currentYStates[i]) activeY.Add(Fx3uProtocol.GetPointName("Y", i));
        }

        return
            $"連線狀態: {connText}\n" +
            $"第五題階段: {_q2.StepDisplayText} ({_q2.Phase})\n" +
            $"運作模式: {_q2.ActiveMode}\n" +
            $"急停狀態: {(_q2.IsEmergencyActive ? $"觸發中 (實體={_q2.PhysicalEmsTripped}, 軟體={_q2.SoftwareEmsLatched})" : "正常")}\n" +
            $"目前工件: {_q2.MaterialDisplayName} / {_q2.ColorDisplayName}\n" +
            $"計數統計: 良品={_q2.GoodCount}, 分流={_q2.DivertCount}, 格0={_q2.Slot0Count}, 格2={_q2.Slot2Count}, 格3={_q2.Slot3Count}, 總數={_q2.TotalProcessedCount}\n" +
            $"ON 輸入點 (X): {(activeX.Count > 0 ? string.Join(", ", activeX) : "無")}\n" +
            $"ON 輸出點 (Y): {(activeY.Count > 0 ? string.Join(", ", activeY) : "無")}";
    }

    private void StartTwinWebSocketServer()
    {
        try
        {
            _twinServer.ForceYRequested += HandleTwinForceYRequestedAsync;
            _twinServer.StartResetRequested += HandleTwinStartResetRequestedAsync;
            _twinServer.EpsonFeedRequested += HandleTwinEpsonFeedRequestedAsync;
            _twinServer.PacketLogged += OnTwinPacketLogged;
            _twinServer.ClientCountChanged += OnTwinClientCountChanged;
            _twinServer.Start();

            twinWebViewControl.ConfigureEndpoints(_twinServer.HttpUrl, _twinServer.WebSocketUrl);
            twinWebViewControl.SetInitialPacketHistory(_twinServer.GetPacketHistory());
            twinWebViewControl.UpdateTelemetry(_twinServer.ConnectedClientCount, _twinServer.LastBroadcastLatencyMs, 0);
            AppendLog($"[3D 數位孿生] WebSocket 伺服器已啟動：HTTP={_twinServer.HttpUrl} ｜ HTTPS={_twinServer.HttpsUrl} ｜ WS={_twinServer.WebSocketUrl}");

            _epsonBridge.LogMessage += msg =>
            {
                if (_isClosing || IsDisposed || Disposing) return;
                if (!IsHandleCreated)
                {
                    AppendLog(msg);
                    return;
                }
                BeginInvoke(new Action(async () =>
                {
                    AppendLog(msg);
                    await _twinServer.BroadcastEpsonLogAsync(msg);
                }));
            };
            _epsonBridge.WorkpieceFed += HandleEpsonWorkpieceFedAsync;
            _epsonBridge.ConnectionChanged += _ =>
            {
                if (!IsDisposed && !Disposing && !_isClosing && IsHandleCreated)
                {
                    BeginInvoke(new Action(async () => await _twinServer.BroadcastStateAsync(CreateTwinSnapshot(_plcClient, 0))));
                }
            };
            _epsonBridge.Start();
            UpdateEpsonServerButtonState();
        }
        catch (Exception ex)
        {
            AppendLog($"[3D 數位孿生錯誤] 無法啟動本地 WebSocket 伺服器：{ex.Message}");
        }
    }

    private void TabMain_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (tabMain.SelectedTab == tabTwin3d)
        {
            twinWebViewControl.EnsureNavigated();
        }
    }

    private void RefreshAvailablePorts()
    {
        string? previous = cboPorts.SelectedItem as string;
        cboPorts.Items.Clear();

        string[] ports = Fx3uSerialClient.GetAvailablePorts();
        if (ports.Length > 0)
        {
            cboPorts.Items.AddRange(ports);
            int restoreIdx = previous is not null ? Array.IndexOf(ports, previous) : -1;
            cboPorts.SelectedIndex = restoreIdx >= 0 ? restoreIdx : 0;
        }
    }

    private void BtnRefreshPorts_Click(object? sender, EventArgs e)
    {
        RefreshAvailablePorts();
        AppendLog($"掃描序列埠完成，找到 {cboPorts.Items.Count} 個序列埠。");
    }

    private void ChkSimulation_CheckedChanged(object? sender, EventArgs e)
    {
        bool isSim = chkSimulation.Checked;
        cboPorts.Enabled = !isSim && (_plcClient is null || !_plcClient.IsConnected);
        btnRefreshPorts.Enabled = cboPorts.Enabled;
    }

    private void ChkLogPolling_CheckedChanged(object? sender, EventArgs e)
    {
        _logPollingFrames = chkLogPolling.Checked;
    }

    private async void BtnConnect_Click(object? sender, EventArgs e)
    {
        if (_plcClient is { IsConnected: true })
        {
            await DisconnectPlcAsync();
            return;
        }

        await ConnectPlcAsync();
    }

    private void BtnSequenceFlow_Click(object? sender, EventArgs e)
    {
        ShowSequenceFlowWindow();
    }

    private void BtnEpsonServer_Click(object? sender, EventArgs e)
    {
        try
        {
            if (_epsonBridge.IsRunning)
            {
                _epsonBridge.Stop();
            }
            else
            {
                _epsonBridge.Start();
            }
            UpdateEpsonServerButtonState();
        }
        catch (Exception ex)
        {
            AppendLog($"[Epson Server 錯誤] {ex.Message}");
        }
    }

    private void UpdateEpsonServerButtonState()
    {
        if (_epsonBridge.IsRunning)
        {
            btnEpsonServer.Text = $"Epson Server ({_epsonBridge.Port})";
            btnEpsonServer.BackColor = Color.FromArgb(22, 163, 74);
        }
        else
        {
            btnEpsonServer.Text = "開啟 Epson Server";
            btnEpsonServer.BackColor = Color.FromArgb(51, 65, 85);
        }
    }

    private void ShowSequenceFlowWindow()
    {
        if (_sequenceFlowForm is null || _sequenceFlowForm.IsDisposed)
        {
            _sequenceFlowForm = new SequenceFlowForm();
            _sequenceFlowForm.FormClosed += (_, _) => _sequenceFlowForm = null;
            _sequenceFlowForm.ClearActionLogRequested += () =>
            {
                _actionLogs.Clear();
                sequenceFlowControl.ClearActionLogDisplay();
            };
            _sequenceFlowForm.SetInitialActionLogs(_actionLogs);
            _sequenceFlowForm.UpdateState(_q2);
            _sequenceFlowForm.Show(this);
            return;
        }

        if (_sequenceFlowForm.WindowState == FormWindowState.Minimized)
        {
            _sequenceFlowForm.WindowState = FormWindowState.Normal;
        }

        _sequenceFlowForm.BringToFront();
        _sequenceFlowForm.Activate();
    }

    private async void BtnGlobalEms_Click(object? sender, EventArgs e)
    {
        await TriggerGlobalEmsAsync();
    }

    private async Task TriggerGlobalEmsAsync()
    {
        IReadOnlyList<YOutputCommand> emsCommands = _q2.TriggerSoftwareEms(_currentXStates, _currentYStates, DateTime.UtcNow);
        AppendLog("[急停] 軟體急停已觸發！切斷馬達與下降電磁閥，夾爪維持原夾持狀態不掉落。");
        AppendActionLog("急停觸發", "軟體急停已觸發！切斷馬達與下降電磁閥，夾爪維持原夾持狀態。");
        await ExecuteQ2CommandsAsync(emsCommands);
    }

    private async Task ConnectPlcAsync()
    {
        bool useSimulation = chkSimulation.Checked;
        string selectedPort = cboPorts.SelectedItem as string ?? string.Empty;

        if (!useSimulation && string.IsNullOrWhiteSpace(selectedPort))
        {
            MessageBox.Show(this, "請先選擇連接三菱 PLC FX3U 的序列埠（COM Port）。", "未選擇序列埠", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        btnConnect.Enabled = false;
        try
        {
            IFx3uPlcClient client = useSimulation
                ? new MockFx3uClient { TicksPerTraySlot = 4 }
                : new Fx3uSerialClient();
            if (client is Fx3uSerialClient serialClient)
            {
                serialClient.EpsonLogMessage += OnEpsonSerialLogMessage;
            }
            client.FrameTransmitted += OnClientFrameTransmitted;
            client.FrameReceived += OnClientFrameReceived;

            await Task.Run(() => client.Connect(selectedPort));
            _plcClient = client;

            UpdateConnectionUiState(connected: true, useSimulation ? "模擬模式已連線 (Mock)" : $"已連線 ({selectedPort})");
            AppendLog(useSimulation
                ? "已啟動離線模擬 PLC 模式（MockFx3uClient：含重量判別、氣壓缸/格位極限與急停互鎖模擬）。"
                : $"已連線至真實 PLC：{selectedPort}（9600, 7, Even, 1），同步啟動 Epson 手臂進料連動。");

            if (!useSimulation && _epsonBridge.IsEpsonClientConnected)
            {
                await _epsonBridge.SendCommandToEpsonAsync("START_FEED");
            }

            await PollOnceAsync();
            UpdateTimerState();
        }
        catch (Exception ex)
        {
            UpdateConnectionUiState(connected: false, "連線失敗", isError: true);
            AppendLog($"[連線錯誤] {ex.Message}");
            if (!IsDisposed && !Disposing)
            {
                MessageBox.Show(this, $"無法連線至 PLC：{ex.Message}", "連線失敗", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        finally
        {
            if (!IsDisposed && !Disposing)
            {
                btnConnect.Enabled = true;
            }
        }
    }

    private async Task DisconnectPlcAsync()
    {
        pollTimer.Stop();
        btnConnect.Enabled = false;

        try
        {
            await _ioGate.WaitAsync();
            try
            {
                if (_plcClient is not null)
                {
                    if (_plcClient is Fx3uSerialClient serialClient)
                    {
                        serialClient.EpsonLogMessage -= OnEpsonSerialLogMessage;
                    }
                    _plcClient.FrameTransmitted -= OnClientFrameTransmitted;
                    _plcClient.FrameReceived -= OnClientFrameReceived;
                    _plcClient.Disconnect();
                    _plcClient.Dispose();
                    _plcClient = null;
                }
            }
            finally
            {
                _ioGate.Release();
            }

            Array.Clear(_currentXStates);
            Array.Clear(_currentYStates);
            _lastPollLatencyMs = 0;
            ApplyStatesToUi(_currentXStates, _currentYStates);
            UpdateConnectionUiState(connected: false, "● 未連線");
            AppendLog("已中斷 PLC 連線。");
            await BroadcastCurrentStateAsync(0);
        }
        finally
        {
            if (!IsDisposed && !Disposing)
            {
                btnConnect.Enabled = true;
            }
        }
    }

    private void CboPollInterval_SelectedIndexChanged(object? sender, EventArgs e)
    {
        UpdateTimerState();
    }

    private void UpdateTimerState()
    {
        if (_plcClient is not { IsConnected: true })
        {
            pollTimer.Stop();
            return;
        }

        int? intervalMs = cboPollInterval.SelectedIndex switch
        {
            0 => 50,
            1 => 100,
            2 => 200,
            3 => 300,
            4 => 500,
            5 => 1000,
            _ => null
        };

        if (intervalMs is int ms)
        {
            pollTimer.Interval = ms;
            pollTimer.Start();
        }
        else
        {
            pollTimer.Stop();
        }
    }

    private async void PollTimer_Tick(object? sender, EventArgs e)
    {
        await PollOnceAsync();
    }

    private async void BtnReadOnce_Click(object? sender, EventArgs e)
    {
        await PollOnceAsync();
    }

    private async Task PollOnceAsync()
    {
        if (_plcClient is not { IsConnected: true } client || _isPollingInBackground || IsDisposed || Disposing)
        {
            return;
        }

        _isPollingInBackground = true;
        TwinPlcStateSnapshot? snapshot = null;
        double pollLatencyMs = 0;
        try
        {
            await _ioGate.WaitAsync();
            try
            {
                if (!client.IsConnected || IsDisposed || Disposing)
                {
                    return;
                }

                var sw = Stopwatch.StartNew();
                (bool[] xStates, bool[] yStates) = await Task.Run(() =>
                {
                    bool[] y = client.ReadY0ToY17();
                    bool[] x = client.ReadX0ToX17();
                    return (x, y);
                });

                Q2Phase prevPhase = _q2.Phase;
                int prevTotalCount = _q2.TotalProcessedCount;
                IReadOnlyList<YOutputCommand> commands = _q2.Update(xStates, yStates, DateTime.UtcNow);
                if (commands.Count > 0)
                {
                    await Task.Run(() =>
                    {
                        foreach (YOutputCommand cmd in commands)
                        {
                            client.ForceY(cmd.PointIndex, cmd.TurnOn);
                        }

                        yStates = client.ReadY0ToY17();
                    });

                    foreach (YOutputCommand cmd in commands)
                    {
                        AppendActionLog("輸出動作", $"{MechatronicsQ2Map.GetOutputDisplayLabel(cmd.PointIndex)} -> {(cmd.TurnOn ? "ON" : "OFF")}（{cmd.Reason}）");
                    }
                }
                sw.Stop();
                pollLatencyMs = sw.Elapsed.TotalMilliseconds;
                _lastPollLatencyMs = pollLatencyMs;

                if (_q2.Phase != prevPhase)
                {
                    AppendLog($"[步進切換] {_q2.GetStepDisplayText()} — {_q2.LastStatusMessage}");
                    AppendActionLog("步驟切換", $"{_q2.GetStepDisplayText()} — {_q2.LastStatusMessage}");
                }

                if (_q2.TotalProcessedCount != prevTotalCount)
                {
                    AppendActionLog("計數統計", $"完成件數={_q2.TotalProcessedCount}（良品={_q2.GoodCount}、分流={_q2.DivertCount}、格0={_q2.Slot0Count}、格2={_q2.Slot2Count}、格3={_q2.Slot3Count}）");
                }

                Array.Copy(xStates, _currentXStates, Fx3uProtocol.PointCount);
                Array.Copy(yStates, _currentYStates, Fx3uProtocol.PointCount);
                ApplyStatesToUi(_currentXStates, _currentYStates);
                snapshot = CreateTwinSnapshot(client, pollLatencyMs);
            }
            finally
            {
                _ioGate.Release();
            }

            if (snapshot is not null)
            {
                await BroadcastSnapshotAndTelemetryAsync(snapshot);
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !Disposing)
            {
                pollTimer.Stop();
                UpdateConnectionUiState(connected: client.IsConnected, "通訊異常", isError: true);
                AppendLog($"[讀取錯誤] {ex.Message}");
            }
        }
        finally
        {
            _isPollingInBackground = false;
        }
    }

    private async Task ExecuteQ2CommandsAsync(IReadOnlyList<YOutputCommand> commands)
    {
        if (_plcClient is not { IsConnected: true } client)
        {
            ApplyStatesToUi(_currentXStates, _currentYStates);
            await BroadcastCurrentStateAsync(_lastPollLatencyMs);
            return;
        }

        TwinPlcStateSnapshot? snapshot = null;
        try
        {
            await _ioGate.WaitAsync();
            try
            {
                if (!client.IsConnected || IsDisposed || Disposing)
                {
                    return;
                }

                var sw = Stopwatch.StartNew();
                (bool[] yStates, bool[] xStates) = await Task.Run(() =>
                {
                    foreach (YOutputCommand cmd in commands)
                    {
                        client.ForceY(cmd.PointIndex, cmd.TurnOn);
                    }

                    bool[] y = client.ReadY0ToY17();
                    bool[] x = client.ReadX0ToX17();
                    return (y, x);
                });
                sw.Stop();
                double pollLatencyMs = sw.Elapsed.TotalMilliseconds;
                _lastPollLatencyMs = pollLatencyMs;

                foreach (YOutputCommand cmd in commands)
                {
                    AppendActionLog("輸出動作", $"{MechatronicsQ2Map.GetOutputDisplayLabel(cmd.PointIndex)} -> {(cmd.TurnOn ? "ON" : "OFF")}（{cmd.Reason}）");
                }

                Array.Copy(xStates, _currentXStates, Fx3uProtocol.PointCount);
                Array.Copy(yStates, _currentYStates, Fx3uProtocol.PointCount);
                ApplyStatesToUi(_currentXStates, _currentYStates);
                snapshot = CreateTwinSnapshot(client, pollLatencyMs);
            }
            finally
            {
                _ioGate.Release();
            }

            if (snapshot is not null)
            {
                await BroadcastSnapshotAndTelemetryAsync(snapshot);
            }
        }
        catch (Exception ex)
        {
            AppendLog($"[指令執行錯誤] {ex.Message}");
            if (!IsDisposed && !Disposing)
            {
                MessageBox.Show(this, $"執行 PLC 輸出指令失敗：{ex.Message}", "通訊錯誤", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    /// <summary>
    /// 基本 I/O 分頁按鈕：依據目前讀取到的 Y 狀態進行反相強制切換（並受急停互鎖保護）。
    /// </summary>
    private async Task ToggleOutputPointAsync(int pointIndex)
    {
        if (_plcClient is not { IsConnected: true } client)
        {
            return;
        }

        if (_q2.IsEmergencyActive)
        {
            MessageBox.Show(this, "目前處於急停互鎖狀態，禁止強制輸出 Y 接點！", "急停互鎖", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string pointName = Fx3uProtocol.GetPointName("Y", pointIndex);
        bool currentReadState = _currentYStates[pointIndex];
        bool targetState = !currentReadState;

        _yButtons[pointIndex].Enabled = false;
        TwinPlcStateSnapshot? snapshot = null;
        try
        {
            await _ioGate.WaitAsync();
            try
            {
                if (!client.IsConnected || IsDisposed || Disposing)
                {
                    return;
                }

                var sw = Stopwatch.StartNew();
                (bool[] yStates, bool[] xStates) = await Task.Run(() =>
                {
                    client.ToggleY(pointIndex, currentReadState);
                    bool[] y = client.ReadY0ToY17();
                    bool[] x = client.ReadX0ToX17();
                    return (y, x);
                });
                sw.Stop();
                double pollLatencyMs = sw.Elapsed.TotalMilliseconds;
                _lastPollLatencyMs = pollLatencyMs;

                Array.Copy(xStates, _currentXStates, Fx3uProtocol.PointCount);
                Array.Copy(yStates, _currentYStates, Fx3uProtocol.PointCount);
                ApplyStatesToUi(_currentXStates, _currentYStates);
                snapshot = CreateTwinSnapshot(client, pollLatencyMs);

                AppendLog($"[操作完成] 目前 {pointName} 為 {(currentReadState ? "ON" : "OFF")}，已發送 {pointName} {(targetState ? "ON" : "OFF")} 指令。");
                AppendActionLog("手動切換", $"{MechatronicsQ2Map.GetOutputDisplayLabel(pointIndex)} -> {(targetState ? "ON" : "OFF")}");
            }
            finally
            {
                _ioGate.Release();
            }

            if (snapshot is not null)
            {
                await BroadcastSnapshotAndTelemetryAsync(snapshot);
            }
        }
        catch (Exception ex)
        {
            AppendLog($"[強制輸出錯誤] {pointName} 切換失敗：{ex.Message}");
            if (!IsDisposed && !Disposing)
            {
                MessageBox.Show(this, $"強制 {pointName} {(targetState ? "ON" : "OFF")} 失敗：{ex.Message}", "通訊錯誤", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        finally
        {
            if (!IsDisposed && !Disposing && _plcClient is { IsConnected: true })
            {
                _yButtons[pointIndex].Enabled = !_q2.IsEmergencyActive;
            }
        }
    }

    private void ApplyStatesToUi(bool[] xStates, bool[] yStates)
    {
        InvokeOnUiThread(() =>
        {
            bool connected = _plcClient is { IsConnected: true };
            bool emsLocked = _q2.IsEmergencyActive;

            for (int i = 0; i < Fx3uProtocol.PointCount; i++)
            {
                _xLeds[i].IsOn = xStates[i];
                _yLeds[i].IsOn = yStates[i];

                string yName = Fx3uProtocol.GetPointName("Y", i);
                Button btn = _yButtons[i];
                btn.Enabled = connected && !emsLocked;
                if (yStates[i])
                {
                    btn.Text = $"{yName} (ON)";
                    btn.BackColor = Color.FromArgb(220, 252, 231);
                    btn.ForeColor = Color.FromArgb(21, 128, 61);
                    btn.FlatAppearance.BorderColor = Color.FromArgb(34, 197, 94);
                }
                else
                {
                    btn.Text = $"{yName} (OFF)";
                    btn.BackColor = Color.FromArgb(226, 232, 240);
                    btn.ForeColor = Color.FromArgb(30, 41, 59);
                    btn.FlatAppearance.BorderColor = Color.FromArgb(148, 163, 184);
                }
            }

            station5Control.UpdateView(
                connected,
                _plcClient is MockFx3uClient or Fx3uSimulatedClient,
                xStates,
                yStates,
                _q2);
            sequenceFlowControl.UpdateState(_q2);
            _sequenceFlowForm?.UpdateState(_q2);
        });
    }

    private TwinPlcStateSnapshot CreateTwinSnapshot(IFx3uPlcClient? client, double pollLatencyMs)
    {
        bool connected = client is { IsConnected: true };
        bool isSimulation = client is MockFx3uClient or Fx3uSimulatedClient;
        return TwinPlcStateSnapshot.FromQ2State(
            _q2,
            _currentXStates,
            _currentYStates,
            connected,
            isSimulation,
            pollLatencyMs) with
        {
            EpsonConnected = _epsonBridge.IsEpsonClientConnected,
            EpsonServerPort = _epsonBridge.Port > 0 ? _epsonBridge.Port : EpsonRcBridgeServer.DefaultPort,
            EpsonEndpoint = _epsonBridge.ClientEndpoint
        };
    }

    private async Task BroadcastCurrentStateAsync(double pollLatencyMs)
    {
        if (_isClosing || IsDisposed || Disposing || !_twinServer.IsRunning)
        {
            return;
        }

        TwinPlcStateSnapshot snapshot = CreateTwinSnapshot(_plcClient, pollLatencyMs);
        await BroadcastSnapshotAndTelemetryAsync(snapshot);
    }

    private async Task BroadcastSnapshotAndTelemetryAsync(TwinPlcStateSnapshot snapshot)
    {
        if (_isClosing || IsDisposed || Disposing || !_twinServer.IsRunning)
        {
            return;
        }

        await _twinServer.BroadcastStateAsync(snapshot);
        if (!_isClosing && !IsDisposed && !Disposing)
        {
            twinWebViewControl.UpdateTelemetry(
                _twinServer.ConnectedClientCount,
                _twinServer.LastBroadcastLatencyMs,
                snapshot.PollLatencyMs);
        }
    }

    private async Task<TwinCommandAck> HandleTwinEpsonFeedRequestedAsync(TwinEpsonFeedRequest req)
    {
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (!_epsonBridge.IsEpsonClientConnected)
        {
            return new TwinCommandAck
            {
                Type = "commandAck",
                Accepted = false,
                Message = $"Epson 手臂尚未連線至 Server (Port {_epsonBridge.Port})，必須連線成功才可動作！",
                TimestampUtcMs = nowMs
            };
        }

        string cmd = string.IsNullOrWhiteSpace(req.Command) ? "START_FEED" : req.Command.Trim().ToUpperInvariant();
        bool sent = await _epsonBridge.SendCommandToEpsonAsync(cmd);
        return new TwinCommandAck
        {
            Type = "commandAck",
            Accepted = sent,
            Message = sent
                ? $"已送出 Epson 進料指令：{cmd}"
                : "送出 Epson 進料指令失敗，請確認手臂連線狀態。",
            TimestampUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };
    }

    private void OnEpsonSerialLogMessage(string msg)
    {
        if (IsDisposed || Disposing) return;
        BeginInvoke(new Action(() => AppendLog(msg)));
    }

    private Task<bool> HandleEpsonWorkpieceFedAsync(Q2WorkpieceType wpType, string rawArg)
    {
        if (_isClosing || IsDisposed || Disposing)
        {
            return Task.FromResult(false);
        }

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        BeginInvoke(new Action(async () =>
        {
            try
            {
                if (_plcClient is MockFx3uClient mock && mock.IsConnected)
                {
                    AppendLog($"[Epson RC+ 7.0] 收到入料通知 ({rawArg})，投入工件並繼續數位孿生分揀動作");
                    mock.InsertTestWorkpiece(wpType);
                    await PollOnceAsync();

                    if (_plcClient == mock && mock.IsConnected)
                    {
                        mock.SetStartResetButton(true);
                        await PollOnceAsync();
                    }

                    if (_plcClient == mock && mock.IsConnected)
                    {
                        mock.SetStartResetButton(false);
                        await PollOnceAsync();
                    }

                    tcs.TrySetResult(true);
                }
                else if (_plcClient is Fx3uSerialClient { IsConnected: true })
                {
                    AppendLog($"[Epson 手臂進料] 已放入工件 ({rawArg})，實體 PLC ({((Fx3uSerialClient)_plcClient).PortName}) 由感測器 s0/s1/s2 接手後續分揀。");
                    tcs.TrySetResult(true);
                }
                else
                {
                    AppendLog($"[Epson RC+ 7.0] 收到入料通知 ({rawArg})，但目前 PLC 尚未連線。");
                    tcs.TrySetResult(false);
                }
            }
            catch
            {
                tcs.TrySetResult(false);
            }
        }));

        return tcs.Task;
    }

    private Task<TwinCommandAck> HandleTwinStartResetRequestedAsync()
    {
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (_isClosing || IsDisposed || Disposing)
        {
            return Task.FromResult(new TwinCommandAck
            {
                Type = "commandAck",
                Accepted = false,
                PointIndex = MechatronicsQ2Map.X16_ST_RST,
                TurnOn = false,
                Message = "視窗正在關閉，拒絕 ST/RST 指令。",
                TimestampUtcMs = nowMs
            });
        }

        var tcs = new TaskCompletionSource<TwinCommandAck>(TaskCreationOptions.RunContinuationsAsynchronously);
        BeginInvoke(new Action(async () =>
        {
            try
            {
                if (_plcClient is MockFx3uClient mock && mock.IsConnected)
                {
                    AppendLog("[3D 數位孿生] 觸發 ST/RST (X16) 啟動/復歸脈衝");
                    mock.SetStartResetButton(true);
                    await PollOnceAsync();

                    if (_plcClient == mock && mock.IsConnected)
                    {
                        mock.SetStartResetButton(false);
                        await PollOnceAsync();
                    }

                    tcs.TrySetResult(new TwinCommandAck
                    {
                        Type = "commandAck",
                        Accepted = true,
                        PointIndex = MechatronicsQ2Map.X16_ST_RST,
                        TurnOn = true,
                        Message = "已送出 ST/RST (X16) 啟動/復歸脈衝。",
                        TimestampUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                    });
                }
                else
                {
                    tcs.TrySetResult(new TwinCommandAck
                    {
                        Type = "commandAck",
                        Accepted = false,
                        PointIndex = MechatronicsQ2Map.X16_ST_RST,
                        TurnOn = false,
                        Message = "請先連線（離線模擬模式支援網頁觸發 ST/RST）。",
                        TimestampUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                    });
                }
            }
            catch (Exception ex)
            {
                tcs.TrySetResult(new TwinCommandAck
                {
                    Type = "commandAck",
                    Accepted = false,
                    PointIndex = MechatronicsQ2Map.X16_ST_RST,
                    TurnOn = false,
                    Message = $"ST/RST 執行失敗：{ex.Message}",
                    TimestampUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                });
            }
        }));

        return tcs.Task;
    }

    private async Task<TwinCommandAck> HandleTwinForceYRequestedAsync(TwinForceYRequest req)
    {
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (_isClosing || IsDisposed || Disposing)
        {
            return new TwinCommandAck
            {
                Type = "commandAck",
                Accepted = false,
                PointIndex = req.PointIndex,
                TurnOn = req.TurnOn,
                Message = "主視窗正在關閉，無法執行輸出指令。",
                TimestampUtcMs = nowMs
            };
        }

        TwinCommandAck ack;
        TwinPlcStateSnapshot? broadcastSnapshot = null;
        string? logLine;
        string? actionCategory;
        string? actionMessage;

        await _ioGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_isClosing || IsDisposed || Disposing)
            {
                return new TwinCommandAck
                {
                    Type = "commandAck",
                    Accepted = false,
                    PointIndex = req.PointIndex,
                    TurnOn = req.TurnOn,
                    Message = "主視窗正在關閉，無法執行輸出指令。",
                    TimestampUtcMs = nowMs
                };
            }

            if (_plcClient is not { IsConnected: true } client)
            {
                ack = new TwinCommandAck
                {
                    Type = "commandAck",
                    Accepted = false,
                    PointIndex = req.PointIndex,
                    TurnOn = req.TurnOn,
                    Message = "PLC 尚未連線，無法從 3D 介面強制輸出 Y 接點。",
                    TimestampUtcMs = nowMs
                };
                logLine = $"[3D 遠端控制拒絕] {ack.Message}";
                actionCategory = "3D 互鎖阻擋";
                actionMessage = ack.Message;
            }
            else
            {
                bool targetTurnOn = req.Type.Equals("toggleY", StringComparison.OrdinalIgnoreCase)
                    ? !_currentYStates[req.PointIndex]
                    : req.TurnOn;

                Station5CommandResult res = _q2.RequestManualOutput(
                    req.PointIndex,
                    targetTurnOn,
                    _currentXStates,
                    _currentYStates,
                    DateTime.UtcNow);

                if (!res.Accepted)
                {
                    ack = new TwinCommandAck
                    {
                        Type = "commandAck",
                        Accepted = false,
                        PointIndex = req.PointIndex,
                        TurnOn = targetTurnOn,
                        Message = res.Message,
                        TimestampUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                    };
                    logLine = $"[3D 互鎖阻擋] {res.Message}";
                    actionCategory = "3D 互鎖阻擋";
                    actionMessage = res.Message;
                }
                else
                {
                    var sw = Stopwatch.StartNew();
                    (bool[] yStates, bool[] xStates) = await Task.Run(() =>
                    {
                        foreach (YOutputCommand cmd in res.Commands)
                        {
                            client.ForceY(cmd.PointIndex, cmd.TurnOn);
                        }

                        bool[] y = client.ReadY0ToY17();
                        bool[] x = client.ReadX0ToX17();
                        return (y, x);
                    }).ConfigureAwait(false);
                    sw.Stop();

                    double pollLatencyMs = sw.Elapsed.TotalMilliseconds;
                    _lastPollLatencyMs = pollLatencyMs;

                    Array.Copy(xStates, _currentXStates, Fx3uProtocol.PointCount);
                    Array.Copy(yStates, _currentYStates, Fx3uProtocol.PointCount);

                    broadcastSnapshot = CreateTwinSnapshot(client, pollLatencyMs);
                    ack = new TwinCommandAck
                    {
                        Type = "commandAck",
                        Accepted = true,
                        PointIndex = req.PointIndex,
                        TurnOn = targetTurnOn,
                        Message = res.Message,
                        TimestampUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                    };
                    logLine = $"[3D 手動輸出] {res.Message}";
                    actionCategory = "3D 手動操作";
                    actionMessage = res.Message;
                }
            }
        }
        finally
        {
            _ioGate.Release();
        }

        if (broadcastSnapshot is not null)
        {
            await BroadcastSnapshotAndTelemetryAsync(broadcastSnapshot).ConfigureAwait(false);
        }

        if (!_isClosing && !IsDisposed && !Disposing)
        {
            if (broadcastSnapshot is not null)
            {
                ApplyStatesToUi(broadcastSnapshot.X, broadcastSnapshot.Y);
            }

            if (logLine is not null)
            {
                AppendLog(logLine);
            }

            if (actionCategory is not null && actionMessage is not null)
            {
                AppendActionLog(actionCategory, actionMessage);
            }
        }

        return ack;
    }

    private void OnTwinPacketLogged(TwinPacketLogEntry entry)
    {
        if (_isClosing || IsDisposed || Disposing)
        {
            return;
        }

        twinWebViewControl.AppendPacketLog(entry);
    }

    private void OnTwinClientCountChanged(int count)
    {
        if (_isClosing || IsDisposed || Disposing)
        {
            return;
        }

        twinWebViewControl.UpdateTelemetry(count, _twinServer.LastBroadcastLatencyMs, _lastPollLatencyMs);
    }

    private void UpdateConnectionUiState(bool connected, string statusText, bool isError = false)
    {
        InvokeOnUiThread(() =>
        {
            btnConnect.Text = connected ? "中斷連線" : "連線 PLC";
            btnConnect.BackColor = connected ? Color.FromArgb(220, 38, 38) : Color.FromArgb(37, 99, 235);

            chkSimulation.Enabled = !connected;
            cboPorts.Enabled = !connected && !chkSimulation.Checked;
            btnRefreshPorts.Enabled = !connected && !chkSimulation.Checked;
            btnReadOnce.Enabled = connected;
            btnGlobalEms.Enabled = connected;

            foreach (Button btn in _yButtons)
            {
                btn.Enabled = connected && !_q2.IsEmergencyActive;
            }

            lblConnectionStatus.Text = statusText;
            if (isError)
            {
                lblConnectionStatus.BackColor = Color.FromArgb(254, 226, 226);
                lblConnectionStatus.ForeColor = Color.FromArgb(185, 28, 28);
            }
            else if (connected)
            {
                lblConnectionStatus.BackColor = Color.FromArgb(220, 252, 231);
                lblConnectionStatus.ForeColor = Color.FromArgb(21, 128, 61);
            }
            else
            {
                lblConnectionStatus.BackColor = Color.FromArgb(226, 232, 240);
                lblConnectionStatus.ForeColor = Color.FromArgb(51, 65, 85);
            }
        });
    }

    private void OnClientFrameTransmitted(string operation, byte[] data)
    {
        if (ShouldLogOperation(operation))
        {
            string line = $"TX [{operation}]: {Fx3uProtocol.FormatHex(data)}";
            InvokeOnUiThread(() => AppendLog(line));
        }
    }

    private void OnClientFrameReceived(string operation, byte[] data)
    {
        if (ShouldLogOperation(operation))
        {
            string line = $"RX [{operation}]: {Fx3uProtocol.FormatHex(data)}";
            InvokeOnUiThread(() => AppendLog(line));
        }
    }

    private bool ShouldLogOperation(string operation)
    {
        if (_logPollingFrames)
        {
            return true;
        }

        return !operation.StartsWith("讀取 ", StringComparison.Ordinal);
    }

    private void AppendActionLog(string category, string message)
    {
        string entry = $"[{DateTime.Now:HH:mm:ss.fff}] [{category}] {message}";
        InvokeOnUiThread(() =>
        {
            if (_actionLogs.Count >= 1000)
            {
                _actionLogs.RemoveAt(0);
            }

            _actionLogs.Add(entry);
            sequenceFlowControl.AppendActionLog(entry);
            _sequenceFlowForm?.AppendActionLog(entry);
        });
    }

    private void AppendLog(string message)
    {
        InvokeOnUiThread(() =>
        {
            if (txtLog.TextLength > 20000)
            {
                txtLog.Clear();
            }

            txtLog.AppendText($"[{DateTime.Now:HH:mm:ss.fff}] {message}{Environment.NewLine}");
        });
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

    private void BtnClearLog_Click(object? sender, EventArgs e)
    {
        txtLog.Clear();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _isClosing = true;
        pollTimer.Stop();

        _twinServer.ForceYRequested -= HandleTwinForceYRequestedAsync;
        _twinServer.StartResetRequested -= HandleTwinStartResetRequestedAsync;
        _twinServer.EpsonFeedRequested -= HandleTwinEpsonFeedRequestedAsync;
        _epsonBridge.WorkpieceFed -= HandleEpsonWorkpieceFedAsync;
        _epsonBridge.Dispose();
        _twinServer.PacketLogged -= OnTwinPacketLogged;
        _twinServer.ClientCountChanged -= OnTwinClientCountChanged;
        _twinServer.Dispose();

        restApiControl.LogMessage -= OnRestApiLogMessage;
        restApiControl.PlcStatusSummaryProvider = null;

        if (_plcClient is not null)
        {
            _plcClient.FrameTransmitted -= OnClientFrameTransmitted;
            _plcClient.FrameReceived -= OnClientFrameReceived;
            _plcClient.Dispose();
            _plcClient = null;
        }

        _pointToolTip.Dispose();
        base.OnFormClosing(e);
    }
}
