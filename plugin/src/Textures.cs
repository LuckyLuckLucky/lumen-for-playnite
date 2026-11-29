using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ConsoleHub
{
    internal class FrontTexture
    {
        public Brush Brush;
        public Color? Glow;
    }

    /// <summary>
    /// Erzeugt alle Hüllen-Texturen (Vorderseite inkl. Hüllenrand/Modul-Etikett, Rücken) auf einem eigenen STA-Thread.
    /// Der UI-Thread setzt nur noch fertige, eingefrorene Pinsel ein -> kein Ruckeln beim schnellen Blättern.
    /// Aufträge werden nach Nähe zur Mitte abgearbeitet; nicht mehr sichtbare Aufträge verfallen.
    /// </summary>
    internal static class Textures
    {
        private class Request
        {
            public string Key;
            public Func<object> Work;
            public List<Action<object>> Done = new List<Action<object>>();
            public Func<double> Priority;
            public Func<bool> Wanted;
        }

        private const int FrontCapacity = 90, SpineCapacity = 400;
        private static readonly object sync = new object();
        private static readonly List<Request> queue = new List<Request>();
        private static readonly AutoResetEvent signal = new AutoResetEvent(false);
        private static readonly Lru fronts = new Lru(FrontCapacity), spines = new Lru(SpineCapacity);
        private static readonly Dictionary<Color, Brush> solids = new Dictionary<Color, Brush>();
        private static Thread worker;
        internal static FontFamily Font = new FontFamily("Segoe UI Variable Display, Segoe UI");
        internal static System.Windows.Threading.Dispatcher Ui;

        private static void EnsureWorker()
        {
            if (worker != null) return;
            worker = new Thread(Loop) { IsBackground = true, Name = "ConsoleHub-Texturen", Priority = ThreadPriority.BelowNormal };
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }

        private static void Loop()
        {
            while (true)
            {
                Request next = null;
                lock (sync)
                {
                    queue.RemoveAll(r => { try { return !r.Wanted(); } catch { return true; } });
                    double best = double.MaxValue;
                    foreach (var r in queue)
                    {
                        double p; try { p = r.Priority(); } catch { p = 999; }
                        if (p < best) { best = p; next = r; }
                    }
                    if (next != null) queue.Remove(next);
                }
                if (next == null) { signal.WaitOne(); continue; }
                object result = null;
                try { result = next.Work(); }
                catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Texture " + next.Key); }
                if (result == null) continue;
                List<Action<object>> callbacks;
                lock (sync) callbacks = next.Done.ToList();
                Ui?.BeginInvoke(new Action(() => { foreach (var cb in callbacks) { try { cb(result); } catch { } } }),
                                System.Windows.Threading.DispatcherPriority.Background);
            }
        }

        private static void Enqueue(string key, Func<object> work, Action<object> done, Func<double> priority, Func<bool> wanted)
        {
            EnsureWorker();
            lock (sync)
            {
                var existing = queue.FirstOrDefault(r => r.Key == key);
                if (existing != null)
                {
                    existing.Done.Add(done);
                    var oldWanted = existing.Wanted; var oldPrio = existing.Priority;
                    existing.Wanted = () => oldWanted() || wanted();
                    existing.Priority = () => Math.Min(oldPrio(), priority());
                }
                else queue.Add(new Request { Key = key, Work = work, Done = { done }, Priority = priority, Wanted = wanted });
            }
            signal.Set();
        }

        public static Brush Solid(Color c)
        {
            lock (sync)
            {
                if (!solids.TryGetValue(c, out var b)) { b = new SolidColorBrush(c); b.Freeze(); solids[c] = b; }
                return b;
            }
        }

        private static readonly Dictionary<string, CaseStyle> labelStyles = new Dictionary<string, CaseStyle>();
        /// <summary>Stil für Etiketten echter 3D-Modelle: nur das Cover, im Seitenverhältnis des Etiketts.</summary>
        public static CaseStyle LabelStyle(string key, double aspect)
        {
            lock (labelStyles)
            {
                if (!labelStyles.TryGetValue(key, out var st))
                    labelStyles[key] = st = new CaseStyle { Key = "label:" + key, Form = CaseForm.Tile, W = 1.0, H = aspect, Rim = 0, SpineTitle = false, Body = Color.FromRgb(0x22, 0x24, 0x2C), CoverAlignY = 0.5 };
                return st;
            }
        }

        public static Color Darker(Color c, double f) => Color.FromRgb((byte)(c.R * f), (byte)(c.G * f), (byte)(c.B * f));

        // ---------------- Vorderseite ----------------
        public static string FrontKey(CaseStyle st, Game g, string cover) => st.Key + "|" + (cover ?? ("nocover:" + g?.Id + "|" + g?.Name));

        public static FrontTexture TryFront(string key) => fronts.Get(key) as FrontTexture;

        public static void RequestFront(CaseStyle st, Game g, string cover, Action<FrontTexture> done, Func<double> priority, Func<bool> wanted)
        {
            var key = FrontKey(st, g, cover);
            var name = g?.Name ?? ""; var plat = g?.Platforms?.FirstOrDefault()?.Name ?? "";
            Enqueue(key, () =>
            {
                var cached = fronts.Get(key);
                if (cached != null) return cached;
                // 4.0 S3R/R3: cartridge labels get the game's real logo on top of the cover art
                string logo = null;
                if (g != null && IsLabel(st)) { try { logo = GameMedia.Logo(g); } catch { } }
                var t = ComposeFront(st, cover, name, plat, logo);
                fronts.Put(key, t);
                return t;
            }, o => done((FrontTexture)o), priority, wanted);
        }

        private const double Px = 380; // Pixel pro Welt-Einheit Breite

        /// <summary>Cartridge label: either the drawn cartridge (Cart) or the label area of a real 3D cartridge model ("label:" style).</summary>
        private static bool IsLabel(CaseStyle st) => st.Form == CaseForm.Cart || (st.Key != null && st.Key.StartsWith("label:"));

        private static BitmapSource LoadImage(string path, int decodeWidth)
        {
            if (path == null) return null;
            try
            {
                var bmp = new BitmapImage();
                using (var fs = File.OpenRead(path))
                {
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = fs;
                    bmp.DecodePixelWidth = decodeWidth;
                    bmp.EndInit();
                }
                bmp.Freeze();
                return bmp;
            }
            catch { return null; }
        }

        private static FrontTexture ComposeFront(CaseStyle st, string coverPath, string title, string platform, string logoPath = null)
        {
            int w = (int)Math.Round(Px * st.W), h = (int)Math.Round(Px * st.H);
            BitmapSource cover = LoadImage(coverPath, Math.Min(w + 40, 460));
            BitmapSource logo = LoadImage(logoPath, Math.Min(w * 2, 600));

            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                var label = IsLabel(st);
                switch (st.Form)
                {
                    case CaseForm.Cart: DrawCart(dc, st, w, h, cover, title, platform, logo); break;
                    case CaseForm.Jewel: DrawJewel(dc, st, w, h, cover, title, platform); break;
                    default:
                        if (label) { var r = new Rect(0, 0, w, h); DrawLabel(dc, cover, logo, r, st, title, platform); }
                        else DrawKeep(dc, st, w, h, cover, title, platform);
                        break;
                }
            }
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            var brush = new ImageBrush(rtb) { Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
            brush.Freeze();
            return new FrontTexture { Brush = brush, Glow = cover != null ? GlowOf(cover) : (Color?)null };
        }

        /// <summary>Bild wie "UniformToFill" in ein Rechteck zeichnen (beschnitten, ausgerichtet).</summary>
        private static void DrawFill(DrawingContext dc, BitmapSource img, Rect r, double alignY = 0.5)
        {
            double s = Math.Max(r.Width / img.PixelWidth, r.Height / img.PixelHeight);
            double iw = img.PixelWidth * s, ih = img.PixelHeight * s;
            dc.PushClip(new RectangleGeometry(r));
            dc.DrawImage(img, new Rect(r.X + (r.Width - iw) / 2, r.Y + (r.Height - ih) * alignY, iw, ih));
            dc.Pop();
        }

        private static void DrawPlaceholder(DrawingContext dc, Rect r, Color tint, string title, string platform)
        {
            var bg = new LinearGradientBrush(Color.FromRgb((byte)(tint.R * 0.55 + 22), (byte)(tint.G * 0.55 + 24), (byte)(tint.B * 0.55 + 36)),
                                             Color.FromRgb(0x0E, 0x0F, 0x16), 90);
            dc.DrawRectangle(bg, null, r);
            var size = Math.Max(14, r.Width / 9);
            if (!string.IsNullOrWhiteSpace(title)) Wordmark.Draw(dc, r, title, Font, Tokens.Accent); // R4: Lumen wordmark
            var pt = new FormattedText(platform.ToUpperInvariant(), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), size * 0.42, new SolidColorBrush(Tokens.White(170)), 1.0)
            { MaxTextWidth = r.Width * 0.84, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            dc.DrawText(pt, new Point(r.X + r.Width * 0.08, r.Y + r.Height * 0.07));
        }

        private static void DrawCover(DrawingContext dc, BitmapSource cover, Rect r, CaseStyle st, string title, string platform, double alignY = 0.5)
        {
            if (cover != null) DrawSmart(dc, cover, r);
            else DrawPlaceholder(dc, r, st.Body, title, platform);
        }

        /// <summary>
        /// Cover mittig einpassen: weicht das Seitenverhältnis nur wenig ab, wird mittig beschnitten (füllt das Etikett);
        /// sonst wird das ganze Cover gezeigt (Titel/Logo nie abgeschnitten) und der Rest mit einer weichgezeichneten,
        /// abgedunkelten Kopie des Covers gefüllt.
        /// </summary>
        private static void DrawSmart(DrawingContext dc, BitmapSource img, Rect r)
        {
            double ar = r.Width / r.Height, ai = img.PixelWidth / (double)img.PixelHeight;
            var crop = 1 - Math.Min(ar / ai, ai / ar); // Anteil, der beim Füllen verloren ginge
            if (crop <= 0.10) { DrawFill(dc, img, r, 0.5); return; }
            // Hintergrund: stark verkleinert und wieder gestreckt = weich gezeichnet
            try
            {
                var small = new TransformedBitmap(img, new ScaleTransform(12.0 / img.PixelWidth, 12.0 / img.PixelWidth));
                small.Freeze();
                DrawFill(dc, small, r, 0.5);
            }
            catch { }
            dc.DrawRectangle(Solid(Tokens.Black(120)), null, r);
            double s = Math.Min(r.Width / img.PixelWidth, r.Height / img.PixelHeight);
            double iw = img.PixelWidth * s, ih = img.PixelHeight * s;
            dc.DrawImage(img, new Rect(r.X + (r.Width - iw) / 2, r.Y + (r.Height - ih) / 2, iw, ih));
        }

        /// <summary>
        /// 4.0 S3R/R3: cartridge label like a real one - the cover art always fills the whole label (no letterbox bars).
        /// If the cover has to be cropped noticeably and the game has a real logo, the logo sits large in the top band
        /// (as on real cartridge labels); without a logo the crop keeps the top of the cover, where box titles usually are.
        /// </summary>
        private static void DrawLabel(DrawingContext dc, BitmapSource cover, BitmapSource logo, Rect r, CaseStyle st, string title, string platform)
        {
            if (cover == null && logo == null) { DrawPlaceholder(dc, r, st.Body, title, platform); return; }
            double ar = r.Width / r.Height;
            double crop = cover == null ? 1 : 1 - Math.Min(ar / (cover.PixelWidth / (double)cover.PixelHeight), (cover.PixelWidth / (double)cover.PixelHeight) / ar);
            // owner 2026-11-24: the cover art already carries the title - a logo on top showed it twice (DS/3DS/GBA). Logo only without cover.
            if (cover != null) { DrawFill(dc, cover, r, crop <= 0.10 ? 0.5 : 0.15); return; }
            // art + logo
            if (cover != null) DrawFill(dc, cover, r, 0.55);
            else DrawPlaceholder(dc, r, st.Body, "", platform);
            var band = new Rect(r.X, r.Y, r.Width, r.Height * 0.46);
            var shade = new LinearGradientBrush(Tokens.Black(170), Tokens.Black(0), 90);
            dc.DrawRectangle(shade, null, new Rect(r.X, r.Y, r.Width, r.Height * 0.62));
            double maxW = band.Width * 0.86, maxH = band.Height * 0.78;
            double s = Math.Min(maxW / logo.PixelWidth, maxH / logo.PixelHeight);
            double lw = logo.PixelWidth * s, lh = logo.PixelHeight * s;
            dc.DrawImage(logo, new Rect(band.X + (band.Width - lw) / 2, band.Y + (band.Height - lh) / 2, lw, lh));
        }

        /// <summary>DVD-/Blu-ray-/Switch-Hülle: farbiger Kunststoffrand, Cover hinter der Klarsichtfolie.</summary>
        private static void DrawKeep(DrawingContext dc, CaseStyle st, int w, int h, BitmapSource cover, string title, string platform)
        {
            dc.DrawRectangle(Solid(st.Body), null, new Rect(0, 0, w, h));
            var rim = Math.Round(st.Rim * w);
            var r = new Rect(rim, rim, w - 2 * rim, h - 2 * rim);
            DrawCover(dc, cover, r, st, title, platform, st.CoverAlignY);
            if (st.Banner != null)
            {
                // Plattform-Leiste oben (z. B. "PC"), wie bei echten PC-Hüllen
                var bh = Math.Round(h * 0.075);
                dc.DrawRectangle(Solid(st.BannerBg), null, new Rect(r.X, r.Y, r.Width, bh));
                var ft = new FormattedText(st.Banner, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface(Font, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), bh * 0.56, Solid(st.BannerFg), 1.0);
                dc.DrawText(ft, new Point(r.X + bh * 0.45, r.Y + (bh - ft.Height) / 2));
                dc.DrawRectangle(Solid(Tokens.White(90)), null, new Rect(r.X, r.Y + bh - 1, r.Width, 1));
            }
            // Folien-Kante: feine Lichtlinie innen am Rand
            dc.DrawRectangle(null, new Pen(Solid(Tokens.White(40)), 1), new Rect(r.X + 0.5, r.Y + 0.5, r.Width - 1, r.Height - 1));
        }

        /// <summary>CD-Jewel-Case (PS1, Dreamcast, DOS ...): Cover hinter Klarsicht, links das Scharnier.</summary>
        private static void DrawJewel(DrawingContext dc, CaseStyle st, int w, int h, BitmapSource cover, string title, string platform)
        {
            dc.DrawRectangle(Solid(st.Body), null, new Rect(0, 0, w, h));
            var rim = Math.Max(2, Math.Round(st.Rim * w));
            var hinge = Math.Round(w * 0.075);
            var r = new Rect(rim, rim, w - 2 * rim, h - 2 * rim);
            DrawCover(dc, cover, r, st, title, platform);
            // Scharnier: dunkler, leicht geriffelter Streifen
            var hingeBrush = new LinearGradientBrush(Color.FromArgb(200, 10, 10, 12), Color.FromArgb(120, 30, 30, 34), 0);
            dc.DrawRectangle(hingeBrush, null, new Rect(0, 0, hinge, h));
            for (double y = 6; y < h; y += 7)
                dc.DrawRectangle(Solid(Tokens.White(28)), null, new Rect(hinge * 0.25, y, hinge * 0.5, 1));
            dc.DrawRectangle(Solid(Tokens.White(90)), null, new Rect(hinge, 0, 1, h));
            // Klarsicht-Deckel: Kante und leichter Schimmer
            dc.DrawRectangle(null, new Pen(Solid(Tokens.White(70)), 1.5), new Rect(1, 1, w - 2, h - 2));
        }

        /// <summary>Modul (N64, SNES, Game Boy ...): Kunststoffkörper mit Rillen, Etikett mit dem Cover.</summary>
        private static void DrawCart(DrawingContext dc, CaseStyle st, int w, int h, BitmapSource cover, string title, string platform, BitmapSource logo = null)
        {
            var body = st.Body;
            var bodyBrush = new LinearGradientBrush(new GradientStopCollection
            {
                new GradientStop(Lighter(body, 1.10), 0), new GradientStop(body, 0.35), new GradientStop(Darker(body, 0.86), 1)
            }, 90);
            dc.DrawRectangle(bodyBrush, null, new Rect(0, 0, w, h));
            // Kanten-Licht
            dc.DrawRectangle(Solid(Tokens.White(60)), null, new Rect(0, 0, w, 2));
            dc.DrawRectangle(Solid(Tokens.Black(70)), null, new Rect(0, h - 3, w, 3));
            // Griffrillen
            if (st.Ridges > 0)
            {
                var light = Tokens.White(55); var dark = Tokens.Black(70);
                var label = st.Label;
                double y0 = st.RidgesTop ? h * 0.05 : h * (label.Bottom + 0.06);
                double y1 = st.RidgesTop ? h * (label.Top - 0.04) : h * 0.95;
                double step = Math.Max(5, (y1 - y0) / st.Ridges);
                for (double y = y0; y + 3 < y1; y += step)
                {
                    dc.DrawRectangle(Solid(dark), null, new Rect(w * 0.10, y, w * 0.80, 2));
                    dc.DrawRectangle(Solid(light), null, new Rect(w * 0.10, y + 2, w * 0.80, 1));
                }
            }
            // Etikett: leichte Vertiefung, weißer Rand, Cover
            var lr = new Rect(w * st.Label.X, h * st.Label.Y, w * st.Label.Width, h * st.Label.Height);
            var recess = new Rect(lr.X - 4, lr.Y - 4, lr.Width + 8, lr.Height + 8);
            dc.DrawRoundedRectangle(Solid(Darker(body, 0.78)), null, recess, 4, 4);
            dc.DrawRectangle(Solid(Color.FromRgb(0xF4, 0xF4, 0xF2)), null, lr);
            var inner = new Rect(lr.X + 3, lr.Y + 3, lr.Width - 6, lr.Height - 6);
            DrawLabel(dc, cover, logo, inner, st, title, platform);
            dc.DrawRectangle(null, new Pen(Solid(Tokens.Black(40)), 1), lr);
        }

        private static Color Lighter(Color c, double f) =>
            Color.FromRgb((byte)Math.Min(255, c.R * f + 8), (byte)Math.Min(255, c.G * f + 8), (byte)Math.Min(255, c.B * f + 8));

        /// <summary>Leuchtfarbe hinter der ausgewählten Hülle: kräftigste Farbe des Covers.</summary>
        private static Color? GlowOf(BitmapSource src)
        {
            try
            {
                var conv = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
                int w = conv.PixelWidth, h = conv.PixelHeight, stride = w * 4;
                var px = new byte[stride * h];
                conv.CopyPixels(px, stride, 0);
                double r = 0, g = 0, b = 0, wsum = 0;
                for (int i = 0; i < px.Length; i += 4 * 7)
                {
                    double bb = px[i] / 255.0, gg = px[i + 1] / 255.0, rr = px[i + 2] / 255.0;
                    double max = Math.Max(rr, Math.Max(gg, bb)), min = Math.Min(rr, Math.Min(gg, bb));
                    var sat = max <= 0 ? 0 : (max - min) / max;
                    var wgt = sat * sat * max;
                    r += rr * wgt; g += gg * wgt; b += bb * wgt; wsum += wgt;
                }
                if (wsum < 1e-3) return null;
                r /= wsum; g /= wsum; b /= wsum;
                var m = Math.Max(r, Math.Max(g, b));
                if (m <= 0) return null;
                var f = 0.95 / m;
                return Color.FromArgb(160, (byte)(255 * Math.Min(1, r * f)), (byte)(255 * Math.Min(1, g * f)), (byte)(255 * Math.Min(1, b * f)));
            }
            catch { return null; }
        }

        // ---------------- Rücken ----------------
        public static string SpineKey(CaseStyle st, string title) => st.Key + "|" + title;
        public static Brush TrySpine(string key) => spines.Get(key) as Brush;

        public static void RequestSpine(CaseStyle st, string title, Action<Brush> done, Func<double> priority, Func<bool> wanted)
        {
            var key = SpineKey(st, title);
            Enqueue(key, () =>
            {
                var cached = spines.Get(key);
                if (cached != null) return cached;
                var b = ComposeSpine(st, title);
                spines.Put(key, b);
                return b;
            }, o => done((Brush)o), () => priority() + 0.5, wanted);
        }

        private static Brush ComposeSpine(CaseStyle st, string title)
        {
            int W = 52, H = (int)Math.Round(560 * st.H / 1.4);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(Solid(st.Body), null, new Rect(0, 0, W, H));
                dc.DrawRectangle(new LinearGradientBrush(Tokens.Black(70), Tokens.Black(0), 0), null, new Rect(0, 0, W * 0.35, H));
                var ft = new FormattedText(title ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface(Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 22, Solid(st.SpineText), 1.0)
                { MaxTextWidth = Math.Max(40, H - 80), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
                dc.PushTransform(new RotateTransform(90));
                dc.DrawText(ft, new Point(40, -(W + ft.Height) / 2));
                dc.Pop();
            }
            var rtb = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            var brush = new ImageBrush(rtb) { Stretch = Stretch.Fill };
            brush.Freeze();
            return brush;
        }

        // ---------------- einfacher LRU-Speicher ----------------
        private class Lru
        {
            private readonly int cap;
            private readonly Dictionary<string, LinkedListNode<KeyValuePair<string, object>>> map = new Dictionary<string, LinkedListNode<KeyValuePair<string, object>>>();
            private readonly LinkedList<KeyValuePair<string, object>> list = new LinkedList<KeyValuePair<string, object>>();
            public Lru(int cap) { this.cap = cap; }
            public object Get(string k)
            {
                lock (this)
                {
                    if (!map.TryGetValue(k, out var n)) return null;
                    list.Remove(n); list.AddFirst(n);
                    return n.Value.Value;
                }
            }
            public void Put(string k, object v)
            {
                lock (this)
                {
                    if (map.ContainsKey(k)) return;
                    map[k] = list.AddFirst(new KeyValuePair<string, object>(k, v));
                    while (list.Count > cap) { map.Remove(list.Last.Value.Key); list.RemoveLast(); }
                }
            }
        }
    }
}
