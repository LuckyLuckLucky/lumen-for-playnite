using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ConsoleHub
{
    /// <summary>One button prompt in a hint bar: key cap ("A", "B", "◀▶", "LB" …) + label. Key null = plain text.</summary>
    internal struct Hint
    {
        public string Key, Label;
        public Hint(string key, string label) { Key = key; Label = label; }
    }

    /// <summary>
    /// 4.0 S3R/F1 (DESIGN.md "Hint bar"): every screen's prompts are a list of <see cref="Hint"/> rendered by one builder –
    /// solid key-cap pills on a full-width bar with a hairline on top. Adding a prompt = adding one entry.
    /// Old footer strings ("Ⓐ Auswählen   Ⓑ Zurück") are parsed into the same list, so every caller gets the new look.
    /// </summary>
    internal static class Hints
    {
        private static readonly Regex Gap = new Regex(@"\s{2,}", RegexOptions.Compiled);
        private static readonly Dictionary<string, string> Glyphs = new Dictionary<string, string>
        {
            { "Ⓐ", "A" }, { "Ⓑ", "B" }, { "Ⓧ", "X" }, { "Ⓨ", "Y" }, { "◀ ▶", "◀▶" }, { "◀▶", "◀▶" }, { "▲ ▼", "▲▼" }, { "☰", "☰" }, { "LB", "LB" }, { "RB", "RB" }, { "LT", "LT" }, { "RT", "RT" }
        };

        public static List<Hint> Parse(string footer)
        {
            var list = new List<Hint>();
            if (string.IsNullOrWhiteSpace(footer)) return list;
            foreach (var raw in Gap.Split(footer.Trim()))
            {
                var part = raw.Trim(); if (part.Length == 0) continue;
                var g = Glyphs.Keys.OrderByDescending(k => k.Length).FirstOrDefault(k => part.StartsWith(k + " ") || part == k);
                if (g != null) list.Add(new Hint(Glyphs[g], part.Substring(g.Length).Trim()));
                else list.Add(new Hint(null, part));
            }
            return list;
        }

        private static readonly Brush PillBg = Tokens.Brush(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF));
        private static readonly Brush CapBg = Tokens.Brush(Tokens.Pill);
        private static readonly Brush CapFg = Tokens.Brush(Tokens.PillText);

        /// <summary>The bar. hairline = thin line on top (full-width bars); centred for dialog bands.</summary>
        public static FrameworkElement Bar(IEnumerable<Hint> hints, bool hairline = true, bool centred = false)
        {
            var row = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = centred ? HorizontalAlignment.Center : HorizontalAlignment.Left };
            foreach (var h in hints) row.Children.Add(Pill(h));
            return new Border
            {
                Child = row, BorderBrush = HubOverlay.HairBrush, BorderThickness = new Thickness(0, hairline ? 1 : 0, 0, 0),
                Padding = new Thickness(0, hairline ? 18 : 0, 0, 0)
            };
        }

        public static FrameworkElement Bar(string footer, bool hairline = true, bool centred = false) => Bar(Parse(footer), hairline, centred);

        private static FrameworkElement Pill(Hint h)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (!string.IsNullOrEmpty(h.Key))
            {
                var cap = new Border
                {
                    MinWidth = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = CapBg, Padding = new Thickness(h.Key.Length > 1 ? 7 : 0, 0, h.Key.Length > 1 ? 7 : 0, 0),
                    Margin = new Thickness(0, 0, 10, 0),
                    Child = new TextBlock { Text = h.Key, FontSize = h.Key.Length > 1 ? 13 : 16, FontWeight = FontWeights.Bold, Foreground = CapFg, FontFamily = HubOverlay.Display, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                };
                sp.Children.Add(cap);
            }
            sp.Children.Add(new TextBlock { Text = h.Label ?? "", FontSize = Tokens.TypeSmall, FontWeight = FontWeights.SemiBold, Foreground = HubOverlay.TextBrush, FontFamily = HubOverlay.Ui, VerticalAlignment = VerticalAlignment.Center });
            return new Border
            {
                Height = 44, CornerRadius = new CornerRadius(22), Background = PillBg, Margin = new Thickness(0, 0, 10, 6),
                Padding = new Thickness(string.IsNullOrEmpty(h.Key) ? 16 : 6, 0, 16, 0), Child = sp
            };
        }
    }
}
