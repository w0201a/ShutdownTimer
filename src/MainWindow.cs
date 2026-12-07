using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using ShapePath = System.Windows.Shapes.Path;

namespace ShutdownTimer
{
    public sealed class MainWindow : Window, IDisposable
    {
        public readonly CountdownEngine Engine;
        private readonly IShutdownService service;
        private readonly ThemeManager theme;
        private readonly bool dryRun;
        private readonly bool live;
        private readonly DispatcherTimer timer;
        private readonly FrameworkElement root;
        private Forms.NotifyIcon tray;
        private Forms.ToolStripMenuItem trayCancel;
        private HwndSource source;
        private bool allowClose, disposed, firstHide = true, ticking, pauseForDialog;
        private bool warningPresented;
        private Action confirmedAction;
        private string status;
        private bool statusError;
        private readonly TextBox hours, minutes;
        private readonly TextBlock timeText, phase, caption, section, expected, runningHint, note, footer;
        private readonly Button primary, defer, dialogCancel, dialogConfirm;
        private readonly Grid mainContent, overlay, inputPanel;
        private readonly StackPanel runningPanel;
        private readonly System.Windows.Controls.Primitives.UniformGrid quickPanel;
        private readonly ShapePath arc;
        public string ThemeName { get { return theme.Current; } }
        public bool IsDryRun { get { return dryRun; } }

        public MainWindow(CountdownEngine engine, IShutdownService service, ThemeManager theme, bool dryRun, bool live)
        {
            if (engine == null || service == null || theme == null) throw new ArgumentNullException();
            if (!live && !dryRun) throw new InvalidOperationException("预览窗口必须使用模拟模式。");
            Engine = engine; this.service = service; this.theme = theme; this.dryRun = dryRun; this.live = live;
            Title = dryRun ? "定时关机 · 模拟模式" : "定时关机";
            Width = 420; Height = 530; ResizeMode = ResizeMode.NoResize;
            WindowStyle = WindowStyle.None; WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = (Brush)Application.Current.Resources["Bg"];
            SetResourceReference(BackgroundProperty, "Bg");
            FontFamily = new FontFamily("Microsoft YaHei UI");
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(0), GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(12), UseAeroCaptionButtons = false });
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml")) root = (FrameworkElement)XamlReader.Load(stream);
            Content = root;
            using (Stream icon = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
            {
                var bitmap = new System.Windows.Media.Imaging.BitmapImage(); bitmap.BeginInit(); bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; bitmap.StreamSource = icon; bitmap.EndInit(); bitmap.Freeze(); Icon = bitmap;
            }
            hours = Find<TextBox>("HoursInput"); minutes = Find<TextBox>("MinutesInput");
            timeText = Find<TextBlock>("TimeText"); phase = Find<TextBlock>("PhaseText"); caption = Find<TextBlock>("RingCaption");
            section = Find<TextBlock>("SectionLabel"); expected = Find<TextBlock>("ExpectedText"); runningHint = Find<TextBlock>("RunningHint");
            note = Find<TextBlock>("NoteText"); footer = Find<TextBlock>("FooterText");
            primary = Find<Button>("PrimaryButton"); defer = Find<Button>("DeferButton");
            dialogCancel = Find<Button>("DialogCancel"); dialogConfirm = Find<Button>("DialogConfirm");
            mainContent = Find<Grid>("MainContent"); overlay = Find<Grid>("ConfirmationOverlay"); inputPanel = Find<Grid>("InputPanel");
            runningPanel = Find<StackPanel>("RunningPanel"); quickPanel = Find<System.Windows.Controls.Primitives.UniformGrid>("QuickPanel"); arc = Find<ShapePath>("ProgressArc");
            Find<Grid>("TitleBar").MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) { if (e.OriginalSource is Button) return; if (e.ButtonState == MouseButtonState.Pressed) { try { DragMove(); } catch (InvalidOperationException) { } } };
            Find<Button>("CloseButton").Click += delegate { HideToTray(); };
            Find<Button>("MinimizeButton").Click += delegate { HideToTray(); };
            primary.Click += delegate { OnPrimary(); };
            defer.Click += delegate { if (Engine.Postpone()) { warningPresented = false; status = "已延后：从现在起 10 分钟后关机。"; statusError = false; Topmost = false; Render(); } };
            dialogCancel.Click += delegate { DismissConfirmation(); };
            dialogConfirm.Click += delegate
            {
                var action = confirmedAction;
                DismissConfirmation();
                if (action != null) action();
            };
            hours.TextChanged += delegate { InputChanged(); }; minutes.TextChanged += delegate { InputChanged(); };
            foreach (TextBox input in new[] { hours, minutes })
            {
                input.PreviewTextInput += delegate(object sender, TextCompositionEventArgs e) { foreach (char c in e.Text) if (c < '0' || c > '9') e.Handled = true; };
                input.GotKeyboardFocus += delegate(object sender, KeyboardFocusChangedEventArgs e) { ((TextBox)sender).SelectAll(); };
            }
            foreach (Button button in quickPanel.Children)
                button.Click += delegate(object sender, RoutedEventArgs e)
                {
                    int value = int.Parse((string)((Button)sender).Tag, CultureInfo.InvariantCulture);
                    hours.Text = (value / 60).ToString("00"); minutes.Text = (value % 60).ToString("00");
                    status = null; statusError = false; Render();
                };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape && overlay.Visibility == Visibility.Visible) { DismissConfirmation(); e.Handled = true; }
                else if (e.Key == Key.Enter && e.OriginalSource is TextBox && overlay.Visibility != Visibility.Visible && !Engine.IsBusy) { OnPrimary(); e.Handled = true; }
            };
            Closing += OnClosing;
            SourceInitialized += delegate
            {
                source = (HwndSource)PresentationSource.FromVisual(this);
                if (source != null) source.AddHook(WindowMessage);
                try { int rounded = 2; DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref rounded, sizeof(int)); } catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }
            };
            timer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += delegate { Heartbeat(); };
            if (live)
            {
                CreateTray();
                SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
                SystemEvents.PowerModeChanged += OnPowerModeChanged;
            }
            Render();
        }
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        private T Find<T>(string name) where T : class { return (T)root.FindName(name); }
        public FrameworkElement Surface { get { return root; } }

        private void InputChanged()
        {
            if (timeText == null || Engine.IsBusy) return;
            status = null; statusError = false; Render();
        }
        private void OnPrimary()
        {
            if (Engine.IsActive) { CancelTimer(); return; }
            if (Engine.IsBusy) return;
            TimeSpan duration; string error;
            if (!DurationInput.TryParse(hours.Text, minutes.Text, out duration, out error)) { status = error; statusError = true; Render(); return; }
            DateTimeOffset when = DateTimeOffset.Now.Add(duration);
            string durationText = ((int)duration.TotalHours > 0 ? (int)duration.TotalHours + " 小时 " : "") + (duration.Minutes > 0 ? duration.Minutes + " 分钟" : "");
            ShowConfirmation("开始前，确认一下", "将在 " + durationText.Trim() + "后，\n于 " + when.ToString("MM 月 dd 日 HH:mm") + " 关闭电脑。",
                dryRun ? "当前为模拟模式：只演示倒计时，不会真正关机。" : "计时结束后将关闭电脑，请先保存工作。最后 60 秒仍可取消或延后。", "确认并开始", "暂不开始", delegate
                {
                    if (!Engine.Start(duration)) return;
                    status = null; statusError = false; warningPresented = false;
                    if (live) timer.Start();
                    PresentWarningIfNeeded(); Render();
                }, false);
        }
        private void ShowConfirmation(string title, string body, string hint, string yes, string no, Action action, bool pause)
        {
            if (overlay.Visibility == Visibility.Visible) return;
            if (pause && Engine.IsActive) { Engine.Suspend(); pauseForDialog = true; }
            confirmedAction = action;
            Find<TextBlock>("DialogTitle").Text = title; Find<TextBlock>("DialogBody").Text = body; Find<TextBlock>("DialogHint").Text = hint;
            dialogConfirm.Content = yes; dialogCancel.Content = no;
            mainContent.IsEnabled = false; overlay.Visibility = Visibility.Visible;
            // The safe alternative receives initial keyboard focus; Enter must never accidentally arm a timer.
            Dispatcher.BeginInvoke(new Action(delegate { dialogCancel.Focus(); }));
        }
        private void DismissConfirmation()
        {
            confirmedAction = null; overlay.Visibility = Visibility.Collapsed; mainContent.IsEnabled = true;
            if (pauseForDialog) { pauseForDialog = false; Engine.Resume(); }
            primary.Focus(); Render();
        }
        private void CancelTimer()
        {
            if (!Engine.Cancel()) return;
            timer.Stop(); Topmost = false; warningPresented = false;
            status = "已取消，没有待执行的关机任务。"; statusError = false;
            Render(); UpdateTray();
        }
        private async void Heartbeat()
        {
            if (ticking || disposed) return;
            ticking = true;
            try
            {
                Engine.Tick();
                PresentWarningIfNeeded();
                if (Engine.State == TimerState.Due)
                {
                    if (overlay.Visibility == Visibility.Visible) DismissConfirmation();
                    Topmost = false;
                    var pending = Engine.ExecuteDueAsync(service);
                    Render(); UpdateTray();
                    await pending;
                    status = Engine.ResultMessage; statusError = Engine.State == TimerState.Failed;
                    RestoreFromTray(); Render();
                    if (tray != null) tray.ShowBalloonTip(6000, dryRun ? "模拟完成" : "关机请求结果", Engine.ResultMessage ?? "请求已结束。", statusError ? Forms.ToolTipIcon.Error : Forms.ToolTipIcon.Info);
                }
                if (IsVisible && WindowState != WindowState.Minimized) Render();
                UpdateTray();
                if (!Engine.IsBusy) timer.Stop();
            }
            finally { ticking = false; }
        }
        private void PresentWarningIfNeeded()
        {
            if (Engine.State != TimerState.Warning) { warningPresented = false; return; }
            if (warningPresented) return;
            warningPresented = true;
            if (overlay.Visibility == Visibility.Visible) DismissConfirmation();
            if (live)
            {
                RestoreFromTray(); Topmost = true;
                if (tray != null) tray.ShowBalloonTip(5000, dryRun ? "模拟：即将关机" : "还有 60 秒即将关机", "请保存工作。可在窗口中取消，或延后 10 分钟。", Forms.ToolTipIcon.Warning);
                System.Media.SystemSounds.Exclamation.Play();
            }
        }
        public void Render()
        {
            bool busy = Engine.IsBusy;
            bool warning = Engine.State == TimerState.Warning;
            inputPanel.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
            runningPanel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            quickPanel.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
            defer.Visibility = warning ? Visibility.Visible : Visibility.Collapsed;
            primary.IsEnabled = Engine.State != TimerState.Requesting && Engine.State != TimerState.Due;
            primary.Content = Engine.IsActive ? "取消关机" : (Engine.State == TimerState.Requesting ? "正在请求正常关机…" : "开始倒计时");
            section.Text = busy ? (warning ? "请先保存手头的工作" : "倒计时进行中") : "多久之后关机";
            phase.Text = busy ? (warning ? "即将关机" : "距离关机还有") : "设置倒计时";
            caption.Text = busy ? (dryRun ? "模拟模式 · 不会真正关机" : (warning ? "现在仍可取消" : "到点前 60 秒提醒")) : "留一点时间，安心收尾";
            TimeSpan duration; string error;
            if (busy) duration = Engine.Remaining;
            else if (!DurationInput.TryParse(hours.Text, minutes.Text, out duration, out error)) duration = TimeSpan.Zero;
            long seconds = (long)Math.Ceiling(duration.TotalSeconds);
            timeText.Text = string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}", seconds / 3600, seconds / 60 % 60, seconds % 60);
            expected.Text = Engine.State == TimerState.Requesting ? "正在请求正常关机" : "预计 " + Engine.EstimatedShutdown.ToString("MM/dd HH:mm:ss") + " 关机";
            runningHint.Text = Engine.SafetyResets > 0 && warning ? "已为恢复后的你重新留足 60 秒提醒。" : (warning ? "不操作将按计划请求正常关机。" : "可以随时取消，放心继续手头的事。");
            note.Text = status ?? (dryRun ? "模拟模式：全程不会执行真实关机" : "到点正常关机 · 不强制结束应用");
            note.ToolTip = note.Text;
            note.SetResourceReference(TextBlock.ForegroundProperty, statusError ? "Danger" : "Muted");
            footer.Text = dryRun ? "模拟模式 · 跟随系统" + theme.Current + "主题" : "跟随系统" + theme.Current + "主题 · 关闭窗口后托盘运行";
            arc.SetResourceReference(ShapePath.StrokeProperty, warning ? "Warning" : "Accent");
            arc.Opacity = busy ? 1 : 0.35;
            DrawArc(busy ? Engine.RemainingFraction : 1);
        }
        private void DrawArc(double fraction)
        {
            if (fraction >= 0.99999) { arc.Data = new EllipseGeometry(new Point(102,102),96,96); return; }
            if (fraction <= 0) { arc.Data = null; return; }
            double angle = fraction * Math.PI * 2;
            var geometry = new StreamGeometry();
            using (StreamGeometryContext c = geometry.Open())
            {
                c.BeginFigure(new Point(102,6),false,false);
                c.ArcTo(new Point(102 + 96 * Math.Sin(angle),102 - 96 * Math.Cos(angle)),new Size(96,96),0,fraction > 0.5,SweepDirection.Clockwise,true,false);
            }
            geometry.Freeze(); arc.Data = geometry;
        }
        private void CreateTray()
        {
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("显示窗口", null, delegate { Dispatcher.BeginInvoke(new Action(RestoreFromTray)); });
            trayCancel = new Forms.ToolStripMenuItem("取消关机", null, delegate { Dispatcher.BeginInvoke(new Action(CancelTimer)); });
            menu.Items.Add(trayCancel); menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("退出", null, delegate { Dispatcher.BeginInvoke(new Action(RequestExit)); });
            System.Drawing.Icon icon;
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico")) icon = new System.Drawing.Icon(stream);
            tray = new Forms.NotifyIcon { Icon = icon, Text = dryRun ? "定时关机 · 模拟模式" : "定时关机 · 未开始", ContextMenuStrip = menu, Visible = true };
            tray.DoubleClick += delegate { Dispatcher.BeginInvoke(new Action(RestoreFromTray)); };
            UpdateTray();
        }
        private void UpdateTray()
        {
            if (tray == null) return;
            trayCancel.Enabled = Engine.IsActive;
            string text = (dryRun ? "[模拟] " : "") + "定时关机" + (Engine.IsActive ? " · 剩余 " + Math.Ceiling(Engine.Remaining.TotalMinutes).ToString("0") + " 分钟" : " · 无待执行任务");
            if (tray.Text != text) tray.Text = text;
        }
        public void RestoreFromTray()
        {
            if (disposed) return;
            Show(); WindowState = WindowState.Normal; ShowInTaskbar = true; Activate(); Render();
        }
        private void HideToTray()
        {
            if (!live) return;
            if (overlay.Visibility == Visibility.Visible) DismissConfirmation();
            Topmost = false; Hide(); ShowInTaskbar = false;
            if (firstHide && tray != null)
            {
                firstHide = false;
                tray.ShowBalloonTip(3500,"已收起到系统托盘", Engine.IsActive ? "倒计时仍在运行。双击托盘图标可返回。" : "当前没有关机任务。双击托盘图标可返回。",Forms.ToolTipIcon.Info);
            }
        }
        private void RequestExit()
        {
            RestoreFromTray();
            if (Engine.State == TimerState.Requesting) { status = "关机请求已提交，结果返回前请稍候。"; Render(); return; }
            if (Engine.IsBusy)
                ShowConfirmation("取消任务并退出？", "退出后，当前倒计时将被取消。", "选择继续计时将返回窗口；本软件不会保存或恢复未完成任务。", "取消并退出", "继续计时", delegate { Engine.Cancel(); ExitApplication(); }, true);
            else ExitApplication();
        }
        private void ExitApplication() { allowClose = true; Dispose(); Close(); Application.Current.Shutdown(); }
        private void OnClosing(object sender, CancelEventArgs e)
        {
            if (allowClose || !live) return;
            e.Cancel = true; HideToTray();
        }
        public void PrepareForSessionEnd() { allowClose = true; Engine.Cancel(); Dispose(); }
        private IntPtr WindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == 0x001A || msg == 0x031A) ApplySystemTheme();
            return IntPtr.Zero;
        }
        private void ApplySystemTheme() { if (disposed) return; theme.Apply(null); Render(); }
        private void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (!disposed && !Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(ApplySystemTheme));
        }
        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (disposed || Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (disposed) return;
                if (e.Mode == PowerModes.Suspend) Engine.Suspend();
                else if (e.Mode == PowerModes.Resume) { Engine.Resume(); warningPresented = false; PresentWarningIfNeeded(); Render(); }
            }));
        }
        public void PreviewTheme(string name) { if (live) throw new InvalidOperationException(); theme.Apply(name); Render(); }
        public void PreviewRender() { if (live) throw new InvalidOperationException(); Render(); }
        public void Dispose()
        {
            if (disposed) return; disposed = true;
            timer.Stop();
            if (live) { SystemEvents.UserPreferenceChanged -= OnPreferenceChanged; SystemEvents.PowerModeChanged -= OnPowerModeChanged; }
            if (source != null) source.RemoveHook(WindowMessage);
            if (tray != null)
            {
                var menu = tray.ContextMenuStrip; var icon = tray.Icon;
                tray.Visible = false; tray.Dispose();
                if (menu != null) menu.Dispose(); if (icon != null) icon.Dispose(); tray = null;
            }
        }
    }
}
