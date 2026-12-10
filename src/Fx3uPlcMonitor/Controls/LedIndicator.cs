using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace Fx3uPlcMonitor.Controls;

/// <summary>
/// 自訂圓形 LED 狀態燈號控制項：ON 時亮綠燈，OFF 時熄滅。
/// </summary>
public sealed class LedIndicator : Control
{
    private bool _isOn;

    public LedIndicator()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.UserPaint |
            ControlStyles.SupportsTransparentBackColor,
            true);

        Size = new Size(54, 52);
        Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        ForeColor = Color.FromArgb(30, 41, 59);
    }

    [DefaultValue(false)]
    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (_isOn == value)
            {
                return;
            }

            _isOn = value;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        const int diameter = 26;
        int x = (Width - diameter) / 2;
        int y = 4;
        var circleRect = new Rectangle(x, y, diameter, diameter);

        if (_isOn)
        {
            // 外圈微弱綠光暈
            using var glowBrush = new SolidBrush(Color.FromArgb(65, 34, 197, 94));
            g.FillEllipse(glowBrush, x - 3, y - 3, diameter + 6, diameter + 6);

            using var path = new GraphicsPath();
            path.AddEllipse(circleRect);
            using var pgb = new PathGradientBrush(path)
            {
                CenterPoint = new PointF(x + diameter * 0.35f, y + diameter * 0.35f),
                CenterColor = Color.FromArgb(187, 247, 208),
                SurroundColors = [Color.FromArgb(22, 163, 74)]
            };
            g.FillEllipse(pgb, circleRect);

            using var borderPen = new Pen(Color.FromArgb(21, 128, 61), 1.8f);
            g.DrawEllipse(borderPen, circleRect);
        }
        else
        {
            using var offBrush = new LinearGradientBrush(
                circleRect,
                Color.FromArgb(71, 85, 105),
                Color.FromArgb(30, 41, 59),
                LinearGradientMode.ForwardDiagonal);
            g.FillEllipse(offBrush, circleRect);

            using var borderPen = new Pen(Color.FromArgb(15, 23, 42), 1.5f);
            g.DrawEllipse(borderPen, circleRect);
        }

        // 標籤文字置中顯示於燈號下方
        var textRect = new Rectangle(0, y + diameter + 3, Width, Height - (y + diameter + 3));
        TextRenderer.DrawText(
            g,
            Text,
            Font,
            textRect,
            ForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.SingleLine);
    }
}
