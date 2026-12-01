using Playnite.SDK.Data;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ConsoleHub
{
    /// <summary>
    /// 1.5-2: one controller shortcut scheme for emulated games + a legend sheet (quick menu while playing, Settings → While playing).
    ///  - The legend shows the bindings that are really in RetroArch's retroarch.cfg (hotkey button + action), plus Lumen's own combos.
    ///  - "Add Lumen's shortcuts" fills only EMPTY RetroArch slots (both _btn and _axis "nul"); the user's own bindings are never changed.
    ///    retroarch.cfg is backed up once as retroarch.cfg.lumen-backup (same convention as EmuConfig - "Undo Lumen's settings" restores it).
    ///  - Only RetroArch with the sdl2 joypad driver (Lumen's preset) is written; other emulators keep their own shortcuts (shown as such).
    ///  - Never written while RetroArch runs (it saves its config on exit and would overwrite the change).
    /// </summary>
    internal static class Hotkeys
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false);

        /// <summary>RetroArch action → label, Lumen's default (sdl2 GameController button index, or "+n" for a trigger axis); null = shown only when bound.</summary>
        private static readonly string[][] Scheme =
        {
            new[] { "menu_toggle", "RetroArch menu", "3" },
            new[] { "save_state", "Save state", "10" },
            new[] { "load_state", "Load state", "9" },
            new[] { "state_slot_increase", "Next save slot", "14" },
            new[] { "state_slot_decrease", "Previous save slot", "13" },
            new[] { "hold_fast_forward", "Fast forward (hold)", "+5" },
            new[] { "rewind", "Rewind (hold)", "+4" },
            new[] { "toggle_fast_forward", "Fast forward on/off", null },
            new[] { "pause_toggle", "Pause", null },
            new[] { "screenshot", "Screenshot", null },
            new[] { "exit_emulator", "Quit game", null },   // never filled: View + Menu is Lumen's menu
        };
        private const string ModifierDefault = "4";   // View / Select - the usual RetroArch hotkey button

        private static readonly string[] SdlButtons = { "A", "B", "X", "Y", "View", "Xbox", "Menu", "L3", "R3", "LB", "RB", "D-pad ↑", "D-pad ↓", "D-pad ←", "D-pad →" };

        internal class State
        {
            public string Dir, Cfg, Driver, Error;
            public Dictionary<string, string> Values = new Dictionary<string, string>();
            public bool Running;
        }

        internal static string RetroArchDir()
        {
            try
            {
                var cfg = Serialization.FromJson<EmulationConfig>(LumenPaths.ReadConfig("emulation.json"));
                var emu = cfg?.Emulators?.FirstOrDefault(e => string.Equals(e.Name, "RetroArch", StringComparison.OrdinalIgnoreCase));
                var dir = LumenPaths.Expand(emu?.InstallDir ?? "");
                return Directory.Exists(dir) ? dir : null;
            }
            catch { return null; }
        }

        internal static State Read()
        {
            var s = new State { Dir = RetroArchDir() };
            if (s.Dir == null) { s.Error = L.T("RetroArch not found"); return s; }
            s.Cfg = Path.Combine(s.Dir, "retroarch.cfg");
            if (!File.Exists(s.Cfg)) { s.Error = L.T("RetroArch has no settings file yet – start it once"); return s; }
            foreach (var line in File.ReadAllLines(s.Cfg))
            {
                var m = Regex.Match(line, @"^\s*(input_[a-z0-9_]+|input_joypad_driver)\s*=\s*""([^""]*)""");
                if (m.Success) s.Values[m.Groups[1].Value] = m.Groups[2].Value;
            }
            s.Driver = s.Values.TryGetValue("input_joypad_driver", out var d) ? d : "";
            try { s.Running = Process.GetProcessesByName("retroarch").Any(); } catch { }
            return s;
        }

        private static string Get(State s, string key) => s.Values.TryGetValue(key, out var v) && v != "nul" && v != "" ? v : null;

        /// <summary>Pad binding of one action ("10", "+5" …) or null.</summary>
        private static string Bound(State s, string action) => Get(s, "input_" + action + "_btn") ?? Get(s, "input_" + action + "_axis");

        internal static string Name(string bind)
        {
            if (bind == null) return null;
            if (bind.StartsWith("+") || bind.StartsWith("-")) return bind == "+4" ? "LT" : bind == "+5" ? "RT" : L.T("Stick") + " " + bind;
            if (bind.StartsWith("h")) return "D-pad";
            return int.TryParse(bind, out var i) && i >= 0 && i < SdlButtons.Length ? SdlButtons[i] : L.T("Button") + " " + bind;
        }

        /// <summary>Actions Lumen would fill (empty in RetroArch, Lumen has a default for them).</summary>
        internal static List<string[]> Missing(State s) => Scheme.Where(x => x[2] != null && Bound(s, x[0]) == null).ToList();

        internal static bool CanWrite(State s) => s.Error == null && s.Driver == "sdl2";

        /// <summary>Fills the empty slots (and the hotkey button if none is set). Returns the number of actions added.</summary>
        internal static int Apply(Reporter rep)
        {
            var s = Read();
            if (!CanWrite(s)) { rep?.Line("Shortcuts: not written (" + (s.Error ?? "joypad driver " + s.Driver) + ")"); return 0; }
            if (s.Running) { rep?.Line("Shortcuts: RetroArch is running – not written"); return 0; }
            var set = new Dictionary<string, string>();
            if (Bound(s, "enable_hotkey") == null) set["input_enable_hotkey_btn"] = ModifierDefault;
            foreach (var x in Missing(s)) set["input_" + x[0] + (x[2].StartsWith("+") ? "_axis" : "_btn")] = x[2];
            if (set.Count == 0) return 0;
            var bak = s.Cfg + EmuConfig.BackupExt;
            if (!File.Exists(bak)) File.Copy(s.Cfg, bak);
            var text = File.ReadAllText(s.Cfg);
            var nl = text.Contains("\r\n") ? "\r\n" : "\n";   // keep RetroArch's own line endings (LF)
            var lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None).ToList();
            if (lines.Count > 0 && lines[lines.Count - 1] == "") lines.RemoveAt(lines.Count - 1);
            foreach (var kv in set)
            {
                var at = lines.FindIndex(l => Regex.IsMatch(l, @"^\s*" + Regex.Escape(kv.Key) + @"\s*="));
                var line = kv.Key + " = \"" + kv.Value + "\"";
                if (at >= 0) lines[at] = line; else lines.Add(line);
            }
            File.WriteAllText(s.Cfg, string.Join(nl, lines) + nl, Utf8);
            rep?.Line("Shortcuts: RetroArch " + string.Join(", ", set.Select(kv => kv.Key + "=" + kv.Value)) + " (backup " + Path.GetFileName(bak) + ")");
            return set.Count;
        }

        /// <summary>Emulator name of a game's play action (null = not emulated).</summary>
        private static string EmulatorOf(Game g)
        {
            try
            {
                var a = g?.GameActions?.FirstOrDefault(x => x.IsPlayAction && x.Type == GameActionType.Emulator);
                return a == null ? null : HubPanels.Api?.Database.Emulators[a.EmulatorId]?.Name;
            }
            catch { return null; }
        }

        // ---------------- legend sheet ----------------
        /// <summary>game = the running game (quick menu) or null (Settings); back = show the calling page again (null = just close).</summary>
        internal static void Show(Game game, Action back, int select = -1)
        {
            var s = Read();
            var items = new List<OverlayItem>();
            var canAdd = false;
            var emu = EmulatorOf(game);
            var ra = emu != null && emu.IndexOf("RetroArch", StringComparison.OrdinalIgnoreCase) >= 0;

            items.Add(OverlayItem.H(L.T("Lumen – everywhere")));
            items.Add(Row(L.T("Lumen menu"), L.T("View + Menu (hold)")));
            items.Add(Row(L.T("Lumen menu"), L.T("Xbox button")));
            items.Add(Row(L.T("Sleep mode"), L.T("Xbox button (hold)")));

            if (game != null && emu != null && !ra)
            {
                items.Add(OverlayItem.H(emu));
                items.Add(new OverlayItem { Icon = "", Text = L.T("Uses its own shortcuts"), Sub = L.T("Lumen's scheme is only written into RetroArch; see this emulator's own menu"), Invoke = Edge });
            }
            else if (game == null || ra)
            {
                var mod = Name(Bound(s, "enable_hotkey"));
                items.Add(OverlayItem.H(mod != null ? L.T("RetroArch – hold ") + mod : "RetroArch"));
                if (s.Error != null) items.Add(new OverlayItem { Icon = "", Text = s.Error, Invoke = Edge });
                else if (s.Driver != "sdl2") items.Add(new OverlayItem { Icon = "", Text = L.T("Controller driver: ") + s.Driver, Sub = L.T("Button names are only known for the sdl2 driver (Lumen's preset)"), Invoke = Edge });
                else
                {
                    foreach (var x in Scheme)
                    {
                        var b = Name(Bound(s, x[0]));
                        if (b == null && x[2] == null) continue;
                        items.Add(new OverlayItem
                        {
                            Icon = "", Text = L.T(x[1]), Value = b == null ? L.T("not set") : mod != null ? mod + " + " + b : b,
                            ValueBrush = b == null ? HubOverlay.DimBrush : null, Invoke = Edge,
                        });
                    }
                    if (mod == null && Scheme.Any(x => Bound(s, x[0]) != null))
                        items.Add(new OverlayItem { Icon = "", Text = L.T("No hotkey button set"), Sub = L.T("These buttons act on their own while playing"), ValueBrush = HubOverlay.WarnBrush, Invoke = Edge });
                    var miss = Missing(s);
                    if (miss.Count > 0)
                    {
                        canAdd = true;
                        var addMod = mod == null ? "  ·  " + L.T("Hotkey button: ") + Name(ModifierDefault) : "";
                        items.Add(new OverlayItem
                        {
                            Icon = "", Text = L.T("Add Lumen's shortcuts"), Confirm = !s.Running,
                            Sub = s.Running ? L.T("Close the game first – RetroArch saves its settings when it exits")
                                            : L.T("Fills only the empty slots; your own bindings stay. Backup: retroarch.cfg.lumen-backup") + addMod,
                            Invoke = () =>
                            {
                                if (Read().Running) { Edge(); return; }
                                int n = 0;
                                try { n = Apply(HubPanels.Rep); } catch (Exception e) { HubPanels.Rep?.Line("Shortcuts: " + e.Message); }
                                Toast.Info(n > 0 ? L.T("Shortcuts added") : L.T("Nothing changed"), "RetroArch", "");
                                Show(game, back);
                            },
                        });
                    }
                }
            }

            HubPanels.Rep?.Line($"Controller shortcuts shown: {(game == null ? "settings" : game.Name + " / " + (emu ?? "no emulator"))}, {items.Count(i => !i.Header)} rows{(canAdd ? ", can add" : "")}");
            var first = select >= 0 ? select : items.FindIndex(i => !i.Header);
            HubOverlay.Show(L.T("Controller shortcuts"), items, OverlayLayout.Full,
                            game != null ? (emu ?? L.T("PC game")) : L.T("For games in RetroArch; other emulators keep their own shortcuts"), canAdd ? L.T("Ⓐ Select   Ⓑ Back") : L.T("Ⓑ Back"),
                            () => { if (HubOverlay.LastCloseByBack) back?.Invoke(); }, first);
        }

        private static OverlayItem Row(string text, string combo) => new OverlayItem { Icon = "", Text = text, Value = combo, Invoke = Edge };
        private static void Edge() => HubSound.Play("edge", 0.4);
    }
}
