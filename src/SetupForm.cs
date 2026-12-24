using System.Drawing;
using System.Windows.Forms;

namespace AIniceCtrl;

/// <summary>以管理员身份运行的安装/卸载进度窗口（--install / --uninstall）。</summary>
public sealed class SetupForm : Form
{
    private readonly bool _install;
    private readonly Label _lblState;
    private readonly TextBox _txt;
    private readonly FlatButton _btnCopy;
    private readonly FlatButton _btnClose;

    public bool Success { get; private set; }

    public static int Run(bool install)
    {
        Ui.Init();
        Log.Init("setup");
        if (AppPaths.ConfigPath == null)
        {
            MessageBox.Show(AppPaths.ResolveError, "AIniceCtrl", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 2;
        }
        using var f = new SetupForm(install);
        Application.Run(f);
        return f.Success ? 0 : 1;
    }

    private SetupForm(bool install)
    {
        _install = install;

        Text = install ? "AIniceCtrl — 安装自启服务" : "AIniceCtrl — 卸载自启服务";
        ShowIcon = false;
        BackColor = Theme.PageBg;
        ForeColor = Theme.TextPrimary;
        Font = Ui.Body;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(Ui.S(720), Ui.S(420));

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
            Text = install ? "正在安装" : "正在卸载",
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
        var closeRow = new FlowLayoutPanel
        {
            AutoSize = true,
            Anchor = AnchorStyles.None,
            WrapContents = false,
            BackColor = Theme.CardBg,
            Margin = Ui.Pad(0, 14, 0, 0),
        };
        closeRow.Controls.AddRange(new Control[] { _btnCopy, _btnClose });

        inner.Controls.Add(_lblState, 0, 0);
        inner.Controls.Add(divider, 0, 1);
        inner.Controls.Add(_txt, 0, 2);
        inner.Controls.Add(closeRow, 0, 3);
        card.Controls.Add(inner);
        root.Controls.Add(card, 0, 0);
        Controls.Add(root);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        var t = new Thread(() =>
        {
            bool ok = false;
            try
            {
                ok = _install ? InstallOps.Install(AppPaths.ExePath, AppendLog) : InstallOps.Uninstall(AppendLog);
            }
            catch (Exception ex)
            {
                AppendLog("发生未预期异常: " + ex);
                ok = false;
            }
            Success = ok;
            Finish(ok);
        })
        { IsBackground = true, Name = "SetupWorker" };
        t.Start();
    }

    private void AppendLog(string msg)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action<string>(AppendLog), msg); } catch { }
            return;
        }

        Log.Info(msg);
        _txt.AppendText($"[{DateTime.Now:HH:mm:ss}] {msg}\r\n");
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

        _lblState.Text = ok
            ? (_install ? "安装完成" : "卸载完成")
            : (_install ? "安装失败" : "卸载失败");
        _btnCopy.Enabled = _txt.TextLength > 0;
        _btnClose.Text = "关闭";
        _btnClose.Enabled = true;
        _btnClose.Focus();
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
}