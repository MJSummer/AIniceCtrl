using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AIniceCtrl;

/// <summary>WinUI 风格的卡片容器：圆角 8、1px 描边、内边距 14、无阴影。</summary>
public sealed class CardPanel : Panel
{
    public CardPanel()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw,
            true);
        BackColor = Theme.CardBg;
        Padding = Ui.Pad(14);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // 圆角外区域必须填成父容器背景，否则自绘时会留下黑色直角。
        e.Graphics.Clear(Parent?.BackColor ?? Theme.PageBg);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        float scale = DeviceDpi / 96f;
        int radius = Math.Max(1, (int)Math.Round(8 * scale));
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        int d = radius * 2;

        using var path = new GraphicsPath();
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();

        using var bg = new SolidBrush(Theme.CardBg);
        using var pen = new Pen(Theme.CardBorder, 1f);
        g.FillPath(bg, path);
        g.DrawPath(pen, path);
    }
}