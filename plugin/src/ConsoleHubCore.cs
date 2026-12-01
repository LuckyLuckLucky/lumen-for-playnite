using Playnite.SDK;
using Playnite.SDK.Data;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;

namespace ConsoleHub
{
    /// <summary>
    /// Console hub: emulation (emulators, scanner, live detection), PC game detection, apps (browser/YouTube/Twitch/Discord),
    /// quick menu (View + Menu held), controller mouse, standby protection and theme elements.
    /// </summary>
    public class ConsoleHubPlugin : GenericPlugin, IQuickMenuHost
    {
        internal static readonly ILogger Log = LogManager.GetLogger();
        public override Guid Id { get; } = Guid.Parse("7c1f2a8e-4d3b-4b6a-9e2f-5a8c3d1e0b47");

        internal Reporter Report;
        internal EmulationConfig Config;
        internal EmulationSync Sync;
        internal LibraryWatcher Watcher;
        internal LibraryMaintenance Maintenance;
        internal ConsoleTabs Tabs;
        internal Apps AppManager;
        internal LocalGames Local;
        private int enriching; private volatile bool enrichAgain;
        private readonly System.Threading.CancellationTokenSource stopCts = new System.Threading.CancellationTokenSource();   // R7: cancelled when Playnite exits
        private System.Threading.Timer newGamesTimer, dailyTimer;
        internal RomCompressor Compressor;
        internal LibraryAudit Audit;
        private Gamepad pad;
        private QuickMenu menu;
        private SleepGuard sleepGuard;
        private int runningGames;
        private int batteryTick, lastBattery = -1;   // 4.0 S5: low-battery toast
        private Game runningGame;
        private int runningPid;
        private AchievementWatcher achWatcher;
        private object mainVm; private IntPtr mainHwnd;
        private DateTime lastRun = DateTime.MinValue;
        internal Action Pipeline = () => { };

        public ConsoleHubPlugin(IPlayniteAPI api) : base(api)
        {
            Properties = new GenericPluginProperties { HasSettings = false };
            Report = new Reporter(GetPluginUserDataPath());
            LogoControl.CacheDir = Path.Combine(GetPluginUserDataPath(), "logos");
            ShelfControl.Api = api;
            ExtrasControl.Api = api;
            HubSettings.Dir = GetPluginUserDataPath();
            LumenPaths.PluginDir = PluginDir;
            try { LumenPaths.Init(Report); } catch (Exception e) { Log.Warn(e, "Lumen folder"); }   // P1: before anything reads a Lumen path
            L.Dir = PluginDir;   // 4.0 S5c: strings.de.json
            HubSound.AssetDir = Path.Combine(PluginDir, "assets");
            Worlds.Api = Library.Api = GameMedia.Api = AchievementCenter.Api = Effects.Api = Profiles.Api = ModProfiles.Api = HubPanels.Api = Accent.Api = api;
            HubPanels.Rep = Report;
            MusicPlayer.Disabled = !HubSettings.Current.Music;
            api.UriHandler.RegisterSource("consolehub", OnUri);
            AddCustomElementSupport(new AddCustomElementSupportArgs { SourceName = "ConsoleHub", ElementList = new List<string> { "Logo", "Shelf", "Backdrop", "Extras", "UpdateBadge", "TopBar", "PadStatus", "BigArtButton", "RetroInfo", "Eyebrow", "FavButton", "MenuHeader" } }); MenuHeaderHook.Install();   // 4.0 board parity: game-menu header
        }

        internal string PluginDir => Path.GetDirectoryName(GetType().Assembly.Location);

        public override System.Windows.Controls.Control GetGameViewControl(GetGameViewControlArgs args)
        {
            switch (args.Name)
            {
                case "Logo": return new LogoControl();
                case "Shelf": return new ShelfControl();
                case "Backdrop": return new BackdropControl();
                case "Extras": return new ExtrasControl();
                case "UpdateBadge": return new UpdateBadgeControl();
                case "TopBar": return new TopBarControl();
                case "PadStatus": return new PadStatusControl();
                case "BigArtButton": return new BigArtButtonControl();
                case "RetroInfo": return new RetroInfoControl();
                case "Eyebrow": return new EyebrowControl();
                case "FavButton": return new FavButtonControl();
                case "MenuHeader": return new MenuHeaderControl();
                default: return null;
            }
        }

        /// <summary>Register Mona Sans (lives in the theme folder) for the Lumen theme - without installing it in Windows.</summary>
        private void ApplyFonts()
        {
            if (PlayniteApi.ApplicationInfo.Mode != ApplicationMode.Fullscreen) return;
            if (Application.Current.TryFindResource("HeroScrimLeft") == null) return; // only with Lumen
            // P3: the fonts ship with the plugin (assetsonts) – Playnite's Toolbox leaves a theme's Fonts folder out of the .pthm,
            // and a theme installed from a .pthm lives in a folder named after its id. The dev theme folder stays as fallback.
            var dir = Path.Combine(PluginDir, "assets", "fonts");
            if (!File.Exists(Path.Combine(dir, "MonaSans-Regular.ttf"))) dir = Path.Combine(PlayniteApi.Paths.ConfigurationPath, "Themes", "Fullscreen", "Lumen", "Fonts");
            if (!File.Exists(Path.Combine(dir, "MonaSans-Regular.ttf"))) { Report.Line("Mona Sans not found – theme fonts stay"); return; }
            var baseUri = new Uri(dir + Path.DirectorySeparatorChar);
            System.Windows.Media.FontFamily F(string fam) => new System.Windows.Media.FontFamily(baseUri, "./#" + fam + ", Segoe UI");
            var res = Application.Current.Resources;
            res["FontUi"] = F("Mona Sans");
            res["FontTitilliumWeb"] = F("Mona Sans");
            res["FontTitilliumWebLight"] = F("Mona Sans");
            res["FontTitilliumWebBold"] = F("Mona Sans SemiExpanded");
            res["FontDisplay"] = F("Mona Sans SemiExpanded");
            res["FontWide"] = F("Mona Sans Expanded");
            Textures.Font = F("Mona Sans");
            LogoControl.TitleFont = F("Mona Sans SemiExpanded");
            Report.Line("Mona Sans font active (" + dir + ")");
        }

        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            Try("Crash guard", () => CrashGuard.Recover(Report));
            // 3.3: Playnite's "Guide button brings Playnite to the front" steals the game's focus and shows the game status screen; Lumen uses the Xbox button itself (quick menu)
            Try("Guide button", () => { if (PlayniteApi.ApplicationSettings.Fullscreen.GuideButtonFocus) Report.Line("WARNING: fullscreenConfig.json -> GuideButtonFocus is on; the Xbox button brings Playnite to the front (set it to false, quit Playnite)."); });
            Try("Button swap", () => { if (HubSettings.Current.SwapAB || HubSettings.Current.PadGlyphs == "playstation") ButtonSwap.Apply(PlayniteApi, Report); });   // 1.3-2 (off = Playnite's own setting is left alone)
            Try("Fonts", ApplyFonts);
            Try("Press animations", PressFx.Install);
            Try("Safe start", () => { if (SafeMode.Held()) SafeMode.Enter(Report, "View + Menu held at start"); });   // 1.5-9: before the models are read
            Try("3D models", ExternalModel.Preload);
            // P2 (owner 2026-11-29): on a fresh install the work that depends on the setup answers (Lumen folder, emulators,
            // apps, recomp launchers, keys) waits until the setup ends and then runs in this session - no restart needed.
            var fresh = !HubSettings.Current.SetupDone;
            var afterSetup = new List<Action>();
            Action emulation = () =>
            {
                var cfgPath = LumenPaths.ConfigFile("emulation.json");
                Config = Serialization.FromJson<EmulationConfig>(LumenPaths.ReadConfig("emulation.json"));
                Sync = new EmulationSync(PlayniteApi, Config, Report);
                var changed = Sync.Run(cfgPath, GetPluginUserDataPath());
                Maintenance = new LibraryMaintenance(PlayniteApi, Config, Report);
                Watcher = new LibraryWatcher(PlayniteApi, Config, Maintenance, Report, () => runningGames > 0);
                Watcher.Start();
                EmuInstaller.Installed -= OnEmulatorInstalled; EmuInstaller.Installed += OnEmulatorInstalled;   // P2b: new emulator → its games appear
                // space-saving formats (CHD, RVZ, CSO, WUA, ZIP) - rules in formats.json
                var fmtPath = LumenPaths.ConfigFile("formats.json");
                if (File.Exists(fmtPath))
                {
                    var fmt = Serialization.FromJson<FormatsConfig>(LumenPaths.ReadConfig("formats.json"));
                    Compressor = new RomCompressor(PlayniteApi, Report, fmt, Config.RomRoot, () => runningGames > 0);
                    Watcher.Activity += Compressor.Poke;
                    Compressor.Busy = b => Watcher.Paused = b; // while folders are being packed: no "missing" marking, no re-import
                    Compressor.Moved += () => System.Threading.Tasks.Task.Run(() => { try { Maintenance.Run(); } catch (Exception e) { Report.Line("ERROR maintenance after move: " + e.Message); } });
                    Compressor.Start();
                }
                Watcher.StartupSafetyNet();
                System.Threading.Tasks.Task.Run(() => Watcher.SweepMissing());
                if (changed) Watcher.QueueFullScan("Emulation configuration changed");
            };
            if (fresh) afterSetup.Add(() => Try("Emulation", emulation)); else Try("Emulation", emulation);
            Try("Apps", () => { AppManager = new Apps(PlayniteApi, Report, GetPluginUserDataPath()); if (fresh) afterSetup.Add(() => Try("Apps", AppManager.EnsureEntries)); else AppManager.EnsureEntries(); });
            Try("PC games", () =>
            {
                var lcPath = LumenPaths.ConfigFile("localgames.json");
                var lc = File.Exists(lcPath) ? Serialization.FromJson<LocalGamesConfig>(LumenPaths.ReadConfig("localgames.json")) : new LocalGamesConfig();
                LocalGamesConfig.Current = lc;
                Local = new LocalGames(PlayniteApi, Report, Maintenance, lc);
                if (File.Exists(Path.Combine(GetPluginUserDataPath(), "localgames-aktiv.txt"))) Local.Start();
                else System.Threading.Tasks.Task.Run(() => Local.Run(true));
            });
            Try("Tabs", () =>
            {
                Tabs = new ConsoleTabs(PlayniteApi, Report);
                Tabs.Sync();
                // 2.0: restore last selected console + list
                var applyTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
                applyTimer.Tick += (s, e) => { applyTimer.Stop(); Try("Selection", Library.Apply); };
                applyTimer.Start();
                string lastConsole = null;
                Library.Changed += () => { var c = Library.CurrentConsole; if (lastConsole != null && c != lastConsole) HubSound.ConsoleSwitched(c); lastConsole = c; };
                // new/removed games (e.g. first ROM of a console) -> update the tabs in one go (writes only on changes)
                var tabTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
                tabTimer.Tick += (s, e) => { tabTimer.Stop(); Try("Tabs (refresh)", () => Tabs.Sync()); };
                Action poke = () => Application.Current.Dispatcher.BeginInvoke(new Action(() => { tabTimer.Stop(); tabTimer.Start(); }));
                PlayniteApi.Database.Games.ItemCollectionChanged += (s, e) => poke();
                PlayniteApi.Database.Games.ItemUpdated += (s, e) => { if (e.UpdatedItems.Any(u => u.OldData.IsInstalled != u.NewData.IsInstalled)) poke(); };
            });
            Try("Data check", () =>
            {
                Audit = new LibraryAudit(PlayniteApi, Report);
                // after startup, calmly: correct platforms/sources, add missing metadata (idempotent)
                var steamData = new SteamEnricher(PlayniteApi, Report, GetPluginUserDataPath());
                var tc = new TrailerCompressor(PlayniteApi, Report, GetPluginUserDataPath());
                var covers = new CoverFinder(PlayniteApi, Report);
                var updates = new UpdateScanner(PlayniteApi, Report, GetPluginUserDataPath());
                var more = new MoreData(PlayniteApi, Report, GetPluginUserDataPath());
                var localAch = new LocalAchievements(PlayniteApi, Report, GetPluginUserDataPath());
                var slides = new TrailerSlideshow(PlayniteApi, Report, covers, GetPluginUserDataPath());
                var sgdb = new SteamGridDb(PlayniteApi, Report, GetPluginUserDataPath());
                var manuals = new Manuals(PlayniteApi, Report, GetPluginUserDataPath());
                var dupes = new Duplicates(PlayniteApi, Report);
                var recomps = new Recompilations(PlayniteApi, Report, LumenPaths.ConfigFile("recomps.json"));
                RecompInfo.Init(GetPluginUserDataPath());
                if (!fresh) Try("Recompilations", recomps.Sync);   // fresh install: runs with the pipeline after the setup
                new SaveBackup(PlayniteApi, Report);
                achWatcher = new AchievementWatcher(localAch, more);
                steamData.VideoIdLookup = more.IgdbVideoId;   // 1.3 (L-6)
                Stats.Init(PlayniteApi, Report);
                var none = stopCts.Token;   // R7: long steps stop when Playnite exits
                // full enrichment one after another (never twice at once): data check/IGDB -> libretro covers ->
                // Steam data/cover/logo/trailer + YouTube trailer -> shrink trailers -> achievements/play time -> update scanner
                Action pipeline = null;
                pipeline = () =>
                {
                    if (stopCts.IsCancellationRequested) return;
                    if (System.Threading.Interlocked.Exchange(ref enriching, 1) == 1) { enrichAgain = true; return; }
                    try
                    {
                        do
                        {
                            enrichAgain = false;
                            // quick checks first (run during the boot screen) ...
                            Step(L.T("Looking for recompilations"), "Recompilations", recomps.Sync);
                            Step(L.T("Looking for recompilations"), "Recompilation updates (cached)", () => RecompInfo.Releases(PlayniteApi, Report, recomps.Read(), false));   // 1.5-4: badges from the last check, before the lists
                            Step(L.T("Checking library"), "Duplicates", () => dupes.Run());
                            Step(L.T("Checking library"), "Lists", Library.RefreshTags);
                            Step(L.T("New games: adding data"), "Data check (run)", () => Audit.Run(false));
                            BootReady = true;   // N6: everything below runs behind the main menu (was ~20 s of boot screen)
                            Step(L.T("Reading achievements"), "Local achievements", () => localAch.Run());
                            Step(L.T("Reading achievements"), "Preload achievements", AchievementCenter.Warm);   // 4.0 (P01)
                            Step(L.T("Looking for recompilations"), "Recompilation info", () => RecompInfo.Refresh(PlayniteApi, Report, GetPluginUserDataPath(), recomps.Read()));   // 1.3 (L-9)
                            Step(L.T("Checking for updates"), "Lumen update", () => LumenUpdate.Check(Report, GetPluginUserDataPath()));   // 1.5-7
                            Step(L.T("Looking for covers"), "Cover (libretro)", () => covers.Run());   // N6: network lookups, no longer hold the boot screen
                            Step(L.T("Logos and backgrounds"), "SteamGridDB", () => sgdb.Run(none));
                            // ... then the long ones in the background
                            Step(L.T("Steam data"), "Steam data (run)", () => steamData.Run(none));
                            // 1.3: achievements before the trailer work (the YouTube pass takes hours on a big library and starved them)
                            Step(L.T("Achievements and time to beat"), "Achievements/time to beat", () => more.Run(none));
                            // 1.3 (L-2): fast gap-closer first (image clip for every game without one), then YouTube on a time budget
                            Step(L.T("Trailers"), "Image trailers", () => slides.Run(none));
                            Step(L.T("Trailers"), "YouTube trailers", () => steamData.YouTubeTrailers(none));
                            Step(L.T("Trailers"), "Trailers (run)", () => tc.Run(none));
                            Step(L.T("Checking for updates"), "Update scanner", () => updates.Run(none));
                            Step(L.T("Manuals"), L.T("Manuals"), () => manuals.Run(none));
                            Step(L.T("Checking library"), "Lists", Library.RefreshTags);
                            Phase = null;
                            lastRun = DateTime.Now;
                            Try("Status counts", HubStatus.Compute);   // 1.3 (L-1): fresh numbers for the Status page
                            // 1.3 (L-2): YouTube stopped at its budget -> catch-up run in 30 min (the other steps are cached and fast by now)
                            if (SteamEnricher.YouTubeMoreLeft || TrailerSlideshow.MoreLeft) newGamesTimer?.Change(TimeSpan.FromMinutes(30), System.Threading.Timeout.InfiniteTimeSpan);
                        } while (enrichAgain && !stopCts.IsCancellationRequested);
                        // open duplicate questions, as soon as the hub is in front and no game is running
                        if (dupes.PendingCount > 0)
                            Application.Current?.Dispatcher?.BeginInvoke(new Action(() => { if (runningGames == 0 && !HubOverlay.IsOpen && HubForeground()) dupes.AskNext(); }));
                    }
                    catch (Exception ex) { Log.Error(ex, "Pipeline");   } // R7: timer/continuation callbacks must never throw (would end the process)
                    finally { System.Threading.Interlocked.Exchange(ref enriching, 0); BootReady = true; Phase = null; }
                    if (enrichAgain && !stopCts.IsCancellationRequested) pipeline();   // R7: request that arrived while the flag was being released
                };
                Pipeline = () => System.Threading.Tasks.Task.Run(pipeline);
                HubPanels.RunPipeline = Pipeline;
                HubPanels.LastRun = () => lastRun == DateTime.MinValue ? L.T("not yet") : lastRun.ToString("d MMM", L.Culture) + " " + Tokens.Clock(lastRun);
                // immediately at startup (the boot screen waits for the quick checks)
                if (fresh) afterSetup.Add(() => System.Threading.Tasks.Task.Run(pipeline));   // fresh install: the boot screen after the setup waits for it (BootReady)
                else System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(1)).ContinueWith(_ => pipeline());
                System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(20)).ContinueWith(_ => Try("Lists (startup)", Library.RefreshTags));
                // new games: 2 minutes after the last addition, complete everything automatically (covers, data, trailers, ...)
                newGamesTimer = new System.Threading.Timer(_ => pipeline(), null, System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
                PlayniteApi.Database.Games.ItemCollectionChanged += (s, e) =>
                {
                    if (e.AddedItems != null && e.AddedItems.Count > 0) newGamesTimer.Change(TimeSpan.FromMinutes(2), System.Threading.Timeout.InfiniteTimeSpan);
                };
                // once a day again (updates, achievements)
                dailyTimer = new System.Threading.Timer(_ => pipeline(), null, TimeSpan.FromHours(24), TimeSpan.FromHours(24));
            });
            if (fresh) Setup.AfterFirstSetup = () => { Report.Line("First setup done: running the startup work now"); foreach (var a in afterSetup) a(); };
            Try("Standby guard", () => sleepGuard = new SleepGuard());
            Try("Quick menu", () =>
            {
                menu = new QuickMenu(this);
                menu.Closed += () => { if (pad != null) pad.MenuActive = HubOverlay.IsOpen; UpdatePause(); if (!HubOverlay.IsOpen) HeldGuard.Arm("quick menu closed"); };
                pad = new Gamepad { ModeForProcess = pid => AppManager?.ModeFor(pid) ?? PadMode.None, HubForeground = HubForeground };
                pad.ComboPressed += () => Application.Current.Dispatcher.BeginInvoke(new Action(ToggleMenu));
                pad.MenuButton += b => Application.Current.Dispatcher.BeginInvoke(new Action(() => { if (menu.IsOpen) menu.PadInput(b); else if (HubOverlay.IsOpen) HubOverlay.PadInput(b); }));
                HubOverlay.LastPadActivity = () => pad?.LastInput ?? DateTime.MinValue;
                ShelfControl.PauseSway = () => menu?.IsOpen == true || HubOverlay.IsOpen;   // 4.0 S5d
                CursorHider.Start(() => pad?.LastInput ?? DateTime.MinValue);   // 4.0 S5: no cursor while the controller is used
                HubOverlay.CapturePad = on =>
                {
                    if (on && menu.IsOpen) menu.Close(false);
                    if (pad != null) pad.MenuActive = on || menu.IsOpen;
                    UpdatePause();
                };
                HubOverlay.GameRunning = () => runningGames > 0;
                HubOverlay.GameWindow = () => runningGames > 0 ? Native.GameWindow(runningPid) : IntPtr.Zero;   // 1.2.1
                KeyboardNav.Blocked = () => runningGames > 0 || menu.IsOpen;   // 4.0 S3R/R1
                KeyboardNav.Start();
                HeldGuard.Start();   // 1.3-10
                HubOverlay.AfterFocusRestored = () => { if (runningGames == 0) ShelfControl.Current?.FocusSoon(); };
                // watchdog: release a stuck input redirect or a stuck hub window (cause of "nothing reacts")
                var guard = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                guard.Tick += (s, e) =>
                {
                    HubOverlay.Watchdog();
                    if (pad != null && pad.MenuActive && !HubOverlay.IsOpen && !menu.IsOpen) { pad.MenuActive = false; Report.Line("Watchdog: controller redirect released"); }
                    else if (pad != null && !pad.MenuActive && (HubOverlay.IsOpen || menu.IsOpen)) { pad.MenuActive = true; Report.Line("Watchdog: controller redirect set"); }
                    if (GamePause.Active && !menu.IsOpen && !HubOverlay.IsOpen) GamePause.Resume();
                    // 4.0 S5: controller battery low -> one toast per drop (checked every 60 s; wired/unknown = -1 is ignored)
                    if (++batteryTick % 30 == 1)
                    {
                        try
                        {
                            var level = Gamepad.Battery(out _) ?? -1;
                            if (level >= 0 && level <= 1 && (lastBattery < 0 || lastBattery > 1))
                                Toast.Info(level == 0 ? L.T("Controller battery empty") : L.T("Controller battery low"), L.T("Please charge soon"), "");
                            if (level >= 0) lastBattery = level;
                        }
                        catch (Exception ex) { Log.Warn(ex, "Akku"); }
                    }
                };
                guard.Start();
                // 3.2: diagnostic channel (only with the Debug setting)
                Diagnostics.Api = PlayniteApi; Diagnostics.Hub = OpenHub;
                Diagnostics.Extra = () => new Dictionary<string, object>
                {
                    { "version", HubPanels.Version }, { "mode", PlayniteApi.ApplicationInfo.Mode.ToString() }, { "padMenuActive", pad?.MenuActive ?? false }, { "padConnected", pad?.Connected ?? false },
                    { "quickMenuOpen", menu?.IsOpen ?? false }, { "gameRunning", runningGames > 0 }, { "gamePid", runningPid }, { "gameName", runningGame?.Name }, { "blockedStarts", Diagnostics.BlockedStarts }, { "world", Worlds.Current.Key }, { "console", Library.CurrentConsole },
                    { "list", Library.CurrentMode?.Key }, { "inMenu", Worlds.InMenu }, { "gamePaused", GamePause.Active }, { "extrasOpen", ExtrasControl.OpenPanelKey }, { "padSinceInputMs", pad == null ? -1 : (int)(DateTime.Now - pad.LastInput).TotalMilliseconds }, { "cursorHidden", CursorHider.Hidden }, { "saverActive", Screensaver.Active }
                };
                Diagnostics.Start(GetPluginUserDataPath());
                HubOverlay.Sound = () => HubSound.Play("tick", 0.22);
                L.ApplyTheme();   // 4.0 S5c: German theme texts when selected
                Tokens.ApplyThemeText();   // 1.3-1
                Tokens.ApplyThemeContrast(); Tokens.ApplyThemeAccent(); HubOverlay.RefreshPalette();   // 1.3-3, 1.4-5
                pad.HubButton += b => Application.Current.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (HubOverlay.IsOpen || menu.IsOpen) return;
                    if (MenuHeaderHook.MenuOpen) return;   // 4.0: Playnite's game menu is in front - its own Ⓑ closes it
                    if (b == PadButton.B && (DateTime.Now - ShelfControl.UiClosedAt).TotalMilliseconds < 800) return;   // Playnite already used this Ⓑ to close the details
                    HubOverlay.LastPadInput = DateTime.Now;   // Playnite sends the same button as a key press afterwards (ignore the echo)
                    if (b == PadButton.LB) Library.CycleList(-1);
                    else if (b == PadButton.RB) Library.CycleList(1);
                    else if (b == PadButton.B) { HubSound.Play("back", 0.3); Worlds.Back(); }
                }));
                pad.DetailsForeground = () => HubForeground(true);
                pad.DetailsButton += b => Application.Current.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (HubOverlay.IsOpen || menu.IsOpen) return;
                    if (b == PadButton.A && !FavButtonControl.ActivateFocused()) ExtrasControl.ActivateFocused();   // 4.0: heart button first
                    // Ⓑ with an open field: Playnite closes the details with the same button anyway (cannot be intercepted) -> field closes too; field closed = chip again with Ⓐ
                }));
                pad.GuidePressed += () => Application.Current.Dispatcher.BeginInvoke(new Action(() => ToggleMenu()));   // 3.2: Xbox button = quick menu, also in the main menu (does not close it)
                pad.GuideHeld += () => Application.Current.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (menu.IsOpen) menu.Close(false);
                    HubOverlay.Ask(L.T("Sleep mode"), L.T("Put the PC into sleep mode? A running game will continue after waking up."), L.T("Sleep now"), () => Sleep(), L.T("Cancel"));
                }));
            });
            // 3.2 (R1): boot screen only AFTER the controller setup, otherwise the first surface does not belong to the hub
            if (PlayniteApi.ApplicationInfo.Mode == ApplicationMode.Fullscreen)
            {
                // 3.0: boot screen -> main menu (3D stage)
                // P2: a fresh install gets the first-boot setup instead of the main menu (once)
                Action boot = () =>
                {
                    Try("FPS overlay", FpsOverlay.Apply);
                    SafeMode.BeginBoot();   // 1.5-9: View + Menu during the boot screen = safe start (not the quick menu)
                    if (HubSettings.Current.BootAnimation) Try("Start animation", () => BootIntro.Play(() => Phase, () => BootReady, () => { SafeMode.BootDone(); Worlds.ShowStart(); }));
                    else { var mt = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) }; mt.Tick += (s, e) => { mt.Stop(); SafeMode.BootDone(); Worlds.ShowStart(); }; mt.Start(); }
                };
                // P2 (owner 2026-11-29): a fresh install starts with the setup, BEFORE Lumen's boot screen; the boot screen then
                // runs the held-back startup work with the answers (BootReady waits for it) and hands over to the main menu.
                if (!HubSettings.Current.SetupDone) Try("Setup", () => Setup.Open(boot)); else boot();
                Try(L.T("Screensaver"), () => Screensaver.Start(PlayniteApi, () => runningGames == 0 && !Worlds.InMenu && !Setup.IsOpen && HubForeground(), () => pad?.LastInput ?? DateTime.Now));
                if (HubSettings.Current.SeenVersion != HubPanels.Version)
                {
                    var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(9) };
                    t.Tick += (s, e) => { t.Stop(); if (HubOverlay.IsOpen || !HubForeground()) { t.Start(); return; } HubSettings.Current.SeenVersion = HubPanels.Version; HubSettings.Save(); HubPanels.WhatsNew(); };
                    t.Start();
                }
            }
        }

        /// <summary>Current step of the background checks (boot screen, state).</summary>
        internal static volatile string Phase;
        internal static volatile bool BootReady;

        private void Step(string phase, string what, Action a)
        {
            if (stopCts.IsCancellationRequested) return;
            Phase = phase + " …";
            var sw = System.Diagnostics.Stopwatch.StartNew(); Try(what, a); HubStatus.Invalidate();
            if (sw.ElapsedMilliseconds > 500 || !BootReady) Report.Line($"Step {what}: {sw.ElapsedMilliseconds} ms");   // N6: startup timeline
        }

        private void Try(string what, Action a)
        {
            try { a(); }
            catch (Exception e) { Log.Error(e, "Console Hub: " + what); Report.Line($"ERROR during startup ({what}): {e}"); }
        }

        private void ToggleMenu()
        {
            try
            {
                // N11: ignore a second toggle within 400 ms (Guide/combo pressed again during the open/close fade flickered the menu)
                if (SafeMode.Booting) { SafeMode.Enter(Report, "View + Menu held on the boot screen"); return; }   // 1.5-9
                if ((DateTime.Now - lastToggle).TotalMilliseconds < 400) return;
                lastToggle = DateTime.Now;
                if (menu.IsOpen) { menu.Close(true); return; }
                // remember the game that is in front right now (paused while the menu is open)
                // 3.2: pause only the game started by Playnite, never "whatever is in front" (Explorer, Task Manager ...)
                pausePid = runningGames > 0 ? runningPid : 0;
                pad.MenuActive = true;
                menu.Open();
                UpdatePause();
            }
            catch (Exception e)
            {
                if (pad != null) pad.MenuActive = false;
                Report.Line("ERROR quick menu: " + e);
            }
        }

        // ---------------- Games/apps ----------------
        public override IEnumerable<PlayController> GetPlayActions(GetPlayActionsArgs args)
        {
            var def = Apps.ForGame(args.Game);
            if (def != null && AppManager != null) yield return new AppPlayController(args.Game, AppManager, def);
        }

        public override void OnGameStarting(OnGameStartingEventArgs args)
        {
            try
            {
                // 3.2 test mode (Debug): never start a game - the test only counts how often Playnite tried
                if (Diagnostics.Enabled) { Diagnostics.BlockedStarts++; args.CancelStartup = true; Report.Line("Test mode: game launch blocked: " + args.Game?.Name); return; }
                if (Duplicates.Current != null && Duplicates.Current.OnStarting(args.Game)) { args.CancelStartup = true; return; }
                Application.Current?.Dispatcher.BeginInvoke(new Action(() => ShelfControl.Current?.PulseSelected()));
                HubSound.Play("launch", 0.45);   // 4.0 S5g
                var sg = args.Game; Action splash = () => { LaunchSplash.Rep = Report; LaunchSplash.Show(PlayniteApi, sg); };   // 1.4-9: before the game counts as running
                var disp = Application.Current?.Dispatcher; if (disp != null) { if (disp.CheckAccess()) splash(); else disp.Invoke(splash); }
                GameSettings.Apply(args.Game);
                LaunchOptions.Apply(args.Game, Report);   // 1.4-11
            }
            catch (Exception e) { Report.Line("Game launch preparation: " + e.Message); }
        }

        public override void OnGameStartupCancelled(OnGameStartupCancelledEventArgs args) { GameSettings.Revert(); LaunchOptions.Undo(Report); Application.Current?.Dispatcher.BeginInvoke(new Action(() => LaunchSplash.Hide())); }

        public override void OnGameSelected(OnGameSelectedEventArgs args)
        {
            // 3.2: "accent colour from the cover" removed (user decision)
        }

        public override void OnGameStarted(OnGameStartedEventArgs args)
        {
            try { DoNotDisturb.On(args.StartedProcessId); DiscordPresence.Playing(args.Game); achWatcher?.Start(args.Game); Effects.GameStarted(args.Game); }
            catch (Exception e) { Report.Line("Game launch (2.0): " + e.Message); }
            runningGames++;
            runningGame = args.Game; runningPid = args.StartedProcessId;
            LaunchSplash.GamePid = args.StartedProcessId;   // 1.4-9
            LaunchOptions.Undo(Report);   // 1.4-11: the game has its arguments and variables now
            HealthCheck.WatchExit(args.StartedProcessId, args.Game);   // 1.4-10
            sleepGuard?.GameStarted();
            MusicPlayer.Current?.SetGameRunning(true);
            pad?.ResetMode();
            Native.ForgetGameWindow();   // 1.3-11: no window of an earlier game as fallback
            Report.Line($"Game started: {args.Game?.Name} (PID {args.StartedProcessId})");
        }

        public override void OnGameStopped(OnGameStoppedEventArgs args)
        {
            Application.Current?.Dispatcher.BeginInvoke(new Action(() => LaunchSplash.Hide(true)));   // 1.4-9
            runningGames = Math.Max(0, runningGames - 1);
            if (runningGame?.Id == args.Game?.Id) { runningGame = null; runningPid = 0; pausePid = 0; }
            sleepGuard?.GameStopped();
            if (runningGames == 0) MusicPlayer.Current?.SetGameRunning(false);
            Report.Line($"Game ended: {args.Game?.Name} after {args.ElapsedSeconds}s");
            HeldGuard.Arm("game ended");   // 1.3-10: the button that quit the game must not start it again
            // N11: the quick menu must not stay open (topmost, with "Quit game"/"Resume" rows) after the game has gone
            if (runningGames == 0) Application.Current?.Dispatcher?.BeginInvoke(new Action(() => { try { if (menu?.IsOpen == true) menu.Close(false); } catch { } }));
            // 3.2: each step on its own - an error must not prevent restoring display/power plan
            void Each(string what, Action a) { try { a(); } catch (Exception e) { Report.Line($"Game end ({what}): {e.Message}"); } }
            Each("Pause", GamePause.Resume);
            Each("Game settings", GameSettings.Revert);
            Each(L.T("Do not disturb"), DoNotDisturb.Off);
            Each("Discord", DiscordPresence.Clear);
            Each(L.T("Achievements"), () => achWatcher?.Stop());
            Each("Effects", Effects.GameStopped);
            Each("Stats", () => Stats.Add(args.Game, (long)args.ElapsedSeconds));
            // 4.0 S5h: short session summary (only for real sessions, not for a launcher that quit right away)
            Each("Session toast", () =>
            {
                var sec = (long)args.ElapsedSeconds;
                if (sec < 60 || args.Game == null) return;
                var dur = sec >= 3600 ? $"{sec / 3600} h {sec % 3600 / 60} min" : $"{sec / 60} min";
                var text = args.Game.Name + " · " + L.T("played ") + dur;
                var total = (long)args.Game.Playtime;   // 1.4-2: total play time (Playnite has added this session already)
                if (total > sec) text += " · " + L.T("total ") + (total >= 3600 ? $"{total / 3600} h" : $"{total / 60} min");
                Application.Current?.Dispatcher.BeginInvoke(new Action(() => Toast.Info(L.T("Session ended"), text, "\uE916")));
            });
            Each("Save", () => SaveBackup.Current?.AfterGame(args.Game));
            Each("Lists", () => System.Threading.Tasks.Task.Run(() => Library.RefreshTags()));
            Watcher?.FlushPending();
            BringPlayniteToFront();
        }

        public override void OnLibraryUpdated(OnLibraryUpdatedEventArgs args)
        {
            Watcher?.AfterLibraryUpdate();
            System.Threading.Tasks.Task.Run(() => Local?.Run());
            Tabs?.Sync();
        }

        private void OnEmulatorInstalled(string name) => Watcher?.QueueFullScan("Emulator installed: " + name);

        public override void OnApplicationStopped(OnApplicationStoppedEventArgs args)
        {
            try { GamePause.Resume(); } catch { }
            try { GameSettings.Revert(); } catch { }
            try { DoNotDisturb.Off(); } catch { }
            try { stopCts.Cancel(); newGamesTimer?.Dispose(); dailyTimer?.Dispose(); } catch { }   // R7: stop background enrichment on exit
            Watcher?.Dispose(); Local?.Dispose(); pad?.Dispose(); sleepGuard?.Dispose();
        }

        private void BringPlayniteToFront()
        {
            try
            {
                Application.Current.Dispatcher.BeginInvoke(new Action(() =>
                {
                    var w = HubOverlay.PlayniteWindow();
                    if (w == null) return;
                    var h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
                    Native.ForceForeground(h);
                }));
            }
            catch { }
        }

        // ---------------- IQuickMenuHost ----------------
        public string RunningGameName => runningGame == null ? null : (Apps.ForGame(runningGame) != null ? null : runningGame.Name);
        public bool AppSessionActive => AppManager?.Active ?? false;

        public void CloseRunningGame()
        {
            var pid = runningPid; var name = runningGame?.Name;
            if (pid <= 0) return;
            Report.Line("Quick menu: quit game -> " + name);
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    using (var p = Process.GetProcessById(pid))
                    {
                        p.CloseMainWindow();
                        if (!p.WaitForExit(4000)) Process.Start(new ProcessStartInfo("taskkill", $"/PID {pid} /T /F") { CreateNoWindow = true, UseShellExecute = false })?.Dispose();
                    }
                }
                catch (Exception ex) { Log.Warn(ex, "Quick menu: quit game"); }
            });
        }

        public void OpenApp(string id)
        {
            var g = PlayniteApi.Database.Games.FirstOrDefault(x => x.GameId == Apps.GameIdPrefix + id);
            if (g != null) PlayniteApi.StartGame(g.Id);
        }

        // Discord default shortcuts: Ctrl+Shift+M (mic), Ctrl+Shift+D (sound)
        public void DiscordToggleMute() => Native.Keys(Native.VK_CONTROL, Native.VK_SHIFT, (ushort)'M');
        public void DiscordToggleDeafen() => Native.Keys(Native.VK_CONTROL, Native.VK_SHIFT, (ushort)'D');

        public void BackToPlaynite()
        {
            if (AppManager != null && AppManager.Active) System.Threading.Tasks.Task.Run(() => AppManager.CloseBrowserSessions());
            BringPlayniteToFront();
        }

        public void SwitchToDesktopMode() => PlayniteApi.MainView.ToggleFullscreenView();

        private int pausePid;
        private DateTime lastToggle = DateTime.MinValue;
        private readonly object pauseGate = new object();
        private System.Threading.Tasks.Task pauseChain = System.Threading.Tasks.Task.FromResult(0);

        /// <summary>Freeze the game while the quick menu or a hub window is open above it; otherwise resume.</summary>
        private void UpdatePause()
        {
            try
            {
                var want = runningGames > 0 && HubSettings.Current.PauseOnMenu && (menu?.IsOpen == true || HubOverlay.IsOpen) && pausePid > 0;
                var pid = pausePid;
                // N11: suspend/resume off the UI thread (the WMI process-tree query took up to ~1 s and froze the menu's slide-in);
                // chained so pause and resume always run in the order they were asked for
                lock (pauseGate)
                    pauseChain = pauseChain.ContinueWith(_ =>
                    {
                        try
                        {
                            if (want && !GamePause.Active) GamePause.Pause(pid);
                            else if (!want && GamePause.Active) GamePause.Resume();
                        }
                        catch (Exception e) { Report.Line("Pause game: " + e.Message); }
                    });
            }
            catch (Exception e) { Report.Line("Pause game: " + e.Message); }
        }

        public bool RunningGameHasAchievements => runningGame != null && (MoreData.ReadAch(runningGame.Id)?.Items.Count ?? 0) > 0;
        public void BackupNow() { if (runningGame != null) { SaveBackup.Current?.AfterGame(runningGame); Toast.Info(L.T("Backing up save"), runningGame.Name, ""); } }

        public void OpenHub(string what)
        {
            switch (what)
            {
                case "gameach": if (runningGame != null) AchievementCenter.OpenGame(runningGame); break;
                case "ach": AchievementCenter.Open(); break;
                case "stats": Stats.Open(); break;
                case "profile": Profiles.Choose(); break;
                case "settings": HubPanels.Settings(); break;
                case "status": HubPanels.Status(); break;
                case "random": SelectRandomGame(); break;
                case "hotkeys": Hotkeys.Show(runningGame, null); break;   // 1.5-2
            }
        }

        /// <summary>4.0 S5: quick menu "Zufälliges Spiel" - selects (never starts) a random game of the shelf that is shown.</summary>
        internal void SelectRandomGame()
        {
            try
            {
                var list = PlayniteApi.MainView.FilteredGames?.Where(g => g != null).ToList();
                if (list == null || list.Count < 2) return;
                var cur = PlayniteApi.MainView.SelectedGames?.FirstOrDefault()?.Id;
                var pick = list.Where(g => g.Id != cur).ElementAt(new Random().Next(list.Count(g => g.Id != cur)));
                PlayniteApi.MainView.SelectGame(pick.Id);
                ShelfControl.Current?.FocusSoon();
                Report.Line("Random game: " + pick.Name);
            }
            catch (Exception e) { Log.Warn(e, "Random game"); }
        }

        public void Screenshot()
        {
            var name = runningGame?.Name ?? "Lumen";
            System.Threading.Tasks.Task.Delay(400).ContinueWith(_ =>
            {
                try
                {
                    var b = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                    var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), HubSettings.Current.LegacyFolderNames ? "Konsolen-Hub" : "Lumen", SaveBackup.Safe(name));   // P1: public build uses "Lumen"
                    Directory.CreateDirectory(dir);
                    var file = Path.Combine(dir, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + ".png");
                    using (var bmp = new System.Drawing.Bitmap(b.Width, b.Height))
                    {
                        using (var gr = System.Drawing.Graphics.FromImage(bmp)) gr.CopyFromScreen(b.Left, b.Top, 0, 0, b.Size);
                        bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                    }
                    Application.Current.Dispatcher.BeginInvoke(new Action(() => { HubSound.Play("switch", 0.4); Toast.Info(L.T("Screenshot saved"), file, "\uE722"); }));
                }
                catch (Exception e) { Report.Line("Screenshot: " + e.Message); }
            });
        }

        /// <summary>Hub (Playnite fullscreen) is in front and no details view is open.</summary>
        private bool HubForeground() => HubForeground(false);

        /// <param name="detailsOnly">true = the details view must be OPEN (instead of closed)</param>
        private bool HubForeground(bool detailsOnly)
        {
            try
            {
                if (PlayniteApi.ApplicationInfo.Mode != ApplicationMode.Fullscreen) return false;
                if (Native.ForegroundPid() != Native.OwnPid) return false;
                // Playnite's menus (main menu, game menu, search ...) are their own windows -> only when the main window is in front
                if (mainHwnd == IntPtr.Zero || mainVm == null)
                    Application.Current?.Dispatcher.Invoke(() => { var w = HubOverlay.PlayniteWindow(); if (w != null) { mainVm = w.DataContext; mainHwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle; } });
                if (Native.GetForegroundWindow() != mainHwnd) return false;
                if (detailsOnly)
                {
                    foreach (var prop in new[] { "FilterPanelVisible", "FilterAdditionalPanelVisible", "GameStatusVisible" })
                        if (mainVm?.GetType().GetProperty(prop)?.GetValue(mainVm) is bool f && f) return false;
                    return mainVm?.GetType().GetProperty("GameDetailsVisible")?.GetValue(mainVm) is bool d && d;
                }
                foreach (var prop in new[] { "GameDetailsVisible", "FilterPanelVisible", "FilterAdditionalPanelVisible", "GameStatusVisible" })
                    if (mainVm?.GetType().GetProperty(prop)?.GetValue(mainVm) is bool b && b) return false;
                return true;
            }
            catch { return false; }
        }
        public void Sleep() => Native.SetSuspendState(false, false, false);
        public void Restart() => Process.Start(new ProcessStartInfo("shutdown", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false });
        public void Shutdown() => Process.Start(new ProcessStartInfo("shutdown", "/s /t 0") { CreateNoWindow = true, UseShellExecute = false });

        // ---------------- URI commands (playnite://consolehub/...) ----------------
        private void OnUri(PlayniteUriEventArgs args)
        {
            var cmd = args.Arguments != null && args.Arguments.Length > 0 ? args.Arguments[0].ToLowerInvariant() : "";
            Report.Line("URI command: " + cmd);
            // 3.2: commands that change data or are meant only for testing run only in test mode (Debug) - never via a foreign playnite:// link
            if (!Diagnostics.Enabled && (cmd == "localscan" || cmd == "restorestats" || cmd == "remove" || cmd == "removedupe" || cmd == "auditapply" ||
                (cmd == "hub" && args.Arguments.Length > 1 && (args.Arguments[1].ToLowerInvariant() == "pncmd" || args.Arguments[1].ToLowerInvariant() == "pad"))))   // N12: pad could answer an open dialog
            { Report.Line("URI command only allowed in test mode: " + cmd); return; }
            switch (cmd)
            {
                case "probe": Diagnostics.FromUri(args.Arguments.Length > 1 ? args.Arguments[1] : "state", args.Arguments.Length > 2 ? Uri.UnescapeDataString(args.Arguments[2]) : ""); break;
                case "scan": Watcher?.QueueFullScan("URI"); break;
                case "report": Report.Snapshot(PlayniteApi, Config); break;
                case "sweep": Watcher?.SweepMissing(); break;
                case "focus": Application.Current.Dispatcher.BeginInvoke(new Action(() => Report.Line(ShelfControl.Current?.Diagnose() ?? "Shelf not active"))); break;
                case "localscan": System.Threading.Tasks.Task.Run(() => Local?.Run(false, true)); break;
                case "localdryrun": System.Threading.Tasks.Task.Run(() => Local?.Run(true)); break;
                case "menu": Application.Current.Dispatcher.BeginInvoke(new Action(() => { if (pad == null || menu == null) Report.Line("Quick menu not initialized"); else ToggleMenu(); })); break;
                case "app": if (args.Arguments.Length > 1) OpenApp(args.Arguments[1]); break;
                case "restorestats":
                    try
                    {
                        var file = Path.Combine(GetPluginUserDataPath(), "restore-stats.json");
                        var items = Serialization.FromJsonFile<List<StatRestore>>(file);
                        foreach (var it in items)
                        {
                            var g = PlayniteApi.Database.Games[it.Id];
                            if (g == null) continue;
                            g.Playtime = it.Playtime; g.PlayCount = it.PlayCount; g.LastActivity = it.LastActivity;
                            PlayniteApi.Database.Games.Update(g);
                            Report.Line($"Stats reset: {g.Name} -> {it.Playtime}s, last {it.LastActivity}");
                        }
                        File.Delete(file);
                    }
                    catch (Exception e) { Report.Line("restorestats failed: " + e.Message); }
                    break;
                case "remove":
                    if (args.Arguments.Length > 1 && Guid.TryParse(args.Arguments[1], out var gid))
                    {
                        var g = PlayniteApi.Database.Games[gid];
                        if (g != null && !g.IsInstalled) { PlayniteApi.Database.Games.Remove(gid); Report.Line("Removed: " + g.Name); }
                        else Report.Line("Not removed (installed or unknown): " + gid);
                    }
                    break;
                case "audit": System.Threading.Tasks.Task.Run(() => Audit?.Run(true)); break;
                case "hub": if (args.Arguments.Length > 1) Application.Current.Dispatcher.BeginInvoke(new Action(() =>
                    {
                      try   // N12: an exception in a dispatcher callback would end Playnite
                      {
                        switch (args.Arguments[1])
                        {
                            case "console": Library.PickConsole(); break;
                            case "list": Library.PickList(); break;
                            case "bigart": BigArt.Open(PlayniteApi); break;
                            case "saver": Screensaver.Show(); break;
                            case "hotkeys": Hotkeys.Show(runningGame, null); break;   // 1.5-2 test: legend sheet (running game or Settings view)
                            case "boot": BootIntro.Play(() => Phase ?? "Test", () => true, null); break;
                            case "main": Worlds.ShowMainMenu(); break;
                            case "setup": Setup.Open(); break;   // P2: dev/test
                            case "consoles": Worlds.ShowConsoles(); break;
                            case "back": Worlds.Back(); break;
                            case "world": if (args.Arguments.Length > 2) Worlds.Enter(args.Arguments[2], args.Arguments.Length > 3 ? Uri.UnescapeDataString(args.Arguments[3]) : null); break;
                            case "next": Library.CycleList(1); break;
                            case "pncmd":
                                {
                                    // Test: run a Playnite command of the fullscreen view (e.g. OpenMainMenuCommand)
                                    var vm = HubOverlay.PlayniteWindow()?.DataContext;
                                    var pc = vm?.GetType().GetProperty(args.Arguments.Length > 2 ? args.Arguments[2] : "")?.GetValue(vm) as System.Windows.Input.ICommand;
                                    if (pc != null && pc.CanExecute(null)) pc.Execute(null);
                                    break;
                                }
                            case "new": HubPanels.WhatsNew(); break;
                            case "scale":   // 4.0 (S3.3) test: force the overlay scale factor (0 = automatic)
                                HubOverlay.ScaleOverride = args.Arguments.Length > 2 && double.TryParse(args.Arguments[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sc) ? sc : 0;
                                Report.Line("Overlay scaling (test): " + (HubOverlay.ScaleOverride > 0 ? HubOverlay.ScaleOverride.ToString(System.Globalization.CultureInfo.InvariantCulture) : "automatic"));
                                break;
                            case "close": HubOverlay.Close(); break;
                            case "dupes": Duplicates.Current?.AskNext(); break;
                            case "launchopts":   // 1.4-11 test: set launch options of the selected game (same path as the editor), log the play action
                                {
                                    var lg = PlayniteApi.MainView.SelectedGames?.FirstOrDefault(); if (lg == null) break;
                                    Func<string> act = () => { var a = PlayniteApi.Database.Games[lg.Id]?.GameActions?.FirstOrDefault(x => x.IsPlayAction); return a == null ? "(none)" : $"{a.Type} args='{a.Arguments}' additional='{a.AdditionalArguments}' override={a.OverrideDefaultArgs}"; };
                                    var before = act();
                                    var err = LaunchOptions.Set(PlayniteApi, lg, args.Arguments.Length > 2 ? Uri.UnescapeDataString(args.Arguments[2]) : "", Report);
                                    Report.Line($"Launch options test {lg.Name}: {err ?? "ok"} | before {before} | after {act()}");
                                    break;
                                }
                            case "splash":   // 1.4-9 test: launch screen for the selected game without starting it (hides after 25 s)
                                { var sg = PlayniteApi.MainView.SelectedGames?.FirstOrDefault(); if (sg != null) { LaunchSplash.Rep = Report; LaunchSplash.Show(PlayniteApi, sg); } else LaunchSplash.Hide(); break; }
                            case "toast": Toast.Info("Test", L.T("Notification works")); break;
                            case "statsyear": Stats.Open(3); break;
                            case "pad":
                                foreach (var ch in args.Arguments.Length > 2 ? args.Arguments[2] : "")
                                {
                                    var map = new Dictionary<char, PadButton> { { 'U', PadButton.Up }, { 'D', PadButton.Down }, { 'L', PadButton.Left }, { 'R', PadButton.Right }, { 'A', PadButton.A }, { 'B', PadButton.B }, { 'X', PadButton.X }, { 'Y', PadButton.Y }, { 'l', PadButton.LB }, { 'r', PadButton.RB } };
                                    if (map.TryGetValue(ch, out var pb)) HubOverlay.Pad(pb);
                                }
                                break;
                            case "effects": { var g = PlayniteApi.MainView.SelectedGames?.FirstOrDefault(); if (g != null) Effects.Choose(g); break; }
                            case "manual": { var g = PlayniteApi.MainView.SelectedGames?.FirstOrDefault(); if (g != null) Manuals.Current?.Open(g); break; }
                            case "gamesettings": { var g = PlayniteApi.MainView.SelectedGames?.FirstOrDefault(); if (g != null) GameSettings.Edit(g); break; }
                            case "mods": { var g = PlayniteApi.MainView.SelectedGames?.FirstOrDefault(); if (g != null) ModProfiles.Modpacks(g); break; }
                            case "select": { var g = PlayniteApi.Database.Games.FirstOrDefault(x => x.Name == Uri.UnescapeDataString(args.Arguments.Length > 2 ? args.Arguments[2] : "")); if (g != null) PlayniteApi.MainView.SelectGame(g.Id); break; }
                            default: OpenHub(args.Arguments[1]); break;
                        }
                      }
                      catch (Exception ex) { Log.Error(ex, "URI hub/" + args.Arguments[1]); Report.Line("URI hub/" + args.Arguments[1] + " failed: " + ex.Message); }
                    })); break;
                case "run": Pipeline(); break;
                case "auditapply": System.Threading.Tasks.Task.Run(() => Audit?.Run(false)); break;
                case "removedupe":
                    // removedupe/<remove>/<keep>: only if both point to the same file and the one to remove has no play time
                    if (args.Arguments.Length > 2 && Guid.TryParse(args.Arguments[1], out var drop) && Guid.TryParse(args.Arguments[2], out var keep))
                    {
                        var d = PlayniteApi.Database.Games[drop]; var k = PlayniteApi.Database.Games[keep];
                        string Rom(Game x) => x?.Roms?.FirstOrDefault()?.Path?.Replace("{InstallDir}", x.InstallDirectory ?? "");
                        if (d != null && k != null && d.Playtime == 0 && string.Equals(Rom(d), Rom(k), StringComparison.OrdinalIgnoreCase))
                        { PlayniteApi.Database.Games.Remove(drop); Report.Line($"Duplicate removed: {d.Name} (kept: {k.Name})"); }
                        else Report.Line($"Duplicate not removed (conditions not met): {drop}");
                    }
                    break;
                default: Report.Line("Unknown command: " + cmd); break;
            }
        }
    }
}
