using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace ConsoleHub
{
    /// <summary>An entry in a hub overlay (list, selection, setting).</summary>
    internal class OverlayItem
    {
        public string Icon = "", Text = "", Value = "", Sub;
        public Action Invoke;
        public Action<int> Adjust;          // ◀ ▶ (e.g. switches, values)
        public bool Confirm;                // twice Ⓐ
        public bool Header;                 // section heading (not selectable)
        public bool Focused;                // S5g: last painted focus state (focus-in animation only on change)
        public bool Checked;                // checkmark on the left (selection)
        public ImageSource Image;           // small image on the left (cover/symbol)
        public string ImageUrl;             // ... or by address (loaded later)
        public double Progress = -1;        // 0..1 -> bar
        public Brush ValueBrush;
        /// <summary>4.0 S3R/F2: on/off setting shown as a switch instead of value text (null = no switch).</summary>
        public bool? Switch;
        internal Border Root; internal TextBlock Label, ValueText, Lead, SubText;
        internal Border Ring;   // 4.0 board parity: focus ring around a dialog button
        internal Border SwitchTrack, SwitchKnob; internal bool IsButton;
        public static OverlayItem H(string text) => new OverlayItem { Text = text, Header = true };
    }

    /// <summary>Categories (4.0 S3R/F3): full-screen layer, every Header in the list becomes an entry of a left rail; LB/RB switch.</summary>
    internal enum OverlayLayout { Side, Center, Full, Dropdown, Categories }

    /// <summary>
    /// Shared controller UI for all hub windows (dropdowns, achievements, statistics, settings, dialogs, readers).
    /// Only one is open at a time; input comes from the gamepad (via the plugin) or from keyboard/mouse.
    /// </summary>
    internal static class HubOverlay
    {
        public const string WindowTitle = "Konsolen-Hub";   // 1.2: matched by Diagnostics/scripts - keep the value
        internal static CultureInfo De => L.Culture;   // 4.0 S5c / N8: dates/months follow the UI language
        // 4.0 (S2): palette from Tokens (= theme Constants.xaml; theme values win: accent, dim text, success, hairline)
        internal static Brush PanelBrush = Tokens.Gradient(Tokens.PanelTop, Tokens.PanelBottom, 90);   // 1.3-3: not readonly, RefreshPalette (high contrast)
        internal static readonly Brush TextBrush = Tokens.Brush(Tokens.Text);
        internal static Brush DimBrush = Tokens.Brush(Tokens.TextDim);
        internal static Brush GlassBrush = Tokens.Brush(Tokens.GlassSubtle);
        internal static Brush HairBrush = Tokens.Brush(Tokens.Hairline);
        internal static Brush AccentBrush = Tokens.Gradient(Tokens.Accent, Tokens.AccentAlt, 0);   // 1.4-5: RefreshPalette (accent colour)
        internal static readonly Brush WarnBrush = Tokens.Brush(Tokens.Warning);
        internal static readonly Brush GoodBrush = Tokens.Brush(Tokens.Success);
        internal static readonly Brush SelBrush = Tokens.Brush(Tokens.Selection);
        // 4.0 S3R/F2 (concept v2): focus = solid light pill, surfaces = sheets that fade out of the scene
        internal static readonly Brush PillBrush = Tokens.Brush(Tokens.Pill);
        internal static readonly Brush PillTextBrush = Tokens.Brush(Tokens.PillText);
        internal static Brush PillDimBrush = Tokens.Brush(Tokens.PillTextDim);
        internal static readonly Brush WarnOnPillBrush = Tokens.Brush(Tokens.WarningOnPill);
        internal static Brush ButtonIdleBrush = Tokens.Brush(Tokens.ButtonIdle);
        /// <summary>1.3-3: rebuild the contrast-dependent brushes (Settings → High contrast); screens opened afterwards use them.</summary>
        internal static void RefreshPalette()
        {
            PanelBrush = Tokens.Gradient(Tokens.PanelTop, Tokens.PanelBottom, 90);
            DimBrush = Tokens.Brush(Tokens.TextDim); GlassBrush = Tokens.Brush(Tokens.GlassSubtle); HairBrush = Tokens.Brush(Tokens.Hairline);
            PillDimBrush = Tokens.Brush(Tokens.PillTextDim); ButtonIdleBrush = Tokens.Brush(Tokens.ButtonIdle);
            AccentBrush = Tokens.Gradient(Tokens.Accent, Tokens.AccentAlt, 0); AccentSolid = Tokens.Brush(Tokens.Accent);   // 1.4-5
        }
        private static Brush AccentSolid = Tokens.Brush(Tokens.Accent);
        internal static Brush AccentRing => AccentSolid;
        private static readonly Brush BaseBrush = Tokens.Brush(Tokens.Base);
        private static readonly Brush SwitchOffBrush = Tokens.Brush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF));
        private static readonly Brush SwitchOffOnPillBrush = Tokens.Brush(Color.FromArgb(0x40, 0x10, 0x12, 0x1A));

        private static Color BaseA(byte a) => Color.FromArgb(a, Tokens.Base.R, Tokens.Base.G, Tokens.Base.B);
        /// <summary>Sheet from the right (fromRight) or left screen edge: transparent at the scene side, solid behind the content.</summary>
        internal static Brush SheetBrush(bool fromRight)
        {
            var b = new LinearGradientBrush { StartPoint = new Point(fromRight ? 0 : 1, 0), EndPoint = new Point(fromRight ? 1 : 0, 0) };
            b.GradientStops.Add(new GradientStop(BaseA(0), 0)); b.GradientStops.Add(new GradientStop(BaseA(Tokens.SheetMid), 0.2)); b.GradientStops.Add(new GradientStop(BaseA(Tokens.SheetSolid), 0.38));
            b.Freeze(); return b;
        }
        /// <summary>Dialog band: dark horizontal band across the frozen scene.</summary>
        internal static Brush BandBrush()
        {
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            // 4.0 board parity (Dialog-v2): 55 % at the top, ~95 % band
            b.GradientStops.Add(new GradientStop(BaseA(0x8C), 0)); b.GradientStops.Add(new GradientStop(BaseA(0xF2), 0.30));
            b.GradientStops.Add(new GradientStop(BaseA(0xF2), 0.74)); b.GradientStops.Add(new GradientStop(BaseA(0xFF), 0.84)); b.GradientStops.Add(new GradientStop(BaseA(0xFF), 1));   // bottom stays dark: the dialog's own hint bar replaces the scene's
            b.Freeze(); return b;
        }
        internal static readonly FontFamily Ui = new FontFamily("Segoe UI Variable Text, Segoe UI");
        internal static readonly FontFamily Display = new FontFamily("Segoe UI Variable Display, Segoe UI");
        internal static readonly FontFamily Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

        /// <summary>Is a game running? (set by the plugin)</summary>
        public static Func<bool> GameRunning = () => false;

        /// <summary>Exit Playnite properly (via the main window, so Playnite saves and cleans up).</summary>
        private static bool exiting;
        private static bool closingHooked;   // 1.2: Playnite's window outlives our overlay windows - subscribe once; a cancelled close resets "exiting"
        internal static bool Exiting => exiting;

        // 3.2 (R2): Playnite handles the same controller button (game menu, search, game start) - while a hub overlay is open, Playnite's main window is disabled
        private static Window blocked;
        private static void BlockPlaynite(bool on)
        {
            try
            {
                if (on)
                {
                    var pw = PlayniteWindow();
                    if (pw != null && pw != win) { if (blocked != null && blocked != pw) blocked.IsEnabled = true; blocked = pw; pw.IsEnabled = false; }
                }
                else if (blocked != null) { blocked.IsEnabled = true; blocked = null; }
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Lock Playnite"); }
        }

        /// <summary>Briefly disable Playnite's main window (e.g. so the same Ⓑ does not also close the details).</summary>
        internal static void GuardPlaynite(int ms)
        {
            try
            {
                var pw = PlayniteWindow(); if (pw == null || IsOpen) return;
                pw.IsEnabled = false;
                var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
                t.Tick += (s, e) => { t.Stop(); if (!IsOpen) pw.IsEnabled = true; };
                t.Start();
            }
            catch { }
        }

        public static void ExitPlaynite()
        {
            exiting = true;
            BlockPlaynite(false);
            Run(() =>
            {
                try { var pw = PlayniteWindow(); if (pw != null) pw.Close(); else Application.Current.Shutdown(); }
                catch (Exception e) { ConsoleHubPlugin.Log.Error(e, "Quit Playnite"); }
            });
        }

        private static bool OwnForeground() => GameRunning() || Native.ForegroundPid() == Native.OwnPid;

        /// <summary>Set by the plugin: redirect controller input to the overlay (true) or release it (false).</summary>
        public static Action<bool> CapturePad = _ => { };
        public static Action Sound = () => { };
        public static double DropdownLeft = 56;

        private static Window win;
        private static List<OverlayItem> items = new List<OverlayItem>();
        private static DateTime wheelAt;   // 4.0 S5g: hover must not steal the selection right after a wheel step (rows move under the pointer)
        internal static bool WheelRecent => (DateTime.Now - wheelAt).TotalMilliseconds < 300;
        // 4.0: a resting pointer must not steal the first focus when a panel opens under it (WPF raises MouseEnter for rows that
        // appear under a still mouse) - hover selects only once the pointer has really moved since the panel opened
        private static long openPointer; private static bool pointerLive;
        private static bool HoverOk
        {
            get
            {
                if (WheelRecent) return false;
                if (!pointerLive && CursorHider.Pos() != openPointer) pointerLive = true;
                return pointerLive;
            }
        }
        private static int sel;
        private static ScrollViewer scroll;
        private static Action onClose;
        private static Func<PadButton, bool> custom;   // own handling (reader, Big Art) – true = handled
        private static OverlayItem armed; private static DateTime armedUntil, armedAt;
        private static IntPtr prevForeground;
        private static DateTime openedAt;

        public static bool IsOpen => win != null && win.IsVisible && !fading;

        // ---- 3.2 Diagnostics ----
        /// <summary>Identifier for the next ShowContent (diagnostics only).</summary>
        internal static string Tag;
        private static string curTitle, curLayout;
        internal static string CurrentTitle => curTitle;   // 1.3 (L-1): Status refreshes itself only while it is the open page
        internal static int SelectedIndex => sel;

        /// <summary>State of the overlay for the focus diagnostics.</summary>
        internal static Dictionary<string, object> Describe()
        {
            var d = new Dictionary<string, object>
            {
                { "windowExists", win != null }, { "isOpen", IsOpen }, { "fading", fading }, { "title", curTitle }, { "layout", curLayout }
            };
            if (win != null)
            {
                d["visible"] = win.IsVisible; d["active"] = win.IsActive; d["topmost"] = win.Topmost;
                d["owner"] = ownerSet ? "win32" : null; d["hasContent"] = win.Content != null;
                d["handle"] = Handle.ToInt64();
                d["dimOpacity"] = dim == null ? 0 : Math.Round(dim.Opacity, 3);
                d["dimAlpha"] = dim == null ? 0 : (int)dim.Color.A;
                d["itemCount"] = items.Count; d["selected"] = sel;
                d["selectedText"] = sel >= 0 && sel < items.Count ? items[sel].Text : null;
                d["customHandler"] = custom != null;
                d["category"] = cats != null && catSel >= 0 && catSel < cats.Count ? cats[catSel].Header.Text : null;
            }
            return d;
        }
        internal static IntPtr Handle => win == null ? IntPtr.Zero : new System.Windows.Interop.WindowInteropHelper(win).Handle;

        /// <summary>Playnite's own main window (not the hub windows - Application.MainWindow can be a hub window at startup).</summary>
        internal static Window PlayniteWindow()
        {
            var app = Application.Current; if (app == null) return null;
            foreach (Window w in app.Windows)
                if (w != win && w.Title != WindowTitle && w.Title != QuickMenu.WindowTitle && w.GetType().Assembly != typeof(HubOverlay).Assembly && w.IsVisible && w.ActualWidth >= SystemParameters.PrimaryScreenWidth * 0.8)
                    return w;
            return app.MainWindow != win ? app.MainWindow : null;
        }
        private static bool fading; private static int generation;
        private static double fadeIn = 0.18, fadeOut = 0.16;
        private static SolidColorBrush dim; private static bool opaque;

        internal static TextBlock T(string s, double size, Brush fg, FontFamily f = null, FontWeight? w = null) =>
            new TextBlock { Text = s ?? "", FontSize = Tokens.Font(size), Foreground = fg, FontFamily = f ?? Ui, FontWeight = w ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };   // 1.3-1

        // ======================= Open =======================

        /// <summary>Show a list/selection.</summary>
        public static void Show(string title, IEnumerable<OverlayItem> list, OverlayLayout layout = OverlayLayout.Side, string subtitle = null,
                                string footer = null, Action closed = null, int select = -1, UIElement top = null, string eyebrow = null)
        {
            if (layout == OverlayLayout.Categories) { ShowCategories(title, list.ToList(), subtitle, footer, closed, select); return; }
            Run(() =>
            {
                curTitle = title; curLayout = layout.ToString(); cats = null;
                items = list.ToList();
                // 4.0 S3R/F2: a short choice in a dialog band (Ask: yes/no …) = buttons in a row, centred (concept "Dialog v2")
                buttonRow = layout == OverlayLayout.Center && items.Count > 0 && items.Count <= 3
                            && items.All(i => !i.Header && string.IsNullOrEmpty(i.Sub) && string.IsNullOrEmpty(i.Value) && i.Adjust == null && i.Image == null && i.ImageUrl == null && i.Progress < 0 && i.Switch == null);
                var root = Frame(layout, out var dock);
                var head = new StackPanel { Margin = new Thickness(0, 0, 0, 22), HorizontalAlignment = buttonRow ? HorizontalAlignment.Center : HorizontalAlignment.Stretch };
                if (buttonRow && !string.IsNullOrEmpty(eyebrow))
                {
                    var eb = BoardText.Tracked(eyebrow.ToUpper(De), 17, 4.5, new SolidColorBrush(Tokens.White(0xB3)), FontWeights.Bold);
                    eb.HorizontalAlignment = HorizontalAlignment.Center; eb.Margin = new Thickness(0, 0, 0, 18); head.Children.Add(eb);
                }
                var t = T(title, layout == OverlayLayout.Full ? 56 : buttonRow ? 60 : 50, TextBrush, Display, FontWeights.Bold);
                if (buttonRow) { t.TextAlignment = TextAlignment.Center; t.HorizontalAlignment = HorizontalAlignment.Center; t.FontWeight = FontWeights.ExtraBold; }
                head.Children.Add(t);
                if (!string.IsNullOrEmpty(subtitle))
                {
                    var st = T(subtitle, Tokens.TypeSmall + 1, DimBrush); st.TextWrapping = TextWrapping.Wrap; st.TextTrimming = TextTrimming.None; st.Margin = new Thickness(0, 8, 0, 0);
                    if (buttonRow) { st.TextAlignment = TextAlignment.Center; st.MaxWidth = 900; }
                    head.Children.Add(st);
                }
                if (top != null) head.Children.Add(top);
                DockPanel.SetDock(head, Dock.Top); dock.Children.Add(head);
                var foot = Hints.Bar(footer ?? L.T("Ⓐ Select   ◀ ▶ Change   Ⓑ Back"), true, false);
                if (buttonRow)
                {
                    // 4.0 board parity (Dialog-v2): the hint bar is the full-width shelf bar at the bottom of the screen, not under the buttons
                    root.Child = null; var layer = new Grid(); layer.Children.Add(dock);
                    foot.VerticalAlignment = VerticalAlignment.Bottom; foot.Margin = new Thickness(96, 0, 96, 42); layer.Children.Add(foot);
                    root.Child = layer;
                }
                else { foot.Margin = new Thickness(0, 20, 0, 0); DockPanel.SetDock(foot, Dock.Bottom); dock.Children.Add(foot); }
                scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
                var sp = new StackPanel();
                if (buttonRow) { sp.Orientation = Orientation.Horizontal; sp.HorizontalAlignment = HorizontalAlignment.Center; }
                scroll.Content = sp; dock.Children.Add(scroll);
                // 4.0 (S3.1/P01): long lists (achievements: hundreds of rows) build the first screenful now and the rest right after
                // the first frame (Background priority) - building all rows synchronously cost one ~100 ms frame on open
                const int eager = 18;
                var built = Math.Min(eager, items.Count);
                for (int i = 0; i < built; i++) sp.Children.Add(Build(items[i]));
                pendingBuild = null;
                if (items.Count > eager)
                {
                    var mine = items;
                    for (int i = eager; i < mine.Count; i++) mine[i].Root = null;
                    Action rest = null;
                    rest = () => { if (pendingBuild != rest) return; pendingBuild = null; if (!ReferenceEquals(items, mine)) return; for (int i = eager; i < mine.Count; i++) sp.Children.Add(Build(mine[i])); };
                    pendingBuild = rest;
                    Application.Current.Dispatcher.BeginInvoke(rest, System.Windows.Threading.DispatcherPriority.Background);
                }
                fadeIn = 0.18 * Tokens.MotionScale; fadeOut = 0.16 * Tokens.MotionScale; opaque = layout == OverlayLayout.Full;   // 4.0 (S3.1): full-screen lists on solid base (no Playnite shining through)
                custom = null;
                Open(root, closed);
                sel = -1;
                Select(select >= 0 && select < items.Count && !items[select].Header ? select : Next(-1, 1));
            });
        }

        // ---- 4.0 S3R/F3: category layout (concept "Settings v2") ----
        private class Category { public OverlayItem Header; public List<OverlayItem> Rows; public Border Pill; public TextBlock PillText; }
        private static List<Category> cats; private static int catSel; private static StackPanel catRows;
        /// <summary>4.0 (owner 2026-11-24): focus is on the category rail (D-pad ▲▼ switch categories, ▶/Ⓐ back to the rows).</summary>
        private static bool onRail;
        private static void SetRail(bool on)
        {
            if (cats == null) on = false;
            onRail = on;
            if (cats != null)
                for (int i = 0; i < cats.Count; i++)
                {
                    cats[i].Pill.BorderThickness = new Thickness(on && i == catSel ? 3 : 0);
                    cats[i].Pill.BorderBrush = TextBrush;
                }
            if (sel >= 0 && sel < items.Count) Paint(items[sel], !on);
        }

        /// <summary>
        /// Data-driven: the caller passes the same flat list as for any overlay; each Header starts a category (rail entry), the rows
        /// after it are its content. Adding a setting = adding one item; adding a category = adding one header.
        /// </summary>
        private static void ShowCategories(string title, List<OverlayItem> all, string caption, string footer, Action closed, int select)
        {
            Run(() =>
            {
                curTitle = title; curLayout = OverlayLayout.Categories.ToString(); buttonRow = false; pendingBuild = null;
                var groups = new List<Category>();
                foreach (var it in all)
                {
                    if (it.Header) { groups.Add(new Category { Header = it, Rows = new List<OverlayItem>() }); continue; }
                    if (groups.Count == 0) groups.Add(new Category { Header = OverlayItem.H(title), Rows = new List<OverlayItem>() });
                    groups[groups.Count - 1].Rows.Add(it);
                }
                groups.RemoveAll(g => g.Rows.Count == 0);
                cats = groups;

                var k = UiScale;
                var root = new Border { Opacity = 0, Padding = new Thickness(96, 72, 96, 40), RenderTransform = new TranslateTransform(0, 30), Background = RailBrush() };
                if (k != 1.0) root.LayoutTransform = new ScaleTransform(k, k);
                var dock = new DockPanel(); root.Child = dock;
                var foot = Hints.Bar(footer ?? L.T("Ⓐ Select   ◀ ▶ Change   LB Category   RB Category   Ⓑ Back"));
                foot.Margin = new Thickness(0, 20, 0, 0); DockPanel.SetDock(foot, Dock.Bottom); dock.Children.Add(foot);
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(420) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 1100 });
                dock.Children.Add(grid);

                // left: caption, title, category pills
                var rail = new StackPanel();
                if (!string.IsNullOrEmpty(caption)) { var c = T(caption.ToUpper(De), Tokens.TypeCaption, DimBrush, null, FontWeights.Bold); c.Margin = new Thickness(0, 0, 0, 6); rail.Children.Add(c); }
                var t = T(title, 56, TextBrush, Display, FontWeights.Bold); t.Margin = new Thickness(0, 0, 0, 30); rail.Children.Add(t);
                for (int i = 0; i < groups.Count; i++)
                {
                    var g = groups[i]; var idx = i;
                    g.PillText = T(g.Header.Text, Tokens.TypeBody, TextBrush, null, FontWeights.SemiBold); g.PillText.VerticalAlignment = VerticalAlignment.Center;
                    g.Pill = new Border { Height = 56, CornerRadius = new CornerRadius(28), Padding = new Thickness(24, 0, 24, 0), Margin = new Thickness(0, 0, 0, 6), Child = g.PillText, Background = Brushes.Transparent };
                    g.Pill.MouseLeftButtonUp += (s, e) => SetCategory(idx, 0);
                    rail.Children.Add(g.Pill);
                }
                grid.Children.Add(rail);

                // right: rows of the current category
                scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
                catRows = new StackPanel(); scroll.Content = catRows;
                Grid.SetColumn(scroll, 2); grid.Children.Add(scroll);

                fadeIn = 0.18 * Tokens.MotionScale; fadeOut = 0.16 * Tokens.MotionScale; opaque = false; custom = null;
                var startCat = 0; var startRow = 0;
                if (select >= 0 && select < all.Count)
                    for (int i = 0; i < groups.Count; i++) { var r = groups[i].Rows.IndexOf(all[select]); if (r >= 0) { startCat = i; startRow = r; break; } }
                Open(root, closed);
                catSel = -1; onRail = false;
                SetCategory(startCat, startRow, false);
                // 1.2.1 (owner): a fresh open starts on the category rail (▲▼ switch categories right away, ▶/Ⓐ into the rows);
                // a reopen with a given row (e.g. after a language switch) keeps the focus on that row
                if (select < 0) SetRail(true);
            });
        }

        private static void SetCategory(int c, int row, bool sound = true)
        {
            if (cats == null || cats.Count == 0) return;
            c = (c % cats.Count + cats.Count) % cats.Count;
            if (c == catSel && row < 0) return;
            if (armed != null) Disarm();
            catSel = c;
            for (int i = 0; i < cats.Count; i++)
            {
                var on = i == c;
                cats[i].Pill.Background = on ? PillBrush : Brushes.Transparent;
                cats[i].PillText.Foreground = on ? PillTextBrush : DimBrush;
            }
            var g = cats[c];
            items = new List<OverlayItem> { g.Header };
            items.AddRange(g.Rows);
            catRows.Children.Clear();
            foreach (var it in items) catRows.Children.Add(Build(it));
            scroll.ScrollToTop();
            sel = -1;
            Select(Math.Max(1, Math.Min(items.Count - 1, row + 1)));
            if (onRail) SetRail(true);   // keep the rail focus while browsing categories
            if (sound) Sound();
        }

        /// <summary>Category layer: the scene stays visible on the right, the rail side is almost solid (concept v2).</summary>
        private static Brush RailBrush()
        {
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            g.GradientStops.Add(new GradientStop(Tokens.Alpha(Tokens.Base, 0xF7), 0));
            g.GradientStops.Add(new GradientStop(Tokens.Alpha(Tokens.Base, 0xED), 0.55));
            g.GradientStops.Add(new GradientStop(Tokens.Alpha(Tokens.Base, 0xD1), 1));
            g.Freeze(); return g;
        }

        /// <summary>Show custom content (statistics, reader, Big Art). The handler gets all keys; Ⓑ closes if the handler returns false.</summary>
        public static void ShowContent(UIElement content, OverlayLayout layout, Func<PadButton, bool> handler, Action closed = null, string footer = null, double fadeInSec = 0.18, double fadeOutSec = 0.16)
        {
            var tag = Tag; Tag = null;
            Run(() =>
            {
                curTitle = tag ?? "(content)"; curLayout = layout.ToString();
                fadeIn = fadeInSec * Tokens.MotionScale; fadeOut = fadeOutSec * Tokens.MotionScale; opaque = layout == OverlayLayout.Full;
                Border root;
                if (layout == OverlayLayout.Full)
                {
                    root = new Border { Background = Brushes.Black, Child = content, Opacity = 0 };
                    root.RenderTransform = new TranslateTransform();
                }
                else
                {
                    buttonRow = false;
                    root = Frame(layout, out var dock);
                    if (footer != null) { var f = Hints.Bar(footer); f.Margin = new Thickness(0, 18, 0, 0); DockPanel.SetDock(f, Dock.Bottom); dock.Children.Add(f); }
                    dock.Children.Add(content);
                }
                items = new List<OverlayItem>(); custom = handler; scroll = null; cats = null;
                Open(root, closed);
            });
        }

        /// <summary>Short yes/no question.</summary>
        public static void Ask(string title, string text, string yes, Action onYes, string no = "Cancel", Action onNo = null, string eyebrow = "Lumen")
        {
            Show(title, new[]
            {
                new OverlayItem { Icon = "", Text = yes, Invoke = () => { Close(); onYes?.Invoke(); } },
                new OverlayItem { Icon = "", Text = no, Invoke = () => { Close(); onNo?.Invoke(); } }
            }, OverlayLayout.Center, text, L.T("Ⓐ Select   Ⓑ Cancel"), eyebrow: eyebrow);
        }

        private static void Run(Action a)
        {
            var d = Application.Current?.Dispatcher;
            if (d == null) return;
            if (d.CheckAccess()) Safe(a); else d.BeginInvoke(new Action(() => Safe(a)));
        }

        private static void Safe(Action a) { try { a(); } catch (Exception e) { ConsoleHubPlugin.Log.Error(e, "Hub overlay"); } }

        /// <summary>4.0 (S3.3): debug override for the overlay scale (probe URI hub/scale/&lt;f&gt;; 0 = automatic).</summary>
        internal static double ScaleOverride;
        /// <summary>4.0 (S3.3): code-built panels are designed for 1920×1080 DIP; one factor for other sizes (1.0 at 1080p and at 4K with 200 % DPI).</summary>
        internal static double UiScale
        {
            get
            {
                if (ScaleOverride > 0) return ScaleOverride;
                if (HubSettings.Current.UiScalePercent > 0) return HubSettings.Current.UiScalePercent / 100.0;   // 4.0 S5h: Dev tab
                var f = Math.Min(SystemParameters.PrimaryScreenWidth / 1920.0, SystemParameters.PrimaryScreenHeight / 1080.0);
                return f > 0.97 && f < 1.03 ? 1.0 : Math.Max(0.6, Math.Min(2.5, f));
            }
        }

        private static Border Frame(OverlayLayout layout, out DockPanel dock)
        {
            // 4.0 S3R/F2 (DESIGN.md, concept v2): no boxed card, no border, no shadow - the surface is a sheet that fades out of the
            // scene from one edge (Side = right, Dropdown = left), a dark band across the screen (Center = dialog) or the full screen.
            dock = new DockPanel();
            var b = new Border { Child = dock, Opacity = 0 };
            var k = UiScale;
            double sw = SystemParameters.PrimaryScreenWidth / k, sh = SystemParameters.PrimaryScreenHeight / k;   // layout space of the scaled panel
            if (k != 1.0) b.LayoutTransform = new ScaleTransform(k, k);
            switch (layout)
            {
                case OverlayLayout.Side:
                    b.Width = Math.Min(980, sw * 0.52); b.HorizontalAlignment = HorizontalAlignment.Right; b.Background = SheetBrush(true);
                    b.Padding = new Thickness(Math.Min(980, sw * 0.52) * 0.24, 72, 80, 44);
                    b.RenderTransform = new TranslateTransform(60, 0); break;
                case OverlayLayout.Center:
                    b.Background = BandBrush();
                    dock.Width = Math.Min(buttonRow ? 1100 : 1000, sw - 160); dock.MaxHeight = sh * 0.72;
                    dock.HorizontalAlignment = HorizontalAlignment.Center; dock.VerticalAlignment = VerticalAlignment.Center;
                    b.RenderTransform = new TranslateTransform(0, 30); break;
                case OverlayLayout.Dropdown:
                    b.Width = Math.Min(900, sw * 0.48); b.HorizontalAlignment = HorizontalAlignment.Left; b.Background = SheetBrush(false);
                    b.Padding = new Thickness(Math.Max(64, DropdownLeft), 104, Math.Min(900, sw * 0.48) * 0.24, 44);
                    b.RenderTransform = new TranslateTransform(-60, 0); break;
                default:
                    // full-screen list on the opaque base window (no box at all)
                    b.Padding = new Thickness(96, 64, 96, 44); b.RenderTransform = new TranslateTransform(0, 30);
                    b.MaxWidth = 1920; b.HorizontalAlignment = HorizontalAlignment.Stretch;   // S3.3: ultrawide -> centred column
                    break;
            }
            return b;
        }

        private static bool recreating, ownerSet;
        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        private static void Open(Border root, Action closed)
        {
            var wasOpen = IsOpen;
            var wasVisible = win != null && win.IsVisible;
            // 4.0 (S3.1): a panel opened over a full-screen 3D stage (or over a panel that already sits on one) keeps the stage
            // visible behind it - frozen (no render loop), not hit-testable, under a scrim. The window stays opaque (no layered window).
            FrameworkElement backdrop = null;
            if (!opaque && wasVisible && !fading && !win.AllowsTransparency && win.Content is Grid oldHost)
            {
                if (shownTitle == "stage" && oldHost.Children.Count == 1) backdrop = oldHost.Children[0] as FrameworkElement;
                else if (backdropEl != null && oldHost.Children.Contains(backdropEl)) backdrop = backdropEl;
                if (backdrop != null)
                {
                    oldHost.Children.Remove(backdrop);
                    if (shownTitle == "stage") { var stageClosed = onClose; onClose = null; try { stageClosed?.Invoke(); } catch { } }   // Stage3D.Closed: stop rendering
                    opaque = true;
                }
            }
            generation++; fading = false;
            openPointer = CursorHider.Pos(); pointerLive = false;
            // 3.2 (Perf): full-screen views (3D stages) in an opaque window - a transparent ("layered") window is composited by Windows
            // in software and halves the frame rate. The mode cannot be changed after showing -> recreate the window.
            var recreated = false; var ownBeforeRecreate = false;
            if (win != null && win.AllowsTransparency == opaque)
            {
                ownBeforeRecreate = wasVisible && OwnForeground();   // P2b: closing the old window hands the foreground to nobody - decide before
                var old = win; recreating = true; win = null; dim = null; ownerSet = false;
                try { old.Close(); } catch { } finally { recreating = false; }
                recreated = true; wasOpen = false;
            }
            if (win == null)
            {
                ownerSet = false; win = new Window
                {
                    WindowStyle = WindowStyle.None, AllowsTransparency = !opaque, Topmost = false, ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize,
                    Title = WindowTitle, Left = 0, Top = 0
                };
                win.PreviewKeyDown += OnKey;
                // 4.0 S3R/R1: no keyboard menu mode (Alt tap from Native.ForceForeground) - it swallowed the next keys
                win.SourceInitialized += (s0, e0) =>
                    System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper((Window)s0).Handle)?.AddHook((IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
                    {
                        if (msg == 0x0112 && (wp.ToInt32() & 0xFFF0) == 0xF100) handled = true;   // WM_SYSCOMMAND / SC_KEYMENU
                        return IntPtr.Zero;
                    });
                // Alt+F4 / close: close the hub window; without a running game also exit Playnite (like any program)
                win.Closing += (s, e) =>
                {
                    if (exiting || recreating) return;   // Playnite is exiting -> the window may close
                    e.Cancel = true;
                    var exitPlaynite = !GameRunning();
                    Close(false);
                    if (exitPlaynite) ExitPlaynite();
                };
                win.Closed += (s, e) => { if (recreating || !ReferenceEquals(s, win)) return; win = null; dim = null; fading = false; BlockPlaynite(false); CapturePad(false); };
                win.Deactivated += (s, e) => { if (ReferenceEquals(s, win) && IsOpen && (DateTime.Now - openedAt).TotalMilliseconds > 1500 && custom == null && DialogDepth == 0 && !Setup.IsOpen) Close(false); };   // P2: the setup and our own system dialogs (folder picker, text input) keep the panel
            }
            win.Width = SystemParameters.PrimaryScreenWidth; win.Height = SystemParameters.PrimaryScreenHeight;
            if (dim == null || !wasVisible || recreated) { dim = new SolidColorBrush(Tokens.Scrim) { Opacity = 0 }; win.Background = dim; }
            dim.Color = opaque ? Tokens.Base : buttonRow ? Tokens.Black(0x66) : Tokens.Scrim;   // 4.0 board parity: dialogs dim the scene to 60 % (the band does the rest)   // full-screen views: no see-through when switching
            dim.BeginAnimation(Brush.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromSeconds(Math.Max(0.01, fadeIn + 0.05))));
            var host = new Grid();
            backdropEl = backdrop;
            if (backdrop != null)
            {
                backdrop.IsHitTestVisible = false;
                backdrop.CacheMode = new BitmapCache();   // frozen 3D scene: composite a cached bitmap instead of re-rendering the Viewport3D every frame
                host.Children.Add(backdrop);
                var scrim = new System.Windows.Shapes.Rectangle { Fill = Tokens.Brush(Tokens.Black(0x80)),   // S3.2: scene stays readable as context
                    IsHitTestVisible = false, Opacity = 0 };
                host.Children.Add(scrim);
                scrim.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(Math.Max(0.01, fadeIn))));
            }
            host.Children.Add(root);
            // R7: same path as Ⓑ (custom handlers decide). S5g: only a right-click that also went down here - the release of a
            // right-click that opened this window (shelf right-click = back to console select) must not go back a second level
            host.MouseRightButtonDown += (s, e) => rightDown = host;
            host.MouseRightButtonUp += (s, e) => { if (rightDown != host) return; rightDown = null; Pad(PadButton.B); };
            // 4.0 S5g: wheel moves the selection in list overlays (custom screens such as Stage3D handle the wheel themselves)
            host.PreviewMouseWheel += (s, e) => { if (custom != null || items.Count < 2) return; e.Handled = true; wheelAt = DateTime.Now; Pad(e.Delta < 0 ? PadButton.Down : PadButton.Up); };
            win.Content = host;
            onClose = closed;
            armed = null;
            openedAt = DateTime.Now;
            if (!wasOpen)
            {
                if (!wasVisible) prevForeground = Native.GetForegroundWindow();
                // "Always on top" only while a game is running; otherwise the window belongs to Playnite (task manager, dialogs etc. stay reachable)
                var game = GameRunning();
                win.Topmost = game;
                if (!game && (!wasVisible || recreated))
                {
                    try
                    {
                        var pw = PlayniteWindow();
                        // 3.2: set the owner at Win32 level only. A WPF owner makes Playnite set "ChildOpened" (and never reset it, because the window is only
                        // hidden) -> Playnite's own dimming (BorderDim) stayed permanently over the whole screen.
                        if (pw != null && pw != win && !ownerSet)
                        {
                            var hw = new System.Windows.Interop.WindowInteropHelper(win).EnsureHandle();
                            var hp = new System.Windows.Interop.WindowInteropHelper(pw).Handle;
                            if (hp != IntPtr.Zero) { SetWindowLong(hw, -8, hp.ToInt32()); ownerSet = true; if (!closingHooked) { closingHooked = true; pw.Closing += (o, x) => { exiting = true; pw.Dispatcher.BeginInvoke(new Action(() => { if (x.Cancel) exiting = false; }), System.Windows.Threading.DispatcherPriority.Background); }; } }
                        }
                    }
                    catch { }
                }
                // never steal focus from other programs: only activate when Playnite (or a game) is in front
                var mayActivate = game || ownBeforeRecreate || Native.ForegroundPid() == Native.OwnPid;
                win.ShowActivated = mayActivate;
                win.Show();
                if (mayActivate) { Native.ForceForeground(new System.Windows.Interop.WindowInteropHelper(win).Handle); win.Activate(); }
            }
            // 3.2 (R1): always (even when one overlay replaces another, e.g. start screen -> main menu) - otherwise controller input stays with Playnite
            BlockPlaynite(true);
            CapturePad(true);
            shownTitle = curTitle;
            root.Opacity = 0;
            root.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(Math.Max(0.01, fadeIn))));
            var tt = root.RenderTransform as TranslateTransform;
            if (tt != null)
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, Tokens.MotionStd) { EasingFunction = ease });
                tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, Tokens.MotionStd) { EasingFunction = ease });
            }
        }

        private static DateTime fadeStarted;
        /// <summary>4.0 (S3.1): title of the content currently in the window ("stage" = 3D stage) and the frozen stage kept behind a panel.</summary>
        private static string shownTitle;
        private static FrameworkElement backdropEl;

        /// <summary>Give focus back safely: to the previous window (e.g. the game) or to Playnite - never to a hidden hub window.</summary>
        /// <param name="wasOwn">3.2 (R4): whether Playnite/the game was in front BEFORE hiding - after Hide() Windows has already given the foreground to another program</param>
        internal static void RestoreFocus(bool? wasOwn = null)
        {
            if (!(wasOwn ?? OwnForeground())) return;   // user is in another program (e.g. task manager) -> bring nothing to the front
            var target = GameRunning() ? GameFocusTarget(prevForeground) : IntPtr.Zero;   // without a game always Playnite (prevForeground can be stale)
            var own = Handle;
            if (target == IntPtr.Zero || target == own || !IsWindowVisible(target))
            {
                var pw = PlayniteWindow();
                target = pw != null ? new System.Windows.Interop.WindowInteropHelper(pw).Handle : IntPtr.Zero;
            }
            if (target != IntPtr.Zero) Native.ForceForeground(target);
            AfterFocusRestored?.Invoke();
        }
        internal static Action AfterFocusRestored;

        /// <summary>1.2.1: window of the running game (set by the plugin core).</summary>
        internal static Func<IntPtr> GameWindow = () => IntPtr.Zero;

        /// <summary>1.2.1: where focus goes back to while a game runs. The remembered window only if it is a visible window of another
        /// program (e.g. the game itself); a Lumen/Playnite window (quick menu opened Settings, Playnite was in front) means the game window -
        /// otherwise Playnite comes to the front with its "game is running - Close" screen.</summary>
        internal static IntPtr GameFocusTarget(IntPtr remembered)
        {
            // 1.3-11: the game's own window wins; the remembered window only if it belongs to the game's process (another program in front,
            // e.g. an Explorer window, is not the game) or when the game window cannot be found
            IntPtr g = IntPtr.Zero;
            try { g = GameWindow(); } catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Game window"); }
            var rememberedOk = remembered != IntPtr.Zero && Native.IsVisible(remembered) && Native.WindowPid(remembered) != Native.OwnPid;
            if (rememberedOk && (g == IntPtr.Zero || Native.WindowPid(remembered) == Native.WindowPid(g))) { if (g == IntPtr.Zero) ConsoleHubPlugin.Log.Info("Focus back to the remembered window (game window not found)"); return remembered; }
            ConsoleHubPlugin.Log.Info("Focus back to the game window: " + (g == IntPtr.Zero ? "not found (Playnite)" : "found" + (Native.IsBorderless(g) ? " (borderless fullscreen)" : "")));
            return g;
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);

        /// <summary>Watchdog: close a stuck (hidden but visible) window.</summary>
        internal static void Watchdog()
        {
            if (win == null || !win.IsVisible || !fading) return;
            if ((DateTime.Now - fadeStarted).TotalSeconds < 1.5) return;
            var own0 = OwnForeground();
            fading = false; BlockPlaynite(false); win.Hide(); win.Content = null; backdropEl = null; shownTitle = null; CapturePad(false); RestoreFocus(own0);
            ConsoleHubPlugin.Log.Warn("Hub overlay: stuck fade-out ended");
        }

        /// <summary>Bring the overlay fully to the front again (e.g. when Playnite's fullscreen window appears over it at startup).</summary>
        public static void BringToFront()
        {
            if (!IsOpen || !OwnForeground()) return;
            try { if (win.Topmost) { win.Topmost = false; win.Topmost = true; } Native.ForceForeground(new System.Windows.Interop.WindowInteropHelper(win).Handle); } catch { }
        }

        public static void Close() => Close(true);

        public static void Close(bool restoreFocus)
        {
            Run(() =>
            {
                if (!IsOpen) { backing = false; return; }
                LastCloseByBack = backing; backing = false;
                var c = onClose; onClose = null; custom = null; items = new List<OverlayItem>(); cats = null;
                fading = true;
                var gen = ++generation;
                var hostGrid = win.Content as Grid;
                var root = hostGrid?.Children.Count > 0 ? hostGrid.Children[hostGrid.Children.Count - 1] as FrameworkElement : null;   // 4.0: panel = last child (backdrop/scrim below)
                var dur = TimeSpan.FromSeconds(Math.Max(0.01, fadeOut));
                fadeStarted = DateTime.Now;
                Action done = () =>
                {
                    if (gen != generation) return;   // something new was opened in the meantime
                    fading = false;
                    var own0 = OwnForeground();
                    BlockPlaynite(false);
                    win.Hide(); win.Content = null; backdropEl = null; shownTitle = null;
                    HeldGuard.Arm("overlay closed");   // 1.3-10
                    CapturePad(false);
                    if (restoreFocus) RestoreFocus(own0);
                };
                if (root != null)
                {
                    var a = new DoubleAnimation(0, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
                    a.Completed += (o, e) => done();
                    root.BeginAnimation(UIElement.OpacityProperty, a);
                    if (root.RenderTransform is TranslateTransform tt) tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, dur));
                    foreach (UIElement ch in hostGrid.Children) if (ch != root && ch != backdropEl) ch.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, dur));   // scrim
                    dim?.BeginAnimation(Brush.OpacityProperty, new DoubleAnimation(0, dur));
                }
                else done();
                try { c?.Invoke(); } catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Close overlay"); }
            });
        }

        // ======================= Entries =======================
        /// <summary>4.0 S3R/F2: current list is a centred row of buttons (dialog band) - ◀ ▶ move between them.</summary>
        private static bool buttonRow;
        private static object rightDown;

        private static UIElement Build(OverlayItem it)
        {
            if (it.Header)
            {
                var h = T((it.Text ?? "").ToUpper(De), Tokens.TypeCaption, DimBrush, null, FontWeights.Bold);
                h.Margin = new Thickness(20, 22, 0, 10);
                var hb = new Border { Child = h }; it.Root = hb;
                return hb;
            }
            if (buttonRow)
            {
                // dialog button: pill with round ends (height 60 -> radius 30), idle = glass fill, focus = solid pill
                it.IsButton = true;
                it.Label = T(it.Text, Tokens.TypeSmall + 2, TextBrush, Display, FontWeights.Bold); it.Label.VerticalAlignment = VerticalAlignment.Center;
                it.Root = new Border { Height = 75, MinWidth = 160, CornerRadius = new CornerRadius(37.5), Padding = new Thickness(39, 0, 39, 0), Background = ButtonIdleBrush, Cursor = Cursors.Hand, Child = it.Label };
                it.Label.HorizontalAlignment = HorizontalAlignment.Center;
                // board: focused button = light pill with a dark gap and a white ring (box-shadow 0 0 0 3px base, 0 0 0 5.5px white)
                it.Ring = new Border { CornerRadius = new CornerRadius(46), BorderThickness = new Thickness(3.75 * Tokens.RingScale), Padding = new Thickness(4.5), Margin = new Thickness(4, 0, 4, 0), BorderBrush = Brushes.Transparent, Child = it.Root };
                it.Ring.MouseEnter += (s, e) => { if (HoverOk) Select(items.IndexOf(it)); };
                it.Ring.MouseLeftButtonUp += (s, e) => { Select(items.IndexOf(it)); Activate(it); };
                return it.Ring;
            }
            it.Root = new Border { CornerRadius = new CornerRadius(Tokens.RadiusRow), Padding = new Thickness(20, 12, 22, 12), Margin = new Thickness(0, 0, 0, 4), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition()); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            FrameworkElement lead;
            if (it.Image != null || it.ImageUrl != null)
            {
                var img = new Image { Width = 46, Height = 46, Stretch = Stretch.UniformToFill, Margin = new Thickness(0, 0, 14, 0), Source = it.Image };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                if (it.Image == null) Load(img, it.ImageUrl);
                lead = new Border { CornerRadius = new CornerRadius(Tokens.RadiusS), Child = img, ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center };
            }
            else
            {
                var ic = T(it.Checked ? "" : it.Icon, Tokens.TypeBody, it.Checked ? GoodBrush : TextBrush, Icons);
                ic.Width = string.IsNullOrEmpty(it.Icon) && !it.Checked ? 0 : 40; ic.VerticalAlignment = VerticalAlignment.Center;
                it.Lead = ic; lead = ic;
            }
            Grid.SetRowSpan(lead, 2);
            it.Label = T(it.Text, Tokens.TypeBody, TextBrush, null, FontWeights.SemiBold); it.Label.VerticalAlignment = VerticalAlignment.Center;
            it.ValueText = T(it.Value, Tokens.TypeSmall, it.ValueBrush ?? DimBrush, null, FontWeights.SemiBold); it.ValueText.VerticalAlignment = VerticalAlignment.Center; it.ValueText.Margin = new Thickness(14, 0, 0, 0);
            Grid.SetColumn(it.Label, 1); Grid.SetColumn(it.ValueText, 2);
            g.Children.Add(lead); g.Children.Add(it.Label);
            if (it.Switch.HasValue)
            {
                // on/off as a switch (concept v2) instead of "an"/"aus" text
                it.SwitchKnob = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13) };
                it.SwitchTrack = new Border { Width = 60, Height = 34, CornerRadius = new CornerRadius(17), Padding = new Thickness(4, 0, 4, 0), Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = it.SwitchKnob };
                Grid.SetColumn(it.SwitchTrack, 2); Grid.SetRowSpan(it.SwitchTrack, 2);
                g.Children.Add(it.SwitchTrack);
                PaintSwitch(it, false);
            }
            else g.Children.Add(it.ValueText);
            if (!string.IsNullOrEmpty(it.Sub) || it.Progress >= 0)
            {
                var sub = new StackPanel { Margin = new Thickness(0, 3, 0, 0) };
                if (!string.IsNullOrEmpty(it.Sub)) { var s = T(it.Sub, 17, DimBrush); /* 4.0 (S3.2): readable at 10 ft */ s.TextWrapping = TextWrapping.Wrap; s.TextTrimming = TextTrimming.None; sub.Children.Add(s); it.SubText = s; }
                if (it.Progress >= 0)
                {
                    var bar = new Grid { Height = 6, Margin = new Thickness(0, 6, 0, 2), Background = HairBrush };
                    bar.Children.Add(new Border { CornerRadius = new CornerRadius(Tokens.RadiusXS), Background = AccentBrush, HorizontalAlignment = HorizontalAlignment.Left, Width = 0, Tag = it.Progress });
                    bar.SizeChanged += (o, e) => { var b = (Border)bar.Children[0]; b.Width = bar.ActualWidth * Math.Max(0, Math.Min(1, (double)b.Tag)); };
                    sub.Children.Add(bar);
                }
                // switch rows: the sub text must not run under the switch (S3R/F2)
                Grid.SetColumn(sub, 1); Grid.SetColumnSpan(sub, it.Switch.HasValue ? 1 : 2); Grid.SetRow(sub, 1);
                g.Children.Add(sub);
            }
            it.Root.Child = g;
            it.Root.MouseEnter += (s, e) => { if (HoverOk) Select(items.IndexOf(it)); };
            it.Root.MouseLeftButtonUp += (s, e) => { Select(items.IndexOf(it)); Activate(it); };
            return it.Root;
        }

        // 4.0 (P01): cache finished images per address (bounded) and load at most 4 at a time
        private static readonly Dictionary<string, BitmapImage> imgCache = new Dictionary<string, BitmapImage>(StringComparer.OrdinalIgnoreCase);
        private static readonly Queue<string> imgOrder = new Queue<string>();
        private static readonly System.Threading.SemaphoreSlim imgSlots = new System.Threading.SemaphoreSlim(4);

        internal static void Load(Image img, string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            lock (imgCache) { if (imgCache.TryGetValue(url, out var hit)) { img.Source = hit; return; } }
            // 3.2 (Perf): load network images in the background (the achievements page previously blocked the UI thread up to 0.5 s per image)
            {
                System.Threading.Tasks.Task.Run(async () =>
                {
                    await imgSlots.WaitAsync();   // 4.0: async wait - hundreds of queued rows must not park hundreds of pool threads
                    try
                    {
                        byte[] data;
                        if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) { using (var wc = new TimedWebClient()) data = wc.DownloadData(url); }
                        else data = System.IO.File.ReadAllBytes(url);
                        var b = new BitmapImage();
                        using (var ms = new System.IO.MemoryStream(data))
                        { b.BeginInit(); b.StreamSource = ms; b.DecodePixelWidth = 92; b.CacheOption = BitmapCacheOption.OnLoad; b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile; b.EndInit(); }
                        b.Freeze();
                        lock (imgCache)
                        {
                            if (!imgCache.ContainsKey(url)) { imgCache[url] = b; imgOrder.Enqueue(url); }
                            while (imgOrder.Count > 400) imgCache.Remove(imgOrder.Dequeue());
                        }
                        Application.Current?.Dispatcher.BeginInvoke(new Action(() => img.Source = b), System.Windows.Threading.DispatcherPriority.Background);
                    }
                    catch { }
                    finally { imgSlots.Release(); }
                });
            }
        }

        /// <summary>Change the value/text of an entry afterwards.</summary>
        public static void Update(OverlayItem it, string value = null, string text = null, bool? check = null)
        {
            Run(() =>
            {
                if (value != null) { it.Value = value; if (it.ValueText != null) it.ValueText.Text = value; }
                if (text != null) { it.Text = text; if (it.Label != null) it.Label.Text = text; }
                if (check.HasValue) it.Checked = check.Value;
            });
        }

        // ======================= Input =======================
        /// <summary>
        /// Playnite also translates controller buttons into key presses for the active window. When controller input comes from the
        /// hub itself, these "echo" keys are ignored - otherwise the selection jumps two entries at a time.
        /// </summary>
        internal static DateTime LastPadInput = DateTime.MinValue;
        /// <summary>Last controller activity at all (gamepad thread) - even if it did not go through PadInput (e.g. hub button Ⓑ).</summary>
        internal static Func<DateTime> LastPadActivity = () => DateTime.MinValue;

        public static void PadInput(PadButton b) { LastPadInput = DateTime.Now; Pad(b); }

        public static void Pad(PadButton b)
        {
            Run(() =>
            {
                if (!IsOpen) return;
                if (custom != null)
                {
                    if (custom(b)) return;
                    if (b == PadButton.B || b == PadButton.Back) Back();
                    return;
                }
                if (items.Count == 0) { if (b == PadButton.B || b == PadButton.A) Back(); return; }
                var it = sel >= 0 && sel < items.Count ? items[sel] : null;
                // 4.0 (owner 2026-11-24): category rail reachable with the D-pad
                if (cats != null && onRail)
                {
                    switch (b)
                    {
                        case PadButton.Up: SetCategory(catSel - 1, 0); return;
                        case PadButton.Down: SetCategory(catSel + 1, 0); return;
                        case PadButton.LB: SetCategory(catSel - 1, 0); return;
                        case PadButton.RB: SetCategory(catSel + 1, 0); return;
                        case PadButton.Right: case PadButton.A: SetRail(false); Sound(); return;
                        case PadButton.Left: Edge(); return;
                    }
                }
                else if (cats != null && b == PadButton.Left && !(it?.Adjust != null && it.Switch == null)) { SetRail(true); Sound(); return; }   // ◀ on a row that is not a ‹value› choice
                else if (cats != null && (b == PadButton.B || b == PadButton.Back)) { HubSound.Play("back", 0.3); SetRail(true); return; }   // Ⓑ in the rows = one level up to the rail; Ⓑ on the rail closes
                switch (b)
                {
                    case PadButton.Up: Move(-1); break;
                    case PadButton.Down: Move(1); break;
                    case PadButton.LB: if (cats != null) SetCategory(catSel - 1, 0); else for (int i = 0; i < 6; i++) Move(-1); break;
                    case PadButton.RB: if (cats != null) SetCategory(catSel + 1, 0); else for (int i = 0; i < 6; i++) Move(1); break;
                    case PadButton.Left: if (buttonRow) Move(-1); else if (it?.Adjust != null) { it.Adjust(-1); Sound(); } break;
                    case PadButton.Right: if (buttonRow) Move(1); else if (it?.Adjust != null) { it.Adjust(1); Sound(); } break;
                    case PadButton.A: if (it != null) { HubSound.Play("select", 0.3); Activate(it); } break;   // 4.0 S5d: generated UI sounds
                    case PadButton.B: case PadButton.Back: HubSound.Play("back", 0.3); Back(); break;
                }
            });
        }

        /// <summary>3.2: was the last overlay closed with Ⓑ/back (not by an action)? For "one level back" to the main menu.</summary>
        internal static bool LastCloseByBack;
        /// <summary>P2: &gt; 0 while Lumen shows a system dialog (folder picker, text input) over a panel - losing focus to it must not close the panel.</summary>
        internal static int DialogDepth;
        internal static T WithDialog<T>(Func<T> show) { DialogDepth++; try { return show(); } finally { DialogDepth--; } }
        private static bool backing;
        private static void Back() { backing = true; Close(true); }

        /// <summary>Keyboard key -> pad button for Lumen's own screens (null = not a navigation key).</summary>
        internal static PadButton? KeyToPad(Key k)
        {
            switch (k)
            {
                case Key.Up: return PadButton.Up;
                case Key.Down: return PadButton.Down;
                case Key.Left: return PadButton.Left;
                case Key.Right: return PadButton.Right;
                case Key.PageUp: return PadButton.LB;
                case Key.PageDown: return PadButton.RB;
                case Key.Enter: case Key.Space: return PadButton.A;
                case Key.Escape: case Key.Back: return PadButton.B;
                case Key.X: return PadButton.X;
                case Key.Y: return PadButton.Y;
            }
            return null;
        }

        /// <summary>True while a key press is probably Playnite's echo of a controller button (ignore it).</summary>
        internal static bool IsPadEcho()
        {
            var lastPad = LastPadInput > LastPadActivity() ? LastPadInput : LastPadActivity();
            if ((DateTime.Now - lastPad).TotalSeconds < 1.5) return true; // echo of the controller input
            return Gamepad.AnyDownNow();   // 4.0: echo arrived before the pad poll saw the press
        }

        /// <summary>4.0 S3R/R1: keyboard key that reached Playnite's window while the hub is shown (hub window not focused).</summary>
        internal static void KeyboardInput(PadButton b) { if (!IsPadEcho()) Pad(b); }

        /// <summary>4.0 S3R/R1: a key KeyboardNav already acted on (it opened this window) arrives here a second time - ignore it once.</summary>
        internal static Key SwallowKey = Key.None; internal static DateTime SwallowUntil;

        private static void OnKey(object s, KeyEventArgs e)
        {
            var b = KeyToPad(e.Key);
            if (b == null) return;
            e.Handled = true;
            // R7: auto-repeat only for navigation; a held Enter/Esc must not confirm two-step actions
            if (e.IsRepeat && b != PadButton.Up && b != PadButton.Down && b != PadButton.Left && b != PadButton.Right) return;
            if (e.Key == SwallowKey && DateTime.Now < SwallowUntil) { SwallowKey = Key.None; return; }
            if (IsPadEcho()) return;
            Pad(b.Value);
        }

        private static int Next(int from, int d)
        {
            var i = from;
            do { i += d; } while (i >= 0 && i < items.Count && items[i].Header);
            return i >= 0 && i < items.Count ? i : from;
        }

        private static void Move(int d) { var n = Next(sel, d); if (n != sel) { Select(n); FocusSound(items[n]); } else Edge(); }
        /// <summary>1.3-7 sound cues: switches, ‹choices› and confirm rows sound different from plain rows (Settings → Sound cues).</summary>
        private static void FocusSound(OverlayItem it)
        {
            var n = HubSettings.Current?.SoundCues != true || it == null ? null
                  : it.Confirm ? "tick_warn" : it.Switch != null ? "tick_switch" : it.Adjust != null ? "tick_choice" : null;
            if (n != null) HubSound.Play(n, 0.25); else Sound();
        }
        // 4.0 S5g: soft bump at the end of a list (throttled so a held stick does not buzz)
        private static DateTime edgeAt;
        internal static void Edge() { if ((DateTime.Now - edgeAt).TotalMilliseconds < 300) return; edgeAt = DateTime.Now; HubSound.Play("edge", 0.35); }

        /// <summary>4.0: rows of a long list not built yet (see Show) - built on demand before navigation reaches them.</summary>
        private static Action pendingBuild;

        private static void Select(int i)
        {
            if (i < 0 || i >= items.Count || items[i].Header) return;
            if (items[i].Root == null) pendingBuild?.Invoke();
            if (items[i].Root == null) return;
            if (sel >= 0 && sel < items.Count && items[sel].Root != null) Paint(items[sel], false);
            sel = i;
            Paint(items[sel], true);
            var root = items[sel].Root;   // 1.5-1: on a fresh page the row is not laid out yet - scroll once it is (reopen with a row far down)
            if (root.IsLoaded) root.BringIntoView();
            else root.Dispatcher.BeginInvoke(new Action(() => { if (sel >= 0 && sel < items.Count && items[sel].Root == root) root.BringIntoView(); }), System.Windows.Threading.DispatcherPriority.Loaded);
            if (armed != null && armed != items[sel]) Disarm();
        }

        /// <summary>4.0 S3R/F2: focus = solid light pill; text, icon, value and switch switch to dark ink on it.</summary>
        private static void Paint(OverlayItem it, bool f)
        {
            if (it.Root == null) return;
            var gained = f && !it.Focused; it.Focused = f;
            if (gained && !it.IsButton)
            {
                // S5g focus feel: the row's pill fades in fast (rows cannot scale - the list's scroll viewer would clip the round ends)
                var b = new SolidColorBrush(Tokens.Pill) { Opacity = 0.35 };
                b.BeginAnimation(Brush.OpacityProperty, new DoubleAnimation(1, Tokens.MotionFast) { EasingFunction = Tokens.EaseOut });
                it.Root.Background = b;
            }
            else it.Root.Background = f ? (it.Root.Background is SolidColorBrush cur && cur != PillBrush && !it.IsButton && cur.Color == Tokens.Pill ? cur : PillBrush) : (it.IsButton ? ButtonIdleBrush : Brushes.Transparent);
            if (!it.IsButton && Tokens.RingScale > 1) { it.Root.BorderThickness = new Thickness(3); it.Root.BorderBrush = f ? AccentSolid : Brushes.Transparent; }   // 1.3-3 large focus ring
            if (it.Ring != null)
            {
                it.Ring.BorderBrush = f ? TextBrush : Brushes.Transparent;
                // S5g focus lift: dialog buttons grow slightly (1.00 -> 1.04) on their ring; the press pulse stays on the inner pill
                if (!(it.Ring.RenderTransform is ScaleTransform lift) || lift.IsFrozen) { lift = new ScaleTransform(1, 1); it.Ring.RenderTransform = lift; it.Ring.RenderTransformOrigin = new Point(0.5, 0.5); }
                var to = f ? 1.04 : 1.0;
                var a = new DoubleAnimation(to, Tokens.MotionFast) { EasingFunction = Tokens.EaseOut };
                lift.BeginAnimation(ScaleTransform.ScaleXProperty, a); lift.BeginAnimation(ScaleTransform.ScaleYProperty, a);
            }
            if (it.Label != null) it.Label.Foreground = armed == it ? (f ? WarnOnPillBrush : WarnBrush) : (f ? PillTextBrush : TextBrush);
            if (it.ValueText != null) it.ValueText.Foreground = f ? PillDimBrush : (it.ValueBrush ?? DimBrush);
            if (it.Lead != null) it.Lead.Foreground = f ? PillTextBrush : (it.Checked ? GoodBrush : TextBrush);
            if (it.SubText != null) it.SubText.Foreground = f ? PillDimBrush : DimBrush;
            PaintSwitch(it, f);
        }

        /// <summary>1.3-8: name for Windows Narrator / UI Automation = row text, then its value or switch state; the sub line as help text.</summary>
        private static void Describe(OverlayItem it)
        {
            var el = (UIElement)it.Label ?? it.Root; if (el == null) return;   // the label: borders have no automation peer
            var name = it.Label?.Text ?? it.Text ?? "";
            var v = it.Switch != null ? (it.Switch == true ? L.T("on") : L.T("off")) : (it.ValueText?.Text ?? it.Value)?.Trim(' ', '‹', '›', '<', '>');   // "‹ value ›" -> "value"
            AutomationProperties.SetName(el, string.IsNullOrEmpty(v) ? name : name + ", " + v);
            if (!string.IsNullOrEmpty(it.Sub)) AutomationProperties.SetHelpText(el, it.Sub);
        }

        private static void PaintSwitch(OverlayItem it, bool f)
        {
            Describe(it);
            if (it.SwitchTrack == null) return;
            var on = it.Switch == true;
            it.SwitchTrack.Background = on ? AccentSolid : (f ? SwitchOffOnPillBrush : SwitchOffBrush);
            it.SwitchKnob.Background = on ? BaseBrush : (f ? PillTextBrush : TextBrush);
            it.SwitchKnob.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        }

        /// <summary>Change a switch item's state (settings toggles).</summary>
        public static void SetSwitch(OverlayItem it, bool on)
        {
            Run(() => { it.Switch = on; PaintSwitch(it, sel >= 0 && sel < items.Count && items[sel] == it); });
        }

        private static void Activate(OverlayItem it)
        {
            if (it.Invoke == null) { if (it.Adjust != null) it.Adjust(1); return; }
            if (it.Confirm && armed == it && DateTime.Now < armedAt.AddMilliseconds(300)) return;   // 1.3-5: a double-tap / bounce never confirms
            if (it.Confirm && (armed != it || DateTime.Now > armedUntil))
            {
                Disarm(); armed = it; armedAt = DateTime.Now; armedUntil = DateTime.Now.AddSeconds(4);
                it.Label.Text = it.Text + (it.IsButton ? L.T(" – Ⓐ again") : L.T(" – press Ⓐ again to confirm")); Paint(it, sel >= 0 && sel < items.Count && items[sel] == it);
                return;
            }
            Disarm();
            Sound();
            PressFx.Pulse(it.Root, 0.95);
            try { it.Invoke(); } catch (Exception e) { ConsoleHubPlugin.Log.Error(e, "Overlay action"); }
        }

        private static void Disarm()
        {
            if (armed == null) return;
            var was = armed; armed = null;
            if (was.Label != null) { was.Label.Text = was.Text; Paint(was, sel >= 0 && sel < items.Count && items[sel] == was); }
        }
    }
}
