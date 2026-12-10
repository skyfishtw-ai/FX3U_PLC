using Fx3uPlcMonitor.Communication;
using Fx3uPlcMonitor.Controls;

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
    private IFx3uPlcClient? _plcClient;
    private bool _isPollingInBackground;

    public MainForm()
    {
        InitializeComponent();
        BuildPointMatrix();
        RefreshAvailablePorts();
    }

    private void BuildPointMatrix()
    {
        // 建立 16 顆 X 輸入狀態燈號（X0~X7、X10~X17）
        for (int i = 0; i < Fx3uProtocol.PointCount; i++)
        {
            int index = i;
            var led = new LedIndicator
            {
                Text = Fx3uProtocol.GetPointName("X", i),
                Dock = DockStyle.Fill,
                Margin = new Padding(4)
            };

            // 模擬模式下允許點擊 X 燈號切換模擬輸入訊號
            led.Click += (_, _) =>
            {
                if (_plcClient is Fx3uSimulatedClient sim && sim.IsConnected)
                {
                    bool next = !_currentXStates[index];
                    sim.SetSimulatedInputX(index, next);
                    _ = PollOnceAsync();
                }
            };

            _xLeds[i] = led;
            tblInputsX.Controls.Add(led, i % 8, i / 8);
        }

        // 建立 16 顆 Y 狀態燈號與 16 顆 Y 強制切換按鈕（Y0~Y7、Y10~Y17）
        for (int i = 0; i < Fx3uProtocol.PointCount; i++)
        {
            int index = i;
            string pointName = Fx3uProtocol.GetPointName("Y", i);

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

            var btn = new Button
            {
                Text = $"{pointName} (OFF)",
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                Enabled = false,
                Dock = DockStyle.Bottom,
                Height = 34,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(226, 232, 240),
                ForeColor = Color.FromArgb(30, 41, 59),
                Tag = index
            };
            btn.FlatAppearance.BorderColor = Color.FromArgb(148, 163, 184);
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

    private async void BtnConnect_Click(object? sender, EventArgs e)
    {
        if (_plcClient is { IsConnected: true })
        {
            await DisconnectPlcAsync();
            return;
        }

        await ConnectPlcAsync();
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
            IFx3uPlcClient client = useSimulation ? new Fx3uSimulatedClient() : new Fx3uSerialClient();
            client.FrameTransmitted += OnClientFrameTransmitted;
            client.FrameReceived += OnClientFrameReceived;

            await Task.Run(() => client.Connect(selectedPort));
            _plcClient = client;

            UpdateConnectionUiState(connected: true, useSimulation ? "模擬模式已連線" : $"已連線 ({selectedPort})");
            AppendLog(useSimulation
                ? "已啟動離線模擬 PLC 模式（可點擊 X 燈號模擬輸入，點擊 Y 按鈕測試反相輸出）。"
                : $"已連線至真實 PLC：{selectedPort}（9600, 7, Even, 1）");

            await PollOnceAsync();
            UpdateTimerState();
        }
        catch (Exception ex)
        {
            UpdateConnectionUiState(connected: false, "連線失敗", isError: true);
            AppendLog($"[連線錯誤] {ex.Message}");
            MessageBox.Show(this, $"無法連線至 PLC：{ex.Message}", "連線失敗", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            btnConnect.Enabled = true;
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
            btnConnect.Enabled = true;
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
        if (_plcClient is not { IsConnected: true } client || _isPollingInBackground)
        {
            return;
        }

        _isPollingInBackground = true;
        try
        {
            await _ioGate.WaitAsync();
            try
            {
                if (!client.IsConnected)
                {
                    return;
                }

                (bool[] xStates, bool[] yStates) = await Task.Run(() =>
                {
                    bool[] y = client.ReadY0ToY17();
                    bool[] x = client.ReadX0ToX17();
                    return (x, y);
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
            pollTimer.Stop();
            UpdateConnectionUiState(connected: client.IsConnected, "通訊異常", isError: true);
            AppendLog($"[讀取錯誤] {ex.Message}");
        }
        finally
        {
            _isPollingInBackground = false;
        }
    }

    /// <summary>
    /// 依據目前畫面上讀取到的 Y 狀態發送強制 ON/OFF 指令：
    /// 目前 OFF -> 送出 Yn ON；目前 ON -> 送出 Yn OFF。
    /// </summary>
    private async Task ToggleOutputPointAsync(int pointIndex)
    {
        if (_plcClient is not { IsConnected: true } client)
        {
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
                if (!client.IsConnected)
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
            MessageBox.Show(this, $"強制 {pointName} {(targetState ? "ON" : "OFF")} 失敗：{ex.Message}", "通訊錯誤", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            if (_plcClient is { IsConnected: true })
            {
                _yButtons[pointIndex].Enabled = true;
            }
        }
    }

    private void ApplyStatesToUi(bool[] xStates, bool[] yStates)
    {
        for (int i = 0; i < Fx3uProtocol.PointCount; i++)
        {
            _xLeds[i].IsOn = xStates[i];
            _yLeds[i].IsOn = yStates[i];

            string yName = Fx3uProtocol.GetPointName("Y", i);
            Button btn = _yButtons[i];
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
    }

    private void UpdateConnectionUiState(bool connected, string statusText, bool isError = false)
    {
        btnConnect.Text = connected ? "中斷連線" : "連線 PLC";
        btnConnect.BackColor = connected ? Color.FromArgb(220, 38, 38) : Color.FromArgb(37, 99, 235);

        chkSimulation.Enabled = !connected;
        cboPorts.Enabled = !connected && !chkSimulation.Checked;
        btnRefreshPorts.Enabled = !connected && !chkSimulation.Checked;
        btnReadOnce.Enabled = connected;

        foreach (Button btn in _yButtons)
        {
            btn.Enabled = connected;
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
    }

    private void OnClientFrameTransmitted(string operation, byte[] data)
    {
        if (ShouldLogOperation(operation))
        {
            BeginInvoke(() => AppendLog($"TX [{operation}]: {Fx3uProtocol.FormatHex(data)}"));
        }
    }

    private void OnClientFrameReceived(string operation, byte[] data)
    {
        if (ShouldLogOperation(operation))
        {
            BeginInvoke(() => AppendLog($"RX [{operation}]: {Fx3uProtocol.FormatHex(data)}"));
        }
    }

    private bool ShouldLogOperation(string operation)
    {
        if (chkLogPolling.Checked)
        {
            return true;
        }

        return !operation.StartsWith("讀取 ", StringComparison.Ordinal);
    }

    private void AppendLog(string message)
    {
        if (IsDisposed)
        {
            return;
        }

        if (txtLog.TextLength > 20000)
        {
            txtLog.Clear();
        }

        txtLog.AppendText($"[{DateTime.Now:HH:mm:ss.fff}] {message}{Environment.NewLine}");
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

        base.OnFormClosing(e);
    }
}
