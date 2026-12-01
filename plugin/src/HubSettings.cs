using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace ConsoleHub
{
    /// <summary>Settings of the console hub (changeable in fullscreen via "Settings"), stored as hub-einstellungen.json.</summary>
    public class HubSettings
    {
        public bool Debug { get; set; } = false;                  // 3.2: diagnostic channel (focus/frame-time probe) for scripts\dev; test mode: game launches are blocked!
        public string DebugUntil { get; set; } = "";              // Debug only applies until this time (yyyy-MM-ddTHH:mm:ss), after that Lumen switches back to normal by itself
        public bool Music { get; set; } = true;
        public int ScreensaverMinutes { get; set; } = 5;          // 0 = off
        public bool BootAnimation { get; set; } = true;
        public bool ClassicIntro { get; set; } = false;          // 4.0 S5f: true = old boot.mp4 intro instead of the native logo animation
        public int SoundVolume { get; set; } = 100;              // 4.0 S5g: UI sound volume in % (scales every HubSound)
        // 4.0 S5h Dev tab
        public bool ShelfSway { get; set; } = true;               // idle sway of the shelf boxes
        public bool HideCursor { get; set; } = true;              // hide the mouse pointer while the controller is used
        public int UiScalePercent { get; set; } = 0;              // hub panel scale override in % (0 = automatic)
        public bool DoNotDisturb { get; set; } = true;
        public bool Discord { get; set; } = true;
        public bool SaveBackup { get; set; } = true;
        public string BackupPath { get; set; } = "";                // P1: "" = <Lumen folder>\Saves (LumenPaths.Saves)
        public int BackupVersions { get; set; } = 1;   // 1.4-6: new installs keep only the latest backup (owner 2026-11-30); saved values stay
        public bool AchievementToast { get; set; } = true;
        public bool PauseOnMenu { get; set; } = true;
        public bool Sounds { get; set; } = true;
        public bool UpdateNotifications { get; set; } = true;
        public bool AskDuplicates { get; set; } = true;
        public string Language { get; set; } = "en";               // 4.0 S5c: "en" (default) or "de" (German string table)
        public string ActiveProfile { get; set; } = "Ich";
        public List<Profile> Profiles { get; set; } = new List<Profile> { new Profile { Name = "Ich" }, new Profile { Name = "Gast", MaxAge = 12 } };
        public string LastConsole { get; set; } = "";
        public string LastList { get; set; } = "all";
        public string LastWorld { get; set; } = "pc";
        public string SeenVersion { get; set; } = "";
        public List<string> IgnoredUpdates { get; set; } = new List<string>();
        public string LumenFolder { get; set; } = "";              // P1: the one Lumen folder ("" = not chosen yet, LumenPaths.Init picks it)
        public bool LegacyFolderNames { get; set; } = false;       // P1: existing install in C:\Emulation with the old German sub folder names
        public Dictionary<string, string> Folders { get; set; } = new Dictionary<string, string>();   // P1: per-folder overrides (Emulators, Models, Music, Tools, Saves, Config, Accounts)
        // P2 first-boot setup. Defaults keep existing installs unchanged (missing field = default).
        public bool SetupDone { get; set; } = true;                // false only when the settings file did not exist yet (fresh install)
        public List<string> HiddenWorlds { get; set; } = new List<string>();   // world keys not shown on the main menu
        public List<string> ChosenApps { get; set; } = null;        // AppDef ids shown in the Apps world (null = all available)
        public List<string> RecompLaunchers { get; set; } = null;   // recomps.json source types used (null = all)
        public string InputMode { get; set; } = "both";            // controller / mouse / both
        public string InstallMethod { get; set; } = "";             // emulators/tools: "links" (official pages) or "winget"; "" = not asked
        // N2/N3 (2026-11-30): interface settings; defaults = previous behaviour
        public int StartView { get; set; } = 0;                    // 0 main menu · 1 last world · 2 last console (shelf)
        public bool Clock12h { get; set; } = false;                // clock in the top bars: false = 24 h
        public bool ReducedMotion { get; set; } = false;           // shorter / fewer animations
        public int RepeatDelayMs { get; set; } = 400;
        public string PadGlyphs { get; set; } = "xbox";           // 1.5-11: button symbols in Lumen and the theme: "xbox" (A B X Y) or "playstation" (✕ ○ □ △)
        public bool SwapAB { get; set; } = false;                 // 1.3-2: Nintendo layout - B confirms, A goes back (Lumen, Playnite and all prompts)
        public bool HighContrast { get; set; } = false;           // 1.3-3: solid dim text, stronger lines/glass, opaque panels
        public bool LargeFocusRing { get; set; } = false;
        public bool SoundCues { get; set; } = false;
        public bool LaunchSplash { get; set; } = true;            // 1.4-9: cover + "Starting …" while a game boots
        public int AccentPreset { get; set; } = 0;                // 1.4-5: 0 blue · 1 violet · 2 teal · 3 green · 4 amber · 5 rose              // 1.3-7: focus tick per row type + "not possible" sounds also shown as a message         // 1.3-3: focus rings twice as thick, rows get an accent outline
        public int TextSize { get; set; } = 1;                     // 1.3-1: 0 small · 1 medium · 2 large · 3 extra large (separate from panel scale)              // 1.3-5: held direction repeats after this delay (150-1000 ms)
        public bool HideEmptyConsoles { get; set; } = true;        // console selection lists only systems with games
        public int ScreensaverStyle { get; set; } = 0;             // 0 artwork slideshow · 1 clock only · 2 black (screen dims)
        public bool FpsOverlay { get; set; } = false;              // N5 Dev: frame-rate readout top left
        public int CoverSize { get; set; } = 1;                    // shelf: 0 small · 1 medium · 2 large
        public List<string> PlaytimeWorlds { get; set; } = new List<string> { "pc", "emu", "recomp" };   // 4.0: worlds included in Dev → Check play time

        public class Profile
        {
            public string Name { get; set; } = "";
            public int MaxAge { get; set; } = 0;                   // 0 = all
            public List<Guid> Favorites { get; set; } = new List<Guid>();
        }

        internal static string Dir;
        private static HubSettings current;
        private static string FilePath => Path.Combine(Dir ?? "", "hub-einstellungen.json");

        public static HubSettings Current
        {
            get
            {
                if (current != null) return current;
                var corrupt = false;
                try { current = File.Exists(FilePath) ? new JavaScriptSerializer().Deserialize<HubSettings>(File.ReadAllText(FilePath)) : null; }
                catch (Exception e) { corrupt = true; ConsoleHubPlugin.Log.Warn(e, "Read settings"); }
                // 3.2: never silently overwrite an unreadable file (profiles/favourites) - keep a copy
                if (corrupt) { try { File.Copy(FilePath, FilePath + ".defekt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), true); } catch { } }
                if (current == null) { current = new HubSettings { SetupDone = corrupt || File.Exists(FilePath) }; Save(); }   // P2: only a missing file means "fresh install"
                if (current.Profiles == null || current.Profiles.Count == 0) current.Profiles = new List<Profile> { new Profile { Name = "Ich" } };
                return current;
            }
        }

        public static event Action Changed;

        public static void Save()
        {
            try
            {
                if (current == null || Dir == null) return;
                Directory.CreateDirectory(Dir);
                Store.WriteAtomic(FilePath, new JavaScriptSerializer().Serialize(current));
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Save settings"); }
            try { Changed?.Invoke(); } catch { }
        }

        public Profile ActiveProfileData => Profiles.Find(p => p.Name == ActiveProfile) ?? Profiles[0];
    }

    /// <summary>Small JSON file per topic in the data folder (per game: display, effects, mod profiles, duplicate decisions ...).</summary>
    internal static class Store
    {
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        public static T Load<T>(string name) where T : new()
        {
            var f = Path.Combine(HubSettings.Dir, name);
            try { if (File.Exists(f)) { var v = Json.Deserialize<T>(File.ReadAllText(f)); if (v != null) return v; } }
            catch (Exception e)
            {
                // R7: keep the unreadable file (the next Save would overwrite it with an empty default)
                ConsoleHubPlugin.Log.Warn(e, "Laden " + name);
                try { File.Copy(f, f + ".bad-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), true); } catch { }
            }
            return new T();
        }
        /// <summary>Write to a side file first, then replace - a crash in the middle of writing does not destroy the old file.</summary>
        private static readonly object writeLock = new object();
        internal static void WriteAtomic(string path, string text)
        {
            lock (writeLock)   // R7: concurrent saves of the same file shared one .tmp
            {
                var tmp = path + ".tmp";
                File.WriteAllText(tmp, text, System.Text.Encoding.UTF8);
                if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
            }
        }
        public static void Save<T>(string name, T data)
        {
            try { Directory.CreateDirectory(HubSettings.Dir); WriteAtomic(Path.Combine(HubSettings.Dir, name), Json.Serialize(data)); }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Saving " + name); }
        }
    }
}
