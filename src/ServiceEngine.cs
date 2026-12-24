using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace AIniceCtrl;

/// <summary>
/// 系统层（SYSTEM / 服务进程内运行）：监听 0.0.0.0:9 的广播魔术包，
/// 本机 MAC → 强制关机；其它 MAC → 原样转发到 127.0.0.1:61234 交用户层处理。
/// 外层循环保证任何异常都不会让监听永久退出。
/// </summary>
public sealed class ServiceEngine
{
    public const int DefaultListenPort = 9;
    public const int DefaultForwardPort = 61234;

    private readonly int _listenPort;
    private readonly int _forwardPort;
    private readonly Action _shutdownAction;

    private volatile bool _stop;
    private Thread _thread;
    private string _lastMac = "";
    private long _lastTs;

    public ServiceEngine(int listenPort = DefaultListenPort, int forwardPort = DefaultForwardPort, Action shutdownAction = null)
    {
        _listenPort = listenPort;
        _forwardPort = forwardPort;
        _shutdownAction = shutdownAction ?? DefaultShutdown;
    }

    public void Start()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "SysUdp" };
        _thread.Start();
    }

    public void Stop()
    {
        _stop = true;
        try { _thread?.Join(2000); } catch { }
    }

    private static void DefaultShutdown()
    {
        Process.Start(new ProcessStartInfo("shutdown.exe", "/s /f /t 0")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        });
    }

    private void Run()
    {
        while (!_stop)
        {
            try
            {
                using var sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                sock.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                sock.EnableBroadcast = true;
                sock.ReceiveTimeout = 500;
                sock.Bind(new IPEndPoint(IPAddress.Any, _listenPort));

                Log.Info($"系统层已启动，监听 0.0.0.0:{_listenPort}");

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

                    if (!Wol.TryParseMagic(buf, n, out string macColon, out string macPlain))
                        continue;

                    // 1 秒内同 MAC 去重（围栏设备会连发两次降低丢包）
                    long now = Stopwatch.GetTimestamp();
                    double ms = (now - _lastTs) * 1000.0 / Stopwatch.Frequency;
                    if (macColon == _lastMac && ms < 1000)
                        continue;
                    _lastMac = macColon;
                    _lastTs = now;

                    Log.Info($"收到魔术包 MAC={macColon}");

                    if (IsLocalMac(macPlain))
                    {
                        Log.Info($"MAC {macColon} 属于本机，执行强制关机");
                        try { _shutdownAction(); }
                        catch (Exception ex) { Log.Error("执行关机失败", ex); }
                        continue;
                    }

                    Forward(buf, n);
                }
            }
            catch (Exception ex)
            {
                if (_stop) break;
                Log.Error($"系统层监听异常，3 秒后重试（端口 {_listenPort}）", ex);
                Thread.Sleep(3000);
            }
        }

        Log.Info("系统层监听已停止");
    }

    private static bool IsLocalMac(string macPlain)
    {
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                try
                {
                    if (string.Equals(ni.GetPhysicalAddress().ToString(), macPlain, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch { }
            }
        }
        catch { }
        return false;
    }

    private void Forward(byte[] data, int length)
    {
        try
        {
            using var sender = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            sender.SendTo(data, length, SocketFlags.None, new IPEndPoint(IPAddress.Loopback, _forwardPort));
            Log.Info($"已转发到用户层 127.0.0.1:{_forwardPort}");
        }
        catch (Exception ex)
        {
            Log.Error($"转发到用户层失败 127.0.0.1:{_forwardPort}", ex);
        }
    }
}