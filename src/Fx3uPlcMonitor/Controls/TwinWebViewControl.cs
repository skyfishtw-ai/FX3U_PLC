using System.Diagnostics;
using Fx3uPlcMonitor.Twin;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Fx3uPlcMonitor.Controls;

/// <summary>
/// 第 4 分頁：3D 數位孿生（虛實同動）控制項。
/// 內嵌 WebView2 顯示本地 Three.js 3D 場景，提供雙向 WebSocket 狀態欄、外部瀏覽器開啟與即時 [WS TX]/[WS RX] 封包紀錄。
/// </summary>
public sealed class TwinWebViewControl : UserControl
{
    private readonly TextBox _txtHttpUrl = new();
    private readonly TextBox _txtWsUrl = new();
    private readonly Label _lblClientCount = new();
    private readonly Label _lblLatency = new();
    private readonly Label _lblWebViewStatus = new();
    private readonly Button _btnOpenExternal = new();
    private readonly Button _btnRefresh3d = new();
    private readonly Button _btnTogglePacketLog = new();

    private readonly Panel _webViewHost = new();
    private readonly WebView2 _webView = new();
    private readonly Label _lblFallbackMessage = new();

    private readonly GroupBox _grpPacketLog = new();
    private readonly CheckBox _chkShowStateBroadcast = new();
    private readonly CheckBox _chkAutoScroll = new();
    private readonly Label _lblPacketCount = new();
    private readonly Button _btnClearPacketLog = new();
    private readonly TextBox _txtPacketLog = new();

    private string _httpUrl = string.Empty;
    private string _wsUrl = string.Empty;
    private bool _webViewInitStarted;
    private bool _webViewReady;
    private bool _packetLogCollapsed;
    private int _packetCount;

    public TwinWebViewControl()
    {
        BackColor = Color.FromArgb(241, 245, 249);
        BuildLayout();
    }

    public void ConfigureEndpoints(string httpUrl, string webSocketUrl)
    {
        InvokeOnUiThread(() =>
        {
            _httpUrl = httpUrl;
            _wsUrl = webSocketUrl;
            _txtHttpUrl.Text = string.IsNullOrWhiteSpace(httpUrl) ? "(未啟動)" : httpUrl;
            _txtWsUrl.Text = string.IsNullOrWhiteSpace(webSocketUrl) ? "(未啟動)" : webSocketUrl;

            bool hasUrl = !string.IsNullOrWhiteSpace(httpUrl);
            _btnOpenExternal.Enabled = hasUrl;
            _btnRefresh3d.Enabled = hasUrl;

            if (hasUrl && IsHandleCreated)
            {
                _ = EnsureWebViewNavigatedAsync();
            }
        });
    }

    public void EnsureNavigated()
    {
        InvokeOnUiThread(() =>
        {
            if (!string.IsNullOrWhiteSpace(_httpUrl) && IsHandleCreated)
            {
                _ = EnsureWebViewNavigatedAsync();
            }
        });
    }

    public void UpdateTelemetry(int connectedClients, double broadcastLatencyMs, double pollLatencyMs)
    {
        InvokeOnUiThread(() =>
        {
            _lblClientCount.Text = $"連線客戶端: {connectedClients}";
            if (connectedClients > 0)
            {
                _lblClientCount.BackColor = Color.FromArgb(220, 252, 231);
                _lblClientCount.ForeColor = Color.FromArgb(21, 128, 61);
            }
            else
            {
                _lblClientCount.BackColor = Color.FromArgb(226, 232, 240);
                _lblClientCount.ForeColor = Color.FromArgb(51, 65, 85);
            }

            _lblLatency.Text = $"推播延遲: {broadcastLatencyMs:0.##} ms ｜ PLC 輪詢: {pollLatencyMs:0.##} ms";
        });
    }

    public void SetInitialPacketHistory(IReadOnlyList<TwinPacketLogEntry> entries)
    {
        TwinPacketLogEntry[] snapshot = entries.ToArray();
        InvokeOnUiThread(() =>
        {
            _txtPacketLog.Clear();
            _packetCount = 0;
            foreach (TwinPacketLogEntry entry in snapshot)
            {
                AppendPacketLogCore(entry);
            }
        });
    }

    public void AppendPacketLog(TwinPacketLogEntry entry)
    {
        InvokeOnUiThread(() => AppendPacketLogCore(entry));
    }

    public void Reload3D()
    {
        InvokeOnUiThread(() =>
        {
            if (_webViewReady && _webView.CoreWebView2 is not null)
            {
                _webView.CoreWebView2.Reload();
                _lblWebViewStatus.Text = "WebView2: 已重新整理 3D";
                return;
            }

            if (!string.IsNullOrWhiteSpace(_httpUrl))
            {
                _ = EnsureWebViewNavigatedAsync();
            }
        });
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!string.IsNullOrWhiteSpace(_httpUrl) && !_webViewInitStarted)
        {
            _ = EnsureWebViewNavigatedAsync();
        }
    }

    private async Task EnsureWebViewNavigatedAsync()
    {
        if (IsDisposed || Disposing || string.IsNullOrWhiteSpace(_httpUrl))
        {
            return;
        }

        if (_webViewReady && _webView.CoreWebView2 is not null)
        {
            string current = _webView.CoreWebView2.Source ?? string.Empty;
            if (!string.Equals(current, _httpUrl, StringComparison.OrdinalIgnoreCase))
            {
                _webView.CoreWebView2.Navigate(_httpUrl);
            }
            return;
        }

        if (_webViewInitStarted)
        {
            return;
        }

        _webViewInitStarted = true;
        _lblWebViewStatus.Text = "WebView2: 初始化中...";

        try
        {
            string userDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Fx3uPlcMonitor",
                "WebView2");
            Directory.CreateDirectory(userDataFolder);

            CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: userDataFolder);

            if (IsDisposed || Disposing || _webView.IsDisposed)
            {
                return;
            }

            await _webView.EnsureCoreWebView2Async(env);
            if (IsDisposed || Disposing || _webView.IsDisposed || _webView.CoreWebView2 is null)
            {
                return;
            }

            _webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
            _webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            _webView.CoreWebView2.NavigationCompleted += (_, args) =>
            {
                InvokeOnUiThread(() =>
                {
                    _lblWebViewStatus.Text = args.IsSuccess
                        ? "WebView2: 3D 場景已載入"
                        : $"WebView2: 載入異常 ({args.WebErrorStatus})";
                    _lblWebViewStatus.ForeColor = args.IsSuccess
                        ? Color.FromArgb(21, 128, 61)
                        : Color.FromArgb(185, 28, 28);
                });
            };

            _webViewReady = true;
            _lblFallbackMessage.Visible = false;
            _webView.Visible = true;
            _webView.CoreWebView2.Navigate(_httpUrl);
        }
        catch (Exception ex)
        {
            _webViewInitStarted = false;
            InvokeOnUiThread(() =>
            {
                _lblWebViewStatus.Text = "WebView2: 無法啟動（可改用外部瀏覽器）";
                _lblWebViewStatus.ForeColor = Color.FromArgb(185, 28, 28);
                _webView.Visible = false;
                _lblFallbackMessage.Text =
                    $"無法初始化內嵌 WebView2：{ex.Message}{Environment.NewLine}{Environment.NewLine}" +
                    $"請確認已安裝 Microsoft Edge WebView2 Runtime，或點擊上方「在外部瀏覽器開啟」於瀏覽器檢視 3D 數位孿生：{Environment.NewLine}{_httpUrl}";
                _lblFallbackMessage.Visible = true;
            });
        }
    }

    private void AppendPacketLogCore(TwinPacketLogEntry entry)
    {
        if (!_chkShowStateBroadcast.Checked &&
            string.Equals(entry.MessageType, "plcState", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (_txtPacketLog.TextLength > 36000)
        {
            _txtPacketLog.Clear();
            _packetCount = 0;
        }

        _txtPacketLog.AppendText(entry.FormatLine() + Environment.NewLine);
        _packetCount++;
        _lblPacketCount.Text = $"共 {_packetCount} 筆";

        if (_chkAutoScroll.Checked)
        {
            _txtPacketLog.SelectionStart = _txtPacketLog.TextLength;
            _txtPacketLog.ScrollToCaret();
        }
    }

    private void OpenInExternalBrowser()
    {
        if (string.IsNullOrWhiteSpace(_httpUrl))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(_httpUrl) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"無法開啟外部瀏覽器：{ex.Message}", "開啟失敗", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void TogglePacketLogPanel()
    {
        _packetLogCollapsed = !_packetLogCollapsed;
        _grpPacketLog.Visible = !_packetLogCollapsed;
        _btnTogglePacketLog.Text = _packetLogCollapsed ? "展開封包紀錄" : "收合封包紀錄";
    }

    private void BuildLayout()
    {
        Padding = new Padding(8);

        // 1. 頂部 3D 數位孿生工具列
        var toolbar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 72,
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(10, 6, 10, 6)
        };

        var row1 = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 30,
            ColumnCount = 6,
            RowCount = 1
        };
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48F));
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52F));
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row1.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var lblHttp = new Label
        {
            Text = "HTTP 位址:",
            AutoSize = true,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            ForeColor = Color.FromArgb(51, 65, 85),
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 6, 4, 0)
        };

        _txtHttpUrl.ReadOnly = true;
        _txtHttpUrl.BorderStyle = BorderStyle.FixedSingle;
        _txtHttpUrl.BackColor = Color.FromArgb(248, 250, 252);
        _txtHttpUrl.Font = new Font("Consolas", 9F);
        _txtHttpUrl.Dock = DockStyle.Fill;
        _txtHttpUrl.Margin = new Padding(0, 2, 10, 2);
        _txtHttpUrl.Text = "(未啟動)";

        var lblWs = new Label
        {
            Text = "WebSocket 位址:",
            AutoSize = true,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            ForeColor = Color.FromArgb(51, 65, 85),
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 6, 4, 0)
        };

        _txtWsUrl.ReadOnly = true;
        _txtWsUrl.BorderStyle = BorderStyle.FixedSingle;
        _txtWsUrl.BackColor = Color.FromArgb(248, 250, 252);
        _txtWsUrl.Font = new Font("Consolas", 9F);
        _txtWsUrl.Dock = DockStyle.Fill;
        _txtWsUrl.Margin = new Padding(0, 2, 10, 2);
        _txtWsUrl.Text = "(未啟動)";

        _btnOpenExternal.Text = "在外部瀏覽器開啟";
        _btnOpenExternal.BackColor = Color.FromArgb(37, 99, 235);
        _btnOpenExternal.ForeColor = Color.White;
        _btnOpenExternal.FlatStyle = FlatStyle.Flat;
        _btnOpenExternal.FlatAppearance.BorderSize = 0;
        _btnOpenExternal.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        _btnOpenExternal.Size = new Size(134, 26);
        _btnOpenExternal.Margin = new Padding(0, 1, 6, 1);
        _btnOpenExternal.Enabled = false;
        _btnOpenExternal.Click += (_, _) => OpenInExternalBrowser();

        _btnRefresh3d.Text = "重新整理 3D";
        _btnRefresh3d.BackColor = Color.FromArgb(15, 118, 110);
        _btnRefresh3d.ForeColor = Color.White;
        _btnRefresh3d.FlatStyle = FlatStyle.Flat;
        _btnRefresh3d.FlatAppearance.BorderSize = 0;
        _btnRefresh3d.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        _btnRefresh3d.Size = new Size(104, 26);
        _btnRefresh3d.Margin = new Padding(0, 1, 0, 1);
        _btnRefresh3d.Enabled = false;
        _btnRefresh3d.Click += (_, _) => Reload3D();

        row1.Controls.Add(lblHttp, 0, 0);
        row1.Controls.Add(_txtHttpUrl, 1, 0);
        row1.Controls.Add(lblWs, 2, 0);
        row1.Controls.Add(_txtWsUrl, 3, 0);
        row1.Controls.Add(_btnOpenExternal, 4, 0);
        row1.Controls.Add(_btnRefresh3d, 5, 0);

        var row2 = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
            Padding = new Padding(0, 4, 0, 0)
        };
        row2.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row2.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        row2.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _lblClientCount.Text = "連線客戶端: 0";
        _lblClientCount.AutoSize = true;
        _lblClientCount.BackColor = Color.FromArgb(226, 232, 240);
        _lblClientCount.ForeColor = Color.FromArgb(51, 65, 85);
        _lblClientCount.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        _lblClientCount.Padding = new Padding(8, 3, 8, 3);
        _lblClientCount.Margin = new Padding(0, 1, 10, 1);

        _lblLatency.Text = "推播延遲: 0 ms ｜ PLC 輪詢: 0 ms";
        _lblLatency.AutoSize = true;
        _lblLatency.BackColor = Color.FromArgb(241, 245, 249);
        _lblLatency.ForeColor = Color.FromArgb(15, 23, 42);
        _lblLatency.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        _lblLatency.Padding = new Padding(8, 3, 8, 3);
        _lblLatency.Margin = new Padding(0, 1, 10, 1);

        _lblWebViewStatus.Text = "WebView2: 等待伺服器啟動...";
        _lblWebViewStatus.Dock = DockStyle.Fill;
        _lblWebViewStatus.Font = new Font("Segoe UI", 9F);
        _lblWebViewStatus.ForeColor = Color.FromArgb(71, 85, 105);
        _lblWebViewStatus.TextAlign = ContentAlignment.MiddleLeft;

        _btnTogglePacketLog.Text = "收合封包紀錄";
        _btnTogglePacketLog.Font = new Font("Segoe UI", 8.5F, FontStyle.Bold);
        _btnTogglePacketLog.Size = new Size(108, 24);
        _btnTogglePacketLog.Margin = new Padding(6, 0, 0, 0);
        _btnTogglePacketLog.Click += (_, _) => TogglePacketLogPanel();

        row2.Controls.Add(_lblClientCount, 0, 0);
        row2.Controls.Add(_lblLatency, 1, 0);
        row2.Controls.Add(_lblWebViewStatus, 2, 0);
        row2.Controls.Add(_btnTogglePacketLog, 3, 0);

        toolbar.Controls.Add(row2);
        toolbar.Controls.Add(row1);

        // 2. 中央 WebView2 3D 場景容器
        _webViewHost.Dock = DockStyle.Fill;
        _webViewHost.BackColor = Color.FromArgb(15, 23, 42);
        _webViewHost.Padding = new Padding(0, 6, 0, 6);

        _webView.Dock = DockStyle.Fill;
        _webView.DefaultBackgroundColor = Color.FromArgb(15, 23, 42);

        _lblFallbackMessage.Dock = DockStyle.Fill;
        _lblFallbackMessage.Visible = false;
        _lblFallbackMessage.BackColor = Color.FromArgb(15, 23, 42);
        _lblFallbackMessage.ForeColor = Color.FromArgb(248, 250, 252);
        _lblFallbackMessage.Font = new Font("Segoe UI", 10.5F);
        _lblFallbackMessage.TextAlign = ContentAlignment.MiddleCenter;
        _lblFallbackMessage.Padding = new Padding(24);

        _webViewHost.Controls.Add(_webView);
        _webViewHost.Controls.Add(_lblFallbackMessage);

        // 3. 下方即時 WebSocket 雙向封包紀錄（可收合）
        _grpPacketLog.Text = "即時 WebSocket 雙向封包紀錄 ([WS TX] / [WS RX])";
        _grpPacketLog.Dock = DockStyle.Bottom;
        _grpPacketLog.Height = 158;
        _grpPacketLog.BackColor = Color.White;
        _grpPacketLog.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        _grpPacketLog.Padding = new Padding(8);

        var logToolbar = new Panel { Dock = DockStyle.Top, Height = 28 };

        _chkShowStateBroadcast.Text = "顯示狀態推播 (plcState)";
        _chkShowStateBroadcast.Checked = true;
        _chkShowStateBroadcast.AutoSize = true;
        _chkShowStateBroadcast.Font = new Font("Segoe UI", 9F);
        _chkShowStateBroadcast.Location = new Point(4, 4);

        _chkAutoScroll.Text = "自動捲動";
        _chkAutoScroll.Checked = true;
        _chkAutoScroll.AutoSize = true;
        _chkAutoScroll.Font = new Font("Segoe UI", 9F);
        _chkAutoScroll.Location = new Point(194, 4);

        _lblPacketCount.Text = "共 0 筆";
        _lblPacketCount.AutoSize = true;
        _lblPacketCount.Font = new Font("Segoe UI", 9F);
        _lblPacketCount.ForeColor = Color.FromArgb(100, 116, 139);
        _lblPacketCount.Location = new Point(288, 5);

        _btnClearPacketLog.Text = "清除封包紀錄";
        _btnClearPacketLog.Font = new Font("Segoe UI", 9F);
        _btnClearPacketLog.Size = new Size(106, 24);
        _btnClearPacketLog.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _btnClearPacketLog.Location = new Point(logToolbar.ClientSize.Width - _btnClearPacketLog.Width - 2, 1);
        _btnClearPacketLog.Click += (_, _) =>
        {
            _txtPacketLog.Clear();
            _packetCount = 0;
            _lblPacketCount.Text = "共 0 筆";
        };

        logToolbar.Controls.AddRange([_chkShowStateBroadcast, _chkAutoScroll, _lblPacketCount, _btnClearPacketLog]);

        _txtPacketLog.BackColor = Color.FromArgb(15, 23, 42);
        _txtPacketLog.ForeColor = Color.FromArgb(191, 219, 254);
        _txtPacketLog.Dock = DockStyle.Fill;
        _txtPacketLog.Font = new Font("Consolas", 9F);
        _txtPacketLog.Multiline = true;
        _txtPacketLog.ReadOnly = true;
        _txtPacketLog.ScrollBars = ScrollBars.Vertical;

        _grpPacketLog.Controls.Add(_txtPacketLog);
        _grpPacketLog.Controls.Add(logToolbar);

        // WinForms docking order: Fill first, then Bottom, then Top (or reverse Z-order)
        Controls.Add(_webViewHost);
        Controls.Add(_grpPacketLog);
        Controls.Add(toolbar);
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
}
