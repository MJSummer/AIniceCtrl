using System.Text;

namespace AIniceCtrl;

public static class AppPaths
{
    public static string ExePath => Environment.ProcessPath;

    public static string ExeDir => Path.GetDirectoryName(Environment.ProcessPath);

    /// <summary>
    /// 用户数据目录（配置 + 日志）：
    /// 1) %LOCALAPPDATA%\AIniceCtrl；2) 程序所在目录；3) 两处都不可写时为 null（调用方负责报错）。
    /// </summary>
    public static string DataDir { get; }

    /// <summary>配置路径；DataDir 不可写时为 null。</summary>
    public static string ConfigPath => DataDir == null ? null : Path.Combine(DataDir, "Config.txt");

    /// <summary>失败原因（给界面提示用）。</summary>
    public static string ResolveError { get; private set; } = "";

    static AppPaths()
    {
        string local = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AIniceCtrl");

        if (TryPrepare(local))
        {
            // 首次启动或升级：程序旁边的老配置搬到 LOCALAPPDATA
            MigrateConfigFromExeDir(local);
            DataDir = local;
            return;
        }

        if (TryPrepare(ExeDir))
        {
            DataDir = ExeDir;
            return;
        }

        ResolveError = $"无法写入 {local}，也无法写入程序目录 {ExeDir}。请把程序放到可写位置后再运行。";
        DataDir = null;
    }

    private static bool TryPrepare(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            string probe = Path.Combine(dir, ".write_test");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void MigrateConfigFromExeDir(string targetDir)
    {
        try
        {
            string from = Path.Combine(ExeDir, "Config.txt");
            string to = Path.Combine(targetDir, "Config.txt");
            if (!File.Exists(from) || File.Exists(to)) return;

            try { File.Move(from, to); }
            catch { File.Copy(from, to, false); }
        }
        catch
        {
            // 搬迁失败不阻断启动：新目录会当作空配置处理
        }
    }

    /// <summary>
    /// 服务层日志目录：服务跑在 SYSTEM（Session 0），写不了任何用户的 %LOCALAPPDATA%，
    /// 所以放机器级的 %ProgramData%\AIniceCtrl\logs；界面层从这里读 service.log。
    /// </summary>
    public static string ServiceLogDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "AIniceCtrl", "logs");
}

public static class Log
{
    public static bool Enabled = true;

    private static readonly object Sync = new();
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private const long MaxBytes = 2 * 1024 * 1024;

    private static string _filePath;

    public static string LogDir { get; private set; }

    public static void Init(string layer)
    {
        lock (Sync)
        {
            // 服务跑在 Session 0，不能写用户目录；统一写到 ProgramData，界面层再去那里读 service.log。
            LogDir = layer == "service" ? EnsureDir(AppPaths.ServiceLogDir) : ResolveUserDir();
            _filePath = LogDir == null ? null : Path.Combine(LogDir, layer + ".log");
        }
    }

    private static string ResolveUserDir()
    {
        if (AppPaths.DataDir != null)
        {
            string d = EnsureDir(Path.Combine(AppPaths.DataDir, "logs"));
            if (d != null) return d;
        }
        return EnsureDir(AppPaths.ServiceLogDir);
    }

    private static string EnsureDir(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            string probe = Path.Combine(dir, ".write_test");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return dir;
        }
        catch
        {
            return null;
        }
    }

    public static void Info(string msg) => Write("INFO", msg);

    public static void Warn(string msg) => Write("WARN", msg);

    public static void Error(string msg, Exception ex = null)
        => Write("ERROR", ex == null ? msg : $"{msg} | {ex.GetType().Name}: {ex.Message}");

    private static void Write(string level, string msg)
    {
        if (!Enabled) return;

        lock (Sync)
        {
            try
            {
                if (_filePath == null) Init("app");

                try
                {
                    var fi = new FileInfo(_filePath);
                    if (fi.Exists && fi.Length > MaxBytes)
                        File.Move(_filePath, _filePath + ".old", true);
                }
                catch { }

                File.AppendAllText(
                    _filePath,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {msg}\r\n",
                    Utf8NoBom);
            }
            catch
            {
                // 日志失败不能影响主流程
            }
        }
    }
}
