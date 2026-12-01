using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace ConsoleHub
{
    /// <summary>
    /// 1.4-9: per-game launch splash (background art, cover, name, "Starting …") while the game boots.
    /// Never takes focus (NOACTIVATE, Win32-owned by Playnite like the toasts); fades out as soon as another
    /// process holds the foreground (the game), when the start is cancelled or the game ends, at the latest after 25 s.
    /// </summary>
    internal static class LaunchSplash
    {
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);

        internal static Reporter Rep;   // set by the plugin
        private static Window win;
        private static DispatcherTimer timer;
        private static DateTime shownAt;
        /// <summary>Process Playnite started (OnGameStarted); 0 until then or when unknown (store launchers).</summary>
        internal static int GamePid;

        public static void Show(IPlayniteAPI api, Game g)
        {
            try
            {
                if (g == null || !HubSettings.Current.LaunchSplash) return;
                Hide(true);
                GamePid = 0;
                var cover = GameMedia.Bitmap(Path(api, g.CoverImage), 520);
                var back = GameMedia.Bitmap(Path(api, g.BackgroundImage), 1280);
                var root = new Grid { Background = new SolidColorBrush(Tokens.Base) };
                if (back != null)
                    root.Children.Add(new Image { Source = back, Stretch = Stretch.UniformToFill, Opacity = 0.35, Effect = new BlurEffect { Radius = 24, RenderingBias = RenderingBias.Performance } });
                root.Children.Add(new Border { Background = new LinearGradientBrush(Color.FromArgb(0x40, 0, 0, 0), Color.FromArgb(0xE6, 0, 0, 0), 90) });
                var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                if (cover != null)
                {
                    var h = 460.0; var w = cover.PixelHeight > 0 ? h * cover.PixelWidth / cover.PixelHeight : h * 0.7;
                    sp.Children.Add(new Border
                    {
                        Width = w, Height = h, CornerRadius = new CornerRadius(Tokens.RadiusM), ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Center,
                        Background = new ImageBrush(cover) { Stretch = Stretch.UniformToFill },
                        Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 0, Opacity = 0.7 }
                    });
                }
                var name = HubOverlay.T(g.Name, Tokens.TypeDisplay, HubOverlay.TextBrush, HubOverlay.Display, FontWeights.Bold);
                name.HorizontalAlignment = HorizontalAlignment.Center; name.TextAlignment = TextAlignment.Center; name.TextWrapping = TextWrapping.Wrap; name.MaxWidth = 1100; name.Margin = new Thickness(0, 34, 0, 8);
                sp.Children.Add(name);
                var status = HubOverlay.T(L.T("Starting …"), Tokens.TypeBody, HubOverlay.DimBrush);
                status.HorizontalAlignment = HorizontalAlignment.Center;
                sp.Children.Add(status);
                var bar = new Border { Height = 4, Width = 220, CornerRadius = new CornerRadius(2), Background = HubOverlay.AccentBrush, Margin = new Thickness(0, 18, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
                sp.Children.Add(bar);
                root.Children.Add(sp);

                win = new Window
                {
                    WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false, Focusable = false,
                    Left = 0, Top = 0, Width = SystemParameters.PrimaryScreenWidth, Height = SystemParameters.PrimaryScreenHeight, Content = root, Opacity = 0, Title = "Lumen launch splash"
                };
                var ww = win;
                ww.SourceInitialized += (s, e) =>
                {
                    var hw = new WindowInteropHelper(ww).Handle;
                    SetWindowLong(hw, -20, GetWindowLong(hw, -20) | 0x08000000 | 0x00000080 | 0x00000020);   // NOACTIVATE | TOOLWINDOW | TRANSPARENT (no input)
                    try { var pw = HubOverlay.PlayniteWindow(); var hp = pw == null ? IntPtr.Zero : new WindowInteropHelper(pw).Handle; if (hp != IntPtr.Zero) SetWindowLong(hw, -8, hp.ToInt32()); } catch { }
                };
                ww.Loaded += (s, e) =>
                {
                    ww.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, Tokens.MotionStd));
                    if (!HubSettings.Current.ReducedMotion)
                        bar.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0.35, TimeSpan.FromMilliseconds(700)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
                };
                ww.Show();
                shownAt = DateTime.Now;
                timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                timer.Tick += (s, e) =>
                {
                    var age = (DateTime.Now - shownAt).TotalSeconds;
                    // the game's own window in front (another program taking the foreground is not the game)
                    bool front = false;
                    if (age > 0.8)
                    {
                        if (GamePid > 0) { var gw = Native.GameWindow(GamePid); front = gw != IntPtr.Zero && gw == Native.GetForegroundWindow(); }
                        else { var fg = Native.ForegroundPid(); front = age > 4 && fg != 0 && fg != Native.OwnPid; }
                    }
                    if (age > 25 || front) { Rep?.Line($"Launch splash: hidden after {age:0.0} s ({(front ? "game in front" : "time limit")})"); Hide(); }
                };
                timer.Start();
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Launch splash"); Hide(true); }
        }

        public static void Hide(bool now = false)
        {
            try
            {
                timer?.Stop(); timer = null;
                var w = win; win = null;
                if (w == null) return;
                if (now) { w.Close(); return; }
                var a = new DoubleAnimation(0, Tokens.MotionStd);
                a.Completed += (s, e) => { try { w.Close(); } catch { } };
                w.BeginAnimation(UIElement.OpacityProperty, a);
            }
            catch { }
        }

        private static string Path(IPlayniteAPI api, string img)
        {
            if (string.IsNullOrEmpty(img)) return null;
            try { var p = api.Database.GetFullFilePath(img); return System.IO.File.Exists(p) ? p : null; } catch { return null; }
        }
    }
}
