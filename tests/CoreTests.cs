using System;
using System.Collections.Generic;
using System.Threading.Tasks;
namespace ShutdownTimer.Tests
{
    public sealed class FakeClock : IClock
    {
        public long Now;
        public DateTimeOffset Wall = new DateTimeOffset(2026,11,8,12,0,0,TimeSpan.FromHours(9));
        public long Milliseconds { get { return Now; } }
        public DateTimeOffset LocalNow { get { return Wall; } }
        public void Advance(long ms) { Now += ms; Wall = Wall.AddMilliseconds(ms); }
    }
    public sealed class FakeShutdown : IShutdownService
    {
        public int Calls;
        public bool Fail, Throw;
        public TaskCompletionSource<ShutdownResult> Pending;
        public Task<ShutdownResult> RequestAsync()
        {
            Calls++;
            if (Throw) throw new InvalidOperationException("injected failure");
            if (Pending != null) return Pending.Task;
            return Task.FromResult(new ShutdownResult(!Fail, Fail ? "denied" : "simulated"));
        }
    }
    public static class TestRunner
    {
        static int passed, failed;
        static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
        static void Test(string name, Action test)
        {
            try { test(); passed++; Console.WriteLine("PASS " + name); }
            catch (Exception e) { failed++; Console.WriteLine("FAIL " + name + ": " + e.Message); }
        }
        static CountdownEngine New(out FakeClock clock) { clock = new FakeClock(); return new CountdownEngine(clock); }
        static void Poll(CountdownEngine e, FakeClock c, int seconds)
        {
            for (int i = 0; i < seconds; i++) { c.Advance(1000); e.Tick(); }
        }
        static CountdownEngine Due(out FakeClock c)
        {
            var e = New(out c); e.Start(TimeSpan.FromMinutes(1)); Poll(e,c,60); Check(e.State == TimerState.Due,"not due"); return e;
        }
        [STAThread] public static int Main()
        {
            string[][] valid = {new[]{"0","1","1"},new[]{"00","30","30"},new[]{"1","0","60"},new[]{"99","59","5999"},new[]{" 02 ","05","125"}};
            foreach (var row in valid)
            {
                var item = row;
                Test("input valid " + item[0] + ":" + item[1],delegate { TimeSpan t; string error; Check(DurationInput.TryParse(item[0],item[1],out t,out error),"rejected"); Check(t.TotalMinutes == int.Parse(item[2]),"wrong duration"); });
            }
            string[][] invalid = {new[]{"0","0"},new[]{"100","0"},new[]{"0","60"},new[]{"-1","5"},new[]{"1.5","0"},new[]{"","30"},new[]{"0",""},new[]{"0","abc"},new[]{"0","１"},new[]{"0","1e"},new[]{"+1","0"},new[]{"0","1\n0"},new[]{(string)null,"1"}};
            foreach (var row in invalid)
            {
                var item = row;
                Test("input invalid " + (item[0] ?? "null") + ":" + item[1],delegate { TimeSpan t; string error; Check(!DurationInput.TryParse(item[0],item[1],out t,out error),"accepted"); Check(!string.IsNullOrEmpty(error),"missing error"); });
            }
            Test("new app never arms itself",delegate { FakeClock c; var e=New(out c); Check(!e.IsBusy && e.State==TimerState.Idle,"armed"); });
            Test("minimum starts in warning",delegate { FakeClock c; var e=New(out c); Check(e.Start(TimeSpan.FromMinutes(1)),"start"); Check(e.State==TimerState.Warning && e.Remaining.TotalSeconds==60,"warning"); });
            Test("maximum duration accepted",delegate { FakeClock c; var e=New(out c); e.Start(TimeSpan.FromMinutes(5999)); Check(e.Remaining.TotalMinutes==5999,"maximum"); });
            foreach (int seconds in new[]{0,-1,30,61,360000})
            {
                int value=seconds;
                Test("engine rejects duration " + value,delegate { FakeClock c; var e=New(out c); bool thrown=false; try { e.Start(TimeSpan.FromSeconds(value)); } catch(ArgumentOutOfRangeException) { thrown=true; } Check(thrown && !e.IsBusy,"validation"); });
            }
            Test("warning threshold precise",delegate { FakeClock c; var e=New(out c); e.Start(TimeSpan.FromMinutes(2)); Poll(e,c,59); Check(e.State==TimerState.Running,"early"); Poll(e,c,1); Check(e.State==TimerState.Warning && e.Remaining.TotalSeconds==60,"threshold"); });
            Test("zero is due, never early",delegate { FakeClock c; var e=New(out c); e.Start(TimeSpan.FromMinutes(1)); Poll(e,c,59); Check(e.State==TimerState.Warning,"early due"); c.Advance(999); e.Tick(); Check(e.State==TimerState.Warning,"millisecond early"); c.Advance(1); e.Tick(); Check(e.State==TimerState.Due,"late"); });
            Test("duplicate start cannot replace task",delegate { FakeClock c; var e=New(out c); e.Start(TimeSpan.FromMinutes(30)); Check(!e.Start(TimeSpan.FromMinutes(2)) && e.Remaining.TotalMinutes==30,"replaced"); });
            Test("cancel running",delegate { FakeClock c; var e=New(out c); e.Start(TimeSpan.FromMinutes(30)); Check(e.Cancel() && !e.IsBusy,"cancel"); Poll(e,c,2000); Check(e.State==TimerState.Idle,"rearmed"); });
            Test("cancel last warning second",delegate { FakeClock c; var e=New(out c); e.Start(TimeSpan.FromMinutes(1)); Poll(e,c,59); Check(e.Cancel(),"cancel"); Poll(e,c,10); Check(e.State==TimerState.Idle,"due after cancel"); });
            Test("cancel unsubmitted due",delegate { FakeClock c; var e=Due(out c); Check(e.Cancel() && e.State==TimerState.Idle,"due cannot cancel"); });
            Test("cancel is idempotent",delegate { FakeClock c; var e=New(out c); Check(!e.Cancel(),"idle cancel"); e.Start(TimeSpan.FromMinutes(1)); Check(e.Cancel() && !e.Cancel(),"double cancel"); });
            Test("postpone means ten minutes from now",delegate { FakeClock c; var e=New(out c); e.Start(TimeSpan.FromMinutes(1)); Poll(e,c,25); Check(e.Postpone() && e.Remaining.TotalSeconds==600 && e.State==TimerState.Running,"postpone"); });
            Test("postpone never arms idle app",delegate { FakeClock c; var e=New(out c); Check(!e.Postpone() && !e.IsBusy,"armed"); });
            Test("postponed warning occurs again",delegate { FakeClock c; var e=New(out c); e.Start(TimeSpan.FromMinutes(1)); e.Postpone(); Poll(e,c,540); Check(e.State==TimerState.Warning && e.Remaining.TotalSeconds==60,"second warning"); });
            Test("wall clock forward does not change duration",delegate { FakeClock c; var e=New(out c); e.Start(TimeSpan.FromMinutes(30)); c.Wall=c.Wall.AddHours(10); e.Tick(); Check(e.Remaining.TotalMinutes==30,"wall clock changed countdown"); });
            Test("wall clock backward does not change duration",delegate { FakeClock c; var e=New(out c); e.Start(TimeSpan.FromMinutes(30)); c.Wall=c.Wall.AddDays(-1); Poll(e,c,2); Check(e.Remaining.TotalSeconds==1798,"clock drift"); });
            Test("estimated shutdown follows local clock",delegate { FakeClock c; var e=New(out c); e.Start(TimeSpan.FromMinutes(30)); c.Wall=c.Wall.AddHours(1); Check(e.EstimatedShutdown==c.Wall.AddMinutes(30),"estimate"); });
            Test("sleep cannot submit a request",delegate { FakeClock c; var e=New(out c); e.Start(TimeSpan.FromMinutes(1)); e.Suspend(); c.Advance(3600000); e.Tick(); Check(e.State==TimerState.Warning,"sleep due"); });
            Test("expired sleep gets full fresh warning",delegate { FakeClock c; var e=New(out c); e.Start(TimeSpan.FromMinutes(1)); e.Suspend(); c.Advance(3600000); e.Resume(); Check(e.Remaining.TotalSeconds==60 && e.SafetyResets==1,"no fresh warning"); Poll(e,c,59); Check(e.State==TimerState.Warning,"too early"); Poll(e,c,1); Check(e.State==TimerState.Due,"never due"); });
            Test("near-deadline resume gets sixty seconds",delegate { FakeClock c; var e=New(out c); e.Start(TimeSpan.FromMinutes(2)); e.Suspend(); c.Advance(90000); e.Resume(); Check(e.Remaining.TotalSeconds==60,"too short"); });
            Test("resume preserves sufficiently distant deadline",delegate { FakeClock c; var e=New(out c); e.Start(TimeSpan.FromMinutes(30)); e.Suspend(); c.Advance(60000); e.Resume(); Check(e.Remaining.TotalMinutes==29 && e.SafetyResets==0,"unnecessary extension"); });
            Test("missed power event still guards deadline",delegate { FakeClock c; var e=New(out c); e.Start(TimeSpan.FromMinutes(1)); c.Advance(120000); e.Tick(); Check(e.State==TimerState.Warning && e.Remaining.TotalSeconds==60,"unguarded stall"); });
            Test("short stall retains deadline",delegate { FakeClock c; var e=New(out c); e.Start(TimeSpan.FromMinutes(2)); c.Advance(4000); e.Tick(); Check(e.Remaining.TotalSeconds==116 && e.SafetyResets==0,"extended"); });
            Test("five-second polling does not extend warning",delegate { FakeClock c; var e=New(out c); e.Start(TimeSpan.FromMinutes(1)); for(int i=0;i<12;i++){c.Advance(5000);e.Tick();} Check(e.State==TimerState.Due,"stuck warning"); });
            Test("cancel during suspension never resumes task",delegate { FakeClock c; var e=New(out c); e.Start(TimeSpan.FromMinutes(1)); e.Suspend(); e.Cancel(); c.Advance(999999); e.Resume(); Check(e.State==TimerState.Idle,"resurrected"); });
            Test("request executes once only",delegate { FakeClock c; var e=Due(out c); var s=new FakeShutdown(); Check(e.ExecuteDueAsync(s).GetAwaiter().GetResult(),"not submitted"); Check(e.State==TimerState.Completed && s.Calls==1,"submit"); e.Tick(); Check(!e.ExecuteDueAsync(s).Result && s.Calls==1,"retried"); });
            Test("failed request does not retry",delegate { FakeClock c; var e=Due(out c); var s=new FakeShutdown{Fail=true}; e.ExecuteDueAsync(s).Wait(); Poll(e,c,100); e.ExecuteDueAsync(s).Wait(); Check(e.State==TimerState.Failed && e.ResultMessage=="denied" && s.Calls==1,"retry or lost error"); });
            Test("exception does not retry",delegate { FakeClock c; var e=Due(out c); var s=new FakeShutdown{Throw=true}; e.ExecuteDueAsync(s).Wait(); Check(e.State==TimerState.Failed && e.ResultMessage.Contains("injected") && s.Calls==1,"exception"); });
            Test("in-flight request rejects all duplicate actions",delegate { FakeClock c; var e=Due(out c); var s=new FakeShutdown{Pending=new TaskCompletionSource<ShutdownResult>()}; var task=e.ExecuteDueAsync(s); Check(e.State==TimerState.Requesting,"not pending"); Check(!e.Start(TimeSpan.FromMinutes(2)) && !e.Cancel() && !e.Postpone(),"mutated pending"); Check(!e.ExecuteDueAsync(s).Result && s.Calls==1,"duplicate"); s.Pending.SetResult(new ShutdownResult(true,"done")); task.Wait(); Check(e.State==TimerState.Completed,"not completed"); });
            Test("no submission before confirmed start",delegate { FakeClock c; var e=New(out c); var s=new FakeShutdown(); c.Advance(999999); e.Tick(); Check(!e.ExecuteDueAsync(s).Result && s.Calls==0,"submitted idle"); });
            Test("dry-run service is isolated",delegate { var s=new DryRunShutdownService(); var r=s.RequestAsync().Result; Check(r.Success && s.Calls==1 && r.Message.Contains("未执行真实关机"),"dry run"); });
            Test("normal service arguments never force applications",delegate { Check(WindowsShutdownService.SafeArguments=="/s /t 0","unsafe shutdown arguments"); });
            Test("fraction clamped and reflects progress",delegate { FakeClock c; var e=New(out c); e.Start(TimeSpan.FromMinutes(2)); Check(e.RemainingFraction==1,"start fraction"); Poll(e,c,60); Check(e.RemainingFraction==0.5,"half fraction"); });
            Test("new instance does not restore old task",delegate { FakeClock c; var e=New(out c); e.Start(TimeSpan.FromMinutes(30)); var fresh=new CountdownEngine(c); Check(fresh.State==TimerState.Idle && !fresh.IsBusy,"restored"); });
            Test("manual restart after failure needs new start",delegate { FakeClock c; var e=Due(out c); e.ExecuteDueAsync(new FakeShutdown{Fail=true}).Wait(); Check(e.Start(TimeSpan.FromMinutes(2)) && e.ResultMessage==null,"cannot restart"); });
            Console.WriteLine("RESULT: " + passed + " passed, " + failed + " failed. NO real shutdown service was invoked.");
            return failed == 0 ? 0 : 1;
        }
    }
}
