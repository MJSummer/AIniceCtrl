using System.Diagnostics;
using System.Drawing;
using System.Net;
using System.Net.Sockets;
using System.Windows.Forms;

namespace AIniceCtrl;

/// <summary>监听 UDP 7，抓取米家设备广播的 WoL 魔术包并显示 MAC（替代“获取MAC地址”脚本）。</summary>
public sealed class MacCaptureForm : Form
{
    private sealed class Item
    {
        public string Mac;
        public string Display;
        public override string ToString() => Display;
    }

    private readonly Label _lblState;
    private readonly ListBox _list;
    private readonly FlatButton _btnCopy;
    private readonly FlatButton _btnUse;
    private readonly FlatButton _btnClose;

    private volatile bool _stop;
    private Thread _thread;
    private string _lastMac = "";
    private long _lastTs;

    public string SelectedMac { get; private set; }

    public MacCaptureForm()
    {
        Text = "抓取 MAC";
        ShowIcon = false;
        BackColor = Theme.PageBg;
        ForeColor = Theme.TextPrimary;
        Font = Ui.Body;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(Ui.S(560), Ui.S(400));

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
            Text = "等待广播",
            Margin = new Padding(0),
        };

        var divider = new Panel
        {
            Dock = DockStyle.Fill,
            Height = Math.Max(1, Ui.S(1)),
            BackColor = Theme.Divider,
            Margin = Ui.Pad(0, 8, 0, 8),
        };

        _list = new ListBox
        {
            Dock = DockStyle.Fill,
            IntegralHeight = false,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.CardBg,
            ForeColor = Theme.TextPrimary,
            Font = Ui.Body,
            Margin = new Padding(0),
        };

        int bw = Ui.S(96), bh = Ui.S(32);
        _btnCopy = new FlatButton { Text = "复制", Font = Ui.Body, Height = bh, Width = bw, AutoSize = false, Enabled = false };
        _btnUse = new FlatButton { Text = "填入规则", Font = Ui.Body, Height = bh, Width = bw, AutoSize = false, Enabled = false };
        _btnClose = new FlatButton { Text = "关闭", Font = Ui.Body, Height = bh, Width = bw, AutoSize = false };

        var bottom = new FlowLayoutPanel
        {
            AutoSize = true,
            Anchor = AnchorStyles.None,
            WrapContents = false,
            BackColor = Theme.CardBg,
            Margin = Ui.Pad(0, 14, 0, 0),
        };
        _btnCopy.Margin = Ui.Pad(0, 0, 8, 0);
        _btnUse.Margin = Ui.Pad(0, 0, 8, 0);
        _btnClose.Margin = new Padding(0);
        bottom.Controls.AddRange(new Control[] { _btnCopy, _btnUse, _btnClose });

        inner.Controls.Add(_lblState, 0, 0);
        inner.Controls.Add(divider, 0, 1);
        inner.Controls.Add(_list, 0, 2);
        inner.Controls.Add(bottom, 0, 3);
        card.Controls.Add(inner);
        root.Controls.Add(card, 0, 0);
        Controls.Add(root);

        _list.SelectedIndexChanged += (_, _) =>
        {
            bool has = _list.SelectedItem != null;
            _btnCopy.Enabled = has;
            _btnUse.Enabled = has;
        };
        _list.DoubleClick += (_, _) => UseSelected();
        _btnCopy.Click += (_, _) => CopySelected();
        _btnUse.Click += (_, _) => UseSelected();
        _btnClose.Click += (_, _) => Close();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _thread = new Thread(ReceiveLoop) { IsBackground = true, Name = "MacCapture" };
        _thread.Start();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _stop = true;
        try { _thread?.Join(1500); } catch { }
        base.OnFormClosed(e);
    }

    private void ReceiveLoop()
    {
        try
        {
            using var sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            sock.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            sock.EnableBroadcast = true;
            sock.ReceiveTimeout = 400;
            sock.Bind(new IPEndPoint(IPAddress.Any, 7));

            var buf = new byte[2048];
            while (!_stop)
            {
                int n;
                try
                {
                    n = sock.Receive(buf);
                }
                catch (SocketException sx) when (sx.SocketErrorCode == SocketError.TimedOut || sx.SocketErrorCode == SocketError.WouldBlock)
                {
                    continue;
                }

                if (!Wol.TryParseMagic(buf, n, out string macColon, out _))
                    continue;

                long now = Stopwatch.GetTimestamp();
                double ms = (now - _lastTs) * 1000.0 / Stopwatch.Frequency;
                if (macColon == _lastMac && ms < 1000)
                    continue;
                _lastMac = macColon;
                _lastTs = now;

                var item = new Item
                {
                    Mac = macColon,
                    Display = $"{DateTime.Now:HH:mm:ss}    {macColon}",
                };

                if (!IsDisposed && IsHandleCreated)
                {
                    try
                    {
                        BeginInvoke(new Action(() =>
                        {
                            if (IsDisposed) return;
                            _list.Items.Add(item);
                            _list.TopIndex = _list.Items.Count - 1;
                            _lblState.Text = "已抓取";
                        }));
                    }
                    catch { }
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("抓取 MAC：监听 UDP 7 失败", ex);
            if (!_stop && !IsDisposed && IsHandleCreated)
            {
                try { BeginInvoke(new Action(() => { if (!IsDisposed) _lblState.Text = "监听失败"; })); } catch { }
            }
        }
    }

    private void CopySelected()
    {
        if (_list.SelectedItem is not Item it) return;
        try
        {
            Clipboard.SetText(it.Mac);
            _btnCopy.Text = "已复制";
        }
        catch (Exception ex)
        {
            Log.Error("复制 MAC 失败", ex);
        }
    }

    private void UseSelected()
    {
        if (_list.SelectedItem is not Item it) return;
        SelectedMac = it.Mac;
        DialogResult = DialogResult.OK;
        Close();
    }
}