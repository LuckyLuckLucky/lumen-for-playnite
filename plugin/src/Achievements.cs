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
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace ConsoleHub
{
    /// <summary>C4 – Erfolge-Zentrale: alle Quellen (Steam, eigenständige Spiele, RetroAchievements) in einer Übersicht.</summary>
    internal static class AchievementCenter
    {
        internal static IPlayniteAPI Api;

        // 4.0 (P01): nur vorhandene Erfolgs-Dateien lesen (statt File.Exists für jedes der ~3.500 Spiele) und
        // geparste Dateien nach Änderungszeit zwischenspeichern -> erneutes Öffnen liest nur Geändertes
        private static readonly Dictionary<Guid, Tuple<DateTime, MoreData.AchSet>> cache = new Dictionary<Guid, Tuple<DateTime, MoreData.AchSet>>();

        private static List<Tuple<Game, MoreData.AchSet>> All()
        {
            var r = new List<Tuple<Game, MoreData.AchSet>>();
            var dir = System.IO.Path.Combine(MoreData.DataDir ?? "", "achievements");
            if (!System.IO.Directory.Exists(dir)) return r;
            // 4.0: lock only around the dictionary - the UI thread must never wait for the background warm-up's file reads
            foreach (var f in System.IO.Directory.EnumerateFiles(dir, "*.json"))
            {
                if (!Guid.TryParse(System.IO.Path.GetFileNameWithoutExtension(f), out var id)) continue;
                var g = Api.Database.Games[id];
                if (g == null || g.Hidden) continue;
                DateTime t; try { t = System.IO.File.GetLastWriteTimeUtc(f); } catch { continue; }
                Tuple<DateTime, MoreData.AchSet> c;
                bool hit; lock (cache) hit = cache.TryGetValue(id, out c) && c.Item1 == t;
                if (!hit) { c = Tuple.Create(t, MoreData.ReadAch(id)); lock (cache) cache[id] = c; }
                if (c.Item2 != null && c.Item2.Items != null && c.Item2.Items.Count > 0) r.Add(Tuple.Create(g, c.Item2));
            }
            return r;
        }

        /// <summary>Freigeschaltete Erfolge je Spiel (nur Spiele mit Erfolgen) - aus dem Zwischenspeicher.</summary>
        public static Dictionary<Guid, int> UnlockedPerGame()
        {
            var d = new Dictionary<Guid, int>();
            try { foreach (var x in All()) d[x.Item1.Id] = x.Item2.Items.Count(i => i.Unlocked); } catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Achievements per game"); }
            return d;
        }

        /// <summary>Zwischenspeicher im Hintergrund füllen (nach dem Start), damit das erste Öffnen nicht ruckelt.</summary>
        public static void Warm() { try { All(); } catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Preload achievements"); } }

        private static Action mainClosed;
        public static void Open(Action closed = null)
        {
            mainClosed = closed;
            var all = All();
            var items = new List<OverlayItem>();
            int total = all.Sum(x => x.Item2.Items.Count), got = all.Sum(x => x.Item2.Items.Count(i => i.Unlocked));
            var almost = all.Select(x => new { x.Item1, x.Item2, p = (double)x.Item2.Items.Count(i => i.Unlocked) / x.Item2.Items.Count })
                            .Where(x => x.p >= 0.6 && x.p < 1).OrderByDescending(x => x.p).Take(8).ToList();
            if (almost.Count > 0)
            {
                items.Add(OverlayItem.H(L.T("Almost there")));
                foreach (var x in almost) items.Add(GameItem(x.Item1, x.Item2));
            }
            var rare = all.SelectMany(x => x.Item2.Items.Where(i => i.Unlocked && i.Percent < 100).Select(i => new { g = x.Item1, i })).OrderBy(x => x.i.Percent).Take(8).ToList();
            if (rare.Count > 0)
            {
                items.Add(OverlayItem.H(L.T("Your rarest achievements")));
                foreach (var x in rare)
                {
                    var gg = x.g;
                    items.Add(new OverlayItem { ImageUrl = x.i.Icon, Text = x.i.Name, Value = $"{x.i.Percent:0.#} %", ValueBrush = HubOverlay.GoodBrush, Sub = gg.Name + (string.IsNullOrEmpty(x.i.Desc) ? "" : " · " + x.i.Desc), Invoke = () => OpenGame(gg) });
                }
            }
            var recent = all.SelectMany(x => x.Item2.Items.Where(i => i.Unlocked && i.When > DateTime.MinValue).Select(i => new { g = x.Item1, i })).OrderByDescending(x => x.i.When).Take(6).ToList();
            if (recent.Count > 0)
            {
                items.Add(OverlayItem.H(L.T("Recently unlocked")));
                foreach (var x in recent) { var gg = x.g; items.Add(new OverlayItem { ImageUrl = x.i.Icon, Text = x.i.Name, Value = x.i.When.ToString("dd.MM."), Sub = gg.Name, Invoke = () => OpenGame(gg) }); }
            }
            items.Add(OverlayItem.H(L.T($"All games ({all.Count})")));
            foreach (var x in all.OrderByDescending(x => (double)x.Item2.Items.Count(i => i.Unlocked) / x.Item2.Items.Count)) items.Add(GameItem(x.Item1, x.Item2));
            HubOverlay.Show(L.T("Achievements"), items, OverlayLayout.Full, L.T($"{got} of {total} unlocked across {all.Count} games") + (total > 0 ? $" · {100.0 * got / total:0} %" : ""), null, closed);
        }

        private static OverlayItem GameItem(Game g, MoreData.AchSet a)
        {
            int n = a.Items.Count, u = a.Items.Count(i => i.Unlocked);
            return new OverlayItem { ImageUrl = GameMedia.Full(g.CoverImage) ?? GameMedia.Full(g.Icon), Text = g.Name, Value = $"{u}/{n}", Progress = (double)u / n, Sub = a.Source, Invoke = () => OpenGame(g) };
        }

        public static void OpenGame(Game g)
        {
            var a = MoreData.ReadAch(g.Id);
            if (a == null) return;
            var items = new List<OverlayItem>();
            foreach (var grp in new[] { true, false })
            {
                var list = a.Items.Where(i => i.Unlocked == grp).OrderBy(i => grp ? -i.When.Ticks : -i.Percent).ToList();
                if (list.Count == 0) continue;
                items.Add(OverlayItem.H(grp ? L.T($"Unlocked ({list.Count})") : L.T($"Still locked ({list.Count})")));
                foreach (var i in list)
                    items.Add(new OverlayItem
                    {
                        ImageUrl = i.Icon, Text = i.Name, Sub = i.Desc,
                        Value = (i.Percent < 100 ? $"{i.Percent:0.#} %" : "") + (grp && i.When > DateTime.MinValue ? "  " + i.When.ToString("dd.MM.yy") : ""),
                        ValueBrush = grp ? HubOverlay.GoodBrush : HubOverlay.DimBrush
                    });
            }
            HubOverlay.Show(g.Name, items, OverlayLayout.Full, L.T($"{a.Items.Count(i => i.Unlocked)} of {a.Items.Count} · Source: {a.Source}"), L.T("Ⓑ Back"), () => Open(mainClosed));
        }
    }

    /// <summary>C3 – Erfolgs-Einblendung während eigenständige Spiele laufen (prüft alle paar Sekunden die Spielstände).</summary>
    internal class AchievementWatcher
    {
        private readonly LocalAchievements local;
        private DispatcherTimer timer;
        private Game game;
        private HashSet<string> known;
        private bool busy;

        public AchievementWatcher(LocalAchievements local) { this.local = local; }

        public void Start(Game g)
        {
            Stop();
            if (g == null || g.PluginId != Guid.Empty || !HubSettings.Current.AchievementToast) return;
            var a = MoreData.ReadAch(g.Id);
            if (a == null) return;
            game = g;
            known = new HashSet<string>(a.Items.Where(i => i.Unlocked).Select(i => i.Name));
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            timer.Tick += (s, e) => Check();
            timer.Start();
        }

        public void Stop() { timer?.Stop(); timer = null; game = null; }

        private void Check()
        {
            if (busy || game == null) return;
            busy = true;
            var g = game;
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    local.Build(g);
                    var a = MoreData.ReadAch(g.Id);
                    var fresh = a?.Items.Where(i => i.Unlocked && !known.Contains(i.Name)).ToList() ?? new List<MoreData.AchItem>();
                    foreach (var f in fresh) known.Add(f.Name);
                    if (fresh.Count > 0)
                        Application.Current.Dispatcher.BeginInvoke(new Action(() => { foreach (var f in fresh.Take(3)) Toast.Show(f, a.Items.Count(i => i.Unlocked), a.Items.Count); }));
                }
                catch { }
                finally { busy = false; }
            });
        }
    }

    /// <summary>Kleine Einblendung unten rechts (stiehlt keinen Fokus).</summary>
    internal static class Toast
    {
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);
        private static readonly Queue<Action> queue = new Queue<Action>();
        private static bool showing;

        public static void Show(MoreData.AchItem a, int got, int total) =>
            Enqueue(() => Pop("", L.T("Achievement unlocked"), a.Name, $"{a.Desc}  ·  {got}/{total}" + (a.Percent < 100 ? L.T($"  ·  {a.Percent:0.#} % of players") : ""), a.Icon, true));

        public static void Info(string title, string text, string icon = "") => Enqueue(() => Pop(icon, title, text, null, null, false));

        private static void Enqueue(Action a) { queue.Enqueue(a); if (!showing) Next(); }
        private static void Next() { if (queue.Count == 0) { showing = false; return; } showing = true; queue.Dequeue()(); }

        private static void Pop(string glyph, string head, string title, string sub, string iconUrl, bool sound)
        {
            // 4.0 (X2): nur über laufenden Spielen "immer im Vordergrund"; sonst Playnite als Besitzer (bleibt über Playnite, nicht über anderen Programmen)
            var overGame = HubOverlay.GameRunning();
            var w = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = overGame, ShowInTaskbar = false, ShowActivated = false, Focusable = false, SizeToContent = SizeToContent.WidthAndHeight };
            var b = new Border { CornerRadius = new CornerRadius(Tokens.RadiusL), Background = HubOverlay.PanelBrush, Padding = new Thickness(16, 14, 24, 14), Margin = new Thickness(20), MaxWidth = 560, Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 0, Opacity = 0.6 } };
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition());
            FrameworkElement lead;
            if (iconUrl != null) { var img = new Image { Width = 64, Height = 64 }; HubOverlay.Load(img, iconUrl); lead = new Border { CornerRadius = new CornerRadius(Tokens.RadiusS), ClipToBounds = true, Child = img, Margin = new Thickness(0, 0, 16, 0) }; }
            else { var t = HubOverlay.T(glyph, 34, HubOverlay.TextBrush, HubOverlay.Icons); t.Margin = new Thickness(4, 0, 18, 0); t.VerticalAlignment = VerticalAlignment.Center; lead = t; }
            g.Children.Add(lead);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(HubOverlay.T(head.ToUpper(HubOverlay.De), Tokens.TypeCaption, HubOverlay.AccentBrush, null, FontWeights.Bold));
            sp.Children.Add(HubOverlay.T(title, Tokens.TypeBody, HubOverlay.TextBrush, HubOverlay.Display, FontWeights.SemiBold));
            if (!string.IsNullOrEmpty(sub)) { var s = HubOverlay.T(sub, Tokens.TypeCaption, HubOverlay.DimBrush); s.TextWrapping = TextWrapping.Wrap; sp.Children.Add(s); }
            Grid.SetColumn(sp, 1); g.Children.Add(sp);
            b.Child = g; w.Content = b;
            b.RenderTransform = new TranslateTransform(0, 40); b.Opacity = 0;
            w.SourceInitialized += (s, e) =>
            {
                var h = new WindowInteropHelper(w).Handle;
                SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000 | 0x00000080 | 0x00000020); // NOACTIVATE | TOOLWINDOW | TRANSPARENT
                if (!overGame)
                {
                    // Besitzer nur auf Win32-Ebene (wie HubOverlay) - ein WPF-Owner würde Playnites Abdunklung auslösen
                    try { var pw = HubOverlay.PlayniteWindow(); var hp = pw == null ? IntPtr.Zero : new WindowInteropHelper(pw).Handle; if (hp != IntPtr.Zero) SetWindowLong(h, -8, hp.ToInt32()); } catch { }
                }
            };
            w.Loaded += (s, e) =>
            {
                w.Left = SystemParameters.WorkArea.Right - w.ActualWidth - 10; w.Top = SystemParameters.WorkArea.Bottom - w.ActualHeight - 10;
                b.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, Tokens.MotionStd));
                ((TranslateTransform)b.RenderTransform).BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, Tokens.MotionMedium) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 } });
            };
            w.Show();
            if (sound) HubSound.Play("achievement", 0.6);
            else if (!overGame) HubSound.Play("notify", 0.35);   // 4.0 S5g: info toasts chime softly (never over a running game)
            var t2 = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5.5) };
            t2.Tick += (s, e) =>
            {
                t2.Stop();
                var fade = new DoubleAnimation(0, Tokens.MotionMedium);
                fade.Completed += (o, x) => { w.Close(); Next(); };
                b.BeginAnimation(UIElement.OpacityProperty, fade);
            };
            t2.Start();
        }
    }
}
