using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ConsoleHub
{
    /// <summary>
    /// N5 (Dev tab): small frame-rate readout in the top left corner. Counts WPF frames (CompositionTarget.Rendering,
    /// one per unique RenderingTime) - WPF only renders when something changes, so an idle screen shows a low value.
    /// Click-through, never activates, shown only while a Playnite/Lumen window is in front (never over other programs or games).
    /// </summary>
    internal static class FpsOverlay
    {
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);

        private static Window win;
        private static TextBlock text;
        private static DispatcherTimer timer;
        private static TimeSpan lastRender;
        private static readonly Stopwatch clock = new Stopwatch();
        private static int frames;
        private static double lastFrameMs, worstMs;
        private static readonly int ownPid = Process.GetCurrentProcess().Id;

        /// <summary>Show or hide according to the setting.</summary>
        public static void Apply()
        {
            if (HubSettings.Current.FpsOverlay) Start(); else Stop();
        }

        private static void Start()
        {
            if (win != null) return;
            text = HubOverlay.T("– FPS", 18, HubOverlay.TextBrush, null, FontWeights.SemiBold);
            text.FontFamily = new FontFamily("Consolas, Segoe UI");
            var b = new Border { Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 6, 12, 6), Child = text };
            win = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false, Focusable = false, SizeToContent = SizeToContent.WidthAndHeight, Left = 12, Top = 12, Content = b, Topmost = true, Visibility = Visibility.Hidden };
            win.SourceInitialized += (s, e) =>
            {
                var h = new WindowInteropHelper(win).Handle;
                SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000 | 0x00000080 | 0x00000020);   // NOACTIVATE | TOOLWINDOW | TRANSPARENT
            };
            win.Show(); win.Visibility = Visibility.Hidden;
            frames = 0; worstMs = 0; lastFrameMs = 0; clock.Restart();
            CompositionTarget.Rendering += OnRender;
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            timer.Tick += (s, e) => Tick();
            timer.Start();
            ConsoleHubPlugin.Log.Info("FPS overlay on");
        }

        private static void Stop()
        {
            if (win == null) return;
            CompositionTarget.Rendering -= OnRender;
            timer?.Stop(); timer = null;
            try { win.Close(); } catch { }
            win = null; text = null;
            ConsoleHubPlugin.Log.Info("FPS overlay off");
        }

        private static void OnRender(object sender, EventArgs e)
        {
            var re = e as RenderingEventArgs;
            if (re != null) { if (re.RenderingTime == lastRender) return; lastRender = re.RenderingTime; }
            var now = clock.Elapsed.TotalMilliseconds;
            if (lastFrameMs > 0 && now - lastFrameMs < 1000) worstMs = Math.Max(worstMs, now - lastFrameMs);
            lastFrameMs = now; frames++;
        }

        private static void Tick()
        {
            if (win == null) return;
            // visible only while one of our windows is in front and no game runs
            var show = Native.ForegroundPid() == ownPid && !HubOverlay.GameRunning();
            var v = show ? Visibility.Visible : Visibility.Hidden;
            if (win.Visibility != v) win.Visibility = v;
            var span = clock.Elapsed.TotalMilliseconds;
            var fps = frames / Math.Max(0.001, span / 1000.0);
            text.Text = $"{fps,3:0} FPS  ·  max {Math.Min(worstMs, 999),3:0} ms" + (frames < 5 || fps >= 50 ? "" : fps >= 30 ? "  !" : "  !!");   // 1.3-4: level also as marks, not colour alone
            text.Foreground = fps >= 50 || frames < 5 ? HubOverlay.TextBrush : fps >= 30 ? Brushes.Gold : Brushes.OrangeRed;
            frames = 0; worstMs = 0; lastFrameMs = 0; clock.Restart();
        }
    }
}
