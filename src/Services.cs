using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

namespace AIniceCtrl;

public enum ServiceState
{
    NotInstalled,
    Stopped,
    StartPending,
    StopPending,
    Running,
    Unknown,
}

/// <summary>界面展示用的服务三态：没装或没在跑都算“需安装”，副本与当前程序不是同一构建算“需更新”。</summary>
public enum ServiceUiState
{
    NeedInstall,
    Installed,
    NeedUpdate,
}

internal static class ServiceNative
{
    public const uint SC_MANAGER_CONNECT = 0x0001;
    public const uint SC_MANAGER_CREATE_SERVICE = 0x0002;
    public const uint SERVICE_QUERY_STATUS = 0x0004;
    public const uint SERVICE_START = 0x0010;
    public const uint SERVICE_STOP = 0x0020;
    public const uint SERVICE_DELETE = 0x00010000;
    public const uint SERVICE_ALL_ACCESS = 0xF01FF;

    public const uint SERVICE_WIN32_OWN_PROCESS = 0x10;
    public const uint SERVICE_AUTO_START = 0x2;
    public const uint SERVICE_ERROR_NORMAL = 0x1;

    public const uint SERVICE_STOPPED = 1;
    public const uint SERVICE_START_PENDING = 2;
    public const uint SERVICE_STOP_PENDING = 3;
    public const uint SERVICE_RUNNING = 4;

    public const uint SERVICE_CONTROL_STOP = 1;
    public const uint SERVICE_CONTROL_INTERROGATE = 4;
    public const uint SERVICE_CONTROL_SHUTDOWN = 5;

    public const uint SERVICE_ACCEPT_STOP = 0x1;
    public const uint SERVICE_ACCEPT_SHUTDOWN = 0x4;

    public const uint SERVICE_CONFIG_FAILURE_ACTIONS = 2;
    public const uint SC_ACTION_RESTART = 1;

    [StructLayout(LayoutKind.Sequential)]
    public struct SC_ACTION
    {
        public uint Type;
        public uint Delay;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SERVICE_FAILURE_ACTIONS
    {
        public uint dwResetPeriod;
        public string lpRebootMsg;
        public string lpCommand;
        public uint cActions;
        public IntPtr lpsaActions;
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool ChangeServiceConfig2W(IntPtr service, uint infoLevel,
        ref SERVICE_FAILURE_ACTIONS info);

    [StructLayout(LayoutKind.Sequential)]
    public struct SERVICE_STATUS
    {
        public uint dwServiceType;
        public uint dwCurrentState;
        public uint dwControlsAccepted;
        public uint dwWin32ExitCode;
        public uint dwServiceSpecificExitCode;
        public uint dwCheckPoint;
        public uint dwWaitHint;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SERVICE_STATUS_PROCESS
    {
        public uint dwServiceType;
        public uint dwCurrentState;
        public uint dwControlsAccepted;
        public uint dwWin32ExitCode;
        public uint dwServiceSpecificExitCode;
        public uint dwCheckPoint;
        public uint dwWaitHint;
        public uint dwProcessId;
        public uint dwServiceFlags;
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern IntPtr OpenSCManagerW(string machineName, string databaseName, uint access);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern IntPtr OpenServiceW(IntPtr scm, string serviceName, uint access);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern IntPtr CreateServiceW(
        IntPtr scm, string serviceName, string displayName, uint desiredAccess,
        uint serviceType, uint startType, uint errorControl, string binaryPathName,
        string loadOrderGroup, IntPtr tagId, string dependencies,
        string serviceStartName, string password);

    [DllImport("advapi32.dll", SetLastError = true)]
    public static extern bool DeleteService(IntPtr service);

    [DllImport("advapi32.dll", SetLastError = true)]
    public static extern bool StartServiceW(IntPtr service, uint argc, IntPtr argv);

    [DllImport("advapi32.dll", SetLastError = true)]
    public static extern bool ControlService(IntPtr service, uint control, ref SERVICE_STATUS status);

    [DllImport("advapi32.dll", SetLastError = true)]
    public static extern bool QueryServiceStatusEx(IntPtr service, int infoLevel, out SERVICE_STATUS_PROCESS status, uint bufSize, out uint bytesNeeded);

    [DllImport("advapi32.dll", SetLastError = true)]
    public static extern bool CloseServiceHandle(IntPtr handle);
}

/// <summary>在本进程内实现 Windows 服务宿主（StartServiceCtrlDispatcher + 状态机），不依赖 .bat 或第三方包装器。</summary>
internal static class SvcHost
{
    private const string Name = "AIniceCtrlService";

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceTableEntry
    {
        public IntPtr lpServiceName;
        public IntPtr lpServiceProc;
    }

    private delegate void ServiceMainFn(int argc, IntPtr argv);
    private delegate uint HandlerExFn(uint control, uint eventType, IntPtr eventData, IntPtr context);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool StartServiceCtrlDispatcherW([In] ServiceTableEntry[] serviceTable);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr RegisterServiceCtrlHandlerExW(string serviceName, HandlerExFn handler, IntPtr context);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SetServiceStatus(IntPtr statusHandle, ref ServiceNative.SERVICE_STATUS status);

    private static IntPtr _statusHandle;
    private static ServiceMainFn _mainKeepRef;
    private static HandlerExFn _handlerKeepRef;
    private static readonly ManualResetEventSlim StopEvent = new(false);
    private static readonly object StatusLock = new();
    private static ServiceEngine _engine;
    private static uint _currentState = ServiceNative.SERVICE_STOPPED;
    private static uint _controlsAccepted;
    private static uint _checkPoint;

    public static int Run()
    {
        Log.Init("service");

        _mainKeepRef = ServiceMain;
        IntPtr namePtr = Marshal.StringToHGlobalUni(Name);
        var table = new ServiceTableEntry[2];
        table[0].lpServiceName = namePtr;
        table[0].lpServiceProc = Marshal.GetFunctionPointerForDelegate(_mainKeepRef);

        try
        {
            if (!StartServiceCtrlDispatcherW(table))
            {
                int err = Marshal.GetLastWin32Error();
                Log.Error($"StartServiceCtrlDispatcher 失败: {err}（--service 只能由服务控制管理器启动）");
                return err;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(namePtr);
        }

        return 0;
    }

    private static void ReportStatus(uint state, uint controlsAccepted, uint waitHint)
    {
        lock (StatusLock)
        {
            _currentState = state;
            _controlsAccepted = controlsAccepted;
            if (state != ServiceNative.SERVICE_RUNNING && state != ServiceNative.SERVICE_STOPPED)
                _checkPoint++;
            else
                _checkPoint = 0;

            var status = new ServiceNative.SERVICE_STATUS
            {
                dwServiceType = ServiceNative.SERVICE_WIN32_OWN_PROCESS,
                dwCurrentState = state,
                dwControlsAccepted = controlsAccepted,
                dwWin32ExitCode = 0,
                dwServiceSpecificExitCode = 0,
                dwCheckPoint = _checkPoint,
                dwWaitHint = waitHint,
            };

            if (_statusHandle != IntPtr.Zero)
                SetServiceStatus(_statusHandle, ref status);
        }
    }

    private static void ServiceMain(int argc, IntPtr argv)
    {
        _handlerKeepRef = HandlerEx;
        _statusHandle = RegisterServiceCtrlHandlerExW(Name, _handlerKeepRef, IntPtr.Zero);
        if (_statusHandle == IntPtr.Zero)
        {
            Log.Error("RegisterServiceCtrlHandlerEx 失败: " + Marshal.GetLastWin32Error());
            return;
        }

        ReportStatus(ServiceNative.SERVICE_START_PENDING, 0, 3000);

        try
        {
            Log.Info("服务启动中...");
            _engine = new ServiceEngine();
            _engine.Start();
            ReportStatus(ServiceNative.SERVICE_RUNNING,
                ServiceNative.SERVICE_ACCEPT_STOP | ServiceNative.SERVICE_ACCEPT_SHUTDOWN, 0);
            Log.Info("服务已进入运行状态");
        }
        catch (Exception ex)
        {
            Log.Error("服务启动失败", ex);
            ReportStatus(ServiceNative.SERVICE_STOPPED, 0, 0);
            return;
        }

        StopEvent.Wait();

        ReportStatus(ServiceNative.SERVICE_STOP_PENDING, 0, 5000);
        try { _engine.Stop(); } catch (Exception ex) { Log.Error("停止系统层监听异常", ex); }
        Log.Info("服务已停止");
        ReportStatus(ServiceNative.SERVICE_STOPPED, 0, 0);
    }

    private static uint HandlerEx(uint control, uint eventType, IntPtr eventData, IntPtr context)
    {
        switch (control)
        {
            case ServiceNative.SERVICE_CONTROL_STOP:
            case ServiceNative.SERVICE_CONTROL_SHUTDOWN:
                ReportStatus(ServiceNative.SERVICE_STOP_PENDING, 0, 5000);
                StopEvent.Set();
                return 0;

            case ServiceNative.SERVICE_CONTROL_INTERROGATE:
                lock (StatusLock)
                {
                    var status = new ServiceNative.SERVICE_STATUS
                    {
                        dwServiceType = ServiceNative.SERVICE_WIN32_OWN_PROCESS,
                        dwCurrentState = _currentState,
                        dwControlsAccepted = _controlsAccepted,
                        dwWin32ExitCode = 0,
                        dwServiceSpecificExitCode = 0,
                        dwCheckPoint = _checkPoint,
                        dwWaitHint = 0,
                    };
                    if (_statusHandle != IntPtr.Zero) SetServiceStatus(_statusHandle, ref status);
                }
                return 0;

            default:
                return 0;
        }
    }
}

public static class ServiceCtl
{
    public const string ServiceName = "AIniceCtrlService";

    public static ServiceState QueryState(out int pid)
    {
        pid = 0;
        IntPtr scm = ServiceNative.OpenSCManagerW(null, null, ServiceNative.SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) return ServiceState.Unknown;

        try
        {
            IntPtr svc = ServiceNative.OpenServiceW(scm, ServiceName, ServiceNative.SERVICE_QUERY_STATUS);
            if (svc == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                return err == Native.ERROR_SERVICE_DOES_NOT_EXIST ? ServiceState.NotInstalled : ServiceState.Unknown;
            }

            try
            {
                if (ServiceNative.QueryServiceStatusEx(svc, 0, out var ssp, (uint)Marshal.SizeOf<ServiceNative.SERVICE_STATUS_PROCESS>(), out _))
                {
                    pid = (int)ssp.dwProcessId;
                    return ssp.dwCurrentState switch
                    {
                        ServiceNative.SERVICE_STOPPED => ServiceState.Stopped,
                        ServiceNative.SERVICE_START_PENDING => ServiceState.StartPending,
                        ServiceNative.SERVICE_STOP_PENDING => ServiceState.StopPending,
                        ServiceNative.SERVICE_RUNNING => ServiceState.Running,
                        _ => ServiceState.Unknown,
                    };
                }
                return ServiceState.Unknown;
            }
            finally
            {
                ServiceNative.CloseServiceHandle(svc);
            }
        }
        finally
        {
            ServiceNative.CloseServiceHandle(scm);
        }
    }

    /// <summary>
    /// 界面用的三态判断。<see cref="ServiceState.NotInstalled"/>、以及“装了但没在跑”
    /// （被手动停掉、崩溃重启次数用尽、开机自启失败）都归到 NeedInstall，
    /// 因为重跑一次安装流水线就能修好；只有服务在跑且副本是同一构建才算已安装。
    /// </summary>
    public static ServiceUiState QueryUiState()
    {
        var st = QueryState(out _);
        if (st == ServiceState.NotInstalled || st == ServiceState.Unknown) return ServiceUiState.NeedInstall;

        // 服务记录在，但系统目录里那份副本不是当前这份程序 → 提示更新
        if (!IsSameBuild(InstallOps.InstalledExePath)) return ServiceUiState.NeedUpdate;

        return st == ServiceState.Running ? ServiceUiState.Installed : ServiceUiState.NeedInstall;
    }

    /// <summary>当前程序和系统目录里的副本是否为同一构建（先比文件版本，再比带 commit 的信息版本）。</summary>
    private static bool IsSameBuild(string copyPath)
    {
        try
        {
            if (!File.Exists(copyPath)) return false;

            var self = System.Diagnostics.FileVersionInfo.GetVersionInfo(AppPaths.ExePath);
            var copy = System.Diagnostics.FileVersionInfo.GetVersionInfo(copyPath);

            if (!string.Equals(self.FileVersion, copy.FileVersion, StringComparison.OrdinalIgnoreCase)) return false;

            // 版本号没变但 commit 变了（开发期间反复构建时很常见）：再比一次信息版本
            return string.Equals(self.ProductVersion, copy.ProductVersion, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            // 读不到版本信息（文件被锁、权限异常）时按“需更新”处理，重装一次即可
            return false;
        }
    }
}

internal static class PortUtil
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MIB_UDPROW_OWNER_PID
    {
        public uint dwLocalAddr;
        public uint dwLocalPort;
        public uint dwOwningPid;
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedUdpTable(IntPtr buffer, ref int size, bool order, int af, int tableClass, int reserved);

    public static List<(int Port, int Pid)> GetUdpListeners()
    {
        var list = new List<(int, int)>();
        int size = 0;
        GetExtendedUdpTable(IntPtr.Zero, ref size, false, 2, 1, 0);
        if (size <= 0) return list;

        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            uint ret = GetExtendedUdpTable(buf, ref size, false, 2, 1, 0);
            if (ret != 0) return list;

            int n = Marshal.ReadInt32(buf);
            int rowSize = Marshal.SizeOf<MIB_UDPROW_OWNER_PID>();
            for (int i = 0; i < n; i++)
            {
                var row = Marshal.PtrToStructure<MIB_UDPROW_OWNER_PID>(IntPtr.Add(buf, 4 + i * rowSize));
                int port = (int)((row.dwLocalPort & 0xFF) << 8 | ((row.dwLocalPort >> 8) & 0xFF));
                list.Add((port, (int)row.dwOwningPid));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
        return list;
    }
}

/// <summary>安装 / 卸载自启服务（需要管理员身份运行 --install / --uninstall）。</summary>
internal static class InstallOps
{
    private static readonly HashSet<int> OurPorts = new() { 7, 9, 61234 };

    public static bool IsAdmin()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static bool Install(string exePath, Action<string> log)
    {
        if (!IsAdmin())
        {
            log("错误：需要管理员权限，请从界面点“安装服务”或右键以管理员身份运行 --install。");
            return false;
        }

        log("开始安装自启服务...");

        log("[1/6] 停止并删除旧服务（如同名服务已存在）...");
        StopAndDeleteService(log);

        // 端口检查放在任何改动之前：先确认 7 / 9 / 61234 上的进程是不是本程序，
        // 只有本程序和旧脚本才结束，别人的程序一律停下并报告，绝不误杀。
        log("[2/6] 核对端口 7 / 9 / 61234 的占用者...");
        bool portsOk = PortClean(log);
        if (!portsOk)
        {
            log("安装已中止：端口被其他程序占用。请关闭上面的程序后重试。");
            return false;
        }

        // 服务改用系统目录里的副本运行：用户实际使用的 exe 不会被服务占用，
        // 以后替换/更新 exe（包括从其他盘拷入）不会再因为"文件正在使用"而失败。
        log("[3/6] 把程序复制到 %WINDIR%\\AIniceCtrlService ...");
        string serviceExe = CopySelfToWindowsDir(exePath, log);
        if (serviceExe == null) return false;

        log("[4/6] 清理旧脚本的开机项 HKLM\\...\\Run\\AIniceCtrlUsrSvc ...");
        RemoveLegacyRunKey(log);

        log("[5/6] 配置防火墙规则（入站放行 UDP 7、9、61234）...");
        RunNetsh("advfirewall firewall delete rule name=\"AInice Ctrl UDP\"", log, true);
        bool fwOk = RunNetsh("advfirewall firewall add rule name=\"AInice Ctrl UDP\" protocol=UDP dir=in localport=7,9,61234 action=allow profile=any", log, false);
        log(fwOk ? "防火墙规则已设置。" : "防火墙规则设置失败（不影响本机回环链路，但可能影响接收广播包）。");

        log("[6/6] 创建并启动服务 AIniceCtrlService ...");
        bool svcOk = CreateAndStartService(serviceExe, log);

        if (svcOk)
            log("安装完成：系统层服务已运行；用户层由本程序（登录后自动进托盘）监听 127.0.0.1:61234。");
        else
            log("安装失败：服务未能正常启动，请查看本窗口日志和 logs\\setup.log、logs\\service.log。");

        return svcOk;
    }

    public static bool Uninstall(Action<string> log)
    {
        if (!IsAdmin())
        {
            log("错误：需要管理员权限，请从界面点“卸载服务”或右键以管理员身份运行 --uninstall。");
            return false;
        }

        log("开始卸载自启服务...");

        log("[1/4] 停止并删除服务 AIniceCtrlService ...");
        StopAndDeleteService(log);

        log("[2/4] 清理占用端口 7 / 9 / 61234 的旧脚本监听进程...");
        PortClean(log);

        log("[3/4] 清理防火墙规则与旧开机项...");
        RunNetsh("advfirewall firewall delete rule name=\"AInice Ctrl UDP\"", log, true);
        RemoveLegacyRunKey(log);

        log("[4/4] 删除 %WINDIR%\\AIniceCtrlService 里的程序副本 ...");
        RemoveWindowsDir(log);

        log("卸载完成。");
        return true;
    }

    /// <summary>服务目录：%WINDIR%\AIniceCtrlService（安装时放程序副本，卸载时整个删掉）。</summary>
    private static string WindowsServiceDir => Path.Combine(
        Environment.GetEnvironmentVariable("WINDIR") ?? @"C:\Windows", "AIniceCtrlService");

    /// <summary>服务实际运行的那份副本，界面读它来判断是否与当前程序同一构建。</summary>
    public static string InstalledExePath => Path.Combine(WindowsServiceDir, "AIniceCtrl.exe");

    /// <summary>
    /// 把当前 exe 复制到系统目录，服务指向这份副本。
    /// 这样服务运行时只锁副本，用户真正使用的 exe 可以随时替换。
    /// </summary>
    private static string CopySelfToWindowsDir(string exePath, Action<string> log)
    {
        string target = Path.Combine(WindowsServiceDir, "AIniceCtrl.exe");
        for (int i = 0; i < 10; i++)
        {
            try
            {
                Directory.CreateDirectory(WindowsServiceDir);
                File.Copy(exePath, target, true);
                log($"程序副本已就位：{target}");
                return target;
            }
            catch (IOException) when (i < 9)
            {
                // 旧服务刚停止，副本可能还被上一个进程占着，稍等重试
                Thread.Sleep(300);
            }
            catch (Exception ex)
            {
                log("复制程序到系统目录失败：" + ex.Message);
                return null;
            }
        }
        log("复制程序到系统目录失败：文件一直被占用。");
        return null;
    }

    private static void RemoveWindowsDir(Action<string> log)
    {
        for (int i = 0; i < 10; i++)
        {
            try
            {
                if (!Directory.Exists(WindowsServiceDir)) return;
                Directory.Delete(WindowsServiceDir, true);
                log("程序副本目录已删除。");
                return;
            }
            catch (Exception ex) when (i < 9)
            {
                _ = ex;
                Thread.Sleep(300);
            }
            catch (Exception ex)
            {
                log("删除程序副本目录失败（可手动删除）：" + ex.Message);
            }
        }
    }

    private static void StopAndDeleteService(Action<string> log)
    {
        IntPtr scm = ServiceNative.OpenSCManagerW(null, null,
            ServiceNative.SC_MANAGER_CONNECT | ServiceNative.SC_MANAGER_CREATE_SERVICE);
        if (scm == IntPtr.Zero)
        {
            log("打开服务管理器失败，错误码 " + Marshal.GetLastWin32Error());
            return;
        }

        try
        {
            IntPtr svc = ServiceNative.OpenServiceW(scm, ServiceCtl.ServiceName,
                ServiceNative.SERVICE_STOP | ServiceNative.SERVICE_QUERY_STATUS | ServiceNative.SERVICE_DELETE);
            if (svc == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                log(err == Native.ERROR_SERVICE_DOES_NOT_EXIST ? "未发现已安装的服务，跳过。" : $"打开服务失败，错误码 {err}");
                return;
            }

            try
            {
                var status = new ServiceNative.SERVICE_STATUS();
                if (ServiceNative.ControlService(svc, ServiceNative.SERVICE_CONTROL_STOP, ref status))
                {
                    log("已发送停止请求，等待服务停止...");
                    for (int i = 0; i < 40; i++)
                    {
                        if (!ServiceNative.QueryServiceStatusEx(svc, 0, out var ssp,
                                (uint)Marshal.SizeOf<ServiceNative.SERVICE_STATUS_PROCESS>(), out _))
                            break;
                        if (ssp.dwCurrentState == ServiceNative.SERVICE_STOPPED) break;
                        Thread.Sleep(250);
                    }
                }
                else
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err != Native.ERROR_SERVICE_NOT_ACTIVE)
                        log($"停止服务返回错误码 {err}");
                }

                if (ServiceNative.DeleteService(svc))
                    log("服务已删除。");
                else
                    log("删除服务失败，错误码 " + Marshal.GetLastWin32Error());
            }
            finally
            {
                ServiceNative.CloseServiceHandle(svc);
            }
        }
        finally
        {
            ServiceNative.CloseServiceHandle(scm);
        }
    }

    private static bool PortClean(Action<string> log)
    {
        var rows = PortUtil.GetUdpListeners().Where(x => OurPorts.Contains(x.Port)).ToList();
        if (rows.Count == 0)
        {
            log("端口 7 / 9 / 61234 当前无占用。");
            return true;
        }

        bool ok = true;
        var seen = new HashSet<(int, int)>();
        foreach (var (port, pid) in rows)
        {
            if (!seen.Add((port, pid))) continue;

            string name;
            try
            {
                using var p = Process.GetProcessById(pid);
                name = p.ProcessName;
            }
            catch
            {
                continue;
            }

            string lower = name.ToLowerInvariant();
            bool legacy = lower is "powershell" or "pwsh" or "wscript" or "cscript" or "cmd";
            // 本程序家族：AIniceCtrl.exe / AIniceCtrl-new.exe 等任何副本都算自己人。
            bool ours = lower.StartsWith("ainicectrl", StringComparison.OrdinalIgnoreCase);

            if (port == 61234)
            {
                // 61234 是本程序的用户层（界面进程）专用端口，它开着才说明界面在跑，属正常情况。
                log(ours
                    ? "端口 61234 由本程序的界面进程占用（正常），保留。"
                    : $"警告：端口 61234 被其他程序 {name}.exe (PID {pid}) 占用，请确认是否冲突。");
                continue;
            }

            if (ours)
            {
                log($"发现占用端口 {port} 的残留 AIniceCtrl 进程 (PID {pid})，结束。");
                TryKill(pid, log);
            }
            else if (legacy)
            {
                log($"发现占用端口 {port} 的旧脚本进程 {name}.exe (PID {pid})，结束。");
                TryKill(pid, log);
            }
            else
            {
                string path = "";
                try
                {
                    using var p = Process.GetProcessById(pid);
                    path = p.MainModule?.FileName ?? "";
                }
                catch { }

                log($"端口 {port} 被非 AInice 程序占用：{name}.exe (PID {pid}){(path.Length > 0 ? " · " + path : "")}。未结束它，安装停止。");
                ok = false;
            }
        }

        Thread.Sleep(500);
        return ok;
    }

    private static void TryKill(int pid, Action<string> log)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            p.Kill();
            p.WaitForExit(3000);
        }
        catch (Exception ex)
        {
            log($"结束 PID {pid} 失败: {ex.Message}");
        }
    }

    private static void RemoveLegacyRunKey(Action<string> log)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true);
            if (key?.GetValue("AIniceCtrlUsrSvc") != null)
            {
                key.DeleteValue("AIniceCtrlUsrSvc", false);
                log("已删除旧开机项 AIniceCtrlUsrSvc。");
            }
            else
            {
                log("未发现旧开机项 AIniceCtrlUsrSvc，跳过。");
            }
        }
        catch (Exception ex)
        {
            log("清理旧开机项失败: " + ex.Message);
        }
    }

    private static bool RunNetsh(string args, Action<string> log, bool ignoreErrors)
    {
        try
        {
            var psi = new ProcessStartInfo("netsh.exe", args)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            using var p = Process.Start(psi);
            string stdout = p.StandardOutput.ReadToEnd();
            string stderr = p.StandardError.ReadToEnd();
            if (!p.WaitForExit(15000) || p.ExitCode != 0)
            {
                if (!ignoreErrors)
                    log($"netsh 执行失败 (exit={(p.HasExited ? p.ExitCode : -1)}): {args}");
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            log("调用 netsh 异常: " + ex.Message);
            return false;
        }
    }

    /// <summary>服务崩溃/被结束后由 SCM 自动拉起：5s → 15s → 60s，24 小时重置一次计数。</summary>
    private static void SetFailureActions(IntPtr svc, Action<string> log)
    {
        var delays = new uint[] { 5000, 15000, 60000 };
        int size = Marshal.SizeOf<ServiceNative.SC_ACTION>();
        IntPtr buffer = Marshal.AllocHGlobal(size * delays.Length);
        try
        {
            for (int i = 0; i < delays.Length; i++)
            {
                var action = new ServiceNative.SC_ACTION
                {
                    Type = ServiceNative.SC_ACTION_RESTART,
                    Delay = delays[i],
                };
                Marshal.StructureToPtr(action, buffer + i * size, false);
            }

            var info = new ServiceNative.SERVICE_FAILURE_ACTIONS
            {
                dwResetPeriod = 86400,
                lpRebootMsg = null,
                lpCommand = null,
                cActions = (uint)delays.Length,
                lpsaActions = buffer,
            };

            if (ServiceNative.ChangeServiceConfig2W(svc, ServiceNative.SERVICE_CONFIG_FAILURE_ACTIONS, ref info))
                log("已设置失败自动重启：5s / 15s / 60s（24 小时重置）。");
            else
                log("设置失败自动重启失败，错误码 " + Marshal.GetLastWin32Error());
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static bool CreateAndStartService(string exePath, Action<string> log)
    {
        IntPtr scm = ServiceNative.OpenSCManagerW(null, null,
            ServiceNative.SC_MANAGER_CONNECT | ServiceNative.SC_MANAGER_CREATE_SERVICE);
        if (scm == IntPtr.Zero)
        {
            log("打开服务管理器失败，错误码 " + Marshal.GetLastWin32Error());
            return false;
        }

        IntPtr svc = IntPtr.Zero;
        try
        {
            string binPath = $"\"{exePath}\" --service";
            svc = ServiceNative.CreateServiceW(
                scm,
                ServiceCtl.ServiceName,
                "AInice Ctrl Service",
                ServiceNative.SERVICE_ALL_ACCESS,
                ServiceNative.SERVICE_WIN32_OWN_PROCESS,
                ServiceNative.SERVICE_AUTO_START,
                ServiceNative.SERVICE_ERROR_NORMAL,
                binPath,
                null,
                IntPtr.Zero,
                null,
                "LocalSystem",
                null);

            if (svc == IntPtr.Zero)
            {
                log($"创建服务失败，错误码 {Marshal.GetLastWin32Error()}");
                return false;
            }

            log($"服务已创建，BinPath = {binPath}");
            SetFailureActions(svc, log);

            if (!ServiceNative.StartServiceW(svc, 0, IntPtr.Zero))
            {
                int err = Marshal.GetLastWin32Error();
                if (err != Native.ERROR_SERVICE_ALREADY_RUNNING)
                {
                    log($"启动服务失败，错误码 {err}");
                    return false;
                }
            }

            for (int i = 0; i < 40; i++)
            {
                if (ServiceNative.QueryServiceStatusEx(svc, 0, out var ssp,
                        (uint)Marshal.SizeOf<ServiceNative.SERVICE_STATUS_PROCESS>(), out _))
                {
                    if (ssp.dwCurrentState == ServiceNative.SERVICE_RUNNING)
                    {
                        log($"服务已启动 (PID {ssp.dwProcessId})。");
                        return true;
                    }
                    if (ssp.dwCurrentState == ServiceNative.SERVICE_STOPPED && i > 1)
                    {
                        log($"服务启动后立即停止，Win32ExitCode={ssp.dwWin32ExitCode}。请查看 logs\\service.log。");
                        return false;
                    }
                }
                Thread.Sleep(250);
            }

            log("等待服务进入 Running 状态超时。");
            return false;
        }
        finally
        {
            if (svc != IntPtr.Zero) ServiceNative.CloseServiceHandle(svc);
            ServiceNative.CloseServiceHandle(scm);
        }
    }
}