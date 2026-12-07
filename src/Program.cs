using System;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Threading;
using System.Windows;
[assembly: AssemblyTitle("定时关机")]
[assembly: AssemblyDescription("轻量的本地倒计时关机工具")]
[assembly: AssemblyProduct("定时关机")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
namespace ShutdownTimer
{
    public sealed class SingleInstance : IDisposable
    {
        private Mutex mutex;
        private bool owns;
        public EventWaitHandle Activation { get; private set; }
        public bool Acquire()
        {
            string name = @"Local\QuietShutdownTimer_" + WindowsIdentity.GetCurrent().User.Value;
            mutex = new Mutex(false, name);
            try { owns = mutex.WaitOne(0); } catch (AbandonedMutexException) { owns = true; }
            if (owns) { Activation = new EventWaitHandle(false, EventResetMode.AutoReset, name + "_Activate"); return true; }
            for (int i = 0; i < 10; i++)
            {
                try { using (var e = EventWaitHandle.OpenExisting(name + "_Activate")) { e.Set(); return false; } }
                catch (WaitHandleCannotBeOpenedException) { Thread.Sleep(100); }
            }
            return false;
        }
        public void Dispose()
        {
            if (Activation != null) Activation.Dispose();
            if (owns) mutex.ReleaseMutex();
            if (mutex != null) mutex.Dispose();
        }
    }
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            bool dryRun = false;
            foreach (string arg in args)
            {
                if (arg == "--dry-run") dryRun = true;
                else
                {
                    MessageBox.Show("定时关机 1.0\n\n双击运行：正常模式（必须确认才开始）。\n--dry-run：仅模拟，绝不调用系统关机。\n\n不自动启动，也不恢复旧任务。", "定时关机");
                    return arg == "--help" || arg == "-h" ? 0 : 2;
                }
            }
            using (var instance = new SingleInstance())
            {
                if (!instance.Acquire()) return 0;
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var theme = new ThemeManager(); theme.Apply(null);
                var engine = new CountdownEngine(new SystemClock());
                IShutdownService service = dryRun ? (IShutdownService)new DryRunShutdownService() : new WindowsShutdownService();
                MainWindow window = null;
                RegisteredWaitHandle listener = null;
                try
                {
                    window = new MainWindow(engine, service, theme, dryRun, true);
                    app.MainWindow = window;
                    listener = ThreadPool.RegisterWaitForSingleObject(instance.Activation, delegate(object state, bool timedOut)
                    {
                        if (!app.Dispatcher.HasShutdownStarted) app.Dispatcher.BeginInvoke(new Action(window.RestoreFromTray));
                    }, null, Timeout.Infinite, false);
                    app.SessionEnding += delegate { window.PrepareForSessionEnd(); };
                    app.DispatcherUnhandledException += delegate(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
                    {
                        engine.Cancel();
                        e.Handled = true;
                        MessageBox.Show("遇到错误，未提交的倒计时已取消。\n" + e.Exception.Message, "定时关机", MessageBoxButton.OK, MessageBoxImage.Error);
                        app.Shutdown(1);
                    };
                    return app.Run(window);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("无法启动定时关机：\n" + ex.Message, "定时关机", MessageBoxButton.OK, MessageBoxImage.Error);
                    return 1;
                }
                finally
                {
                    if (listener != null) listener.Unregister(null);
                    if (window != null) window.Dispose();
                }
            }
        }
    }
}
