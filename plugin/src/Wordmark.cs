using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace ConsoleHub
{
    /// <summary>
    /// R4: Lumen wordmark - the designed stand-in for a game logo when no logo exists anywhere
    /// (accent bar, big title, small spaced subtitle). One look for details, Big Art, screensaver and cart labels.
    /// </summary>
    internal static class Wordmark
    {
        private static readonly Regex Tags = new Regex(@"\s*[\(\[][^\)\]]*[\)\]]", RegexOptions.Compiled);

        /// <summary>"Zelda: Link's Awakening DX" -> ("Zelda", "Link's Awakening DX"); "Tetris" -> ("Tetris", null).</summary>
        public static void Split(string name, out string main, out string sub)
        {
            var n = Regex.Replace(Tags.Replace(name ?? "", ""), @"\s+", " ").Trim();
            if (n.Length == 0) n = (name ?? "").Trim();
            sub = null; main = n;
            foreach (var sep in new[] { ": ", " - ", " – " })
            {
                var i = n.IndexOf(sep, StringComparison.Ordinal);
                if (i >= 2 && i + sep.Length < n.Length - 1) { main = n.Substring(0, i).Trim(); sub = n.Substring(i + sep.Length).Trim(); break; }
            }
        }

        /// <summary>WPF element (left aligned). size = main title font size.</summary>
        public static FrameworkElement Element(string name, double size, int maxLines = 2)
        {
            Split(name, out var main, out var sub);
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Effect = new DropShadowEffect { ShadowDepth = 0, BlurRadius = 18, Opacity = 0.8 } };
            sp.Children.Add(new Border { Width = Math.Round(size * 0.9), Height = Math.Max(3, Math.Round(size * 0.07)), CornerRadius = new CornerRadius(2), Background = HubOverlay.AccentBrush, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(2, 0, 0, size * 0.16) });
            sp.Children.Add(new TextBlock
            {
                Text = main, FontSize = size, FontWeight = FontWeights.Bold, FontFamily = HubOverlay.Display, Foreground = Brushes.White,
                TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.WordEllipsis, LineHeight = size * 1.02, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                MaxHeight = size * 1.02 * maxLines + 2
            });
            if (sub != null)
                sp.Children.Add(new TextBlock
                {
                    Text = Spaced(sub.ToUpperInvariant()), FontSize = Math.Max(12, size * 0.34), FontWeight = FontWeights.SemiBold, FontFamily = HubOverlay.Display,
                    Foreground = HubOverlay.TextBrush, Opacity = 0.82, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.WordEllipsis,
                    MaxHeight = size * 0.34 * 1.3 * 2 + 2, Margin = new Thickness(2, size * 0.12, 0, 0)
                });
            return sp;
        }

        /// <summary>Draws the wordmark into a texture rect (cart labels, case placeholders); bottom-left aligned.</summary>
        public static void Draw(DrawingContext dc, Rect r, string name, FontFamily font, Color accent)
        {
            Split(name, out var main, out var sub);
            double pad = r.Width * 0.08, maxW = r.Width - 2 * pad;
            double size = Math.Max(14, r.Width / (main.Length > 18 ? 9.5 : 7.5));
            var ft = new FormattedText(main, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(font, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), size, Brushes.White, 1.0)
            { MaxTextWidth = maxW, MaxLineCount = 4, Trimming = TextTrimming.WordEllipsis, LineHeight = size * 1.04 };
            FormattedText st = null;
            if (sub != null)
                st = new FormattedText(Spaced(sub.ToUpperInvariant()), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface(font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), size * 0.36, new SolidColorBrush(Tokens.White(215)), 1.0)
                { MaxTextWidth = maxW, MaxLineCount = 2, Trimming = TextTrimming.WordEllipsis };
            double bottom = r.Bottom - r.Height * 0.08;
            double subH = st == null ? 0 : st.Height + size * 0.18;
            double y = bottom - subH - ft.Height;
            var bar = new Rect(r.X + pad, y - size * 0.32, size * 1.1, Math.Max(2, size * 0.09));
            dc.DrawRoundedRectangle(new SolidColorBrush(accent), null, bar, bar.Height / 2, bar.Height / 2);
            dc.DrawText(ft, new Point(r.X + pad, y));
            if (st != null) dc.DrawText(st, new Point(r.X + pad, bottom - st.Height));
        }

        /// <summary>Thin spaces between letters - WPF has no letter-spacing.</summary>
        private static string Spaced(string s)
        {
            if (s.Length > 40) return s;
            var b = new System.Text.StringBuilder(s.Length * 2);
            char prev = ' ';
            foreach (var c in s) { if (prev != ' ' && c != ' ') b.Append(' '); b.Append(c); prev = c; }
            return b.ToString();
        }
    }
}
