using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace ConsoleHub
{
    /// <summary>
    /// 1.3 (L-1): Status v2 numbers. Computed off the UI thread (≈25 000 file checks), cached, refreshed after the pipeline and when the
    /// Status page opens while stale. Per item: have / unavailable (every source answered "none") / still to try, plus the game list
    /// behind each number with the reason.
    /// </summary>
    internal static class HubStatus
    {
        internal class Miss { public string Name, Reason, Console; public bool Unavailable; }
        internal class Row { public string Key; public int Have, Unavailable, Total; public List<Miss> Missing = new List<Miss>(); public string Note; }
        internal class Snapshot { public DateTime When; public int Games; public List<Row> Rows = new List<Row>(); public Row Models, Cases, Music; public List<HealthCheck.Finding> Health; public List<BiosCheck.Result> Bios; }

        private static Snapshot cur;
        private static volatile bool stale = true;
        private static int computing;
        internal static Snapshot Current => cur;
        internal static bool Stale => stale;
        /// <summary>A pipeline step changed data - numbers are recomputed on the next Status open or at the pipeline end.</summary>
        internal static void Invalidate() => stale = true;

        /// <summary>Compute now on a worker thread; done (on the UI thread) gets the new snapshot. Never two at once.</summary>
        internal static void RefreshAsync(Action<Snapshot> done = null)
        {
            if (System.Threading.Interlocked.Exchange(ref computing, 1) == 1) return;
            Task.Run(() =>
            {
                try { Compute(); }
                catch (Exception e) { HubPanels.Rep?.Line("Status counts failed: " + e.Message); }
                finally { System.Threading.Interlocked.Exchange(ref computing, 0); }
                if (done != null && cur != null) System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => done(cur)));
            });
        }

        /// <summary>Synchronous (call from a background thread only).</summary>
        internal static void Compute()
        {
            var api = GameMedia.Api;
            if (api == null) return;
            stale = false;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var games = api.Database.Games.Where(g => g.IsInstalled && !g.Hidden && !(g.Platforms?.Any(p => p.Name == "Apps") ?? false)).ToList();
            var data = MoreData.DataDir ?? "";
            var clips = TrailerSlideshow.Generated(data);
            var ttbMiss = Ids(Path.Combine(data, "ttb-misses.txt"), '|');
            var descMiss = Ids(Path.Combine(data, "igdb-desc-misses.txt"), '|');
            var achNone = Ids(Path.Combine(data, "achievements-none.txt"), '|');
            var achMissing = new Dictionary<string, string>();
            try { foreach (var l in File.ReadAllLines(Path.Combine(data, "achievements-missing.tsv"))) { var p = l.Split('\t'); if (p.Length >= 3 && !l.StartsWith("#")) achMissing[p[1]] = p[2]; } } catch { }
            var hasIgdb = Accounts.Load().HasIgdb;

            var s = new Snapshot { When = DateTime.Now, Games = games.Count };
            Row R(string key, Func<Game, bool> have, Func<Game, Miss> why)
            {
                var r = new Row { Key = key, Total = games.Count };
                foreach (var g in games)
                {
                    bool ok; try { ok = have(g); } catch { ok = false; }
                    if (ok) { r.Have++; continue; }
                    var m = why(g); m.Name = g.Name; m.Console = g.Platforms?.FirstOrDefault()?.Name;
                    if (m.Unavailable) r.Unavailable++;
                    r.Missing.Add(m);
                }
                r.Missing = r.Missing.OrderBy(m => m.Unavailable).ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                s.Rows.Add(r);
                return r;
            }
            R("cover", g => GameMedia.Full(g.CoverImage) != null, g => new Miss { Reason = L.T("no cover found yet (libretro, SteamGridDB, IGDB)") });
            R("background", g => GameMedia.Full(g.BackgroundImage) != null, g => new Miss { Reason = L.T("no background yet – comes with a SteamGridDB key") });
            R("logo", g => GameMedia.Logo(g) != null, g => new Miss { Reason = L.T("no logo yet – the title is shown as text") });
            // owner 2026-11-30 (L-6): only real videos count; an image clip is a visual fallback
            var tr = R("trailer", g => GameMedia.Trailer(g) != null && !clips.Contains(g.Id.ToString()),
                       g => new Miss { Reason = GameMedia.Trailer(g) != null ? L.T("only an image clip so far") : L.T("no trailer yet") });
            tr.Note = L.T($"{games.Count(g => clips.Contains(g.Id.ToString()) && GameMedia.Trailer(g) != null)} more have an image clip");
            R("description", g => !string.IsNullOrWhiteSpace(g.Description), g => descMiss.Contains(g.Id.ToString())
                ? new Miss { Unavailable = true, Reason = L.T("IGDB has no description (asked again later)") }
                : new Miss { Reason = hasIgdb ? L.T("not checked yet") : L.T("no description yet (Steam, IGDB)") });
            R("achievements", g => MoreData.ReadAch(g.Id) != null, g =>
            {
                var id = g.Id.ToString();
                if (achNone.Contains(id)) return new Miss { Unavailable = true, Reason = L.T("no RetroAchievements / Steam set found (ROM hash and title checked)") };
                if (achMissing.TryGetValue(id, out var why)) return new Miss { Unavailable = true, Reason = why };
                return new Miss { Reason = L.T("not checked yet") };
            });
            R("ttb", g => MoreData.ReadTtb(g.Id) != null, g => ttbMiss.Contains(g.Id.ToString())
                ? new Miss { Unavailable = true, Reason = L.T("IGDB has no time to beat (asked again later)") }
                : new Miss { Reason = hasIgdb ? L.T("not checked yet") : L.T("IGDB key missing") });

            // 3D models and music: per console of the Emulation world
            var consoles = Library.ConsoleChoices().Where(c => c.Count > 0).ToList();
            s.Models = new Row { Key = "models", Total = consoles.Count };
            s.Cases = new Row { Key = "cases", Total = consoles.Count };
            s.Music = new Row { Key = "music", Total = consoles.Count };
            foreach (var c in consoles)
            {
                var key = c.Key;
                if (key != null && Hardware.ConsoleFile(key) != null) s.Models.Have++; else s.Models.Missing.Add(new Miss { Name = c.Name, Reason = L.T("built-in console model") });
                if (key != null && HasCaseFile(key)) s.Cases.Have++; else s.Cases.Missing.Add(new Miss { Name = c.Name, Reason = L.T("built-in case / cartridge") });
                if (MusicPlayer.HasTracks(c.Name)) s.Music.Have++; else s.Music.Missing.Add(new Miss { Name = c.Name, Reason = L.T("no own music folder – the general music plays") });
            }
            try { s.Health = HealthCheck.Run(api.Database.Games.Where(g => g.IsInstalled && !g.Hidden).ToList()); } catch (Exception e) { HubPanels.Rep?.Line("Health check: " + e.Message); }   // 1.4-10
            try { s.Bios = BiosCheck.Run(); } catch (Exception e) { HubPanels.Rep?.Line("BIOS check: " + e.Message); }   // 1.5-1
            cur = s;
            try { WriteLeftovers(s); } catch (Exception e) { HubPanels.Rep?.Line("Leftovers list: " + e.Message); }
            HubPanels.Rep?.Line($"Status counts: {games.Count} games, {consoles.Count} consoles, {sw.ElapsedMilliseconds} ms");
        }

        /// <summary>1.3 (L-8): where the leftovers list is written (Lumen folder, else the plugin data folder).</summary>
        internal static string LeftoversFile => Path.Combine(Directory.Exists(LumenPaths.Base) ? LumenPaths.Base : (MoreData.DataDir ?? Path.GetTempPath()), "Lumen-Leftovers.md");

        /// <summary>1.3 (L-8): one list per item with the games still missing and why - for fixing by hand (rename, set an id).
        /// "Unavailable" first: every source answered "none", which usually means the name does not match the source.</summary>
        private static void WriteLeftovers(Snapshot s)
        {
            var hints = new Dictionary<string, string>
            {
                { "cover", "Rename the game to its official title (Playnite: Edit → Name) and the next run searches again; or set a cover by hand." },
                { "background", "Comes from SteamGridDB / IGDB by name – an official title helps." },
                { "logo", "SteamGridDB by name; without a logo the title is shown as text." },
                { "trailer", "Only real videos count. PC games get Steam store movies; others need YouTube (paused while YouTube asks for a sign-in)." },
                { "description", "IGDB by name: rename to the official title, or add a description by hand." },
                { "achievements", "RetroAchievements needs a supported ROM dump (hash) or the exact title; Steam needs the AppId." },
                { "ttb", "IGDB has the game but no time to beat yet – asked again after 7 / 30 days." },
            };
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("# Lumen – what is still missing").AppendLine();
            sb.AppendLine($"Written {s.When:yyyy-MM-dd HH:mm} · {s.Games} installed games. Same numbers as Settings → Status. " +
                          "\"Unavailable\" = every source answered \"none\" (often a name the source does not know); the rest is still being tried.").AppendLine();
            void Section(string title, Row r, string hint)
            {
                sb.AppendLine($"## {title}: {r.Have}/{r.Total}" + (r.Missing.Count > 0 ? $" · {r.Missing.Count} missing ({r.Unavailable} unavailable)" : " · complete")).AppendLine();
                if (hint != null && r.Missing.Count > 0) sb.AppendLine("_" + hint + "_").AppendLine();
                foreach (var grp in r.Missing.GroupBy(m => (m.Unavailable ? "Unavailable – " : "Still to try – ") + m.Reason).OrderBy(x => x.Key.StartsWith("Still") ? 1 : 0))
                {
                    sb.AppendLine($"### {grp.Key} ({grp.Count()})");
                    foreach (var m in grp) sb.AppendLine("- " + m.Name + (string.IsNullOrEmpty(m.Console) ? "" : " · " + m.Console));
                    sb.AppendLine();
                }
            }
            foreach (var r in s.Rows) Section(r.Key == "ttb" ? "Time to beat" : char.ToUpper(r.Key[0]) + r.Key.Substring(1), r, hints.TryGetValue(r.Key, out var h) ? h : null);
            Section("Own console models", s.Models, "Built-in models always work.");
            Section("Own cases & cartridges", s.Cases, null);
            Section("Own music", s.Music, "Without own tracks the general music plays.");
            var f = LeftoversFile;
            File.WriteAllText(f + ".tmp", sb.ToString(), new System.Text.UTF8Encoding(false));
            if (File.Exists(f)) File.Delete(f);
            File.Move(f + ".tmp", f);
        }

        private static bool HasCaseFile(string key)
        {
            try
            {
                var dir = Path.Combine(Hardware.Root, key);
                if (!Directory.Exists(dir)) return false;
                return Directory.EnumerateFiles(dir).Any(f =>
                {
                    var e = Path.GetExtension(f).ToLowerInvariant();
                    return (e == ".glb" || e == ".gltf" || e == ".stl" || e == ".obj" || e == ".zip") && !Path.GetFileNameWithoutExtension(f).Equals("konsole", StringComparison.OrdinalIgnoreCase);
                });
            }
            catch { return false; }
        }

        private static HashSet<string> Ids(string file, char sep)
        {
            var r = new HashSet<string>();
            try { if (File.Exists(file)) foreach (var l in File.ReadAllLines(file)) { var i = l.IndexOf(sep); r.Add(i > 0 ? l.Substring(0, i) : l.Trim()); } } catch { }
            return r;
        }
    }
}
