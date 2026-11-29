using System;
using System.Collections.Generic;
using System.IO;

namespace ConsoleHub
{
    /// <summary>
    /// P1 (public release): the one place for Lumen's own folders. Everything lives under one Lumen folder
    /// (HubSettings.LumenFolder, default C:\Lumen) with the sub folders Emulators / Models / Music / Tools / Saves / Config
    /// and accounts.json; each can be overridden in HubSettings.Folders.
    /// Migration: an existing install that already has C:\Emulation (Konten.json, Modelle or Musik) keeps it as its Lumen folder
    /// with the old German sub folder names (LegacyFolderNames) – nothing changes visibly. Its config files are copied once
    /// into &lt;Lumen&gt;\Config so the shipped templates can become generic.
    /// Config templates may use %LUMEN% (the Lumen folder) and the usual %APPDATA% / %LOCALAPPDATA% / %USERPROFILE%.
    /// </summary>
    internal static class LumenPaths
    {
        public const string DefaultBase = @"C:\Lumen";
        private const string LegacyBase = @"C:\Emulation";
        internal static string PluginDir;   // shipped templates (emulation.json, formats.json, localgames.json, recomps.json)
        private static readonly string[] ConfigNames = { "emulation.json", "formats.json", "localgames.json", "recomps.json" };

        private static HubSettings S => HubSettings.Current;
        private static bool Legacy => S.LegacyFolderNames;

        public static string Base => string.IsNullOrWhiteSpace(S.LumenFolder) ? DefaultBase : S.LumenFolder;
        public static bool BaseExists => Directory.Exists(Base);

        private static string Sub(string key, string name, string legacyName)
        {
            if (S.Folders != null && S.Folders.TryGetValue(key, out var o) && !string.IsNullOrWhiteSpace(o)) return Expand(o);
            return Path.Combine(Base, Legacy ? legacyName : name);
        }
        public static string Emulators => Sub("Emulators", "Emulators", "Emulators");
        public static string Models => Sub("Models", "Models", "Modelle");
        public static string Music => Sub("Music", "Music", "Musik");
        public static string Tools => Sub("Tools", "Tools", "Tools");
        public static string Config => Sub("Config", "Config", "Config");
        public static string Bios => Sub("Bios", "BIOS", "BIOS");   // P2b: the user's own BIOS / firmware files (never shipped or downloaded)
        public static string Saves => string.IsNullOrWhiteSpace(S.BackupPath) ? Sub("Saves", "Saves", "Saves") : Expand(S.BackupPath);

        /// <summary>Own keys file: accounts.json; an old Konten.json next to it is still read.</summary>
        public static string AccountsFile
        {
            get
            {
                if (S.Folders != null && S.Folders.TryGetValue("Accounts", out var o) && !string.IsNullOrWhiteSpace(o)) return Expand(o);
                var en = Path.Combine(Base, "accounts.json"); var de = Path.Combine(Base, "Konten.json");
                return Legacy || (!File.Exists(en) && File.Exists(de)) ? de : en;
            }
        }

        public static string Tool(params string[] parts) { var p = new List<string> { Tools }; p.AddRange(parts); return Path.Combine(p.ToArray()); }

        /// <summary>%LUMEN% + environment variables.</summary>
        public static string Expand(string p) => string.IsNullOrEmpty(p) ? p
            : Environment.ExpandEnvironmentVariables(p.Replace("%LUMEN%", Base).Replace("%lumen%", Base));

        /// <summary>The user's copy in &lt;Lumen&gt;\Config if present, else the shipped template.</summary>
        public static string ConfigFile(string name)
        {
            try { var own = Path.Combine(Config, name); if (File.Exists(own)) return own; } catch { }
            return Path.Combine(PluginDir ?? "", name);
        }

        /// <summary>Config text with %LUMEN% replaced (JSON-escaped), ready for the deserializer.</summary>
        public static string ReadConfig(string name) => ExpandJson(File.ReadAllText(ConfigFile(name)));
        public static string ExpandJson(string json) => json?.Replace("%LUMEN%", Base.Replace(@"\", @"\\"));

        /// <summary>Startup: pick the Lumen folder once (migration rule above). Never creates folders for a fresh install.</summary>
        public static void Init(Reporter rep)
        {
            var s = S;
            if (string.IsNullOrWhiteSpace(s.LumenFolder))
            {
                // only an existing install (settings file already there) migrates; a fresh install (another Windows user too) starts clean
                var legacy = s.SetupDone && File.Exists(Path.Combine(LegacyBase, "Konten.json")) || s.SetupDone && (Directory.Exists(Path.Combine(LegacyBase, "Modelle")) || Directory.Exists(Path.Combine(LegacyBase, "Musik")));
                s.LumenFolder = legacy ? LegacyBase : DefaultBase;
                s.LegacyFolderNames = legacy;
                HubSettings.Save();
                rep?.Line($"Lumen folder: {s.LumenFolder}{(legacy ? " (existing install, old folder names)" : "")}");
            }
            if (s.LegacyFolderNames)
                foreach (var n in ConfigNames)
                    try
                    {
                        var own = Path.Combine(Config, n); var tpl = Path.Combine(PluginDir ?? "", n);
                        if (!File.Exists(own) && File.Exists(tpl)) { Directory.CreateDirectory(Config); File.Copy(tpl, own); rep?.Line("Config copied to the Lumen folder: " + n); }
                    }
                    catch (Exception e) { rep?.Line($"Config copy failed ({n}): {e.Message}"); }
        }
    }
}
