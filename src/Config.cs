using System.Text;
using System.Text.RegularExpressions;

namespace AIniceCtrl;

public enum ActionKind
{
    LockScreen,
    ToggleMute,
    ShowMessage,
    LaunchApp,
}

public sealed class Rule
{
    public ActionKind Kind { get; set; }
    public string Mac { get; set; } = "";
    public string Param { get; set; } = "";
    public string KindTitle => Config.KindToTitle(Kind);
}

public sealed class ConfigParseResult
{
    public List<Rule> Rules { get; } = new();
    public List<string> Warnings { get; } = new();
}

public static class Config
{
    public const string TitleLock = "控制锁屏";
    public const string TitleMute = "静音/恢复";
    public const string TitleMsg = "弹出提示框";
    public const string TitleLaunch = "打开应用程序";

    public static readonly string[] AllTitles = { TitleLock, TitleMute, TitleMsg, TitleLaunch };

    public static string KindToTitle(ActionKind k) => k switch
    {
        ActionKind.LockScreen => TitleLock,
        ActionKind.ToggleMute => TitleMute,
        ActionKind.ShowMessage => TitleMsg,
        ActionKind.LaunchApp => TitleLaunch,
        _ => throw new ArgumentOutOfRangeException(nameof(k)),
    };

    public static bool TryParseKind(string title, out ActionKind kind)
    {
        switch (title)
        {
            case TitleLock: kind = ActionKind.LockScreen; return true;
            case TitleMute: kind = ActionKind.ToggleMute; return true;
            case TitleMsg: kind = ActionKind.ShowMessage; return true;
            case TitleLaunch: kind = ActionKind.LaunchApp; return true;
            default: kind = default; return false;
        }
    }

    /// <summary>
    /// 把 00:11:22:33:44:55 / 00-11-22-33-44-55 / 001122334455 等写法统一成带冒号的大写形式。
    /// 原脚本只认大写冒号格式，这里放宽为大小写不敏感、分隔符随意。
    /// </summary>
    public static bool TryNormalizeMac(string input, out string mac)
    {
        mac = null;
        if (string.IsNullOrWhiteSpace(input)) return false;

        var sb = new StringBuilder(12);
        foreach (char c in input)
        {
            if (c == ':' || c == '-' || c == ' ' || c == '\t') continue;
            if (!Uri.IsHexDigit(c)) return false;
            sb.Append(char.ToUpperInvariant(c));
        }

        if (sb.Length != 12) return false;

        string hex = sb.ToString();
        mac = string.Join(":", Enumerable.Range(0, 6).Select(i => hex.Substring(i * 2, 2)));
        return true;
    }

    public static ConfigParseResult Parse(string[] lines)
    {
        var result = new ConfigParseResult();
        ActionKind? current = null;
        bool inUnknownSection = false;

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;

            var m = Regex.Match(line, @"^\[\s*(.+?)\s*\]$");
            if (m.Success)
            {
                string title = m.Groups[1].Value;
                if (TryParseKind(title, out var k))
                {
                    current = k;
                    inUnknownSection = false;
                }
                else
                {
                    current = null;
                    inUnknownSection = true;
                    result.Warnings.Add($"第 {i + 1} 行：未知分类 [{title}]，该段已忽略");
                }
                continue;
            }

            if (current == null)
            {
                if (!inUnknownSection)
                    result.Warnings.Add($"第 {i + 1} 行：不在有效分类下，已忽略: {line}");
                continue;
            }

            int bar = line.IndexOf('|');
            string macPart = (bar >= 0 ? line[..bar] : line).Trim();
            string param = bar >= 0 ? line[(bar + 1)..].Trim() : "";

            if (!TryNormalizeMac(macPart, out string mac))
            {
                result.Warnings.Add($"第 {i + 1} 行：MAC 格式无效，已忽略: {line}");
                continue;
            }

            bool needParam = current == ActionKind.ShowMessage || current == ActionKind.LaunchApp;
            result.Rules.Add(new Rule
            {
                Kind = current.Value,
                Mac = mac,
                Param = needParam ? param : "",
            });
        }

        return result;
    }

    public static void Save(string path, IEnumerable<Rule> rules)
    {
        var grouped = new Dictionary<ActionKind, List<Rule>>();
        foreach (var k in Enum.GetValues<ActionKind>()) grouped[k] = new List<Rule>();
        foreach (var r in rules) grouped[r.Kind].Add(r);

        var sb = new StringBuilder();
        sb.AppendLine("#############################");
        sb.AppendLine("########## 配置文件 ##########");
        sb.AppendLine("#############################");
        sb.AppendLine();

        void Section(string title, string fmt, ActionKind kind)
        {
            sb.AppendLine($"[{title}]");
            sb.AppendLine($"# 格式: {fmt}");

            foreach (var r in grouped[kind])
            {
                string p = (r.Param ?? "").Trim();
                if (kind == ActionKind.ShowMessage)
                {
                    sb.AppendLine($"{r.Mac} | {p}");
                }
                else if (kind == ActionKind.LaunchApp)
                {
                    if (p.Length > 0 && !(p.StartsWith("\"") && p.EndsWith("\"")))
                        p = "\"" + p + "\"";
                    sb.AppendLine($"{r.Mac} | {p}");
                }
                else
                {
                    sb.AppendLine(r.Mac);
                }
            }

            sb.AppendLine();
        }

        Section(TitleLock, "MAC地址", ActionKind.LockScreen);
        Section(TitleMute, "MAC地址", ActionKind.ToggleMute);
        Section(TitleMsg, "MAC地址 | 提示语", ActionKind.ShowMessage);
        Section(TitleLaunch, "MAC地址 | 应用程序路径 <复制全部内容：快捷方式-属性-目标(T)>", ActionKind.LaunchApp);

        string tmp = path + ".tmp";
        File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(true));
        File.Move(tmp, path, true);
    }
}

/// <summary>配置文件缓存：文件修改时间变化时自动重新加载，单个包收到时也不会因配置缺失而崩溃。</summary>
public sealed class ConfigStore
{
    private readonly string _path;
    private readonly object _sync = new();
    private List<Rule> _rules = new();
    private DateTime _lastWrite = DateTime.MinValue;
    private bool _loaded;

    public string Path => _path;

    public ConfigStore(string path)
    {
        _path = path;
    }

    public List<Rule> Snapshot()
    {
        ReloadIfChanged();
        lock (_sync) return _rules.ToList();
    }

    public int Count
    {
        get
        {
            ReloadIfChanged();
            lock (_sync) return _rules.Count;
        }
    }

    public void ForceReload()
    {
        lock (_sync)
        {
            _loaded = false;
            _lastWrite = DateTime.MinValue;
        }
        ReloadIfChanged();
    }

    private void ReloadIfChanged()
    {
        try
        {
            bool exists = File.Exists(_path);
            DateTime t = exists ? File.GetLastWriteTimeUtc(_path) : DateTime.MinValue;

            lock (_sync)
            {
                if (_loaded && t == _lastWrite) return;
            }

            var lines = exists ? File.ReadAllLines(_path) : Array.Empty<string>();
            var res = Config.Parse(lines);

            lock (_sync)
            {
                _rules = res.Rules;
                _lastWrite = t;
                _loaded = true;
            }

            if (!exists)
                Log.Warn($"配置文件不存在: {_path}（当前按 0 条规则运行）");
            else
                Log.Info($"配置已加载: {res.Rules.Count} 条有效规则" + (res.Warnings.Count > 0 ? $"，{res.Warnings.Count} 条警告" : ""));

            foreach (var w in res.Warnings) Log.Warn("配置: " + w);
        }
        catch (Exception ex)
        {
            Log.Error("读取配置失败", ex);
        }
    }
}