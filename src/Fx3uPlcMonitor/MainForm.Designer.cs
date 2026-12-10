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
    private Label lblConnectionStatus = null!;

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
        lblConnectionStatus = new Label();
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
        grpInputsX.SuspendLayout();
        grpOutputsY.SuspendLayout();
        grpLog.SuspendLayout();
        pnlLogToolbar.SuspendLayout();
        SuspendLayout();

        // MainForm
        AutoScaleDimensions = new SizeF(7F, 15F);
        AutoScaleMode = AutoScaleMode.Font;
        BackColor = Color.FromArgb(241, 245, 249);
        ClientSize = new Size(1040, 740);
        MinimumSize = new Size(980, 700);
        Name = "MainForm";
        StartPosition = FormStartPosition.CenterScreen;
        Text = "機丙機台監控 - 三菱 PLC FX3U (Serial Port)";

        // pnlHeader
        pnlHeader.BackColor = Color.White;
        pnlHeader.BorderStyle = BorderStyle.FixedSingle;
        pnlHeader.Dock = DockStyle.Top;
        pnlHeader.Height = 64;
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
        pnlHeader.Controls.Add(lblConnectionStatus);

        // lblPort
        lblPort.AutoSize = true;
        lblPort.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        lblPort.Location = new Point(12, 21);
        lblPort.Text = "序列埠:";

        // cboPorts
        cboPorts.DropDownStyle = ComboBoxStyle.DropDownList;
        cboPorts.Font = new Font("Segoe UI", 9.5F);
        cboPorts.Location = new Point(72, 18);
        cboPorts.Size = new Size(96, 24);

        // btnRefreshPorts
        btnRefreshPorts.Font = new Font("Segoe UI", 9F);
        btnRefreshPorts.Location = new Point(174, 17);
        btnRefreshPorts.Size = new Size(76, 27);
        btnRefreshPorts.Text = "重新掃描";
        btnRefreshPorts.UseVisualStyleBackColor = true;
        btnRefreshPorts.Click += BtnRefreshPorts_Click;

        // lblSerialSpec
        lblSerialSpec.AutoSize = true;
        lblSerialSpec.ForeColor = Color.FromArgb(71, 85, 105);
        lblSerialSpec.Location = new Point(260, 22);
        lblSerialSpec.Text = "9600, 7, Even, 1";

        // chkSimulation
        chkSimulation.AutoSize = true;
        chkSimulation.Location = new Point(382, 21);
        chkSimulation.Text = "離線模擬";
        chkSimulation.UseVisualStyleBackColor = true;
        chkSimulation.CheckedChanged += ChkSimulation_CheckedChanged;

        // btnConnect
        btnConnect.BackColor = Color.FromArgb(37, 99, 235);
        btnConnect.FlatStyle = FlatStyle.Flat;
        btnConnect.FlatAppearance.BorderSize = 0;
        btnConnect.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        btnConnect.ForeColor = Color.White;
        btnConnect.Location = new Point(468, 16);
        btnConnect.Size = new Size(94, 30);
        btnConnect.Text = "連線 PLC";
        btnConnect.Click += BtnConnect_Click;

        // lblPollInterval
        lblPollInterval.AutoSize = true;
        lblPollInterval.Location = new Point(576, 22);
        lblPollInterval.Text = "輪詢週期:";

        // cboPollInterval
        cboPollInterval.DropDownStyle = ComboBoxStyle.DropDownList;
        cboPollInterval.Location = new Point(642, 18);
        cboPollInterval.Size = new Size(84, 24);
        cboPollInterval.Items.AddRange(["200 ms", "300 ms", "500 ms", "1000 ms", "停止自動"]);
        cboPollInterval.SelectedIndex = 1; // 300 ms
        cboPollInterval.SelectedIndexChanged += CboPollInterval_SelectedIndexChanged;

        // btnReadOnce
        btnReadOnce.Enabled = false;
        btnReadOnce.Location = new Point(734, 17);
        btnReadOnce.Size = new Size(88, 27);
        btnReadOnce.Text = "立即讀取";
        btnReadOnce.UseVisualStyleBackColor = true;
        btnReadOnce.Click += BtnReadOnce_Click;

        // lblConnectionStatus
        lblConnectionStatus.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        lblConnectionStatus.BackColor = Color.FromArgb(226, 232, 240);
        lblConnectionStatus.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        lblConnectionStatus.ForeColor = Color.FromArgb(51, 65, 85);
        lblConnectionStatus.Location = new Point(840, 17);
        lblConnectionStatus.Size = new Size(184, 28);
        lblConnectionStatus.Text = "● 未連線";
        lblConnectionStatus.TextAlign = ContentAlignment.MiddleCenter;

        // grpInputsX (16 LEDs: X0~X7, X10~X17)
        grpInputsX.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        grpInputsX.BackColor = Color.White;
        grpInputsX.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        grpInputsX.Location = new Point(12, 76);
        grpInputsX.Padding = new Padding(10);
        grpInputsX.Size = new Size(1016, 170);
        grpInputsX.Text = "輸入接點狀態讀取 (X0 ~ X7 / X10 ~ X17) — ON 亮綠燈 / OFF 熄滅";

        tblInputsX.Dock = DockStyle.Fill;
        tblInputsX.ColumnCount = 8;
        tblInputsX.RowCount = 2;
        for (int c = 0; c < 8; c++)
        {
            tblInputsX.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 12.5F));
        }
        tblInputsX.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
        tblInputsX.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
        grpInputsX.Controls.Add(tblInputsX);

        // grpOutputsY (16 LEDs + 16 Force Buttons: Y0~Y7, Y10~Y17)
        grpOutputsY.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        grpOutputsY.BackColor = Color.White;
        grpOutputsY.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        grpOutputsY.Location = new Point(12, 256);
        grpOutputsY.Padding = new Padding(10);
        grpOutputsY.Size = new Size(1016, 260);
        grpOutputsY.Text = "輸出接點狀態與強制控制 (Y0 ~ Y7 / Y10 ~ Y17) — 依目前讀取狀態反相切換 ON/OFF";

        tblOutputsY.Dock = DockStyle.Fill;
        tblOutputsY.ColumnCount = 8;
        tblOutputsY.RowCount = 2;
        for (int c = 0; c < 8; c++)
        {
            tblOutputsY.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 12.5F));
        }
        tblOutputsY.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
        tblOutputsY.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
        grpOutputsY.Controls.Add(tblOutputsY);

        // grpLog
        grpLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        grpLog.BackColor = Color.White;
        grpLog.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        grpLog.Location = new Point(12, 526);
        grpLog.Padding = new Padding(8);
        grpLog.Size = new Size(1016, 202);
        grpLog.Text = "通訊封包紀錄 (TX / RX Hex)";

        pnlLogToolbar.Dock = DockStyle.Top;
        pnlLogToolbar.Height = 30;
        pnlLogToolbar.Controls.Add(chkLogPolling);
        pnlLogToolbar.Controls.Add(btnClearLog);

        chkLogPolling.AutoSize = true;
        chkLogPolling.Font = new Font("Segoe UI", 9F);
        chkLogPolling.Location = new Point(4, 5);
        chkLogPolling.Text = "顯示自動輪詢封包";
        chkLogPolling.UseVisualStyleBackColor = true;

        btnClearLog.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnClearLog.Font = new Font("Segoe UI", 9F);
        btnClearLog.Location = new Point(912, 2);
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

        // pollTimer
        pollTimer.Interval = 300;
        pollTimer.Tick += PollTimer_Tick;

        Controls.Add(grpLog);
        Controls.Add(grpOutputsY);
        Controls.Add(grpInputsX);
        Controls.Add(pnlHeader);

        pnlHeader.ResumeLayout(false);
        pnlHeader.PerformLayout();
        grpInputsX.ResumeLayout(false);
        grpOutputsY.ResumeLayout(false);
        grpLog.ResumeLayout(false);
        grpLog.PerformLayout();
        pnlLogToolbar.ResumeLayout(false);
        pnlLogToolbar.PerformLayout();
        ResumeLayout(false);
    }
}
