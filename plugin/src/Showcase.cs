using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ConsoleHub
{
    /// <summary>Sounds of the hub (assets\*.wav). Own switch sounds per console: C:\Emulation\Musik\&lt;console&gt;\_wechsel.wav</summary>
    internal static class HubSound
    {
        internal static string AssetDir;
        private static readonly Dictionary<string, MediaPlayer> cache = new Dictionary<string, MediaPlayer>();

        public static void Play(string name, double volume = 0.5) => PlayFile(Path.Combine(AssetDir ?? "", name + ".wav"), volume);

        public static void PlayFile(string file, double volume = 0.5)
        {
            if (HubSettings.Current?.SoundCues == true && Path.GetFileNameWithoutExtension(file ?? "") == "error") ShowError();   // 1.3-7, also with sounds off
            if (!HubSettings.Current.Sounds || string.IsNullOrEmpty(file) || !File.Exists(file)) return;
            var d = Application.Current?.Dispatcher; if (d == null) return;
            d.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (!cache.TryGetValue(file, out var p)) { p = new MediaPlayer(); p.Open(new Uri(file)); cache[file] = p; }
                    p.Volume = volume * Math.Max(0, Math.Min(100, HubSettings.Current.SoundVolume)) / 100.0; p.Position = TimeSpan.Zero; p.Play();
                }
                catch { }
            }));
        }

        /// <summary>1.3-7: the "not possible" sound as a visible message - unless the caller shows its own message right away.</summary>
        private static void ShowError()
        {
            var d = Application.Current?.Dispatcher; if (d == null) return;
            var asked = DateTime.Now;
            d.BeginInvoke(new Action(() =>
            {
                var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                t.Tick += (s, e) => { t.Stop(); if (Toast.LastAt < asked.AddMilliseconds(-200)) Toast.Info(L.T("Not possible"), L.T("That did not work – details on the Status page"), "\uE7BA"); };
                t.Start();
            }));
        }

        public static void ConsoleSwitched(string console)
        {
            var own = Path.Combine(MusicPlayer.Root, console ?? "", "_wechsel.wav");
            if (File.Exists(own)) PlayFile(own, 0.6); else Play("switch", 0.35);
        }
    }

    internal static class GameMedia
    {
        internal static IPlayniteAPI Api;
        public static string Dir(Game g) => Path.Combine(Api.Paths.ConfigurationPath, "ExtraMetadata", "games", g.Id.ToString());
        public static string Trailer(Game g)
        {
            foreach (var n in new[] { "VideoTrailer.mp4", "VideoMicrotrailer.mp4" }) { var f = Path.Combine(Dir(g), n); if (File.Exists(f)) return f; }
            return null;
        }
        public static string Logo(Game g)
        {
            var f = Path.Combine(Dir(g), "Logo.png"); if (File.Exists(f)) return f;
            var own = Path.Combine(LogoControl.CacheDir ?? "", g.Id + ".png");
            return File.Exists(own) ? own : null;
        }
        public static string Full(string dbPath)
        {
            if (string.IsNullOrEmpty(dbPath)) return null;
            try { var f = Api.Database.GetFullFilePath(dbPath); return File.Exists(f) ? f : null; } catch { return null; }
        }
        /// <summary>Background only if it is landscape (some metadata supplies age-rating images or similar).</summary>
        public static string Background(Game g)
        {
            var f = Full(g.BackgroundImage);
            if (f == null) return null;
            try
            {
                using (var fs = File.OpenRead(f))
                {
                    var fr = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
                    return fr.PixelWidth >= fr.PixelHeight * 1.25 ? f : null;
                }
            }
            catch { return f; }
        }

        public static bool IsApp(Game g) => (g.Platforms?.Any(p => p.Name == "Apps") ?? false) || (g.GameId ?? "").StartsWith(Apps.GameIdPrefix);

        public static BitmapImage Bitmap(string file, int decodeWidth = 0)
        {
            if (file == null) return null;
            try
            {
                var b = new BitmapImage(); b.BeginInit(); b.UriSource = new Uri(file); b.CacheOption = BitmapCacheOption.OnLoad;
                if (decodeWidth > 0) b.DecodePixelWidth = decodeWidth;
                b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile; b.EndInit(); b.Freeze(); return b;
            }
            catch { return null; }
        }

        /// <summary>1.3 (L-10): logo decoded and cut to its visible pixels (many logos carry wide transparent margins and looked small / off-centre).</summary>
        public static BitmapSource LogoBitmap(string file, int decodeWidth = 0) => TrimTransparent(Bitmap(file, decodeWidth));

        /// <summary>1.3 (L-10): crop fully transparent margins (alpha &lt;= 12). Keeps the original when the image has no alpha,
        /// the margin is tiny, the visible part would be implausibly small, or anything fails. A fully transparent image gives null.</summary>
        public static BitmapSource TrimTransparent(BitmapSource src)
        {
            if (src == null) return null;
            try
            {
                if (!src.Format.Equals(PixelFormats.Bgra32) && !src.Format.Equals(PixelFormats.Pbgra32) && !src.Format.Equals(PixelFormats.Prgba64) &&
                    !src.Format.Equals(PixelFormats.Rgba64) && !src.Format.Equals(PixelFormats.Indexed8) && !src.Format.Equals(PixelFormats.Indexed4)) return src;
                var conv = src.Format.Equals(PixelFormats.Bgra32) ? src : new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
                int w = conv.PixelWidth, h = conv.PixelHeight, stride = w * 4;
                if (w < 8 || h < 8) return src;
                var px = new byte[stride * h];
                conv.CopyPixels(px, stride, 0);
                int x0 = w, y0 = h, x1 = -1, y1 = -1;
                for (int y = 0; y < h; y++)
                {
                    int row = y * stride;
                    for (int x = 0; x < w; x++)
                        if (px[row + x * 4 + 3] > 12) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
                }
                if (x1 < 0) return null;                                                    // fully transparent = no logo (the title text shows instead)
                int cw = x1 - x0 + 1, ch = y1 - y0 + 1;
                if (cw < w * 0.08 || ch < h * 0.08) return src;                             // a speck - keep the original
                if (cw >= w - 4 && ch >= h - 4) return src;                                 // nothing worth cutting
                int pad = Math.Max(1, Math.Min(cw, ch) / 100);
                x0 = Math.Max(0, x0 - pad); y0 = Math.Max(0, y0 - pad);
                cw = Math.Min(w - x0, cw + 2 * pad); ch = Math.Min(h - y0, ch + 2 * pad);
                var crop = new CroppedBitmap(conv, new Int32Rect(x0, y0, cw, ch));
                crop.Freeze();
                return crop;
            }
            catch { return src; }
        }
    }

    /// <summary>
    /// B1 – "Big Art" view (press right stick): full-screen background image, logo, key info, trailer plays.
    /// ◀ ▶ pages through the current list, Ⓐ plays, Ⓨ sound on/off, Ⓑ back.
    /// </summary>
    internal static class BigArt
    {
        private static IPlayniteAPI api;
        private static List<Game> list; private static int index;
        private static Grid root; private static Image bg; private static Image logo; private static TextBlock meta, desc; private static ContentControl title;
        private static MediaElement video; private static DispatcherTimer videoDelay; private static bool sound = true;

        public static void Open(IPlayniteAPI a)
        {
            api = a;
            list = api.MainView.FilteredGames?.ToList() ?? new List<Game>();
            var sel = api.MainView.SelectedGames?.FirstOrDefault();
            if (sel == null || list.Count == 0) return;
            index = Math.Max(0, list.FindIndex(g => g.Id == sel.Id));
            Build();
            HubOverlay.ShowContent(root, OverlayLayout.Full, Pad, Closed, null, 0.35, 0.25);
            ShowGame();
        }

        private static void Build()
        {
            root = new Grid { ClipToBounds = true };
            root.Unloaded += (s, e) => { videoDelay?.Stop(); StopVideo(); };
            // S5g mouse: wheel pages through the games like ◀ ▶ (click does not launch – too easy to start a game by accident)
            root.Background = Brushes.Transparent;
            root.PreviewMouseWheel += (s, e) => { e.Handled = true; Pad(e.Delta < 0 ? PadButton.Right : PadButton.Left); };
            bg = new Image { Stretch = Stretch.UniformToFill, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1) };
            RenderOptions.SetBitmapScalingMode(bg, BitmapScalingMode.Linear);   // S5g FPS: the endless 1.00-1.08 zoom re-samples every frame; linear is enough at this scale
            video = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, Stretch = Stretch.UniformToFill, Opacity = 0, IsMuted = false };
            video.MediaEnded += (s, e) => { video.Position = TimeSpan.Zero; video.Play(); };
            root.Children.Add(bg); root.Children.Add(video);
            root.Children.Add(new Border { Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Tokens.Black(0xE6), 0), new GradientStop(Tokens.Black(0x55), 0.45), new GradientStop(Tokens.Black(0), 0.75) }, new Point(0, 1), new Point(0.7, 0)) });
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(110, 0, 0, 110), MaxWidth = 900 };
            logo = new Image { MaxHeight = 220, MaxWidth = 700, HorizontalAlignment = HorizontalAlignment.Left, Stretch = Stretch.Uniform, Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 0, Opacity = 0.8 } };
            logo.CacheMode = new BitmapCache();   // S5g FPS: the zooming background dirties the logo every frame; cache the shadowed logo once
            title = new ContentControl { Focusable = false }; // R4: Lumen wordmark when there is no logo
            meta = HubOverlay.T("", 22, new SolidColorBrush(Tokens.White(0xDD))); meta.Margin = new Thickness(2, 22, 0, 0);
            desc = HubOverlay.T("", 19, HubOverlay.DimBrush); desc.TextWrapping = TextWrapping.Wrap; desc.TextTrimming = TextTrimming.CharacterEllipsis; desc.MaxHeight = 84; desc.Margin = new Thickness(2, 14, 0, 0);
            // 4.0 S3R/F9: same key-cap hint pills as every other screen (no hairline - floats over the artwork)
            var hint = Hints.Bar(L.T("Ⓐ Play   ◀ ▶ Browse   Ⓨ Sound   Ⓑ Back"), false); hint.Margin = new Thickness(0, 30, 0, 0);
            info.Children.Add(logo); info.Children.Add(title); info.Children.Add(meta); info.Children.Add(desc); info.Children.Add(hint);
            root.Children.Add(info);
            videoDelay = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
            videoDelay.Tick += (s, e) => { videoDelay.Stop(); StartVideo(); };
        }

        private static void ShowGame()
        {
            var g = list[index];
            StopVideo();
            // S5g FPS: decode background + logo off the UI thread (frozen bitmaps); apply only if the user has not paged on meanwhile
            var bgFile = GameMedia.Background(g) ?? GameMedia.Full(g.CoverImage);
            var lg = GameMedia.Logo(g);
            var want = index; var shown = root;
            System.Threading.Tasks.Task.Run(() =>
            {
                var bgBmp = GameMedia.Bitmap(bgFile, 1920); var lgBmp = GameMedia.LogoBitmap(lg, 900);
                shown?.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (root == null || root != shown || index != want) return;
                    bg.Source = bgBmp;
                    var st = (ScaleTransform)bg.RenderTransform;
                    if (!HubSettings.Current.ReducedMotion)   // 1.3-6: no endless zoom with reduced motion
                    {
                        var ken = new DoubleAnimation(1.0, 1.08, TimeSpan.FromSeconds(24)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
                        st.BeginAnimation(ScaleTransform.ScaleXProperty, ken); st.BeginAnimation(ScaleTransform.ScaleYProperty, ken);
                    }
                    logo.Source = lgBmp;
                    logo.Visibility = lgBmp != null ? Visibility.Visible : Visibility.Collapsed;
                    title.Content = lgBmp == null ? Wordmark.Element(g.Name, 72, 3) : null; title.Visibility = lgBmp == null ? Visibility.Visible : Visibility.Collapsed;
                }));
            });
            var parts = new List<string> { Duplicates.Console(g) };
            if (g.ReleaseYear.HasValue) parts.Add(g.ReleaseYear.ToString());
            if (g.Playtime > 0) parts.Add(L.T($"{g.Playtime / 3600} h {g.Playtime % 3600 / 60} min played"));
            var ttb = MoreData.ReadTtb(g.Id); if (ttb != null && ttb.Normally > 0) parts.Add(L.T($"approx. {Math.Round(ttb.Normally / 3600.0)} h to beat"));
            var ach = MoreData.ReadAch(g.Id); if (ach != null && ach.Items.Count > 0) parts.Add(L.T($"Achievements {ach.Items.Count(i => i.Unlocked)}/{ach.Items.Count}"));
            meta.Text = string.Join("   ·   ", parts);
            desc.Text = Plain(g.Description);
            root.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.4, 1, Tokens.MotionStd));
            videoDelay.Stop(); videoDelay.Start();
            try { api.MainView.SelectGame(g.Id); } catch { }
        }

        internal static string Plain(string html)
        {
            if (string.IsNullOrEmpty(html)) return "";
            var t = System.Text.RegularExpressions.Regex.Replace(html, "<[^>]+>", " ");
            t = System.Net.WebUtility.HtmlDecode(t);
            return System.Text.RegularExpressions.Regex.Replace(t, @"\s+", " ").Trim();
        }

        private static void StartVideo()
        {
            var f = GameMedia.Trailer(list[index]);
            if (f == null) return;
            try
            {
                video.Source = new Uri(f); video.IsMuted = !sound; video.Volume = 0.6; video.Play();
                var fade = new DoubleAnimation(1, Tokens.MotionLong);
                // S5g FPS: once the trailer covers the screen, stop drawing the zooming background under it (only if the video really opened)
                fade.Completed += (s, e) => { if (video.Source != null && video.NaturalVideoWidth > 0) bg.Visibility = Visibility.Hidden; };
                video.BeginAnimation(UIElement.OpacityProperty, fade);
                MusicPlayer.Current?.SetVideoPlaying(sound);
            }
            catch { }
        }

        private static void StopVideo()
        {
            if (bg != null) bg.Visibility = Visibility.Visible;
            try { video.BeginAnimation(UIElement.OpacityProperty, null); video.Opacity = 0; video.Stop(); video.Source = null; } catch { }
            MusicPlayer.Current?.SetVideoPlaying(false);
        }

        private static bool Pad(PadButton b)
        {
            switch (b)
            {
                case PadButton.Left: if (index > 0) { index--; HubSound.Play("tick", 0.3); ShowGame(); } return true;
                case PadButton.Right: if (index < list.Count - 1) { index++; HubSound.Play("tick", 0.3); ShowGame(); } return true;
                case PadButton.Y: sound = !sound; video.IsMuted = !sound; MusicPlayer.Current?.SetVideoPlaying(sound && video.Source != null); return true;
                case PadButton.A: { var g = list[index]; HubOverlay.Close(); api.StartGameSafe(g.Id); return true; }
            }
            return false;
        }

        private static void Closed() { videoDelay?.Stop(); StopVideo(); root = null; }
    }

    /// <summary>B3 – Screensaver/attract mode: after idle time trailers and backgrounds play; any button ends it.</summary>
    internal static class Screensaver
    {
        [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
        [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO i);
        private static uint LastSystemInput() { var i = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO)) }; GetLastInputInfo(ref i); return i.dwTime; }

        public static bool Active { get; private set; }
        private static IPlayniteAPI api; private static Func<bool> allowed; private static Func<DateTime> padInput;
        private static Grid root; private static Image a, b; private static MediaElement video; private static ContentControl name; private static Image logo;
        private static DispatcherTimer next, watch; private static DateTime padAtStart;
        private static readonly Random rnd = new Random();
        private static List<Game> pool;
        private static DateTime uiInput = DateTime.Now; private static Point lastMouse = new Point(-10, -10); private static DateTime uiAtStart;

        public static void Start(IPlayniteAPI api_, Func<bool> allowed_, Func<DateTime> padInput_)
        {
            api = api_; allowed = allowed_; padInput = padInput_;
            // input in the hub windows (keyboard, mouse with real movement) – Windows' idle time is unreliable here
            System.Windows.Input.KeyEventHandler key = (s, e) => uiInput = DateTime.Now;
            System.Windows.Input.MouseButtonEventHandler btn = (s, e) => uiInput = DateTime.Now;
            System.Windows.Input.MouseEventHandler move = (s, e) =>
            {
                var w = s as Window; if (w == null) return;
                var p = e.GetPosition(w);
                if (Math.Abs(p.X - lastMouse.X) + Math.Abs(p.Y - lastMouse.Y) > 6) { if (lastMouse.X > -1) uiInput = DateTime.Now; lastMouse = p; }
            };
            EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewKeyDownEvent, key, true);
            EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewMouseDownEvent, btn, true);
            EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewMouseMoveEvent, move, true);
            var check = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            check.Tick += (s, e) =>
            {
                var min = HubSettings.Current.ScreensaverMinutes;
                if (min <= 0 || Active || HubOverlay.IsOpen || !allowed()) return;
                var idle = DateTime.Now - (padInput() > uiInput ? padInput() : uiInput);
                if (idle.TotalMinutes >= min) Show();
            };
            check.Start();
        }

        private static bool preparing;

        /// <summary>4.0 S5: the game pool (file checks for ~3,800 games, ~1.4 s) is built off the UI thread, then the saver opens.</summary>
        public static void Show()
        {
            if (preparing || Active) return;
            if (HubSettings.Current.ScreensaverStyle != 0) { ShowCalm(HubSettings.Current.ScreensaverStyle); return; }   // N3: no game pool needed
            preparing = true;
            System.Threading.Tasks.Task.Run(() =>
            {
                List<Game> list = null;
                try { list = api.Database.Games.Where(g => g.IsInstalled && !g.Hidden && !GameMedia.IsApp(g) && (GameMedia.Background(g) != null || GameMedia.Trailer(g) != null)).ToList(); }
                catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, L.T("Screensaver")); }
                Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
                {
                    preparing = false;
                    if (list == null || Active) return;
                    pool = list;
                    ShowNow();
                }));
            });
        }

        private static void ShowNow()
        {
            ConsoleHubPlugin.Log.Info($"Screensaver: start ({pool.Count} games)");
            if (pool.Count == 0) return;
            root = new Grid { ClipToBounds = true, Background = Brushes.Black };
            root.Unloaded += (s, e) => { if (Active) Stop(); };
            a = new Image { Stretch = Stretch.UniformToFill, RenderTransformOrigin = new Point(0.5, 0.5) };
            b = new Image { Stretch = Stretch.UniformToFill, RenderTransformOrigin = new Point(0.5, 0.5), Opacity = 0 };
            video = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, Stretch = Stretch.UniformToFill, IsMuted = true, Opacity = 0 };
            video.MediaEnded += (s, e) => Next();
            root.Children.Add(a); root.Children.Add(b); root.Children.Add(video);
            root.Children.Add(new Border { Background = new LinearGradientBrush(Tokens.Black(0), Tokens.Black(0xC0), 90) });
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(90, 0, 0, 80) };
            logo = new Image { MaxHeight = 140, MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left, Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 0 } };
            name = new ContentControl { Focusable = false, Margin = new Thickness(0, 0, 0, 12) }; // R4: wordmark
            sp.Children.Add(logo); sp.Children.Add(name);
            sp.Children.Add(HubOverlay.T(L.T("Press any button"), 18, HubOverlay.DimBrush));
            root.Children.Add(sp);
            Active = true;
            HubOverlay.ShowContent(root, OverlayLayout.Full, _ => { HubOverlay.Close(); return true; }, Stop, null, 1.2, 0.6);
            // random console music from the music folders (1.2: folder scan off the UI thread)
            var musicFor = root;
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var dirs = Directory.GetDirectories(MusicPlayer.Root).Where(d => Directory.GetFiles(d).Any(x => new[] { ".mp3", ".m4a", ".aac", ".wma", ".wav", ".flac" }.Contains(Path.GetExtension(x).ToLowerInvariant()))).ToList();
                    if (dirs.Count == 0) return;
                    string pick; lock (rnd) pick = Path.GetFileName(dirs[rnd.Next(dirs.Count)]);
                    musicFor.Dispatcher.BeginInvoke(new Action(() => { if (Active && root == musicFor) MusicPlayer.Current?.PlayChannel(pick); }));
                }
                catch { }
            });
            next = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
            next.Tick += (s, e) => Next();
            StartWatch();
            MusicPlayer.Current?.SetVideoPlaying(false);
            Next();
        }

        /// <summary>N3: screensaver styles 1 (clock only, drifting against burn-in) and 2 (black). No music, no artwork.</summary>
        private static void ShowCalm(int style)
        {
            ConsoleHubPlugin.Log.Info($"Screensaver: start (style {style})");
            root = new Grid { Background = Brushes.Black };
            root.Unloaded += (s, e) => { if (Active) Stop(); };
            var canvas = new Canvas(); root.Children.Add(canvas);
            var sp = new StackPanel();
            var clock = HubOverlay.T("", 120, HubOverlay.TextBrush, HubOverlay.Display, FontWeights.Light);
            var date = HubOverlay.T("", 26, HubOverlay.DimBrush);
            sp.Children.Add(clock); sp.Children.Add(date);
            if (style == 1) canvas.Children.Add(sp);
            Action tick = () =>
            {
                var now = DateTime.Now; clock.Text = Tokens.Clock(now); date.Text = now.ToString("dddd, d MMMM", L.Culture);
                var w = root.ActualWidth > 0 ? root.ActualWidth : 1920; var h = root.ActualHeight > 0 ? root.ActualHeight : 1080;
                Canvas.SetLeft(sp, 120 + rnd.NextDouble() * Math.Max(0, w - 640)); Canvas.SetTop(sp, 120 + rnd.NextDouble() * Math.Max(0, h - 420));
            };
            root.Loaded += (s, e) => tick();
            Active = true;
            HubOverlay.ShowContent(root, OverlayLayout.Full, _ => { HubOverlay.Close(); return true; }, Stop, null, 1.2, 0.6);
            MusicPlayer.Current?.SetVideoPlaying(true);   // music pauses like during a video
            next = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            next.Tick += (s, e) => tick();
            if (style == 1) next.Start();
            StartWatch();
        }

        private static void StartWatch()
        {
            watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            // take the reference values only after opening (bringing the window to the front would count as input)
            var armedAt = DateTime.Now.AddMilliseconds(1200); var armed = false;
            watch.Tick += (s, e) =>
            {
                if (!armed) { if (DateTime.Now < armedAt) return; armed = true; uiAtStart = uiInput; padAtStart = padInput(); return; }
                if (uiInput > uiAtStart || padInput() > padAtStart.AddSeconds(0.5))
                {
                    ConsoleHubPlugin.Log.Info("Screensaver: input detected");
                    HubOverlay.Close();
                }
            };
            watch.Start();
        }

        private static void Next()
        {
            if (!Active) return;
            next.Stop();
            Playnite.SDK.Models.Game g; lock (rnd) g = pool[rnd.Next(pool.Count)];
            // 1.2: decode logo + 1920 px background off the UI thread (frozen bitmaps, like BigArt), then show
            var lg = GameMedia.Logo(g); var bgFile = GameMedia.Background(g) ?? GameMedia.Full(g.CoverImage); var shown = root;
            System.Threading.Tasks.Task.Run(() =>
            {
                ImageSource lgBmp = null, img = null;
                try { lgBmp = GameMedia.LogoBitmap(lg, 600); img = GameMedia.Bitmap(bgFile, 1920); } catch { }
                shown?.Dispatcher.BeginInvoke(new Action(() => { if (Active && root == shown) Show(g, lgBmp, img); }));
            });
        }

        private static void Show(Playnite.SDK.Models.Game g, ImageSource lgBmp, ImageSource img)
        {
            logo.Source = lgBmp; logo.Visibility = logo.Source != null ? Visibility.Visible : Visibility.Collapsed;
            name.Content = logo.Source == null ? Wordmark.Element(g.Name, 48) : null; name.Visibility = logo.Source == null ? Visibility.Visible : Visibility.Collapsed;
            var trailer = GameMedia.Trailer(g);
            if (trailer != null && rnd.NextDouble() < 0.6)
            {
                video.Source = new Uri(trailer); video.Play();
                video.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromSeconds(1)));
                next.Interval = TimeSpan.FromSeconds(25); next.Start();
                return;
            }
            video.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromSeconds(1)));
            try { video.Stop(); } catch { }
            var top = b.Opacity < 0.5 ? b : a; var bottom = top == a ? b : a;
            top.Source = img;
            var st = new ScaleTransform(1, 1); top.RenderTransform = st;
            if (!HubSettings.Current.ReducedMotion)   // 1.3-6: reduced motion = still images, cross-fade only
            {
                var ken = new DoubleAnimation(1.0, 1.12, TimeSpan.FromSeconds(14));
                st.BeginAnimation(ScaleTransform.ScaleXProperty, ken); st.BeginAnimation(ScaleTransform.ScaleYProperty, ken);
            }
            top.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromSeconds(1.5)));
            bottom.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromSeconds(1.5)));
            next.Interval = TimeSpan.FromSeconds(12); next.Start();
        }

        private static void Stop()
        {
            ConsoleHubPlugin.Log.Info("Screensaver: end");
            Active = false; next?.Stop(); watch?.Stop();
            MusicPlayer.Current?.PlayChannel(Library.CurrentConsole);
            try { video?.Stop(); video.Source = null; } catch { }
            root = null;
        }
    }

    /// <summary>
    /// B4 – Start screen "Lumen": animation (assets\boot.mp4 + boot.wav) and at the same time the quick checks
    /// (new games, duplicates, lists, data, covers, logos, achievements). It stays until these are done (at least the
    /// animation, at most 20 s); trailers, play time and updates continue in the background afterwards. Any button skips.
    /// </summary>
    internal static class BootIntro
    {
        public static void Play(Func<string> status, Func<bool> ready, Action after)
        {
            if (HubSettings.Current.ClassicIntro) { PlayClassic(status, ready, after); return; }
            PlayNative(status, ready, after);
        }

        /// <summary>4.0 S5f: native boot – the Lumen mark draws in, wordmark fades up letter by letter, hairline progress
        /// with the current check below; stays until the start checks are ready (min ~2.4 s, max 20 s), then fades into the main menu.</summary>
        private static void PlayNative(Func<string> status, Func<bool> ready, Action after)
        {
            var g = new Grid { Background = new SolidColorBrush(Color.FromRgb(7, 7, 12)) };
            // soft light behind the mark (neutral, no tint - owner F9)
            var halo = new System.Windows.Shapes.Ellipse { Width = 900, Height = 900, Opacity = 0, IsHitTestVisible = false,
                                     Fill = new RadialGradientBrush(Tokens.White(0x16), Tokens.White(0x00)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -120, 0, 0) };
            g.Children.Add(halo);
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 40) };
            var mark = LumenLogo.Build(132); mark.Root.HorizontalAlignment = HorizontalAlignment.Center; mark.Root.Margin = new Thickness(0, 0, 0, 46);
            sp.Children.Add(mark.Root);
            sp.Children.Add(LumenLogo.Wordmark(54, TimeSpan.FromSeconds(1.0), true));
            var line = new TextBlock { Text = "", FontSize = 18, Foreground = HubOverlay.DimBrush, FontFamily = HubOverlay.Ui, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 40, 0, 12), Opacity = 0 };
            sp.Children.Add(line);   // N9: the orbiting spark is the progress indicator (hairline bar no longer shown)
            g.Children.Add(sp);

            var started = DateTime.Now; var done = false;
            Action end = () =>
            {
                if (done) return; done = true;
                try { if (after != null) { after(); if (!Worlds.InMenu && !Setup.IsOpen) HubOverlay.Close(); } else HubOverlay.Close(); }
                catch (Exception ex) { ConsoleHubPlugin.Log.Error(ex, "Start screen -> main menu"); try { HubOverlay.Close(); } catch { } }
            };
            HubOverlay.ShowContent(g, OverlayLayout.Full, _ => true, null, null, 0.01, 0.6);   // not skippable: covers the start checks (3.2)
            HubSound.Play("boot", 0.45);
            LumenLogo.AnimateIn(mark, TimeSpan.FromSeconds(0.15));
            halo.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.2)) { BeginTime = TimeSpan.FromSeconds(0.8) });
            var t1 = TimeSpan.FromSeconds(1.6);
            line.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.5)) { BeginTime = t1 });
            // N9: while the start checks run, the spark orbits the ring (one turn per 1.4 s); reduced motion = no orbit
            var calm = HubSettings.Current.ReducedMotion;
            if (!calm) mark.SparkSpin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.4)) { RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromSeconds(1.3), EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
            var scale = new ScaleTransform(1, 1); sp.RenderTransformOrigin = new Point(0.5, 0.45); sp.RenderTransform = scale;
            // ready: the spark settles back into the gap, the mark grows a little and fades while the menu comes in
            Action outro = () =>
            {
                var a = mark.SparkSpin.Angle; a = a - 360 * Math.Floor(a / 360);
                mark.SparkSpin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(a, a < 1 ? 0 : 360, Tokens.Ms(320)) { EasingFunction = Tokens.EaseOut });
                var grow = new DoubleAnimation(1, 1.06, Tokens.Ms(520)) { BeginTime = Tokens.Ms(200), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow); scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
                halo.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, Tokens.Ms(450)) { BeginTime = Tokens.Ms(200) });
                line.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, Tokens.Ms(250)));
            };

            var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            g.Unloaded += (s, e) => tick.Stop();
            tick.Tick += (s, e) =>
            {
                if (done) { tick.Stop(); return; }
                if ((DateTime.Now - started).TotalSeconds < 4 && Native.GetForegroundWindow() != HubOverlay.Handle && Native.ForegroundPid() == Native.OwnPid) HubOverlay.BringToFront();
                var st = status?.Invoke();
                if (!string.IsNullOrEmpty(st) && line.Text != st) line.Text = st;
                var age = (DateTime.Now - started).TotalSeconds;
                var isReady = ready == null || ready();
                if (age >= 2.1 && isReady) { line.Text = L.T("Ready"); tick.Stop(); outro(); var t = new DispatcherTimer { Interval = Tokens.Ms(380) }; t.Tick += (o, x) => { t.Stop(); end(); }; t.Start(); }
                else if (age > 20) { tick.Stop(); end(); }
            };
            tick.Start();
        }

        private static void PlayClassic(Func<string> status, Func<bool> ready, Action after)
        {
            var f = Path.Combine(HubSound.AssetDir ?? "", "boot.mp4");
            if (!File.Exists(f)) { after?.Invoke(); return; }
            var me = new MediaElement { Source = new Uri(f), LoadedBehavior = MediaState.Manual, Stretch = Stretch.UniformToFill, IsMuted = true };
            var g = new Grid { Background = new SolidColorBrush(Color.FromRgb(7, 8, 12)) };
            g.Children.Add(me);
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 330, 0, 0) };
            var title = new TextBlock { Text = "LUMEN", FontSize = 76, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0 };
            title.FontFamily = LogoControl.TitleFont;
            // 4.0 S3R/F9: neutral glow (owner: no purple tint)
            title.Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 0, Color = Colors.White, Opacity = 0.35 };
            var sc = new ScaleTransform(1.25, 1.25); title.RenderTransformOrigin = new Point(0.5, 0.5); title.RenderTransform = sc;
            var line = new TextBlock { Text = "", FontSize = 18, Foreground = HubOverlay.DimBrush, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 26, 0, 10), Opacity = 0 };
            var barHost = new Grid { Width = 320, Height = 3, Background = new SolidColorBrush(Tokens.White(0x22)), Opacity = 0, ClipToBounds = true };
            var bar = new Border { Width = 110, Background = Tokens.Brush(Tokens.Pill), HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(Tokens.RadiusXS), RenderTransform = new TranslateTransform(-110, 0) };
            barHost.Children.Add(bar);
            sp.Children.Add(title); sp.Children.Add(line); sp.Children.Add(barHost);
            g.Children.Add(sp);

            var started = DateTime.Now; var done = false; var videoEnded = false;
            Action end = () =>
            {
                if (done) return; done = true;
                // 3.2: if the main menu fails, the start screen must not hang
                try { if (after != null) { after(); if (!Worlds.InMenu && !Setup.IsOpen) HubOverlay.Close(); } else HubOverlay.Close(); }   // R7: menu failed silently -> don't leave the boot screen up
                catch (Exception ex) { ConsoleHubPlugin.Log.Error(ex, "Start screen -> main menu"); try { HubOverlay.Close(); } catch { } }
            };
            me.MediaEnded += (s, e) => { videoEnded = true; me.Pause(); };
            me.MediaFailed += (s, e) => videoEnded = true;
            HubOverlay.ShowContent(g, OverlayLayout.Full, _ => true, null, null, 0.01, 0.8);   // 3.2: not skippable (covers the background checks)
            me.Play();
            HubSound.Play("boot", 0.45);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var t0 = TimeSpan.FromSeconds(1.3);
            title.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.0)) { BeginTime = t0 });
            sc.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.25, 1, TimeSpan.FromSeconds(1.4)) { BeginTime = t0, EasingFunction = ease });
            sc.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.25, 1, TimeSpan.FromSeconds(1.4)) { BeginTime = t0, EasingFunction = ease });
            var t1 = TimeSpan.FromSeconds(2.4);
            line.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.6)) { BeginTime = t1 });
            barHost.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.6)) { BeginTime = t1 });
            ((TranslateTransform)bar.RenderTransform).BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-110, 320, TimeSpan.FromSeconds(1.3)) { RepeatBehavior = RepeatBehavior.Forever, BeginTime = t1, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });

            var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            tick.Tick += (s, e) =>
            {
                if (done) { tick.Stop(); return; }
                // Playnite's main window only appears after startup and would otherwise cover it
                // Playnite's main window covers it at startup -> start screen back to the front (only within Playnite)
                if ((DateTime.Now - started).TotalSeconds < 4 && Native.GetForegroundWindow() != HubOverlay.Handle && Native.ForegroundPid() == Native.OwnPid) HubOverlay.BringToFront();
                var st = status?.Invoke();
                if (!string.IsNullOrEmpty(st) && line.Text != st) line.Text = st;
                var age = (DateTime.Now - started).TotalSeconds;
                var isReady = ready == null || ready();
                if ((age >= 6.6 || videoEnded) && isReady) { line.Text = L.T("Ready"); tick.Stop(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) }; t.Tick += (o, x) => { t.Stop(); end(); }; t.Start(); }
                else if (age > 20) { tick.Stop(); end(); }
            };
            tick.Start();
        }
    }
}
