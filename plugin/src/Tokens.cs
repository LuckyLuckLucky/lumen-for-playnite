using System;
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
        public static readonly Color Accent = Color.FromRgb(0x86, 0xA8, 0xFF);
        public static readonly Color AccentAlt = Color.FromRgb(0xB7, 0xA2, 0xFF);
        public static readonly Color Success = Color.FromRgb(0x4A, 0xDE, 0x80);
        public static readonly Color Warning = Color.FromRgb(0xFF, 0x7A, 0x7A);
        public static readonly Color Text = Color.FromRgb(0xF3, 0xF5, 0xFB);
        public static readonly Color TextDim = Color.FromArgb(0x9E, 0xF3, 0xF5, 0xFB);
        public static readonly Color Pill = Color.FromRgb(0xEB, 0xEB, 0xF0);
        public static readonly Color PillText = Color.FromRgb(0x10, 0x12, 0x1A);

        // ---------------- Glass layers (Constants.xaml: GlassSubtleBrush, HairlineBrush, GlassBrush, DrawerBrush) ----------------
        public static readonly Color GlassSubtle = Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF);
        public static readonly Color Glass = Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF);
        public static readonly Color Hairline = Color.FromArgb(0x29, 0xFF, 0xFF, 0xFF);
        public static readonly Color PanelTop = Color.FromArgb(0xF5, 0x16, 0x1B, 0x28);
        public static readonly Color PanelBottom = Color.FromArgb(0xF5, 0x0B, 0x0D, 0x14);
        public static readonly Color Scrim = Color.FromArgb(0x99, 0x00, 0x00, 0x00);
        /// <summary>Theme ScrimStrongBrush (item selection dialogs).</summary>
        public static readonly Color ScrimStrong = Color.FromArgb(0xAA, 0x00, 0x00, 0x00);
        public static readonly Color Selection = Color.FromArgb(0x30, 0x86, 0xA8, 0xFF);

        // ---------------- 4.0 S3R/F1 (DESIGN.md, approved concept v2) ----------------
        /// <summary>Focused row/button = solid light pill (Pill) with dark text; secondary text on the pill.</summary>
        public static readonly Color PillTextDim = Color.FromArgb(0xB3, 0x10, 0x12, 0x1A);
        /// <summary>Warning text on a light pill (armed "press Ⓐ again").</summary>
        public static readonly Color WarningOnPill = Color.FromRgb(0xB4, 0x23, 0x18);
        /// <summary>Idle secondary button / chip fill (no border).</summary>
        public static readonly Color ButtonIdle = Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF);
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
