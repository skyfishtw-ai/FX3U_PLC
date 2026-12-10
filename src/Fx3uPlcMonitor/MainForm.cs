using Fx3uPlcMonitor.Communication;
using Fx3uPlcMonitor.Controls;
using Fx3uPlcMonitor.Station5;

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
    private IFx3uPlcClient? _plcClient;
    private bool _isPollingInBackground;
    private volatile bool _logPollingFrames;

    public MainForm()
    {
        InitializeComponent();
        _logPollingFrames = chkLogPolling.Checked;
        BuildPointMatrix();
        WireStation5Events();
        RefreshAvailablePorts();
        ApplyStatesToUi(_currentXStates, _currentYStates);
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
            Station5CommandResult res = _q2.RequestStartAuto(mode, _currentXStates, DateTime.UtcNow);
            AppendLog($"[第五題] {res.Message}");
            if (!res.Accepted)
            {
                MessageBox.Show(this, res.Message, "無法啟動自動", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            await PollOnceAsync();
        };

        station5Control.OriginReturnRequested += async () =>
        {
            Station5CommandResult res = _q2.RequestOriginReturn(_currentXStates, DateTime.UtcNow);
            AppendLog($"[第五題] {res.Message}");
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
            if (!res.Accepted)
            {
                MessageBox.Show(this, res.Message, "無法切換手動", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            ApplyStatesToUi(_currentXStates, _currentYStates);
        };

        station5Control.SoftwareEmsTriggered += async () => await TriggerGlobalEmsAsync();

        station5Control.SoftwareEmsCleared += () =>
        {
            bool cleared = _q2.TryClearSoftwareEms(_currentXStates, out string msg);
            AppendLog($"[急停解除] {msg}");
            if (!cleared)
            {
                MessageBox.Show(this, msg, "急停互鎖", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            ApplyStatesToUi(_currentXStates, _currentYStates);
        };

        station5Control.ResetCountersRequested += () =>
        {
            _q2.ResetCounters();
            AppendLog("[第五題] 已歸零良品、分流及各格位計數。");
            ApplyStatesToUi(_currentXStates, _currentYStates);
        };

        station5Control.ManualOutputToggled += async (yIdx, turnOn) =>
        {
            Station5CommandResult res = _q2.RequestManualOutput(yIdx, turnOn, _currentXStates, _currentYStates, DateTime.UtcNow);
            AppendLog($"[第五題手動] {res.Message}");
            if (!res.Accepted)
            {
                MessageBox.Show(this, res.Message, "操作被互鎖", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            await ExecuteQ2CommandsAsync(res.Commands);
        };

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

    private async void BtnGlobalEms_Click(object? sender, EventArgs e)
    {
        await TriggerGlobalEmsAsync();
    }

    private async Task TriggerGlobalEmsAsync()
    {
        IReadOnlyList<YOutputCommand> emsCommands = _q2.TriggerSoftwareEms(_currentXStates, _currentYStates, DateTime.UtcNow);
        AppendLog("[急停] 軟體急停已觸發！切斷馬達與下降電磁閥，夾爪維持原夾持狀態不掉落。");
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
            IFx3uPlcClient client = useSimulation ? new MockFx3uClient() : new Fx3uSerialClient();
            client.FrameTransmitted += OnClientFrameTransmitted;
            client.FrameReceived += OnClientFrameReceived;

            await Task.Run(() => client.Connect(selectedPort));
            _plcClient = client;

            UpdateConnectionUiState(connected: true, useSimulation ? "模擬模式已連線 (Mock)" : $"已連線 ({selectedPort})");
            AppendLog(useSimulation
                ? "已啟動離線模擬 PLC 模式（MockFx3uClient：含重量判別、氣壓缸/格位極限與急停互鎖模擬）。"
                : $"已連線至真實 PLC：{selectedPort}（9600, 7, Even, 1）");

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
            ApplyStatesToUi(_currentXStates, _currentYStates);
            UpdateConnectionUiState(connected: false, "● 未連線");
            AppendLog("已中斷 PLC 連線。");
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
            0 => 200,
            1 => 300,
            2 => 500,
            3 => 1000,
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
        try
        {
            await _ioGate.WaitAsync();
            try
            {
                if (!client.IsConnected || IsDisposed || Disposing)
                {
                    return;
                }

                (bool[] xStates, bool[] yStates) = await Task.Run(() =>
                {
                    bool[] y = client.ReadY0ToY17();
                    bool[] x = client.ReadX0ToX17();
                    return (x, y);
                });

                Q2Phase prevPhase = _q2.Phase;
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
                }

                if (_q2.Phase != prevPhase)
                {
                    AppendLog($"[步進切換] {_q2.GetStepDisplayText()} — {_q2.LastStatusMessage}");
                }

                Array.Copy(xStates, _currentXStates, Fx3uProtocol.PointCount);
                Array.Copy(yStates, _currentYStates, Fx3uProtocol.PointCount);
                ApplyStatesToUi(_currentXStates, _currentYStates);
            }
            finally
            {
                _ioGate.Release();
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
            return;
        }

        try
        {
            await _ioGate.WaitAsync();
            try
            {
                if (!client.IsConnected || IsDisposed || Disposing)
                {
                    return;
                }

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

                Array.Copy(xStates, _currentXStates, Fx3uProtocol.PointCount);
                Array.Copy(yStates, _currentYStates, Fx3uProtocol.PointCount);
                ApplyStatesToUi(_currentXStates, _currentYStates);
            }
            finally
            {
                _ioGate.Release();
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
        try
        {
            await _ioGate.WaitAsync();
            try
            {
                if (!client.IsConnected || IsDisposed || Disposing)
                {
                    return;
                }

                (bool[] yStates, bool[] xStates) = await Task.Run(() =>
                {
                    client.ToggleY(pointIndex, currentReadState);
                    bool[] y = client.ReadY0ToY17();
                    bool[] x = client.ReadX0ToX17();
                    return (y, x);
                });

                Array.Copy(xStates, _currentXStates, Fx3uProtocol.PointCount);
                Array.Copy(yStates, _currentYStates, Fx3uProtocol.PointCount);
                ApplyStatesToUi(_currentXStates, _currentYStates);

                AppendLog($"[操作完成] 目前 {pointName} 為 {(currentReadState ? "ON" : "OFF")}，已發送 {pointName} {(targetState ? "ON" : "OFF")} 指令。");
            }
            finally
            {
                _ioGate.Release();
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
        });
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
        pollTimer.Stop();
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
