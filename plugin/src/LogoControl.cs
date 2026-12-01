using Playnite.SDK;
using Playnite.SDK.Controls;
using Playnite.SDK.Models;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace ConsoleHub
{
    /// <summary>
    /// Theme element "ConsoleHub_Logo": shows the game logo (Extra Metadata Loader or own cache,
    /// loaded automatically from Steam for Steam games) – otherwise the title in large type.
    /// </summary>
    public class LogoControl : PluginUserControl
    {
        private static readonly Guid SteamPlugin = Guid.Parse("cb91dfc9-b977-43bf-8e70-55f46e410fab");
        private static readonly ConcurrentDictionary<Guid, bool> failed = new ConcurrentDictionary<Guid, bool>();
        internal static string CacheDir;
        internal static FontFamily TitleFont = new FontFamily("Segoe UI Variable Display, Segoe UI");
        private readonly Image image = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
        // R4: no logo -> Lumen wordmark instead of plain title text
        private readonly ContentControl title = new ContentControl { Focusable = false, VerticalAlignment = VerticalAlignment.Bottom };
        private Guid current;

        public LogoControl()
        {
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            image.Effect = new DropShadowEffect { ShadowDepth = 0, BlurRadius = 24, Opacity = 0.7 };
            var g = new Grid();
            g.Children.Add(title); g.Children.Add(image);
            Content = g;
        }

        public override void GameContextChanged(Game oldContext, Game newContext)
        {
            current = newContext?.Id ?? Guid.Empty;
            image.Source = null;
            title.Content = newContext == null ? null : Wordmark.Element(newContext.Name, 58);
            title.Visibility = Visibility.Visible;
            if (newContext == null) return;
            var file = FindLogo(newContext);
            if (file != null) Show(file);
            else if (newContext.PluginId == SteamPlugin && !failed.ContainsKey(newContext.Id) && !string.IsNullOrEmpty(newContext.GameId))
            {
                var g = newContext;
                Task.Run(() =>
                {
                    var f = DownloadSteamLogo(g);
                    if (f != null) Dispatcher.BeginInvoke(new Action(() => { if (current == g.Id) Show(f); }));
                });
            }
        }

        private void Show(string file)
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.UriSource = new Uri(file); bmp.DecodePixelHeight = 380; bmp.EndInit(); bmp.Freeze();
                // logos that are too dark are unreadable on the dark background -> better show the title
                if (Luminance(bmp) < 0.28) return;
                var trimmed = GameMedia.TrimTransparent(bmp);   // 1.3 (L-10): no transparent margins
                if (trimmed == null) return;                    // fully transparent file: keep the title text
                image.Source = trimmed;
                title.Visibility = Visibility.Collapsed;
            }
            catch { }
        }

        /// <summary>Average brightness (0..1) of the visible pixels of an image.</summary>
        private static double Luminance(BitmapSource src)
        {
            try
            {
                var conv = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
                int w = conv.PixelWidth, h = conv.PixelHeight, stride = w * 4;
                var px = new byte[stride * h];
                conv.CopyPixels(px, stride, 0);
                double sum = 0, weight = 0;
                for (int i = 0; i < px.Length; i += 16) // every 4th pixel is enough
                {
                    var a = px[i + 3] / 255.0;
                    if (a < 0.2) continue;
                    sum += a * (0.0722 * px[i] + 0.7152 * px[i + 1] + 0.2126 * px[i + 2]) / 255.0;
                    weight += a;
                }
                return weight > 0 ? sum / weight : 1;
            }
            catch { return 1; }
        }

        private static string FindLogo(Game g)
        {
            var em = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Playnite", "ExtraMetadata", "games", g.Id.ToString(), "Logo.png");
            if (File.Exists(em)) return em;
            var own = Path.Combine(CacheDir ?? "", g.Id + ".png");
            return File.Exists(own) ? own : null;
        }

        private static string DownloadSteamLogo(Game g)
        {
            try
            {
                if (!long.TryParse(g.GameId, out _)) return null;
                Directory.CreateDirectory(CacheDir);
                var target = Path.Combine(CacheDir, g.Id + ".png");
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using (var wc = new TimedWebClient())
                {
                    wc.DownloadFile($"https://cdn.cloudflare.steamstatic.com/steam/apps/{g.GameId}/logo.png", target);
                }
                return new FileInfo(target).Length > 500 ? target : null;
            }
            catch { failed[g.Id] = true; return null; }
        }
    }

    /// <summary>Replacement for "Prevent Sleep": prevents standby/screen-off while a game or an app is running.</summary>
    internal class SleepGuard : IDisposable
    {
        private readonly System.Threading.Thread thread;
        private readonly System.Threading.AutoResetEvent signal = new System.Threading.AutoResetEvent(false);
        private volatile int active;
        private volatile bool stop;

        public SleepGuard()
        {
            // SetThreadExecutionState applies per thread -> own, permanently running thread
            thread = new System.Threading.Thread(() =>
            {
                while (!stop)
                {
                    Native.SetThreadExecutionState(active > 0
                        ? Native.ES_CONTINUOUS | Native.ES_SYSTEM_REQUIRED | Native.ES_DISPLAY_REQUIRED
                        : Native.ES_CONTINUOUS);
                    signal.WaitOne();
                }
                Native.SetThreadExecutionState(Native.ES_CONTINUOUS);
            }) { IsBackground = true, Name = "ConsoleHub-SleepGuard" };
            thread.Start();
        }

        public void GameStarted() { active++; signal.Set(); }
        public void GameStopped() { active = Math.Max(0, active - 1); signal.Set(); }
        public void Dispose() { stop = true; signal.Set(); }
    }
}
