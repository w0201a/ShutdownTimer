using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
namespace ShutdownTimer
{
    public sealed class WindowsShutdownService : IShutdownService
    {
        // A positive /t implicitly forces applications closed. The warning is managed by OUR UI.
        // Keep this allowlisted invocation at /t 0; never add /f, /p or remote targets.
        public const string SafeArguments = "/s /t 0";
        public Task<ShutdownResult> RequestAsync()
        {
            return Task.Run(delegate
            {
                try
                {
                    var info = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "shutdown.exe"), SafeArguments);
                    info.UseShellExecute = false;
                    info.CreateNoWindow = true;
                    info.WindowStyle = ProcessWindowStyle.Hidden;
                    using (Process process = Process.Start(info))
                    {
                        if (process == null) return new ShutdownResult(false, "未能启动系统关机程序。");
                        if (!process.WaitForExit(10000)) return new ShutdownResult(false, "系统未及时返回结果。请求可能仍在处理中，本软件不会重试。");
                        if (process.ExitCode == 0) return new ShutdownResult(true, "已请求正常关机；应用可能阻止关机，请查看 Windows 提示。本软件不会重试。");
                        return new ShutdownResult(false, "Windows 未接受关机请求（错误码 " + process.ExitCode + "）。请检查权限或是否已有其他关机任务。");
                    }
                }
                catch (Exception ex) { return new ShutdownResult(false, "关机请求失败：" + ex.Message); }
            });
        }
    }
    public sealed class DryRunShutdownService : IShutdownService
    {
        public int Calls { get; private set; }
        public Task<ShutdownResult> RequestAsync()
        {
            Calls++;
            return Task.FromResult(new ShutdownResult(true, "模拟完成：未执行真实关机，也没有创建系统关机任务。"));
        }
    }
}
