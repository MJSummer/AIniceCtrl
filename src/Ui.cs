using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AIniceCtrl;

internal static class Ui
{
    private static bool _inited;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    /// <summary>系统 DPI / 96，用于把设计稿的 96 DPI 逻辑像素换算为当前设备的物理像素。</summary>
    public static float Scale { get; private set; } = 1f;

    public static int S(int logicalPx) => (int)Math.Round(logicalPx * Scale);

    public static Padding Pad(int left, int top, int right, int bottom)
        => new(S(left), S(top), S(right), S(bottom));

    public static Padding Pad(int all) => new(S(all));

    // 层级：状态大字 28px SemiBold / 正文 14px / 卡片标题 14px Bold / 次要说明 12px（按点单位，由 GDI 随 DPI 缩放）
    public static Font Body { get; private set; }
    public static Font Strong { get; private set; }
    public static Font Small { get; private set; }
    public static Font Big { get; private set; }

    public static void Init()
    {
        if (_inited) return;
        _inited = true;

        ApplicationConfiguration.Initialize();

        try
        {
            uint dpi = GetDpiForSystem();
            Scale = dpi >= 96 ? dpi / 96f : 1f;
        }
        catch
        {
            Scale = 1f;
        }

        // 主字体用 Segoe UI（拉丁字母/数字与 V9 的 WinUI 默认一致，更窄更清晰），
        // 中文由 GDI 字体链接回退到 Microsoft YaHei UI，与 WinUI 的中文回退行为相同。
        Body = new Font("Segoe UI", 10.5F, FontStyle.Regular);
        Strong = new Font("Segoe UI", 11F, FontStyle.Bold);
        Small = new Font("Segoe UI", 9F, FontStyle.Regular);
        Big = new Font("Segoe UI", 21F, FontStyle.Bold);

        Application.SetDefaultFont(Body);
    }
}