using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Windows.Forms.VisualStyles;

namespace AIniceCtrl;

public enum FlatButtonKind
{
    Default,
    WinUiDefault,
    Accent,
    Danger,
}

/// <summary>
/// 扁平原生风格按钮：圆角 4、1px 描边（仅默认样式）、悬停/按下仅做明度变化，不使用渐变或阴影。
/// Accent 为系统强调色（暂停后“启动监听”）；Danger 仅用于“确认退出”。
/// </summary>
public sealed class FlatButton : Button
{
    private bool _hover;
    private bool _pressed;
    // 默认就是 WinUI 扁平按钮：整个界面不出现经典 Win32 按钮（ButtonRenderer）外观，
    // 与 V9 的 XAML 按钮保持一致。
    private FlatButtonKind _kind = FlatButtonKind.WinUiDefault;

    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public FlatButtonKind Kind
    {
        get => _kind;
        set
        {
            if (_kind == value) return;
            _kind = value;
            Invalidate();
        }
    }

    public FlatButton()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw,
            true);
        FlatStyle = FlatStyle.Standard;
        UseVisualStyleBackColor = true;
        TabStop = true;
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs mevent) { if (mevent.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(mevent); }
    protected override void OnMouseUp(MouseEventArgs mevent) { _pressed = false; Invalidate(); base.OnMouseUp(mevent); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        pevent.Graphics.Clear(Parent?.BackColor ?? Theme.PageBg);
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var g = pevent.Graphics;

        if (Kind == FlatButtonKind.WinUiDefault)
        {
            DrawWinUiDefault(g);
            return;
        }

        if (Kind == FlatButtonKind.Default || !Enabled)
        {
            var state = !Enabled ? PushButtonState.Disabled
                : _pressed ? PushButtonState.Pressed
                : _hover ? PushButtonState.Hot
                : PushButtonState.Normal;
            ButtonRenderer.DrawButton(g, ClientRectangle, state);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Enabled ? Theme.TextPrimary : Theme.DisabledText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            return;
        }

        g.SmoothingMode = SmoothingMode.AntiAlias;
        Color bg = Kind == FlatButtonKind.Accent
            ? (_pressed ? Theme.AccentPressed : _hover ? Theme.AccentHover : Theme.Accent)
            : (_pressed ? Theme.DangerPressed : _hover ? Theme.DangerHover : Theme.Danger);

        float scale = DeviceDpi / 96f;
        int radius = Math.Max(1, (int)Math.Round(4 * scale));
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);

        using (var path = Rounded(rect, radius))
        using (var b = new SolidBrush(bg))
        {
            g.FillPath(b, path);
        }

        TextRenderer.DrawText(g, Text, Font, ClientRectangle, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private void DrawWinUiDefault(Graphics g)
    {
        // 对应 WinUI 3 DefaultButtonStyle：无阴影，4px 圆角，内侧 1px 描边。
        g.Clear(Parent?.BackColor ?? Theme.CardBg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;

        Color bg = !Enabled ? Theme.DisabledBg
            : _pressed ? Theme.ButtonPressed
            : _hover ? Theme.ButtonHover
            : Theme.ButtonBg;
        Color border = !Enabled ? Theme.Divider
            : Focused ? Theme.TextSecondary
            : Theme.ButtonBorder;
        Color foreground = Enabled ? Theme.TextPrimary : Theme.DisabledText;

        float scale = DeviceDpi / 96f;
        int radius = Math.Max(1, (int)Math.Round(4 * scale));
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);

        using (var path = Rounded(rect, radius))
        using (var brush = new SolidBrush(bg))
        using (var pen = new Pen(border, Math.Max(1f, scale)))
        {
            pen.Alignment = PenAlignment.Inset;
            g.FillPath(brush, path);
            g.DrawPath(pen, path);
        }

        TextRenderer.DrawText(g, Text, Font, ClientRectangle, foreground,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private static GraphicsPath Rounded(Rectangle r, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}