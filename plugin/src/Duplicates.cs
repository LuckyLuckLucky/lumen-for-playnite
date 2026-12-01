using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ConsoleHub
{
    /// <summary>
    /// Replacement for DuplicateHider (2.0):
    ///  - same game on the SAME console (e.g. Steam + standalone) -> the hub asks which entry should leave the library
    ///    (library entry only, files stay untouched)
    ///  - same game on DIFFERENT consoles -> one visible entry; on launch a choice of which version is played
    /// </summary>
    internal class Duplicates
    {
        public class Data
        {
            public Dictionary<string, string> Decided = new Dictionary<string, string>();          // group key -> "keep"
            public Dictionary<string, List<Guid>> Merged = new Dictionary<string, List<Guid>>();   // main game -> all versions
        }

        private readonly IPlayniteAPI api; private readonly Reporter rep;
        private Data data;
        /// <summary>Open question: same console (Merge == null) or 4.0: merge proposal from the library maintenance.</summary>
        private class Ask { public List<Game> Games; public string Key; public Func<bool> Merge; public string Why; }
        private readonly Queue<Ask> pending = new Queue<Ask>();
        private Guid bypass;
        public static Duplicates Current;

        public Duplicates(IPlayniteAPI api, Reporter rep) { this.api = api; this.rep = rep; data = Store.Load<Data>("duplikate.json"); Current = this; }

        internal static string Key(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            var s = Regex.Replace(name, @"\([^)]*\)|\[[^\]]*\]", " ");
            s = s.Replace("&", " and ").Replace("™", "").Replace("®", "").Replace("©", "");
            s = Regex.Replace(s, @"\b(the|edition|remastered|definitive|goty|game of the year|complete|deluxe|standard)\b", " ", RegexOptions.IgnoreCase);
            var norm = s.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder();
            foreach (var c in norm) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }

        /// <summary>Console this entry actually runs on (PC games often carry extra consoles in metadata).</summary>
        internal static string Console(Game g)
        {
            var emu = (g.GameActions?.Any(a => a.Type == GameActionType.Emulator) ?? false) || (g.Roms?.Count ?? 0) > 0;
            if (!emu) return "PC";
            var p = g.Platforms?.FirstOrDefault(x => PlatformInfo.Of(x) != PlatformInfo.Pc) ?? g.Platforms?.FirstOrDefault();
            return PlatformInfo.Of(p)?.Short ?? p?.Name ?? "PC";
        }
        private static bool IsApp(Game g) => (g.Platforms?.Any(p => p.Name == "Apps") ?? false) || (g.GameId ?? "").StartsWith(Apps.GameIdPrefix);

        /// <summary>Find groups; same console -> queue a question, different consoles -> merge.</summary>
        public void Run()
        {
            try
            {
                var games = api.Database.Games.Where(g => !IsApp(g) && !Recompilations.Is(g)).ToList();
                var groups = games.GroupBy(g => Key(g.Name)).Where(gr => gr.Key.Length >= 3 && gr.Count() > 1).ToList();
                var merged = new Dictionary<string, List<Guid>>();
                foreach (var gr in groups)
                {
                    // per console: several entries -> question
                    foreach (var same in gr.GroupBy(Console).Where(x => x.Count() > 1))
                    {
                        var key = "same:" + string.Join(",", same.Select(x => x.Id.ToString()).OrderBy(x => x));
                        bool known; lock (pending) known = data.Decided.ContainsKey(key); if (known || CoveredByMerge(same.Select(x => x.Id).ToList())) continue;
                        lock (pending) if (!pending.Any(p => p.Key == key)) pending.Enqueue(new Ask { Games = same.ToList(), Key = key });
                    }
                    // different consoles -> one entry (the best one per console)
                    // only installed versions; same titles from clearly different years are mostly different games (e.g. re-releases)
                    var perConsole = gr.Where(g => g.IsInstalled).GroupBy(Console).Select(x => x.OrderByDescending(g => g.Playtime).First()).ToList();
                    if (perConsole.Count < 2) continue;
                    var years = perConsole.Where(g => g.ReleaseYear.HasValue).Select(g => g.ReleaseYear.Value).ToList();
                    if (years.Count >= 2 && years.Max() - years.Min() > 3) continue;
                    var main = perConsole.OrderByDescending(g => g.IsInstalled).ThenByDescending(g => g.Playtime).ThenBy(g => Console(g) == "PC" ? 0 : 1).First();
                    merged[main.Id.ToString()] = perConsole.Select(x => x.Id).ToList();
                }
                // set visibility: main game visible, other versions hidden; show again those no longer belonging together
                var hideNow = new HashSet<Guid>(merged.SelectMany(m => m.Value.Where(id => id.ToString() != m.Key)));
                var hiddenBefore = new HashSet<Guid>(data.Merged.SelectMany(m => m.Value.Where(id => id.ToString() != m.Key)));
                int changes = 0;
                using (api.Database.BufferedUpdate())
                {
                    foreach (var id in hideNow) { var g = api.Database.Games[id]; if (g != null && !g.Hidden) { g.Hidden = true; api.Database.Games.Update(g); changes++; } }
                    foreach (var id in hiddenBefore.Where(x => !hideNow.Contains(x))) { var g = api.Database.Games[id]; if (g != null && g.Hidden) { g.Hidden = false; api.Database.Games.Update(g); changes++; } }
                    foreach (var k in merged.Keys) { var g = api.Database.Games[Guid.Parse(k)]; if (g != null && g.Hidden) { g.Hidden = false; api.Database.Games.Update(g); changes++; } }
                }
                data.Merged = merged;
                Store.Save("duplikate.json", data);
                if (changes > 0 || pending.Count > 0) rep.Line($"Duplicates: {merged.Count} games with several console versions, {pending.Count} questions open, {changes} entries shown/hidden");
            }
            catch (Exception e) { rep.Line("ERROR duplicates: " + e.Message); }
        }

        public int PendingCount => pending.Count;

        /// <summary>Show the next open question (only when the hub is in front and no game is running).</summary>
        public void AskNext(Action after = null)
        {
            if (pending.Count == 0 || !HubSettings.Current.AskDuplicates) { after?.Invoke(); return; }
            Ask ask; lock (pending) { if (pending.Count == 0) { after?.Invoke(); return; } ask = pending.Dequeue(); }
            var grp = ask.Games.Select(g => api.Database.Games[g.Id]).Where(g => g != null).ToList();
            if (grp.Count < 2) { AskNext(after); return; }
            if (ask.Merge != null) { AskMerge(ask, grp, after); return; }
            var key = ask.Key;
            var items = new List<OverlayItem> { OverlayItem.H(L.T("Which entry should be removed from the library?")) };
            foreach (var g in grp)
            {
                var gg = g;
                var src = g.Source?.Name ?? (g.PluginId == Guid.Empty ? L.T("standalone") : L.T("Library"));
                var dir = g.InstallDirectory ?? g.Roms?.FirstOrDefault()?.Path ?? "";
                items.Add(new OverlayItem
                {
                    Icon = "", Text = L.T($"Remove “{g.Name}”"), Confirm = true,
                    Sub = L.T($"{src} · {(g.IsInstalled ? "installed" : "not installed")} · {Math.Round(g.Playtime / 3600.0, 1)} h played{(dir.Length > 0 ? " · " + dir : "")}"),
                    Invoke = () =>
                    {
                        api.Database.Games.Remove(gg.Id);
                        Decide(key, "removed " + gg.Id);
                        rep.Line($"Duplicate removed (library only): {gg.Name} [{gg.Id}]");
                        HubOverlay.Close(); AskNext(after);
                    }
                });
            }
            // 1.4-7: hide instead of remove (entry, play time and files stay; the shelves skip hidden games)
            items.Add(OverlayItem.H(L.T("Or only hide one from the lists")));
            foreach (var g in grp)
            {
                var gg = g;
                items.Add(new OverlayItem
                {
                    Icon = "\uED1A", Text = L.T($"Hide “{g.Name}”"),
                    Sub = L.T("Stays in the library with its play time – only no longer shown"),
                    Invoke = () =>
                    {
                        var cur = api.Database.Games[gg.Id];
                        if (cur != null && !cur.Hidden) { cur.Hidden = true; api.Database.Games.Update(cur); }
                        Decide(key, "hidden " + gg.Id);
                        rep.Line($"Duplicate hidden (stays in the library): {gg.Name} [{gg.Id}]");
                        HubOverlay.Close(); AskNext(after);
                    }
                });
            }
            items.Add(new OverlayItem { Icon = "", Text = L.T("Keep all"), Invoke = () => { Decide(key, "keep"); HubOverlay.Close(); AskNext(after); } });
            items.Add(new OverlayItem { Icon = "", Text = L.T("Ask later"), Invoke = () => { HubOverlay.Close(); after?.Invoke(); } });
            HubOverlay.Show(L.T("Duplicate game found"), items, OverlayLayout.Center,
                L.T($"“{grp[0].Name}” is in the library {grp.Count}× for {Console(grp[0])}. Only the entry is deleted – game files stay where they are."));
        }

        private static string MergeKey(Guid keep, Guid drop) => "merge:" + keep + ">" + drop;

        /// <summary>4.0 (A9): the library maintenance no longer removes anything itself, but proposes merging.
        /// keep = old entry (play time/cover stay), drop = new entry of the same file. The merge runs only after Ⓐ.</summary>
        /// <summary>4.0: decisions are written on the UI thread and read by the maintenance thread -> one lock (pending).</summary>
        private void Decide(string key, string value) { lock (pending) data.Decided[key] = value; Store.Save("duplikate.json", data); }

        public void SuggestMerge(Game keep, Game drop, string why, Func<bool> merge)
        {
            if (keep == null || drop == null || merge == null) return;
            var key = MergeKey(keep.Id, drop.Id);
            lock (pending)
            {
                if (data.Decided.ContainsKey(key) || pending.Any(p => p.Key == key)) return;
                pending.Enqueue(new Ask { Games = new List<Game> { keep, drop }, Key = key, Merge = merge, Why = why });
            }
            rep.Line($"Merge suggested (question open, nothing removed): '{keep.Name}' <- '{drop.Name}' ({why})");
        }

        /// <summary>Same-console group for which a merge proposal already exists -> no second question.</summary>
        private bool CoveredByMerge(List<Guid> ids)
        {
            if (ids.Count != 2) return false;
            lock (pending)
            {
                var a = MergeKey(ids[0], ids[1]); var b = MergeKey(ids[1], ids[0]);
                return pending.Any(p => p.Key == a || p.Key == b) || data.Decided.ContainsKey(a) || data.Decided.ContainsKey(b);
            }
        }

        private void AskMerge(Ask ask, List<Game> grp, Action after)
        {
            var keep = grp[0]; var drop = grp[1]; var key = ask.Key;
            Func<Game, string> info = g => L.T($"{(g.IsInstalled ? "installed" : "not installed")} · {Math.Round(g.Playtime / 3600.0, 1)} h played");
            var items = new List<OverlayItem>
            {
                OverlayItem.H(L.T("Two entries for the same game")),
                new OverlayItem
                {
                    Icon = "\uE8C8", Text = L.T("Merge"), Confirm = true,
                    Sub = L.T($"“{keep.Name}” ({info(keep)}) takes over the file, “{drop.Name}” ({info(drop)}) is removed from the library"),
                    Invoke = () =>
                    {
                        // 4.0: merge runs off the UI thread; the pair counts as decided only when the merge really happened
                        var disp = System.Windows.Application.Current.Dispatcher;
                        System.Threading.Tasks.Task.Run(() =>
                        {
                            bool ok = false;
                            try { ok = ask.Merge(); } catch (Exception e) { rep.Line("ERROR merging: " + e.Message); }
                            disp.BeginInvoke(new Action(() =>
                            {
                                if (ok) { Decide(key, "merged"); rep.Line($"Merged after confirmation: '{keep.Name}' <- '{drop.Name}'"); }
                                else rep.Line($"Merge not performed (question stays open): '{keep.Name}' <- '{drop.Name}'");
                            }));
                        });
                        HubOverlay.Close(); AskNext(after);
                    }
                },
                new OverlayItem { Icon = "\uE73E", Text = L.T("Keep both"), Invoke = () => { Decide(key, "keep"); HubOverlay.Close(); AskNext(after); } },
                new OverlayItem { Icon = "\uE823", Text = L.T("Ask later"), Invoke = () => { HubOverlay.Close(); after?.Invoke(); } }
            };
            HubOverlay.Show(L.T("Duplicate game found"), items, OverlayLayout.Center,
                L.T($"“{keep.Name}” and “{drop.Name}” point to the same game ({ask.Why}). Game files stay where they are."));
        }

        /// <summary>On launch of a merged game: choose version. true = launch cancelled (choice running).</summary>
        public bool OnStarting(Game g)
        {
            if (g == null) return false;
            if (bypass == g.Id) { bypass = Guid.Empty; return false; }
            if (!data.Merged.TryGetValue(g.Id.ToString(), out var ids)) return false;
            var versions = ids.Select(id => api.Database.Games[id]).Where(x => x != null && x.IsInstalled).ToList();
            if (versions.Count < 2) return false;
            var items = versions.Select(v =>
            {
                var vv = v;
                return new OverlayItem
                {
                    Icon = Console(v) == "PC" ? "" : "", Text = Console(v), Value = Math.Round(v.Playtime / 3600.0, 1) + " h",
                    Sub = v.LastActivity.HasValue ? L.T("last played ") + v.LastActivity.Value.ToString("dd.MM.yyyy") : L.T("not played yet"),
                    Invoke = () => { HubOverlay.Close(); bypass = vv.Id; api.StartGameSafe(vv.Id); }
                };
            }).ToList();
            HubOverlay.Show(g.Name, items, OverlayLayout.Center, L.T("Which console do you want to play on?"), L.T("Ⓐ Start   Ⓑ Cancel"));
            return true;
        }

        /// <summary>All versions of a game (for the details).</summary>
        public List<Game> Versions(Guid id)
        {
            var e = data.Merged.FirstOrDefault(m => m.Key == id.ToString() || m.Value.Contains(id));
            return e.Value == null ? new List<Game>() : e.Value.Select(x => api.Database.Games[x]).Where(x => x != null).ToList();
        }
    }

    internal static class ApiExt
    {
        public static void StartGameSafe(this IPlayniteAPI api, Guid id)
        {
            try { api.MainView.UIDispatcher.BeginInvoke(new Action(() => api.StartGame(id))); } catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Start"); }
        }
    }
}
