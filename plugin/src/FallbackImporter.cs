using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ConsoleHub
{
    /// <summary>
    /// Eigener Import über die offizielle API – wird benutzt, wenn Playnites internes Bibliotheks-Update
    /// blockiert ist (z. B. weil ein anderes Plugin auf eine Eingabe wartet). Verhält sich wie Playnites Scanner:
    /// gleiche Ordner, gleiche Dateiendungen, Mehrteiler (cue/bin, m3u, gdi) werden zusammengefasst.
    /// </summary>
    internal class FallbackImporter
    {
        private static readonly string[] Playlists = { "cue", "m3u", "gdi", "ccd", "toc" };
        private readonly IPlayniteAPI api;
        private readonly EmulationConfig cfg;
        private readonly Reporter rep;
        private readonly LibraryMaintenance maint;

        public FallbackImporter(IPlayniteAPI api, EmulationConfig cfg, Reporter rep, LibraryMaintenance maint)
        {
            this.api = api; this.cfg = cfg; this.rep = rep; this.maint = maint;
        }

        public int Import(IEnumerable<GameScannerConfig> scanners)
        {
            var db = api.Database;
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var g in db.Games.Where(x => x.Roms != null))
                foreach (var r in g.Roms)
                {
                    try { known.Add(Path.GetFullPath(api.ExpandGameVariables(g, r.Path ?? ""))); } catch { }
                }

            var imported = new List<Game>();
            foreach (var sc in scanners)
            {
                if (!Directory.Exists(sc.Directory)) continue;
                var exts = EmuInfo.ProfileExtensions(api, sc);
                if (exts.Count == 0) continue; // z. B. PS3-Ordnererkennung -> nur Playnite selbst
                var plat = db.Platforms[sc.OverridePlatformId];
                List<string> files;
                try
                {
                    files = Directory.EnumerateFiles(sc.Directory, "*", sc.ScanSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
                        .Where(f => exts.Contains(Ext(f)) && !Excluded(f)).Select(Path.GetFullPath).ToList();
                }
                catch (Exception e) { rep.Line("Folder not readable: " + sc.Directory + " – " + e.Message); continue; }

                // von Playlisten referenzierte Dateien nicht einzeln importieren
                var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var pl in files.Where(f => Playlists.Contains(Ext(f))))
                    foreach (var r in Referenced(pl)) referenced.Add(r);
                // Gleichnamige .bin/.img neben einer .cue ebenfalls überspringen
                foreach (var f in files.Where(f => Ext(f) == "bin" || Ext(f) == "img"))
                    if (File.Exists(Path.ChangeExtension(f, ".cue"))) referenced.Add(f);

                foreach (var f in files)
                {
                    if (known.Contains(f) || referenced.Contains(f)) continue;
                    var name = CleanName(f);
                    var meta = new GameMetadata
                    {
                        Name = name,
                        IsInstalled = true,
                        InstallDirectory = Path.GetDirectoryName(f),
                        Roms = new List<GameRom> { new GameRom(name, f) },
                        GameActions = new List<GameAction>
                        {
                            new GameAction { Type = GameActionType.Emulator, Name = name, IsPlayAction = true, EmulatorId = sc.EmulatorId, EmulatorProfileId = sc.EmulatorProfileId }
                        },
                        Platforms = plat == null ? null : new HashSet<MetadataProperty> { new MetadataIdProperty(plat.Id) }
                    };
                    var g = db.ImportGame(meta);
                    known.Add(f);
                    imported.Add(g);
                    rep.Line($"Imported (own scan): {name} [{plat?.Name}]");
                }
            }
            // Cover/Metadaten lädt die anschließende Bibliothekspflege (einmal pro Spiel)
            return imported.Count;
        }

        private bool Excluded(string f) => cfg.ExcludedDirectories.Any(x => f.IndexOf("\\" + x + "\\", StringComparison.OrdinalIgnoreCase) >= 0);

        private static string Ext(string f) => Path.GetExtension(f).TrimStart('.').ToLowerInvariant();

        private static IEnumerable<string> Referenced(string playlist)
        {
            var dir = Path.GetDirectoryName(playlist);
            string[] lines;
            try { lines = File.ReadAllLines(playlist); } catch { yield break; }
            var ext = Ext(playlist);
            foreach (var raw in lines)
            {
                var l = raw.Trim();
                string file = null;
                if (ext == "cue") { var m = Regex.Match(l, "^FILE\\s+\"(.+?)\"", RegexOptions.IgnoreCase); if (!m.Success) m = Regex.Match(l, "^FILE\\s+(\\S+)", RegexOptions.IgnoreCase); if (m.Success) file = m.Groups[1].Value; }
                else if (ext == "gdi") { var m = Regex.Match(l, "^\\d+\\s+\\d+\\s+\\d+\\s+\\d+\\s+(\"[^\"]+\"|\\S+)"); if (m.Success) file = m.Groups[1].Value.Trim('"'); }
                else if (ext == "m3u") { if (l.Length > 0 && !l.StartsWith("#")) file = l; }
                if (file == null) continue;
                string full;
                try { full = Path.GetFullPath(Path.Combine(dir, file)); } catch { continue; }
                yield return full;
            }
        }

        internal static string CleanName(string file)
        {
            var better = LibraryMaintenance.BetterName(Path.GetFileNameWithoutExtension(file), file);
            if (better != null && file.EndsWith(".rpx", StringComparison.OrdinalIgnoreCase)) return better;
            var n = Path.GetFileNameWithoutExtension(file);
            n = Regex.Replace(n, @"\s*[\(\[][^\)\]]*[\)\]]", "");
            n = Regex.Replace(n, @"\s+", " ").Trim();
            return LibraryMaintenance.BetterName(n, null) ?? n;
        }
    }

    internal static class EmuInfo
    {
        public static HashSet<string> ProfileExtensions(IPlayniteAPI api, GameScannerConfig s)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var emu = api.Database.Emulators[s.EmulatorId];
            if (emu == null) return set;
            var cp = emu.CustomProfiles?.FirstOrDefault(p => p.Id == s.EmulatorProfileId);
            if (cp?.ImageExtensions != null) { foreach (var x in cp.ImageExtensions) set.Add(x.TrimStart('.')); return set; }
            var bp = emu.BuiltinProfiles?.FirstOrDefault(p => p.Id == s.EmulatorProfileId);
            var def = api.Emulation.Emulators.FirstOrDefault(d => d.Id == emu.BuiltInConfigId);
            var dp = def?.Profiles?.FirstOrDefault(p => p.Name == bp?.BuiltInProfileName);
            if (dp?.ImageExtensions != null) foreach (var x in dp.ImageExtensions) if (!x.StartsWith("<") && x != "/") set.Add(x.TrimStart('.'));
            return set;
        }
    }
}
