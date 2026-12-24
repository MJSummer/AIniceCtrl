using System.Diagnostics;

namespace AIniceCtrl;

public static class Actions
{
    /// <summary>执行一条命中规则。会被用户层监听线程调用（非 UI 线程）。</summary>
    public static void Execute(Rule r, IntPtr appCommandHandle)
    {
        Log.Info($"[执行] {r.KindTitle} MAC={r.Mac}");

        switch (r.Kind)
        {
            case ActionKind.LockScreen:
                if (Native.LockWorkStation())
                    Log.Info("已执行锁屏");
                else
                    Log.Error($"锁屏失败 Win32Error={System.Runtime.InteropServices.Marshal.GetLastWin32Error()}");
                break;

            case ActionKind.ToggleMute:
                if (AudioMute.TryToggle(out bool muted))
                {
                    Log.Info(muted ? "已静音" : "已取消静音");
                }
                else if (appCommandHandle != IntPtr.Zero)
                {
                    Native.SendMessageW(appCommandHandle, Native.WM_APPCOMMAND, appCommandHandle, Native.APPCOMMAND_VOLUME_MUTE);
                    Log.Info("已通过 WM_APPCOMMAND 切换静音");
                }
                else
                {
                    Log.Error("静音切换失败：CoreAudio 与 WM_APPCOMMAND 均不可用");
                }
                break;

            case ActionKind.ShowMessage:
                string text = string.IsNullOrEmpty(r.Param) ? " " : r.Param;
                Log.Info($"弹出提示框: {text}");
                Native.MessageBoxW(IntPtr.Zero, text, "提示",
                    Native.MB_OK | Native.MB_ICONINFORMATION | Native.MB_TOPMOST | Native.MB_SETFOREGROUND);
                break;

            case ActionKind.LaunchApp:
                Launch(r.Param);
                break;
        }
    }

    public static void Launch(string param)
    {
        string path = (param ?? "").Trim();
        if (path.Length >= 2 && path.StartsWith("\"") && path.EndsWith("\""))
            path = path[1..^1].Trim();
        if (path.Length == 0)
        {
            Log.Warn("启动程序: 路径为空，忽略");
            return;
        }

        path = Environment.ExpandEnvironmentVariables(path);
        Log.Info($"启动程序: {path}");

        try
        {
            if (!File.Exists(path) && !Directory.Exists(path))
                Log.Warn($"启动程序: 文件不存在: {path}");

            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            Log.Info("启动程序: 已发出启动请求");
        }
        catch (Exception ex)
        {
            Log.Error($"启动程序失败: {path}", ex);
        }
    }
}