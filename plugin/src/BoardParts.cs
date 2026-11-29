using Playnite.SDK;
using Playnite.SDK.Controls;
using Playnite.SDK.Models;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ConsoleHub
{
    /// <summary>4.0 board parity: small pieces the concept board has and plain WPF/theme XAML cannot draw.</summary>
    internal static class BoardText
    {
        /// <summary>Letter-spaced text (WPF has no tracking): one TextBlock per character.</summary>
        public static StackPanel Tracked(string text, double size, double spacing, Brush fg, FontWeight weight)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (string.IsNullOrEmpty(text)) return sp;
            for (int i = 0; i < text.Length; i++)
                sp.Children.Add(new TextBlock { Text = text[i].ToString(), FontSize = size, FontWeight = weight, Foreground = fg, FontFamily = HubOverlay.Ui,
                                                Margin = new Thickness(i == 0 ? 0 : spacing, 0, 0, 0) });
            return sp;
        }
    }

    /// <summary>Theme element "ConsoleHub_Eyebrow": the platform name, uppercase and letter-spaced (board: 12 px, 3 px tracking).</summary>
    public class EyebrowControl : PluginUserControl
    {
        private static readonly Brush Fg = new SolidColorBrush(Tokens.White(0xB3));
        public EyebrowControl() { Focusable = false; IsHitTestVisible = false; }

        public override void GameContextChanged(Game oldContext, Game newContext)
        {
            var name = newContext?.Platforms?.FirstOrDefault()?.Name ?? "";
            // shrinks (never grows) when the theme gives it a MaxWidth, e.g. next to the status badges in Details
            Content = new Viewbox { Child = BoardText.Tracked(name.ToUpperInvariant(), 17, 4.5, Fg, FontWeights.Bold), Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left };
        }
    }

    /// <summary>Theme element "ConsoleHub_FavButton": round heart button next to "Game options" (board Details-v2). Ⓐ/Enter toggles favourite.</summary>
    public class FavButtonControl : PluginUserControl
    {
        private readonly Button button;
        private readonly TextBlock heart;
        private readonly Border bg;
        private Game game;

        public FavButtonControl()
        {
            heart = new TextBlock { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 26, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            bg = new Border { Width = 78, Height = 78, CornerRadius = new CornerRadius(39), Child = heart };
            var outer = new Border { CornerRadius = new CornerRadius(44), Padding = new Thickness(4.5), BorderThickness = new Thickness(3.5), BorderBrush = Brushes.Transparent, Child = bg };
            button = new Button { Focusable = true, Cursor = Cursors.Hand, Content = outer, ToolTip = L.T("Favourite") };
            button.Template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
            button.Click += (s, e) => Toggle();
            // Playnite turns Ⓐ into a key press; a templated Button does not click on it by itself
            button.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter || e.Key == Key.Space) { e.Handled = true; Toggle(); } };
            button.GotKeyboardFocus += (s, e) => { focused = this; Paint(); };
            button.LostKeyboardFocus += (s, e) => { if (focused == this) focused = null; Paint(); };
            button.MouseEnter += (s, e) => Paint();
            button.MouseLeave += (s, e) => Paint();
            Content = button;
            Paint();
        }

        public override void GameContextChanged(Game oldContext, Game newContext) { game = newContext; Paint(); }

        private static FavButtonControl focused;
        /// <summary>Ⓐ from the plugin's pad reader while Details is in front (Playnite only clicks its own buttons). True = handled.</summary>
        internal static bool ActivateFocused()
        {
            var f = focused;
            if (f == null || !f.button.IsKeyboardFocused) return false;
            f.Toggle(); return true;
        }

        private void Toggle()
        {
            if (game == null) return;
            try
            {
                game.Favorite = !game.Favorite;
                API.Instance.Database.Games.Update(game);
                HubSound.Play(game.Favorite ? "toggle_on" : "toggle_off", 0.3);
            }
            catch (Exception ex) { ConsoleHubPlugin.Log.Warn(ex, "favourite toggle"); }
            Paint();
        }

        private void Paint()
        {
            var fav = game?.Favorite == true;
            var focus = button != null && (button.IsKeyboardFocused || button.IsMouseOver);
            heart.Text = fav ? "" : "";   // HeartFill / Heart
            bg.Background = focus ? HubOverlay.PillBrush : new SolidColorBrush(Tokens.White(0x1A));
            heart.Foreground = fav ? new SolidColorBrush(Color.FromRgb(0xFF, 0x7A, 0x9A)) : (focus ? HubOverlay.PillTextBrush : HubOverlay.TextBrush);
            ((Border)button.Content).BorderBrush = button.IsKeyboardFocused ? Brushes.White : Brushes.Transparent;
        }
    }
}

namespace ConsoleHub
{
    using Playnite.SDK;
    using Playnite.SDK.Controls;
    using Playnite.SDK.Models;
    using System;
    using System.IO;
    using System.Linq;
    using System.Windows;
    using System.Windows.Controls;
    using System.Windows.Media;
    using System.Windows.Media.Imaging;

    /// <summary>
    /// Theme element "ConsoleHub_MenuHeader" (game menu, board Submenu-v2): 72 px cover, letter-spaced platform eyebrow,
    /// title and subtitle (the part of the name after ": " or " - "). The theme keeps its plain header as fallback.
    /// </summary>
    public class MenuHeaderControl : PluginUserControl
    {
        public MenuHeaderControl() { Focusable = false; IsHitTestVisible = false; }

        public override void GameContextChanged(Game oldContext, Game newContext)
        {
            var g = newContext;
            if (g == null) { Content = null; return; }
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 0, 16, 24), MaxWidth = 462, HorizontalAlignment = HorizontalAlignment.Left };
            try
            {
                var path = string.IsNullOrEmpty(g.CoverImage) ? null : API.Instance.Database.GetFullFilePath(g.CoverImage);
                if (path != null && File.Exists(path))
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.UriSource = new Uri(path); bmp.DecodePixelWidth = 216; bmp.EndInit(); bmp.Freeze();
                    row.Children.Add(new Border { Width = 90, Height = 90, CornerRadius = new CornerRadius(18), Margin = new Thickness(0, 0, 21, 0), VerticalAlignment = VerticalAlignment.Center,
                                                  Background = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill } });
                }
            }
            catch { }
            var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Width = 330 };
            var plat = g.Platforms?.FirstOrDefault()?.Name ?? "";
            if (plat.Length > 0) { var eb = BoardText.Tracked(plat.ToUpperInvariant(), 17, 4.5, new SolidColorBrush(Tokens.White(0xB3)), FontWeights.Bold); eb.HorizontalAlignment = HorizontalAlignment.Left; col.Children.Add(new Viewbox { Child = eb, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left }); }
            var name = g.Name ?? ""; string sub = null;
            foreach (var sep in new[] { ": ", " - ", " – " })
            {
                var i = name.IndexOf(sep, StringComparison.Ordinal);
                if (i > 0 && i + sep.Length < name.Length) { sub = name.Substring(i + sep.Length).Trim(); name = name.Substring(0, i).Trim(); break; }
            }
            col.Children.Add(new TextBlock { Text = name, FontSize = 32, FontWeight = FontWeights.ExtraBold, FontFamily = HubOverlay.Display, Foreground = HubOverlay.TextBrush,
                                             TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
            if (!string.IsNullOrEmpty(sub))
                col.Children.Add(new TextBlock { Text = sub, FontSize = 21, FontFamily = HubOverlay.Ui, Foreground = new SolidColorBrush(Tokens.White(0xBF)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
            row.Children.Add(col);
            Content = row;
        }
    }
}

namespace ConsoleHub
{
    using Playnite.SDK.Models;
    using System;
    using System.Windows;
    using System.Windows.Controls;
    using System.Windows.Media;

    /// <summary>
    /// Playnite fills theme custom elements only in its views, not inside the game-menu DataTemplate. This hook fills
    /// "ConsoleHub_MenuHeader" when Playnite's game menu window loads (its DataContext there is the game).
    /// </summary>
    internal static class MenuHeaderHook
    {
        private static bool installed;
        /// <summary>True while Playnite's game menu window is open (pad Ⓑ belongs to it then).</summary>
        internal static bool MenuOpen;
        public static void Install()
        {
            if (installed) return; installed = true;
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, e) =>
            {
                try
                {
                    var w = s as Window;
                    if (w == null || w.GetType().Name != "GameMenuWindow") return;
                    // the Ⓑ that closes Playnite's game menu must not also run Lumen's "back" (shelf -> previous level)
                    MenuOpen = true;
                    w.Closed += (o, a) => { MenuOpen = false; ShelfControl.UiClosedAt = DateTime.Now; };
                    w.Dispatcher.BeginInvoke(new Action(() => Fill(w)), System.Windows.Threading.DispatcherPriority.Loaded);
                }
                catch (Exception ex) { ConsoleHubPlugin.Log.Warn(ex, "menu header hook"); }
            }));
        }

        /// <summary>
        /// 4.0 board parity workaround: Playnite centres the game-menu content in its full-screen window (VA=Center set in its own XAML).
        /// Stretch the sheet to the full height, centre the list inside it, and add a bottom scrim with the menu's own hint bar,
        /// which also hides the shelf's hint bar behind the menu.
        /// </summary>
        private static void Sheet(ContentControl header)
        {
            Border sheet = null; Grid root = null; FrameworkElement inner = null;
            for (DependencyObject x = header, prev = null; x != null; prev = x, x = VisualTreeHelper.GetParent(x))
            {
                if (sheet == null && x is Border b && b.Margin.Left > 0) { sheet = b; inner = prev as FrameworkElement; }
                if (x is Grid g && g.Name == "GridMain") { root = g; break; }
            }
            if (sheet == null || root == null || root.Tag as string == "lumen") return;
            root.Tag = "lumen";
            sheet.VerticalAlignment = VerticalAlignment.Top; sheet.Height = root.ActualHeight > 0 ? root.ActualHeight : 1080;
            Grid.SetRow(sheet, 0); Grid.SetRowSpan(sheet, Math.Max(1, root.RowDefinitions.Count));
            if (inner != null) inner.VerticalAlignment = VerticalAlignment.Center;
            var scrim = new System.Windows.Shapes.Rectangle { Height = 190, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false,
                Fill = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Tokens.Black(0x00), 0), new GradientStop(Color.FromArgb(0xF2, 7, 7, 12), 0.45), new GradientStop(Color.FromArgb(0xFF, 7, 7, 12), 0.7) }, 90) };
            var bar = Hints.Bar(L.T("Ⓐ Select   Ⓑ Back"), true, false);
            bar.VerticalAlignment = VerticalAlignment.Bottom; bar.Margin = new Thickness(66, 0, 66, 20);   // same spot as the shelf bar it covers bar.IsHitTestVisible = false;
            int rs = Math.Max(1, root.RowDefinitions.Count), cs = Math.Max(1, root.ColumnDefinitions.Count);
            Grid.SetRowSpan(scrim, rs); Grid.SetColumnSpan(scrim, cs); Grid.SetRowSpan(bar, rs); Grid.SetColumnSpan(bar, cs);
            root.Children.Add(scrim); root.Children.Add(bar);
        }

        private static void Fill(DependencyObject d)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                if (c is ContentControl cc && cc.Name == "ConsoleHub_MenuHeader")
                {
                    if (cc.Content == null && cc.DataContext is Game g) { var h = new MenuHeaderControl(); h.GameContextChanged(null, g); cc.Content = h; }
                    try { Sheet(cc); } catch (Exception ex) { ConsoleHubPlugin.Log.Warn(ex, "menu sheet"); }
                    return;
                }
                Fill(c);
            }
        }
    }
}
