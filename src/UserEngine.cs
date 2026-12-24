using System.Net;
using System.Net.Sockets;

namespace AIniceCtrl;

/// <summary>
/// 用户层（随界面程序运行）：监听 127.0.0.1:61234，按 Config.txt 匹配 MAC 并执行动作。
/// 配置每次从 ConfigStore 快照读取（文件修改自动热加载），监听异常自动重建。
/// </summary>
public sealed class UserEngine : IDisposable
{
    public const int DefaultPort = 61234;

    private readonly int _port;
    private readonly ConfigStore _store;
    private readonly Action<Rule> _execute;

    private volatile bool _stop;
    private Thread _thread;
    private volatile string _status = "未启动";

    public event Action StatusChanged;

    public UserEngine(int port, ConfigStore store, Action<Rule> execute)
    {
        _port = port;
        _store = store;
        _execute = execute;
    }

    public string Status => _status;

    public void Start()
    {
        if (_thread != null && _thread.IsAlive) return;
        _stop = false;
        SetStatus("启动中");
        _thread = new Thread(Run) { IsBackground = true, Name = "UsrUdp" };
        _thread.Start();
    }

    public void Stop()
    {
        _stop = true;
        try { _thread?.Join(2000); } catch { }
    }

    public void Dispose()
    {
        Stop();
    }

    private void SetStatus(string s)
    {
        _status = s;
        try { StatusChanged?.Invoke(); } catch { }
    }

    private void Run()
    {
        while (!_stop)
        {
            try
            {
                using var sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                sock.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                sock.ReceiveTimeout = 500;
                sock.Bind(new IPEndPoint(IPAddress.Loopback, _port));

                SetStatus($"监听中 127.0.0.1:{_port}");
                Log.Info($"用户层已启动，监听 127.0.0.1:{_port}");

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

                    Log.Info($"收到魔术包 MAC={macColon}");
                    HandleMac(macColon);
                }
            }
            catch (Exception ex)
            {
                if (_stop) break;
                SetStatus("监听异常，3 秒后重试");
                Log.Error($"用户层监听异常（端口 {_port}），3 秒后重试", ex);
                Thread.Sleep(3000);
            }
        }

        SetStatus("已停止");
        Log.Info("用户层监听已停止");
    }

    private void HandleMac(string macColon)
    {
        var rules = _store.Snapshot();
        bool matched = false;

        foreach (var r in rules)
        {
            if (!string.Equals(r.Mac, macColon, StringComparison.OrdinalIgnoreCase))
                continue;

            matched = true;
            try
            {
                _execute(r);
            }
            catch (Exception ex)
            {
                Log.Error($"执行动作失败 {r.KindTitle} MAC={r.Mac}", ex);
            }
        }

        if (!matched)
            Log.Info($"未匹配到规则: MAC={macColon}（当前配置 {rules.Count} 条）");
    }
}