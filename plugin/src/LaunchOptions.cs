using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ConsoleHub
{
    /// <summary>
    /// 1.4-11 (RL E4): per-game launch options in the Steam style: <c>NAME=value NAME2="a b" %command% -arg1 -arg2</c>.
    /// Before %command%: environment variables, after it: extra arguments; without %command% everything is arguments.
    /// Variables are set on Playnite's own process only between OnGameStarting and OnGameStarted (the game inherits them).
    /// Arguments: Playnite builds the command line before OnGameStarting, so they are written into the game's play action when
    /// saved (File: Arguments, Emulator: AdditionalArguments or Arguments with "override"); exactly the added part is remembered
    /// and taken out again when the options change or are cleared. Game files are never touched.
    /// </summary>
    internal static class LaunchOptions
    {
        internal class Parsed { public List<KeyValuePair<string, string>> Env = new List<KeyValuePair<string, string>>(); public string Args = ""; }
        private class Added { public string ActionName, Field, Text; }

        private const string FileName = "startoptionen.json";
        private static Dictionary<string, string> all;
        private static Dictionary<string, string> All => all ?? (all = Store.Load<Dictionary<string, string>>(FileName));
        private const string AddedFile = "startoptionen-argumente.json";
        private static Dictionary<string, Added> added;
        private static Dictionary<string, Added> AddedAll => added ?? (added = Store.Load<Dictionary<string, Added>>(AddedFile));

        private static readonly List<KeyValuePair<string, string>> envBefore = new List<KeyValuePair<string, string>>();

        public static string Get(Game g) => g != null && All.TryGetValue(g.Id.ToString(), out var v) ? v : null;

        /// <summary>Save the text; the argument part goes into the play action (old Lumen part out, new one in). Returns a message or null.</summary>
        public static string Set(IPlayniteAPI api, Game g, string v, Reporter rep)
        {
            var err = Validate(v, out var p); if (err != null) return err;
            var live = api.Database.Games[g.Id] ?? g;
            var key = g.Id.ToString();
            // 1) take out what Lumen added before
            if (AddedAll.TryGetValue(key, out var old))
            {
                var a0 = live.GameActions?.FirstOrDefault(x => x.Name == old.ActionName);
                if (a0 != null)
                {
                    var cur = Field(a0, old.Field) ?? "";
                    if (cur == old.Text) Field(a0, old.Field, null);
                    else if (cur.EndsWith(" " + old.Text)) Field(a0, old.Field, cur.Substring(0, cur.Length - old.Text.Length - 1));
                    else rep?.Line($"Launch options: {g.Name} – the arguments were changed elsewhere, old part not found (left as is)");
                }
                AddedAll.Remove(key);
            }
            // 2) put the new part in
            if (p.Args.Length > 0)
            {
                var a = live.GameActions?.FirstOrDefault(x => x.IsPlayAction && (x.Type == GameActionType.File || x.Type == GameActionType.Emulator));
                if (a == null) { SaveAll(api, live, key, v); rep?.Line($"Launch options: {g.Name} – arguments only work for games started from a file or an emulator (only the variables are used)"); return null; }
                var field = a.Type == GameActionType.File || a.OverrideDefaultArgs ? "Arguments" : "AdditionalArguments";
                var cur = Field(a, field);
                Field(a, field, string.IsNullOrWhiteSpace(cur) ? p.Args : cur.TrimEnd() + " " + p.Args);
                AddedAll[key] = new Added { ActionName = a.Name, Field = field, Text = p.Args };
            }
            SaveAll(api, live, key, v);
            rep?.Line($"Launch options saved: {g.Name} – {p.Env.Count} variable(s){(p.Args.Length > 0 ? ", arguments: " + p.Args : "")}");
            return null;
        }

        private static void SaveAll(IPlayniteAPI api, Game live, string key, string v)
        {
            api.Database.Games.Update(live);
            Store.Save(AddedFile, AddedAll);
            if (string.IsNullOrWhiteSpace(v)) All.Remove(key); else All[key] = v.Trim();
            Store.Save(FileName, All);
        }

        private static string Field(GameAction a, string f) => f == "Arguments" ? a.Arguments : a.AdditionalArguments;
        private static void Field(GameAction a, string f, string v) { if (f == "Arguments") a.Arguments = v; else a.AdditionalArguments = v; }

        /// <summary>null = fine; otherwise one of a few fixed messages.</summary>
        public static string Validate(string text, out Parsed p)
        {
            p = new Parsed();
            if (string.IsNullOrWhiteSpace(text)) return null;
            if (text.Length > 1000) return L.T("Too long – at most 1000 characters");
            List<string> tokens;
            if (!Tokenize(text, out tokens)) return L.T("A quote is not closed");
            var marks = tokens.Count(t => t == "%command%");
            if (marks > 1) return L.T("%command% may appear only once");
            var args = tokens;
            if (marks == 1)
            {
                var i = tokens.IndexOf("%command%");
                foreach (var t in tokens.Take(i))
                {
                    var eq = t.IndexOf('=');
                    if (eq <= 0) return L.T("Before %command% only NAME=value entries are allowed");
                    var name = t.Substring(0, eq);
                    if (!Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_]{0,63}$")) return L.T("Invalid variable name: ") + name;
                    p.Env.Add(new KeyValuePair<string, string>(name, Unquote(t.Substring(eq + 1))));
                }
                args = tokens.Skip(i + 1).ToList();
            }
            p.Args = string.Join(" ", args);
            return null;
        }

        /// <summary>Split on spaces outside double quotes; quotes stay in the token (arguments are passed on as written).</summary>
        private static bool Tokenize(string s, out List<string> tokens)
        {
            tokens = new List<string>(); var cur = new StringBuilder(); var q = false;
            foreach (var c in s)
            {
                if (c == '"') { q = !q; cur.Append(c); continue; }
                if (char.IsWhiteSpace(c) && !q) { if (cur.Length > 0) { tokens.Add(cur.ToString()); cur.Clear(); } continue; }
                cur.Append(c);
            }
            if (cur.Length > 0) tokens.Add(cur.ToString());
            return !q;
        }
        private static string Unquote(string v) => v.Length >= 2 && v[0] == '"' && v[v.Length - 1] == '"' ? v.Substring(1, v.Length - 2) : v;

        // ---------- launch ----------
        /// <summary>Variables only (the arguments already sit in the play action).</summary>
        public static void Apply(Game g, Reporter rep)
        {
            try
            {
                Undo(null);
                var text = Get(g); if (text == null) return;
                var err = Validate(text, out var p);
                if (err != null) { rep?.Line($"Launch options of {g.Name} ignored: {err}"); return; }
                foreach (var kv in p.Env)
                {
                    envBefore.Add(new KeyValuePair<string, string>(kv.Key, Environment.GetEnvironmentVariable(kv.Key)));
                    Environment.SetEnvironmentVariable(kv.Key, kv.Value);
                }
                if (p.Env.Count > 0) rep?.Line($"Launch options: {g.Name} – {p.Env.Count} variable(s) set for the start");
            }
            catch (Exception e) { rep?.Line("Launch options: " + e.Message); Undo(rep); }
        }

        /// <summary>After the start (or a cancelled start): variables back as they were.</summary>
        public static void Undo(Reporter rep)
        {
            foreach (var kv in envBefore) try { Environment.SetEnvironmentVariable(kv.Key, kv.Value); } catch { }
            envBefore.Clear();
        }

        // ---------- editor ----------
        public static void Edit(IPlayniteAPI api, Game g, Action<string> changed)
        {
            string r = null;
            try
            {
                var res = HubOverlay.WithDialog(() => api.Dialogs.SelectString(L.T("Example: DXVK_HUD=fps %command% -windowed  ·  empty = none"), L.T("Launch options"), Get(g) ?? ""));
                if (res == null || !res.Result) return;
                r = res.SelectedString ?? "";
            }
            catch (Exception e) { HubPanels.Rep?.Line("Launch options input failed: " + e.Message); return; }
            var err = Set(api, g, r, HubPanels.Rep);
            if (err != null) { Toast.Info(L.T("Launch options not saved"), err, "\uE7BA"); HubSound.Play("error", 0.5); return; }
            changed?.Invoke(string.IsNullOrWhiteSpace(r) ? null : r.Trim());
        }
    }
}
