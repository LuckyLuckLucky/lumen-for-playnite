using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ConsoleHub
{

    public class StatRestore
    {
        public Guid Id { get; set; }
        public ulong Playtime { get; set; }
        public ulong PlayCount { get; set; }
        public DateTime? LastActivity { get; set; }
    }

    internal class Reporter
    {
        private readonly string dir;
        private readonly object sync = new object();
        public Reporter(string dataDir)
        {
            dir = dataDir;
            Directory.CreateDirectory(dir);
        }

        public string LogFile => Path.Combine(dir, "konsolenhub.log");
        public string DataDir => dir;

        public void Line(string msg)
        {
            lock (sync)
            {
                try
                {
                    var fi = new FileInfo(LogFile);
                    // 4.0 S5h: rotate instead of delete - the previous 2 MB stay in konsolenhub.1.log
                    if (fi.Exists && fi.Length > 2 * 1024 * 1024) { File.Copy(LogFile, Path.Combine(dir, "konsolenhub.1.log"), true); fi.Delete(); }
                    File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine);
                }
                catch { }
            }
            ConsoleHubPlugin.Log.Info(msg);
        }

        /// <summary>Schreibt einen kompletten Status (Emulatoren, Scanner, emulierte Spiele) als Textdatei.</summary>
        public void Snapshot(IPlayniteAPI api, EmulationConfig cfg)
        {
            var db = api.Database;
            var lines = new List<string> { "=== Console Hub status " + DateTime.Now };
            lines.Add("--- Emulators");
            foreach (var e in db.Emulators.OrderBy(x => x.Name))
            {
                lines.Add($"{e.Name} | {e.InstallDir} | builtin={e.BuiltInConfigId} | Profile: " +
                          string.Join(", ", (e.AllProfiles ?? new List<Playnite.SDK.Models.EmulatorProfile>()).Select(p => p.Name)));
            }
            lines.Add("--- Scanner");
            foreach (var s in db.GameScanners.OrderBy(x => x.Name))
            {
                var emu = db.Emulators[s.EmulatorId];
                var plat = db.Platforms[s.OverridePlatformId];
                lines.Add($"{s.Name} | {s.Directory} | {emu?.Name}/{emu?.AllProfiles?.FirstOrDefault(p => p.Id == s.EmulatorProfileId)?.Name} | {plat?.Name} | global={s.InGlobalUpdate}");
            }
            lines.Add("--- Emulated games");
            foreach (var g in db.Games.Where(x => x.Roms != null && x.Roms.Count > 0).OrderBy(x => x.Name))
            {
                var act = g.GameActions?.FirstOrDefault(a => a.Type == Playnite.SDK.Models.GameActionType.Emulator);
                var emu = act == null ? null : db.Emulators[act.EmulatorId];
                lines.Add($"{g.Name} | {g.Id} | {string.Join(",", g.Platforms?.Select(p => p.Name) ?? new string[0])} | {emu?.Name} | installed={g.IsInstalled} | cover={(g.CoverImage != null)} | {g.Roms[0].Path}");
            }
            File.WriteAllLines(Path.Combine(dir, "status.txt"), lines);
            Line("Status written (" + lines.Count + " lines)");
        }
    }
}