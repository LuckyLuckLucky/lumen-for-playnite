using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace ConsoleHub
{
    /// <summary>
    /// C1 – Save backup after every game, with versions (target: Dropbox folder from the settings).
    ///  - PC games: Ludusavi (C:\Emulation\Tools\Ludusavi, database with save locations of thousands of games)
    ///  - standalone games: additionally the saves of the Steam emulators (GSE/Goldberg/CODEX/RUNE/OnlineFix)
    ///  - emulator games: the emulator's save folder + saves next to the ROM
    /// </summary>
    internal class SaveBackup
    {
        public static string Ludusavi => LumenPaths.Tool("Ludusavi", "ludusavi.exe");
        private readonly IPlayniteAPI api; private readonly Reporter rep;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        private static readonly object busy = new object();
        public static SaveBackup Current;

        public SaveBackup(IPlayniteAPI api, Reporter rep) { this.api = api; this.rep = rep; Current = this; }

        private static string Root => LumenPaths.Saves;

        // save locations per emulator (folder name under C:\Emulation\Emulators or emulator name) - relative to the emulator or absolute
        private static readonly Dictionary<string, string[]> EmuSaves = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "Dolphin", new[] { @"User\GC", @"User\Wii\title", @"User\StateSaves", @"%APPDATA%\Dolphin Emulator\GC", @"%USERPROFILE%\Documents\Dolphin Emulator\GC", @"%USERPROFILE%\Documents\Dolphin Emulator\Wii\title" } },
            { "PCSX2", new[] { "memcards", "sstates", @"%USERPROFILE%\Documents\PCSX2\memcards", @"%USERPROFILE%\Documents\PCSX2\sstates" } },
            { "DuckStation", new[] { "memcards", "savestates", @"%USERPROFILE%\Documents\DuckStation\memcards", @"%USERPROFILE%\Documents\DuckStation\savestates" } },
            { "PPSSPP", new[] { @"memstick\PSP\SAVEDATA", @"memstick\PSP\PPSSPP_STATE", @"%USERPROFILE%\Documents\PPSSPP\PSP\SAVEDATA" } },
            { "Cemu", new[] { @"portable\mlc01\usr\save", @"mlc01\usr\save" } },
            { "Ryujinx", new[] { @"portable\bis\user\save", @"%APPDATA%\Ryujinx\bis\user\save" } },
            { "RPCS3", new[] { @"dev_hdd0\home\00000001\savedata" } },
            { "Azahar", new[] { @"user\sdmc\Nintendo 3DS", @"%APPDATA%\Azahar\sdmc\Nintendo 3DS" } },
            { "Vita3K", new[] { @"ux0\user\00\savedata", @"%APPDATA%\Vita3K\Vita3K\ux0\user\00\savedata" } },
            { "XeniaCanary", new[] { "content" } },
            { "shadPS4", new[] { @"user\savedata" } },
            { "Flycast", new[] { @"data" } },
            { "RetroArch", new[] { "saves", "states" } },
        };

        /// <summary>After the game (in the background).</summary>
        public void AfterGame(Game g)
        {
            if (!HubSettings.Current.SaveBackup || g == null || string.IsNullOrWhiteSpace(Root)) return;
            System.Threading.Tasks.Task.Run(() =>
            {
                lock (busy)
                {
                    try { Backup(g); } catch (Exception e) { rep.Line($"Save backup {g.Name}: {e.Message}"); }
                }
            });
        }

        private void Backup(Game g)
        {
            var emu = g.GameActions?.FirstOrDefault(a => a.Type == GameActionType.Emulator);
            if (emu != null) { BackupEmulator(g, emu); return; }
            var title = LudusaviTitle(g);
            if (title != null)
            {
                var keep = Math.Max(2, HubSettings.Current.BackupVersions);
                var r = Run($"backup --force --api --format zip --full-limit 2 --differential-limit {Math.Max(0, keep / 2 - 1)} --path \"{Path.Combine(Root, "PC")}\" \"{title}\"", 300);
                rep.Line($"Save backed up (Ludusavi): {g.Name} -> {title}{(r == null ? " (failed)" : "")}");
            }
            // standalone games: Steam emulator saves in addition
            var appid = LocalAchievements.AppIdOf(g.Id);
            if (g.PluginId == Guid.Empty && appid != null)
            {
                var appdata = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                var pub = Environment.GetEnvironmentVariable("PUBLIC") ?? @"C:\Users\Public";
                var dirs = new[] { Path.Combine(appdata, "GSE Saves", appid), Path.Combine(appdata, "Goldberg SteamEmu Saves", appid), Path.Combine(pub, @"Documents\Steam\CODEX", appid),
                                   Path.Combine(pub, @"Documents\Steam\RUNE", appid), Path.Combine(pub, @"Documents\OnlineFix", appid), Path.Combine(appdata, @"Steam\CODEX", appid) }.Where(Directory.Exists).ToList();
                if (dirs.Count > 0) Zip(Path.Combine(Root, "Eigenständig", Safe(g.Name)), g.Name, dirs, new List<string>());
            }
        }

        private void BackupEmulator(Game g, GameAction act)
        {
            var em = act.EmulatorId != Guid.Empty ? api.Database.Emulators[act.EmulatorId] : null;
            var emuDir = em?.InstallDir;
            try { if (emuDir != null) emuDir = api.ExpandGameVariables(g, emuDir); } catch { }
            var key = EmuSaves.Keys.FirstOrDefault(k => (em?.Name ?? "").IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0 || (emuDir ?? "").IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0);
            var dirs = new List<string>();
            if (key != null)
                foreach (var rel in EmuSaves[key])
                {
                    var p = Environment.ExpandEnvironmentVariables(rel);
                    if (!Path.IsPathRooted(p)) { if (emuDir == null) continue; p = Path.Combine(emuDir, p); }
                    if (Directory.Exists(p) && DirSize(p) < 800L * 1024 * 1024) dirs.Add(p);
                }
            // saves next to the ROM (mGBA, melonDS, RetroArch cores ...)
            var files = new List<string>();
            foreach (var rom in g.Roms ?? new System.Collections.ObjectModel.ObservableCollection<GameRom>())
            {
                string path = rom.Path; try { path = api.ExpandGameVariables(g, rom.Path); } catch { }
                if (string.IsNullOrEmpty(path)) continue;
                var dir = Path.GetDirectoryName(path); var bn = Path.GetFileNameWithoutExtension(path);
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.GetFiles(dir, bn + ".*").Where(f => new[] { ".sav", ".srm", ".dsv", ".sa1", ".eep", ".fla", ".mcr", ".ss0", ".ss1", ".state" }.Contains(Path.GetExtension(f).ToLowerInvariant()) || Path.GetExtension(f).StartsWith(".ss", StringComparison.OrdinalIgnoreCase)))
                    files.Add(f);
            }
            if (dirs.Count == 0 && files.Count == 0) return;
            Zip(Path.Combine(Root, "Emulatoren", key ?? Safe(em?.Name ?? "Emulator")), g.Name, dirs, files);
        }

        private void Zip(string targetDir, string game, List<string> dirs, List<string> files)
        {
            Directory.CreateDirectory(targetDir);
            var zip = Path.Combine(targetDir, $"{DateTime.Now:yyyy-MM-dd_HH-mm}_{Safe(game)}.zip");
            var tmp = zip + ".part";
            var skipped = 0;   // N12: unreadable (locked) files - an incomplete backup must not prune complete ones
            using (var fs = new FileStream(tmp, FileMode.Create))
            using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                var manifest = new StringBuilder();
                int i = 0;
                foreach (var d in dirs)
                {
                    var prefix = $"ordner{i++}/";
                    manifest.AppendLine(prefix + "\t" + d);
                    foreach (var f in Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories))
                        try { z.CreateEntryFromFile(f, prefix + f.Substring(d.Length).TrimStart('\\').Replace('\\', '/'), CompressionLevel.Optimal); } catch { skipped++; }
                }
                foreach (var f in files) { manifest.AppendLine("datei/" + Path.GetFileName(f) + "\t" + f); try { z.CreateEntryFromFile(f, "datei/" + Path.GetFileName(f)); } catch { skipped++; } }
                var e = z.CreateEntry("_herkunft.txt");
                using (var w = new StreamWriter(e.Open(), Encoding.UTF8)) w.Write(manifest.ToString());
            }
            if (File.Exists(zip)) File.Replace(tmp, zip, null);   // 1.2: one step - no gap where neither file exists
            else File.Move(tmp, zip);
            // clean up older versions (per game)
            var mine = Directory.GetFiles(targetDir, "*_" + Safe(game) + ".zip").OrderByDescending(f => f).ToList();
            if (skipped == 0) foreach (var old in mine.Skip(Math.Max(1, HubSettings.Current.BackupVersions))) try { File.Delete(old); } catch { }
            else rep.Line($"Save backup incomplete: {skipped} files skipped (locked?) - older versions kept");
            rep.Line($"Save backed up: {game} -> {zip}");
        }

        // ---------- Restore ----------
        public class Version { public string Label, Id, Zip, Title; public DateTime When; }

        public List<Version> Versions(Game g)
        {
            var r = new List<Version>();
            if (string.IsNullOrWhiteSpace(Root)) return r;
            foreach (var d in new[] { "Emulatoren", "Eigenständig" }.Select(x => Path.Combine(Root, x)).Where(Directory.Exists))
                foreach (var z in Directory.GetFiles(d, "*_" + Safe(g.Name) + ".zip", SearchOption.AllDirectories))
                    r.Add(new Version { Zip = z, When = File.GetLastWriteTime(z), Label = (z.Contains("Emulatoren") ? "Emulator" : "Steam-Emulator") });
            if (g.GameActions?.Any(a => a.Type == GameActionType.Emulator) != true)
            {
                var title = LudusaviTitle(g);
                var txt = title == null ? null : Run($"backups --api --path \"{Path.Combine(Root, "PC")}\" \"{title}\"", 60);
                var games = (json.DeserializeObject(txt ?? "{}") as Dictionary<string, object>)?["games"] as Dictionary<string, object>;
                if (games != null && games.TryGetValue(title, out var gv) && (gv as Dictionary<string, object>)?["backups"] is IEnumerable list)
                    foreach (var b in list.OfType<Dictionary<string, object>>())
                        r.Add(new Version { Title = title, Id = b["name"] as string, When = DateTime.TryParse(Convert.ToString(b["when"]), out var w) ? w : DateTime.MinValue, Label = "Ludusavi" });
            }
            return r.OrderByDescending(v => v.When).ToList();
        }

        public bool Restore(Game g, Version v)
        {
            lock (busy)
            {
                try
                {
                    if (v.Zip != null)
                    {
                        using (var z = ZipFile.OpenRead(v.Zip))
                        {
                            var map = new Dictionary<string, string>();
                            var m = z.GetEntry("_herkunft.txt");
                            using (var rd = new StreamReader(m.Open())) foreach (var l in rd.ReadToEnd().Split('\n')) { var p = l.TrimEnd('\r').Split('\t'); if (p.Length == 2) map[p[0]] = p[1]; }
                            // back up the current state first
                            Zip(Path.Combine(Root, "Vor-Wiederherstellung"), g.Name, map.Where(x => x.Key.StartsWith("ordner")).Select(x => x.Value).Where(Directory.Exists).ToList(), map.Where(x => x.Key.StartsWith("datei/")).Select(x => x.Value).Where(File.Exists).ToList());
                            foreach (var e in z.Entries)
                            {
                                if (e.FullName == "_herkunft.txt" || e.FullName.EndsWith("/")) continue;
                                string target = null;
                                if (e.FullName.StartsWith("datei/")) map.TryGetValue(e.FullName, out target);
                                else { var slash = e.FullName.IndexOf('/'); if (slash > 0 && map.TryGetValue(e.FullName.Substring(0, slash + 1), out var root)) target = Path.Combine(root, e.FullName.Substring(slash + 1).Replace('/', '\\')); }
                                if (target == null) continue;
                                // 3.2: write only inside the backed-up folder (no "..\" from a manipulated archive)
                                if (!e.FullName.StartsWith("datei/"))
                                {
                                    var slash2 = e.FullName.IndexOf('/'); var baseDir = Path.GetFullPath(map[e.FullName.Substring(0, slash2 + 1)]).TrimEnd('\\') + "\\";
                                    if (!Path.GetFullPath(target).StartsWith(baseDir, StringComparison.OrdinalIgnoreCase)) { rep.Line("Restore: entry outside the folder skipped: " + e.FullName); continue; }
                                }
                                Directory.CreateDirectory(Path.GetDirectoryName(target));
                                e.ExtractToFile(target, true);
                            }
                        }
                    }
                    else if (Run($"backup --force --api --format zip --path \"{Path.Combine(Root, "Vor-Wiederherstellung", "PC")}\" \"{v.Title}\"", 300) == null) { rep.Line("Restore aborted: current state could not be backed up first"); return false; }
                    else if (Run($"restore --force --api --path \"{Path.Combine(Root, "PC")}\" --backup \"{v.Id}\" \"{v.Title}\"", 300) == null) return false;
                    rep.Line($"Save restored: {g.Name} ({v.When:dd.MM.yyyy HH:mm})");
                    return true;
                }
                catch (Exception e) { rep.Line($"Restore failed {g.Name}: {e.Message}"); return false; }
            }
        }

        public void ShowRestore(Game g)
        {
            var vs = Versions(g);
            if (vs.Count == 0) { HubOverlay.Show(L.T("Saves"), new[] { new OverlayItem { Icon = "\uE946", Text = L.T("No backup yet"), Sub = L.T("Backups are made automatically after every play session.") } }, OverlayLayout.Center); return; }
            var items = vs.Select(v =>
            {
                var vv = v;
                return new OverlayItem
                {
                    Icon = "\uE777", Text = v.When.ToString("dddd, dd.MM.yyyy  HH:mm", HubOverlay.De), Value = v.Label, Confirm = true,
                    Sub = L.T("Restore – the current state is backed up first"),
                    Invoke = () =>
                    {
                        HubOverlay.Close();
                        System.Threading.Tasks.Task.Run(() =>
                        {
                            var ok = Restore(g, vv);
                            Toast.Info(ok ? L.T("Save restored") : L.T("Restore failed"), $"{g.Name} · {vv.When:dd.MM.yyyy HH:mm}", ok ? "\uE73E" : "\uE783");
                        });
                    }
                };
            }).ToList();
            HubOverlay.Show(L.T("Saves: ") + g.Name, items, OverlayLayout.Center, L.T($"{vs.Count} versions in {Root}"));
        }

        // ---------- Helpers ----------
        private string LudusaviTitle(Game g)
        {
            if (!File.Exists(Ludusavi)) return null;
            string arg = null;
            if (g.PluginId == Guid.Parse("cb91dfc9-b977-43bf-8e70-55f46e410fab") && long.TryParse(g.GameId, out _)) arg = "--steam-id " + g.GameId;
            else if (LocalAchievements.AppIdOf(g.Id) is string aid) arg = "--steam-id " + aid;
            var txt = Run($"find --api {arg ?? "--normalized"} \"{g.Name.Replace("\"", "")}\"", 60);
            if (txt == null && arg != null) txt = Run($"find --api --normalized \"{g.Name.Replace("\"", "")}\"", 60);
            var games = (json.DeserializeObject(txt ?? "{}") as Dictionary<string, object>)?["games"] as Dictionary<string, object>;
            return games?.Keys.FirstOrDefault();
        }

        private static string Run(string args, int timeoutSec)
        {
            try
            {
                var psi = new ProcessStartInfo(Ludusavi, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
                using (var p = Process.Start(psi))
                {
                    var outTask = p.StandardOutput.ReadToEndAsync(); p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(timeoutSec * 1000)) { try { p.Kill(); } catch { } return null; }
                    return p.ExitCode == 0 ? outTask.Result : null;
                }
            }
            catch { return null; }
        }

        private static long DirSize(string d) { try { return Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length); } catch { return long.MaxValue; } }
        internal static string Safe(string n) => string.Concat((n ?? "").Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == '_' ? ' ' : c)).Trim();
    }
}
