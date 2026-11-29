using Playnite.SDK.Data;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ConsoleHub
{
    /// <summary>
    /// 4.0 (IDEAS "Playtime checker", owner 2026-11-25): Dev tab page to correct play times that were wrong before Lumen.
    /// Walks the games (installed or played before; played-but-0 h first), owner sets the real value with the pad:
    /// ◀ ▶ = ±1 h, LB/RB = ±10 h, Ⓐ = save + next, Ⓨ = skip, Ⓑ = stop (back to the world selection).
    /// Before a game's first write its original value goes into playtime-backup.json; "Undo play time changes" restores all.
    /// Only games the owner confirms with Ⓐ (and actually changed) are written.
    /// </summary>
    internal static class PlaytimeCheck
    {
        internal class Entry { public Guid Id { get; set; } public string Name { get; set; } public ulong Playtime { get; set; } }

        internal static string BackupFile => Path.Combine(MoreData.DataDir ?? HubSettings.Dir ?? "", "playtime-backup.json");
        public static bool HasBackup => File.Exists(BackupFile);

        private static List<Game> games;
        private static int index;
        private static long value;
        private static int saved;
        private static Image cover;
        private static TextBlock count, name, info, now, edit;

        private static readonly string[] WorldKeys = { "pc", "emu", "recomp" };
        private static string WorldName(string k) => k == "pc" ? "PC" : k == "emu" ? "Emulation" : "Recompilation";
        private static bool Candidate(Game g) => !g.Hidden && !GameMedia.IsApp(g) && (g.IsInstalled || g.LastActivity.HasValue || g.Playtime > 0);

        /// <summary>
        /// 4.0 (owner 2026-11-25): first a world selection (switch per world, remembered in HubSettings.PlaytimeWorlds), then the
        /// game walk. Ⓑ in the walk → back to this selection; Ⓑ here → back to the Settings row (one level each).
        /// </summary>
        public static void Open()
        {
            var s = HubSettings.Current;
            if (s.PlaytimeWorlds == null) s.PlaytimeWorlds = new List<string>(WorldKeys);
            var counts = WorldKeys.ToDictionary(k => k, k => 0);
            foreach (var g in HubPanels.Api.Database.Games) if (Candidate(g)) { var w = Worlds.WorldOf(g); if (counts.ContainsKey(w)) counts[w]++; }
            var items = new List<OverlayItem>();
            OverlayItem start = null;
            Func<int> total = () => WorldKeys.Where(k => s.PlaytimeWorlds.Contains(k)).Sum(k => counts[k]);
            foreach (var k in WorldKeys)
            {
                var key = k; OverlayItem it = null;
                it = new OverlayItem { Text = WorldName(key), Sub = L.T($"{counts[key]} games"), Switch = s.PlaytimeWorlds.Contains(key) };
                it.Adjust = d =>
                {
                    if (s.PlaytimeWorlds.Contains(key)) s.PlaytimeWorlds.Remove(key); else s.PlaytimeWorlds.Add(key);
                    HubSettings.Save(); HubOverlay.SetSwitch(it, s.PlaytimeWorlds.Contains(key));
                    HubOverlay.Update(start, total().ToString());
                    HubSound.Play(s.PlaytimeWorlds.Contains(key) ? "toggle_on" : "toggle_off", 0.4);
                };
                items.Add(it);
            }
            start = new OverlayItem { Icon = "", Text = L.T("Start"), Value = total().ToString(), Sub = L.T("Games of the chosen worlds, most likely wrong first"),
                                      Invoke = () => { if (total() == 0) { HubSound.Play("error", 0.4); return; } HubOverlay.Close(); Walk(); } };
            items.Add(start);
            HubOverlay.Show(L.T("Check play time"), items, OverlayLayout.Center, L.T("Which worlds?"), L.T("Ⓐ Select   ◀ ▶ Change   Ⓑ Back"),
                            () => { if (HubOverlay.LastCloseByBack) HubPanels.ReopenSettings(L.T("Check play time")); });
        }

        private static void Walk()
        {
            var api = HubPanels.Api;
            var worlds = HubSettings.Current.PlaytimeWorlds ?? new List<string>(WorldKeys);
            games = api.Database.Games
                .Where(g => Candidate(g) && worlds.Contains(Worlds.WorldOf(g)))
                // most likely wrong first: played but 0 h → played with time (recent first) → installed, never played
                .OrderBy(g => g.Playtime == 0 && g.LastActivity.HasValue ? 0 : g.Playtime > 0 ? 1 : 2)
                .ThenByDescending(g => g.LastActivity ?? DateTime.MinValue).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            index = 0; saved = 0;
            HubPanels.Rep?.Line($"Playtime check: {games.Count} games (worlds {string.Join(",", worlds)})");

            var root = new Grid { Background = Tokens.Brush(Tokens.Base) };
            var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Width = 1100 };
            col.Children.Add(HubOverlay.T(L.T("Check play time"), 54, HubOverlay.TextBrush, HubOverlay.Display, FontWeights.ExtraBold));
            count = HubOverlay.T("", 21, HubOverlay.DimBrush); count.Margin = new Thickness(2, 8, 0, 40);
            col.Children.Add(count);

            var row = new StackPanel { Orientation = Orientation.Horizontal };
            cover = new Image { Width = 260, Height = 360, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Top };
            row.Children.Add(cover);
            var right = new StackPanel { Margin = new Thickness(48, 0, 0, 0), Width = 780 };
            name = HubOverlay.T("", 40, HubOverlay.TextBrush, HubOverlay.Display, FontWeights.Bold); name.TextWrapping = TextWrapping.Wrap;
            info = HubOverlay.T("", 21, HubOverlay.DimBrush); info.Margin = new Thickness(2, 10, 0, 34);
            now = HubOverlay.T("", 24, HubOverlay.DimBrush); now.Margin = new Thickness(2, 0, 0, 10);
            edit = HubOverlay.T("", 64, HubOverlay.TextBrush, HubOverlay.Display, FontWeights.ExtraBold);
            right.Children.Add(name); right.Children.Add(info); right.Children.Add(now); right.Children.Add(edit);
            row.Children.Add(right);
            col.Children.Add(row);

            var hint = HubOverlay.T(L.T("◀ ▶ ±1 h   LB/RB ±10 h   Ⓐ Save   Ⓨ Skip   Ⓑ Stop"), 21, HubOverlay.TextBrush, null, FontWeights.SemiBold);
            hint.Margin = new Thickness(2, 44, 0, 0);
            col.Children.Add(hint);
            root.Children.Add(col);

            HubOverlay.ShowContent(root, OverlayLayout.Full, Handle);
            Show();
        }

        private static bool Handle(PadButton b)
        {
            if (games == null || index >= games.Count) { if (b == PadButton.B || b == PadButton.A) Leave(); return true; }
            switch (b)
            {
                case PadButton.Left: Step(-3600); break;
                case PadButton.Right: Step(3600); break;
                case PadButton.LB: Step(-36000); break;
                case PadButton.RB: Step(36000); break;
                case PadButton.A: Save(); index++; Show(); break;
                case PadButton.Y: index++; HubSound.Play("tick", 0.4); Show(); break;
                case PadButton.B: Leave(); break;
            }
            return true;   // every button is ours (Ⓑ handled above: one level back to Settings)
        }

        private static void Leave()
        {
            HubOverlay.Close(); Open();   // one level back: the world selection
            if (saved > 0) Toast.Info(L.T("Play time saved"), L.T($"{saved} games changed"), "");
        }

        private static void Step(long d)
        {
            var v = Math.Max(0, value + d);
            HubSound.Play(v == value ? "edge" : "tick", 0.4);
            value = v; edit.Text = "‹  " + Dur(value) + "  ›";
        }

        private static void Show()
        {
            if (index >= games.Count)
            {
                count.Text = L.T($"{games.Count} games checked"); cover.Source = null; name.Text = L.T("All done");
                info.Text = ""; now.Text = L.T($"{saved} games changed"); edit.Text = ""; return;
            }
            var g = games[index];
            value = (long)g.Playtime;
            count.Text = L.T($"Game {index + 1} of {games.Count}");
            cover.Source = GameMedia.Bitmap(GameMedia.Full(g.CoverImage), 300);
            name.Text = g.Name;
            info.Text = Duplicates.Console(g) + (g.LastActivity.HasValue ? L.T(" · last played ") + g.LastActivity.Value.ToString("dd.MM.yyyy") : L.T(" · never played"));
            now.Text = L.T("Now: ") + Dur((long)g.Playtime);
            edit.Text = "‹  " + Dur(value) + "  ›";
        }

        private static void Save()
        {
            var g = games[index];
            if ((ulong)value == g.Playtime) { HubSound.Play("tick", 0.4); return; }
            try
            {
                // backup first: keep the oldest original value of each game
                var list = HasBackup ? Serialization.FromJsonFile<List<Entry>>(BackupFile) ?? new List<Entry>() : new List<Entry>();
                if (!list.Any(e => e.Id == g.Id)) { list.Add(new Entry { Id = g.Id, Name = g.Name, Playtime = g.Playtime }); File.WriteAllText(BackupFile, Serialization.ToJson(list, true)); }
                var old = g.Playtime;
                g.Playtime = (ulong)value;
                HubPanels.Api.Database.Games.Update(g);
                saved++;
                HubPanels.Rep?.Line($"Playtime check: {g.Name} {old}s -> {g.Playtime}s");
                HubSound.Play("select", 0.5);
            }
            catch (Exception e) { HubPanels.Rep?.Line("Playtime check failed: " + e.Message); HubSound.Play("error", 0.5); }
        }

        /// <summary>Restores every value from the backup and deletes the backup.</summary>
        public static void UndoAll()
        {
            int n = 0, failed = 0;
            try
            {
                foreach (var e in Serialization.FromJsonFile<List<Entry>>(BackupFile) ?? new List<Entry>())
                {
                    try   // one entry failing must not stop the others
                    {
                        var g = HubPanels.Api.Database.Games[e.Id];
                        if (g == null) continue;   // game deleted since - nothing to restore
                        g.Playtime = e.Playtime; HubPanels.Api.Database.Games.Update(g); n++;
                        HubPanels.Rep?.Line($"Playtime undo: {g.Name} -> {e.Playtime}s");
                    }
                    catch (Exception ex) { failed++; HubPanels.Rep?.Line($"Playtime undo failed for {e.Name}: {ex.Message}"); }
                }
                if (failed == 0) File.Delete(BackupFile);   // keep the backup (and the Undo row) if anything could not be restored
                Toast.Info(L.T("Play time restored"), L.T($"{n} games"), "");
            }
            catch (Exception ex) { HubPanels.Rep?.Line("Playtime undo failed: " + ex.Message); }
        }

        private static string Dur(long s)
        {
            var h = s / 3600; var m = s % 3600 / 60;
            return m == 0 ? h + " h" : h + " h " + m + " min";
        }
    }
}
