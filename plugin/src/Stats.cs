using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ConsoleHub
{
    /// <summary>
    /// C5 – Play-time statistics and year in review (replaces GameActivity). Every session is recorded (sitzungen.json);
    /// old GameActivity data is imported once.
    /// </summary>
    internal static class Stats
    {
        public class Session { public Guid G; public DateTime S; public long E; public string P; public string U; }
        private static IPlayniteAPI api;
        private static List<Session> sessions;
        private static readonly object sync = new object();
        private static string FilePath => Path.Combine(HubSettings.Dir, "sitzungen.json");

        public static void Init(IPlayniteAPI a, Reporter rep)
        {
            api = a;
            sessions = Store.Load<List<Session>>("sitzungen.json");
            var flag = Path.Combine(HubSettings.Dir, "gameactivity-uebernommen.txt");
            if (File.Exists(flag)) return;
            try
            {
                var dir = Path.Combine(api.Paths.ExtensionsDataPath, "afbb1a0d-04a1-4d0c-9afa-c6e42ca855b4", "GameActivity");
                int n = 0;
                if (Directory.Exists(dir))
                {
                    var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                    foreach (var f in Directory.GetFiles(dir, "*.json"))
                    {
                        if (!Guid.TryParse(Path.GetFileNameWithoutExtension(f), out var gid)) continue;
                        var root = js.DeserializeObject(File.ReadAllText(f)) as Dictionary<string, object>;
                        var items = (root?["Items"] as System.Collections.IEnumerable)?.OfType<Dictionary<string, object>>();
                        if (items == null) continue;
                        var game = api.Database.Games[gid];
                        foreach (var it in items)
                        {
                            if (!DateTime.TryParse(Convert.ToString(it["DateSession"]), null, System.Globalization.DateTimeStyles.RoundtripKind, out var d)) continue;
                            var sec = Convert.ToInt64(it["ElapsedSeconds"]);
                            if (sec <= 0) continue;
                            lock (sync) sessions.Add(new Session { G = gid, S = d.ToLocalTime(), E = sec, P = game != null ? Duplicates.Console(game) : "", U = "Ich" });
                            n++;
                        }
                    }
                }
                lock (sync) { sessions = sessions.OrderBy(s => s.S).ToList(); Store.Save("sitzungen.json", sessions); }
                File.WriteAllText(flag, DateTime.Now.ToString("o"));
                rep.Line($"Stats: {n} sessions imported from GameActivity");
            }
            catch (Exception e) { rep.Line("Stats import failed: " + e.Message); }
        }

        public static void Add(Game g, long seconds)
        {
            if (g == null || seconds < 30 || sessions == null || IsApp(g)) return;
            lock (sync)
            {
                sessions.Add(new Session { G = g.Id, S = DateTime.Now.AddSeconds(-seconds), E = seconds, P = Duplicates.Console(g), U = HubSettings.Current.ActiveProfile });
                Store.Save("sitzungen.json", sessions);
            }
        }

        public static List<Session> All { get { lock (sync) return sessions?.Where(s => { var g = api?.Database.Games[s.G]; return g == null || !IsApp(g); }).ToList() ?? new List<Session>(); } }
        private static bool IsApp(Game g) => (g.Platforms?.Any(p => p.Name == "Apps") ?? false) || (g.GameId ?? "").StartsWith(Apps.GameIdPrefix);

        // ======================= Display =======================
        private static int page;
        private static int range;   // Consoles page: 0 = total, 1 = this month, 2 = this week (Ⓨ cycles)
        private static Grid host;
        private static string[] Pages => new[] { L.T("Overview"), L.T("Consoles"), L.T("History"), L.T("Your year") };
        private static bool byMonth;   // N4 History page: false = last 8 weeks, true = last 6 months (Ⓨ)

        public static void Open(int startPage = 0)
        {
            page = startPage; range = 0;
            host = new Grid();
            HubOverlay.ShowContent(host, OverlayLayout.Full, Pad, null, null);
            Render();
        }

        private static bool Pad(PadButton b)
        {
            if (b == PadButton.Left || b == PadButton.LB) { page = (page + Pages.Length - 1) % Pages.Length; Render(); return true; }
            if (b == PadButton.Right || b == PadButton.RB) { page = (page + 1) % Pages.Length; Render(); return true; }
            if (b == PadButton.Y && page == 1) { range = (range + 1) % 3; HubSound.Play("tick", 0.4); Render(); return true; }
            if (b == PadButton.Y && page == 2) { byMonth = !byMonth; HubSound.Play("tick", 0.4); Render(); return true; }
            return false;
        }

        private static void Render()
        {
            host.Children.Clear();
            var mine = All.Where(s => s.U == null || s.U == HubSettings.Current.ActiveProfile).ToList();
            var panel = new DockPanel { Margin = new Thickness(90, 60, 90, 50) };
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < Pages.Length; i++)
            {
                var t = HubOverlay.T(Pages[i], 30, i == page ? HubOverlay.TextBrush : HubOverlay.DimBrush, HubOverlay.Display, i == page ? FontWeights.Bold : FontWeights.Normal);
                t.Margin = new Thickness(0, 0, 40, 0); head.Children.Add(t);
            }
            DockPanel.SetDock(head, Dock.Top); panel.Children.Add(head);
            // 4.0 S3R/F9: shared key-cap hint bar
            var hints = new List<Hint> { new Hint("◀▶", L.T("Page")) };
            if (page == 1 || page == 2) hints.Add(new Hint("Y", L.T("Period")));
            hints.Add(new Hint("B", L.T("Back"))); hints.Add(new Hint(null, L.T("Profile: ") + L.D(HubSettings.Current.ActiveProfile)));
            var foot = Hints.Bar(hints.ToArray());
            foot.Margin = new Thickness(0, 16, 0, 0);
            DockPanel.SetDock(foot, Dock.Bottom); panel.Children.Add(foot);
            UIElement body = page == 0 ? Overview(mine) : page == 1 ? Consoles(mine) : page == 2 ? History(mine) : Year(mine);
            panel.Children.Add(body);
            var bg = new Border { Background = new LinearGradientBrush(Color.FromRgb(0x14, 0x14, 0x18), Color.FromRgb(0x07, 0x07, 0x0C), 90) };
            host.Children.Add(bg); host.Children.Add(panel);
            body.Opacity = 0; body.RenderTransform = new TranslateTransform(0, 24);
            body.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, Tokens.MotionMedium));
            ((TranslateTransform)body.RenderTransform).BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, Tokens.MotionMedium) { EasingFunction = Tokens.EaseOut });
        }

        private static string H(long sec) => sec >= 3600 ? $"{sec / 3600.0:0.#} h" : $"{sec / 60} min";

        private static UIElement Overview(List<Session> s)
        {
            var g = new Grid { Margin = new Thickness(0, 40, 0, 20) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            // left: last 14 days as bars
            var left = new StackPanel();
            var today = DateTime.Today;
            var days = Enumerable.Range(0, 14).Select(i => today.AddDays(i - 13)).ToList();
            var perDay = days.Select(d => s.Where(x => x.S.Date == d).Sum(x => x.E)).ToList();
            left.Children.Add(Label(L.T("Last 14 days")));
            left.Children.Add(Big(H(perDay.Sum())));
            left.Children.Add(Bars(days.Select(d => d.ToString("dd.", HubOverlay.De)).ToList(), perDay.Select(x => (double)x).ToList(), 300));
            var week = s.Where(x => x.S >= today.AddDays(-(((int)today.DayOfWeek + 6) % 7))).Sum(x => x.E);
            var month = s.Where(x => x.S.Year == today.Year && x.S.Month == today.Month).Sum(x => x.E);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 30, 0, 0) };
            row.Children.Add(Tile(L.T("This week"), H(week))); row.Children.Add(Tile(L.T("This month"), H(month))); row.Children.Add(Tile(L.T("Sessions"), s.Count(x => x.S >= today.AddDays(-30)) + L.T(" in 30 days")));
            left.Children.Add(row);
            g.Children.Add(left);
            // right: top games 30 days
            var right = new StackPanel(); Grid.SetColumn(right, 2);
            right.Children.Add(Label(L.T("Most played (30 days)")));
            var top = s.Where(x => x.S >= today.AddDays(-30)).GroupBy(x => x.G).Select(x => new { id = x.Key, sec = x.Sum(y => y.E) }).OrderByDescending(x => x.sec).Take(6).ToList();
            var max = top.Count > 0 ? top[0].sec : 1;
            foreach (var t in top) right.Children.Add(GameRow(t.id, t.sec, (double)t.sec / max));
            if (top.Count == 0) right.Children.Add(HubOverlay.T(L.T("No sessions in the last 30 days yet."), 19, HubOverlay.DimBrush));
            g.Children.Add(right);
            return g;
        }

        private static UIElement Consoles(List<Session> s)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 40, 0, 0) };
            var today = DateTime.Today;
            if (range == 1) s = s.Where(x => x.S.Year == today.Year && x.S.Month == today.Month).ToList();
            else if (range == 2) s = s.Where(x => x.S >= today.AddDays(-(((int)today.DayOfWeek + 6) % 7))).ToList();
            sp.Children.Add(Label(range == 0 ? L.T("Play time per console (total)") : range == 1 ? L.T("Play time per console (this month)") : L.T("Play time per console (this week)")));
            var per = s.GroupBy(x => string.IsNullOrEmpty(x.P) ? "PC" : x.P).Select(x => new { k = x.Key, sec = x.Sum(y => y.E), games = x.Select(y => y.G).Distinct().Count() }).OrderByDescending(x => x.sec).ToList();
            var max = per.Count > 0 ? per[0].sec : 1;
            foreach (var p in per.Take(12))
            {
                var r = new Grid { Margin = new Thickness(0, 10, 0, 0) };
                r.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) }); r.ColumnDefinitions.Add(new ColumnDefinition()); r.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
                r.Children.Add(HubOverlay.T(p.k, 24, HubOverlay.TextBrush, HubOverlay.Display, FontWeights.SemiBold));
                var bar = Bar((double)p.sec / max, 22); Grid.SetColumn(bar, 1); r.Children.Add(bar);
                var v = HubOverlay.T(L.T($"{H(p.sec)}  ·  {p.games} games"), 20, HubOverlay.DimBrush); v.Margin = new Thickness(20, 0, 0, 0); Grid.SetColumn(v, 2); r.Children.Add(v);
                sp.Children.Add(r);
            }
            if (per.Count == 0) sp.Children.Add(HubOverlay.T(range == 0 ? L.T("No data yet.") : L.T("No sessions in this period."), 20, HubOverlay.DimBrush));
            return new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        }

        /// <summary>N4: play time per console per week (last 8) or per month (last 6) as a heat table.</summary>
        private static UIElement History(List<Session> s)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 40, 0, 0) };
            var today = DateTime.Today;
            var weekStart = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
            var n = byMonth ? 6 : 8;
            var starts = Enumerable.Range(0, n).Select(i => byMonth ? new DateTime(today.Year, today.Month, 1).AddMonths(i - n + 1) : weekStart.AddDays(7 * (i - n + 1))).ToList();
            Func<DateTime, DateTime> next = d => byMonth ? d.AddMonths(1) : d.AddDays(7);
            sp.Children.Add(Label(byMonth ? L.T("Play time per console (last 6 months)") : L.T("Play time per console (last 8 weeks)")));
            var inRange = s.Where(x => x.S >= starts[0]).ToList();
            var per = inRange.GroupBy(x => string.IsNullOrEmpty(x.P) ? "PC" : x.P)
                .Select(x => new { k = x.Key, total = x.Sum(y => y.E), cells = starts.Select(d => x.Where(y => y.S >= d && y.S < next(d)).Sum(y => y.E)).ToList() })
                .OrderByDescending(x => x.total).Take(10).ToList();
            if (per.Count == 0) { sp.Children.Add(HubOverlay.T(L.T("No sessions in this period."), 20, HubOverlay.DimBrush)); return sp; }
            var max = Math.Max(1, per.SelectMany(x => x.cells).Max());
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            for (int i = 0; i < n; i++) g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
            for (int i = 0; i < n; i++)
            {
                var h = HubOverlay.T(byMonth ? starts[i].ToString("MMM", L.Culture) : starts[i].ToString("d MMM", L.Culture), 17, i == n - 1 ? HubOverlay.TextBrush : HubOverlay.DimBrush, null, FontWeights.SemiBold);
                h.HorizontalAlignment = HorizontalAlignment.Center; Grid.SetColumn(h, i + 1); g.Children.Add(h);
            }
            var tot = HubOverlay.T(L.T("Total"), 17, HubOverlay.DimBrush, null, FontWeights.SemiBold); tot.HorizontalAlignment = HorizontalAlignment.Right; Grid.SetColumn(tot, n + 1); g.Children.Add(tot);
            var accent = Tokens.Brush(Tokens.Accent);
            for (int r = 0; r < per.Count; r++)
            {
                var p = per[r];
                g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
                var name = HubOverlay.T(p.k, 22, HubOverlay.TextBrush, HubOverlay.Display, FontWeights.SemiBold); name.VerticalAlignment = VerticalAlignment.Center; name.TextTrimming = TextTrimming.CharacterEllipsis;
                Grid.SetRow(name, r + 1); g.Children.Add(name);
                for (int i = 0; i < n; i++)
                {
                    var sec = p.cells[i];
                    var cell = new Border { CornerRadius = new CornerRadius(10), Margin = new Thickness(4), Background = sec > 0 ? accent : EmptyCell, Opacity = sec > 0 ? 0.3 + 0.7 * sec / max : 1 };
                    var host = new Grid(); host.Children.Add(cell);
                    if (sec > 0) { var v = HubOverlay.T(sec < 60 ? "<1 min" : H(sec), 16, HubOverlay.TextBrush, null, FontWeights.SemiBold); v.HorizontalAlignment = HorizontalAlignment.Center; v.VerticalAlignment = VerticalAlignment.Center; host.Children.Add(v); }
                    Grid.SetRow(host, r + 1); Grid.SetColumn(host, i + 1); g.Children.Add(host);
                }
                var t = HubOverlay.T(p.total < 60 ? "<1 min" : H(p.total), 20, HubOverlay.DimBrush); t.HorizontalAlignment = HorizontalAlignment.Right; t.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetRow(t, r + 1); Grid.SetColumn(t, n + 1); g.Children.Add(t);
            }
            sp.Children.Add(g);
            return new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        }

        private static readonly Brush EmptyCell = new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF));

        private static UIElement Year(List<Session> all)
        {
            var year = DateTime.Today.Year;
            var s = all.Where(x => x.S.Year == year).ToList();
            var sp = new StackPanel { Margin = new Thickness(0, 30, 0, 0) };
            sp.Children.Add(HubOverlay.T(L.T($"Your year {year}"), 64, HubOverlay.TextBrush, HubOverlay.Display, FontWeights.Bold));
            if (s.Count == 0) { sp.Children.Add(HubOverlay.T(L.T("No sessions this year yet."), 22, HubOverlay.DimBrush)); return sp; }
            var total = s.Sum(x => x.E);
            var topGame = s.GroupBy(x => x.G).Select(x => new { id = x.Key, sec = x.Sum(y => y.E) }).OrderByDescending(x => x.sec).First();
            var topConsole = s.GroupBy(x => string.IsNullOrEmpty(x.P) ? "PC" : x.P).OrderByDescending(x => x.Sum(y => y.E)).First().Key;
            var longest = s.OrderByDescending(x => x.E).First();
            var firstTimes = all.GroupBy(x => x.G).Count(x => x.Min(y => y.S).Year == year);
            var bestMonth = s.GroupBy(x => x.S.Month).OrderByDescending(x => x.Sum(y => y.E)).First();
            var weekday = s.GroupBy(x => x.S.DayOfWeek).OrderByDescending(x => x.Sum(y => y.E)).First().Key;
            int achYear = 0;
            try { foreach (var id in s.Select(x => x.G).Distinct()) { var a = MoreData.ReadAch(id); if (a != null) achYear += a.Items.Count(it => it.Unlocked && it.When.Year == year); } } catch { }
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, Margin = new Thickness(0, 30, 0, 0) };
            grid.Children.Add(Tile(L.T("Played"), L.T($"{total / 3600} hours")));
            grid.Children.Add(Tile(L.T("Sessions"), s.Count.ToString()));
            grid.Children.Add(Tile(L.T("Newly started"), firstTimes + L.T(" games")));
            grid.Children.Add(Tile(L.T("Achievements"), achYear.ToString()));
            grid.Children.Add(Tile(L.T("Favorite console"), topConsole));
            grid.Children.Add(Tile(L.T("Busiest month"), new DateTime(year, bestMonth.Key, 1).ToString("MMMM", HubOverlay.De)));
            grid.Children.Add(Tile(L.T("Favorite day"), HubOverlay.De.DateTimeFormat.GetDayName(weekday)));
            grid.Children.Add(Tile(L.T("Longest session"), H(longest.E)));
            sp.Children.Add(grid);
            sp.Children.Add(Label(L.T("Your game of the year")));
            sp.Children.Add(GameRow(topGame.id, topGame.sec, 1, 30));
            // fade in one after another
            int i = 0;
            foreach (UIElement c in grid.Children)
            {
                c.Opacity = 0;
                c.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, Tokens.MotionMedium) { BeginTime = TimeSpan.FromMilliseconds(250 + 110 * i++) });
            }
            return sp;
        }

        // ---------- Building blocks ----------
        private static readonly Brush Pill = Tokens.Brush(Tokens.Pill); // 4.0 S3R/F9: no tint
        private static TextBlock Label(string s) { var t = HubOverlay.T(s.ToUpper(HubOverlay.De), 16, HubOverlay.DimBrush, null, FontWeights.SemiBold); t.Margin = new Thickness(0, 24, 0, 10); return t; }
        private static TextBlock Big(string s) => HubOverlay.T(s, 56, HubOverlay.TextBrush, HubOverlay.Display, FontWeights.Bold);

        private static Border Tile(string label, string value)
        {
            // 4.0 S3R/F9 (concept v2): plain stat - value above label, no card
            var b = new Border { Padding = new Thickness(0, 6, 0, 6), Margin = new Thickness(0, 0, 56, 14) };
            var sp = new StackPanel();
            sp.Children.Add(HubOverlay.T(value, 30, HubOverlay.TextBrush, HubOverlay.Display, FontWeights.Bold));
            sp.Children.Add(HubOverlay.T(label, 16, HubOverlay.DimBrush));
            b.Child = sp; return b;
        }

        private static Grid Bar(double frac, double height)
        {
            var g = new Grid { Height = height, Background = HubOverlay.HairBrush, VerticalAlignment = VerticalAlignment.Center };
            var b = new Border { CornerRadius = new CornerRadius(height / 2), Background = Pill, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            g.Children.Add(b);
            g.Loaded += (o, e) => b.BeginAnimation(FrameworkElement.WidthProperty, new DoubleAnimation(0, Math.Max(2, g.ActualWidth * Math.Min(1, frac)), Tokens.MotionSlow) { EasingFunction = Tokens.EaseOut });
            return g;
        }

        private static UIElement Bars(List<string> labels, List<double> values, double height)
        {
            var max = Math.Max(1, values.Max());
            var g = new Grid { Height = height + 30, Margin = new Thickness(0, 20, 0, 0) };
            for (int i = 0; i < values.Count; i++)
            {
                g.ColumnDefinitions.Add(new ColumnDefinition());
                var col = new Grid { Margin = new Thickness(4, 0, 4, 0) };
                col.RowDefinitions.Add(new RowDefinition()); col.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
                var bar = new Border { CornerRadius = new CornerRadius(6, 6, 2, 2), Background = values[i] > 0 ? Pill : HubOverlay.HairBrush, VerticalAlignment = VerticalAlignment.Bottom, Height = 0 };
                var h = Math.Max(4, height * values[i] / max);
                bar.BeginAnimation(FrameworkElement.HeightProperty, new DoubleAnimation(0, h, Tokens.MotionSlow) { BeginTime = TimeSpan.FromMilliseconds(30 * i), EasingFunction = Tokens.EaseOut });
                col.Children.Add(bar);
                var l = HubOverlay.T(labels[i], Tokens.TypeCaption, HubOverlay.DimBrush); l.HorizontalAlignment = HorizontalAlignment.Center; l.VerticalAlignment = VerticalAlignment.Bottom; Grid.SetRow(l, 1);
                col.Children.Add(l);
                Grid.SetColumn(col, i); g.Children.Add(col);
            }
            return g;
        }

        private static UIElement GameRow(Guid id, long sec, double frac, double size = 22)
        {
            var game = api.Database.Games[id];
            var r = new Grid { Margin = new Thickness(0, 8, 0, 8) };
            r.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); r.ColumnDefinitions.Add(new ColumnDefinition());
            var img = new Image { Width = size * 3, Height = size * 4, Stretch = Stretch.UniformToFill, Source = GameMedia.Bitmap(GameMedia.Full(game?.CoverImage), (int)(size * 6)) };
            var ib = new Border { CornerRadius = new CornerRadius(Tokens.RadiusS), ClipToBounds = true, Child = img, Margin = new Thickness(0, 0, 18, 0) };
            r.Children.Add(ib);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(HubOverlay.T(game?.Name ?? L.T("(removed)"), size, HubOverlay.TextBrush, HubOverlay.Display, FontWeights.SemiBold));
            sp.Children.Add(HubOverlay.T(H(sec) + (game != null ? "  ·  " + Duplicates.Console(game) : ""), size * 0.75, HubOverlay.DimBrush));
            var bar = Bar(frac, 8); bar.Margin = new Thickness(0, 8, 0, 0); sp.Children.Add(bar);
            Grid.SetColumn(sp, 1); r.Children.Add(sp);
            return r;
        }
    }
}
