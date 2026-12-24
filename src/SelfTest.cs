using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace AIniceCtrl;

/// <summary>
/// 无界面自检：AIniceCtrl.exe --selftest [输出文件]
/// 只使用高位测试端口（19009/19612）和临时配置文件，注入假关机动作，不触碰真实系统服务、端口 9、真实配置与屏幕。
/// </summary>
internal static class SelfTest
{
    public static int Run(string outFile)
    {
        Log.Enabled = false;
        var sb = new StringBuilder();
        bool allOk = true;

        void Check(string name, bool cond, string detail = "")
        {
            if (!cond) allOk = false;
            sb.AppendLine($"{(cond ? "PASS" : "FAIL")}  {name}{(detail.Length > 0 ? "  -> " + detail : "")}");
        }

        string tempDir = Path.Combine(Path.GetTempPath(), "AIniceCtrl_SelfTest_" + Environment.ProcessId);
        try
        {
            // 1. 魔术包
            byte[] pkt = Wol.BuildMagic("00:11:22:33:44:55");
            Check("魔术包长度为 102", pkt.Length == 102);
            Check("魔术包解析", Wol.TryParseMagic(pkt, pkt.Length, out string mc, out string mp) && mc == "00:11:22:33:44:55" && mp == "001122334455", $"{mc} / {mp}");
            Check("非法长度被拒绝", !Wol.TryParseMagic(pkt, 101, out _, out _));
            byte[] bad = (byte[])pkt.Clone();
            bad[50] ^= 0xFF;
            Check("篡改数据被拒绝", !Wol.TryParseMagic(bad, bad.Length, out _, out _));

            // 2. MAC 归一化
            Check("小写 MAC 归一化", Config.TryNormalizeMac("00:11:22:33:44:55", out string nm) && nm == "00:11:22:33:44:55");
            Check("无分隔 MAC 归一化", Config.TryNormalizeMac("001122334455", out nm) && nm == "00:11:22:33:44:55");
            Check("短横线 MAC 归一化", Config.TryNormalizeMac("00-11-22-33-44-55", out nm) && nm == "00:11:22:33:44:55");
            Check("非法 MAC 被拒绝", !Config.TryNormalizeMac("00:11:22:3G:44:55", out _));
            Check("短 MAC 被拒绝", !Config.TryNormalizeMac("00:11:22:33:44", out _));

            // 3. 配置解析
            Directory.CreateDirectory(tempDir);
            string cfgPath = Path.Combine(tempDir, "Config.txt");
            File.WriteAllText(cfgPath, string.Join("\r\n", new[]
            {
                "# comment",
                "[静音/恢复]",
                "aa:bb:cc:dd:ee:ff",
                "[不存在的分类]",
                "11:22:33:44:55:66",
                "[弹出提示框]",
                "00:00:00:00:00:01 | 该休息了",
                "坏MAC | 无效",
                "[打开应用程序]",
                "00:00:00:00:00:02 | \"C:\\Program Files\\X\\y.exe\"",
                "[控制锁屏]",
                "00:00:00:00:00:03",
            }), new UTF8Encoding(true));

            var parsed = Config.Parse(File.ReadAllLines(cfgPath));
            Check("配置解析条数=4", parsed.Rules.Count == 4, $"count={parsed.Rules.Count}");
            Check("配置解析警告=2", parsed.Warnings.Count == 2, $"warnings={parsed.Warnings.Count}");
            Check("小写 MAC 被规整为大写", parsed.Rules.Count > 0 && parsed.Rules[0].Mac == "AA:BB:CC:DD:EE:FF");
            Check("打开应用程序参数保留引号", parsed.Rules.Any(r => r.Kind == ActionKind.LaunchApp && r.Param == "\"C:\\Program Files\\X\\y.exe\""));

            Config.Save(cfgPath, parsed.Rules);
            var parsed2 = Config.Parse(File.ReadAllLines(cfgPath));
            Check("保存后重新解析一致", parsed2.Rules.Count == 4 && parsed2.Warnings.Count == 0, $"count={parsed2.Rules.Count}, warn={parsed2.Warnings.Count}");

            // 4. 系统层 -> 用户层 引擎联动
            const int userPort = 19612;
            const int sysPort = 19009;
            File.WriteAllText(cfgPath, "[弹出提示框]\r\n00:00:00:00:00:02 | 自动测试\r\n", new UTF8Encoding(true));
            var store = new ConfigStore(cfgPath);
            var got = new List<Rule>();
            bool shutdownCalled = false;

            using var user = new UserEngine(userPort, store, r => { lock (got) got.Add(r); });
            user.Start();
            WaitUntil(() => user.Status.StartsWith("监听中"), 3000);
            Check("用户层监听已就绪", user.Status.StartsWith("监听中"), user.Status);

            var sys = new ServiceEngine(sysPort, userPort, () => shutdownCalled = true);
            sys.Start();
            Thread.Sleep(400);

            using (var udp = new UdpClient())
            {
                byte[] p2 = Wol.BuildMagic("00:00:00:00:00:02");
                udp.Send(p2, p2.Length, new IPEndPoint(IPAddress.Loopback, sysPort));
                udp.Send(p2, p2.Length, new IPEndPoint(IPAddress.Loopback, sysPort)); // 1 秒内重复，应被去重
            }
            Thread.Sleep(900);

            lock (got)
                Check("魔术包经系统层转发到用户层并命中规则",
                    got.Count == 1 && got[0].Kind == ActionKind.ShowMessage && got[0].Mac == "00:00:00:00:00:02",
                    $"count={got.Count}");
            lock (got) Check("1 秒内同 MAC 重复包被去重", got.Count == 1, $"count={got.Count}");

            // 本机 MAC 命中关机分支（注入假动作，不会真的关机）
            string selfMac = null;
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                string pa = ni.GetPhysicalAddress().ToString();
                if (!string.IsNullOrEmpty(pa) && pa.Length == 12)
                {
                    selfMac = pa;
                    break;
                }
            }
            if (selfMac != null)
            {
                string colon = string.Join(":", Enumerable.Range(0, 6).Select(i => selfMac.Substring(i * 2, 2)));
                using var udp2 = new UdpClient();
                byte[] p3 = Wol.BuildMagic(colon);
                udp2.Send(p3, p3.Length, new IPEndPoint(IPAddress.Loopback, sysPort));
                Thread.Sleep(800);
                Check("本机 MAC 命中关机分支（假动作）", shutdownCalled);
            }
            else
            {
                Check("找到本机网卡 MAC 用于关机分支测试", false, "无物理网卡 MAC");
            }

            sys.Stop();
            user.Stop();
            Thread.Sleep(300);

            // 5. 配置热更新
            File.WriteAllText(cfgPath, "[控制锁屏]\r\n00:00:00:00:00:99\r\n", new UTF8Encoding(true));
            Thread.Sleep(100);
            var snap = store.Snapshot();
            Check("配置修改后热加载", snap.Count == 1 && snap[0].Kind == ActionKind.LockScreen && snap[0].Mac == "00:00:00:00:00:99", $"count={snap.Count}");
        }
        catch (Exception ex)
        {
            allOk = false;
            sb.AppendLine("EXCEPTION " + ex);
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
        }

        sb.AppendLine(allOk ? "RESULT: ALL PASS" : "RESULT: FAILED");
        try { File.WriteAllText(outFile, sb.ToString(), new UTF8Encoding(false)); } catch { }
        return allOk ? 0 : 1;
    }

    private static void WaitUntil(Func<bool> cond, int timeoutMs)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!cond() && sw.ElapsedMilliseconds < timeoutMs) Thread.Sleep(30);
    }
}