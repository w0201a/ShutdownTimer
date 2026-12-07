using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace ShutdownTimer
{
    public interface IClock
    {
        long Milliseconds { get; }
        DateTimeOffset LocalNow { get; }
    }
    public sealed class SystemClock : IClock
    {
        [DllImport("kernel32.dll")] private static extern ulong GetTickCount64();
        public long Milliseconds { get { return checked((long)GetTickCount64()); } }
        public DateTimeOffset LocalNow { get { return DateTimeOffset.Now; } }
    }
    public interface IShutdownService { Task<ShutdownResult> RequestAsync(); }
    public sealed class ShutdownResult
    {
        public bool Success { get; private set; }
        public string Message { get; private set; }
        public ShutdownResult(bool success, string message) { Success = success; Message = message; }
    }
    public enum TimerState { Idle, Running, Warning, Due, Requesting, Completed, Failed }
    public static class DurationInput
    {
        public static bool TryParse(string hours, string minutes, out TimeSpan duration, out string error)
        {
            duration = TimeSpan.Zero;
            error = "请输入 0–99 小时和 0–59 分钟。";
            int h, m;
            if (!ReadNumber(hours, out h) || !ReadNumber(minutes, out m) || h > 99 || m > 59) return false;
            if (h == 0 && m == 0) { error = "请设置至少 1 分钟的倒计时。"; return false; }
            duration = TimeSpan.FromMinutes(h * 60 + m);
            error = null;
            return true;
        }
        private static bool ReadNumber(string value, out int number)
        {
            number = 0;
            if (value == null) return false;
            value = value.Trim();
            if (value.Length == 0 || value.Length > 2) return false;
            foreach (char c in value) if (c < '0' || c > '9') return false;
            return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number);
        }
    }
    // Pure state machine: no OS side effects, wall-clock deadlines, threads, or persisted tasks.
    public sealed class CountdownEngine
    {
        private readonly IClock clock;
        private long deadline, lastPoll, totalMilliseconds;
        private bool suspended;
        public TimerState State { get; private set; }
        public string ResultMessage { get; private set; }
        public int SafetyResets { get; private set; }
        public const long WarningMilliseconds = 60000;
        public const long MaximumMilliseconds = (99 * 60 + 59) * 60000L;
        public bool IsActive { get { return State == TimerState.Running || State == TimerState.Warning; } }
        public bool IsBusy { get { return IsActive || State == TimerState.Due || State == TimerState.Requesting; } }
        public TimeSpan Remaining { get { return IsBusy ? TimeSpan.FromMilliseconds(Math.Max(0, deadline - clock.Milliseconds)) : TimeSpan.Zero; } }
        public double RemainingFraction { get { return totalMilliseconds == 0 ? 0 : Math.Min(1, Math.Max(0, Remaining.TotalMilliseconds / totalMilliseconds)); } }
        public DateTimeOffset EstimatedShutdown { get { return clock.LocalNow.Add(Remaining); } }
        public CountdownEngine(IClock clock)
        {
            if (clock == null) throw new ArgumentNullException("clock");
            this.clock = clock;
            State = TimerState.Idle;
        }
        public bool Start(TimeSpan duration)
        {
            if (IsBusy) return false;
            long ms = (long)duration.TotalMilliseconds;
            if (ms < 60000 || ms > MaximumMilliseconds || ms % 60000 != 0) throw new ArgumentOutOfRangeException("duration");
            lastPoll = clock.Milliseconds;
            deadline = checked(lastPoll + ms);
            totalMilliseconds = ms;
            suspended = false;
            ResultMessage = null;
            SafetyResets = 0;
            State = ms <= WarningMilliseconds ? TimerState.Warning : TimerState.Running;
            return true;
        }
        public bool Cancel()
        {
            if (!IsActive && State != TimerState.Due) return false;
            State = TimerState.Idle;
            suspended = false;
            ResultMessage = null;
            return true;
        }
        public bool Postpone()
        {
            if (!IsActive) return false;
            lastPoll = clock.Milliseconds;
            deadline = checked(lastPoll + 10 * 60000L);
            totalMilliseconds = 10 * 60000L;
            suspended = false;
            State = TimerState.Running;
            return true;
        }
        public void Suspend() { if (IsActive) suspended = true; }
        public void Resume()
        {
            if (!IsActive) return;
            suspended = false;
            long now = clock.Milliseconds;
            EnsureWarningTime(now);
            lastPoll = now;
            State = deadline - now <= WarningMilliseconds ? TimerState.Warning : TimerState.Running;
        }
        private void EnsureWarningTime(long now)
        {
            if (deadline - now < WarningMilliseconds)
            {
                deadline = checked(now + WarningMilliseconds);
                totalMilliseconds = Math.Max(totalMilliseconds, WarningMilliseconds);
                SafetyResets++;
            }
        }
        public void Tick()
        {
            if (!IsActive || suspended) return;
            long now = clock.Milliseconds;
            // Never skip the warning after sleep, a blocked desktop, or a long UI-thread stall.
            if (now - lastPoll > 5000) EnsureWarningTime(now);
            lastPoll = now;
            if (now >= deadline) State = TimerState.Due;
            else State = deadline - now <= WarningMilliseconds ? TimerState.Warning : TimerState.Running;
        }
        public async Task<bool> ExecuteDueAsync(IShutdownService service)
        {
            if (State != TimerState.Due) return false;
            if (service == null) throw new ArgumentNullException("service");
            State = TimerState.Requesting;
            try
            {
                ShutdownResult result = await service.RequestAsync();
                if (result == null) throw new InvalidOperationException("关机服务未返回结果。");
                ResultMessage = result.Message;
                State = result.Success ? TimerState.Completed : TimerState.Failed;
            }
            catch (Exception ex) { State = TimerState.Failed; ResultMessage = ex.Message; }
            return true;
        }
    }
}
