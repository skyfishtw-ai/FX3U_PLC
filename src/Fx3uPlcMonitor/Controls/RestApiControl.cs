using System.ComponentModel;
using System.Text;
using System.Text.Json;
using Fx3uPlcMonitor.Api;

namespace Fx3uPlcMonitor.Controls;

/// <summary>
/// RESTful API 測試與 Ollama 本地 LLM 整合分頁控制項。
/// 支援 GET / POST / PUT / PATCH / DELETE / HEAD，內建 Ollama（預設 <c>http://127.0.0.1:11434</c>）
/// 之 <c>/api/tags</c>、<c>/api/generate</c> 與 <c>/api/chat</c> 快捷範本與回應解析。
/// </summary>
public sealed class RestApiControl : UserControl
{
    private readonly OllamaApiClient _ollamaClient = new(OllamaApiClient.DefaultBaseUrl);
    private CancellationTokenSource? _activeCts;
    private bool _isSending;

    private readonly TextBox _txtBaseUrl = new();
    private readonly ComboBox _cboModel = new();
    private readonly Button _btnPresetTags = new();
    private readonly Button _btnPresetGenerate = new();
    private readonly Button _btnPresetChat = new();
    private readonly Button _btnAttachPlcStatus = new();

    private readonly ComboBox _cboMethod = new();
    private readonly TextBox _txtPath = new();
    private readonly NumericUpDown _nudTimeoutSec = new();
    private readonly Button _btnSend = new();
    private readonly Button _btnCancel = new();

    private readonly TabControl _tabRequest = new();
    private readonly TextBox _txtRequestBody = new();
    private readonly TextBox _txtSystemPrompt = new();
    private readonly TextBox _txtUserPrompt = new();
    private readonly Button _btnApplyAndSendChat = new();
    private readonly TextBox _txtHeaders = new();

    private readonly Label _lblStatusBadge = new();
    private readonly Label _lblResponseMeta = new();
    private readonly Button _btnCopyResponse = new();
    private readonly TabControl _tabResponse = new();
    private readonly TextBox _txtSummary = new();
    private readonly TextBox _txtRawResponse = new();
    private readonly TextBox _txtResponseHeaders = new();

    private readonly TextBox _txtHistory = new();

    public RestApiControl()
    {
        BackColor = Color.FromArgb(241, 245, 249);
        Padding = new Padding(8);

        _ollamaClient.RestClient.RequestCompleted += OnRequestCompleted;

        BuildLayout();
        LoadDefaults();
    }

    /// <summary>
    /// 選擇性委派：由 MainForm 提供目前 FX3U PLC 與第五題狀態摘要，供一鍵帶入 Ollama 對話提問。
    /// </summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<string>? PlcStatusSummaryProvider { get; set; }

    /// <summary>
    /// 將 RESTful API 執行摘要轉發給主視窗紀錄區。
    /// </summary>
    public event Action<string>? LogMessage;

    private void LoadDefaults()
    {
        _txtBaseUrl.Text = OllamaApiClient.DefaultBaseUrl;
        _cboModel.Items.Add(OllamaApiClient.DefaultModel);
        _cboModel.Text = OllamaApiClient.DefaultModel;
        _cboMethod.SelectedItem = "GET";
        _txtPath.Text = OllamaApiClient.TagsEndpoint;
        _txtHeaders.Text = "Accept: application/json";
        _txtSystemPrompt.Text = OllamaApiClient.DefaultSystemPrompt;
        _txtUserPrompt.Text = OllamaApiClient.DefaultUserPrompt;
        _txtRequestBody.Text = OllamaApiClient.CreateDefaultGenerateJson(OllamaApiClient.DefaultModel);
        UpdateBodyEditorState();
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 122F));

        root.Controls.Add(BuildOllamaBar(), 0, 0);
        root.Controls.Add(BuildRequestBar(), 0, 1);
        root.Controls.Add(BuildEditorsPanel(), 0, 2);
        root.Controls.Add(BuildHistoryGroup(), 0, 3);

        Controls.Add(root);
    }

    private Control BuildOllamaBar()
    {
        var panel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 46,
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 0, 0, 6)
        };

        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(8, 7, 8, 5),
            AutoScroll = true
        };

        var lblBase = new Label
        {
            AutoSize = true,
            Text = "Ollama Base URL:",
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            ForeColor = Color.FromArgb(30, 41, 59),
            Margin = new Padding(0, 6, 4, 0)
        };

        _txtBaseUrl.Font = new Font("Consolas", 9.5F);
        _txtBaseUrl.Width = 225;
        _txtBaseUrl.Margin = new Padding(0, 2, 12, 0);

        var lblModel = new Label
        {
            AutoSize = true,
            Text = "模型:",
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            ForeColor = Color.FromArgb(30, 41, 59),
            Margin = new Padding(0, 6, 4, 0)
        };

        _cboModel.Font = new Font("Consolas", 9.5F);
        _cboModel.DropDownStyle = ComboBoxStyle.DropDown;
        _cboModel.Width = 148;
        _cboModel.Margin = new Padding(0, 2, 14, 0);

        ConfigurePresetButton(_btnPresetTags, "GET /api/tags", Color.FromArgb(15, 118, 110), 120);
        _btnPresetTags.Click += async (_, _) =>
        {
            ApplyPreset("GET", OllamaApiClient.TagsEndpoint, string.Empty, 0);
            await ExecuteCurrentRequestAsync();
        };

        ConfigurePresetButton(_btnPresetGenerate, "POST /api/generate", Color.FromArgb(37, 99, 235), 146);
        _btnPresetGenerate.Click += (_, _) =>
        {
            string model = GetSelectedModel();
            ApplyPreset("POST", OllamaApiClient.GenerateEndpoint, OllamaApiClient.CreateDefaultGenerateJson(model), 0);
        };

        ConfigurePresetButton(_btnPresetChat, "POST /api/chat", Color.FromArgb(79, 70, 229), 124);
        _btnPresetChat.Click += (_, _) =>
        {
            string model = GetSelectedModel();
            string json = OllamaApiClient.CreateDefaultChatJson(model, _txtSystemPrompt.Text, _txtUserPrompt.Text);
            ApplyPreset("POST", OllamaApiClient.ChatEndpoint, json, 1);
        };

        ConfigurePresetButton(_btnAttachPlcStatus, "帶入 PLC 狀態", Color.FromArgb(51, 65, 85), 114);
        _btnAttachPlcStatus.Click += (_, _) => AttachPlcStatusToChat();

        flow.Controls.AddRange(
        [
            lblBase, _txtBaseUrl,
            lblModel, _cboModel,
            _btnPresetTags, _btnPresetGenerate, _btnPresetChat, _btnAttachPlcStatus
        ]);

        panel.Controls.Add(flow);
        return panel;
    }

    private Control BuildRequestBar()
    {
        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 46,
            ColumnCount = 6,
            RowCount = 1,
            BackColor = Color.White,
            CellBorderStyle = TableLayoutPanelCellBorderStyle.None,
            Padding = new Padding(8, 7, 8, 7),
            Margin = new Padding(0, 0, 0, 6)
        };
        table.Paint += (_, e) =>
        {
            ControlPaint.DrawBorder(e.Graphics, table.ClientRectangle, Color.FromArgb(203, 213, 225), ButtonBorderStyle.Solid);
        };

        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96F));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 62F));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 66F));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 102F));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 76F));

        _cboMethod.DropDownStyle = ComboBoxStyle.DropDownList;
        _cboMethod.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        _cboMethod.Dock = DockStyle.Fill;
        _cboMethod.Margin = new Padding(0, 2, 8, 2);
        foreach (string method in RestHttpMethods.All)
        {
            _cboMethod.Items.Add(method);
        }
        _cboMethod.SelectedIndexChanged += (_, _) => UpdateBodyEditorState();

        _txtPath.Font = new Font("Consolas", 10F);
        _txtPath.Dock = DockStyle.Fill;
        _txtPath.Margin = new Padding(0, 2, 8, 2);
        _txtPath.PlaceholderText = "/api/tags 或完整 https://... 網址";

        var lblTimeout = new Label
        {
            Text = "逾時(秒):",
            Font = new Font("Segoe UI", 9F),
            ForeColor = Color.FromArgb(71, 85, 105),
            TextAlign = ContentAlignment.MiddleRight,
            Dock = DockStyle.Fill
        };

        _nudTimeoutSec.Minimum = 5;
        _nudTimeoutSec.Maximum = 600;
        _nudTimeoutSec.Value = 120;
        _nudTimeoutSec.Font = new Font("Segoe UI", 9F);
        _nudTimeoutSec.Dock = DockStyle.Fill;
        _nudTimeoutSec.Margin = new Padding(2, 3, 8, 2);

        _btnSend.Text = "發送請求";
        _btnSend.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        _btnSend.BackColor = Color.FromArgb(37, 99, 235);
        _btnSend.ForeColor = Color.White;
        _btnSend.FlatStyle = FlatStyle.Flat;
        _btnSend.FlatAppearance.BorderSize = 0;
        _btnSend.Dock = DockStyle.Fill;
        _btnSend.Margin = new Padding(0, 0, 6, 0);
        _btnSend.Click += async (_, _) => await ExecuteCurrentRequestAsync();

        _btnCancel.Text = "取消";
        _btnCancel.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        _btnCancel.BackColor = Color.FromArgb(148, 163, 184);
        _btnCancel.ForeColor = Color.White;
        _btnCancel.FlatStyle = FlatStyle.Flat;
        _btnCancel.FlatAppearance.BorderSize = 0;
        _btnCancel.Dock = DockStyle.Fill;
        _btnCancel.Enabled = false;
        _btnCancel.Click += (_, _) => _activeCts?.Cancel();

        table.Controls.Add(_cboMethod, 0, 0);
        table.Controls.Add(_txtPath, 1, 0);
        table.Controls.Add(lblTimeout, 2, 0);
        table.Controls.Add(_nudTimeoutSec, 3, 0);
        table.Controls.Add(_btnSend, 4, 0);
        table.Controls.Add(_btnCancel, 5, 0);

        return table;
    }

    private Control BuildEditorsPanel()
    {
        var split = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 6)
        };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46F));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54F));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        split.Controls.Add(BuildRequestGroup(), 0, 0);
        split.Controls.Add(BuildResponseGroup(), 1, 0);
        return split;
    }

    private GroupBox BuildRequestGroup()
    {
        var grp = new GroupBox
        {
            Text = "請求內容 (Request)",
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            BackColor = Color.White,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 6, 0),
            Padding = new Padding(8)
        };

        _tabRequest.Dock = DockStyle.Fill;
        _tabRequest.Font = new Font("Segoe UI", 9F, FontStyle.Regular);

        // Tab 1: JSON Body
        var tabBody = new TabPage("JSON Body") { Padding = new Padding(4), BackColor = Color.White };
        var bodyToolbar = new Panel { Dock = DockStyle.Top, Height = 30 };

        var btnFormatJson = new Button
        {
            Text = "格式化 JSON",
            Size = new Size(92, 24),
            Location = new Point(0, 2),
            Font = new Font("Segoe UI", 8.5F),
            UseVisualStyleBackColor = true
        };
        btnFormatJson.Click += (_, _) => _txtRequestBody.Text = RestApiJsonOptions.TryFormatJson(_txtRequestBody.Text);

        var btnClearBody = new Button
        {
            Text = "清空",
            Size = new Size(56, 24),
            Location = new Point(98, 2),
            Font = new Font("Segoe UI", 8.5F),
            UseVisualStyleBackColor = true
        };
        btnClearBody.Click += (_, _) => _txtRequestBody.Clear();

        bodyToolbar.Controls.Add(btnFormatJson);
        bodyToolbar.Controls.Add(btnClearBody);

        _txtRequestBody.Dock = DockStyle.Fill;
        _txtRequestBody.Multiline = true;
        _txtRequestBody.ScrollBars = ScrollBars.Both;
        _txtRequestBody.WordWrap = false;
        _txtRequestBody.AcceptsReturn = true;
        _txtRequestBody.AcceptsTab = true;
        _txtRequestBody.Font = new Font("Consolas", 9.5F);
        _txtRequestBody.BackColor = Color.FromArgb(248, 250, 252);
        _txtRequestBody.ForeColor = Color.FromArgb(15, 23, 42);

        tabBody.Controls.Add(_txtRequestBody);
        tabBody.Controls.Add(bodyToolbar);

        // Tab 2: Ollama Chat 快捷
        var tabChat = new TabPage("Ollama Chat 快捷") { Padding = new Padding(6), BackColor = Color.White };
        var chatLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5
        };
        chatLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        chatLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 36F));
        chatLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        chatLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 64F));
        chatLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var lblSys = new Label
        {
            Text = "System Message (角色設定):",
            AutoSize = true,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            ForeColor = Color.FromArgb(51, 65, 85),
            Margin = new Padding(0, 0, 0, 3)
        };

        _txtSystemPrompt.Dock = DockStyle.Fill;
        _txtSystemPrompt.Multiline = true;
        _txtSystemPrompt.ScrollBars = ScrollBars.Vertical;
        _txtSystemPrompt.Font = new Font("Segoe UI", 9.5F);

        var lblUser = new Label
        {
            Text = "User Message (提問內容):",
            AutoSize = true,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            ForeColor = Color.FromArgb(51, 65, 85),
            Margin = new Padding(0, 6, 0, 3)
        };

        _txtUserPrompt.Dock = DockStyle.Fill;
        _txtUserPrompt.Multiline = true;
        _txtUserPrompt.ScrollBars = ScrollBars.Vertical;
        _txtUserPrompt.Font = new Font("Segoe UI", 9.5F);

        var chatBtnBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            Margin = new Padding(0, 6, 0, 0)
        };

        _btnApplyAndSendChat.Text = "套用並發送 /api/chat";
        _btnApplyAndSendChat.Size = new Size(162, 28);
        _btnApplyAndSendChat.BackColor = Color.FromArgb(79, 70, 229);
        _btnApplyAndSendChat.ForeColor = Color.White;
        _btnApplyAndSendChat.FlatStyle = FlatStyle.Flat;
        _btnApplyAndSendChat.FlatAppearance.BorderSize = 0;
        _btnApplyAndSendChat.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        _btnApplyAndSendChat.Click += async (_, _) =>
        {
            string json = OllamaApiClient.CreateDefaultChatJson(GetSelectedModel(), _txtSystemPrompt.Text, _txtUserPrompt.Text);
            ApplyPreset("POST", OllamaApiClient.ChatEndpoint, json, 1);
            await ExecuteCurrentRequestAsync();
        };

        var btnSyncChatJson = new Button
        {
            Text = "僅更新 JSON Body",
            Size = new Size(126, 28),
            Font = new Font("Segoe UI", 8.5F),
            UseVisualStyleBackColor = true
        };
        btnSyncChatJson.Click += (_, _) =>
        {
            string json = OllamaApiClient.CreateDefaultChatJson(GetSelectedModel(), _txtSystemPrompt.Text, _txtUserPrompt.Text);
            ApplyPreset("POST", OllamaApiClient.ChatEndpoint, json, 0);
        };

        chatBtnBar.Controls.Add(_btnApplyAndSendChat);
        chatBtnBar.Controls.Add(btnSyncChatJson);

        chatLayout.Controls.Add(lblSys, 0, 0);
        chatLayout.Controls.Add(_txtSystemPrompt, 0, 1);
        chatLayout.Controls.Add(lblUser, 0, 2);
        chatLayout.Controls.Add(_txtUserPrompt, 0, 3);
        chatLayout.Controls.Add(chatBtnBar, 0, 4);
        tabChat.Controls.Add(chatLayout);

        // Tab 3: Headers
        var tabHeaders = new TabPage("Headers") { Padding = new Padding(4), BackColor = Color.White };
        var lblHeaderHint = new Label
        {
            Text = "每行一組標頭，格式：Header-Name: Value（# 開頭為註解）",
            Dock = DockStyle.Top,
            Height = 22,
            ForeColor = Color.FromArgb(100, 116, 139),
            Font = new Font("Segoe UI", 8.5F)
        };

        _txtHeaders.Dock = DockStyle.Fill;
        _txtHeaders.Multiline = true;
        _txtHeaders.ScrollBars = ScrollBars.Vertical;
        _txtHeaders.Font = new Font("Consolas", 9.5F);
        _txtHeaders.BackColor = Color.FromArgb(248, 250, 252);

        tabHeaders.Controls.Add(_txtHeaders);
        tabHeaders.Controls.Add(lblHeaderHint);

        _tabRequest.Controls.Add(tabBody);
        _tabRequest.Controls.Add(tabChat);
        _tabRequest.Controls.Add(tabHeaders);

        grp.Controls.Add(_tabRequest);
        return grp;
    }

    private GroupBox BuildResponseGroup()
    {
        var grp = new GroupBox
        {
            Text = "回應內容 (Response)",
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            BackColor = Color.White,
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Padding = new Padding(8)
        };

        var statusBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 32,
            Padding = new Padding(0, 2, 0, 4)
        };

        _lblStatusBadge.Text = "● 等待請求";
        _lblStatusBadge.BackColor = Color.FromArgb(226, 232, 240);
        _lblStatusBadge.ForeColor = Color.FromArgb(51, 65, 85);
        _lblStatusBadge.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        _lblStatusBadge.TextAlign = ContentAlignment.MiddleCenter;
        _lblStatusBadge.Size = new Size(136, 24);
        _lblStatusBadge.Location = new Point(0, 2);

        _lblResponseMeta.Text = "耗時: - ms ｜ 大小: 0 chars";
        _lblResponseMeta.Font = new Font("Segoe UI", 9F);
        _lblResponseMeta.ForeColor = Color.FromArgb(71, 85, 105);
        _lblResponseMeta.AutoSize = true;
        _lblResponseMeta.Location = new Point(146, 6);

        _btnCopyResponse.Text = "複製回應";
        _btnCopyResponse.Font = new Font("Segoe UI", 8.5F);
        _btnCopyResponse.Size = new Size(76, 24);
        _btnCopyResponse.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _btnCopyResponse.Location = new Point(statusBar.Width - 76, 2);
        _btnCopyResponse.UseVisualStyleBackColor = true;
        _btnCopyResponse.Click += (_, _) =>
        {
            string text = _tabResponse.SelectedIndex == 0 ? _txtSummary.Text : _txtRawResponse.Text;
            if (!string.IsNullOrEmpty(text))
            {
                Clipboard.SetText(text);
            }
        };

        statusBar.Controls.Add(_lblStatusBadge);
        statusBar.Controls.Add(_lblResponseMeta);
        statusBar.Controls.Add(_btnCopyResponse);

        _tabResponse.Dock = DockStyle.Fill;
        _tabResponse.Font = new Font("Segoe UI", 9F, FontStyle.Regular);

        // Tab 1: Readable Summary / Model Output
        var tabSummary = new TabPage("摘要 / 模型輸出") { Padding = new Padding(4), BackColor = Color.White };
        _txtSummary.Dock = DockStyle.Fill;
        _txtSummary.Multiline = true;
        _txtSummary.ReadOnly = true;
        _txtSummary.ScrollBars = ScrollBars.Vertical;
        _txtSummary.Font = new Font("Segoe UI", 10F);
        _txtSummary.BackColor = Color.FromArgb(248, 250, 252);
        _txtSummary.ForeColor = Color.FromArgb(15, 23, 42);
        tabSummary.Controls.Add(_txtSummary);

        // Tab 2: Raw / Formatted JSON
        var tabRaw = new TabPage("JSON / Raw 回應") { Padding = new Padding(4), BackColor = Color.White };
        _txtRawResponse.Dock = DockStyle.Fill;
        _txtRawResponse.Multiline = true;
        _txtRawResponse.ReadOnly = true;
        _txtRawResponse.ScrollBars = ScrollBars.Both;
        _txtRawResponse.WordWrap = false;
        _txtRawResponse.Font = new Font("Consolas", 9.5F);
        _txtRawResponse.BackColor = Color.FromArgb(15, 23, 42);
        _txtRawResponse.ForeColor = Color.FromArgb(226, 232, 240);
        tabRaw.Controls.Add(_txtRawResponse);

        // Tab 3: Response Headers
        var tabRespHeaders = new TabPage("Response Headers") { Padding = new Padding(4), BackColor = Color.White };
        _txtResponseHeaders.Dock = DockStyle.Fill;
        _txtResponseHeaders.Multiline = true;
        _txtResponseHeaders.ReadOnly = true;
        _txtResponseHeaders.ScrollBars = ScrollBars.Vertical;
        _txtResponseHeaders.Font = new Font("Consolas", 9.5F);
        _txtResponseHeaders.BackColor = Color.FromArgb(248, 250, 252);
        tabRespHeaders.Controls.Add(_txtResponseHeaders);

        _tabResponse.Controls.Add(tabSummary);
        _tabResponse.Controls.Add(tabRaw);
        _tabResponse.Controls.Add(tabRespHeaders);

        grp.Controls.Add(_tabResponse);
        grp.Controls.Add(statusBar);
        return grp;
    }

    private GroupBox BuildHistoryGroup()
    {
        var grp = new GroupBox
        {
            Text = "RESTful API 請求紀錄",
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            BackColor = Color.White,
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Padding = new Padding(6)
        };

        var toolbar = new Panel { Dock = DockStyle.Top, Height = 24 };
        var btnClear = new Button
        {
            Text = "清除紀錄",
            Size = new Size(76, 22),
            Dock = DockStyle.Right,
            Font = new Font("Segoe UI", 8.5F),
            UseVisualStyleBackColor = true
        };
        btnClear.Click += (_, _) =>
        {
            _ollamaClient.RestClient.ClearHistory();
            _txtHistory.Clear();
        };
        toolbar.Controls.Add(btnClear);

        _txtHistory.Dock = DockStyle.Fill;
        _txtHistory.Multiline = true;
        _txtHistory.ReadOnly = true;
        _txtHistory.ScrollBars = ScrollBars.Vertical;
        _txtHistory.Font = new Font("Consolas", 9F);
        _txtHistory.BackColor = Color.FromArgb(15, 23, 42);
        _txtHistory.ForeColor = Color.FromArgb(203, 213, 225);

        grp.Controls.Add(_txtHistory);
        grp.Controls.Add(toolbar);
        return grp;
    }

    private static void ConfigurePresetButton(Button btn, string text, Color backColor, int width)
    {
        btn.Text = text;
        btn.BackColor = backColor;
        btn.ForeColor = Color.White;
        btn.FlatStyle = FlatStyle.Flat;
        btn.FlatAppearance.BorderSize = 0;
        btn.Font = new Font("Segoe UI", 8.5F, FontStyle.Bold);
        btn.Size = new Size(width, 28);
        btn.Margin = new Padding(0, 1, 6, 0);
    }

    private string GetSelectedModel()
    {
        string model = _cboModel.Text?.Trim() ?? string.Empty;
        return string.IsNullOrEmpty(model) ? OllamaApiClient.DefaultModel : model;
    }

    private void ApplyPreset(string method, string path, string body, int requestTabIndex)
    {
        _cboMethod.SelectedItem = method;
        _txtPath.Text = path;
        if (RestHttpMethods.AllowsRequestBody(method))
        {
            _txtRequestBody.Text = body;
        }

        _tabRequest.SelectedIndex = Math.Clamp(requestTabIndex, 0, _tabRequest.TabCount - 1);
        UpdateBodyEditorState();
    }

    private void AttachPlcStatusToChat()
    {
        string summary = PlcStatusSummaryProvider?.Invoke()
            ?? "（目前未取得 PLC 狀態摘要）";

        _txtUserPrompt.Text = $"請根據以下 FX3U PLC 機台目前狀態，用 3 點繁體中文簡要說明運作情形與建議：\r\n{summary}";
        string json = OllamaApiClient.CreateDefaultChatJson(GetSelectedModel(), _txtSystemPrompt.Text, _txtUserPrompt.Text);
        ApplyPreset("POST", OllamaApiClient.ChatEndpoint, json, 1);
    }

    private void UpdateBodyEditorState()
    {
        string method = _cboMethod.SelectedItem?.ToString() ?? "GET";
        bool allowsBody = RestHttpMethods.AllowsRequestBody(method);
        _txtRequestBody.Enabled = allowsBody;
    }

    private async Task ExecuteCurrentRequestAsync()
    {
        if (_isSending || IsDisposed || Disposing)
        {
            return;
        }

        _ollamaClient.BaseUrl = _txtBaseUrl.Text;

        string method = _cboMethod.SelectedItem?.ToString() ?? "GET";
        string path = _txtPath.Text;
        string? body = RestHttpMethods.AllowsRequestBody(method) ? _txtRequestBody.Text : null;
        Dictionary<string, string> headers = RestApiClient.ParseHeadersText(_txtHeaders.Text);
        int timeoutSec = (int)_nudTimeoutSec.Value;

        SetSendingState(true, $"{method} {path}");

        _activeCts?.Dispose();
        _activeCts = new CancellationTokenSource();
        CancellationToken ct = _activeCts.Token;

        try
        {
            RestApiResponse response = await _ollamaClient.RestClient
                .SendAsync(new RestApiRequest
                {
                    Method = method,
                    Url = path,
                    Headers = headers,
                    Body = body,
                    ContentType = "application/json",
                    TimeoutSeconds = timeoutSec
                }, ct)
                .ConfigureAwait(true);

            ApplyResponseToUi(response);
        }
        finally
        {
            SetSendingState(false, null);
        }
    }

    private void SetSendingState(bool sending, string? label)
    {
        _isSending = sending;
        InvokeOnUiThread(() =>
        {
            _btnSend.Enabled = !sending;
            _btnApplyAndSendChat.Enabled = !sending;
            _btnPresetTags.Enabled = !sending;
            _btnCancel.Enabled = sending;
            _btnCancel.BackColor = sending ? Color.FromArgb(220, 38, 38) : Color.FromArgb(148, 163, 184);

            if (sending)
            {
                _lblStatusBadge.Text = "● 請求中...";
                _lblStatusBadge.BackColor = Color.FromArgb(254, 243, 199);
                _lblStatusBadge.ForeColor = Color.FromArgb(146, 64, 14);
                _lblResponseMeta.Text = $"正在發送 {label} ...";
            }
        });
    }

    private void ApplyResponseToUi(RestApiResponse response)
    {
        InvokeOnUiThread(() =>
        {
            if (response.IsSuccess)
            {
                _lblStatusBadge.Text = $"● {response.StatusCode} {response.ReasonPhrase}";
                _lblStatusBadge.BackColor = Color.FromArgb(220, 252, 231);
                _lblStatusBadge.ForeColor = Color.FromArgb(21, 128, 61);
            }
            else if (response.WasCancelled)
            {
                _lblStatusBadge.Text = "● 已取消";
                _lblStatusBadge.BackColor = Color.FromArgb(226, 232, 240);
                _lblStatusBadge.ForeColor = Color.FromArgb(71, 85, 105);
            }
            else
            {
                string code = response.StatusCode > 0 ? $"{response.StatusCode} " : string.Empty;
                _lblStatusBadge.Text = $"● {code}{response.ReasonPhrase}";
                _lblStatusBadge.BackColor = Color.FromArgb(254, 226, 226);
                _lblStatusBadge.ForeColor = Color.FromArgb(185, 28, 28);
            }

            _lblResponseMeta.Text = $"耗時: {response.ElapsedMs:0.#} ms ｜ 大小: {response.ResponseBody.Length} chars";

            _txtSummary.Text = OllamaApiClient.BuildReadableSummary(response);
            _txtRawResponse.Text = string.IsNullOrEmpty(response.FormattedBody)
                ? (response.ErrorMessage ?? string.Empty)
                : response.FormattedBody;

            var sbHeaders = new StringBuilder();
            foreach (KeyValuePair<string, string> kvp in response.Headers)
            {
                sbHeaders.AppendLine($"{kvp.Key}: {kvp.Value}");
            }
            _txtResponseHeaders.Text = sbHeaders.ToString();

            TryPopulateModelDropdown(response);
        });
    }

    private void TryPopulateModelDropdown(RestApiResponse response)
    {
        if (!response.IsSuccess || string.IsNullOrWhiteSpace(response.ResponseBody))
        {
            return;
        }

        if (!response.RequestUrl.EndsWith(OllamaApiClient.TagsEndpoint, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            OllamaTagsResponse? tags = JsonSerializer.Deserialize<OllamaTagsResponse>(
                response.ResponseBody,
                RestApiJsonOptions.Default);
            if (tags?.Models is null || tags.Models.Count == 0)
            {
                return;
            }

            string currentModel = _cboModel.Text;
            _cboModel.Items.Clear();
            foreach (OllamaModelInfo m in tags.Models)
            {
                if (!string.IsNullOrWhiteSpace(m.Name))
                {
                    _cboModel.Items.Add(m.Name);
                }
            }

            if (!string.IsNullOrWhiteSpace(currentModel) && _cboModel.Items.Contains(currentModel))
            {
                _cboModel.Text = currentModel;
            }
            else if (_cboModel.Items.Count > 0)
            {
                _cboModel.SelectedIndex = 0;
            }
        }
        catch (JsonException)
        {
            // 忽略非標準 /api/tags 回應格式
        }
    }

    private void OnRequestCompleted(RestApiLogEntry entry)
    {
        string line = entry.FormatLine();
        LogMessage?.Invoke($"{entry.Method} {entry.Url} -> {(entry.StatusCode > 0 ? entry.StatusCode.ToString() : "ERR")} ({entry.ElapsedMs:0.#} ms)");

        InvokeOnUiThread(() =>
        {
            if (_txtHistory.TextLength > 20000)
            {
                _txtHistory.Clear();
            }

            _txtHistory.AppendText($"{line}{Environment.NewLine}");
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

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _ollamaClient.RestClient.RequestCompleted -= OnRequestCompleted;
            _activeCts?.Cancel();
            _activeCts?.Dispose();
            _activeCts = null;
            _ollamaClient.Dispose();
        }

        base.Dispose(disposing);
    }
}
