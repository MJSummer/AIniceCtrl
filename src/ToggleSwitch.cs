using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AIniceCtrl;

/// <summary>
/// WinUI 3 风格的开关：固定 46 宽、只保留滑块本体（不预留 On/Off 文本区）。
/// 不自定义模板与动画，颜色全部取自 Theme；禁用时只变灰，滑块位置照旧。
/// </summary>
public sealed class ToggleSwitch : Control
{
    private const int ControlWidth = 46;
    private const int TrackWidth = 40;
    private const int ControlHeight = 20;

    private bool _on;

    public event EventHandler Toggled;

    public ToggleSwitch()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw,
            true);
        BackColor = Theme.CardBg;
        Size = new Size(Ui.S(ControlWidth), Ui.S(ControlHeight));
        MinimumSize = Size;
        MaximumSize = Size;
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    /// <summary>直接赋值不会触发 Toggled，用于把设置同步到界面，避免回写。</summary>
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool IsOn
    {
        get => _on;
        set
        {
            if (_on == value) return;
            _on = value;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left) Toggle();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode != Keys.Space) return;
        Toggle();
        e.Handled = true;
    }

    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    private void Toggle()
    {
        if (!Enabled) return;
        _on = !_on;
        Invalidate();
        Toggled?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? Theme.CardBg);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        float scale = DeviceDpi / 96f;
        int trackWidth = (int)Math.Round(TrackWidth * scale);
        var track = new Rectangle((Width - trackWidth) / 2, 0, trackWidth - 1, Height - 1);

        Color fill, border, knob;
        if (!Enabled)
        {
            fill = Theme.DisabledBg;
            border = Theme.Divider;
            knob = Theme.DisabledText;
        }
        else if (_on)
        {
            fill = Theme.Accent;
            border = Theme.Accent;
            knob = Color.White;
        }
        else
        {
            fill = Theme.ToggleOffTrack;
            border = Theme.ToggleOffBorder;
            knob = Theme.ToggleOffBorder;
        }

        using (var path = Rounded(track, Math.Max(1, track.Height / 2)))
        using (var brush = new SolidBrush(fill))
        using (var pen = new Pen(border, Math.Max(1f, scale)))
        {
            pen.Alignment = PenAlignment.Inset;
            g.FillPath(brush, path);
            g.DrawPath(pen, path);
        }

        // 滑块：直径取轨道的 70%（20 → 14），开态靠右、关态靠左，留 3 的边距
        int knobSize = (int)Math.Round(track.Height * 0.7);
        int inset = (track.Height - knobSize) / 2;
        int knobX = _on ? track.Right - inset - knobSize : track.X + inset;
        using (var knobBrush = new SolidBrush(knob))
            g.FillEllipse(knobBrush, knobX, inset, knobSize, knobSize);

        if (Focused)
        {
            using var pen = new Pen(Theme.TextSecondary, Math.Max(1f, scale));
            using var path = Rounded(new Rectangle(0, 0, Width - 1, Height - 1), Ui.S(4));
            g.DrawPath(pen, path);
        }
    }

    private static GraphicsPath Rounded(Rectangle r, int radius)
    {
        int d = Math.Max(1, radius * 2);
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
