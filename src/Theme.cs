using System.Drawing;

namespace AIniceCtrl;

/// <summary>
/// 仿 Windows 11 / WinUI 3 默认浅色主题画刷：页面底色、卡片、描边、分割线、文字、控件、系统强调色。
/// 对应 V9TurboSwitcher UI 设计说明第 6 节的主题资源。
/// </summary>
internal static class Theme
{
    public static readonly Color PageBg = Color.FromArgb(0xF3, 0xF3, 0xF3);
    public static readonly Color CardBg = Color.White;
    public static readonly Color CardBorder = Color.FromArgb(0xE5, 0xE5, 0xE5);
    public static readonly Color Divider = Color.FromArgb(0xE8, 0xE8, 0xE8);

    public static readonly Color TextPrimary = Color.FromArgb(0x1A, 0x1A, 0x1A);
    public static readonly Color TextSecondary = Color.FromArgb(0x5D, 0x5D, 0x5D);

    public static readonly Color Accent = Color.FromArgb(0x00, 0x5F, 0xB8);
    public static readonly Color AccentHover = Color.FromArgb(0x1A, 0x6E, 0xC0);
    public static readonly Color AccentPressed = Color.FromArgb(0x0B, 0x56, 0xA5);

    // 唯一硬编码红色：退出程序确认态 #C42B1C（白字）
    public static readonly Color Danger = Color.FromArgb(0xC4, 0x2B, 0x1C);
    public static readonly Color DangerHover = Color.FromArgb(0xD0, 0x3A, 0x2B);
    public static readonly Color DangerPressed = Color.FromArgb(0xA8, 0x22, 0x16);

    public static readonly Color ButtonBg = Color.FromArgb(0xFD, 0xFD, 0xFD);
    public static readonly Color ButtonHover = Color.FromArgb(0xF5, 0xF5, 0xF5);
    public static readonly Color ButtonPressed = Color.FromArgb(0xED, 0xED, 0xED);
    public static readonly Color ButtonBorder = Color.FromArgb(0xD9, 0xD9, 0xD9);

    public static readonly Color DisabledBg = Color.FromArgb(0xF5, 0xF5, 0xF5);
    public static readonly Color DisabledText = Color.FromArgb(0x9E, 0x9E, 0x9E);

    public static readonly Color SelectionBg = Color.FromArgb(0xE8, 0xF1, 0xFA);
    public static readonly Color GridDivider = Color.FromArgb(0xEC, 0xEC, 0xEC);

    // 开关（关态）：WinUI 3 浅色主题下是浅灰轨道 + 深灰描边与滑块；开态直接用 Accent
    public static readonly Color ToggleOffTrack = Color.FromArgb(0xE5, 0xE5, 0xE5);
    public static readonly Color ToggleOffBorder = Color.FromArgb(0x8A, 0x8A, 0x8A);
}