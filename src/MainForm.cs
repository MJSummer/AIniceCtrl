using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AIniceCtrl;

public sealed class MainForm : Form
{
    private const string HkcuRunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string HkcuRunValue = "AIniceCtrl";
    private const string AppVersion = "v1.0.2";
    private const string RuleHelpText =
        "A1–A5 仅用于演示配置格式，不是需要保留的实际规则。\r\n\r\n" +
        "控制锁屏：A1:B1:C1:D1:E1:F1\r\n" +
        "静音/恢复：A2:B2:C2:D2:E2:F2\r\n" +
        "弹出提示框：A3:B3:C3:D3:E3:F3 | 您已长时间使用电脑，请注意休息！\r\n" +
        "打开应用程序：A4:B4:C4:D4:E4:F4 | \"C:\\Program Files\\Tencent\\WeChat\\WeChat.exe\"\r\n" +
        "打开应用程序：A5:B5:C5:D5:E5:F5 | \"C:\\Program Files\\Tencent\\QQNT\\QQ.exe\"\r\n\r\n" +
        "实际使用时，请通过“抓取 MAC”获取设备地址，再选择动作并填写所需参数。";

    private readonly bool _startHidden;
    private readonly bool _runtime;
    private readonly ConfigStore _store;
    private readonly UserEngine _engine;
    private readonly NotifyIcon _tray;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly EventWaitHandle _showEvent;
    private readonly Thread _showListener;

    // 状态卡
    private Label _lblBigState;
    private FlatButton _btnPause;
    private FlatButton _btnDiagnostics;

    // 服务卡
    private Label _lblInstalled;
    private FlatButton _btnInstall;
    private FlatButton _btnUninstall;
    private FlatButton _btnLogs;
    private FlatButton _btnExit;

    // 规则卡
    private Label _lblRuleCount;
    private Label _lblDirty;
    private readonly ToolTip _ruleHelpTip = new()
    {
        AutoPopDelay = 30000,
        InitialDelay = 100,
        ReshowDelay = 50,
        ShowAlways = true,
        OwnerDraw = true, // 自己画白底黑字，避免跟随系统主题出现浅色字
    };
    private DataGridView _grid;
    private FlatButton _btnAdd;
    private FlatButton _btnDel;
    private FlatButton _btnCapture;
    private FlatButton _btnBrowse;
    private FlatButton _btnReload;
    private FlatButton _btnSave;

    // 日志卡
    private TextBox _txtLog;
    private AutoHideScrollBar _logScrollBar;

    private bool _loading;
    private bool _dirty;
    private bool _paused;
    private bool _exitArmed;
    private volatile bool _exiting;
    private string _lastLogText = "";

    public MainForm(bool startHidden, bool runtime = true)
    {
        _startHidden = startHidden;
        _runtime = runtime;
        Log.Init("user");

        _store = new ConfigStore(AppPaths.ConfigPath);
        _engine = new UserEngine(UserEngine.DefaultPort, _store, ExecuteRule);

        BuildUi();
        LoadRulesToGrid();
        RefreshStatus();
        RefreshLog();

        if (!runtime) return; // 仅渲染界面位图（--render-ui），不启动监听/托盘

        _tray = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "AIniceCtrl 米家控制电脑",
            Visible = true,
        };
        var menu = new ContextMenuStrip();
        menu.Items.Add("打开主界面", null, (_, _) => ShowFromTray());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => ExitApp());
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => ShowFromTray();

        // 单实例“喊出主界面”：后面的实例设置该事件，本进程收到后把窗口调出来
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEventName);
        _showListener = new Thread(ShowListenerLoop) { IsBackground = true, Name = "ShowSignal" };
        _showListener.Start();

        _engine.StatusChanged += OnEngineStatus;
        _engine.Start();
        Log.Info("界面程序已启动（用户层监听 127.0.0.1:61234）");

        _timer = new System.Windows.Forms.Timer { Interval = 1500 };
        _timer.Tick += (_, _) => { RefreshStatus(); RefreshLog(); };
        _timer.Start();
    }

    protected override bool ShowWithoutActivation => !_runtime;

    protected override void SetVisibleCore(bool value)
    {
        if (_startHidden && !IsHandleCreated)
        {
            CreateHandle();
            value = false;
        }
        base.SetVisibleCore(value);
    }

    // ---------------- 界面构建 ----------------

    private static FlatButton MakeButton(string text, int minLogicalWidth = 0)
    {
        var b = new FlatButton
        {
            Text = text,
            Font = Ui.Body,
            Height = Ui.S(32),
            AutoSize = false,
            Margin = Ui.Pad(0, 0, 8, 0),
        };
        int w = TextRenderer.MeasureText(text, Ui.Body).Width + Ui.S(24);
        b.Width = Math.Max(Ui.S(minLogicalWidth), w);
        b.MinimumSize = new Size(b.Width, Ui.S(32));
        return b;
    }

    private static FlowLayoutPanel CenteredRow(params Control[] controls)
    {
        var row = new FlowLayoutPanel
        {
            AutoSize = true,
            Anchor = AnchorStyles.None,
            WrapContents = false,
            BackColor = Theme.CardBg,
            Margin = Ui.Pad(0, 12, 0, 0),
        };
        for (int i = 0; i < controls.Length; i++)
        {
            var c = controls[i];
            c.Margin = new Padding(0, 0, i == controls.Length - 1 ? 0 : Ui.S(8), 0);
            row.Controls.Add(c);
        }
        return row;
    }

    private static Label MakeCardTitle(string text)
    {
        return new Label
        {
            Text = text,
            Font = Ui.Strong,
            ForeColor = Theme.TextPrimary,
            BackColor = Theme.CardBg,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = Ui.Pad(14, 0, 0, 0),
        };
    }

    private static Panel MakeDivider()
    {
        return new Panel
        {
            Dock = DockStyle.Fill,
            Height = Math.Max(1, Ui.S(1)),
            BackColor = Theme.Divider,
            Margin = Ui.Pad(0, 8, 0, 8),
        };
    }

    private void BuildUi()
    {
        Text = $"AIniceCtrl 米家控制电脑 {AppVersion}";
        ShowIcon = false;
        BackColor = Theme.PageBg;
        ForeColor = Theme.TextPrimary;
        Font = Ui.Body;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;

        var client = new Size(Ui.S(1000), Ui.S(528));
        ClientSize = client;
        var minOuter = SizeFromClientSize(client);
        var wa = Screen.PrimaryScreen.WorkingArea;
        MinimumSize = new Size(Math.Min(minOuter.Width, wa.Width), Math.Min(minOuter.Height, wa.Height));

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.PageBg,
            Padding = Ui.Pad(16),
            ColumnCount = 3,
            RowCount = 2,
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        // 上排两张卡按内容收紧（状态卡 164、服务卡 160 逻辑像素），把高度让给下方日志卡。
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, Ui.S(186)));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        // ---------- 左上 · 状态卡 ----------
        var statusCard = new CardPanel { Dock = DockStyle.Fill, Margin = Ui.Pad(0, 0, 12, 12) };
        var st = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, BackColor = Theme.CardBg, Margin = new Padding(0) };
        st.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        // 两行按钮行高固定 40、按钮垂直居中，与中间服务卡的 52/40/40 行高逐行对齐。
        st.RowStyles.Add(new RowStyle(SizeType.Absolute, Ui.S(52)));
        st.RowStyles.Add(new RowStyle(SizeType.Absolute, Ui.S(40)));
        st.RowStyles.Add(new RowStyle(SizeType.Absolute, Ui.S(40)));
        st.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _lblBigState = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = Ui.Big,
            ForeColor = Theme.TextPrimary,
            BackColor = Theme.CardBg,
            Text = "启动中",
            Margin = new Padding(0),
        };
        _btnPause = MakeButton("暂停监听", 96);
        _btnPause.Click += (_, _) => TogglePause();
        _btnDiagnostics = MakeButton("开始诊断", 96);
        _btnDiagnostics.Click += (_, _) => ShowDiagnostics();
        var statusBtns = CenteredRow(_btnPause, _btnDiagnostics);
        statusBtns.Margin = new Padding(0);

        _btnLogs = MakeButton("日志配置", 96);
        _btnLogs.Click += (_, _) => OpenLogs();
        _btnExit = MakeButton("退出程序", 96);
        _btnExit.Click += (_, _) => ExitClick();
        _btnExit.LostFocus += (_, _) => ResetExitArmed();
        var exitBtns = CenteredRow(_btnLogs, _btnExit);
        exitBtns.Margin = new Padding(0);

        st.Controls.Add(_lblBigState, 0, 0);
        st.Controls.Add(statusBtns, 0, 1);
        st.Controls.Add(exitBtns, 0, 2);
        statusCard.Controls.Add(st);

        // ---------- 中上 · 服务卡 ----------
        var svcCard = new CardPanel { Dock = DockStyle.Fill, Margin = Ui.Pad(0, 0, 12, 12) };
        var sv = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, BackColor = Theme.CardBg, Margin = new Padding(0) };
        sv.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        sv.RowStyles.Add(new RowStyle(SizeType.Absolute, Ui.S(52)));
        sv.RowStyles.Add(new RowStyle(SizeType.Absolute, Ui.S(40)));
        sv.RowStyles.Add(new RowStyle(SizeType.Absolute, Ui.S(40)));
        sv.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _lblInstalled = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = Ui.Big,
            ForeColor = Theme.TextPrimary,
            BackColor = Theme.CardBg,
            Text = "查询中",
            Margin = new Padding(0),
        };

        _btnInstall = MakeButton("安装 / 更新服务");
        _btnInstall.Dock = DockStyle.Fill;
        _btnInstall.Margin = Ui.Pad(0, 4, 0, 4);
        _btnInstall.Click += (_, _) => InstallClick();

        _btnUninstall = MakeButton("卸载服务");
        _btnUninstall.Dock = DockStyle.Fill;
        _btnUninstall.Margin = Ui.Pad(0, 4, 0, 4);
        _btnUninstall.Click += (_, _) => UninstallClick();

        sv.Controls.Add(_lblInstalled, 0, 0);
        sv.Controls.Add(_btnInstall, 0, 1);
        sv.Controls.Add(_btnUninstall, 0, 2);
        svcCard.Controls.Add(sv);

        // ---------- 右 · 规则卡（跨两行） ----------
        var rulesCard = new CardPanel { Dock = DockStyle.Fill, Margin = new Padding(0) };
        var rt = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, BackColor = Theme.CardBg, Margin = new Padding(0) };
        rt.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        rt.RowStyles.Add(new RowStyle(SizeType.Absolute, Ui.S(34)));
        rt.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rt.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        rt.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rt.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1, BackColor = Theme.CardBg, Margin = new Padding(0) };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _lblRuleCount = new Label
        {
            Text = "0 条",
            Font = Ui.Small,
            ForeColor = Theme.TextSecondary,
            BackColor = Theme.CardBg,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = Ui.Pad(8, 0, 0, 0),
        };
        var lblRuleHelp = new Label
        {
            Text = "?",
            Font = Ui.Small,
            ForeColor = Theme.TextSecondary,
            BackColor = Theme.CardBg,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = Ui.Pad(8, 0, 0, 0),
        };
        _ruleHelpTip.SetToolTip(lblRuleHelp, RuleHelpText);
        _ruleHelpTip.Popup += OnRuleTipPopup;
        _ruleHelpTip.Draw += OnRuleTipDraw;
        _lblDirty = new Label
        {
            Text = "已保存",
            Font = Ui.Small,
            ForeColor = Theme.TextSecondary,
            BackColor = Theme.CardBg,
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Margin = Ui.Pad(0, 0, 8, 0),
        };
        header.Controls.Add(MakeCardTitle("规则"), 0, 0);
        header.Controls.Add(_lblRuleCount, 1, 0);
        header.Controls.Add(lblRuleHelp, 2, 0);
        header.Controls.Add(_lblDirty, 4, 0);

        _grid = BuildGrid();

        _btnAdd = MakeButton("添加规则");
        _btnAdd.Click += (_, _) => AddRule();
        _btnDel = MakeButton("删除选中");
        _btnDel.Click += (_, _) => DeleteSelected();
        _btnCapture = MakeButton("抓取 MAC");
        _btnCapture.Click += (_, _) => CaptureMac();
        _btnBrowse = MakeButton("选择程序");
        _btnBrowse.Click += (_, _) => BrowseProgram();
        _btnReload = MakeButton("撤回编辑");
        _btnReload.Click += (_, _) => RevertEdits();
        _btnSave = MakeButton("保存配置");
        _btnSave.Click += (_, _) => SaveRules();

        int ruleButtonWidth = _btnCapture.Width;
        foreach (var button in new[] { _btnAdd, _btnDel, _btnCapture, _btnBrowse, _btnReload, _btnSave })
        {
            button.Kind = FlatButtonKind.WinUiDefault;
            button.Width = ruleButtonWidth;
            button.MinimumSize = new Size(ruleButtonWidth, Ui.S(32));
        }

        var toolsA = CenteredRow(_btnAdd, _btnDel, _btnCapture);
        toolsA.Margin = Ui.Pad(0, 14, 0, 0);
        var toolsB = CenteredRow(_btnBrowse, _btnReload, _btnSave);
        toolsB.Margin = Ui.Pad(0, 8, 0, 0);

        rt.Controls.Add(header, 0, 0);
        rt.Controls.Add(MakeDivider(), 0, 1);
        rt.Controls.Add(_grid, 0, 2);
        rt.Controls.Add(toolsA, 0, 3);
        rt.Controls.Add(toolsB, 0, 4);
        rulesCard.Controls.Add(rt);

        // ---------- 左下 · 日志卡（跨两列） ----------
        var logCard = new CardPanel { Dock = DockStyle.Fill, Margin = Ui.Pad(0, 0, 12, 0) };
        var lt = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = Theme.CardBg, Margin = new Padding(0) };
        lt.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        lt.RowStyles.Add(new RowStyle(SizeType.Absolute, Ui.S(34)));
        lt.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        lt.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var logHeader = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Theme.CardBg, Margin = new Padding(0) };
        logHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        logHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        logHeader.Controls.Add(MakeCardTitle("日志"), 0, 0);

        var logBody = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.CardBg,
            Margin = Ui.Pad(0, 8, 0, 0),
        };
        _txtLog = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            ScrollBars = ScrollBars.None,
            WordWrap = true,
            TabStop = false,
            BackColor = Theme.CardBg,
            ForeColor = Theme.TextSecondary,
            Font = Ui.Small,
            Margin = new Padding(0),
        };
        _logScrollBar = new AutoHideScrollBar(_txtLog)
        {
            Anchor = AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom,
        };
        logBody.Controls.Add(_txtLog);
        logBody.Controls.Add(_logScrollBar);

        void PlaceLogScrollBar()
        {
            _logScrollBar.Bounds = new Rectangle(
                Math.Max(0, logBody.ClientSize.Width - Ui.S(8)), 0,
                Ui.S(8), logBody.ClientSize.Height);
            _logScrollBar.BringToFront();
        }
        logBody.Resize += (_, _) => PlaceLogScrollBar();
        PlaceLogScrollBar();

        lt.Controls.Add(logHeader, 0, 0);
        lt.Controls.Add(MakeDivider(), 0, 1);
        lt.Controls.Add(logBody, 0, 2);
        logCard.Controls.Add(lt);

        root.Controls.Add(statusCard, 0, 0);
        root.Controls.Add(svcCard, 1, 0);
        root.Controls.Add(rulesCard, 2, 0);
        root.SetRowSpan(rulesCard, 2);
        root.Controls.Add(logCard, 0, 1);
        root.SetColumnSpan(logCard, 2);

        Controls.Add(root);
    }

    // 规则帮助提示：白底黑字（自绘），宽度上限 460 逻辑像素
    private void OnRuleTipPopup(object sender, PopupEventArgs e)
    {
        int maxWidth = Ui.S(460);
        var size = TextRenderer.MeasureText(RuleHelpText, Ui.Small,
            new Size(maxWidth, int.MaxValue), TextFormatFlags.WordBreak);
        e.ToolTipSize = new Size(
            Math.Min(size.Width + Ui.S(14), Ui.S(474)),
            size.Height + Ui.S(10));
    }

    private void OnRuleTipDraw(object sender, DrawToolTipEventArgs e)
    {
        e.Graphics.FillRectangle(Brushes.White, e.Bounds);
        var textRect = new Rectangle(
            e.Bounds.X + Ui.S(7), e.Bounds.Y + Ui.S(5),
            Math.Max(1, e.Bounds.Width - Ui.S(14)), Math.Max(1, e.Bounds.Height - Ui.S(10)));
        TextRenderer.DrawText(e.Graphics, e.ToolTipText, Ui.Small, textRect, Color.Black,
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        using var pen = new Pen(Theme.ButtonBorder);
        e.Graphics.DrawRectangle(pen, new Rectangle(e.Bounds.X, e.Bounds.Y, e.Bounds.Width - 1, e.Bounds.Height - 1));
    }

    private DataGridView BuildGrid()
    {
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            AllowUserToResizeColumns = false,
            AllowUserToOrderColumns = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            BackgroundColor = Theme.CardBg,
            BorderStyle = BorderStyle.None,
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
            ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
            GridColor = Theme.GridDivider,
            EnableHeadersVisualStyles = false,
            EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2,
            AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None,
            ColumnHeadersHeight = Ui.S(34),
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
            ShowCellToolTips = false,
            Margin = new Padding(0),
        };
        grid.RowTemplate.Height = Ui.S(34);

        grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.CardBg,
            ForeColor = Theme.TextSecondary,
            SelectionBackColor = Theme.CardBg,
            SelectionForeColor = Theme.TextSecondary,
            Font = Ui.Small,
            Alignment = DataGridViewContentAlignment.MiddleLeft,
            Padding = Ui.Pad(10, 0, 0, 0),
        };
        grid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.CardBg,
            ForeColor = Theme.TextPrimary,
            SelectionBackColor = Theme.SelectionBg,
            SelectionForeColor = Theme.TextPrimary,
            Font = Ui.Body,
            Alignment = DataGridViewContentAlignment.MiddleLeft,
            Padding = Ui.Pad(8, 0, 0, 0),
        };

        var colKind = new DataGridViewComboBoxColumn
        {
            Name = "kind",
            HeaderText = "动作",
            Width = Ui.S(134),
            FlatStyle = FlatStyle.Flat,
            DisplayStyle = DataGridViewComboBoxDisplayStyle.DropDownButton,
        };
        foreach (var t in Config.AllTitles) colKind.Items.Add(t);

        var colMac = new DataGridViewTextBoxColumn
        {
            Name = "mac",
            HeaderText = "MAC 地址",
            Width = Ui.S(164),
        };

        var colParam = new DataGridViewTextBoxColumn
        {
            Name = "param",
            HeaderText = "参数",
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
        };

        grid.Columns.AddRange(new DataGridViewColumn[] { colKind, colMac, colParam });

        grid.CellValueChanged += (_, _) => { if (!_loading) SetDirty(true); };
        grid.RowsAdded += (_, _) => { if (!_loading) SetDirty(true); };
        grid.RowsRemoved += (_, _) => { if (!_loading) SetDirty(true); };
        // 文字列单击只选中，双击 / F2 / 直接打字才进入编辑；动作列单击就展开下拉，符合下拉框的直觉。
        grid.CellClick += (_, e) =>
        {
            if (e.RowIndex < 0 || grid.IsCurrentCellInEditMode) return;
            if (grid.Columns[e.ColumnIndex] is DataGridViewComboBoxColumn) grid.BeginEdit(true);
        };
        grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (grid.IsCurrentCellDirty && grid.CurrentCell is DataGridViewComboBoxCell)
                grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        grid.DataError += (_, e) => { e.ThrowException = false; };

        return grid;
    }

    // ---------------- 状态 / 日志 ----------------

    private void OnEngineStatus()
    {
        if (IsDisposed) return;
        try
        {
            if (IsHandleCreated) BeginInvoke(new Action(RefreshStatus));
        }
        catch { }
    }

    private void SetDirty(bool dirty)
    {
        _dirty = dirty;
        _lblDirty.Text = dirty ? "未保存" : "已保存";
    }

    private void RefreshStatus()
    {
        var st = ServiceCtl.QueryState(out _);

        // 中间卡的大字直接反映系统服务是否在跑（取消原来的"已安装/未安装"）。
        string instText = st == ServiceState.Running ? "运行中" : "未运行";
        if (_lblInstalled.Text != instText) _lblInstalled.Text = instText;

        string us = _engine.Status;
        string big;
        if (_paused) big = "未监听";
        else if (us.StartsWith("监听中")) big = "监听中";
        else if (us.StartsWith("监听异常")) big = "监听异常";
        else big = "启动中";
        if (_lblBigState.Text != big) _lblBigState.Text = big;

        string pauseText = _paused ? "启动监听" : "暂停监听";
        if (_btnPause.Text != pauseText) _btnPause.Text = pauseText;
        _btnPause.Kind = _paused ? FlatButtonKind.Accent : FlatButtonKind.WinUiDefault;

        string ruleCount = $"{_store.Count} 条";
        if (_lblRuleCount.Text != ruleCount) _lblRuleCount.Text = ruleCount;
    }

    private void RefreshLog()
    {
        if (_txtLog == null || _txtLog.IsDisposed) return;
        try
        {
            string userDir = Log.LogDir ?? Path.Combine(AppPaths.ExeDir, "logs");
            // 服务层跑在 SYSTEM，日志写在服务目录旁；用户层写在 %LOCALAPPDATA%。
            string serviceLog = Path.Combine(AppPaths.ServiceLogDir, "service.log");

            var sb = new StringBuilder();
            sb.AppendLine(ReadTail(serviceLog, 50));
            sb.AppendLine(ReadTail(Path.Combine(userDir, "user.log"), 50));

            string text = sb.ToString();
            if (text == _lastLogText || _txtLog.Text == text) return;

            _lastLogText = text;
            _txtLog.Text = text;
            _txtLog.SelectionStart = _txtLog.TextLength;
            _txtLog.ScrollToCaret();
            _logScrollBar?.Sync();
        }
        catch { }
    }

    private static string ReadTail(string path, int maxLines)
    {
        try
        {
            if (!File.Exists(path)) return "（暂无日志）";

            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            var lines = new List<string>();
            string line;
            while ((line = sr.ReadLine()) != null)
            {
                lines.Add(line);
                if (lines.Count > maxLines * 2) lines.RemoveRange(0, lines.Count - maxLines);
            }
            if (lines.Count > maxLines) lines.RemoveRange(0, lines.Count - maxLines);
            return string.Join(Environment.NewLine, lines);
        }
        catch (Exception ex)
        {
            return "（读取失败: " + ex.Message + "）";
        }
    }

    private void TogglePause()
    {
        if (_paused)
        {
            _paused = false;
            _engine.Start();
        }
        else
        {
            _paused = true;
            _engine.Stop();
        }
        RefreshStatus();
    }

    private void ShowDiagnostics()
    {
        StartElevated("--diagnostics");
    }

    // ---------------- 规则操作 ----------------

    private void LoadRulesToGrid()
    {
        _loading = true;
        try
        {
            _grid.Rows.Clear();
            foreach (var r in _store.Snapshot())
                _grid.Rows.Add(r.KindTitle, r.Mac, r.Param);
        }
        finally
        {
            _loading = false;
        }
        SetDirty(false);
    }

    private void AddRule()
    {
        _loading = true;
        int idx;
        try
        {
            idx = _grid.Rows.Add(Config.TitleLock, "", "");
        }
        finally
        {
            _loading = false;
        }
        SetDirty(true);
        _grid.ClearSelection();
        _grid.Rows[idx].Selected = true;
        _grid.CurrentCell = _grid.Rows[idx].Cells[1];
        _grid.BeginEdit(true);
    }

    private void DeleteSelected()
    {
        if (_grid.SelectedRows.Count == 0) return;
        foreach (DataGridViewRow row in _grid.SelectedRows)
        {
            if (!row.IsNewRow) _grid.Rows.Remove(row);
        }
    }

    private void BrowseProgram()
    {
        if (_grid.CurrentRow == null) return;

        _grid.CurrentRow.Cells[0].Value = Config.TitleLaunch;

        using var ofd = new OpenFileDialog
        {
            Title = "选择程序",
            Filter = "应用程序 (*.exe)|*.exe|所有文件 (*.*)|*.*",
            CheckFileExists = true,
        };
        if (ofd.ShowDialog(this) == DialogResult.OK)
        {
            _grid.CurrentRow.Cells[2].Value = "\"" + ofd.FileName + "\"";
            SetDirty(true);
        }
    }

    private void CaptureMac()
    {
        using var dlg = new MacCaptureForm();
        if (dlg.ShowDialog(this) != DialogResult.OK || string.IsNullOrEmpty(dlg.SelectedMac)) return;

        var row = _grid.CurrentRow;
        if (row == null)
        {
            _loading = true;
            int idx;
            try
            {
                idx = _grid.Rows.Add(Config.TitleLock, dlg.SelectedMac, "");
            }
            finally
            {
                _loading = false;
            }
            _grid.ClearSelection();
            _grid.Rows[idx].Selected = true;
        }
        else
        {
            row.Cells[1].Value = dlg.SelectedMac;
        }
        SetDirty(true);
        Log.Info($"抓取到 MAC 并填入规则: {dlg.SelectedMac}");
    }

    private void SaveRules()
    {
        _grid.EndEdit();

        var list = new List<Rule>();
        for (int i = 0; i < _grid.Rows.Count; i++)
        {
            var row = _grid.Rows[i];
            if (row.IsNewRow) continue;

            string kindTitle = Convert.ToString(row.Cells[0].Value) ?? "";
            if (!Config.TryParseKind(kindTitle, out var kind))
            {
                FailSave($"第 {i + 1} 行：请选择动作类型。");
                return;
            }

            string macRaw = Convert.ToString(row.Cells[1].Value) ?? "";
            if (!Config.TryNormalizeMac(macRaw, out string mac))
            {
                FailSave($"第 {i + 1} 行：MAC 地址无效：{macRaw}");
                return;
            }

            string param = (Convert.ToString(row.Cells[2].Value) ?? "").Trim();
            if (kind == ActionKind.LaunchApp && param.Length == 0)
            {
                FailSave($"第 {i + 1} 行：请选择程序。");
                return;
            }
            if (kind == ActionKind.ShowMessage && param.Length == 0)
            {
                FailSave($"第 {i + 1} 行：请填写提示语。");
                return;
            }
            if (kind != ActionKind.ShowMessage && kind != ActionKind.LaunchApp) param = "";

            list.Add(new Rule { Kind = kind, Mac = mac, Param = param });
        }

        try
        {
            Config.Save(AppPaths.ConfigPath, list);
            Log.Info($"已保存配置: {list.Count} 条规则");
            _store.ForceReload();
            LoadRulesToGrid();
            RefreshStatus();
            RefreshLog();
        }
        catch (Exception ex)
        {
            Log.Error("保存配置失败", ex);
            FailSave("保存失败：" + ex.Message);
        }
    }

    private void FailSave(string msg)
    {
        MessageBox.Show(this, msg, "保存配置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void RevertEdits()
    {
        if (_dirty)
        {
            var ans = MessageBox.Show(this, "放弃未保存的修改？", "撤回编辑",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (ans != DialogResult.Yes) return;
        }

        _store.ForceReload();
        LoadRulesToGrid();
        RefreshStatus();
    }

    // ---------------- 动作执行（用户层线程回调） ----------------

    private void ExecuteRule(Rule r)
    {
        IntPtr h = IntPtr.Zero;
        if (IsHandleCreated)
        {
            try { h = Handle; } catch { }
        }
        Actions.Execute(r, h);
    }

    // ---------------- 服务 / 退出 ----------------

    private void InstallClick()
    {
        var ans = MessageBox.Show(this, "确定安装或更新自启服务？", "安装 / 更新服务",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (ans != DialogResult.Yes) return;

        try { SetHkcuAutoStart(); }
        catch (Exception ex) { Log.Error("设置登录自启失败", ex); }

        StartElevated("--install");
    }

    private void UninstallClick()
    {
        var ans = MessageBox.Show(this, "确定卸载自启服务？", "卸载服务",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (ans != DialogResult.Yes) return;

        try { RemoveHkcuAutoStart(); }
        catch (Exception ex) { Log.Error("移除登录自启失败", ex); }

        StartElevated("--uninstall");
    }

    private void StartElevated(string arg)
    {
        try
        {
            var psi = new ProcessStartInfo(AppPaths.ExePath, arg)
            {
                UseShellExecute = true,
                Verb = "runas",
            };
            Process.Start(psi);
            Log.Info($"已请求以管理员身份运行: {arg}");
        }
        catch (Exception ex)
        {
            Log.Error($"启动管理员进程失败（可能取消了 UAC）: {arg}", ex);
            MessageBox.Show(this, "未获得管理员权限。", "AIniceCtrl",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private static void SetHkcuAutoStart()
    {
        using var key = Registry.CurrentUser.OpenSubKey(HkcuRunPath, true);
        key?.SetValue(HkcuRunValue, $"\"{AppPaths.ExePath}\" --tray");
    }

    private static void RemoveHkcuAutoStart()
    {
        using var key = Registry.CurrentUser.OpenSubKey(HkcuRunPath, true);
        key?.DeleteValue(HkcuRunValue, false);
    }

    private void OpenLogs()
    {
        try
        {
            // 打开数据目录（%LOCALAPPDATA%\AIniceCtrl），里面是 Config.txt 和 logs
            string dir = AppPaths.DataDir ?? Log.LogDir;
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error("打开日志配置目录失败", ex);
        }
    }

    private void ExitClick()
    {
        if (!_exitArmed)
        {
            _exitArmed = true;
            _btnExit.Kind = FlatButtonKind.Danger;
            _btnExit.Text = "确认退出";
            return;
        }
        ExitApp();
    }

    private void ResetExitArmed()
    {
        if (!_exitArmed) return;
        _exitArmed = false;
        _btnExit.Kind = FlatButtonKind.WinUiDefault;
        _btnExit.Text = "退出程序";
    }

    // ---------------- 托盘 / 关闭 ----------------

    private void ShowListenerLoop()
    {
        try
        {
            while (!_exiting)
            {
                if (!_showEvent.WaitOne(500)) continue;
                if (IsDisposed) break;
                try { BeginInvoke(new Action(ShowFromTray)); } catch { }
            }
        }
        catch (ObjectDisposedException) { }
    }

    private void HideToTray()
    {
        Hide();
        ShowInTaskbar = false;
    }

    private void ShowFromTray()
    {
        ShowInTaskbar = true;
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
        RefreshStatus();
        RefreshLog();
    }

    private void ExitApp()
    {
        _exiting = true;
        _timer.Stop();
        _engine.Stop();
        if (_tray != null) _tray.Visible = false;
        Close();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        RefreshStatus();
        RefreshLog();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_runtime && !_exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }
        _exiting = true;
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        try { _timer?.Stop(); } catch { }
        try { _engine?.Stop(); } catch { }
        try { _showEvent?.Dispose(); } catch { }
        _ruleHelpTip.Dispose();
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        base.OnFormClosed(e);
    }
}