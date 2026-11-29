using Playnite.SDK.Data;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace ConsoleHub
{
    /// <summary>
    /// P2 (public release): first-boot setup. Shown once on a fresh install (HubSettings.SetupDone = false), again from
    /// Settings → Dev → "Run setup again". Pad-first, one HubOverlay page per step; every step can be skipped, everything
    /// stays changeable in Settings. Ⓐ = select / next, ◀ ▶ = change, Ⓑ = one step back (nothing on the first step).
    /// Lumen never downloads or installs anything by itself: emulators get their official page or a winget command,
    /// each one only after the user confirmed it.
    /// </summary>
    internal static class Setup
    {
        public static bool IsOpen { get; private set; }
        private static Action done;
        private static int step;
        private static bool folderChanged;
        /// <summary>P2: startup work held back on a fresh install (emulator sync, app entries, pipeline); run once when the setup ends.</summary>
        internal static Action AfterFirstSetup;
        private static void RunAfterFirstSetup() { var a = AfterFirstSetup; AfterFirstSetup = null; try { a?.Invoke(); } catch (Exception e) { HubPanels.Rep?.Line("ERROR after first setup: " + e.Message); } }

        private class Page { public string Key; public Func<bool> When; public Action Show; }
        private static List<Page> pages;

        /// <summary>One entry per emulator/tool: official download page, winget package id (null = none), main exe.</summary>
        internal class Download { public string Name, Page, Winget, Exe; }
        internal static readonly List<Download> Catalog = new List<Download>();   // filled in DownloadCatalog.cs

        public static void Open(Action finished = null)
        {
            DownloadCatalog.Fill();
            done = finished ?? (() => Worlds.ShowMainMenu());
            IsOpen = true; folderChanged = false;
            var s = HubSettings.Current;
            pages = new List<Page>
            {
                new Page { Key = "welcome", Show = Welcome },
                new Page { Key = "folder", Show = Folder },
                new Page { Key = "input", Show = Input },
                new Page { Key = "sound", Show = Sound },
                new Page { Key = "worlds", Show = WorldsPage },
                new Page { Key = "recomp", Show = Recomp, When = () => !Hidden("recomp") },
                new Page { Key = "apps", Show = AppsPage, When = () => !Hidden("apps") },
                new Page { Key = "emulators", Show = Emulators, When = () => !Hidden("emu") },
                new Page { Key = "keys", Show = Keys },
                new Page { Key = "saves", Show = Saves },
                new Page { Key = "models", Show = Models, When = () => !Hidden("emu") },
                new Page { Key = "summary", Show = Summary },
            };
            HubPanels.Rep?.Line("Setup opened");
            Go(0);
        }

        private static bool Hidden(string world) => HubSettings.Current.HiddenWorlds?.Contains(world) ?? false;
        private static List<Page> Active => pages.Where(p => p.When == null || p.When()).ToList();

        private static void Go(int i)
        {
            var a = Active;
            step = Math.Max(0, Math.Min(i, a.Count - 1));
            HubPanels.Rep?.Line("Setup step: " + a[step].Key);
            a[step].Show();
        }
        private static void Next() { HubSound.Play("select", 0.4); Go(step + 1); }

        private static void Finish(bool skipped)
        {
            var s = HubSettings.Current;
            s.SetupDone = true; s.SeenVersion = HubPanels.Version;   // a fresh install needs no "What's new"
            HubSettings.Save();
            Worlds.Invalidate();
            HubPanels.Rep?.Line(skipped ? "Setup skipped" : "Setup finished");
            IsOpen = false;
            HubOverlay.Close();
            var first = AfterFirstSetup != null;
            done?.Invoke();
            if (first) System.Windows.Application.Current?.Dispatcher?.BeginInvoke(new Action(RunAfterFirstSetup), System.Windows.Threading.DispatcherPriority.Background);   // after the boot screen is drawn; everything is picked up in this session, no restart
            else if (folderChanged) Toast.Info(L.T("Lumen folder changed"), L.T("Restart Playnite once so everything uses the new folder"), "\uE8B7");
        }

        /// <summary>Shows one setup page: the step's own rows, then "Next" (focused) and "Skip setup".</summary>
        private static void PageOf(string title, string text, List<OverlayItem> rows, string nextText = null)
        {
            var a = Active;
            var items = new List<OverlayItem>(rows);
            var next = new OverlayItem { Icon = "\uE72A", Text = nextText ?? L.T("Next"), Invoke = () => { if (step >= a.Count - 1) Finish(false); else Next(); } };
            items.Add(next);
            if (step < a.Count - 1) items.Add(new OverlayItem { Icon = "\uE8BB", Text = L.T("Skip setup"), Sub = L.T("Everything stays changeable in Settings"), Invoke = () => Finish(true) });
            var me = step;
            HubOverlay.Show(title, items, OverlayLayout.Full, text,   // opaque: the setup is the first screen, Playnite's shelf stays hidden behind it
                           
                            me == 0 ? L.T("Ⓐ Select   ◀ ▶ Change") : L.T("Ⓐ Select   ◀ ▶ Change   Ⓑ Back"),
                            () =>
                            {
                                if (!IsOpen) return;
                                if (!HubOverlay.LastCloseByBack) { IsOpen = false; HubPanels.Rep?.Line("Setup left (closed from outside)"); RunAfterFirstSetup(); return; }   // asks again next start; this session still works   // e.g. quick menu → main menu
                                Go(me == 0 ? 0 : me - 1);
                            },
                            select: items.IndexOf(rows.Count == 0 || me == 0 ? next : rows.FirstOrDefault(r => !r.Header) ?? next),
                            eyebrow: L.T($"Setup · step {me + 1} of {a.Count}"));
        }

        private static OverlayItem Toggle(string icon, string text, Func<bool> get, Action<bool> set, string sub = null)
        {
            OverlayItem it = null;
            it = new OverlayItem { Icon = icon, Text = text, Sub = sub, Switch = get() };
            it.Adjust = d => { set(!get()); HubSettings.Save(); HubOverlay.SetSwitch(it, get()); HubSound.Play(get() ? "toggle_on" : "toggle_off", 0.4); };
            it.Invoke = () => it.Adjust(1);
            return it;
        }

        private static OverlayItem Choice(string icon, string text, string[] values, Func<string> get, Action<string> set, Func<string, string> show, string sub = null)
        {
            OverlayItem it = null;
            Func<string> val = () => "‹  " + show(get()) + "  ›";
            it = new OverlayItem { Icon = icon, Text = text, Sub = sub, Value = val() };
            it.Adjust = d => { var i = Array.IndexOf(values, get()); i = (Math.Max(0, i) + d + values.Length) % values.Length; set(values[i]); HubSettings.Save(); HubOverlay.Update(it, val()); HubSound.Play("tick", 0.4); };
            it.Invoke = () => it.Adjust(1);
            return it;
        }

        // ---------------- 1 · Welcome + language ----------------
        private static void Welcome()
        {
            var s = HubSettings.Current;
            var rows = new List<OverlayItem>
            {
                Choice("", "Language / Sprache", new[] { "en", "de" }, () => L.German ? "de" : "en", v => { s.Language = v; L.Reset(); }, v => v == "de" ? "Deutsch" : "English",
                       L.T("Applies to the next page"))
            };
            PageOf(L.T("Welcome to Lumen"), L.T("Lumen turns Playnite into a console. A few quick questions – every answer can be changed later in Settings."), rows, L.T("Let's go"));
        }

        // ---------------- 2 · Lumen folder ----------------
        private static void Folder()
        {
            var s = HubSettings.Current;
            var rows = new List<OverlayItem>();
            OverlayItem cur = null;
            cur = new OverlayItem { Icon = "\uE8B7", Text = L.T("Lumen folder"), Value = LumenPaths.Base,
                                    Sub = LumenPaths.BaseExists ? L.T("Exists – Lumen uses it as it is") : L.T("Does not exist yet – Ⓐ creates it with its sub folders"),
                                    Invoke = () => { if (!LumenPaths.BaseExists) { CreateFolders(); Folder(); } } };
            rows.Add(cur);
            rows.Add(new OverlayItem { Icon = "\uE8DA", Text = L.T("Pick another folder"), Sub = L.T("Opens the Windows folder picker (mouse / keyboard)"), Invoke = () =>
            {
                string pick = null;
                try { pick = HubOverlay.WithDialog(() => HubPanels.Api.Dialogs.SelectFolder()); } catch (Exception e) { HubPanels.Rep?.Line("Folder picker failed: " + e.Message); }
                if (string.IsNullOrWhiteSpace(pick)) return;
                if (!string.Equals(pick, s.LumenFolder, StringComparison.OrdinalIgnoreCase)) { s.LumenFolder = pick; s.LegacyFolderNames = false; folderChanged = true; HubSettings.Save(); }
                CreateFolders(); Folder();
            } });
            rows.Add(new OverlayItem { Icon = "", Text = L.T("Inside"), Value = "Emulators · Models · Music · Tools · Saves · Config · Games", Sub = L.T("Ⓐ opens the folder in Explorer"), Invoke = () => OpenFolder(LumenPaths.Base) });
            PageOf(L.T("Where should Lumen keep its files?"), L.T("One folder for emulators, your own music and 3D models, tools, save backups and settings files. Default: C:\\Lumen"), rows);
        }

        internal static void CreateFolders()
        {
            try
            {
                foreach (var d in new[] { LumenPaths.Base, LumenPaths.Emulators, LumenPaths.Models, LumenPaths.Music, LumenPaths.Tools, LumenPaths.Saves, LumenPaths.Config,
                                          Path.Combine(LumenPaths.Base, "Games", "Emulation") })
                    Directory.CreateDirectory(d);
                HubPanels.Rep?.Line("Setup: Lumen folders created in " + LumenPaths.Base);
                HubSound.Play("select", 0.4);
            }
            catch (Exception e) { HubPanels.Rep?.Line("Setup: folder creation failed: " + e.Message); HubSound.Play("error", 0.5); Toast.Info(L.T("Folder could not be created"), e.Message, "\uE783"); }
        }

        // ---------------- 3 · Input ----------------
        private static void Input()
        {
            var s = HubSettings.Current;
            var pad = Enumerable.Range(0, 4).Any(i => Native.GetPad(i, out _));
            var rows = new List<OverlayItem>
            {
                Choice("\uE7FC", L.T("I play with"), new[] { "controller", "both", "mouse" }, () => s.InputMode ?? "both",
                       v => { s.InputMode = v; s.HideCursor = v != "mouse"; },
                       v => v == "controller" ? L.T("Controller") : v == "mouse" ? L.T("Mouse & keyboard") : L.T("Controller and mouse"),
                       L.T("Controller: the mouse pointer hides while you use the pad")),
                new OverlayItem { Icon = pad ? "\uE73E" : "\uE711", Text = L.T("Controller"), Value = pad ? L.T("connected") : L.T("not found"),
                                  ValueBrush = pad ? HubOverlay.GoodBrush : HubOverlay.WarnBrush,
                                  Sub = pad ? L.T("Xbox-compatible (XInput). PlayStation pads work through Steam Input or DS4Windows.") : L.T("Plug in an Xbox-compatible pad – or keep using mouse and keyboard"), Invoke = () => HubSound.Play("edge", 0.4) },
            };
            PageOf(L.T("How do you play?"), L.T("Ⓐ select · Ⓑ back · Xbox button = quick menu. With mouse: right-click = back, wheel = scroll."), rows);
        }

        // ---------------- 4 · Sound ----------------
        private static void Sound()
        {
            var s = HubSettings.Current;
            var rows = new List<OverlayItem>
            {
                Toggle("\uE8D6", L.T("Music"), () => s.Music, v => { s.Music = v; MusicPlayer.Disabled = !v; }, L.T("Background music in menus and on the shelves")),
                Toggle("\uE7F5", L.T("Menu sounds"), () => s.Sounds, v => s.Sounds = v, L.T("Short generated sounds for select, back and pop-ups")),
                new OverlayItem { Icon = "\uE8B7", Text = L.T("Your own shelf music"), Value = LumenPaths.Music,
                                  Sub = L.T("Put tracks into Music\\<console name>\\ – each shelf then plays its own music · Ⓐ opens the folder"), Invoke = () => OpenFolder(LumenPaths.Music) },
            };
            OverlayItem vol = null;
            vol = new OverlayItem { Icon = "\uE767", Text = L.T("Sound volume"), Value = "‹  " + s.SoundVolume + " %  ›", Sub = L.T("Volume of the menu sounds") };
            vol.Adjust = d => { var v = new[] { 25, 50, 75, 100 }; var i = Array.IndexOf(v, s.SoundVolume); i = (Math.Max(0, i) + d + v.Length) % v.Length; s.SoundVolume = v[i]; HubSettings.Save(); HubOverlay.Update(vol, "‹  " + s.SoundVolume + " %  ›"); HubSound.Play("tick", 0.5); };
            rows.Insert(2, vol);
            PageOf(L.T("Sound"), L.T("Lumen's own music and sounds. Game audio is not touched."), rows);
        }

        // ---------------- 5 · Worlds ----------------
        private static void WorldsPage()
        {
            var s = HubSettings.Current;
            if (s.HiddenWorlds == null) s.HiddenWorlds = new List<string>();
            var rows = new List<OverlayItem>();
            foreach (var w in Worlds.All)
            {
                var key = w.Key; OverlayItem it = null;
                it = new OverlayItem { Icon = w.Icon, Text = w.Name, Sub = w.Blurb, Switch = !s.HiddenWorlds.Contains(key) };
                it.Adjust = d =>
                {
                    if (s.HiddenWorlds.Contains(key)) s.HiddenWorlds.Remove(key);
                    else if (Worlds.All.Count(x => !s.HiddenWorlds.Contains(x.Key)) > 1) s.HiddenWorlds.Add(key);
                    else { HubSound.Play("edge", 0.4); return; }   // at least one world stays
                    HubSettings.Save(); Worlds.Invalidate(); HubOverlay.SetSwitch(it, !s.HiddenWorlds.Contains(key));
                    HubSound.Play(s.HiddenWorlds.Contains(key) ? "toggle_off" : "toggle_on", 0.4);
                };
                it.Invoke = () => it.Adjust(1);
                rows.Add(it);
            }
            PageOf(L.T("Which worlds do you want?"), L.T("The main menu shows one world per area. Hidden worlds keep their games – switch them on again any time."), rows);
        }

        // ---------------- 6 · Recompilation launchers ----------------
        private static void Recomp()
        {
            var s = HubSettings.Current;
            var sources = Recompilations.AllSources(LumenPaths.ConfigFile("recomps.json"));
            var rows = new List<OverlayItem>();
            foreach (var src in sources)
            {
                var type = src.type; var found = Recompilations.Detected(src); OverlayItem it = null;
                Func<bool> on = () => s.RecompLaunchers == null || s.RecompLaunchers.Contains(type);
                it = new OverlayItem { Icon = "", Text = src.name ?? type, Sub = found ? L.T("Found on this PC") : L.T("Not found on this PC"), Switch = on() };
                it.Adjust = d =>
                {
                    if (s.RecompLaunchers == null) s.RecompLaunchers = sources.Select(x => x.type).ToList();
                    if (s.RecompLaunchers.Contains(type)) s.RecompLaunchers.Remove(type); else s.RecompLaunchers.Add(type);
                    HubSettings.Save(); HubOverlay.SetSwitch(it, on()); HubSound.Play(on() ? "toggle_on" : "toggle_off", 0.4);
                };
                it.Invoke = () => it.Adjust(1);
                rows.Add(it);
            }
            PageOf(L.T("Recompilation launchers"), L.T("Native PC ports of console games are managed by a launcher. Which ones do you use? Lumen only reads them – it never installs or updates anything."), rows);
        }

        // ---------------- 7 · Apps ----------------
        private static void AppsPage()
        {
            var s = HubSettings.Current;
            var rows = new List<OverlayItem>();
            foreach (var a in Apps.All)
            {
                var id = a.Id; OverlayItem it = null;
                Func<bool> on = () => Apps.Chosen(id);
                it = new OverlayItem { Icon = a.Icon, Text = a.Name, Sub = a.Exe == null ? L.T("Runs in Edge, own profile") : a.Available ? L.T("Installed") : L.T("Not installed – appears once it is"), Switch = on() };
                it.Adjust = d =>
                {
                    if (s.ChosenApps == null) s.ChosenApps = Apps.All.Select(x => x.Id).ToList();
                    if (s.ChosenApps.Contains(id)) s.ChosenApps.Remove(id); else s.ChosenApps.Add(id);
                    HubSettings.Save(); Worlds.Invalidate(); HubOverlay.SetSwitch(it, on()); HubSound.Play(on() ? "toggle_on" : "toggle_off", 0.4);
                };
                it.Invoke = () => it.Adjust(1);
                rows.Add(it);
            }
            PageOf(L.T("Apps"), L.T("Pick what the Apps world shows. Web apps open fullscreen in Edge; sign-ins are yours and stay in Edge."), rows);
        }

        // ---------------- 8 · Emulators ----------------
        private static void Emulators()
        {
            var s = HubSettings.Current;
            EmulationConfig cfg = null;
            try { cfg = Serialization.FromJson<EmulationConfig>(LumenPaths.ReadConfig("emulation.json")); } catch (Exception e) { HubPanels.Rep?.Line("Setup: emulation.json unreadable: " + e.Message); }
            var rows = new List<OverlayItem>
            {
                Choice("\uE896", L.T("Get missing emulators via"), new[] { "links", "winget" }, () => s.InstallMethod == "winget" ? "winget" : "links", v => s.InstallMethod = v,
                       v => v == "winget" ? L.T("winget (Windows package manager)") : L.T("official download pages"),
                       L.T("Lumen asks before each one and never installs anything by itself")),
            };
            if (string.IsNullOrEmpty(s.InstallMethod)) { s.InstallMethod = "links"; HubSettings.Save(); }
            foreach (var e in cfg?.Emulators ?? new List<EmuCfg>())
            {
                var emu = e; var dir = emu.InstallDir ?? "";
                var found = Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*.exe", SearchOption.TopDirectoryOnly).Any();
                var dl = Catalog.FirstOrDefault(c => string.Equals(c.Name, emu.Name, StringComparison.OrdinalIgnoreCase));
                rows.Add(new OverlayItem
                {
                    Icon = found ? "\uE73E" : "\uE896", Text = emu.Name, Value = found ? L.T("found") : L.T("missing"),
                    ValueBrush = found ? HubOverlay.GoodBrush : HubOverlay.DimBrush,
                    Sub = found ? dir + L.T("  ·  Ⓐ opens the folder") : L.T("Ⓐ get it · then put it into ") + dir,
                    Invoke = () => { if (found) OpenFolder(dir); else GetEmulator(emu, dl); }
                });
            }
            PageOf(L.T("Emulators"), L.T("Lumen looks for each emulator in its own folder below Emulators. BIOS files and games are never included – you add your own."), rows);
        }

        private static void GetEmulator(EmuCfg emu, Download dl)
        {
            var s = HubSettings.Current;
            if (dl == null) { HubSound.Play("error", 0.4); return; }
            var me = step;
            if (s.InstallMethod == "winget" && !string.IsNullOrEmpty(dl.Winget))
                HubOverlay.Ask(L.T($"Install {emu.Name}?"),
                    L.T($"Opens a window that runs: winget install --id {dl.Winget}. winget shows the license and asks you to accept it there. Afterwards move the program into ") + emu.InstallDir + L.T(" if it landed elsewhere."),
                    L.T("Install"), () =>
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo("cmd.exe", $"/k winget install --id {dl.Winget} -e") { UseShellExecute = true });
                            HubPanels.Rep?.Line($"Setup: winget started for {emu.Name} ({dl.Winget})");
                        }
                        catch (Exception e) { HubPanels.Rep?.Line("Setup: winget failed: " + e.Message); Toast.Info(L.T("winget not available"), L.T("Use the official download page instead"), "\uE783"); }
                        Go(me);
                    }, L.T("Cancel"), () => Go(me));
            else
                HubOverlay.Ask(L.T($"Get {emu.Name}?"), L.T("Opens the official download page in your browser: ") + dl.Page, L.T("Open page"), () =>
                {
                    try { Process.Start(new ProcessStartInfo(dl.Page) { UseShellExecute = true }); HubPanels.Rep?.Line($"Setup: download page opened for {emu.Name}"); }
                    catch (Exception e) { HubPanels.Rep?.Line("Setup: page failed: " + e.Message); }
                    Go(me);
                }, L.T("Cancel"), () => Go(me));
        }

        // ---------------- 9 · Keys ----------------
        private static void Keys()
        {
            var acc = Accounts.Load();
            var rows = new List<OverlayItem>();
            void K(string name, string what, bool ok, params (string label, Action<Accounts, string> set)[] fields)
            {
                rows.Add(new OverlayItem
                {
                    Icon = ok ? "\uE73E" : "\uE711", Text = name, Value = ok ? L.T("set") : L.T("missing"), ValueBrush = ok ? HubOverlay.GoodBrush : HubOverlay.DimBrush, Sub = what,
                    Invoke = () =>
                    {
                        var a = Accounts.Load(); var any = false;
                        foreach (var f in fields)
                        {
                            Playnite.SDK.StringSelectionDialogResult r = null;
                            try { r = HubOverlay.WithDialog(() => HubPanels.Api.Dialogs.SelectString(f.label, name, "")); } catch (Exception e) { HubPanels.Rep?.Line("Setup: text input failed: " + e.Message); }
                            if (r == null || !r.Result || string.IsNullOrWhiteSpace(r.SelectedString)) { if (!any) { Keys(); return; } break; }
                            f.set(a, r.SelectedString.Trim()); any = true;
                        }
                        if (any)
                        {
                            if (!LumenPaths.BaseExists) CreateFolders();
                            try { a.Save(); HubPanels.Rep?.Line($"Setup: key saved for {name}"); } catch (Exception e) { HubPanels.Rep?.Line("Setup: saving keys failed: " + e.Message); }
                        }
                        Keys();
                    }
                });
            }
            K("SteamGridDB", L.T("Logos & hero images · steamgriddb.com → Preferences → API"), acc.HasSteamGridDb, (L.T("SteamGridDB API key"), (a, v) => a.SteamGridDbKey = v));
            K("IGDB", L.T("Time to beat · dev.twitch.tv → Your console → Applications"), acc.HasIgdb, (L.T("IGDB / Twitch Client ID"), (a, v) => a.IgdbClientId = v), (L.T("IGDB / Twitch Client Secret"), (a, v) => a.IgdbClientSecret = v));
            K("RetroAchievements", L.T("Achievements of emulator games · retroachievements.org → Settings → Web API key"), acc.HasRa, (L.T("RetroAchievements user name"), (a, v) => a.RetroAchievementsUser = v), (L.T("RetroAchievements Web API key"), (a, v) => a.RetroAchievementsApiKey = v));
            K("Steam", L.T("Achievements & play time of Steam games · steamcommunity.com/dev/apikey"), acc.HasSteam, (L.T("Steam Web API key"), (a, v) => a.SteamApiKey = v), (L.T("SteamID64 (17 digits)"), (a, v) => a.SteamId64 = v));
            K("Discord", L.T("\u201CNow playing\u201D status · discord.com/developers → New application → Application ID"), acc.HasDiscord, (L.T("Discord Application ID"), (a, v) => a.DiscordAppId = v));
            PageOf(L.T("Keys (optional)"), L.T("Some extras need your own free key. Ⓐ opens a text field (on-screen keyboard with the pad). Keys are stored in ") + Accounts.File + L.T(" and never shown again. No passwords, no logins."), rows, L.T("Next – I'll do it later"));
        }

        // ---------------- 10 · Save backups ----------------
        private static void Saves()
        {
            var s = HubSettings.Current;
            var rows = new List<OverlayItem>
            {
                Toggle("\uE777", L.T("Back up saves after each game"), () => s.SaveBackup, v => s.SaveBackup = v, L.T("Keeps the last versions of every game's save")),
            };
            OverlayItem where = null;
            where = new OverlayItem { Icon = "\uE8B7", Text = L.T("Backup folder"), Value = LumenPaths.Saves, Sub = L.T("Ⓐ pick another folder, e.g. a cloud-synced one"), Invoke = () =>
            {
                string pick = null;
                try { pick = HubOverlay.WithDialog(() => HubPanels.Api.Dialogs.SelectFolder()); } catch (Exception e) { HubPanels.Rep?.Line("Folder picker failed: " + e.Message); }
                if (string.IsNullOrWhiteSpace(pick)) return;
                s.BackupPath = pick; HubSettings.Save(); HubOverlay.Update(where, LumenPaths.Saves);
            } };
            rows.Add(where);
            var lud = File.Exists(SaveBackup.Ludusavi); var ludDir = Path.GetDirectoryName(SaveBackup.Ludusavi);
            rows.Add(new OverlayItem { Icon = lud ? "\uE73E" : "\uE896", Text = L.T("PC games"), Value = lud ? L.T("Ludusavi found") : L.T("needs Ludusavi"),
                                       ValueBrush = lud ? HubOverlay.GoodBrush : HubOverlay.DimBrush,
                                       Sub = lud ? ludDir : L.T("Ⓐ get it · then put ludusavi.exe into ") + ludDir,
                                       Invoke = () => { if (lud) OpenFolder(ludDir); else GetEmulator(new EmuCfg { Name = "Ludusavi", InstallDir = ludDir }, Catalog.FirstOrDefault(c => c.Name == "Ludusavi")); } });
            PageOf(L.T("Save backups"), L.T("Emulator saves are found automatically; PC game saves via Ludusavi (free tool, not included)."), rows);
        }

        // ---------------- 11 · 3D models ----------------
        /// <summary>One free model that fits Lumen (plugin\models.json, generated from docs\3D-Modell-Links.md).</summary>
        internal class ModelSource { public string kind, key, name, author, url, licence, target; public bool nc; }
        private static List<ModelSource> ModelList()
        {
            try { var f = Path.Combine(LumenPaths.PluginDir ?? "", "models.json"); if (File.Exists(f)) return Serialization.FromJsonFile<List<ModelSource>>(f) ?? new List<ModelSource>(); }
            catch (Exception e) { HubPanels.Rep?.Line("Setup: models.json unreadable: " + e.Message); }
            return new List<ModelSource>();
        }
        private static bool Installed(ModelSource m) => File.Exists(Path.Combine(LumenPaths.Models, m.target));

        /// <summary>A row that only shows a state: Ⓐ gives the "nothing to do" sound instead of seeming to do nothing.</summary>
        private static OverlayItem Info(string icon, string text, string value, string sub = null, System.Windows.Media.Brush brush = null)
            => new OverlayItem { Icon = icon, Text = text, Value = value, Sub = sub, ValueBrush = brush, Invoke = () => HubSound.Play("edge", 0.4) };

        private static void OpenFolder(string dir)
        {
            try { Directory.CreateDirectory(dir); Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true }); HubSound.Play("select", 0.4); HubPanels.Rep?.Line("Setup: folder opened " + dir); }
            catch (Exception e) { HubPanels.Rep?.Line("Setup: open folder failed: " + e.Message); HubSound.Play("error", 0.4); }
        }

        private static void Models()
        {
            var list = ModelList();
            var cons = list.Where(m => m.kind == "console").ToList();
            var cases = list.Where(m => m.kind == "case").ToList();
            Func<List<ModelSource>, string> count = l => L.T($"{l.Count(Installed)} of {l.Count} installed") + "  ›";
            var rows = new List<OverlayItem>
            {
                Info("\xE73E", L.T("Built-in cases & cartridges"), L.T("always on"), L.T("Every console has a game case or cartridge out of the box – nothing to download"), HubOverlay.GoodBrush),
                new OverlayItem { Icon = "\xE7F8", Text = L.T("Get console models"), Value = count(cons), Sub = L.T("Free models for the console selection – Ⓐ shows the list with links"), Invoke = () => ModelPage("console") },
                new OverlayItem { Icon = "\xE7B8", Text = L.T("Get cases & cartridges"), Value = count(cases), Sub = L.T("Free models that replace the built-in case of a console – Ⓐ shows the list"), Invoke = () => ModelPage("case") },
                new OverlayItem { Icon = "\xE8B7", Text = L.T("Open my models folder"), Value = LumenPaths.Models, Sub = L.T("Ⓐ opens it in Explorer"), Invoke = () => OpenFolder(LumenPaths.Models) },
            };
            PageOf(L.T("3D models"), L.T("Lumen ships no third-party models (their licenses don't allow it). Built-in ones always work. Better ones are free: open a list below, Ⓐ opens a model's page, download it as glTF (.glb) and save it under the name shown. Lumen picks it up on the next start."), rows);
        }

        /// <summary>Sub page of step "3D models": one row per free model. Ⓐ opens its page in the browser and creates the folder it goes into.</summary>
        private static void ModelPage(string kind)
        {
            var me = step;
            var rows = new List<OverlayItem>();
            foreach (var m0 in ModelList().Where(x => x.kind == kind))
            {
                var m = m0; var ok = Installed(m);
                var dest = Path.Combine(LumenPaths.Models, m.target);
                rows.Add(new OverlayItem
                {
                    Icon = ok ? "\xE73E" : "\xE896", Text = m.key.ToUpperInvariant() + " · " + m.name,
                    Value = ok ? L.T("installed") : m.licence + (m.nc ? " · " + L.T("non-commercial") : ""),
                    ValueBrush = ok ? HubOverlay.GoodBrush : HubOverlay.DimBrush,
                    Sub = (string.IsNullOrEmpty(m.author) ? "" : L.T("by ") + m.author + " · ") + L.T("save as ") + dest,
                    Invoke = () =>
                    {
                        try
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(dest));
                            Process.Start(new ProcessStartInfo(m.url) { UseShellExecute = true });
                            HubPanels.Rep?.Line($"Setup: model page opened for {m.key} ({m.kind})");
                            HubSound.Play("select", 0.4);
                            Toast.Info(L.T("Download as glTF (.glb)"), L.T("Save it as ") + dest, "\xE896");
                        }
                        catch (Exception e) { HubPanels.Rep?.Line("Setup: model page failed: " + e.Message); HubSound.Play("error", 0.4); }
                    }
                });
            }
            rows.Add(new OverlayItem { Icon = "\xE8B7", Text = L.T("Open my models folder"), Value = LumenPaths.Models, Invoke = () => OpenFolder(LumenPaths.Models) });
            HubOverlay.Show(kind == "case" ? L.T("Cases & cartridges") : L.T("Console models"), rows, OverlayLayout.Full,
                            L.T("Ⓐ opens the model's page in your browser (the site may ask for a free account). Download the glTF / .glb file and save it under the name shown. License BY = keep the author's name, NC = private use only."),
                            L.T("Ⓐ Open page   Ⓑ Back"),
                            () =>
                            {
                                if (!IsOpen) return;
                                if (!HubOverlay.LastCloseByBack) { IsOpen = false; HubPanels.Rep?.Line("Setup left (closed from outside)"); RunAfterFirstSetup(); return; }
                                Go(me);
                            },
                            select: 0);
        }

        // ---------------- 12 · Summary ----------------
        private static void Summary()
        {
            var s = HubSettings.Current;
            var worlds = string.Join(" · ", Worlds.Shown.Select(w => w.Name));
            var rows = new List<OverlayItem>
            {
                new OverlayItem { Icon = "\uE8B7", Text = L.T("Lumen folder"), Value = LumenPaths.Base, Invoke = () => HubSound.Play("edge", 0.4) },
                new OverlayItem { Icon = "", Text = L.T("Worlds"), Value = worlds, Invoke = () => HubSound.Play("edge", 0.4) },
                new OverlayItem { Icon = "\uE8D6", Text = L.T("Music / sounds"), Value = (s.Music ? L.T("on") : L.T("off")) + " / " + (s.Sounds ? L.T("on") : L.T("off")), Invoke = () => HubSound.Play("edge", 0.4) },
            };
            if (folderChanged && AfterFirstSetup == null) rows.Add(new OverlayItem { Icon = "\uE7BA", Text = L.T("Restart Playnite once"), Sub = L.T("The new Lumen folder is fully used after a restart"), Invoke = () => HubSound.Play("edge", 0.4) });
            PageOf(L.T("All set"), L.T("Change anything later in Settings (Ⓧ on the main menu). Run this setup again from Settings → Dev."), rows, L.T("Start Lumen"));
        }
    }
}
