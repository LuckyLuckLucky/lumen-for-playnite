using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ConsoleHub
{
    /// <summary>
    /// B7 – "Mit Effekten starten" (nur aus den Details; ein normaler Start bleibt ohne Effekt):
    /// Rahmen (Konsolen-Rahmen um das Bild) und/oder Röhren-Look (Zeilen + Wölbungs-Schatten), als durchklickbare Ebene über
    /// dem Emulator – funktioniert mit allen Emulatoren im randlosen Vollbild. Die Wahl wird pro Spiel gemerkt.
    /// </summary>
    internal static class Effects
    {
        [Flags] public enum Mode { None = 0, Bezel = 1, Crt = 2 }
        internal static IPlayniteAPI Api;
        private static readonly Dictionary<Guid, Mode> pending = new Dictionary<Guid, Mode>();
        private static Window overlay;
        private static Dictionary<string, int> saved;

        public static bool Supported(Game g) => g.GameActions?.Any(a => a.Type == GameActionType.Emulator) ?? false;

        private static Dictionary<string, int> Saved => saved ?? (saved = Store.Load<Dictionary<string, int>>("effekte.json"));
        public static Mode Remembered(Game g) => Saved.TryGetValue(g.Id.ToString(), out var m) ? (Mode)m : Mode.Bezel | Mode.Crt;

        public static void Choose(Game g)
        {
            var cur = Remembered(g);
            OverlayItem I(string text, Mode m, string sub) => new OverlayItem
            {
                Icon = "", Text = text, Sub = sub, Checked = m == cur,
                Invoke = () => { HubOverlay.Close(); Saved[g.Id.ToString()] = (int)m; Store.Save("effekte.json", Saved); StartWith(g, m); }
            };
            HubOverlay.Show(L.T("Start with effects"), new List<OverlayItem>
            {
                I(L.T("Frame + CRT look"), Mode.Bezel | Mode.Crt, L.T("Console frame and scanlines")),
                I(L.T("Frame only"), Mode.Bezel, L.T("Side borders filled with a console frame")),
                I(L.T("CRT look only"), Mode.Crt, L.T("Scanlines and slight curvature like an old TV")),
            }, OverlayLayout.Center, g.Name + L.T(" · A normal start always stays without effects."), L.T("Ⓐ Start   Ⓑ Cancel"), select: -1);
        }

        private static void StartWith(Game g, Mode m) { lock (pending) pending[g.Id] = m; Api.StartGameSafe(g.Id); }

        public static void GameStarted(Game g)
        {
            Mode m;
            lock (pending) { if (g == null || !pending.TryGetValue(g.Id, out m)) return; pending.Remove(g.Id); }
            var aspect = Aspect(g);
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            var p = g.Platforms?.FirstOrDefault(x => PlatformInfo.Of(x) != PlatformInfo.Pc) ?? g.Platforms?.FirstOrDefault();
            var band = PlatformInfo.Of(p)?.Case?.BannerBg ?? Color.FromRgb(0x6E, 0x8B, 0xFF);
            t.Tick += (s, e) => { t.Stop(); Show(m, aspect, Duplicates.Console(g), band); };
            t.Start();
        }

        public static void GameStopped() { try { overlay?.Close(); } catch { } overlay = null; }

        private static double Aspect(Game g)
        {
            switch (Duplicates.Console(g))
            {
                case "GB": case "GBC": return 10.0 / 9;
                case "GBA": return 3.0 / 2;
                case "DS": case "NDS": return 4.0 / 6;
                case "3DS": return 5.0 / 6;
                case "PSP": case "Vita": case "PS Vita": case "Wii": case "Wii U": case "Switch": case "PS3": case "PS4": case "Xbox 360": return 16.0 / 9;
                default: return 4.0 / 3;
            }
        }

        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);

        private static void Show(Mode m, double aspect, string console, Color band)
        {
            GameStopped();
            double sw = SystemParameters.PrimaryScreenWidth, sh = SystemParameters.PrimaryScreenHeight;
            double gw = Math.Min(sw, sh * aspect), gh = gw / aspect, gx = (sw - gw) / 2, gy = (sh - gh) / 2;
            var canvas = new Grid();
            if (m.HasFlag(Mode.Bezel) && gx > 40) canvas.Children.Add(Bezel(sw, sh, gx, gy, gw, gh, console, band));
            if (m.HasFlag(Mode.Crt))
            {
                var crt = new Grid { Width = gw, Height = gh, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(gx, gy, 0, 0) };
                // Zeilen
                var lines = new DrawingBrush { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 4, Math.Max(3, Math.Round(sh / 300))), ViewportUnits = BrushMappingMode.Absolute,
                    Drawing = new GeometryDrawing(new SolidColorBrush(Tokens.Black(0x55)), null, new RectangleGeometry(new Rect(0, 0, 4, 1))) };
                crt.Children.Add(new Rectangle { Fill = lines });
                // Wölbung: dunkle Ecken
                crt.Children.Add(new Rectangle { Fill = new RadialGradientBrush(new GradientStopCollection { new GradientStop(Tokens.Black(0), 0.62), new GradientStop(Tokens.Black(0x70), 0.95), new GradientStop(Tokens.Black(0xC0), 1.08) }) { RadiusX = 0.72, RadiusY = 0.72 } });
                crt.Children.Add(new Border { BorderBrush = Brushes.Black, BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(gh * 0.035) });
                canvas.Children.Add(crt);
            }
            overlay = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true, ShowInTaskbar = false, ShowActivated = false, Left = 0, Top = 0, Width = sw, Height = sh, Content = canvas, IsHitTestVisible = false };
            overlay.SourceInitialized += (s, e) =>
            {
                var h = new WindowInteropHelper(overlay).Handle;
                SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x20 | 0x80 | 0x08000000 | 0x80000); // TRANSPARENT | TOOLWINDOW | NOACTIVATE | LAYERED
            };
            overlay.Show();
        }

        /// <summary>Rahmen: dunkle Seitenflächen mit Lichtkante, Farbband und Konsolenname (eigene Gestaltung je Konsole).</summary>
        private static UIElement Bezel(double sw, double sh, double gx, double gy, double gw, double gh, string console, Color band)
        {
            if (band.R + band.G + band.B < 60) band = Color.FromRgb(0x6E, 0x8B, 0xFF); // zu dunkle Leisten -> Hub-Akzent
            var g = new Grid();
            var bg = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Color.FromRgb(0x14, 0x15, 0x1B), 0), new GradientStop(Color.FromRgb(0x08, 0x09, 0x0C), 0.5), new GradientStop(Color.FromRgb(0x14, 0x15, 0x1B), 1) }, 0);
            var geo = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, sw, sh)), new RectangleGeometry(new Rect(gx - 2, gy, gw + 4, gh), 18, 18));
            g.Children.Add(new Path { Data = geo, Fill = bg });
            // Lichtkante um das Bild
            g.Children.Add(new Rectangle { Width = gw + 24, Height = gh + 24, RadiusX = 26, RadiusY = 26, Stroke = new LinearGradientBrush(Tokens.White(0x50), Tokens.White(0x10), 90), StrokeThickness = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            // Farbbänder links/rechts
            foreach (var left in new[] { true, false })
            {
                var x = left ? gx * 0.5 - 6 : sw - gx * 0.5 - 6;
                var stripe = new Rectangle { Width = 12, Height = sh * 0.5, RadiusX = 6, RadiusY = 6, Fill = new LinearGradientBrush(Color.FromArgb(0, band.R, band.G, band.B), band, 90), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(x, 0, 0, 0), Opacity = 0.75 };
                g.Children.Add(stripe);
            }
            var name = new TextBlock { Text = (console ?? "").ToUpperInvariant(), FontSize = Math.Min(64, gx * 0.22), FontWeight = FontWeights.Black, Foreground = new SolidColorBrush(Tokens.White(0x40)), FontFamily = HubOverlay.Display,
                                     HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(gx * 0.12, 0, 0, sh * 0.06) };
            g.Children.Add(name);
            return g;
        }
    }
}
