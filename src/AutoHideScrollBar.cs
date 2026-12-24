using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AIniceCtrl;

/// <summary>日志文本框的窄条覆盖式滚动条：鼠标离开日志区域后自动隐藏。</summary>
public sealed class AutoHideScrollBar : Control
{
    private const int EmLineScroll = 0x00B6;
    private const int EmGetLineCount = 0x00BA;
    private const int EmGetFirstVisibleLine = 0x00CE;

    private static readonly Color Thumb = Color.FromArgb(0xA8, 0xA8, 0xA8);
    private static readonly Color ThumbActive = Color.FromArgb(0x78, 0x78, 0x78);

    private readonly TextBoxBase _target;
    private Rectangle _thumb;
    private bool _dragging;
    private int _dragOffset;

    public AutoHideScrollBar(TextBoxBase target)
    {
        _target = target;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.CardBg;
        Width = Ui.S(8);
        TabStop = false;
        Visible = false;

        _target.MouseEnter += (_, _) => Sync();
        _target.MouseLeave += (_, _) => QueueSync();
        _target.MouseMove += (_, _) => Sync();
        _target.MouseWheel += TargetMouseWheel;
        _target.KeyUp += (_, _) => QueueSync();
        _target.Resize += (_, _) => Sync();
        _target.TextChanged += (_, _) => Sync();
    }

    public void Sync()
    {
        if (_target.IsDisposed || !_target.IsHandleCreated)
        {
            Visible = false;
            return;
        }

        bool needed = UpdateThumb();
        bool inside = _target.ClientRectangle.Contains(_target.PointToClient(Cursor.Position));
        Visible = needed && (inside || _dragging);
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? Theme.CardBg);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_thumb.IsEmpty) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(_dragging ? ThumbActive : Thumb);
        using var path = Rounded(_thumb, _thumb.Width / 2);
        e.Graphics.FillPath(brush, path);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        QueueSync();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        UpdateThumb();

        if (_thumb.Contains(e.Location))
        {
            _dragging = true;
            _dragOffset = e.Y - _thumb.Y;
            Capture = true;
        }
        else if (!_thumb.IsEmpty)
        {
            GetMetrics(out _, out int visibleLines, out _, out _);
            ScrollLines(e.Y < _thumb.Y ? -visibleLines : visibleLines);
        }
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging) return;

        UpdateThumb();
        int travel = Height - _thumb.Height;
        if (travel <= 0) return;

        double fraction = (e.Y - _dragOffset) / (double)travel;
        SetScrollPosition(fraction);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        _dragging = false;
        Capture = false;
        Sync();
    }

    private void SetScrollPosition(double fraction)
    {
        GetMetrics(out int firstLine, out _, out int maxFirstLine, out _);
        int targetLine = (int)Math.Round(Math.Clamp(fraction, 0, 1) * maxFirstLine);
        ScrollLines(targetLine - firstLine);
    }

    private void TargetMouseWheel(object sender, MouseEventArgs e)
    {
        if (e is HandledMouseEventArgs handled) handled.Handled = true;
        GetMetrics(out _, out int visibleLines, out _, out _);
        int wheelLines = SystemInformation.MouseWheelScrollLines;
        if (wheelLines <= 0) wheelLines = visibleLines;
        ScrollLines(e.Delta > 0 ? -wheelLines : wheelLines);
    }

    private void ScrollLines(int count)
    {
        if (count == 0) return;
        SendMessage(_target.Handle, EmLineScroll, IntPtr.Zero, (IntPtr)count);
        Sync();
    }

    private bool UpdateThumb()
    {
        _thumb = Rectangle.Empty;
        if (Height <= 0) return false;
        GetMetrics(out int firstLine, out int visibleLines, out int maxFirstLine, out int totalLines);
        if (maxFirstLine <= 0) return false;

        int thumbHeight = Math.Min(Height, Math.Max(Ui.S(24),
            (int)Math.Round(Height * visibleLines / (double)totalLines)));
        int travel = Math.Max(0, Height - thumbHeight);
        int y = (int)Math.Round(travel * Math.Clamp(firstLine, 0, maxFirstLine) / (double)maxFirstLine);
        y = Math.Clamp(y, 0, travel);
        int thumbWidth = Math.Max(3, Ui.S(4));
        _thumb = new Rectangle((Width - thumbWidth) / 2, y, thumbWidth, thumbHeight);
        return true;
    }

    private void GetMetrics(out int firstLine, out int visibleLines, out int maxFirstLine, out int totalLines)
    {
        totalLines = Math.Max(1, SendMessage(_target.Handle, EmGetLineCount,
            IntPtr.Zero, IntPtr.Zero).ToInt32());
        firstLine = Math.Max(0, SendMessage(_target.Handle, EmGetFirstVisibleLine,
            IntPtr.Zero, IntPtr.Zero).ToInt32());
        visibleLines = Math.Max(1, _target.ClientSize.Height / Math.Max(1, _target.Font.Height));
        maxFirstLine = Math.Max(0, totalLines - visibleLines);
    }

    private void QueueSync()
    {
        if (_target.IsDisposed || !_target.IsHandleCreated) return;
        try { _target.BeginInvoke(new Action(Sync)); } catch { }
    }

    private static GraphicsPath Rounded(Rectangle rect, int radius)
    {
        int d = Math.Max(1, radius * 2);
        var path = new GraphicsPath();
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}
