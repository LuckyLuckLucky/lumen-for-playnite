using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Shape = System.Windows.Shapes.Shape;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ConsoleHub
{
    /// <summary>
    /// 3.2 – Diagnose-Kanal für scripts\dev (nur mit Einstellung "Debug" = true in hub-einstellungen.json).
    /// Befehle kommen als Datei probe-cmd.txt ("id|befehl|argument") im Plugin-Datenordner, Antworten stehen in probe-out-&lt;id&gt;.json.
    ///   state          Fokus-Probe: Vordergrundfenster, Tastaturfokus (Typ/Name/Pfad), Overlay/Ebene, Dim-/Overlay-Schichten, Auffälligkeiten
    ///   mark|text      Markierung für die Bildzeit-Probe (z. B. der aktuelle Testschritt)
    ///   frames-start   Bildzeit-Probe starten (CompositionTarget.Rendering + UI-Thread-Latenz)
    ///   frames-stop    Auswertung: Ø-FPS, 1-%-Tiefstwert, schlechteste Bilder mit Markierung, je Schritt
    ///   ping           Lebenszeichen
    /// </summary>
    internal static class Diagnostics
    {
        internal static IPlayniteAPI Api;
        /// <summary>Zustand aus dem Plugin (Pad, Schnellmenü, Spiel ...).</summary>
        internal static Func<Dictionary<string, object>> Extra = () => null;
        internal static Action<string> Hub = _ => { };   // S5: host commands (OpenHub) for tests
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 30 };
        private static string dir, cmdFile;
        private static volatile bool run;
        public static bool Enabled { get; private set; }
        /// <summary>Im Testmodus (Debug) wird jeder Spielstart abgebrochen (OnGameStarting) und hier gezählt.</summary>
        public static int BlockedStarts;

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int n);

        public static void Start(string dataDir)
        {
            var cfg = HubSettings.Current;
            if (Enabled || !cfg.Debug) return;
            // Sicherung: Debug (= Spielstarts blockiert!) gilt nur befristet; ein vergessenes Debug darf die Konsole nicht lahmlegen
            if (!DateTime.TryParse(cfg.DebugUntil, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var until) || until < DateTime.Now)
            {
                cfg.Debug = false; cfg.DebugUntil = ""; HubSettings.Save();
                HubPanels.Rep?.Line("Debug had expired or had no deadline -> turned off");
                return;
            }
            Enabled = true; dir = dataDir; cmdFile = Path.Combine(dir, "probe-cmd.txt");
            try { File.Delete(cmdFile); } catch { }
            run = true;
            new Thread(Poll) { IsBackground = true, Name = "ConsoleHub-Probe" }.Start();
            HubPanels.Rep?.Line("Diagnostic channel active (debug)");
        }

        private static void Poll()
        {
            while (run)
            {
                try
                {
                    if (File.Exists(cmdFile))
                    {
                        string txt;
                        try { txt = File.ReadAllText(cmdFile); File.Delete(cmdFile); }
                        catch { Thread.Sleep(20); continue; }
                        var parts = txt.Trim().Split(new[] { '|' }, 3);
                        var id = parts[0]; var cmd = parts.Length > 1 ? parts[1] : ""; var arg = parts.Length > 2 ? parts[2] : "";
                        var disp = Application.Current?.Dispatcher;
                        if (disp != null) disp.BeginInvoke(new Action(() => Execute(id, cmd, arg)));
                    }
                }
                catch { }
                Thread.Sleep(30);
            }
        }

        /// <summary>Gleicher Weg per URI: playnite://consolehub/probe/&lt;befehl&gt;/&lt;argument&gt; (Ergebnis in probe-out-uri.json).</summary>
        public static void FromUri(string cmd, string arg)
        {
            if (!Enabled) { HubPanels.Rep?.Line("Probe: debug is off (hub-einstellungen.json -> Debug)"); return; }
            Application.Current.Dispatcher.BeginInvoke(new Action(() => Execute("uri", cmd, arg)));
        }

        private static void Execute(string id, string cmd, string arg)
        {
            var d = new Dictionary<string, object>();
            try
            {
                switch (cmd)
                {
                    case "ping": d["ok"] = true; break;
                    case "state": d = Snapshot(); break;
                    case "mark": mark = arg ?? ""; d["mark"] = mark; break;
                    case "do": d["done"] = Do(arg ?? ""); break;
                    case "focusables": d["items"] = Focusables(arg ?? ""); break;
                    case "media": d["platforms"] = MediaReport(); break;
                    case "frames-start": FramesStart(); d["started"] = true; break;
                    case "frames-stop": d = FramesStop(); break;
                    default: d["error"] = "unknown command: " + cmd; break;
                }
            }
            catch (Exception e) { d["error"] = e.ToString(); }
            d["id"] = id; d["cmd"] = cmd; d["time"] = DateTime.Now.ToString("HH:mm:ss.fff");
            try
            {
                var file = Path.Combine(dir, "probe-out-" + id + ".json");
                var tmp = file + ".tmp";
                File.WriteAllText(tmp, Json.Serialize(d), new UTF8Encoding(false));
                if (File.Exists(file)) File.Delete(file);
                File.Move(tmp, file);
            }
            catch (Exception e) { HubPanels.Rep?.Line("Probe output: " + e.Message); }
        }

        /// <summary>
        /// Test-Hilfen zum Zurücksetzen zwischen Szenarien (ohne neuen Prozess wie bei playnite://, der selbst den Fokus stiehlt):
        /// main | consoles | world/&lt;key&gt;[/&lt;konsole&gt;] | close | foreground | list/&lt;modus&gt;
        /// </summary>
        private static string Do(string what)
        {
            var p = what.Split('/');
            switch (p[0])
            {
                case "main": Worlds.ShowMainMenu(p.Length > 1 ? p[1] : null); return "main";
                case "consoles": Worlds.ShowConsoles(); return "consoles";
                case "setup": Setup.Open(); return "setup";   // P2
                case "world": Worlds.Enter(p.Length > 1 ? p[1] : "pc", p.Length > 2 ? Uri.UnescapeDataString(p[2]) : null); return "world " + (p.Length > 1 ? p[1] : "pc");
                case "models": Worlds.ShowModels((p.Length > 1 ? p[1] : "").Split(',')); return "models";   // R7: model orientation checks
                case "close": HubOverlay.Close(); return "close";
                case "exit": HubOverlay.ExitPlaynite(); return "exit";
                case "closedialogs":
                    {
                        // Playnite-Fenster (Spielmenü, Suche ...), die unter/neben dem Hub offen sind, schließen – nur Test-Aufräumen
                        var pw = HubOverlay.PlayniteWindow(); var closed = new List<string>();
                        foreach (var w in Application.Current.Windows.Cast<Window>().ToArray())
                        {
                            if (!w.IsVisible || w == pw || (w.Title ?? "").StartsWith("Konsolen-Hub")) continue;
                            if (w.GetType().Name == "ProgressWindow") continue;   // 4.0: Playnites Fortschritt (Import/Metadaten) nie abbrechen
                            closed.Add(w.GetType().Name);
                            try { w.Close(); } catch { }
                        }
                        return closed.Count == 0 ? "none" : string.Join(",", closed);
                    }
                case "foreground": { var w = HubOverlay.PlayniteWindow(); if (w != null) Native.ForceForeground(new System.Windows.Interop.WindowInteropHelper(w).Handle); return "foreground"; }
                case "list": { if (p.Length > 1) { HubSettings.Current.LastList = p[1]; HubSettings.Save(); Library.Apply(); } return "list"; }
                case "select":
                    {
                        // R4 test help: select a game by exact name (e.g. to screenshot one without a logo)
                        var name = p.Length > 1 ? Uri.UnescapeDataString(string.Join("/", p.Skip(1))) : "";
                        var g = Api.Database.Games.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                        if (g == null) return "not found";
                        Api.MainView.SelectGame(g.Id); return "select " + g.Name;
                    }
                case "focusinfo":
                    {
                        // 4.0 board parity debug: layers of the focused element (type, opacity chain, border backgrounds)
                        var fe = Application.Current.Windows.Cast<Window>().Where(w => w.IsVisible).Select(w => FocusManager.GetFocusedElement(w) as FrameworkElement).LastOrDefault(x => x != null && !(x is Window));
                        if (fe == null) return "none";
                        var sb = new StringBuilder(fe.GetType().Name + " '" + fe.Name + "' op=" + fe.Opacity);
                        Action<DependencyObject, int> walk = null;
                        walk = (d, depth) =>
                        {
                            if (depth > 8) return;
                            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
                            {
                                var c = VisualTreeHelper.GetChild(d, i);
                                if (c is Border b) sb.Append(" | " + b.Name + ":" + ((b.Background as SolidColorBrush)?.Color.ToString() ?? b.Background?.GetType().Name ?? "-") + " op=" + b.Opacity);
                                walk(c, depth + 1);
                            }
                        };
                        walk(fe, 0);
                        for (DependencyObject q = fe; q != null; q = VisualTreeHelper.GetParent(q)) if (q is UIElement u && (u.Opacity < 1 || u.OpacityMask != null)) sb.Append(" ^" + q.GetType().Name + " op=" + u.Opacity + (u.OpacityMask != null ? " mask" : ""));
                        var win = Window.GetWindow(fe); if (win != null) sb.Append(" win=" + win.GetType().Name + " op=" + win.Opacity);
                        return sb.ToString();
                    }
                case "bigart": BigArt.Open(Api); return "bigart";
                case "saver": Screensaver.Show(); return "saver";   // S5: screensaver smoke (S20)
                case "random": Hub("random"); return "random";
                case "asktest": HubOverlay.Ask(L.T("Test question"), L.T("Sample dialog for visual checks; both buttons only close it."), L.T("OK"), null, L.T("Cancel"), null, L.T("Library")); return "asktest";   // S5e: dialog capture (debug probe only)
                case "lang": HubSettings.Current.Language = p.Length > 1 && p[1] == "de" ? "de" : "en"; HubSettings.Save(); L.Reset(); return "lang " + HubSettings.Current.Language;   // S5c test (S23)   // S5: quick-menu "Zufälliges Spiel" action (selects only)
                default: return "unknown: " + what;
            }
        }

        /// <summary>4.0 S3R/R4: per platform: games, without cover / logo / background, and up to 5 example names without a logo.</summary>
        private static List<object> MediaReport()
        {
            var res = new List<object>();
            foreach (var grp in Api.Database.Games.Where(g => !g.Hidden).GroupBy(g => g.Platforms?.FirstOrDefault()?.Name ?? "(none)").OrderByDescending(x => x.Count()))
            {
                int noCover = 0, noLogo = 0, noBg = 0; var ex = new List<string>();
                foreach (var g in grp)
                {
                    if (string.IsNullOrEmpty(g.CoverImage)) noCover++;
                    if (string.IsNullOrEmpty(g.BackgroundImage)) noBg++;
                    if (GameMedia.Logo(g) == null) { noLogo++; if (ex.Count < 5) ex.Add(g.Name); }
                }
                res.Add(new Dictionary<string, object> { { "platform", grp.Key }, { "games", grp.Count() }, { "noCover", noCover }, { "noLogo", noLogo }, { "noBackground", noBg }, { "noLogoExamples", ex } });
            }
            return res;
        }

        private static string FirstText(DependencyObject n, int depth)
        {
            if (n == null || depth > 6) return null;
            if (n is TextBlock tb && !string.IsNullOrWhiteSpace(tb.Text)) return tb.Text.Length > 60 ? tb.Text.Substring(0, 60) : tb.Text;
            if (n is ContentControl cc && cc.Content is string s && s.Length > 0) return s;
            int c = 0; try { c = n is Visual ? VisualTreeHelper.GetChildrenCount(n) : 0; } catch { }
            for (int i = 0; i < c; i++) { var t = FirstText(VisualTreeHelper.GetChild(n, i), depth + 1); if (t != null) return t; }
            return null;
        }

        /// <summary>Alle sichtbaren, fokussierbaren Elemente (Erreichbarkeits-Test): scope "" = Playnite-Hauptfenster, "details" = nur die Detailansicht.</summary>
        private static List<object> Focusables(string scope)
        {
            var res = new List<object>(); var w = HubOverlay.PlayniteWindow(); if (w == null) return res;
            DependencyObject root = w;
            if (scope == "details") { var f = FindByName(w, "PART_ElemGameDetails"); if (f != null) root = f; }
            int budget = 20000;
            Walk(root, w, res, ref budget);
            return res;
        }
        internal static DependencyObject FindByName(DependencyObject n, string name)
        {
            if (n is FrameworkElement fe && fe.Name == name) return n;
            int c = 0; try { c = n is Visual ? VisualTreeHelper.GetChildrenCount(n) : 0; } catch { }
            for (int i = 0; i < c; i++) { var r = FindByName(VisualTreeHelper.GetChild(n, i), name); if (r != null) return r; }
            return null;
        }
        private static void Walk(DependencyObject n, Window w, List<object> res, ref int budget)
        {
            if (budget-- <= 0 || res.Count > 400) return;
            if (n is UIElement ue)
            {
                if (!ue.IsVisible) return;
                if (ue.Focusable && ue.IsEnabled && !(n is ScrollViewer) && !(n is Window))
                {
                    var fe = n as FrameworkElement; Point p = new Point();
                    try { p = ue.TransformToAncestor(w).Transform(new Point(0, 0)); } catch { }
                    if (fe == null || (fe.ActualWidth > 0 && fe.ActualHeight > 0))
                        res.Add(new Dictionary<string, object> { { "type", n.GetType().Name }, { "name", fe?.Name }, { "text", FirstText(n, 0) }, { "x", (int)p.X }, { "y", (int)p.Y }, { "w", (int)(fe?.ActualWidth ?? 0) }, { "h", (int)(fe?.ActualHeight ?? 0) }, { "focused", ue.IsKeyboardFocused }, { "tab", KeyboardNavigation.GetIsTabStop(ue) } });
                }
            }
            int c = 0; try { c = n is Visual ? VisualTreeHelper.GetChildrenCount(n) : 0; } catch { }
            for (int i = 0; i < c; i++) Walk(VisualTreeHelper.GetChild(n, i), w, res, ref budget);
        }

        // =========================== Fokus-/Zustands-Probe ===========================
        private static Dictionary<string, object> Snapshot()
        {
            var d = new Dictionary<string, object>();
            var issues = new List<string>();
            var ownPid = Process.GetCurrentProcess().Id;

            // Vordergrundfenster (Win32)
            var fgH = GetForegroundWindow(); GetWindowThreadProcessId(fgH, out var fgPid);
            var title = new StringBuilder(256); var cls = new StringBuilder(256);
            GetWindowText(fgH, title, 256); GetClassName(fgH, cls, 256);
            string pname = null; try { pname = Process.GetProcessById((int)fgPid).ProcessName; } catch { }
            bool fgOwn = fgPid == ownPid;
            d["foreground"] = new Dictionary<string, object> { { "handle", fgH.ToInt64() }, { "title", title.ToString() }, { "class", cls.ToString() }, { "pid", (int)fgPid }, { "process", pname }, { "isPlaynite", fgOwn } };

            var main = HubOverlay.PlayniteWindow();
            var hub = HubOverlay.Describe();
            d["hub"] = hub;
            var hubHandle = hub.ContainsKey("handle") ? Convert.ToInt64(hub["handle"]) : 0;

            // WPF-Fenster
            var wins = new List<object>(); var otherPlaynite = new List<string>();
            foreach (var w in Application.Current.Windows.Cast<Window>().ToArray())
            {
                long h = 0; try { h = new System.Windows.Interop.WindowInteropHelper(w).Handle.ToInt64(); } catch { }
                var kind = h != 0 && h == hubHandle ? "hub" : w.Title == "Konsolen-Hub Quick-Menü" ? "quickmenu" : w == main ? "playnite-main" : "playnite-other";
                if (kind == "playnite-other" && w.IsVisible) otherPlaynite.Add(w.GetType().Name);
                wins.Add(new Dictionary<string, object>
                {
                    { "kind", kind }, { "type", w.GetType().Name }, { "title", w.Title }, { "visible", w.IsVisible }, { "active", w.IsActive }, { "topmost", w.Topmost },
                    { "size", Math.Round(w.ActualWidth) + "x" + Math.Round(w.ActualHeight) }, { "pos", Math.Round(w.Left) + "," + Math.Round(w.Top) }, { "text", w.IsVisible ? FirstText(w, 0) : null }, { "opacity", w.Opacity }, { "owner", w.Owner?.GetType().Name },
                    { "logicalFocus", Describe(FocusManager.GetFocusedElement(w) as DependencyObject)?["short"] }
                });
            }
            d["windows"] = wins;

            // Tastaturfokus
            var kf = Keyboard.FocusedElement as DependencyObject;
            var kfd = Describe(kf);
            d["keyboardFocus"] = kfd;
            var zone = kfd == null ? null : (string)kfd["zoneKind"];

            // Playnite-ViewModel: alle Schalter, die gerade wahr sind
            var flags = new List<string>(); object vm = main?.DataContext;
            if (vm != null)
                foreach (var p in vm.GetType().GetProperties())
                    if (p.PropertyType == typeof(bool) && p.GetIndexParameters().Length == 0)
                        try { if ((bool)p.GetValue(vm)) flags.Add(p.Name); } catch { }
            d["playniteFlags"] = flags;

            // Ebene
            string level;
            bool hubOpen = hub.ContainsKey("isOpen") && (bool)hub["isOpen"];
            string stageHeading = Stage3D.Active?.Describe()["heading"] as string;
            if (!fgOwn) level = "external";
            else if (hubOpen) level = (string)hub["title"] == "stage" ? (stageHeading == "LUMEN" ? "main-menu" : "console-select") : "overlay:" + hub["title"];
            else if (otherPlaynite.Count > 0) level = "playnite-window:" + otherPlaynite[0];
            else if (flags.Contains("GameDetailsVisible")) level = "details";
            else if (flags.Contains("FilterPanelVisible") || flags.Contains("FilterAdditionalPanelVisible")) level = "filters";
            else if (flags.Contains("GameStatusVisible")) level = "game-status";
            else level = "shelf";
            d["level"] = level;
            d["stage"] = Stage3D.Active?.Describe();

            // Lumen
            var extra = Extra() ?? new Dictionary<string, object>();
            d["lumen"] = extra;
            d["selectedGame"] = Api?.MainView?.SelectedGames?.FirstOrDefault()?.Name;

            // Dim-/Overlay-Schichten: großflächige, sichtbare Flächen mit Farbe (Hub-Fenster + Playnite-Hauptfenster)
            var scrims = new List<object>();
            try
            {
                foreach (var w in Application.Current.Windows.Cast<Window>().ToArray())
                {
                    if (!w.IsVisible || w.ActualWidth < 100) continue;
                    int budget = 9000;
                    Scan(w, 1.0, w.ActualWidth, w.ActualHeight, scrims, ref budget, w.GetType().Name);
                }
            }
            catch (Exception e) { scrims.Add("Scan error: " + e.Message); }
            d["scrims"] = scrims.Take(25).ToList();

            // Auffälligkeiten (für die Szenarien des Smoke-Tests)
            if (!fgOwn) issues.Add("foreground-not-playnite");
            // 3.2: Playnite setzt ChildOpened, wenn ein Fenster ein WPF-Besitzer-Fenster hat -> BorderDim dunkelt den ganzen Bildschirm ab (Fehler "alles zu dunkel")
            if (level == "shelf" && flags.Contains("ChildOpened")) issues.Add("dim-layer-stuck:ChildOpened");
            if (fgOwn && kf == null && !hubOpen) issues.Add("no-keyboard-focus");   // Hub-Overlays werden per Controller-Umleitung bedient, nicht ueber Tastaturfokus
            if (hub.ContainsKey("visible") && (bool)hub["visible"] && !hubOpen && !(bool)hub["fading"]) issues.Add("hub-window-visible-but-closed");
            if (hub.ContainsKey("visible") && (bool)hub["visible"] && !(bool)hub["hasContent"]) issues.Add("hub-window-visible-without-content");
            if (hub.ContainsKey("dimOpacity") && !hubOpen && !(bool)hub["fading"] && Convert.ToDouble(hub["dimOpacity"]) > 0.05 && (bool)hub["visible"]) issues.Add("dim-layer-stuck");
            if (hubOpen && otherPlaynite.Count > 0) issues.Add("playnite-window-under-overlay:" + otherPlaynite[0]);
            if (level == "shelf" && zone != null && zone != "games") issues.Add("focus-not-on-games:" + zone);
            if (extra.ContainsKey("padMenuActive") && (bool)extra["padMenuActive"] && !hubOpen && !(extra.ContainsKey("quickMenuOpen") && (bool)extra["quickMenuOpen"])) issues.Add("pad-redirect-without-overlay");
            if (hubOpen && extra.ContainsKey("padMenuActive") && !(bool)extra["padMenuActive"]) issues.Add("overlay-open-but-pad-not-captured");
            d["issues"] = issues;

            HubPanels.Rep?.Line($"Probe state: level={level}, focus={kfd?["short"] ?? "null"}, zone={zone ?? "-"}, overlay={(hubOpen ? hub["title"] : "-")}, issues=[{string.Join(",", issues)}]");
            return d;
        }

        private static string Short(DependencyObject o)
        {
            var fe = o as FrameworkElement;
            var s = o.GetType().Name;
            if (fe != null && !string.IsNullOrEmpty(fe.Name)) s += "#" + fe.Name;
            return s;
        }

        private static DependencyObject Parent(DependencyObject o)
        {
            if (o == null) return null;
            DependencyObject p = null;
            try { if (o is Visual || o is System.Windows.Media.Media3D.Visual3D) p = VisualTreeHelper.GetParent(o); } catch { }
            return p ?? (o is FrameworkContentElement fce ? fce.Parent : o is FrameworkElement f ? (f.Parent ?? f.TemplatedParent) : null);
        }

        private static readonly HashSet<string> GenericParts = new HashSet<string> { "PART_MainHost", "PART_ViewHost", "PART_ScrollContentPresenter", "PART_ContentPresenter", "PART_Root" };
        private static readonly string[] KnownZones = { "PART_ListGameItems", "PART_ElemGameDetails", "PART_ButtonNotifications", "PART_ButtonMainMenu", "PART_ButtonProgramUpdate", "PART_FilterPresetSelector",
            "ConsoleHub_TopBar", "ConsoleHub_BigArtButton", "PART_ButtonInstall", "PART_ButtonPlay", "PART_ButtonDetails", "PART_ButtonGameOptions", "PART_ButtonSearch", "PART_ButtonFilter" };

        private static Dictionary<string, object> Describe(DependencyObject o)
        {
            if (o == null) return null;
            var path = new List<string>(); string zoneName = null, nearest = null; int n = 0;
            var names = new HashSet<string>();
            for (var c = o; c != null && n < 40; c = Parent(c), n++)
            {
                path.Add(Short(c));
                var fe = c as FrameworkElement;
                if (fe == null || string.IsNullOrEmpty(fe.Name)) continue;
                names.Add(fe.Name);
                if (nearest == null && (fe.Name.StartsWith("PART_") || fe.Name.StartsWith("ConsoleHub_")) && !GenericParts.Contains(fe.Name)) nearest = fe.Name;
            }
            zoneName = KnownZones.FirstOrDefault(z => names.Contains(z)) ?? nearest;
            string kind;
            switch (zoneName)
            {
                case "PART_ListGameItems": kind = "games"; break;
                case "PART_ButtonNotifications": case "PART_ButtonMainMenu": case "PART_ButtonProgramUpdate": case "PART_FilterPresetSelector": case "ConsoleHub_TopBar": case "ConsoleHub_BigArtButton": kind = "topbar"; break;
                case "PART_ButtonInstall": case "PART_ButtonPlay": case "PART_ButtonDetails": case "PART_ButtonGameOptions": case "PART_ButtonSearch": case "PART_ButtonFilter": kind = "bottombar"; break;
                case "PART_ElemGameDetails": kind = "details"; break;
                case null: kind = o is Window ? "window" : "unknown"; break;
                default: kind = "other"; break;
            }
            string dc = null;
            var dce = (o as FrameworkElement)?.DataContext;
            if (dce != null && !(dce is string)) { var nm = dce.GetType().GetProperty("Name")?.GetValue(dce) as string; dc = dce.GetType().Name + (nm != null ? ":" + (nm.Length > 40 ? nm.Substring(0, 40) : nm) : ""); }
            return new Dictionary<string, object>
            {
                { "type", o.GetType().Name }, { "name", (o as FrameworkElement)?.Name }, { "automationId", (o as FrameworkElement) != null ? AutomationProperties.GetAutomationId(o) : null },
                { "dataContext", dc }, { "zone", zoneName }, { "zoneKind", kind }, { "short", Short(o) + (zoneName != null && zoneName != (o as FrameworkElement)?.Name ? " in " + zoneName : "") },
                { "path", string.Join(" < ", path.Take(14)) }
            };
        }

        private static void Scan(DependencyObject n, double effOpacity, double w, double h, List<object> res, ref int budget, string path)
        {
            if (budget-- <= 0) return;
            var fe = n as FrameworkElement;
            double op = effOpacity;
            if (fe != null)
            {
                if (fe.Visibility != Visibility.Visible) return;
                op *= fe.Opacity;
                if (op < 0.02) return;
                if (fe.ActualWidth >= w * 0.9 && fe.ActualHeight >= h * 0.9)
                {
                    Brush bg = (fe as Panel)?.Background ?? (fe as Border)?.Background ?? (fe as Control)?.Background ?? (fe as Shape)?.Fill;
                    if (bg != null)
                    {
                        double a = 0; string col = bg.GetType().Name;
                        if (bg is SolidColorBrush sb) { a = sb.Color.A / 255.0; col = sb.Color.ToString(); }
                        else if (bg is GradientBrush gb && gb.GradientStops.Count > 0) a = gb.GradientStops.Max(g => g.Color.A) / 255.0;
                        else a = 1;
                        double eff = a * op * bg.Opacity;
                        if (eff >= 0.08) res.Add(new Dictionary<string, object> { { "path", path.Length > 150 ? "…" + path.Substring(path.Length - 150) : path }, { "type", fe.GetType().Name }, { "name", fe.Name }, { "brush", col }, { "effectiveAlpha", Math.Round(eff, 2) } });
                    }
                }
                if (!string.IsNullOrEmpty(fe.Name)) path += "/" + fe.Name; else if (fe is Window || fe is Panel || fe is Border) path += "/" + fe.GetType().Name;
            }
            int cnt = 0; try { cnt = (n is Visual) ? VisualTreeHelper.GetChildrenCount(n) : 0; } catch { }
            for (int i = 0; i < cnt; i++)
            {
                DependencyObject c = null; try { c = VisualTreeHelper.GetChild(n, i); } catch { }
                if (c != null) Scan(c, op, w, h, res, ref budget, path);
            }
        }

        // =========================== Bildzeit-Probe ===========================
        private struct FrameRec { public double T, Dt; public string Mark; }
        private static string mark = "";
        private static bool framing;
        private static Stopwatch sw;
        private static readonly List<FrameRec> frames = new List<FrameRec>();
        private static readonly List<FrameRec> lat = new List<FrameRec>();
        private static TimeSpan lastRender; private static double lastT;
        private static Thread latThread;

        private static void FramesStart()
        {
            if (framing) FramesStop();
            frames.Clear(); lat.Clear(); lastRender = TimeSpan.Zero; sw = Stopwatch.StartNew(); lastT = 0; framing = true;
            CompositionTarget.Rendering += OnRender;
            // UI-Thread-Latenz: alle 20 ms eine Nachricht mit Eingabe-Priorität einstellen und messen, wann sie ankommt
            var disp = Application.Current.Dispatcher;
            latThread = new Thread(() =>
            {
                while (framing)
                {
                    var posted = sw.Elapsed.TotalMilliseconds; var m = mark;
                    disp.BeginInvoke(new Action(() =>
                    {
                        if (!framing) return;
                        var now = sw.Elapsed.TotalMilliseconds;
                        lock (lat) if (lat.Count < 200000) lat.Add(new FrameRec { T = now, Dt = now - posted, Mark = m });
                    }), DispatcherPriority.Input);
                    Thread.Sleep(20);
                }
            }) { IsBackground = true, Name = "ConsoleHub-LatencyProbe" };
            latThread.Start();
        }

        private static void OnRender(object s, EventArgs e)
        {
            var re = e as RenderingEventArgs;
            if (re != null) { if (re.RenderingTime == lastRender) return; lastRender = re.RenderingTime; }
            var t = sw.Elapsed.TotalMilliseconds;
            if (lastT > 0 && frames.Count < 400000) frames.Add(new FrameRec { T = t, Dt = t - lastT, Mark = mark });
            lastT = t;
        }

        private static double Pct(List<double> sorted, double p) => sorted.Count == 0 ? 0 : sorted[Math.Min(sorted.Count - 1, (int)Math.Floor(p * sorted.Count))];

        private static Dictionary<string, object> FramesStop()
        {
            var d = new Dictionary<string, object>();
            if (!framing) { d["error"] = "Frame-time probe did not run"; return d; }
            framing = false; CompositionTarget.Rendering -= OnRender;
            var total = sw.Elapsed.TotalMilliseconds;
            var list = frames.ToList();
            List<FrameRec> lt; lock (lat) lt = lat.ToList();
            d["durationMs"] = Math.Round(total); d["frames"] = list.Count;
            if (list.Count > 0)
            {
                var dts = list.Select(f => f.Dt).OrderBy(x => x).ToList();
                var span = list.Last().T - (list.First().T - list.First().Dt);
                var worst1 = dts.Skip((int)(dts.Count * 0.99)).DefaultIfEmpty(dts.Last()).Average();
                d["fpsAvg"] = Math.Round(list.Count / (span / 1000.0), 1);
                d["fps1PctLow"] = Math.Round(1000.0 / Math.Max(1, worst1), 1);
                d["frameMsP50"] = Math.Round(Pct(dts, 0.5), 1); d["frameMsP95"] = Math.Round(Pct(dts, 0.95), 1); d["frameMsP99"] = Math.Round(Pct(dts, 0.99), 1);
                d["frameMsMax"] = Math.Round(dts.Last(), 1);
                d["framesOver33ms"] = dts.Count(x => x > 33.4); d["framesOver50ms"] = dts.Count(x => x > 50); d["framesOver100ms"] = dts.Count(x => x > 100);
                d["worstFrames"] = list.OrderByDescending(f => f.Dt).Take(10).Select(f => new Dictionary<string, object> { { "atMs", Math.Round(f.T) }, { "ms", Math.Round(f.Dt, 1) }, { "during", f.Mark } }).ToList();
                d["perMark"] = list.GroupBy(f => f.Mark).Select(g => new Dictionary<string, object>
                {
                    { "mark", g.Key }, { "frames", g.Count() }, { "fps", Math.Round(g.Count() / Math.Max(0.001, g.Sum(f => f.Dt) / 1000.0), 1) },
                    { "maxMs", Math.Round(g.Max(f => f.Dt), 1) }, { "over100ms", g.Count(f => f.Dt > 100) }
                }).ToList();
            }
            if (lt.Count > 0)
            {
                var ls = lt.Select(f => f.Dt).OrderBy(x => x).ToList();
                d["uiLatencyMsP95"] = Math.Round(Pct(ls, 0.95), 1); d["uiLatencyMsMax"] = Math.Round(ls.Last(), 1);
                d["uiLatencyOver50ms"] = ls.Count(x => x > 50); d["uiLatencyOver100ms"] = ls.Count(x => x > 100);
                d["worstUiLatency"] = lt.OrderByDescending(f => f.Dt).Take(5).Select(f => new Dictionary<string, object> { { "atMs", Math.Round(f.T) }, { "ms", Math.Round(f.Dt, 1) }, { "during", f.Mark } }).ToList();
            }
            d["renderTier"] = RenderCapability.Tier >> 16;
            HubPanels.Rep?.Line($"Probe frames: {list.Count} frames, avg {(d.ContainsKey("fpsAvg") ? d["fpsAvg"] : 0)} FPS, 1% low {(d.ContainsKey("fps1PctLow") ? d["fps1PctLow"] : 0)}, >100ms: {(d.ContainsKey("framesOver100ms") ? d["framesOver100ms"] : 0)}");
            return d;
        }
    }
}
