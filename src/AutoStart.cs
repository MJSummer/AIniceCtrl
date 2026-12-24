using Microsoft.Win32;

namespace AIniceCtrl;

/// <summary>
/// 启动卡的两条设置。
/// 「开机自启」= HKCU\...\Run 下有没有 AIniceCtrl 这个值；
/// 「静默自启」= 登录后只进托盘（命令行带 --tray），单独存一个值。
/// 关掉开机自启只删 Run 项，不清静默设置——重新打开后静默选项原地复活。
/// </summary>
internal static class AutoStart
{
    private const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "AIniceCtrl";
    private const string SettingsPath = @"Software\AIniceCtrl";
    private const string SilentValue = "SilentAutoStart";

    /// <summary>Run 项是否存在。路径失效也算“开”，由 <see cref="Repair"/> 负责改写。</summary>
    public static bool Enabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunPath);
                return key?.GetValue(RunValue) is string s && s.Length > 0;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>静默自启。没单独保存过时，沿用旧版写入的 Run 项（带 --tray 视为静默）。</summary>
    public static bool Silent
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(SettingsPath);
                if (key?.GetValue(SilentValue) is int saved) return saved != 0;
            }
            catch
            {
                // 读不到就按“未静默”处理
            }

            return CurrentCommand()?.Contains("--tray", StringComparison.OrdinalIgnoreCase) == true;
        }
    }

    /// <summary>写或删 Run 项。静默时带 --tray；不静默时登录后直接显示主界面。</summary>
    public static void Apply(bool enabled, bool silent)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunPath, true);
            if (key == null) return;

            if (!enabled)
            {
                key.DeleteValue(RunValue, false);
                return;
            }

            key.SetValue(RunValue, BuildCommand(silent));
        }
        catch (Exception ex)
        {
            Log.Error("写入开机自启项失败", ex);
        }
    }

    /// <summary>只保存静默设置；开机自启开着时顺带把 Run 项改写成本次选择。</summary>
    public static void SetSilent(bool silent)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(SettingsPath);
            key?.SetValue(SilentValue, silent ? 1 : 0, RegistryValueKind.DWord);
        }
        catch (Exception ex)
        {
            Log.Error("保存静默自启设置失败", ex);
        }

        if (Enabled) Apply(true, silent);
    }

    /// <summary>
    /// 启动时校正：Run 项指向的路径失效、或 --tray 与静默设置不符时按设置重写。
    /// 开机自启没开就完全不碰注册表。
    /// </summary>
    public static void Repair()
    {
        if (!Enabled) return;
        if (string.Equals(CurrentCommand(), BuildCommand(Silent), StringComparison.OrdinalIgnoreCase)) return;
        Apply(true, Silent);
    }

    private static string CurrentCommand()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunPath);
            return key?.GetValue(RunValue) as string;
        }
        catch
        {
            return null;
        }
    }

    private static string BuildCommand(bool silent)
        => $"\"{AppPaths.ExePath}\"" + (silent ? " --tray" : "");
}
