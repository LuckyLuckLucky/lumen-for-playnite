using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ConsoleHub
{
    /// <summary>
    /// Finds installed mods in the game folder and switches them on/off - without deleting anything:
    ///  - BepInEx (Unity):       BepInEx\plugins\*            off = moved to BepInEx\plugins_aus\
    ///  - MelonLoader (Unity):   Mods\*.dll                   off = moved to Mods_aus\
    ///  - SMAPI (Stardew Valley): Mods\&lt;folder with manifest.json&gt;  off = folder name with "." in front (SMAPI ignores it that way)
    ///  - tModLoader/Terraria, Minecraft etc.: Mods\ or mods\ (files/folders)   off = moved to mods_aus\
    ///  - Bethesda plugins (Data\*.esp/.esl): off = extension ".aus" appended
    /// </summary>
    internal static class ModScanner
    {
        public class Mod { public string Name, Path, Kind; public bool Enabled; }

        private const string Off = "_aus";

        public static List<Mod> Scan(string gameDir)
        {
            var list = new List<Mod>();
            if (string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir)) return list;
            foreach (var root in Roots(gameDir))
            {
                // BepInEx
                var bep = Path.Combine(root, "BepInEx", "plugins");
                if (Directory.Exists(bep)) { AddMoved(list, bep, bep + Off, "BepInEx"); continue; }
                // SMAPI
                var mods = FirstDir(root, "Mods", "mods");
                if (mods != null && File.Exists(Path.Combine(root, "StardewModdingAPI.exe")))
                {
                    foreach (var d in Directory.GetDirectories(mods).Where(d => File.Exists(Path.Combine(d, "manifest.json")) || Path.GetFileName(d).StartsWith(".")))
                    {
                        var n = Path.GetFileName(d);
                        list.Add(new Mod { Name = n.TrimStart('.'), Path = d, Kind = "SMAPI", Enabled = !n.StartsWith(".") });
                    }
                    continue;
                }
                // MelonLoader
                if (mods != null && Directory.Exists(Path.Combine(root, "MelonLoader"))) { AddMoved(list, mods, mods + Off, "MelonLoader", "*.dll"); continue; }
                // general mods folder
                if (mods != null) AddMoved(list, mods, mods + Off, "Mods");
                // Bethesda plugins
                var data = Path.Combine(root, "Data");
                if (Directory.Exists(data) && Directory.GetFiles(data, "*.esm").Length > 0)
                    foreach (var f in Directory.GetFiles(data).Where(f => Regex(f)))
                    {
                        var on = !f.EndsWith(".aus", StringComparison.OrdinalIgnoreCase);
                        var name = Path.GetFileName(on ? f : f.Substring(0, f.Length - 4));
                        list.Add(new Mod { Name = name, Path = f, Kind = "Plugin", Enabled = on });
                    }
            }
            return list.GroupBy(m => m.Name + "|" + m.Kind).Select(g => g.First()).OrderBy(m => m.Name).ToList();
        }

        private static bool Regex(string f)
        {
            var l = f.ToLowerInvariant();
            if (l.EndsWith(".aus")) l = l.Substring(0, l.Length - 4);
            return l.EndsWith(".esp") || l.EndsWith(".esl");
        }

        /// <summary>Game folder itself and one level below (copies are often nested).</summary>
        private static IEnumerable<string> Roots(string dir)
        {
            yield return dir;
            string[] subs;
            try { subs = Directory.GetDirectories(dir); } catch { yield break; }
            foreach (var s in subs.Take(30)) yield return s;
        }

        private static string FirstDir(string root, params string[] names) =>
            names.Select(n => Path.Combine(root, n)).FirstOrDefault(Directory.Exists);

        private static void AddMoved(List<Mod> list, string on, string off, string kind, string pattern = "*")
        {
            foreach (var (dir, enabled) in new[] { (on, true), (off, false) })
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var e in Directory.GetFileSystemEntries(dir, pattern))
                {
                    var n = Path.GetFileName(e);
                    if (n.StartsWith("_") || n.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    list.Add(new Mod { Name = Path.GetFileNameWithoutExtension(n), Path = e, Kind = kind, Enabled = enabled });
                }
            }
        }

        /// <summary>Switch a mod on or off. Returns the new state (the old one on error).</summary>
        public static bool Toggle(Mod m)
        {
            try
            {
                var parent = Path.GetDirectoryName(m.Path);
                var name = Path.GetFileName(m.Path);
                string target;
                if (m.Kind == "SMAPI") target = Path.Combine(parent, m.Enabled ? "." + name : name.TrimStart('.'));
                else if (m.Kind == "Plugin") target = m.Enabled ? m.Path + ".aus" : m.Path.Substring(0, m.Path.Length - 4);
                else
                {
                    var otherDir = m.Enabled ? parent + Off : parent.Substring(0, parent.Length - Off.Length);
                    Directory.CreateDirectory(otherDir);
                    target = Path.Combine(otherDir, name);
                }
                if (Directory.Exists(m.Path)) Directory.Move(m.Path, target); else File.Move(m.Path, target);
                m.Path = target; m.Enabled = !m.Enabled;
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Mod toggle: " + m.Path); Toast.Info(L.T("Mod could not be switched"), e.Message, ""); }   // 1.2: was silent
            return m.Enabled;
        }
    }
}
