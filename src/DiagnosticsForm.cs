using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace AIniceCtrl;

/// <summary>运行内嵌在 exe 里的异常问题检测脚本，并显示完整输出。</summary>
public sealed class DiagnosticsForm : Form
{
    private const string ScriptResourceName = "AIniceCtrl.Diagnostics.ps1";
    private const string ScriptFileName = "Diagnostics.ps1";

    private readonly Label _lblState;
    private readonly TextBox _txt;
    private readonly FlatButton _btnCopy;
    private readonly FlatButton _btnClose;

    public bool Success { get; private set; }

    public static int Run()
    {
        Ui.Init();
        using var f = new DiagnosticsForm();
        Application.Run(f);
        return f.Success ? 0 : 1;
    }

    public DiagnosticsForm()
    {
        Text = "AIniceCtrl — 异常问题检测";
        ShowIcon = false;
        BackColor = Theme.PageBg;
        ForeColor = Theme.TextPrimary;
        Font = Ui.Body;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(Ui.S(720), Ui.S(440));

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.PageBg,
            Padding = Ui.Pad(16),
            ColumnCount = 1,
            RowCount = 1,
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var card = new CardPanel { Dock = DockStyle.Fill, Margin = new Padding(0) };
        var inner = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            BackColor = Theme.CardBg,
            Margin = new Padding(0),
        };
        inner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        inner.RowStyles.Add(new RowStyle(SizeType.Absolute, Ui.S(52)));
        inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        inner.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _lblState = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = Ui.Big,
            ForeColor = Theme.TextPrimary,
            BackColor = Theme.CardBg,
            Text = "正在诊断",
            Margin = new Padding(0),
        };

        var divider = new Panel
        {
            Dock = DockStyle.Fill,
            Height = Math.Max(1, Ui.S(1)),
            BackColor = Theme.Divider,
            Margin = Ui.Pad(0, 8, 0, 8),
        };

        _txt = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = true,
            TabStop = false,
            BackColor = Theme.CardBg,
            ForeColor = Theme.TextSecondary,
            Font = Ui.Small,
            Margin = Ui.Pad(0, 4, 0, 0),
        };

        _btnCopy = new FlatButton
        {
            Text = "复制全部",
            Font = Ui.Body,
            Height = Ui.S(32),
            Width = Ui.S(96),
            AutoSize = false,
            Enabled = false,
            Margin = Ui.Pad(0, 0, 8, 0),
        };
        _btnCopy.Click += (_, _) => CopyAll();

        _btnClose = new FlatButton
        {
            Text = "请稍候",
            Font = Ui.Body,
            Height = Ui.S(32),
            Width = Ui.S(96),
            AutoSize = false,
            Enabled = false,
            Margin = new Padding(0),
        };
        _btnClose.Click += (_, _) => Close();

        var bottom = new FlowLayoutPanel
        {
            AutoSize = true,
            Anchor = AnchorStyles.None,
            WrapContents = false,
            BackColor = Theme.CardBg,
            Margin = Ui.Pad(0, 14, 0, 0),
        };
        bottom.Controls.AddRange(new Control[] { _btnCopy, _btnClose });

        inner.Controls.Add(_lblState, 0, 0);
        inner.Controls.Add(divider, 0, 1);
        inner.Controls.Add(_txt, 0, 2);
        inner.Controls.Add(bottom, 0, 3);
        card.Controls.Add(inner);
        root.Controls.Add(card, 0, 0);
        Controls.Add(root);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        var t = new Thread(RunDiagnostics) { IsBackground = true, Name = "DiagnosticsWorker" };
        t.Start();
    }

    /// <summary>把内嵌的诊断脚本释放到临时目录（exe 单文件自带，不依赖同目录的文件）。</summary>
    private static string ExtractScript()
    {
        var asm = typeof(DiagnosticsForm).Assembly;
        using var stream = asm.GetManifestResourceStream(ScriptResourceName)
            ?? throw new InvalidOperationException("程序内未找到内嵌诊断脚本：" + ScriptResourceName);

        string dir = Path.Combine(Path.GetTempPath(), "AIniceCtrl");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, ScriptFileName);
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        stream.CopyTo(fs);
        return path;
    }

    private static string PowerShellPath()
    {
        string sys = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
            "WindowsPowerShell", "v1.0", "powershell.exe");
        return File.Exists(sys) ? sys : "powershell.exe";
    }

    private void RunDiagnostics()
    {
        bool ok = false;
        try
        {
            string scriptPath = ExtractScript();

            AppendLine("正在运行内嵌诊断脚本：" + scriptPath);
            AppendLine(new string('=', 78));

            var psi = new ProcessStartInfo
            {
                FileName = PowerShellPath(),
                Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };

            using var process = new Process { StartInfo = psi };
            process.OutputDataReceived += (_, e) => { if (e.Data != null) AppendLine(e.Data); };
            process.ErrorDataReceived += (_, e) => { if (e.Data != null) AppendLine(e.Data); };
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            process.StandardInput.Close();
            process.WaitForExit();

            ok = process.ExitCode == 0;
            AppendLine(new string('=', 78));
            AppendLine($"诊断已结束，退出代码：{process.ExitCode}");
        }
        catch (Exception ex)
        {
            AppendLine("运行诊断脚本失败：" + ex.Message);
        }

        Success = ok;
        Finish(ok);
    }

    private void CopyAll()
    {
        if (_txt.TextLength == 0) return;
        try
        {
            Clipboard.SetText(_txt.Text);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "复制失败：" + ex.Message, "复制全部",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void AppendLine(string text)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action<string>(AppendLine), text); } catch { }
            return;
        }

        _txt.AppendText(text + "\r\n");
        _txt.SelectionStart = _txt.TextLength;
        _txt.ScrollToCaret();
    }

    private void Finish(bool ok)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action<bool>(Finish), ok); } catch { }
            return;
        }

        _lblState.Text = ok ? "诊断完成" : "诊断失败";
        _btnCopy.Enabled = _txt.TextLength > 0;
        _btnClose.Text = "关闭";
        _btnClose.Enabled = true;
        _btnClose.Focus();
    }
}
