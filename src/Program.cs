using System.Windows.Forms;

namespace AIniceCtrl;

internal static class Program
{
    internal const string GuiMutexName = @"Local\AIniceCtrl_Gui";
    internal const string ShowEventName = @"Local\AIniceCtrl_Show";

    [STAThread]
    private static int Main(string[] args)
    {
        string mode = args.Length > 0 ? args[0].ToLowerInvariant() : "";

        switch (mode)
        {
            case "--service":
                return SvcHost.Run();
            case "--install":
                return SetupForm.Run(true);
            case "--uninstall":
                return SetupForm.Run(false);
            case "--diagnostics":
                return DiagnosticsForm.Run();
            case "--selftest":
                return SelfTest.Run(args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "ainice_selftest.txt"));
            case "--render-ui":
                return RenderUi(args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "ainice_ui.png"));
            default:
                return RunGui(mode == "--tray");
        }
    }

    private static int RunGui(bool startHidden)
    {
        if (AppPaths.ConfigPath == null)
        {
            MessageBox.Show(AppPaths.ResolveError, "AIniceCtrl", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 2;
        }

        using var mutex = new Mutex(true, GuiMutexName, out bool createdNew);
        if (!createdNew)
        {
            // 已有实例在运行：通知它把主界面喊出来，本进程静默退出
            SignalExistingInstance();
            return 0;
        }

        Ui.Init();
        Application.Run(new MainForm(startHidden));
        return 0;
    }

    private static void SignalExistingInstance()
    {
        // 极少数时序下旧实例刚拿到互斥量、还没建好事件，短暂重试
        for (int i = 0; i < 10; i++)
        {
            try
            {
                using var ev = EventWaitHandle.OpenExisting(ShowEventName);
                ev.Set();
                return;
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                Thread.Sleep(100);
            }
            catch
            {
                return;
            }
        }
    }

    /// <summary>不显示窗口，把主界面画到位图，用于无打扰核对布局。</summary>
    private static int RenderUi(string outFile)
    {
        Ui.Init();
        using var f = new MainForm(false, runtime: false);
        f.StartPosition = FormStartPosition.Manual;
        f.Location = new Point(-6000, -6000);
        f.ShowInTaskbar = false;
        f.Show();
        Application.DoEvents();
        f.PerformLayout();
        using var bmp = new Bitmap(f.Width, f.Height);
        f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
        bmp.Save(outFile, System.Drawing.Imaging.ImageFormat.Png);
        f.Close();
        return 0;
    }
}