using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace ConsoleHub
{
    /// <summary>
    /// Covers for emulator games from the libretro thumbnail collection (no account, names = No-Intro/Redump file names –
    /// like Boxshelf does it). Kicks in when a game has no cover or the cover file is missing.
    /// Additionally: title image (Named_Titles) as background if there is none.
    /// </summary>
    internal class CoverFinder
    {
        private static readonly Dictionary<string, string> Systems = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Nintendo Game Boy", "Nintendo - Game Boy" }, { "Nintendo Game Boy Color", "Nintendo - Game Boy Color" },
            { "Nintendo Game Boy Advance", "Nintendo - Game Boy Advance" }, { "Nintendo DS", "Nintendo - Nintendo DS" },
            { "Nintendo 3DS", "Nintendo - Nintendo 3DS" }, { "Nintendo NES", "Nintendo - Nintendo Entertainment System" },
            { "Nintendo Entertainment System", "Nintendo - Nintendo Entertainment System" }, { "Nintendo SNES", "Nintendo - Super Nintendo Entertainment System" },
            { "Super Nintendo Entertainment System", "Nintendo - Super Nintendo Entertainment System" }, { "Nintendo 64", "Nintendo - Nintendo 64" },
            { "Nintendo GameCube", "Nintendo - GameCube" }, { "Nintendo Wii", "Nintendo - Wii" }, { "Nintendo Virtual Boy", "Nintendo - Virtual Boy" },
            { "Sega Mega Drive/Genesis", "Sega - Mega Drive - Genesis" }, { "Sega Genesis", "Sega - Mega Drive - Genesis" }, { "Sega Mega Drive", "Sega - Mega Drive - Genesis" },
            { "Sega Master System", "Sega - Master System - Mark III" }, { "Sega Game Gear", "Sega - Game Gear" }, { "Sega Saturn", "Sega - Saturn" },
            { "Sega Dreamcast", "Sega - Dreamcast" }, { "Sega CD", "Sega - Mega-CD - Sega CD" }, { "Sega 32X", "Sega - 32X" },
            { "Sony PlayStation", "Sony - PlayStation" }, { "Sony PlayStation 2", "Sony - PlayStation 2" }, { "Sony PSP", "Sony - PlayStation Portable" },
            { "Atari 2600", "Atari - 2600" }, { "Atari 7800", "Atari - 7800" }, { "Atari Lynx", "Atari - Lynx" }, { "Atari Jaguar", "Atari - Jaguar" },
            { "NEC TurboGrafx 16", "NEC - PC Engine - TurboGrafx 16" }, { "NEC PC Engine", "NEC - PC Engine - TurboGrafx 16" },
            { "SNK Neo Geo Pocket Color", "SNK - Neo Geo Pocket Color" }, { "Bandai WonderSwan", "Bandai - WonderSwan" },
            { "Commodore 64", "Commodore - 64" }, { "Microsoft MSX", "Microsoft - MSX" }, { "Mattel Intellivision", "Mattel - Intellivision" },
        };

        private readonly IPlayniteAPI api; private readonly Reporter rep;
        public CoverFinder(IPlayniteAPI api, Reporter rep) { this.api = api; this.rep = rep; }

        /// <summary>N6: "game id|kind" -> last failed lookup; misses are retried after 7 days only (each boot fetched them again).</summary>
        public class Misses { public Dictionary<string, DateTime> Tried { get; set; } = new Dictionary<string, DateTime>(); }

        public void Run()
        {
            int n = 0;
            var misses = Store.Load<Misses>("cover-misses.json"); var missesChanged = false;
            Func<Game, string, bool> recent = (g, k) => misses.Tried.TryGetValue(g.Id + "|" + k, out var d) && (DateTime.Now - d).TotalDays < 7;
            foreach (var g in api.Database.Games.Where(x => !x.Hidden && x.GameActions != null && x.GameActions.Any(a => a.Type == GameActionType.Emulator)).ToList())
            {
                var needCover = !FileOk(g.CoverImage) && !recent(g, "c"); var needBg = !FileOk(g.BackgroundImage) && !recent(g, "b");
                if (!needCover && !needBg) continue;
                var sys = g.Platforms?.Select(p => Systems.TryGetValue(p.Name ?? "", out var s) ? s : null).FirstOrDefault(s => s != null);
                if (sys == null) continue;
                var names = Candidates(g).ToList();
                var done = new List<string>();
                if (needCover) { var f = Fetch(sys, "Named_Boxarts", names, g.Id); if (f != null) { g.CoverImage = f; done.Add("Cover"); } else { misses.Tried[g.Id + "|c"] = DateTime.Now; missesChanged = true; } }
                if (needBg) { var f = Fetch(sys, "Named_Titles", names, g.Id); if (f != null) { g.BackgroundImage = f; done.Add(L.T("Background")); } else { misses.Tried[g.Id + "|b"] = DateTime.Now; missesChanged = true; } }
                if (done.Count == 0) continue;
                api.Database.Games.Update(g); n++;
                rep.Line($"libretro images added: {g.Name}: {string.Join(", ", done)}");
            }
            if (missesChanged) Store.Save("cover-misses.json", misses);
            if (n > 0) rep.Line($"Cover search (libretro): {n} games updated");
        }

        /// <summary>No-Intro name from the ROM file, otherwise the game name.</summary>
        private IEnumerable<string> Candidates(Game g)
        {
            foreach (var r in g.Roms ?? Enumerable.Empty<GameRom>())
            {
                var p = r.Path ?? ""; try { p = api.ExpandGameVariables(g, p); } catch { }
                var n = Path.GetFileNameWithoutExtension(p);
                if (!string.IsNullOrEmpty(n)) { yield return n; yield return Regex.Replace(n, @"\s*\((Rev|v)\s*[\d.]+\)", ""); }
            }
            if (!string.IsNullOrEmpty(g.Name)) yield return g.Name;
        }

        private string Fetch(string sys, string kind, List<string> names, Guid id)
        {
            foreach (var name in names.Distinct())
            {
                var safe = Regex.Replace(name, @"[&\*/:`<>\?\\\|""]", "_");
                var url = "https://thumbnails.libretro.com/" + Uri.EscapeDataString(sys) + "/" + kind + "/" + Uri.EscapeDataString(safe) + ".png";
                var tmp = Path.Combine(Path.GetTempPath(), "consolehub_" + Guid.NewGuid() + ".png");
                try
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    using (var wc = new TimedWebClient()) wc.DownloadFile(url, tmp);
                    if (new FileInfo(tmp).Length < 2048) continue;
                    return api.Database.AddFile(tmp, id);
                }
                catch { }
                finally { try { File.Delete(tmp); } catch { } }
            }
            return null;
        }

        /// <summary>libretro system of a game (or null).</summary>
        internal static string SystemOf(Game g) => g.Platforms?.Select(p => Systems.TryGetValue(p.Name ?? "", out var s) ? s : null).FirstOrDefault(s => s != null);

        /// <summary>Load an image (Named_Boxarts / Named_Titles / Named_Snaps) as a file – for the image trailer.</summary>
        internal string DownloadTo(Game g, string kind, string target)
        {
            var sys = SystemOf(g); if (sys == null) return null;
            foreach (var name in Candidates(g).Distinct())
            {
                var safe = Regex.Replace(name, @"[&\*/:`<>\?\\\|""]", "_");
                var url = "https://thumbnails.libretro.com/" + Uri.EscapeDataString(sys) + "/" + kind + "/" + Uri.EscapeDataString(safe) + ".png";
                try
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    using (var wc = new TimedWebClient()) wc.DownloadFile(url, target);
                    if (new FileInfo(target).Length > 2048) return target;
                }
                catch { }
            }
            try { File.Delete(target); } catch { }
            return null;
        }

        private bool FileOk(string p)
        {
            if (string.IsNullOrEmpty(p)) return false;
            try { return File.Exists(api.Database.GetFullFilePath(p)); } catch { return false; }
        }
    }
}
