using Playnite.SDK;
using Playnite.SDK.Controls;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ConsoleHub
{
    /// <summary>
    /// 3.0 – Worlds: PC · Emulation · Recompilation · Apps. A world is a view over the same library
    /// (filter combination world + console + list). New worlds = one more entry in <see cref="All"/>.
    /// Boot screen → main menu (3D stage) → [Emulation: console select] → shelf. Ⓑ on the shelf goes one level back.
    /// </summary>
    internal static class Worlds
    {
        public class World { public string Key, Name, Icon, Blurb; }
        public static readonly List<World> All = new List<World>
        {
            new World { Key = "pc", Name = "PC", Icon = "", Blurb = L.T("Your PC games") },
            new World { Key = "emu", Name = "Emulation", Icon = "", Blurb = L.T("Consoles past and present") },
            new World { Key = "recomp", Name = "Recompilation", Icon = "", Blurb = L.T("Console games as native PC ports") },
            new World { Key = "apps", Name = "Apps", Icon = "", Blurb = L.T("Browser, YouTube, Discord and more") },
        };

        internal static IPlayniteAPI Api;
        public static bool InMenu => HubOverlay.IsOpen && menuOpen;
        private static bool menuOpen;
        private static Stage3D mainStage; private static string mainSig;
        private static volatile bool libChanged = true; private static bool libSubscribed;

        public static World Current => All.FirstOrDefault(w => w.Key == HubSettings.Current.LastWorld) ?? All[0];
        /// <summary>P2: worlds on the main menu (HubSettings.HiddenWorlds removed; never empty).</summary>
        public static List<World> Shown { get { var h = HubSettings.Current.HiddenWorlds ?? new List<string>(); var l = All.Where(x => !h.Contains(x.Key)).ToList(); return l.Count > 0 ? l : All.ToList(); } }
        /// <summary>P2: rebuild the main menu next time (world visibility or app choice changed).</summary>
        public static void Invalidate() { libChanged = true; }

        // ---------------- Games per world ----------------
        /// <summary>World a game belongs to ("pc", "emu", "recomp", "apps"), the same rules as GamesOf (installed state ignored).</summary>
        internal static string WorldOf(Game g) => GameMedia.IsApp(g) ? "apps" : Recompilations.Is(g) ? "recomp" : Emulated(g) ? "emu" : "pc";
        private static bool Emulated(Game g) => (g.GameActions?.Any(a => a.Type == GameActionType.Emulator) ?? false) && !Recompilations.Is(g);
        private static IEnumerable<Game> Visible() => Api.Database.Games.Where(g => !g.Hidden);
        public static List<Game> GamesOf(string world)
        {
            switch (world)
            {
                case "pc": return Visible().Where(g => g.IsInstalled && !GameMedia.IsApp(g) && !Recompilations.Is(g) && !Emulated(g)).ToList();
                case "emu": return Visible().Where(g => g.IsInstalled && Emulated(g)).ToList();
                case "recomp": return Visible().Where(g => Recompilations.Is(g) && Recompilations.LauncherChosen(g)).ToList();
                case "apps": return Visible().Where(g => GameMedia.IsApp(g) && Apps.IsChosen(g)).ToList();
            }
            return new List<Game>();
        }

        private static Game Showcase(List<Game> games) =>
            games.Where(g => g.CoverImage != null).OrderByDescending(g => g.LastActivity ?? DateTime.MinValue).ThenByDescending(g => g.Playtime).FirstOrDefault() ?? games.FirstOrDefault();

        private static PlatformInfo InfoOf(Game g)
        {
            if (g == null) return PlatformInfo.Pc;
            var p = g.Platforms?.FirstOrDefault(x => PlatformInfo.Of(x) != PlatformInfo.Pc) ?? g.Platforms?.FirstOrDefault();
            return PlatformInfo.Of(p);
        }

        internal static Color AccentOf(PlatformInfo info)
        {
            var c = info?.Case?.BannerBg ?? Tokens.Accent;
            if (c.R + c.G + c.B < 90) c = info?.Case?.Body ?? c;
            if (c.R + c.G + c.B < 90) c = Tokens.Accent;
            return c;
        }

        private static string Bg(Game g) => g == null ? null : GameMedia.Background(g) ?? GameMedia.Full(g.CoverImage);

        // ---------------- Main menu ----------------
        public static void ShowMainMenu(string select = null)
        {
            try
            {
                var swTotal = System.Diagnostics.Stopwatch.StartNew();
                PrefetchConsoles();   // 4.0 S5d: console list ready before Ⓐ on Emulation
                // 4.0 (P01): library unchanged since the last build -> reuse the stage at once, without recomputing the entries
                if (!libSubscribed && Api != null)
                {
                    libSubscribed = true;
                    Api.Database.Games.ItemUpdated += (s, e) => libChanged = true;
                    Api.Database.Games.ItemCollectionChanged += (s, e) => libChanged = true;
                }
                if (mainStage != null && !libChanged)
                {
                    var fi = Math.Max(0, Shown.FindIndex(w => w.Key == (select ?? HubSettings.Current.LastWorld)));
                    menuOpen = true;
                    mainStage.Reopen(fi);
                    HubPanels.Rep?.Line($"Main menu reused (library unchanged): {swTotal.ElapsedMilliseconds} ms");
                    return;
                }
                libChanged = false;
                var items = new List<StageItem>();
                foreach (var w in Shown)
                {
                    var games = GamesOf(w.Key);
                    var g = Showcase(games);
                    PlatformInfo info;
                    if (w.Key == "pc") info = PlatformInfo.Pc;
                    else if (w.Key == "apps") info = PlatformInfo.Apps;
                    else if (w.Key == "recomp") info = PlatformInfo.Of(Api.Database.Platforms.FirstOrDefault(p => p.Name == "Recompilation") ?? new Platform("Recompilation"));
                    else info = InfoOf(g);
                    string sub;
                    if (w.Key == "emu") sub = L.T($"{games.Select(x => Duplicates.Console(x)).Distinct().Count()} consoles · {games.Count} games");
                    else if (w.Key == "recomp") sub = L.T($"{games.Count(x => x.IsInstalled)} ready to play · {games.Count} projects");
                    else sub = L.T($"{games.Count} {(w.Key == "apps" ? "Apps" : "games")}");
                    // 3.1: hardware instead of covers – PC tower (always the same), changing console, server, tablet
                    string hw = w.Key == "pc" ? "pc" : w.Key == "recomp" ? (Hardware.FileFor("_hub", "recomp") != null ? "recomp" : "server") : w.Key == "apps" ? "apps"
                              : Hardware.FileFor("_hub", "emu") != null ? "emu" : "console:" + MenuConsole(games).Key;   // R7: owner - Emulation = retro TV + console (_hub\emu.glb), not the last used console
                    if (w.Key == "emu") info = MenuConsole(games);
                    items.Add(new StageItem
                    {
                        Key = w.Key, Title = w.Name, Sub = sub, Hint = g != null && w.Key != "apps" ? L.T("Recent: ") + g.Name : w.Blurb,
                        Info = info, Game = g, Background = Bg(g), Accent = AccentOf(info), Music = "Hauptmenü", Hardware = hw,
                        Recent = g != null && w.Key != "apps" ? g.Name : null
                    });
                }
                var idx = Math.Max(0, items.FindIndex(i => i.Key == (select ?? HubSettings.Current.LastWorld)));
                menuOpen = true;
                var msItems = swTotal.ElapsedMilliseconds;
                // 3.3: reuse the unchanged stage (build ~3 s -> going back to the main menu took that long)
                var sig = string.Join("|", items.Select(i => i.Key + "/" + i.Sub + "/" + i.Hint + "/" + i.Hardware + "/" + i.Background + "/" + i.Game?.Id + "/" + i.Info?.Key));
                if (mainStage != null && sig == mainSig)
                {
                    mainStage.Reopen(idx);
                    HubPanels.Rep?.Line($"Main menu reused: {swTotal.ElapsedMilliseconds} ms");
                    return;
                }
                var stage3d = new Stage3D("LUMEN", items, idx, it =>
                {
                    if (it.Key == "emu") { ShowConsoles(); return; }
                    Enter(it.Key, null);
                },
                null,   // Ⓑ in the main menu: last level, no effect
                b =>
                {
                    if (b == PadButton.X) { menuOpen = false; HubPanels.Settings(BackToMain); return true; }
                    if (b == PadButton.Y) { menuOpen = false; AchievementCenter.Open(BackToMain); return true; }
                    if (b == PadButton.Start) { menuOpen = false; HubPanels.Power(); return true; }
                    return false;
                }, L.T("Ⓐ Open    ◀ ▶ Choose    ▼ Continue    Ⓧ Settings    Ⓨ Achievements    ☰ Power & Exit"),
                // 4.0 (owner 2026-11-25): Ⓐ on the focused "Continue" chip starts that world's last game; Ⓐ on the world still opens the world
                it => Continue(it));
                var msCtor = swTotal.ElapsedMilliseconds;
                mainStage = stage3d; mainSig = sig;
                stage3d.Show();
                ConsoleHub.Hardware.WarmFiles();   // 4.0 (S3.4): console models for the console select, off the UI thread
                PrewarmDetails();
                HubPanels.Rep?.Line($"Main menu built: items {msItems} ms, stage {msCtor - msItems} ms, show {swTotal.ElapsedMilliseconds - msCtor} ms");
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Error(e, "Hauptmenü"); menuOpen = false; }
        }

        /// <summary>
        /// 4.0 (S3.4b, P01): the first opening of the game details per session cost one ~150 ms frame (Playnite builds the
        /// details template then; the second opening was ~48 ms). Build that template once while the main menu is idle
        /// (first time: still behind the boot screen), so the user's first Ⓧ only binds and shows it.
        /// </summary>
        private static bool detailsWarmed;
        private static void PrewarmDetails()
        {
            if (detailsWarmed) return;
            detailsWarmed = true;
            Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    var w = HubOverlay.PlayniteWindow();
                    var d = w == null ? null : Diagnostics.FindByName(w, "PART_ElemGameDetails") as Control;
                    if (d == null) { ConsoleHubPlugin.Log.Info("Details warm-up: view not found"); return; }
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var applied = d.ApplyTemplate();
                    ConsoleHubPlugin.Log.Info($"Details warm-up: template {(applied ? "built" : "already there")} in {sw.ElapsedMilliseconds} ms");
                }
                catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Details warm-up"); }
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        /// <summary>3.2: Ⓑ in a window opened from the main menu (settings, achievements) leads back to the main menu - not after an action.</summary>
        internal static void BackToMain() { if (HubOverlay.LastCloseByBack) ShowMainMenu(); }

        /// <summary>Console for Emulation in the main menu: changes on every Lumen start (random among the consoles with games).</summary>
        private static PlatformInfo menuConsole;
        private static PlatformInfo MenuConsole(List<Game> emu)
        {
            if (menuConsole != null) return menuConsole;
            var infos = emu.Select(InfoOf).Where(i => i != null && i.Key != null).GroupBy(i => i.Key).Select(x => x.First()).ToList();
            menuConsole = infos.Count > 0 ? infos[new Random().Next(infos.Count)] : PlatformInfo.Pc;
            return menuConsole;
        }

        // ---------------- Console select (Emulation) ----------------
        /// <summary>4.0 S5d: console-select items (pure data, no UI) - also prepared in the background while the main menu is shown.</summary>
        private static List<StageItem> ConsoleItems()
        {
            var items = new List<StageItem>();
            var emu = GamesOf("emu");
            var ach = AchievementCenter.UnlockedPerGame();
            // 4.0 R7 (P01): one pass over ~3,500 games instead of one scan per console (was ~60 ms of the first-open frame)
            var byPlatform = new Dictionary<Guid, List<Game>>();
            foreach (var x in emu)
                if (x.PlatformIds != null)
                    foreach (var pid in x.PlatformIds.Distinct())
                    {
                        if (!byPlatform.TryGetValue(pid, out var l)) byPlatform[pid] = l = new List<Game>();
                        l.Add(x);
                    }
            foreach (var c in Library.ConsoleChoices())
            {
                var ids = c.Settings?.Platform?.Ids ?? new List<Guid>();
                // same set and order as before: games of any of the console's platforms, in library order, no duplicates
                var games = ids.Count == 1
                    ? (byPlatform.TryGetValue(ids[0], out var one) ? one.ToList() : new List<Game>())
                    : emu.Where(x => x.PlatformIds != null && x.PlatformIds.Any(ids.Contains)).ToList();
                if (games.Count == 0)
                {
                    // N3: Settings → Interface → "Hide consoles without games" off = every configured console stays selectable
                    if (HubSettings.Current.HideEmptyConsoles || ids.Count == 0) continue;
                    var pinfo = PlatformInfo.Of(Api.Database.Platforms.Get(ids[0]) ?? new Platform(c.Name));
                    items.Add(new StageItem { Key = c.Name, Title = c.Name, Sub = L.T("No games yet"), Info = pinfo, Accent = AccentOf(pinfo), Music = c.Name, Hardware = "console:" + pinfo.Key });
                    continue;
                }
                var g = Showcase(games);
                var info = InfoOf(g);
                var bgFile = Bg(g);
                // 4.0 (P01): achievements from the cache of the achievements centre instead of checking a file per game (~3,500 games)
                var unlocked = games.Sum(x => ach.TryGetValue(x.Id, out var n) ? n : 0);
                var withAch = games.Count(x => ach.ContainsKey(x.Id));
                // 4.0 S5: total playtime per console (whole hours; under one hour not shown)
                var hours = (long)(games.Sum(x => (double)x.Playtime) / 3600);
                items.Add(new StageItem
                {
                    Key = c.Name, Title = c.Name, Sub = L.T($"{games.Count} {(games.Count == 1 ? "game" : "games")}") + (hours > 0 ? L.T($" · {hours} h played") : "") + (withAch > 0 ? L.T($" · {unlocked} achievements") : ""),
                    Hint = g != null ? L.T("Recent: ") + g.Name : null, Info = info, Game = g, Background = bgFile, Accent = AccentOf(info), Music = c.Name,
                    Hardware = "console:" + info.Key, Recent = g?.Name
                });
            }
            return items;
        }
        private static List<StageItem> prefetched; private static DateTime prefetchedAt;

        /// <summary>Main menu shown -> prepare the console list off the UI thread so the first Ⓐ on Emulation only builds the stage.</summary>
        internal static void PrefetchConsoles()
        {
            System.Threading.Tasks.Task.Run(() =>
            {
                try { var list = ConsoleItems(); lock (consoleAccent) { prefetched = list; prefetchedAt = DateTime.Now; } }
                catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Console prefetch"); }
            });
        }

        public static void ShowConsoles(string select = null)
        {
            var swTotal = System.Diagnostics.Stopwatch.StartNew();
            List<StageItem> items = null;
            lock (consoleAccent) { if (prefetched != null && (DateTime.Now - prefetchedAt).TotalMinutes < 5) items = prefetched; prefetched = null; }
            var fromPrefetch = items != null;
            if (items == null) items = ConsoleItems();
            foreach (var it in items) consoleAccent[it.Key] = it.Accent;
            emuNoConsoles = items.Count == 0;   // R7: no console list -> Ⓑ on the shelf goes to the main menu (no loop)
            if (items.Count == 0) { Enter("emu", null); return; }
            var idx = Math.Max(0, items.FindIndex(i => i.Key == (select ?? HubSettings.Current.LastConsole)));
            menuOpen = true;
            // 4.0 (P01): reuse the unchanged console stage (build ~2.8 s with images > 600 ms, like 3.3 for the main menu)
            var sig = string.Join("|", items.Select(i => i.Key + "/" + i.Sub + "/" + i.Hint + "/" + i.Hardware + "/" + i.Background + "/" + i.Game?.Id + "/" + i.Info?.Key));
            if (consoleStage != null && sig == consoleSig)
            {
                consoleStage.Reopen(idx);
                HubPanels.Rep?.Line($"Console select reused: {swTotal.ElapsedMilliseconds} ms");
                return;
            }
            var msItems = swTotal.ElapsedMilliseconds;
            consoleStage = new Stage3D("LUMEN  ›  EMULATION", items, idx, it => Enter("emu", it.Key), () => ShowMainMenu("emu"));
            consoleSig = sig;
            consoleStage.Show();
            HubPanels.Rep?.Line($"Console select built: items {msItems} ms{(fromPrefetch ? " (prefetched)" : "")}, total {swTotal.ElapsedMilliseconds} ms");
        }
        private static Stage3D consoleStage; private static string consoleSig;

        /// <summary>R7 test (debug probe "models/a,b,c"): show any console models on the stage, also ones without games (orientation checks).</summary>
        internal static void ShowModels(string[] keys)
        {
            var items = keys.Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => new StageItem { Key = k, Title = k, Sub = "model test", Hardware = "console:" + k.Trim() }).ToList();
            if (items.Count == 0) return;
            menuOpen = true; consoleSig = null;
            new Stage3D("LUMEN  ›  MODEL TEST", items, 0, it => ShowModels(keys), () => ShowMainMenu()).Show();
        }

        // ---------------- Enter / Back ----------------
        public static void Enter(string world, string console)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew(); long t0, t1, t2, t3;
            var s = HubSettings.Current;
            s.LastWorld = world;
            if (console != null) s.LastConsole = console;
            // the list tab is shared by all worlds: a list that is empty here (e.g. "Updates" left in Recompilation) would leave the
            // shelf without games and Playnite puts focus on its top bar -> start on "All" instead
            if (s.LastList != "all") { var counts = Library.Counts(); if (!counts.TryGetValue(s.LastList ?? "", out var n) || n == 0) s.LastList = "all"; }
            HubSettings.Save();
            ShelfControl.Current?.CloseDetails();
            t0 = sw.ElapsedMilliseconds;
            Library.Apply();
            t1 = sw.ElapsedMilliseconds;
            menuOpen = false;
            HubOverlay.Close();
            RestoreMusic();
            t2 = sw.ElapsedMilliseconds;
            // console look: accent colour of the console (Emulation), else default. 4.0 S5d: colour remembered from the console
            // stage instead of scanning all emulated games on the UI thread during the transition
            Color? accent = null;
            if (world == "emu")
                accent = consoleAccent.TryGetValue(s.LastConsole ?? "", out var known) ? known
                       : AccentOf(InfoOf(Showcase(GamesOf("emu").Where(g => Duplicates.Console(g) == s.LastConsole || PlatformInfo.Of(g).Short == s.LastConsole).ToList())));
            Accent.Theme(accent);
            t3 = sw.ElapsedMilliseconds;
            HubPanels.Rep?.Line($"World enter {world}/{console}: save+details {t0} ms, list {t1 - t0} ms, close+music {t2 - t1} ms, accent {t3 - t2} ms");
        }
        private static readonly Dictionary<string, Color> consoleAccent = new Dictionary<string, Color>();

        /// <summary>
        /// Main-menu "Continue" chip: start the world's last game the same way as from the shelf - open that shelf (list "all",
        /// so the game is in it), select the game, then start it. Starting while the main-menu overlay holds Playnite's window
        /// locked left Playnite reacting to pad buttons under later Lumen panels (found 2026-11-25 with a blocked test start).
        /// After the game the user is on that shelf with the game focused, like after any shelf start.
        /// </summary>
        private static void Continue(StageItem it)
        {
            var g = it.Game; if (g == null) return;
            HubPanels.Rep?.Line("Main menu: continue " + g.Name);
            HubSettings.Current.LastList = "all";
            string console = null;
            if (it.Key == "emu")   // the console shelf whose filter holds the game's platform (same lookup as the console select)
                console = Library.ConsoleChoices().FirstOrDefault(c => c.Settings?.Platform?.Ids?.Any(id => g.PlatformIds?.Contains(id) == true) == true)?.Name;
            Enter(it.Key, console);
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            t.Tick += (s, e) =>
            {
                t.Stop();
                try { Api.MainView.SelectGame(g.Id); Api.StartGame(g.Id); }
                catch (Exception ex) { ConsoleHubPlugin.Log.Warn(ex, "Continue"); }
            };
            t.Start();
        }

        private static void RestoreMusic() => MusicPlayer.Current?.PlayChannel(Library.CurrentConsole);

        /// <summary>N2: what Playnite opens after the boot screen (Settings → Interface → Start in). Hidden or missing worlds fall back to the main menu.</summary>
        public static void ShowStart()
        {
            var s = HubSettings.Current; var w = s.LastWorld;
            var ok = s.StartView > 0 && Shown.Any(x => x.Key == w);
            if (!ok) { ShowMainMenu(); return; }
            if (w == "emu")
            {
                var known = !string.IsNullOrEmpty(s.LastConsole) && Library.ConsoleChoices().Any(c => c.Name == s.LastConsole);
                if (s.StartView == 2 && known) Enter("emu", s.LastConsole); else ShowConsoles(s.LastConsole);
            }
            else Enter(w, null);
        }

        /// <summary>Ⓑ on the shelf: one level back.</summary>
        private static bool emuNoConsoles;
        public static void Back()
        {
            if (HubSettings.Current.LastWorld == "emu" && !emuNoConsoles) ShowConsoles(HubSettings.Current.LastConsole);
            else ShowMainMenu(HubSettings.Current.LastWorld);
        }

        public static string Breadcrumb()
        {
            var w = Current;
            return w.Key == "emu" ? L.T("Emulation") + "  ›  " + Library.CurrentConsole : w.Name;
        }
    }

    /// <summary>3.0 – top bar: [Ⓑ ‹ World › Console]   LB  All · Recent · Favourites …  RB (tabs with sliding marker).</summary>
    public class TopBarControl : PluginUserControl
    {
        private readonly TextBlock crumb = new TextBlock();
        private readonly StackPanel tabs = new StackPanel { Orientation = Orientation.Horizontal };
        private readonly Border marker = new Border { CornerRadius = new CornerRadius(22.5), Height = 45, Width = 0, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Background = Tokens.Brush(Tokens.Pill), RenderTransform = new TranslateTransform() };   // 4.0 S3R/F5: active tab = solid light pill (no tint)
        internal static readonly Brush BarFill = Tokens.Brush(Tokens.White(0x0F)), BarLine = Tokens.Brush(Tokens.White(0x1F));

        public TopBarControl()
        {
            // 4.0 board parity (Shelf-new): crumb on the left without a pill, the tab pill centred on the screen
            var grid = new Grid { VerticalAlignment = VerticalAlignment.Center };
            var back = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, Background = Brushes.Transparent };
            var key = new Border { CornerRadius = new CornerRadius(22.5), Width = 45, Height = 45, Background = Tokens.Brush(Tokens.White(0x1A)), Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };
            key.Child = new TextBlock { Text = Hints.Cap("B"), Tag = Hints.Tagged("B"), FontSize = 18, FontWeight = FontWeights.ExtraBold, Foreground = HubOverlay.TextBrush, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            back.Children.Add(key);
            crumb.VerticalAlignment = VerticalAlignment.Center; crumb.Foreground = HubOverlay.TextBrush;
            back.Children.Add(crumb);
            back.MouseLeftButtonUp += (s, e) => { PressFx.Pulse(key); Worlds.Back(); };
            grid.Children.Add(back);
            var pill = new Border { CornerRadius = new CornerRadius(30), Height = 60, Background = BarFill, BorderBrush = BarLine, BorderThickness = new Thickness(1.5), Padding = new Thickness(7.5, 0, 7.5, 0),
                                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var inner = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            inner.Children.Add(Key("LB"));
            var g = new Grid { Margin = new Thickness(3, 0, 3, 0) };
            g.Children.Add(marker); g.Children.Add(tabs);
            inner.Children.Add(g);
            inner.Children.Add(Key("RB"));
            pill.Child = inner;
            // many tabs (PC world) or longer German labels: shrink instead of running into the clock pill on the right
            grid.Children.Add(new Viewbox { Child = pill, StretchDirection = StretchDirection.DownOnly, MaxWidth = 960, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            Content = grid;
            Action refresh = () => Dispatcher.BeginInvoke(new Action(Refresh));
            Library.Changed += refresh; ConsoleTabs.ChoicesChanged += refresh;
            Unloaded += (s, e) => { Library.Changed -= refresh; ConsoleTabs.ChoicesChanged -= refresh; };
            Loaded += (s, e) => Refresh();
        }

        private static UIElement Key(string t)
        {
            var b = new Border { CornerRadius = new CornerRadius(19.5), Height = 39, Background = Tokens.Brush(Tokens.White(0x1A)), Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            b.Child = new TextBlock { Text = t, FontSize = 16, FontWeight = FontWeights.ExtraBold, Foreground = HubOverlay.TextBrush, VerticalAlignment = VerticalAlignment.Center };
            return b;
        }

        private void Refresh()
        {
            // board: "Emulation" dim, "NES" bold, no separator glyph
            crumb.Inlines.Clear();
            var parts = Worlds.Breadcrumb().Split('›');
            for (int i = 0; i < parts.Length; i++)
            {
                var last = i == parts.Length - 1;
                crumb.Inlines.Add(new System.Windows.Documents.Run(parts[i].Trim() + (last ? "" : "   ")) { FontSize = last ? 25 : 22, FontWeight = last ? FontWeights.Bold : FontWeights.Normal, Foreground = last ? HubOverlay.TextBrush : Tokens.Brush(Tokens.White(0xB3)) });
            }
            tabs.Children.Clear();
            var counts = Library.Counts();
            var cur = Library.CurrentMode;
            TextBlock active = null;
            foreach (var m in Library.Modes.Where(m => m.Key == "all" || m.Key == cur.Key || (counts.TryGetValue(m.Key, out var n) && n > 0)))
            {
                var mm = m;
                var t = new TextBlock { Text = Library.DisplayShort(m), FontSize = 21, Padding = new Thickness(m.Key == cur.Key ? 24 : 21, 8, m.Key == cur.Key ? 24 : 21, 9), Foreground = m.Key == cur.Key ? Tokens.Brush(Tokens.PillText) : HubOverlay.DimBrush, FontWeight = m.Key == cur.Key ? FontWeights.Bold : FontWeights.SemiBold, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
                // 4.0 S5e: active tab shows its game count ("All 79", concept board)
                if (m.Key == cur.Key && counts.TryGetValue(m.Key, out var cnt)) t.Inlines.Add(new System.Windows.Documents.Run(" " + cnt) { FontWeight = FontWeights.Bold, Foreground = Tokens.Brush(Tokens.PillText), FontSize = 21 } );
                if (m.Key != cur.Key) { t.MouseEnter += (s, e) => t.Foreground = HubOverlay.TextBrush; t.MouseLeave += (s, e) => t.Foreground = HubOverlay.DimBrush; }   // 4.0 S5g: hover highlight
                t.MouseLeftButtonUp += (s, e) => { HubSettings.Current.LastList = mm.Key; HubSettings.Save(); Library.Apply(); };
                tabs.Children.Add(t);
                if (m.Key == cur.Key) active = t;
            }
            if (active != null)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        var p = active.TransformToAncestor(tabs).Transform(new Point(0, 0));
                        var tt = (TranslateTransform)marker.RenderTransform;
                        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                        tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(p.X, Tokens.MotionStd) { EasingFunction = ease });
                        var from = double.IsNaN(marker.Width) ? 0 : marker.ActualWidth;
                        marker.BeginAnimation(WidthProperty, new DoubleAnimation(from, Math.Max(1, active.ActualWidth), Tokens.MotionStd) { EasingFunction = ease });
                    }
                    catch { }
                }), System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    /// <summary>3.0 – retro info under the title (Emulation only): region, manual, achievements.</summary>
    public class RetroInfoControl : PluginUserControl
    {
        private readonly StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        public RetroInfoControl() { Content = sp; }

        public override void GameContextChanged(Game oldContext, Game newContext)
        {
            sp.Children.Clear();
            var g = newContext;
            if (g == null || !(g.GameActions?.Any(a => a.Type == GameActionType.Emulator) ?? false)) { Visibility = Visibility.Collapsed; return; }
            Visibility = Visibility.Visible;
            void Pill(string icon, string text)
            {
                var b = new Border { CornerRadius = new CornerRadius(Tokens.RadiusM), Padding = new Thickness(9, 2, 10, 3), Margin = new Thickness(8, 0, 0, 0), Background = new SolidColorBrush(Tokens.White(0x26)) };
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(new TextBlock { Text = icon, FontFamily = HubOverlay.Icons, FontSize = 12, Margin = new Thickness(0, 2, 6, 0), Foreground = HubOverlay.TextBrush });
                row.Children.Add(new TextBlock { Text = text, FontSize = 15, Foreground = HubOverlay.TextBrush });
                b.Child = row; sp.Children.Add(b);
            }
            var region = g.Regions?.FirstOrDefault()?.Name;
            if (!string.IsNullOrEmpty(region)) Pill("", region);
            var ach = MoreData.ReadAch(g.Id);
            if (ach != null && ach.Items.Count > 0) Pill("", $"{ach.Items.Count(i => i.Unlocked)}/{ach.Items.Count}");
            try { if (Manuals.Current?.Find(g) != null) Pill("", L.T("Manual")); } catch { }
        }
    }
}
