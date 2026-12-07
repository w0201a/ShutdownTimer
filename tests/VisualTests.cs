using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ShutdownTimer.Tests
{
    // Exercises the actual XAML and event handlers with an in-memory clock and a dry-run service.
    // No tray, system theme changes, sleeps, or real shutdown calls are involved.
    public static class VisualTests
    {
        private sealed class PreviewClock : IClock
        {
            public long Now;
            public long Milliseconds { get { return Now; } }
            public DateTimeOffset LocalNow { get { return new DateTimeOffset(2026,12,7,20,0,0,TimeSpan.FromHours(9)).AddMilliseconds(Now); } }
        }

        private static int passed;
        private static void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
            passed++;
            Console.WriteLine("PASS " + message);
        }

        private static T Find<T>(MainWindow window, string name) where T : class
        {
            T control = window.Surface.FindName(name) as T;
            if (control == null) throw new InvalidOperationException("Missing control: " + name);
            return control;
        }

        private static void Click(MainWindow window, string name)
        {
            Find<Button>(window, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Drain();
        }

        private static void Drain()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { frame.Continue = false; }));
            Dispatcher.PushFrame(frame);
        }

        private static void Snapshot(MainWindow window, string path, double scale)
        {
            FrameworkElement surface = window.Surface;
            surface.Measure(new Size(420,530));
            surface.Arrange(new Rect(0,0,420,530));
            surface.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)(420 * scale),(int)(530 * scale),96 * scale,96 * scale,PixelFormats.Pbgra32);
            bitmap.Render(surface);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var output = File.Create(path)) encoder.Save(output);
            Check(bitmap.PixelWidth == (int)(420 * scale) && bitmap.PixelHeight == (int)(530 * scale),"render " + Path.GetFileName(path));
            foreach (string name in new[] { "PrimaryButton", "HoursInput", "MinutesInput", "TimeText", "FooterText" })
            {
                FrameworkElement control = Find<FrameworkElement>(window,name);
                if (control.Visibility != Visibility.Visible) continue;
                Point position = control.TransformToAncestor(surface).Transform(new Point(0,0));
                Check(position.X >= -1 && position.Y >= -1 && position.X + control.ActualWidth <= 421 && position.Y + control.ActualHeight <= 531,"bounds " + name + " @ " + scale);
            }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            MainWindow window = null;
            try
            {
                string folder = args.Length == 1 ? args[0] : "artifacts";
                Directory.CreateDirectory(folder);
                var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var theme = new ThemeManager();
                theme.Apply("light");
                var clock = new PreviewClock();
                var engine = new CountdownEngine(clock);
                var service = new DryRunShutdownService();
                window = new MainWindow(engine,service,theme,true,false);
                Check(!engine.IsBusy && service.Calls == 0,"startup never arms a task");
                Check(Find<TextBlock>(window,"TimeText").Text == "00:30:00","default preview is thirty minutes");

                foreach (string palette in new[] { "light", "dark" })
                {
                    window.PreviewTheme(palette);
                    Check(window.ThemeName == (palette == "light" ? "浅色" : "深色"),"apply " + palette + " theme");
                    foreach (double scale in new[] { 1.0,1.5,2.0 })
                        Snapshot(window,Path.Combine(folder,"preview-" + palette + "-" + (int)(scale * 100) + ".png"),scale);
                }

                Click(window,"PrimaryButton");
                Check(!engine.IsBusy && Find<Grid>(window,"ConfirmationOverlay").Visibility == Visibility.Visible,"start requires confirmation");
                Snapshot(window,Path.Combine(folder,"preview-confirmation.png"),1.5);
                Click(window,"DialogCancel");
                Check(!engine.IsBusy && Find<Grid>(window,"ConfirmationOverlay").Visibility == Visibility.Collapsed,"declining confirmation keeps app idle");

                Find<TextBox>(window,"HoursInput").Text = "0";
                Find<TextBox>(window,"MinutesInput").Text = "0";
                Click(window,"PrimaryButton");
                Check(!engine.IsBusy && Find<TextBlock>(window,"NoteText").Text.Contains("至少 1 分钟"),"invalid duration shown in interface");
                Find<TextBox>(window,"MinutesInput").Text = "1";
                Click(window,"PrimaryButton");
                Click(window,"DialogConfirm");
                Check(engine.State == TimerState.Warning,"confirmed one-minute timer enters warning");
                Check(Find<Button>(window,"DeferButton").Visibility == Visibility.Visible,"warning exposes postponement");
                Snapshot(window,Path.Combine(folder,"preview-warning.png"),1.5);
                Click(window,"DeferButton");
                Check(engine.State == TimerState.Running && engine.Remaining.TotalMinutes == 10,"postpone resets to ten minutes");
                Check(Find<Button>(window,"DeferButton").Visibility == Visibility.Collapsed,"postponed warning dismissed");
                Snapshot(window,Path.Combine(folder,"preview-running.png"),1.5);
                Click(window,"PrimaryButton");
                Check(!engine.IsBusy && Find<TextBlock>(window,"NoteText").Text.Contains("已取消"),"cancel button disarms timer");

                engine.Start(TimeSpan.FromMinutes(1));
                for (int i = 0; i < 60; i++) { clock.Now += 1000; engine.Tick(); }
                engine.ExecuteDueAsync(service).GetAwaiter().GetResult();
                window.PreviewRender();
                Check(engine.State == TimerState.Completed && service.Calls == 1,"simulated request completes once");
                Check(Find<Button>(window,"PrimaryButton").IsEnabled,"interface allows a fresh manually confirmed task");
                Console.WriteLine("RESULT: " + passed + " checks passed. Theme previews rendered at 100/150/200%. NO real shutdown invoked.");
                window.Dispose(); window.Close(); application.Shutdown();
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("FAIL " + ex);
                if (window != null) { window.Dispose(); window.Close(); }
                return 1;
            }
        }
    }
}
