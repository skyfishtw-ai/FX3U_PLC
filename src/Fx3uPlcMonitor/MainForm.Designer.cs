#nullable enable
using Fx3uPlcMonitor.Controls;

namespace Fx3uPlcMonitor;

partial class MainForm
{
    private System.ComponentModel.IContainer? components = null;

    private Panel pnlHeader = null!;
    private Label lblPort = null!;
    private ComboBox cboPorts = null!;
    private Button btnRefreshPorts = null!;
    private Label lblSerialSpec = null!;
    private CheckBox chkSimulation = null!;
    private Button btnConnect = null!;
    private Label lblPollInterval = null!;
    private ComboBox cboPollInterval = null!;
    private Button btnReadOnce = null!;
    private Button btnSequenceFlow = null!;
    private Button btnEpsonServer = null!;
    private Button btnGlobalEms = null!;
    private Label lblConnectionStatus = null!;

    private TabControl tabMain = null!;
    private TabPage tabBasicIo = null!;
    private TabPage tabStation5 = null!;
    private Station5Control station5Control = null!;
    private TabPage tabSequenceFlow = null!;
    private SequenceFlowControl sequenceFlowControl = null!;
    private TabPage tabTwin3d = null!;
    private TwinWebViewControl twinWebViewControl = null!;
    private TabPage tabRestApi = null!;
    private RestApiControl restApiControl = null!;

    private GroupBox grpInputsX = null!;
    private TableLayoutPanel tblInputsX = null!;
    private GroupBox grpOutputsY = null!;
    private TableLayoutPanel tblOutputsY = null!;

    private GroupBox grpLog = null!;
    private Panel pnlLogToolbar = null!;
    private CheckBox chkLogPolling = null!;
    private Button btnClearLog = null!;
    private TextBox txtLog = null!;

    private System.Windows.Forms.Timer pollTimer = null!;

    protected override void Dispose(bool disposing)
    {
        if (disposing && (components != null))
        {
            components.Dispose();
        }
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        pnlHeader = new Panel();
        lblPort = new Label();
        cboPorts = new ComboBox();
        btnRefreshPorts = new Button();
        lblSerialSpec = new Label();
        chkSimulation = new CheckBox();
        btnConnect = new Button();
        lblPollInterval = new Label();
        cboPollInterval = new ComboBox();
        btnReadOnce = new Button();
        btnSequenceFlow = new Button();
        btnEpsonServer = new Button();
        btnGlobalEms = new Button();
        lblConnectionStatus = new Label();

        tabMain = new TabControl();
        tabBasicIo = new TabPage();
        tabStation5 = new TabPage();
        station5Control = new Station5Control();
        tabSequenceFlow = new TabPage();
        sequenceFlowControl = new SequenceFlowControl();
        tabTwin3d = new TabPage();
        twinWebViewControl = new TwinWebViewControl();
        tabRestApi = new TabPage();
        restApiControl = new RestApiControl();

        grpInputsX = new GroupBox();
        tblInputsX = new TableLayoutPanel();
        grpOutputsY = new GroupBox();
        tblOutputsY = new TableLayoutPanel();

        grpLog = new GroupBox();
        pnlLogToolbar = new Panel();
        chkLogPolling = new CheckBox();
        btnClearLog = new Button();
        txtLog = new TextBox();
        pollTimer = new System.Windows.Forms.Timer(components);

        pnlHeader.SuspendLayout();
        tabMain.SuspendLayout();
        tabBasicIo.SuspendLayout();
        tabStation5.SuspendLayout();
        tabSequenceFlow.SuspendLayout();
        tabTwin3d.SuspendLayout();
        tabRestApi.SuspendLayout();
        grpInputsX.SuspendLayout();
        grpOutputsY.SuspendLayout();
        grpLog.SuspendLayout();
        pnlLogToolbar.SuspendLayout();
        SuspendLayout();

        // MainForm
        AutoScaleDimensions = new SizeF(7F, 15F);
        AutoScaleMode = AutoScaleMode.Font;
        BackColor = Color.FromArgb(241, 245, 249);
        ClientSize = new Size(1360, 860);
        MinimumSize = new Size(1120, 780);
        Name = "MainForm";
        StartPosition = FormStartPosition.CenterScreen;
        Text = "機丙機台監控 - 三菱 PLC FX3U (Serial Port)";

        // pnlHeader
        pnlHeader.BackColor = Color.White;
        pnlHeader.BorderStyle = BorderStyle.FixedSingle;
        pnlHeader.Dock = DockStyle.Top;
        pnlHeader.Height = 62;
        pnlHeader.Padding = new Padding(10, 8, 10, 8);
        pnlHeader.Controls.Add(lblPort);
        pnlHeader.Controls.Add(cboPorts);
        pnlHeader.Controls.Add(btnRefreshPorts);
        pnlHeader.Controls.Add(lblSerialSpec);
        pnlHeader.Controls.Add(chkSimulation);
        pnlHeader.Controls.Add(btnConnect);
        pnlHeader.Controls.Add(lblPollInterval);
        pnlHeader.Controls.Add(cboPollInterval);
        pnlHeader.Controls.Add(btnReadOnce);
        pnlHeader.Controls.Add(btnSequenceFlow);
        pnlHeader.Controls.Add(btnEpsonServer);
        pnlHeader.Controls.Add(btnGlobalEms);
        pnlHeader.Controls.Add(lblConnectionStatus);

        lblPort.AutoSize = true;
        lblPort.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        lblPort.Location = new Point(12, 20);
        lblPort.Text = "序列埠:";

        cboPorts.DropDownStyle = ComboBoxStyle.DropDownList;
        cboPorts.Font = new Font("Segoe UI", 9.5F);
        cboPorts.Location = new Point(70, 17);
        cboPorts.Size = new Size(88, 24);

        btnRefreshPorts.Font = new Font("Segoe UI", 9F);
        btnRefreshPorts.Location = new Point(164, 16);
        btnRefreshPorts.Size = new Size(74, 27);
        btnRefreshPorts.Text = "重新掃描";
        btnRefreshPorts.UseVisualStyleBackColor = true;
        btnRefreshPorts.Click += BtnRefreshPorts_Click;

        lblSerialSpec.AutoSize = true;
        lblSerialSpec.ForeColor = Color.FromArgb(71, 85, 105);
        lblSerialSpec.Location = new Point(246, 21);
        lblSerialSpec.Text = "9600, 7, Even, 1";

        chkSimulation.AutoSize = true;
        chkSimulation.Location = new Point(362, 20);
        chkSimulation.Text = "離線模擬";
        chkSimulation.UseVisualStyleBackColor = true;
        chkSimulation.CheckedChanged += ChkSimulation_CheckedChanged;

        btnConnect.BackColor = Color.FromArgb(37, 99, 235);
        btnConnect.FlatStyle = FlatStyle.Flat;
        btnConnect.FlatAppearance.BorderSize = 0;
        btnConnect.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        btnConnect.ForeColor = Color.White;
        btnConnect.Location = new Point(444, 15);
        btnConnect.Size = new Size(90, 30);
        btnConnect.Text = "連線 PLC";
        btnConnect.Click += BtnConnect_Click;

        lblPollInterval.AutoSize = true;
        lblPollInterval.Location = new Point(544, 21);
        lblPollInterval.Text = "輪詢:";

        cboPollInterval.DropDownStyle = ComboBoxStyle.DropDownList;
        cboPollInterval.Location = new Point(584, 17);
        cboPollInterval.Size = new Size(82, 24);
        cboPollInterval.Items.AddRange(["50 ms", "100 ms", "200 ms", "300 ms", "500 ms", "1000 ms", "停止自動"]);
        cboPollInterval.SelectedIndex = 0; // 50 ms
        cboPollInterval.SelectedIndexChanged += CboPollInterval_SelectedIndexChanged;

        btnReadOnce.Enabled = false;
        btnReadOnce.Location = new Point(672, 16);
        btnReadOnce.Size = new Size(80, 27);
        btnReadOnce.Text = "立即讀取";
        btnReadOnce.UseVisualStyleBackColor = true;
        btnReadOnce.Click += BtnReadOnce_Click;

        btnSequenceFlow.BackColor = Color.FromArgb(15, 118, 110);
        btnSequenceFlow.FlatStyle = FlatStyle.Flat;
        btnSequenceFlow.FlatAppearance.BorderSize = 0;
        btnSequenceFlow.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        btnSequenceFlow.ForeColor = Color.White;
        btnSequenceFlow.Location = new Point(760, 15);
        btnSequenceFlow.Size = new Size(126, 30);
        btnSequenceFlow.Text = "動作流程 / Log";
        btnSequenceFlow.Click += BtnSequenceFlow_Click;

        btnEpsonServer.BackColor = Color.FromArgb(51, 65, 85);
        btnEpsonServer.FlatStyle = FlatStyle.Flat;
        btnEpsonServer.FlatAppearance.BorderSize = 0;
        btnEpsonServer.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        btnEpsonServer.ForeColor = Color.White;
        btnEpsonServer.Location = new Point(892, 15);
        btnEpsonServer.Size = new Size(138, 30);
        btnEpsonServer.Text = "開啟 Epson Server";
        btnEpsonServer.Click += BtnEpsonServer_Click;

        btnGlobalEms.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnGlobalEms.BackColor = Color.FromArgb(220, 38, 38);
        btnGlobalEms.FlatStyle = FlatStyle.Flat;
        btnGlobalEms.FlatAppearance.BorderSize = 0;
        btnGlobalEms.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        btnGlobalEms.ForeColor = Color.White;
        btnGlobalEms.Location = new Point(1044, 15);
        btnGlobalEms.Size = new Size(116, 30);
        btnGlobalEms.Text = "急停 (EMS)";
        btnGlobalEms.Enabled = false;
        btnGlobalEms.Click += BtnGlobalEms_Click;

        lblConnectionStatus.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        lblConnectionStatus.BackColor = Color.FromArgb(226, 232, 240);
        lblConnectionStatus.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        lblConnectionStatus.ForeColor = Color.FromArgb(51, 65, 85);
        lblConnectionStatus.Location = new Point(1168, 16);
        lblConnectionStatus.Size = new Size(176, 28);
        lblConnectionStatus.Text = "● 未連線";
        lblConnectionStatus.TextAlign = ContentAlignment.MiddleCenter;

        // grpLog (Dock Bottom)
        grpLog.BackColor = Color.White;
        grpLog.Dock = DockStyle.Bottom;
        grpLog.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        grpLog.Height = 165;
        grpLog.Padding = new Padding(8);
        grpLog.Text = "通訊封包與系統事件紀錄 (TX / RX Hex)";

        pnlLogToolbar.Dock = DockStyle.Top;
        pnlLogToolbar.Height = 28;
        pnlLogToolbar.Controls.Add(chkLogPolling);
        pnlLogToolbar.Controls.Add(btnClearLog);

        chkLogPolling.AutoSize = true;
        chkLogPolling.Font = new Font("Segoe UI", 9F);
        chkLogPolling.Location = new Point(4, 4);
        chkLogPolling.Text = "顯示自動輪詢封包";
        chkLogPolling.UseVisualStyleBackColor = true;
        chkLogPolling.CheckedChanged += ChkLogPolling_CheckedChanged;

        btnClearLog.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnClearLog.Font = new Font("Segoe UI", 9F);
        btnClearLog.Location = new Point(1056, 1);
        btnClearLog.Size = new Size(80, 24);
        btnClearLog.Text = "清除紀錄";
        btnClearLog.UseVisualStyleBackColor = true;
        btnClearLog.Click += BtnClearLog_Click;

        txtLog.BackColor = Color.FromArgb(15, 23, 42);
        txtLog.Dock = DockStyle.Fill;
        txtLog.Font = new Font("Consolas", 9.5F);
        txtLog.ForeColor = Color.FromArgb(226, 232, 240);
        txtLog.Multiline = true;
        txtLog.ReadOnly = true;
        txtLog.ScrollBars = ScrollBars.Vertical;

        grpLog.Controls.Add(txtLog);
        grpLog.Controls.Add(pnlLogToolbar);

        // tabMain (Dock Fill)
        tabMain.Dock = DockStyle.Fill;
        tabMain.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        tabMain.Padding = new Point(12, 6);
        tabMain.Controls.Add(tabBasicIo);
        tabMain.Controls.Add(tabStation5);
        tabMain.Controls.Add(tabSequenceFlow);
        tabMain.Controls.Add(tabTwin3d);
        tabMain.Controls.Add(tabRestApi);
        tabMain.SelectedIndexChanged += TabMain_SelectedIndexChanged;

        // tabBasicIo
        tabBasicIo.BackColor = Color.FromArgb(241, 245, 249);
        tabBasicIo.Padding = new Padding(8);
        tabBasicIo.Text = "基本 I/O 監控 (X0~X17 / Y0~Y17)";

        var basicLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2
        };
        basicLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 39F));
        basicLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 61F));
        basicLayout.Controls.Add(grpInputsX, 0, 0);
        basicLayout.Controls.Add(grpOutputsY, 0, 1);
        tabBasicIo.Controls.Add(basicLayout);

        // grpInputsX
        grpInputsX.BackColor = Color.White;
        grpInputsX.Dock = DockStyle.Fill;
        grpInputsX.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        grpInputsX.Margin = new Padding(0, 0, 0, 8);
        grpInputsX.Padding = new Padding(10);
        grpInputsX.Text = "輸入接點狀態讀取 (X0 ~ X7 / X10 ~ X17) — ON 亮綠燈 / OFF 熄滅";

        tblInputsX.Dock = DockStyle.Fill;
        tblInputsX.ColumnCount = 8;
        tblInputsX.RowCount = 2;
        for (int c = 0; c < 8; c++) tblInputsX.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 12.5F));
        tblInputsX.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
        tblInputsX.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
        grpInputsX.Controls.Add(tblInputsX);

        // grpOutputsY
        grpOutputsY.BackColor = Color.White;
        grpOutputsY.Dock = DockStyle.Fill;
        grpOutputsY.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        grpOutputsY.Padding = new Padding(10);
        grpOutputsY.Text = "輸出接點狀態與強制控制 (Y0 ~ Y7 / Y10 ~ Y17) — 依目前讀取狀態反相切換 ON/OFF";

        tblOutputsY.Dock = DockStyle.Fill;
        tblOutputsY.ColumnCount = 8;
        tblOutputsY.RowCount = 2;
        for (int c = 0; c < 8; c++) tblOutputsY.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 12.5F));
        tblOutputsY.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
        tblOutputsY.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
        grpOutputsY.Controls.Add(tblOutputsY);

        // tabStation5
        tabStation5.BackColor = Color.FromArgb(241, 245, 249);
        tabStation5.Text = "機丙第五題（顏色辨別與姿勢調整）";
        station5Control.Dock = DockStyle.Fill;
        tabStation5.Controls.Add(station5Control);

        // tabSequenceFlow
        tabSequenceFlow.BackColor = Color.FromArgb(241, 245, 249);
        tabSequenceFlow.Text = "動作流程與動作 Log";
        sequenceFlowControl.Dock = DockStyle.Fill;
        sequenceFlowControl.ShowOpenWindowButton = true;
        tabSequenceFlow.Controls.Add(sequenceFlowControl);

        // tabTwin3d
        tabTwin3d.BackColor = Color.FromArgb(241, 245, 249);
        tabTwin3d.Text = "3D 數位孿生（虛實同動）";
        twinWebViewControl.Dock = DockStyle.Fill;
        tabTwin3d.Controls.Add(twinWebViewControl);

        // tabRestApi
        tabRestApi.BackColor = Color.FromArgb(241, 245, 249);
        tabRestApi.Text = "RESTful API (Ollama)";
        restApiControl.Dock = DockStyle.Fill;
        tabRestApi.Controls.Add(restApiControl);

        // pollTimer
        pollTimer.Interval = 50;
        pollTimer.Tick += PollTimer_Tick;

        Controls.Add(tabMain);
        Controls.Add(grpLog);
        Controls.Add(pnlHeader);

        pnlHeader.ResumeLayout(false);
        pnlHeader.PerformLayout();
        tabMain.ResumeLayout(false);
        tabBasicIo.ResumeLayout(false);
        tabStation5.ResumeLayout(false);
        tabSequenceFlow.ResumeLayout(false);
        tabTwin3d.ResumeLayout(false);
        tabRestApi.ResumeLayout(false);
        grpInputsX.ResumeLayout(false);
        grpOutputsY.ResumeLayout(false);
        grpLog.ResumeLayout(false);
        grpLog.PerformLayout();
        pnlLogToolbar.ResumeLayout(false);
        pnlLogToolbar.PerformLayout();
        ResumeLayout(false);
    }
}
