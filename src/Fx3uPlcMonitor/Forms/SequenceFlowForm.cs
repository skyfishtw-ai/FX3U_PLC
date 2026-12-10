using Fx3uPlcMonitor.Controls;
using Fx3uPlcMonitor.Station5;

namespace Fx3uPlcMonitor.Forms;

/// <summary>
/// 機電整合丙級第五題動作流程與動作 Log 獨立視窗（承載共用 <see cref="SequenceFlowControl"/> 供並排檢視）。
/// </summary>
public sealed class SequenceFlowForm : Form
{
    private readonly SequenceFlowControl _flowControl = new();

    public event Action? ClearActionLogRequested;

    public SequenceFlowForm()
    {
        Text = "機丙第五題 - 動作流程步驟與動作 Log";
        Size = new Size(1020, 760);
        MinimumSize = new Size(860, 620);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.FromArgb(241, 245, 249);

        _flowControl.Dock = DockStyle.Fill;
        _flowControl.ShowOpenWindowButton = false;
        _flowControl.ClearActionLogRequested += () => ClearActionLogRequested?.Invoke();

        Controls.Add(_flowControl);
    }

    public void SetInitialActionLogs(IReadOnlyList<string> logs) => _flowControl.SetInitialActionLogs(logs);

    public void AppendActionLog(string formattedLine) => _flowControl.AppendActionLog(formattedLine);

    public void ClearActionLogDisplay() => _flowControl.ClearActionLogDisplay();

    public void UpdateState(Q2StateMachine sm) => _flowControl.UpdateState(sm);
}
