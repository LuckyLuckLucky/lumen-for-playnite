using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ConsoleHub
{
    /// <summary>E1 Settings, E2 State, E7 "What's new", E3 Patch notes – all by controller.</summary>
    internal static class HubPanels
    {
        internal static IPlayniteAPI Api;
        internal static Action RunPipeline = () => { };
        internal static Func<string> LastRun = () => "–";
        internal static Reporter Rep;
        public const string Version = "1.5";
        /// <summary>Version for which the content of WhatsNew() is written (the smoke test checks that it matches Version).</summary>
        public const string WhatsNewFor = "1.5";

        // ---------------- E1 Settings ----------------
        private static Action settingsClosed;
        /// <summary>Back from a Dev page (controller test, play time check): Settings again with the same close action, focus on that page's row.</summary>
        public static void ReopenSettings(string focusText) => Settings(settingsClosed, focusText);

        public static void Settings(Action closed = null, string focusText = null)
        {
            settingsClosed = closed;
            var s = HubSettings.Current; var acc = Accounts.Load();
            var items = new List<OverlayItem>();
            OverlayItem Toggle(string icon, string text, Func<bool> get, Action<bool> set, string sub = null)
            {
                OverlayItem it = null;
                it = new OverlayItem { Icon = icon, Text = text, Sub = sub, Switch = get() };   // 4.0 S3R/F2: real switch instead of "an"/"aus"
                it.Adjust = d => { set(!get()); HubSettings.Save(); HubOverlay.SetSwitch(it, get()); HubSound.Play(get() ? "toggle_on" : "toggle_off", 0.4); };
                return it;
            }
            OverlayItem Choice(string icon, string text, int[] values, Func<int> get, Action<int> set, Func<int, string> fmt, string sub = null)
            {
                OverlayItem it = null;
                Func<int, string> show = v => "‹  " + fmt(v) + "  ›";   // 4.0 S5e: board shows choices as "‹ value ›"
                it = new OverlayItem { Icon = icon, Text = text, Sub = sub, Value = show(get()) };
                it.Adjust = d => { var i = Array.IndexOf(values, get()); i = (Math.Max(0, i) + d + values.Length) % values.Length; set(values[i]); HubSettings.Save(); HubOverlay.Update(it, show(get())); };
                return it;
            }
            // 4.0 S5c: language (label in both languages so it can always be found)
            // N8: twelve languages; the row label always also says "Language" so it can be found in any language
            var langIdx = Enumerable.Range(0, L.Languages.Length).ToArray();
            items.Add(OverlayItem.H(L.T("Language")));
            items.Add(Choice("", L.Translated ? L.T("Language") + " / Language" : "Language", langIdx, () => Math.Max(0, Array.FindIndex(L.Languages, x => x[0] == L.Lang)), v => { s.Language = L.Languages[v][0]; L.Reset(); }, v => L.Languages[v][1], L.T("Applies to screens opened afterwards")));
            // N2/N3: interface
            items.Add(OverlayItem.H(L.T("Interface")));
            items.Add(Choice("\uE80F", L.T("Start in"), new[] { 0, 1, 2 }, () => s.StartView, v => s.StartView = v, v => v == 1 ? L.T("Last world") : v == 2 ? L.T("Last console") : L.T("Main menu"), L.T("Where Lumen opens after the start animation")));
            items.Add(Choice("\uE823", L.T("Clock"), new[] { 0, 1 }, () => s.Clock12h ? 1 : 0, v => s.Clock12h = v == 1, v => v == 1 ? L.T("12 hours") : L.T("24 hours")));
            var accentNames = new[] { L.T("Blue"), L.T("Violet"), L.T("Teal"), L.T("Green"), L.T("Amber"), L.T("Rose") };
            items.Add(Choice("\uE790", L.T("Accent colour"), Enumerable.Range(0, Tokens.AccentPresetCount).ToArray(), () => s.AccentPreset,
                             v => { s.AccentPreset = v; Tokens.ApplyThemeAccent(); HubOverlay.RefreshPalette(); }, v => accentNames[Math.Max(0, Math.Min(accentNames.Length - 1, v))],
                             L.T("Switches, bars and highlights; applies to screens opened afterwards")));   // 1.4-5
            items.Add(Toggle("\uE768", L.T("Launch screen"), () => s.LaunchSplash, v => s.LaunchSplash = v, L.T("Cover and name while a game starts")));   // 1.4-9
            items.Add(Toggle("", L.T("Hide consoles without games"), () => s.HideEmptyConsoles, v => s.HideEmptyConsoles = v));
            items.Add(Choice("\uE740", L.T("Cover size"), new[] { 0, 1, 2 }, () => s.CoverSize, v => s.CoverSize = v, v => v == 0 ? L.T("Small") : v == 2 ? L.T("Large") : L.T("Medium"), L.T("Size of the boxes on the shelf")));
            // 1.3-9: accessibility options in one category
            items.Add(OverlayItem.H(L.T("Accessibility")));
            items.Add(Choice("", L.T("Text size"), new[] { 0, 1, 2, 3 }, () => s.TextSize, v => { s.TextSize = v; Tokens.ApplyThemeText(); },
                             v => v == 0 ? L.T("Small") : v == 2 ? L.T("Large") : v == 3 ? L.T("Extra large") : L.T("Medium"), L.T("Menus, lists and game details; applies to screens opened afterwards")));   // 1.3-1
            items.Add(Toggle("\uE706", L.T("High contrast"), () => s.HighContrast, v => { s.HighContrast = v; Tokens.ApplyThemeContrast(); HubOverlay.RefreshPalette(); },
                             L.T("Stronger text, lines and backgrounds; applies to screens opened afterwards")));   // 1.3-3
            items.Add(Toggle("\uE8B3", L.T("Large focus ring"), () => s.LargeFocusRing, v => { s.LargeFocusRing = v; Tokens.ApplyThemeContrast(); },
                             L.T("Thicker outline around the selected item")));   // 1.3-3
            items.Add(Toggle("\uE7F5", L.T("Sound cues"), () => s.SoundCues, v => s.SoundCues = v,
                             L.T("Own focus sound for switches, choices and confirm rows; error sounds also shown as a message")));   // 1.3-7
            items.Add(Toggle("", L.T("Reduced motion"), () => s.ReducedMotion, v => s.ReducedMotion = v, L.T("Shorter transitions; no sway, zoom or orbiting")));
            items.Add(Toggle("", L.T("Swap Ⓐ and Ⓑ"), () => s.SwapAB, v => { s.SwapAB = v; ButtonSwap.Apply(Api, Rep); },
                             L.T("Nintendo layout: the right button confirms, the bottom one goes back – in Lumen, Playnite and all button hints")));   // 1.3-2
            items.Add(Choice("", L.T("Button symbols"), new[] { 0, 1 }, () => s.PadGlyphs == "playstation" ? 1 : 0, v => { s.PadGlyphs = v == 1 ? "playstation" : "xbox"; ButtonSwap.Apply(Api, Rep); },
                             v => v == 1 ? L.T("PlayStation  ✕ ○ □ △") : L.T("Xbox  A B X Y"), L.T("Hints in Lumen and in the theme; Playnite's own prompts follow after a restart")));   // 1.5-11
            items.Add(Choice("", L.T("Button repeat delay"), new[] { 250, 400, 600, 800 }, () => s.RepeatDelayMs, v => s.RepeatDelayMs = v,
                             v => v + " ms", L.T("How long a held direction waits before it repeats")));   // 1.3-5 setting
            items.Add(OverlayItem.H(L.T("Sound & picture")));
            items.Add(Toggle("\uE8D6", L.T("Music"), () => s.Music, v => { s.Music = v; MusicPlayer.Disabled = !v; MusicPlayer.Current?.SetVideoPlaying(false); }, L.T("Background music in menus and on the shelves")));
            items.Add(Toggle("\uE7F5", L.T("Sounds (navigation, achievements)"), () => s.Sounds, v => s.Sounds = v, L.T("Short generated sounds for select, back and pop-ups")));
            items.Add(Choice("\uE767", L.T("Sound volume"), new[] { 25, 50, 75, 100 }, () => s.SoundVolume, v => { s.SoundVolume = v; HubSound.Play("tick", 0.5); }, v => v + " %", L.T("Volume of the menu sounds")));
            items.Add(Toggle("\uE768", L.T("Start animation"), () => s.BootAnimation, v => s.BootAnimation = v, L.T("Lumen logo when Playnite starts")));
            items.Add(Toggle("", L.T("Classic intro"), () => s.ClassicIntro, v => s.ClassicIntro = v, L.T("Play the old video intro instead of the logo animation")));
            items.Add(Choice("\uE7F4", L.T("Screensaver"), new[] { 0, 2, 5, 10, 20, 30 }, () => s.ScreensaverMinutes, v => s.ScreensaverMinutes = v, v => v == 0 ? L.T("off") : L.T($"after {v} min"), L.T("Shows artwork from your library when idle")));
            items.Add(Choice("", L.T("Screensaver style"), new[] { 0, 1, 2 }, () => s.ScreensaverStyle, v => s.ScreensaverStyle = v, v => v == 1 ? L.T("Clock") : v == 2 ? L.T("Black") : L.T("Artwork")));
            items.Add(OverlayItem.H(L.T("While playing")));
            items.Add(Toggle("\uE708", L.T("Do not disturb"), () => s.DoNotDisturb, v => s.DoNotDisturb = v, L.T("Notifications off, high performance, game prioritized")));
            items.Add(Toggle("\uE8BD", L.T("Discord status"), () => s.Discord, v => s.Discord = v, acc.HasDiscord ? L.T("“Now playing …” in Discord") : L.T("missing: DiscordAppId in Konten.json")));
            items.Add(Toggle("\uE769", L.T("Pause game in quick menu"), () => s.PauseOnMenu, v => s.PauseOnMenu = v, L.T("The game does not keep running and receives no input while the menu is open")));
            items.Add(Toggle("\uE735", L.T("Achievement pop-up"), () => s.AchievementToast, v => s.AchievementToast = v, L.T("standalone games")));
            items.Add(new OverlayItem { Icon = "\uE765", Text = L.T("Controller shortcuts"), Sub = L.T("Save states, fast forward and more in RetroArch – list and set up"), Invoke = () => Hotkeys.Show(null, () => ReopenSettings(L.T("Controller shortcuts"))) });   // 1.5-2
            items.Add(OverlayItem.H(L.T("Saves")));
            items.Add(Toggle("\uE777", L.T("Back up automatically"), () => s.SaveBackup, v => s.SaveBackup = v, LumenPaths.Saves));
            // 1.5-6: backup folder - \u25C0\u25B6 picks a folder your sync app already syncs (OneDrive, Dropbox \u2026), \u24B6 any folder
            {
                var places = SyncFolders.Detect();
                var opts = new List<string> { s.BackupPath ?? "" };
                foreach (var p in places) if (!opts.Any(o => string.Equals(o, p.Target, StringComparison.OrdinalIgnoreCase))) opts.Add(p.Target);
                if (!opts.Contains("")) opts.Add("");
                Func<string> show = () => { var path = LumenPaths.Saves; var pr = SyncFolders.ProviderOf(path, places); return "\u2039  " + (pr != null ? pr + " \u00B7 " : "") + path + "  \u203A"; };
                OverlayItem bf = null;
                bf = new OverlayItem
                {
                    Icon = "\uE753", Text = L.T("Backup folder"), Value = show(),
                    Sub = places.Count > 0 ? L.T("Synced folders found: ") + string.Join(", ", places.Select(p => p.Name).Distinct()) + L.T(" \u00B7 \u24B6 pick another folder") : L.T("No OneDrive, Dropbox, Google Drive, Syncthing or iCloud folder found \u00B7 \u24B6 pick a folder"),
                    Adjust = d =>
                    {
                        var i = opts.FindIndex(o => string.Equals(o, s.BackupPath ?? "", StringComparison.OrdinalIgnoreCase));
                        i = (Math.Max(0, i) + d + opts.Count) % opts.Count;
                        s.BackupPath = opts[i].Length == 0 ? null : opts[i];
                        HubSettings.Save(); HubOverlay.Update(bf, show()); HubSound.Play("tick", 0.4);
                        Rep?.Line("Backup folder: " + LumenPaths.Saves);
                    },
                    Invoke = () =>
                    {
                        string pick = null;
                        try { pick = HubOverlay.WithDialog(() => Api.Dialogs.SelectFolder()); } catch (Exception e) { Rep?.Line("Folder picker failed: " + e.Message); }
                        if (string.IsNullOrWhiteSpace(pick)) return;
                        s.BackupPath = pick; if (!opts.Contains(pick)) opts.Insert(0, pick);
                        HubSettings.Save(); HubOverlay.Update(bf, show()); Rep?.Line("Backup folder: " + pick);
                        Toast.Info(L.T("Backup folder changed"), L.T("New backups go here; older ones stay in the old folder"), "\uE753");
                    },
                };
                items.Add(bf);
            }
            items.Add(Choice("\uE81C", L.T("Versions to keep"), new[] { 1, 3, 5, 10, 20, 50 }, () => s.BackupVersions, v => s.BackupVersions = v, v => v == 1 ? L.T("latest only") : v + L.T(" per game"), L.T("Older backups are deleted automatically")));
            items.Add(OverlayItem.H(L.T("Library")));
            items.Add(Toggle("\uE896", L.T("Update notifications"), () => s.UpdateNotifications, v => s.UpdateNotifications = v, L.T("Tag and notify when a game or recompilation has an update")));
            if (s.IgnoredUpdates.Count > 0) items.Add(new OverlayItem { Icon = "\uE72C", Text = L.T("Show ignored updates again"), Value = s.IgnoredUpdates.Count.ToString(), Invoke = () => { s.IgnoredUpdates.Clear(); HubSettings.Save(); HubOverlay.Close(); RunPipeline(); } });
            items.Add(Toggle("\uE8C8", L.T("Ask about duplicate games"), () => s.AskDuplicates, v => s.AskDuplicates = v, L.T("Offer to merge the same game found in two libraries")));
            items.Add(new OverlayItem { Icon = "\uE895", Text = L.T("Update everything now"), Sub = L.T("Covers, data, trailers, achievements, updates, logos, duplicates · last: ") + LastRun(), Invoke = () => { HubOverlay.Close(); Toast.Info(L.T("Update in progress"), L.T("in the background"), "\uE895"); RunPipeline(); } });
            items.Add(OverlayItem.H(L.T("Filter presets")));
            foreach (var fp in Api.Database.FilterPresets.OrderBy(x => x.Name).ToList())
            {
                var pp = fp;
                items.Add(new OverlayItem { Icon = "", Text = fp.Name, Sub = L.T("Apply filter to the current shelf"), Invoke = () => { HubOverlay.Close(); try { Api.MainView.ApplyFilterPreset(pp.Id); } catch { } } });
            }
            items.Add(new OverlayItem { Icon = "", Text = L.T("Reset filter"), Sub = L.T("Back to the selection from world and list"), Invoke = () => { HubOverlay.Close(); Library.Apply(); } });
            // P1 (public release): every Lumen folder; Ⓐ opens Windows' folder picker (mouse/keyboard), applies after a restart
            items.Add(OverlayItem.H(L.T("Folders")));
            void F(string icon, string key, string text, Func<string> get, string sub)
            {
                OverlayItem it = null;
                it = new OverlayItem { Icon = icon, Text = text, Value = get(), Sub = sub, Invoke = () =>
                {
                    string pick = null;
                    try { pick = HubOverlay.WithDialog(() => Api.Dialogs.SelectFolder()); } catch (Exception e) { Rep?.Line("Folder picker failed: " + e.Message); }
                    if (string.IsNullOrWhiteSpace(pick)) return;
                    if (key == null) s.LumenFolder = pick; else if (key == "Saves") s.BackupPath = pick; else s.Folders[key] = pick;
                    HubSettings.Save(); HubOverlay.Update(it, get());
                    Rep?.Line($"Folder changed: {text} -> {pick}");
                    Toast.Info(L.T("Folder changed"), L.T("Applies after Playnite restarts"), "");
                } };
                items.Add(it);
            }
            if (s.Folders == null) s.Folders = new Dictionary<string, string>();
            F("", null, L.T("Lumen folder"), () => LumenPaths.Base, L.T("Everything below lives here unless you pick another folder"));
            F("", "Emulators", L.T("Emulators"), () => LumenPaths.Emulators, L.T("One sub folder per emulator"));
            F("", "Models", L.T("3D models"), () => LumenPaths.Models, L.T("Your own console and case models (optional)"));
            F("", "Music", L.T("Shelf music"), () => LumenPaths.Music, L.T("One sub folder per console with your own tracks"));
            F("", "Tools", L.T("Tools"), () => LumenPaths.Tools, L.T("ffmpeg, Ludusavi, chdman …"));
            F("", "Saves", L.T("Save backups"), () => LumenPaths.Saves, L.T("Where game saves are backed up"));
            F("", "Config", L.T("Configuration"), () => LumenPaths.Config, L.T("Your copies of emulation.json, localgames.json …"));
            items.Add(OverlayItem.H(L.T("Accounts")));   // short rail label; the file path is shown in the first row
            items.Add(new OverlayItem { Icon = "\uE8A5", Text = L.T("Credentials file"), Value = Accounts.File, Invoke = () => { } });
            void K(string name, bool ok, string what) => items.Add(new OverlayItem { Icon = ok ? "\uE73E" : "\uE711", Text = name, Value = ok ? L.T("set") : L.T("missing"), ValueBrush = ok ? HubOverlay.GoodBrush : HubOverlay.WarnBrush, Sub = what });
            K("Steam", acc.HasSteam, L.T("Achievements & play time of your Steam games"));
            K("RetroAchievements", acc.HasRa, L.T("Achievements of emulator games"));
            K("IGDB", acc.HasIgdb, L.T("Time to beat for all games"));
            K("SteamGridDB", acc.HasSteamGridDb, L.T("Logos & hero images"));
            K("ScreenScraper", acc.HasScreenScraper && !string.IsNullOrWhiteSpace(acc.ScreenScraperDevId), L.T("Game manuals (account + developer access)"));
            K("Discord", acc.HasDiscord, L.T("Discord status"));
            items.Add(OverlayItem.H(L.T("More")));
            items.Add(new OverlayItem { Icon = "\uE896", Text = L.T("Emulators"), Sub = L.T("Download, update or set up emulators"), Invoke = () => { EmuSetup.Page(() => ReopenSettings(L.T("Emulators")), (emu, back) => { DownloadCatalog.Fill(); Setup.GetEmulator(emu, Setup.Catalog.FirstOrDefault(c => string.Equals(c.Name, emu.Name, StringComparison.OrdinalIgnoreCase)), back); }); } });
            items.Add(new OverlayItem { Icon = "\uE78C", Text = L.T("Export settings"), Sub = L.T("One file with your Lumen settings, for another PC or a reinstall \u2013 no accounts"), Invoke = () => SettingsTransfer.ExportRow(() => ReopenSettings(L.T("Export settings"))) });   // 1.5-8
            items.Add(new OverlayItem { Icon = "\uE8B5", Text = L.T("Import settings"), Sub = L.T("From an exported file in the Configuration folder"), Invoke = () => SettingsTransfer.ImportPage(() => ReopenSettings(L.T("Import settings"))) });
            items.Add(new OverlayItem { Icon = "\uE9D9", Text = L.T("Hub status"), Invoke = () => Status(BackToSettings(L.T("Hub status"))) });
            items.Add(new OverlayItem { Icon = "\uE789", Text = L.T("What's new in ") + Version, Invoke = () => WhatsNew(BackToSettings(L.T("What's new in ") + Version)) });
            items.Add(new OverlayItem { Icon = "\uE946", Text = L.T("About Lumen"), Invoke = () => About(BackToSettings(L.T("About Lumen"))) });
            // 3.2: test mode at the bottom of the settings (diagnostics channel; blocks EVERY game start; switches itself off after 4 h)
            items.Add(OverlayItem.H(L.T("Dev")));
            items.Add(Toggle("", L.T("Test mode"), () => s.Debug, v => { s.Debug = v; s.DebugUntil = v ? DateTime.Now.AddHours(4).ToString("yyyy-MM-ddTHH:mm:ss") : ""; }, L.T("Blocks all game launches; turns itself off after 4 hours; takes effect after restart")));
            // 4.0 S5h: Dev tab (owner request) - every useful switch + test actions in one place
            items.Add(Toggle("\uE7F4", L.T("Shelf idle sway"), () => s.ShelfSway, v => s.ShelfSway = v, L.T("Boxes on the shelf move slightly when idle (off = less GPU work)")));
            items.Add(Toggle("\uE9D9", L.T("Frame-rate overlay"), () => s.FpsOverlay, v => { s.FpsOverlay = v; FpsOverlay.Apply(); }, L.T("Shows FPS and the longest frame in the top left corner (only while Lumen is in front)")));
            items.Add(Toggle("\uE962", L.T("Hide pointer with controller"), () => s.HideCursor, v => s.HideCursor = v, L.T("The mouse pointer disappears while you use the controller")));
            items.Add(Choice("\uE740", L.T("Panel scale"), new[] { 0, 80, 90, 100, 110, 125 }, () => s.UiScalePercent, v => s.UiScalePercent = v, v => v == 0 ? L.T("automatic") : v + " %", L.T("Size of menus and panels; applies when a panel opens")));
            items.Add(new OverlayItem { Icon = "\uE72C", Text = L.T("Run setup again"), Sub = L.T("The first-boot questions; nothing changes until you answer"), Invoke = () => { HubOverlay.Close(); Setup.Open(() => ReopenSettings(L.T("Run setup again"))); } });
            items.Add(new OverlayItem { Icon = "\uE768", Text = L.T("Replay start animation"), Invoke = () => { HubOverlay.Close(); BootIntro.Play(() => L.T("Test"), () => true, () => Worlds.ShowMainMenu()); } });
            items.Add(new OverlayItem { Icon = "\uE7F4", Text = L.T("Start screensaver now"), Invoke = () => { HubOverlay.Close(); Screensaver.Show(); } });
            items.Add(new OverlayItem { Icon = "\uE8BD", Text = L.T("Show a sample dialog"), Sub = L.T("Both buttons only close it"), Invoke = () => HubOverlay.Ask(L.T("Test question"), L.T("Sample dialog for visual checks; both buttons only close it."), L.T("OK"), null, L.T("Cancel")) });
            items.Add(new OverlayItem { Icon = "", Text = L.T("Controller test"), Sub = L.T("Shows every button, stick and trigger live"), Invoke = () => { HubOverlay.Close(); ControllerTest.Open(); } });
            items.Add(new OverlayItem { Icon = "\uE916", Text = L.T("Check play time"), Sub = L.T("Correct wrong play times game by game; the old values are backed up"), Invoke = () => { HubOverlay.Close(); PlaytimeCheck.Open(); } });
            if (PlaytimeCheck.HasBackup) items.Add(new OverlayItem { Icon = "\uE7A7", Text = L.T("Undo play time changes"), Sub = L.T("Restores every value changed with \u201CCheck play time\u201D"), Confirm = true, Invoke = () => { HubOverlay.Close(); PlaytimeCheck.UndoAll(); ReopenSettings(L.T("Check play time")); } });
            items.Add(new OverlayItem { Icon = "\uE767", Text = L.T("Play all sounds"), Sub = "tick · select · back · switch · open · close · edge · toggle · notify · launch · achievement · error", Invoke = PlayAllSounds });
            items.Add(new OverlayItem { Icon = "\uE8BB", Text = L.T("Quit Lumen / Playnite"), Confirm = true, Invoke = () => { HubOverlay.Close(); HubOverlay.ExitPlaynite(); } });
            // 4.0 S3R/F3: every header above is a category on the rail (LB/RB) - add a setting = add one item, add a category = add one header
            HubOverlay.Show(L.T("Settings"), items, OverlayLayout.Categories, "Lumen " + Version, null, closed, focusText == null ? -1 : items.FindIndex(i => !i.Header && i.Text == focusText));
        }

        // 4.0 S5h: Dev tab - plays the whole generated sound family one after another (owner checks them by ear)
        private static void PlayAllSounds()
        {
            var names = new[] { "tick", "select", "back", "switch", "open", "close", "edge", "toggle_on", "toggle_off", "notify", "launch", "achievement", "error" };
            var i = 0; var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            t.Tick += (o, e) => { if (i >= names.Length) { t.Stop(); return; } HubSound.Play(names[i++], 0.5); };
            t.Start();
        }

        // ---------------- On/Off & Exit ----------------
        private static bool powerAction;
        public static void Power()
        {
            powerAction = false;
            HubOverlay.Show(L.T("Power"), new List<OverlayItem>
            {
                new OverlayItem { Icon = "\uE8BB", Text = L.T("Quit Lumen / Playnite"), Confirm = true, Invoke = () => { powerAction = true; HubOverlay.Close(); HubOverlay.ExitPlaynite(); } },
                new OverlayItem { Icon = "\uE7F4", Text = L.T("Switch to desktop mode"), Invoke = () => { powerAction = true; HubOverlay.Close(); try { Api.MainView.ToggleFullscreenView(); } catch { } } },
                new OverlayItem { Icon = "\uE708", Text = L.T("Sleep"), Confirm = true, Invoke = () => { HubOverlay.Close(); Native.SetSuspendState(false, false, false); } },
                new OverlayItem { Icon = "\uE72C", Text = L.T("Restart"), Confirm = true, Invoke = () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("shutdown", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false }) },
                new OverlayItem { Icon = "\uE7E8", Text = L.T("Shut down"), Confirm = true, Invoke = () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("shutdown", "/s /t 0") { CreateNoWindow = true, UseShellExecute = false }) },
            }, OverlayLayout.Center, L.T("Press Ⓐ twice to confirm"), L.T("Ⓐ Select   Ⓑ Back"), () => { if (!powerAction) Worlds.ShowMainMenu(); });
        }

        // ---------------- E2 State ----------------
        /// <summary>Close action for a page opened from Settings: Ⓑ goes back exactly one level, to that row in Settings.</summary>
        private static Action BackToSettings(string row) => () => { if (HubOverlay.LastCloseByBack) ReopenSettings(row); };

        public static void Status(Action closed = null, int select = -1)
        {
            // 1.3 (L-1): numbers come from HubStatus (computed in the background, cached) - opening never blocks the UI thread
            var snap = HubStatus.Current;
            if (snap == null || HubStatus.Stale)
                HubStatus.RefreshAsync(s => { if (HubOverlay.IsOpen && HubOverlay.CurrentTitle == L.T("Status") && !statusSub) Status(closed, HubOverlay.SelectedIndex); });
            var items = new List<OverlayItem>();
            if (snap == null) items.Add(new OverlayItem { Icon = "", Text = L.T("Counting …"), Sub = L.T("The numbers appear in a moment") });
            else
            {
                items.Add(OverlayItem.H(L.T($"Library: {snap.Games} installed games")));
                var labels = new Dictionary<string, Tuple<string, string>>
                {
                    { "cover", Tuple.Create("", "Cover") }, { "background", Tuple.Create("", L.T("Background")) }, { "logo", Tuple.Create("", "Logo") },
                    { "trailer", Tuple.Create("", "Trailer") }, { "description", Tuple.Create("", L.T("Description")) },
                    { "achievements", Tuple.Create("", L.T("Achievements")) }, { "ttb", Tuple.Create("", L.T("Time to beat")) },
                };
                foreach (var r in snap.Rows)
                {
                    var lab = labels[r.Key];
                    var sub = r.Missing.Count == 0 ? null : string.Join(" · ", new[]
                    {
                        r.Unavailable > 0 ? L.T($"{r.Unavailable} unavailable") : null,
                        r.Missing.Count - r.Unavailable > 0 ? L.T($"{r.Missing.Count - r.Unavailable} still to try") : null,
                        r.Note,
                    }.Where(x => !string.IsNullOrEmpty(x)));
                    if (r.Key == "achievements" && MoreData.RetroArchLoggedIn(Api) == false) sub = (sub == null ? "" : sub + " · ") + L.T("RetroArch is not logged in to RetroAchievements – log in once in RetroArch: Settings → Achievements");
                    items.Add(RowLine(lab.Item1, lab.Item2, r, sub, closed));
                }
                items.Add(OverlayItem.H(L.T($"Consoles: {snap.Models.Total}")));
                items.Add(RowLine("", L.T("Own console models"), snap.Models, L.T("Built-in models always work – Settings → 3D models lists free ones"), closed));
                items.Add(RowLine("", L.T("Own cases & cartridges"), snap.Cases, null, closed));
                items.Add(RowLine("", L.T("Own music"), snap.Music, L.T("Without own tracks the general music plays"), closed));
            }
            if (snap?.Health != null && snap.Health.Count > 0)   // 1.4-10
            {
                items.Add(OverlayItem.H(L.T("System health")));
                foreach (var f in snap.Health) items.Add(new OverlayItem { Icon = f.Icon, Text = f.Text, Value = f.Value, Sub = f.Sub, ValueBrush = f.Warn ? HubOverlay.WarnBrush : null });
            }
            if (snap?.Bios != null && snap.Bios.Count > 0)   // 1.5-1
            {
                var need = snap.Bios.Where(b => b.HasGames && (b.State == BiosCheck.State.Ready || b.State == BiosCheck.State.Missing)).ToList();
                var miss = need.Where(b => b.State == BiosCheck.State.Missing).ToList();
                items.Add(new OverlayItem
                {
                    Icon = "", Text = L.T("BIOS & firmware"), Value = $"{need.Count - miss.Count}/{need.Count}",
                    Progress = need.Count == 0 ? 1 : (double)(need.Count - miss.Count) / need.Count, ValueBrush = miss.Count == 0 ? HubOverlay.GoodBrush : HubOverlay.WarnBrush,
                    Sub = miss.Count == 0 ? L.T("Every system with games has what it needs") : L.T("Missing for: ") + string.Join(", ", miss.Select(b => b.System)),
                    Invoke = () => { var me = HubOverlay.SelectedIndex; statusSub = true; BiosCheck.Show(snap.Bios, () => { statusSub = false; Status(closed, me); }); },
                });
            }
            if (snap != null) items.Add(new OverlayItem { Icon = "\uE8A5", Text = L.T("Full list of what is missing"), Sub = HubStatus.LeftoversFile, Invoke = () => HubSound.Play("edge", 0.4) });   // 1.3 (L-8)
            items.Add(OverlayItem.H(L.T("Recent")));
            items.Add(new OverlayItem { Icon = "", Text = L.T("Last update"), Value = LastRun(), Sub = ConsoleHubPlugin.Phase != null ? L.T("running now: ") + ConsoleHubPlugin.Phase : null });
            items.Add(new OverlayItem { Icon = "", Text = L.T("Updates available"), Value = Api.Database.Games.Count(g => g.IsInstalled && !g.Hidden && UpdateScanner.Get(g.Id) != null).ToString() });
            items.Add(new OverlayItem { Icon = "", Text = L.T("Open duplicate questions"), Value = (Duplicates.Current?.PendingCount ?? 0).ToString(), Invoke = () => { HubOverlay.Close(); Duplicates.Current?.AskNext(); } });
            var errors = Errors();
            items.Add(OverlayItem.H(errors.Count == 0 ? L.T("No errors in recent runs") : L.T("Notes from the log")));
            foreach (var e in errors) items.Add(new OverlayItem { Icon = "", Text = e.Item1, Sub = e.Item2, ValueBrush = HubOverlay.WarnBrush });
            statusSub = false;
            HubOverlay.Show(L.T("Status"), items, OverlayLayout.Full, L.T("What the hub knows, what is missing and what went wrong recently"), L.T("Ⓐ Show games   Ⓑ Back"), closed, select);
        }

        private static bool statusSub;

        /// <summary>One Status row: have/total, bar counts have + unavailable (definition of 100 %), Ⓐ = the games behind the gap.</summary>
        private static OverlayItem RowLine(string icon, string text, HubStatus.Row r, string sub, Action closed)
        {
            var done = r.Have + r.Unavailable;
            var item = new OverlayItem { Icon = icon, Text = text, Value = $"{r.Have}/{r.Total}", Progress = r.Total == 0 ? 0 : (double)done / r.Total, Sub = sub, ValueBrush = done == r.Total ? HubOverlay.GoodBrush : HubOverlay.DimBrush };
            item.Invoke = () =>
            {
                if (r.Missing.Count == 0) { HubSound.Play("edge", 0.4); return; }
                var me = HubOverlay.SelectedIndex;
                var list = r.Missing.Take(400).Select(m => new OverlayItem { Icon = m.Unavailable ? "" : "", Text = m.Name, Sub = m.Reason, Value = m.Unavailable ? L.T("unavailable") : L.T("to try"), ValueBrush = m.Unavailable ? HubOverlay.DimBrush : HubOverlay.WarnBrush, Invoke = () => HubSound.Play("edge", 0.4) }).ToList();
                if (r.Missing.Count > 400) list.Add(new OverlayItem { Text = L.T($"… and {r.Missing.Count - 400} more"), Invoke = () => HubSound.Play("edge", 0.4) });
                statusSub = true;
                HubOverlay.Show(text, list, OverlayLayout.Full, L.T($"{r.Missing.Count} without – unavailable = every source answered \"none\""), L.T("Ⓑ Back"),
                                () => { statusSub = false; if (HubOverlay.LastCloseByBack) Status(closed, me); else closed?.Invoke(); }, 0);
            };
            return item;
        }

        // 1.3: "0 failed" in a summary line and "4035 ms" are no errors
        private static readonly System.Text.RegularExpressions.Regex LogFail = new System.Text.RegularExpressions.Regex(@"(?<!\b0 )\bfailed\b");
        private static readonly System.Text.RegularExpressions.Regex Log403 = new System.Text.RegularExpressions.Regex(@"(?<![\d.])403(?![\d])");

        private static string Names(IEnumerable<Game> g) { var l = g.Select(x => x.Name).Take(5).ToList(); return string.Join(", ", l) + (g.Count() > 5 ? " …" : ""); }

        /// <summary>Error lines from the log, translated into understandable sentences.</summary>
        private static List<Tuple<string, string>> Errors()
        {
            var r = new List<Tuple<string, string>>();
            try
            {
                var lines = File.ReadLines(Rep.LogFile).Reverse().Take(4000).Where(l => l.Contains("ERROR") || LogFail.IsMatch(l) || Log403.IsMatch(l) || l.Contains("Timeout")).Take(40).ToList();
                foreach (var l in lines.Select(x => x.Length > 22 ? x.Substring(x.IndexOf(' ') + 1) : x).Distinct().Take(10))
                {
                    var t = Log403.IsMatch(l) ? L.T("Access denied (403) – usually YouTube or a missing/wrong key") :
                            l.Contains("Timeout") || l.Contains("Zeitüberschreitung") ? L.T("A page took too long to respond – will be retried on the next run") :
                            l.Contains("Save") ? L.T("Save backup could not be completed") :
                            l.Contains("Trailer") ? L.T("A trailer could not be loaded") : L.T("Error in a background run");
                    r.Add(Tuple.Create(t, l.Length > 220 ? l.Substring(0, 220) + " …" : l));
                }
            }
            catch { }
            return r;
        }

        // ---------------- About (4.0 IDEAS) ----------------
        public static void About(Action closed = null)
        {
            string pn; try { pn = Api.ApplicationInfo.ApplicationVersion.ToString(); } catch { pn = "?"; }
            var games = Api.Database.Games.Count(g => !g.Hidden && !GameMedia.IsApp(g));
            var items = new List<OverlayItem>
            {
                new OverlayItem { Icon = "", Text = "Lumen", Value = Version, Sub = L.T("Turns Playnite's fullscreen mode into a game console") },
                new OverlayItem { Icon = "", Text = "Playnite", Value = pn },
                new OverlayItem { Icon = "", Text = L.T("Games in the library"), Value = games.ToString() },
                new OverlayItem { Icon = "", Text = L.T("What's new in ") + Version, Invoke = () => WhatsNew(() => { if (HubOverlay.LastCloseByBack) About(closed); }) },
                new OverlayItem { Icon = "", Text = L.T("No games, BIOS files or keys included"), Sub = L.T("Lumen only shows and starts what you already own") },
                new OverlayItem { Icon = "\uE8A5", Text = L.T("Licences"), Sub = L.T("Lumen and what it ships with"), Invoke = () => Licences(() => { if (HubOverlay.LastCloseByBack) About(closed); }) },   // 1.4-4
                new OverlayItem { Icon = "\uE71B", Text = L.T("Project page"), Value = "github.com/LuckyLuckLucky/lumen-for-playnite" },   // 1.4-4 (shown, not opened: no browser from the console UI)
            };
            var upd = LumenUpdate.Available();   // 1.5-7: newer public release (from the daily check; link shown, nothing downloaded)
            if (upd != null) items.Insert(1, new OverlayItem { Icon = "", Text = L.T("Update available: ") + upd.Tag.TrimStart('v'), Value = upd.Url?.Replace("https://", ""), ValueBrush = HubOverlay.WarnBrush,
                                                               Sub = L.T("Get it from the project page; install the .pext and .pthm like the first time") });
            HubOverlay.Show(L.T("About Lumen"), items, OverlayLayout.Center, null, L.T("Ⓐ Select   Ⓑ Back"), closed);
        }

        // ---------------- E7 What's new ----------------
        /// <summary>1.4-4: licences of Lumen and of what it ships (public/CREDITS.md); referenced tools are not shipped.</summary>
        public static void Licences(Action closed = null)
        {
            var items = new List<OverlayItem>
            {
                new OverlayItem { Icon = "\uE8A5", Text = "Lumen", Value = "MIT", Sub = L.T("Add-on, theme, sounds, boot video and logo") },
                new OverlayItem { Icon = "\uE8A5", Text = "Playnite + SDK", Value = "MIT", Sub = "Josef Nemec · playnite.link" },
                new OverlayItem { Icon = "\uE8D2", Text = "Mona Sans", Value = "OFL 1.1", Sub = "GitHub · " + L.T("font shipped with the add-on") },
                new OverlayItem { Icon = "\uE946", Text = L.T("Not included"), Sub = L.T("Emulators, Ludusavi, ffmpeg, recompilation launchers, 3D models and online services are only used when you installed or set them up yourself – each under its own licence") },
            };
            HubOverlay.Show(L.T("Licences"), items, OverlayLayout.Center, null, L.T("Ⓑ Back"), closed);
        }

        public static void WhatsNew(Action closed = null)
        {
            var news = new[]
            {
                // 1.5 "Helpers"
                Tuple.Create("\uE896", L.T("Recompilation updates"), L.T("Ports show '↑ New version' with the release notes; mods, textures and saves folders one press away, saves and mods in the backup.")),
                Tuple.Create("\uE9D9", L.T("Emulator helpers"), L.T("BIOS checklist per system, one shortcut legend for RetroArch, open patches folder, clear shader cache.")),
                Tuple.Create("\uE8B7", L.T("Find the game file"), L.T("For some ports Lumen checks which of your own files is the one the port asks for.")),
                Tuple.Create("\uE753", L.T("Backups in your cloud folder"), L.T("Pick a OneDrive, Dropbox, Google Drive, Syncthing or iCloud folder; sync conflicts are reported.")),
                Tuple.Create("\uE7FC", L.T("Your buttons"), L.T("PlayStation symbols, Ⓐ/Ⓑ swap in the first-run setup, settings export/import, update notice, safe start (View + Menu on the boot screen).")),
            };
            HubOverlay.Show(L.T("New in Lumen ") + Version, news.Select(n => new OverlayItem { Icon = n.Item1, Text = n.Item2, Sub = n.Item3 }), OverlayLayout.Center, null, L.T("Ⓑ Close"), closed);
        }

        // ---------------- E3 Patch notes ----------------
        public static void PatchNotes(Game g)
        {
            var info = UpdateScanner.Get(g.Id);
            if (info != null && info.Recomp)   // 1.5-4: release notes of the recomp's latest GitHub release (cached, no extra request)
            {
                var rp = new StackPanel { Margin = new Thickness(96, 80, 96, 80), MaxWidth = 1400, HorizontalAlignment = HorizontalAlignment.Left };
                rp.Children.Add(HubOverlay.T(g.Name + " – " + info.LatestVersion, 30, HubOverlay.TextBrush, HubOverlay.Display, FontWeights.SemiBold));
                var rt = HubOverlay.T(string.IsNullOrEmpty(info.Notes) ? L.T("No patch notes found.") : info.Notes, 17, HubOverlay.TextBrush); rt.TextWrapping = TextWrapping.Wrap; rt.TextTrimming = TextTrimming.None; rt.LineHeight = 26; rt.Margin = new Thickness(0, 22, 0, 0);
                rp.Children.Add(rt);
                var rsv = new ScrollViewer { Content = rp, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
                HubOverlay.ShowContent(rsv, OverlayLayout.Full, b =>
                {
                    if (b == PadButton.Down) { rsv.ScrollToVerticalOffset(rsv.VerticalOffset + 160); return true; }
                    if (b == PadButton.Up) { rsv.ScrollToVerticalOffset(rsv.VerticalOffset - 160); return true; }
                    if (b == PadButton.RB) { rsv.PageDown(); return true; }
                    if (b == PadButton.LB) { rsv.PageUp(); return true; }
                    return false;
                }, null, L.T("▲▼ Scroll   LB/RB Page   Ⓑ Back"));
                return;
            }
            var appid = info?.AppId ?? (g.PluginId == Guid.Parse("cb91dfc9-b977-43bf-8e70-55f46e410fab") ? g.GameId : LocalAchievements.AppIdOf(g.Id));
            if (appid == null) return;
            HubOverlay.Show(L.T("Loading patch notes …"), new[] { new OverlayItem { Icon = "\uE895", Text = g.Name } }, OverlayLayout.Center);
            System.Threading.Tasks.Task.Run(() =>
            {
                var since = info?.Installed ?? DateTime.Now.AddMonths(-6);
                var notes = UpdateScanner.PatchNotes(appid, since.AddDays(-1));
                Application.Current.Dispatcher.BeginInvoke(new Action(() =>
                {
                    var sp = new StackPanel();
                    sp.Children.Add(HubOverlay.T(L.T($"{g.Name} – changed since your version ({since:dd.MM.yyyy})"), 30, HubOverlay.TextBrush, HubOverlay.Display, FontWeights.SemiBold));
                    if (notes.Count == 0) sp.Children.Add(HubOverlay.T(L.T("No patch notes found."), 20, HubOverlay.DimBrush));
                    foreach (var n in notes)
                    {
                        var h = HubOverlay.T($"{n.Date:dd.MM.yyyy}  ·  {n.Title}", 22, HubOverlay.AccentBrush, null, FontWeights.SemiBold); h.Margin = new Thickness(0, 22, 0, 6); h.TextWrapping = TextWrapping.Wrap;
                        sp.Children.Add(h);
                        var t = HubOverlay.T(n.Text.Length > 6000 ? n.Text.Substring(0, 6000) + " …" : n.Text, 17, HubOverlay.TextBrush); t.TextWrapping = TextWrapping.Wrap; t.TextTrimming = TextTrimming.None; t.LineHeight = 26;
                        sp.Children.Add(t);
                    }
                    var sv = new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
                    HubOverlay.ShowContent(sv, OverlayLayout.Full, b =>
                    {
                        if (b == PadButton.Down) { sv.ScrollToVerticalOffset(sv.VerticalOffset + 160); return true; }
                        if (b == PadButton.Up) { sv.ScrollToVerticalOffset(sv.VerticalOffset - 160); return true; }
                        if (b == PadButton.RB) { sv.PageDown(); return true; }
                        if (b == PadButton.LB) { sv.PageUp(); return true; }
                        if (b == PadButton.X && info != null)
                        {
                            HubSettings.Current.IgnoredUpdates.Add(g.Id.ToString()); HubSettings.Save(); UpdateScanner.Forget(g.Id);
                            HubOverlay.Close(); Toast.Info(L.T("Update ignored"), g.Name, "\uE8F8"); return true;
                        }
                        return false;
                    }, null, L.T("▲▼ Scroll   LB/RB Page   Ⓧ Ignore update   Ⓑ Back"));
                }));
            });
        }
    }

    /// <summary>3.0 – Look per console: fixed accent colour of the world/console (null = default). (The cover accent colour B9 was removed in 3.2.)</summary>
    internal static class Accent
    {
        internal static IPlayniteAPI Api;

        public static void Theme(Color? c)
        {
            if (c == null) Restore(); else Set(c.Value);
        }

        // 4.0 board parity ("no tint"): focus pills, accent bar and hairlines keep the board colours - only the subtle keys follow the console
        private static readonly string[] Keys = { "GlyphLightBrush", "SelectionBrush", "SelectionLightBrush", "ShelfFloorBrush" };
        private static Dictionary<string, object> saved;

        private static void Set(Color c)
        {
            var res = Application.Current.Resources;
            if (saved == null) { saved = new Dictionary<string, object>(); foreach (var k in Keys) saved[k] = res.Contains(k) ? res[k] : Application.Current.TryFindResource(k); }
            Brush F(Brush b) { b.Freeze(); return b; }
            Color A(byte a) => Color.FromArgb(a, c.R, c.G, c.B);
            var light = Color.FromRgb((byte)Math.Min(255, c.R + 70), (byte)Math.Min(255, c.G + 70), (byte)Math.Min(255, c.B + 70));
            res["GlyphLightBrush"] = F(new SolidColorBrush(light));
            res["SelectionBrush"] = F(new SolidColorBrush(A(0x66)));
            res["SelectionLightBrush"] = F(new SolidColorBrush(A(0x33)));
            // 3.3: like the default floor (Constants.xaml) - dark all the way down (opaque like the list's mirror surface), only slightly tinted in the console colour.
            // Before, the floor stayed almost transparent at the bottom: with a bright background image (emulator/recomp) the darkness visibly ended at the bottom edge of the list.
            Color D(byte a, double t) => Color.FromArgb(a, (byte)(7 + (c.R - 7) * t), (byte)(7 + (c.G - 7) * t), (byte)(12 + (c.B - 12) * t));
            res["ShelfFloorBrush"] = F(new LinearGradientBrush(new GradientStopCollection { new GradientStop(D(0, 0.1), 0), new GradientStop(D(0, 0.1), 0.675), new GradientStop(D(0x99, 0.10), 0.70), new GradientStop(D(0xF4, 0.06), 0.92), new GradientStop(D(0xFF, 0.04), 1) }, 90));
        }

        private static void Restore()
        {
            if (saved == null) return;
            var res = Application.Current.Resources;
            foreach (var kv in saved) { if (kv.Value != null) res[kv.Key] = kv.Value; else res.Remove(kv.Key); }
            saved = null;
        }
    }
}
