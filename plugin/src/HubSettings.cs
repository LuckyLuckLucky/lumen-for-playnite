using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace ConsoleHub
{
    /// <summary>Einstellungen des Konsolen-Hubs (im Vollbild über "Einstellungen" änderbar), gespeichert als hub-einstellungen.json.</summary>
    public class HubSettings
    {
        public bool Debug { get; set; } = false;                  // 3.2: Diagnose-Kanal (Fokus-/Bildzeit-Probe) für scripts\dev; Testmodus: Spielstarts werden blockiert!
        public string DebugUntil { get; set; } = "";              // Debug gilt nur bis zu diesem Zeitpunkt (yyyy-MM-ddTHH:mm:ss), danach schaltet sich Lumen selbst auf normal zurück
        public bool Music { get; set; } = true;
        public int ScreensaverMinutes { get; set; } = 5;          // 0 = aus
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
        public int BackupVersions { get; set; } = 10;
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
        public List<string> PlaytimeWorlds { get; set; } = new List<string> { "pc", "emu", "recomp" };   // 4.0: worlds included in Dev → Check play time

        public class Profile
        {
            public string Name { get; set; } = "";
            public int MaxAge { get; set; } = 0;                   // 0 = alles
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
                // 3.2: eine unlesbare Datei nie still ueberschreiben (Profile/Favoriten) - Kopie behalten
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

    /// <summary>Kleine JSON-Datei je Thema im Datenordner (pro Spiel: Anzeige, Effekte, Mod-Profile, Duplikat-Entscheidungen ...).</summary>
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
        /// <summary>Erst in eine Nebendatei schreiben, dann ersetzen - ein Absturz mitten im Schreiben zerstoert die alte Datei nicht.</summary>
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
