using Playnite.SDK;
using Playnite.SDK.Controls;
using Playnite.SDK.Models;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ConsoleHub
{
    /// <summary>
    /// Theme element "ConsoleHub_Extras" in the details drawer: row of chips (trailer, play time, achievements, mods, links).
    /// A chip opens a panel below it. Data: trailer from ExtraMetadata, play time (HowLongToBeat) and achievements
    /// (SuccessStory) from the locally stored data of these extensions – no account, no login needed.
    /// </summary>
    public class ExtrasControl : PluginUserControl
    {
        internal static IPlayniteAPI Api;
        private const string HltbId = "e08cd51f-9c9a-4ee3-a094-fde03b55492f", SuccessId = "cebe6d32-8c46-4459-b993-5a5189d60788";
        private static readonly FontFamily Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        private static ControlTemplate chipTemplate, rowTemplate;

        private readonly WrapPanel chips = new WrapPanel { Margin = new Thickness(4, 0, 0, 0) };
        // 4.0 S3R/F6: opened chip panel = quiet surface, no border (concept v2 "no boxes")
        private readonly Border panel = new Border { Margin = new Thickness(0, 6, 0, 18), CornerRadius = new CornerRadius(Tokens.RadiusL), Visibility = Visibility.Collapsed,
                                                    Background = new SolidColorBrush(Tokens.White(0x0D)), Padding = new Thickness(20, 16, 20, 18) };
        private MediaElement video;
        private Game game;
        private string openKeyField;
        private string openKey { get { return openKeyField; } set { openKeyField = value; OpenPanelKey = value; } }
        /// <summary>Diagnostics only: which panel is currently open.</summary>
        internal static volatile string OpenPanelKey;
        private readonly Dictionary<string, Button> chipByKey = new Dictionary<string, Button>();

        internal static ExtrasControl Current;
        internal static bool HasOpenPanel => Current != null && Current.openKey != null && Current.IsVisible;
        private DateTime lastToggle = DateTime.MinValue;

        /// <summary>3.2 (N5c): Ⓐ on the chip/button in the panel that currently has keyboard focus. Playnite does not pass Ⓐ on to custom buttons -> Lumen triggers it itself.</summary>
        internal static void ActivateFocused()
        {
            var c = Current; if (c == null || !c.IsVisible) return;
            var fe = Keyboard.FocusedElement as Button; if (fe == null || !c.IsAncestorOf(fe)) return;
            fe.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, fe));
        }

        public ExtrasControl()
        {
            Current = this;
            var sp = new StackPanel();
            sp.Children.Add(chips); sp.Children.Add(panel);
            Content = sp;
            IsVisibleChanged += (s, e) => { if (!IsVisible) Close(); };
            Unloaded += (s, e) => Close();
            Loaded += (s, e) => ScaleDescription();   // 1.3-1
            HookInput();
        }

        /// <summary>1.3-1: the details description (Playnite's HtmlTextView, PART_HtmlDescription) follows Settings → Text size.
        /// Its HtmlFontSize does not take a dynamic resource, so it is set here once the details view is loaded (theme value 18).</summary>
        private void ScaleDescription()
        {
            try
            {
                DependencyObject root = this;
                while (VisualTreeHelper.GetParent(root) is DependencyObject up) root = up;
                var html = Find(root, "PART_HtmlDescription");
                var prop = html?.GetType().GetProperty("HtmlFontSize");
                if (prop == null || !prop.CanWrite) return;
                var size = Math.Round(18 * Tokens.TextScale);   // whole pixels: HtmlTextView writes the size into CSS, a decimal comma (German locale) breaks it
                if (prop.PropertyType == typeof(double)) prop.SetValue(html, size);
                else if (prop.PropertyType == typeof(int)) prop.SetValue(html, (int)Math.Round(size));
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Text size: description"); }
        }

        private static FrameworkElement Find(DependencyObject d, string name)
        {
            if (d is FrameworkElement fe && fe.Name == name) return fe;
            int n = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++) { var r = Find(VisualTreeHelper.GetChild(d, i), name); if (r != null) return r; }
            return null;
        }

        // 4.0 (N5d): Ⓑ with an open panel closes only the panel. Playnite sends controller buttons as its own
        // GameControllerInputEventArgs (KeyEventArgs) through InputManager.ProcessInput to a binding of the details view
        // (no normal key/routed event, see BLOCKED.md). Intercept earlier: InputManager.PreProcessInput.
        private static bool preHooked;
        private static void HookInput()
        {
            if (preHooked) return; preHooked = true;
            try { InputManager.Current.PreProcessInput += OnPreProcessInput; }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Extras: PreProcessInput"); }
        }

        private static System.Reflection.PropertyInfo cancelBinding; private static bool cancelLookedUp;
        private static void OnPreProcessInput(object sender, PreProcessInputEventArgs e)
        {
            try
            {
                if (!HasOpenPanel) return;
                var input = e.StagingItem.Input;
                if (input == null || input.GetType().Name != "GameControllerInputEventArgs") return;
                if (input.RoutedEvent != Keyboard.PreviewKeyDownEvent && input.RoutedEvent != Keyboard.KeyDownEvent) return;
                var t = input.GetType();
                var button = t.GetProperty("Button")?.GetValue(input);
                var state = t.GetProperty("State")?.GetValue(input)?.ToString();
                if (!cancelLookedUp)
                {
                    cancelLookedUp = true;
                    var g = t.Assembly.GetType("Playnite.Input.GameControllerGesture");
                    cancelBinding = g?.GetProperty("CancellationBinding", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                }
                var cancel = cancelBinding?.GetValue(null);
                var isCancel = button != null && (cancel != null ? Equals(button, cancel) : button.ToString() == "B");
                ConsoleHubPlugin.Log.Info($"Extras: controller {button} {state} {input.RoutedEvent?.Name} with field open (cancel button {cancel ?? "?"})");
                if (!isCancel || (state != null && state != "Pressed")) return;
                e.Cancel();
                HubOverlay.LastPadInput = DateTime.Now;
                var c = Current; var key = c.openKey;
                c.Close();
                c.Dispatcher.BeginInvoke(new Action(() => { if (key != null && c.chipByKey.TryGetValue(key, out var chip)) chip.Focus(); }), System.Windows.Threading.DispatcherPriority.Input);
                ConsoleHubPlugin.Log.Info("Extras: Ⓑ with field open '" + key + "' -> field closed only");
            }
            catch (Exception ex) { ConsoleHubPlugin.Log.Warn(ex, "Extras: input"); }
        }

        public override void GameContextChanged(Game oldContext, Game newContext)
        {
            if (oldContext?.Id == newContext?.Id && chips.Children.Count > 0) return;
            Close();
            game = newContext;
            chips.Children.Clear(); chipByKey.Clear();
            if (game == null) { Visibility = Visibility.Collapsed; return; }
            // 4.0 (P01): file/JSON checks (trailer, play time, achievements, manual search in the game folder ...) in the background,
            // chips afterwards on the UI thread - opening the details no longer waits for the disk
            var g = game; var gen = ++contextGen; var swCtx = System.Diagnostics.Stopwatch.StartNew();
            // 4.0 (S3.4/P01): keep the chip row's last height reserved while the chips load - switching Collapsed -> Visible
            // re-laid out the whole details drawer (incl. the HTML description) ~0.5 s after opening = one 150 ms frame
            if (lastChipsHeight > 0) { chips.MinHeight = lastChipsHeight; Visibility = Visibility.Visible; Margin = new Thickness(0, -14, 0, 18); }
            else Visibility = Visibility.Collapsed;
            System.Threading.Tasks.Task.Run(() =>
            {
                var list = new List<string[]>();
                try
                {
                    var app = IsApp(g);
                    if (UpdateScanner.Get(g.Id) != null) list.Add(new[] { "update", "", L.D("Update verfügbar") });
                    if (Trailer(g) != null) list.Add(new[] { "trailer", "", "Trailer" });
                    if (MoreData.ReadTtb(g.Id) != null || Hltb(g) != null) list.Add(new[] { "hltb", "", L.T("Time to beat") });
                    var ach = Achievements(g);
                    if (ach != null && ach.Count > 0) list.Add(new[] { "ach", "", L.T($"Achievements  {ach.Count(a => a.Unlocked)}/{ach.Count}") });
                    if (!app) list.Add(new[] { "mods", "", "Mods" });
                    if (!app && Manuals.Current?.Find(g) != null) list.Add(new[] { "manual", "", L.T("Manual") });
                    if (!app) { var lb = SaveBackup.LastBackup(g.Id); list.Add(new[] { "saves", "", L.T("Saves") + (lb.HasValue ? " · " + lb.Value.ToString("d", L.Culture) : "") }); }   // 1.4-6: last backup
                    if (!app && g.IsInstalled) list.Add(new[] { "settings", "", L.T("Display & sound") });
                    if (g.IsInstalled && Effects.Supported(g)) list.Add(new[] { "effects", "", L.T("Start with effects") });
                    if ((Duplicates.Current?.Versions(g.Id).Count ?? 0) > 1) list.Add(new[] { "versions", "", L.T("Versions") });
                    if (g.Links != null && g.Links.Any(l => !string.IsNullOrWhiteSpace(l.Url))) list.Add(new[] { "links", "", "Links" });
                }
                catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Extras"); }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (gen != contextGen || game == null || game.Id != g.Id) return;   // a different game in the meantime
                    var swUi = System.Diagnostics.Stopwatch.StartNew();
                    chips.Children.Clear(); chipByKey.Clear();
                    try { foreach (var c in list) Chip(c[0], c[1], c[2]); } catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Extras"); }
                    Visibility = chips.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                    Margin = new Thickness(0, -14, 0, chips.Children.Count > 0 ? 18 : 0);
                    chips.MinHeight = 0;
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (gen == contextGen && chips.ActualHeight > 0) lastChipsHeight = chips.ActualHeight;
                        if (swUi.ElapsedMilliseconds > 40) ConsoleHubPlugin.Log.Info($"Extras: chips + layout {swUi.ElapsedMilliseconds} ms (since context {swCtx.ElapsedMilliseconds} ms)");
                    }), System.Windows.Threading.DispatcherPriority.Loaded);
                }));
            });
        }
        private int contextGen;
        private static double lastChipsHeight;

        private static bool IsApp(Game g) => g.Platforms != null && g.Platforms.Any(p => p.Name == "Apps");

        // ---------- Chips ----------
        private void Chip(string key, string icon, string label)
        {
            if (chipTemplate == null) chipTemplate = (ControlTemplate)XamlReader.Parse(ChipXaml);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = icon, FontFamily = Icons, FontSize = 17, Margin = new Thickness(0, 1, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = label, FontSize = 17, VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Template = chipTemplate, Content = row, Margin = new Thickness(0, 0, 12, 10), FocusVisualStyle = null, Cursor = Cursors.Hand };
            b.Click += (s, e) => Toggle(key);
            // 3.2 (R7): Ⓐ arrives as Enter/Space; do not rely on the click behaviour (in the test Ⓐ on a chip had no effect)
            b.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter || e.Key == Key.Space) { e.Handled = true; Toggle(key); } };
            b.GotKeyboardFocus += (s, e) => b.BringIntoView();
            // 4.0 S3R/F6: dark ink on the focused light pill - set directly (Playnite's implicit TextBlock style beats inherited TextElement.Foreground)
            Action<bool> ink = f => { foreach (var tb in row.Children.OfType<TextBlock>()) tb.Foreground = f ? Tokens.Brush(Tokens.PillText) : HubOverlay.TextBrush; };
            b.GotKeyboardFocus += (s, e) => ink(true);
            b.LostKeyboardFocus += (s, e) => ink(false);
            ink(false);
            chipByKey[key] = b;
            chips.Children.Add(b);
        }

        private void Toggle(string key)
        {
            // Ⓐ can arrive by two paths (key from Playnite + Lumen's own pad path) -> execute only once
            if ((DateTime.Now - lastToggle).TotalMilliseconds < 350) return;
            lastToggle = DateTime.Now;
            switch (key)
            {
                case "manual": Manuals.Current?.Open(game); return;
                case "saves": if (SaveBackup.Current != null) { var g0 = game; HubOverlay.Show(L.T("Looking for backups …"), new[] { new OverlayItem { Icon = "\uE895", Text = g0.Name } }, OverlayLayout.Center); System.Threading.Tasks.Task.Run(() => SaveBackup.Current.ShowRestore(g0)); } return;
                case "settings": GameSettings.Edit(game); return;
                case "effects": Effects.Choose(game); return;
                case "versions":
                    {
                        var vs = Duplicates.Current.Versions(game.Id);
                        HubOverlay.Show(L.T("Versions"), vs.Select(v => { var vv = v; return new OverlayItem { Icon = "\uE7FC", Text = Duplicates.Console(v), Value = v.IsInstalled ? L.T("installed") : L.T("not installed"), Sub = v.Name, Invoke = () => { HubOverlay.Close(); if (vv.IsInstalled) Api.StartGameSafe(vv.Id); } }; }), OverlayLayout.Center, game.Name + L.T(" exists for several consoles – Ⓐ starts this version"));
                        return;
                    }
            }
            var same = openKey == key;
            Close();
            if (same) return;
            openKey = key;
            if (chipByKey.TryGetValue(key, out var b)) b.Tag = "on";
            UIElement body = null;
            try
            {
                switch (key)
                {
                    case "update": body = UpdateView(); break;
                    case "trailer": body = TrailerView(); break;
                    case "hltb": body = HltbView(); break;
                    case "ach": body = AchievementView(); break;
                    case "mods": body = ModsView(); break;
                    case "links": body = LinksView(); break;
                }
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Extras " + key); }
            if (body == null) { Close(); return; }
            // plain text lines of a panel (title, info, hints) had Playnite's implicit dark TextBlock colour - give them the overlay ink
            if (body is Panel bp) foreach (var tb in bp.Children.OfType<TextBlock>().Where(t => t.ReadLocalValue(TextBlock.ForegroundProperty) == DependencyProperty.UnsetValue)) tb.Foreground = HubOverlay.TextBrush;
            panel.Child = body;
            panel.Visibility = Visibility.Visible;
            panel.BringIntoView();
        }

        private void Close()
        {
            if (video != null)
            {
                try { video.Stop(); video.Close(); } catch { }
                video = null;
                MusicPlayer.Current?.SetVideoPlaying(false);
            }
            foreach (var c in chipByKey.Values) c.Tag = null;
            openKey = null;
            panel.Child = null;
            panel.Visibility = Visibility.Collapsed;
        }

        // ---------- Update ----------
        private UIElement UpdateView()
        {
            var i = UpdateScanner.Get(game.Id);
            if (i == null) return null;
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = i.Title, FontSize = 19, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            if (i.Recomp)   // 1.5-4: recomp port - link to the release page only, Lumen never downloads it
            {
                sp.Children.Add(new TextBlock { Text = L.T($"Installed: {i.InstalledVersion}  ·  latest release: {i.LatestVersion} (from {i.PatchDate:dd.MM.yyyy})"), FontSize = 15, Opacity = 0.85, Margin = new Thickness(0, 6, 0, 8), TextWrapping = TextWrapping.Wrap });
                if (!string.IsNullOrEmpty(i.Notes)) sp.Children.Add(Action("", L.T("Read release notes in fullscreen"), () => HubPanels.PatchNotes(game)));
                if (!string.IsNullOrEmpty(i.Url)) sp.Children.Add(Action("", L.T("Open release page in browser"), () => Open(i.Url)));
                sp.Children.Add(Action("", L.T("Ignore this update"), () => { HubSettings.Current.IgnoredUpdates.Add(game.Id.ToString()); HubSettings.Save(); UpdateScanner.Forget(game.Id); Close(); }));
                sp.Children.Add(Hint(L.T("Checked once a day against the project's latest GitHub release (no account). Update it with its launcher; the notice disappears on the next check.")));
                return sp;
            }
            if (i.Exact)
                sp.Children.Add(new TextBlock { Text = L.T($"Verified exactly: your version is build {i.InstalledBuild}, the latest is build {i.LatestBuild} (from {i.PatchDate:dd.MM.yyyy})."), FontSize = 15, Opacity = 0.85, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap });
            else
                sp.Children.Add(new TextBlock { Text = L.T("Estimated: your copy has no build number, so the date of your game files is compared with the current Steam build."), FontSize = 15, Opacity = 0.75, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap });
            sp.Children.Add(new TextBlock { Text = L.T($"Patch from {i.PatchDate:dd.MM.yyyy} – your game files are from {i.Installed:dd.MM.yyyy}") +
                                                  (i.Count > 1 ? L.T($" ({i.Count} patches since)") : ""), FontSize = 15, Opacity = 0.75, Margin = new Thickness(0, 6, 0, 8), TextWrapping = TextWrapping.Wrap });
            sp.Children.Add(Action("\uE8A5", L.T("Read patch notes in fullscreen (since your version)"), () => HubPanels.PatchNotes(game)));
            if (!string.IsNullOrEmpty(i.Url)) sp.Children.Add(Action("\uE774", L.T("Open patch notes in browser"), () => Open(i.Url)));
            sp.Children.Add(Action("\uE8F8", L.T("Ignore this update"), () => { HubSettings.Current.IgnoredUpdates.Add(game.Id.ToString()); HubSettings.Save(); UpdateScanner.Forget(game.Id); Close(); }));
            sp.Children.Add(Hint(L.T("Checked daily against the official patch announcements in the Steam store. After updating, the notice disappears on the next run.")));
            return sp;
        }

        // ---------- Trailer ----------
        internal static string Trailer(Game g)
        {
            var dir = Path.Combine(Api.Paths.ConfigurationPath, "ExtraMetadata", "games", g.Id.ToString());
            foreach (var n in new[] { "VideoTrailer.mp4", "VideoMicrotrailer.mp4" })
            {
                var f = Path.Combine(dir, n);
                if (File.Exists(f)) return f;
            }
            return null;
        }

        private UIElement TrailerView()
        {
            var f = Trailer(game);
            if (f == null) return null;
            video = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, Stretch = Stretch.Uniform, Volume = 0.8, Source = new Uri(f) };
            video.MediaEnded += (s, e) => { if (video != null) { video.Position = TimeSpan.Zero; video.Play(); } };
            MusicPlayer.Current?.SetVideoPlaying(true);
            video.Play();
            var host = new Border { CornerRadius = new CornerRadius(Tokens.RadiusS), ClipToBounds = true, Height = 370, Background = Brushes.Black, Child = video };
            var sp = new StackPanel();
            sp.Children.Add(host);
            sp.Children.Add(Hint(L.T("Trailer is looping – press the chip again to close.")));
            return sp;
        }

        // ---------- Play time (HowLongToBeat data) ----------
        private static Dictionary<string, object> ReadJson(string pluginId, string sub, Game g)
        {
            try
            {
                var f = Path.Combine(Api.Paths.ExtensionsDataPath, pluginId, sub, g.Id + ".json");
                if (!File.Exists(f)) return null;
                return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(f)) as Dictionary<string, object>;
            }
            catch { return null; }
        }

        private static Dictionary<string, object> Hltb(Game g)
        {
            var j = ReadJson(HltbId, "HowLongToBeat", g);
            var item = (j?["Items"] as IEnumerable)?.OfType<Dictionary<string, object>>().FirstOrDefault();
            var d = item != null && item.TryGetValue("GameHltbData", out var x) ? x as Dictionary<string, object> : null;
            if (d == null) return null;
            return Sec(d, "MainStory") + Sec(d, "MainExtra") + Sec(d, "Completionist") > 0 ? item : null;
        }

        private static long Sec(Dictionary<string, object> d, string key)
        {
            foreach (var k in new[] { key + "Classic", key + "Median", key + "Average" })
                if (d.TryGetValue(k, out var v) && v != null && Convert.ToInt64(v) > 0) return Convert.ToInt64(v);
            return 0;
        }

        private static string Dur(long sec)
        {
            if (sec <= 0) return "–";
            var h = sec / 3600; var m = sec % 3600 / 60;
            return h > 0 ? (m >= 30 && h < 10 ? L.T($"{h}.5 h") : L.T($"{h} h")) : L.T($"{m} min");
        }

        private UIElement HltbView()
        {
            var ttb = MoreData.ReadTtb(game.Id);
            if (ttb != null)
            {
                var g3 = new UniformGrid { Columns = 3 };
                g3.Children.Add(Stat(L.T("Hasty"), Dur(ttb.Hastily)));
                g3.Children.Add(Stat("Normal", Dur(ttb.Normally)));
                g3.Children.Add(Stat("100 %", Dur(ttb.Completely)));
                var sp2 = new StackPanel();
                sp2.Children.Add(g3);
                var main2 = ttb.Normally > 0 ? ttb.Normally : ttb.Hastily;
                if (main2 > 0) { var pct2 = Math.Min(1, game.Playtime / (double)main2); sp2.Children.Add(Bar(pct2, L.T($"Your play time: {Dur((long)game.Playtime)} – {(int)(pct2 * 100)} % of “Normal”"))); }
                sp2.Children.Add(Hint(L.T("Source: IGDB (Time to Beat)")));
                return sp2;
            }
            var item = Hltb(game);
            if (item == null) return null;
            var d = (Dictionary<string, object>)item["GameHltbData"];
            var grid = new UniformGrid { Columns = 3 };
            grid.Children.Add(Stat(L.T("Main story"), Dur(Sec(d, "MainStory"))));
            grid.Children.Add(Stat(L.T("Story + extras"), Dur(Sec(d, "MainExtra"))));
            grid.Children.Add(Stat("100 %", Dur(Sec(d, "Completionist"))));
            var sp = new StackPanel();
            sp.Children.Add(grid);
            var main = Sec(d, "MainStory");
            if (main > 0)
            {
                var played = (double)game.Playtime;
                var pct = Math.Min(1, played / main);
                sp.Children.Add(Bar(pct, L.T($"Your play time: {Dur((long)game.Playtime)} – {(int)(pct * 100)} % of the main story")));
            }
            sp.Children.Add(Hint(L.T("Source: HowLongToBeat") + (item.TryGetValue("Platform", out var p) && p != null ? $" ({p})" : "")));
            var url = item.TryGetValue("Url", out var u) ? u as string : null;
            if (!string.IsNullOrEmpty(url)) sp.Children.Add(Action("\uE774", L.T("View on HowLongToBeat"), () => Open(url)));
            return sp;
        }

        // ---------- Achievements (SuccessStory data) ----------
        private class Ach { public string Name, Desc, Icon; public bool Unlocked; public DateTime When; public double Percent; }

        private static List<Ach> Achievements(Game g)
        {
            var own = MoreData.ReadAch(g.Id);
            if (own != null && own.Items.Count > 0)
                return own.Items.Select(x => new Ach { Name = x.Name, Desc = x.Desc, Icon = x.Icon, Unlocked = x.Unlocked, When = x.When, Percent = x.Percent }).ToList();
            var j = ReadJson(SuccessId, "SuccessStory", g);
            if (j == null || (j.TryGetValue("IsIgnored", out var ign) && ign is bool bi && bi)) return null;
            var items = (j.TryGetValue("Items", out var it) ? it as IEnumerable : null)?.OfType<Dictionary<string, object>>();
            if (items == null) return null;
            var list = new List<Ach>();
            foreach (var x in items)
            {
                var a = new Ach
                {
                    Name = x.TryGetValue("Name", out var n) ? n as string : "",
                    Desc = x.TryGetValue("Description", out var de) ? de as string : "",
                    Percent = x.TryGetValue("Percent", out var pc) && pc != null ? Convert.ToDouble(pc) : 100
                };
                if (x.TryGetValue("DateUnlocked", out var du) && du is string ds && DateTime.TryParse(ds, out var when) && when.Year > 1)
                { a.Unlocked = true; a.When = when; }
                a.Icon = (a.Unlocked ? (x.TryGetValue("UrlUnlocked", out var ui) ? ui : null) : (x.TryGetValue("UrlLocked", out var ul) ? ul : null)) as string;
                list.Add(a);
            }
            return list;
        }

        private UIElement AchievementView()
        {
            var list = Achievements(game);
            if (list == null || list.Count == 0) return null;
            var done = list.Count(a => a.Unlocked);
            var sp = new StackPanel();
            var src = MoreData.ReadAch(game.Id);
            sp.Children.Add(Bar(done / (double)list.Count, L.T($"{done} of {list.Count} achievements unlocked") +
                (src != null ? L.T($"  ·  {src.Source}, as of {src.Updated:dd.MM.yyyy}") : L.T("  ·  saved state (SuccessStory)"))));
            var rows = new StackPanel();
            foreach (var a in list.OrderByDescending(a => a.Unlocked).ThenByDescending(a => a.When).ThenByDescending(a => a.Percent).Take(80))
                rows.Children.Add(AchRow(a));
            sp.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 330, Margin = new Thickness(0, 10, 0, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false });
            if (src != null) sp.Children.Add(Action("\uE740", L.T("All achievements in fullscreen"), () => AchievementCenter.OpenGame(game)));
            sp.Children.Add(Action("\uE735", L.T("Achievements hub (all games)"), () => AchievementCenter.Open()));
            return sp;
        }

        private UIElement AchRow(Ach a)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (!string.IsNullOrEmpty(a.Icon))
            {
                try
                {
                    var bmp = new BitmapImage(); bmp.BeginInit(); bmp.UriSource = new Uri(a.Icon); bmp.DecodePixelWidth = 44; bmp.EndInit();
                    g.Children.Add(new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(Tokens.RadiusS), ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left,
                                                Opacity = a.Unlocked ? 1 : 0.45, Background = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill } });
                }
                catch { }
            }
            var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            t.Children.Add(new TextBlock { Text = a.Name, FontSize = 16, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = a.Unlocked ? 1 : 0.6 });
            if (!string.IsNullOrWhiteSpace(a.Desc))
                t.Children.Add(new TextBlock { Text = a.Desc, FontSize = 15, Opacity = 0.75, TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(t, 1); g.Children.Add(t);
            var right = new TextBlock { FontSize = 15, Opacity = 0.8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0),
                                        Text = a.Unlocked ? a.When.ToLocalTime().ToString("dd.MM.yyyy") : (a.Percent < 100 ? $"{a.Percent:0.#} %" : "") };
            Grid.SetColumn(right, 2); g.Children.Add(right);
            return Row(g, null);
        }

        // ---------- Mods ----------
        private UIElement ModsView()
        {
            var sp = new StackPanel();
            var installDir = Expand(game.InstallDirectory);
            var mods = ModScanner.Scan(installDir);
            if (ModProfiles.IsMinecraft(game)) sp.Children.Add(Action("\uE7FC", L.T($"Minecraft modpacks ({ModProfiles.FindPacks().Count})"), () => ModProfiles.Modpacks(game)));
            else if (mods.Count > 0) sp.Children.Add(Action("\uE8F1", L.T("Mod profiles (Vanilla, Fully modded …)"), () => ModProfiles.Open(game, installDir)));
            if (mods.Count > 0)
            {
                sp.Children.Add(new TextBlock { Text = L.T($"Installed mods ({mods.Count(m => m.Enabled)} of {mods.Count} active) – A toggles on/off"), FontSize = 15, Opacity = 0.8, Margin = new Thickness(0, 0, 0, 6) });
                var rows = new StackPanel();
                foreach (var m in mods)
                {
                    var mod = m;
                    var label = new TextBlock();
                    Action paint = () => label.Text = (mod.Enabled ? "\u25CF  " : "\u25CB  ") + mod.Name + "   (" + mod.Kind + (mod.Enabled ? L.T(", on)") : L.T(", off)"));
                    paint();
                    label.FontSize = 16;
                    rows.Children.Add(Row(label, () => { ModScanner.Toggle(mod); paint(); }));
                }
                sp.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false, Margin = new Thickness(0, 0, 0, 10) });
            }
            else if (!string.IsNullOrEmpty(installDir) && Directory.Exists(installDir))
                sp.Children.Add(Hint(L.T("No mods found (checked: BepInEx, MelonLoader, SMAPI, Mods folder, Bethesda plugins).")));
            var name = Uri.EscapeDataString(game.Name ?? "");
            var isPc = game.Platforms == null || game.Platforms.Count == 0 || game.Platforms.Any(p => (p.SpecificationId ?? "") == "pc_windows" || p.Name.StartsWith("PC"));
            var dir = Expand(game.InstallDirectory);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                sp.Children.Add(Action("\uE838", L.T("Open game folder"), () => Process.Start("explorer.exe", "\"" + dir + "\"")));
            if (Recompilations.Is(game) && !string.IsNullOrEmpty(dir) && Directory.Exists(dir))   // 1.5-5: the port's own mod / texture / save folders
            {
                var need = RecompRoms.For(game);   // 1.5-10: which of your own files the port needs (size + CRC32 against the known good dump)
                if (need != null)
                    sp.Children.Add(Action("", L.T("Find the game file this port needs") + "  ·  " + need.Title, () =>
                    {
                        Toast.Info(L.T("Checking your game files …"), need.Title, "");
                        System.Threading.Tasks.Task.Run(() =>
                        {
                            RecompRoms.Result r = null;
                            try { r = RecompRoms.Check(need); } catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Recomp ROM check"); }
                            Dispatcher.BeginInvoke(new System.Action(() =>
                            {
                                if (r?.Match != null) Toast.Info(L.T("Found – this file matches"), r.Match, "");
                                else if (r?.Swapped != null) Toast.Info(L.T("Found, but in .v64/.n64 byte order"), L.T("The port wants .z64 – convert your copy first: ") + r.Swapped, "");
                                else if (r?.WrongDump != null) Toast.Info(L.T("Same size, but another version"), L.T("Needed: ") + need.Title + " · " + r.WrongDump, "");
                                else Toast.Info(L.T("Not found in your library"), L.T("Needed: ") + need.Title + L.T(" (your own copy)"), "");
                            }));
                        });
                    }));
                if (need?.Note != null) sp.Children.Add(Hint(L.T(need.Note)));
                foreach (var f in Recompilations.Folders(dir))
                {
                    var path = f.Value;
                    var label = f.Key == "mods" ? L.T("Open mods folder") : f.Key == "textures" ? L.T("Open textures folder") : L.T("Open saves folder");
                    sp.Children.Add(Action(f.Key == "saves" ? "\uE74E" : "\uE8B7", label + "  \u00B7  " + Path.GetFileName(path), () => { ConsoleHubPlugin.Log.Info("Recomp folder opened: " + path); Process.Start("explorer.exe", "\"" + path + "\""); }));
                }
                var inBackup = Recompilations.BackupDirs(game, LumenPaths.ConfigFile("recomps.json")).Select(Path.GetFileName).ToList();
                sp.Children.Add(Hint((Recompilations.Portable(dir) ? L.T("Portable mode: this port keeps its files in its own folder.") : L.T("Not in portable mode: this port may keep its saves in your user folder."))
                                     + " " + (inBackup.Count > 0 ? L.T("Save backup includes: ") + string.Join(", ", inBackup) : L.T("No save or mod folder found yet – start the game once."))));
            }
            if (isPc)
            {
                sp.Children.Add(Action("\uE721", L.T("Search Nexus Mods for mods"), () => Open("https://www.nexusmods.com/search?keyword=" + name)));
                var vortex = System.IO.Path.Combine(Native.ProgramFiles64, @"Black Tree Gaming Ltd\Vortex\Vortex.exe");
                if (File.Exists(vortex)) sp.Children.Add(Action("\uE90F", L.T("Launch Vortex (install mods)"), () => Start(vortex)));
                var cf = Environment.ExpandEnvironmentVariables(@"%LOCALAPPDATA%\Programs\CurseForge Windows\CurseForge.exe");
                if (File.Exists(cf) && (game.Name ?? "").IndexOf("Minecraft", StringComparison.OrdinalIgnoreCase) >= 0)
                    sp.Children.Add(Action("\uE90F", L.T("Launch CurseForge"), () => Start(cf)));
            }
            sp.Children.Add(Action("\uE721", L.T("Search GameBanana for mods"), () => Open("https://gamebanana.com/search?_sSearchString=" + name)));
            sp.Children.Add(Action("\uE721", L.T("Search ModDB for mods"), () => Open("https://www.moddb.com/search?q=" + name)));
            sp.Children.Add(Hint(isPc ? L.T("Nexus mods are easiest to install via Vortex (use the Vortex download button on the page).")
                                      : L.T("Emulator mods (texture packs, patches) belong in the mod/load folder of the respective emulator.")));
            return sp;
        }

        private UIElement LinksView()
        {
            var sp = new StackPanel();
            foreach (var l in game.Links.Where(l => !string.IsNullOrWhiteSpace(l.Url)).Take(10))
            {
                var url = l.Url;
                sp.Children.Add(Action("\uE71B", string.IsNullOrWhiteSpace(l.Name) ? url : l.Name, () => Open(url)));
            }
            return sp;
        }

        private string Expand(string dir)
        {
            try { return string.IsNullOrEmpty(dir) ? null : Api.ExpandGameVariables(game, dir); } catch { return dir; }
        }

        private static void Open(string url)
        {
            // N12: game links come from metadata - only open web pages, never file:/ms-/exe targets
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps)) { HubSound.Play("error", 0.4); return; }
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }
        private static void Start(string exe) { try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) }); } catch { } }

        // ---------- Building blocks ----------
        private static UIElement Stat(string label, string value)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 12, 4) };
            sp.Children.Add(new TextBlock { Text = label, FontSize = 15, Opacity = 0.75, Margin = new Thickness(0, 0, 0, 3) });
            sp.Children.Add(new TextBlock { Text = value, FontSize = 24, FontWeight = FontWeights.SemiBold });
            return sp;
        }

        private static UIElement Bar(double pct, string text)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 10, 0, 2) };
            sp.Children.Add(new TextBlock { Text = text, FontSize = 15, Opacity = 0.85, Margin = new Thickness(0, 0, 0, 6) });
            var g = new Grid { Height = 8 };
            g.Children.Add(new Border { CornerRadius = new CornerRadius(Tokens.RadiusXS), Background = new SolidColorBrush(Tokens.White(0x26)) });
            var fill = new Border { CornerRadius = new CornerRadius(Tokens.RadiusXS), HorizontalAlignment = HorizontalAlignment.Left };
            fill.SetResourceReference(Border.BackgroundProperty, "PillSelectedBrush");
            g.SizeChanged += (s, e) => fill.Width = Math.Max(8, g.ActualWidth * Math.Max(0, Math.Min(1, pct)));
            g.Children.Add(fill);
            sp.Children.Add(g);
            return sp;
        }

        private static UIElement Hint(string text) =>
            new TextBlock { Text = text, FontSize = 15, Opacity = 0.75, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };

        private static UIElement Action(string icon, string label, System.Action onClick)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = icon, FontFamily = Icons, FontSize = 17, Margin = new Thickness(0, 1, 14, 0), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = label, FontSize = 17, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            return Row(row, onClick);
        }

        /// <summary>Focusable row (controller: up/down, A = trigger).</summary>
        private static Button Row(UIElement content, System.Action onClick)
        {
            if (rowTemplate == null) rowTemplate = (ControlTemplate)XamlReader.Parse(RowXaml);
            var b = new Button { Template = rowTemplate, Content = content, FocusVisualStyle = null, Margin = new Thickness(-10, 0, -10, 2) };
            if (onClick != null) { b.Cursor = Cursors.Hand; b.Click += (s, e) => onClick(); }
            return b;
        }

        private const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";

        private const string ChipXaml = "<ControlTemplate " + Ns + " TargetType=\"Button\"><Grid>" +
            // 4.0 S3R/F6 (concept v2): borderless chip; focus = solid light pill with dark text (radius 21 - never Radius.Pill=999 on WPF borders)
            "<Border x:Name=\"Bg\" CornerRadius=\"21\" Background=\"#14FFFFFF\" Padding=\"18,8,20,9\">" +
            "<ContentPresenter x:Name=\"Cp\" TextElement.Foreground=\"#F3F5FB\" /></Border></Grid>" +
            "<ControlTemplate.Triggers>" +
            "<Trigger Property=\"Tag\" Value=\"on\"><Setter TargetName=\"Bg\" Property=\"Background\" Value=\"#33FFFFFF\" /></Trigger>" +
            "<Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"Bg\" Property=\"Background\" Value=\"#26FFFFFF\" /></Trigger>" +
            "<Trigger Property=\"IsKeyboardFocused\" Value=\"True\"><Setter TargetName=\"Bg\" Property=\"Background\" Value=\"{DynamicResource PillSelectedBrush}\" /><Setter TargetName=\"Cp\" Property=\"TextElement.Foreground\" Value=\"{DynamicResource PillSelectedTextBrush}\" /></Trigger>" +
            "</ControlTemplate.Triggers></ControlTemplate>";

        private const string RowXaml = "<ControlTemplate " + Ns + " TargetType=\"Button\">" +
            "<Border x:Name=\"Bg\" CornerRadius=\"10\" Background=\"Transparent\" BorderThickness=\"2\" BorderBrush=\"Transparent\" Padding=\"10,7,10,7\">" +
            "<ContentPresenter TextElement.Foreground=\"White\" /></Border>" +
            "<ControlTemplate.Triggers>" +
            "<Trigger Property=\"IsKeyboardFocused\" Value=\"True\"><Setter TargetName=\"Bg\" Property=\"Background\" Value=\"#26FFFFFF\" /><Setter TargetName=\"Bg\" Property=\"BorderBrush\" Value=\"{DynamicResource PillSelectedBrush}\" /></Trigger>" +
            "<Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"Bg\" Property=\"Background\" Value=\"#1AFFFFFF\" /></Trigger>" +
            "</ControlTemplate.Triggers></ControlTemplate>";
    }
}
