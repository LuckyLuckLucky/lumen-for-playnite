using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ConsoleHub
{
    /// <summary>
    /// 4.0 (S2): design tokens for code-built UI - the C# mirror of theme\Lumen\Constants.xaml ("LUMEN – Design-System").
    /// One place for colour, glass, radius, spacing, type scale and motion. Keep values identical to Constants.xaml;
    /// when the two differ, the theme wins (see notes\FINDINGS.md S2 table).
    /// </summary>
    internal static class Tokens
    {
        // ---------------- Colour (Constants.xaml: BaseColor, SurfaceColor, AccentColor, ...) ----------------
        public static readonly Color Base = Color.FromRgb(0x07, 0x07, 0x0C);
        public static readonly Color Surface = Color.FromRgb(0x12, 0x13, 0x1C);
        public static readonly Color SurfaceRaised = Color.FromRgb(0x1B, 0x1D, 0x29);
        // 1.4-5: accent presets (Settings → Interface → Accent colour); all light enough for >= 7:1 on Base
        private static readonly Color[][] AccentPresets =
        {
            new[] { Color.FromRgb(0x86, 0xA8, 0xFF), Color.FromRgb(0xB7, 0xA2, 0xFF) },   // 0 blue (default)
            new[] { Color.FromRgb(0xB7, 0xA2, 0xFF), Color.FromRgb(0xE0, 0xA2, 0xFF) },   // 1 violet
            new[] { Color.FromRgb(0x5E, 0xEA, 0xD4), Color.FromRgb(0x86, 0xA8, 0xFF) },   // 2 teal
            new[] { Color.FromRgb(0x86, 0xEF, 0xAC), Color.FromRgb(0x5E, 0xEA, 0xD4) },   // 3 green
            new[] { Color.FromRgb(0xFC, 0xD3, 0x4D), Color.FromRgb(0xFD, 0xBA, 0x74) },   // 4 amber
            new[] { Color.FromRgb(0xFD, 0xA4, 0xAF), Color.FromRgb(0xF0, 0xAB, 0xFC) },   // 5 rose
        };
        public const int AccentPresetCount = 6;
        private static Color[] AccentPair { get { var i = HubSettings.Current?.AccentPreset ?? 0; return AccentPresets[i < 0 || i >= AccentPresets.Length ? 0 : i]; } }
        public static Color Accent => AccentPair[0];
        public static Color AccentAlt => AccentPair[1];

        /// <summary>1.4-5: theme accent (AccentColor/AccentAltColor, accent bar) follows the preset; default leaves the theme values.</summary>
        public static void ApplyThemeAccent()
        {
            try
            {
                var app = Application.Current; if (app == null) return;
                if ((HubSettings.Current?.AccentPreset ?? 0) == 0 && !accentApplied) return;
                accentApplied = true;
                app.Resources["AccentColor"] = Accent; app.Resources["AccentAltColor"] = AccentAlt;
                var bar = new LinearGradientBrush(Accent, AccentAlt, new Point(0, 0.5), new Point(1, 0.5)); bar.Freeze();
                app.Resources["LumenAccentBarBrush"] = bar;
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Accent colour"); }
        }
        private static bool accentApplied;
        public static readonly Color Success = Color.FromRgb(0x4A, 0xDE, 0x80);
        public static readonly Color Warning = Color.FromRgb(0xFF, 0x7A, 0x7A);
        public static readonly Color Text = Color.FromRgb(0xF3, 0xF5, 0xFB);
        public static Color TextDim => HighContrast ? Color.FromRgb(0xD2, 0xD6, 0xE2) : Color.FromArgb(0x9E, 0xF3, 0xF5, 0xFB);   // 1.3-3: high contrast = solid light grey
        public static readonly Color Pill = Color.FromRgb(0xEB, 0xEB, 0xF0);
        public static readonly Color PillText = Color.FromRgb(0x10, 0x12, 0x1A);

        // ---------------- Glass layers (Constants.xaml: GlassSubtleBrush, HairlineBrush, GlassBrush, DrawerBrush) ----------------
        // 1.3-3: high contrast = stronger glass and lines, opaque panels, darker scrim
        public static Color GlassSubtle => White(HighContrast ? (byte)0x2E : (byte)0x14);
        public static Color Glass => White(HighContrast ? (byte)0x55 : (byte)0x33);
        public static Color Hairline => White(HighContrast ? (byte)0x8C : (byte)0x29);
        public static Color PanelTop => Color.FromArgb(HighContrast ? (byte)0xFF : (byte)0xF5, 0x16, 0x1B, 0x28);
        public static Color PanelBottom => Color.FromArgb(HighContrast ? (byte)0xFF : (byte)0xF5, 0x0B, 0x0D, 0x14);
        public static Color Scrim => Black(HighContrast ? (byte)0xD9 : (byte)0x99);
        /// <summary>Theme ScrimStrongBrush (item selection dialogs).</summary>
        public static readonly Color ScrimStrong = Color.FromArgb(0xAA, 0x00, 0x00, 0x00);
        public static readonly Color Selection = Color.FromArgb(0x30, 0x86, 0xA8, 0xFF);

        // ---------------- 4.0 S3R/F1 (DESIGN.md, approved concept v2) ----------------
        /// <summary>Focused row/button = solid light pill (Pill) with dark text; secondary text on the pill.</summary>
        public static Color PillTextDim => HighContrast ? Color.FromRgb(0x2E, 0x31, 0x3C) : Color.FromArgb(0xB3, 0x10, 0x12, 0x1A);
        /// <summary>Warning text on a light pill (armed "press Ⓐ again").</summary>
        public static readonly Color WarningOnPill = Color.FromRgb(0xB4, 0x23, 0x18);
        /// <summary>Idle secondary button / chip fill (no border).</summary>
        public static Color ButtonIdle => White(HighContrast ? (byte)0x3D : (byte)0x1A);
        /// <summary>Sheets fade out of the scene: Base at these alphas along the gradient (edge → content).</summary>
        public const byte SheetMid = 0xDC, SheetSolid = 0xF5;
        /// <summary>Rows (one or two lines): 24 px corners – round enough to read as a pill, never an oval.</summary>
        public const double RadiusRow = 24;

        // ---------------- Radius (Constants.xaml: Radius.S/M/L/XL/Pill) ----------------
        // RadiusPill: do NOT use on WPF Borders - radii larger than half the height turn wide elements into ovals (S3.6 fix: owner feedback).
        public const double RadiusXS = 4, RadiusS = 8, RadiusM = 14, RadiusL = 20, RadiusXL = 28, RadiusPill = 999;

        // ---------------- Spacing (4-pt grid; Constants.xaml: Space.XS … Space.XXL) ----------------
        public const double SpaceXS = 4, SpaceS = 8, SpaceM = 12, SpaceL = 16, SpaceXL = 24, SpaceXXL = 32;

        // ---------------- Type scale (Constants.xaml: Type.Caption … Type.Hero) ----------------
        public const double TypeCaption = 15, TypeSmall = 18, TypeBody = 22, TypeTitle = 28, TypeDisplay = 40, TypeHero = 64;

        // ---------------- Motion (Constants.xaml: Motion.Fast/Std/Slow) ----------------
        /// <summary>Press feedback (button down/up).</summary>
        public static TimeSpan MotionPress => Ms(70);
        public static TimeSpan MotionFast => Ms(150);
        public static TimeSpan MotionStd => Ms(250);
        public static TimeSpan MotionMedium => Ms(350);
        public static TimeSpan MotionSlow => Ms(450);
        /// <summary>Camera/stage moves only.</summary>
        public static TimeSpan MotionLong => Ms(800);
        /// <summary>N3: Settings → Interface → Reduced motion scales every token duration (and code that asks MotionScale) to 35 %.</summary>
        public static double MotionScale => HubSettings.Current.ReducedMotion ? 0.35 : 1.0;
        public static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms * MotionScale);

        // ---------------- Text size (1.3-1) ----------------
        /// <summary>Settings → Interface → Text size: S 0.9 · M 1.0 · L 1.15 · XL 1.3.</summary>
        public static double TextScale { get { switch (HubSettings.Current?.TextSize ?? 1) { case 0: return 0.9; case 2: return 1.15; case 3: return 1.3; default: return 1.0; } } }
        /// <summary>Font size for Lumen-built text: body text (≤ 34) scales fully, large titles half as much (they already read from the couch).</summary>
        public static double Font(double size) { var k = TextScale; return size <= 34 ? size * k : size * (1 + (k - 1) / 2); }

        private static readonly string[] ThemeFontKeys = { "FontSizeSmall", "FontSize", "FontSizeLarge", "LumenFontDesc", "LumenFontLabel", "LumenFontChip" };
        private static Dictionary<string, double> themeFontBase;
        /// <summary>1.3-1: scale the theme's dynamic font sizes (shelf labels, details text) from their original values.</summary>
        // ---------------- High contrast + large focus ring (1.3-3) ----------------
        public static bool HighContrast => HubSettings.Current?.HighContrast == true;
        /// <summary>Focus ring thickness factor (Settings → Large focus ring).</summary>
        public static double RingScale => HubSettings.Current?.LargeFocusRing == true ? 2.0 : 1.0;

        private static Dictionary<string, object> themeContrastBase;
        private static readonly string[] ThemeContrastKeys = { "TextColorDark", "InkDimBrush", "HairlineBrush", "GlassSubtleBrush", "GlassBrush", "ButtonIdleBrush", "OverlayColor", "GlassDarkBrush", "LumenRingThin", "LumenRing", "LumenRingFrame", "LumenRingStroke", "LumenRingMargin", "LumenRingMarginThin" };
        /// <summary>1.3-3: switch the theme's dim text, lines, glass and focus rings between normal and high contrast / large ring.</summary>
        public static void ApplyThemeContrast()
        {
            try
            {
                var app = Application.Current; if (app == null) return;
                if (themeContrastBase == null)
                {
                    themeContrastBase = new Dictionary<string, object>();
                    foreach (var k in ThemeContrastKeys) { var v = app.TryFindResource(k); if (v != null) themeContrastBase[k] = v; }
                    if (!HighContrast && RingScale == 1) return;   // nothing to change from the theme values
                }
                var hc = HighContrast; var ring = RingScale;
                foreach (var kv in themeContrastBase)
                {
                    object v = kv.Value;
                    if (v is Thickness t) v = new Thickness(t.Left * ring, t.Top * ring, t.Right * ring, t.Bottom * ring);
                    else if (v is double d) v = d * ring;
                    else if (hc)
                    {
                        switch (kv.Key)
                        {
                            case "TextColorDark": v = Color.FromRgb(0xD2, 0xD6, 0xE2); break;
                            case "InkDimBrush": v = Brush(Color.FromRgb(0xD2, 0xD6, 0xE2)); break;
                            case "HairlineBrush": v = Brush(Hairline); break;
                            case "GlassSubtleBrush": v = Brush(GlassSubtle); break;
                            case "GlassBrush": v = Brush(Glass); break;
                            case "ButtonIdleBrush": v = Brush(ButtonIdle); break;
                            case "OverlayColor": v = Color.FromArgb(0xB3, 0x05, 0x06, 0x09); break;
                            case "GlassDarkBrush": v = Brush(Color.FromArgb(0xE6, 0x08, 0x0A, 0x14)); break;
                        }
                    }
                    app.Resources[kv.Key] = v;
                }
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "High contrast"); }
        }

        public static void ApplyThemeText()
        {
            try
            {
                var app = Application.Current; if (app == null) return;
                if (themeFontBase == null)
                {
                    themeFontBase = new Dictionary<string, double>();
                    foreach (var k in ThemeFontKeys) if (app.TryFindResource(k) is double d) themeFontBase[k] = d;
                }
                foreach (var kv in themeFontBase) app.Resources[kv.Key] = Math.Round(kv.Value * TextScale, 1);
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Text size"); }
        }

        /// <summary>N3: clock text for the top bars and the quick menu (Settings → Interface → Clock).</summary>
        public static string Clock(DateTime t) => HubSettings.Current.Clock12h ? t.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture) : t.ToString("HH:mm");
        /// <summary>Standard easing: decelerate (things arrive softly).</summary>
        public static IEasingFunction EaseOut => new CubicEase { EasingMode = EasingMode.EaseOut };
        public static IEasingFunction EaseInOut => new CubicEase { EasingMode = EasingMode.EaseInOut };

        // ---------------- Secondary colours (code-built UI only) ----------------
        /// <summary>Cool blue glow behind the selected shelf item / shelf focus ring.</summary>
        public static readonly Color Glow = Color.FromRgb(120, 140, 255);
        /// <summary>Update / attention pill (amber).</summary>
        public static readonly Color Attention = Color.FromRgb(0xFF, 0xB0, 0x20);
        /// <summary>Dark translucent pill background on the 3D stages (hints, back button).</summary>
        public static readonly Color StagePill = Color.FromArgb(0x59, 0x0E, 0x11, 0x18);
        /// <summary>Stage / shelf floor colour (mirror fade, stage backdrop).</summary>
        public static readonly Color Floor = Color.FromRgb(8, 8, 13);
        public static readonly Color StageBackdrop = Color.FromArgb(0xF4, 5, 6, 10);

        // ---------------- Helpers ----------------
        /// <summary>White / black overlays with an alpha (glass highlights, shadows, scrims).</summary>
        public static Color White(byte a) => Color.FromArgb(a, 0xFF, 0xFF, 0xFF);
        public static Color Black(byte a) => Color.FromArgb(a, 0, 0, 0);
        /// <summary>Same colour with another alpha (derived colours are not literals).</summary>
        public static Color Alpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);
        public static SolidColorBrush Brush(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        public static LinearGradientBrush Gradient(Color a, Color b, double angle) { var g = new LinearGradientBrush(a, b, angle); g.Freeze(); return g; }
        public static CornerRadius Radius(double r) => new CornerRadius(r);
        public static Duration Dur(TimeSpan t) => new Duration(t);
    }
}
