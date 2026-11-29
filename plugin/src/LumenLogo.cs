using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace ConsoleHub
{
    /// <summary>
    /// 4.0 S5f / N10 "Orbit" – the Lumen mark: a ring of light opened at the top like a power button, an accent spark in
    /// the gap and a solid core dot, drawn as vectors so it stays sharp at any size. <see cref="Build"/> returns the static
    /// mark; <see cref="AnimateIn"/> draws it in (ring stroke, core pop, spark pop, glow pulse). Options: docs/logo/options.png.
    /// </summary>
    internal static class LumenLogo
    {
        internal sealed class Parts
        {
            public Grid Root; public Path Ring; public Ellipse Core; public ScaleTransform CoreScale; public DropShadowEffect Glow;
            public Ellipse Spark; public ScaleTransform SparkScale; public RotateTransform SparkSpin;   // N9: spin = orbit around the ring
            public double DashLength;
        }

        public static Parts Build(double size)
        {
            var p = new Parts();
            var thick = size * 0.085;
            var r = size / 2 - thick / 2;
            p.Root = new Grid { Width = size, Height = size };
            var ringBrush = new LinearGradientBrush(Colors.White, Color.FromRgb(0xC9, 0xD6, 0xFF), new Point(0, 0), new Point(1, 1));
            ringBrush.Freeze();
            // open ring: gap of 46° centred at the top; drawn clockwise from the right end of the gap
            const double gap = 46;
            Func<double, Point> at = deg => new Point(size / 2 + r * Math.Cos(deg * Math.PI / 180), size / 2 + r * Math.Sin(deg * Math.PI / 180));
            var fig = new PathFigure { StartPoint = at(-90 + gap / 2), IsClosed = false };
            fig.Segments.Add(new ArcSegment(at(270 - gap / 2), new Size(r, r), 0, true, SweepDirection.Clockwise, true));
            var geo = new PathGeometry(); geo.Figures.Add(fig); geo.Freeze();
            // dash units are multiples of the stroke thickness: arc length / thickness (+ a little so the cap closes)
            p.DashLength = 2 * Math.PI * r * (360 - gap) / 360 / thick + 1;
            p.Ring = new Path
            {
                Data = geo, Stroke = ringBrush, StrokeThickness = thick,
                StrokeDashArray = new DoubleCollection { p.DashLength, p.DashLength },
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeDashCap = PenLineCap.Round, StrokeDashOffset = 0
            };
            p.Root.Children.Add(p.Ring);
            var core = size * 0.30;
            var spark = size * 0.11;
            p.SparkScale = new ScaleTransform(1, 1);
            p.Spark = new Ellipse { Width = spark, Height = spark, Fill = new SolidColorBrush(Tokens.Accent), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
                                    Margin = new Thickness(0, size / 2 - r - spark / 2, 0, 0), RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = p.SparkScale };
            p.SparkSpin = new RotateTransform(0);
            var sparkHost = new Grid { Width = size, Height = size, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = p.SparkSpin };
            sparkHost.Children.Add(p.Spark);
            p.Root.Children.Add(sparkHost);
            p.CoreScale = new ScaleTransform(1, 1);
            p.Core = new Ellipse { Width = core, Height = core, Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                                   RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = p.CoreScale };
            p.Root.Children.Add(p.Core);
            p.Glow = new DropShadowEffect { BlurRadius = size * 0.45, ShadowDepth = 0, Color = Colors.White, Opacity = 0.25 };
            p.Root.Effect = p.Glow;
            return p;
        }

        /// <summary>Ring draws in, core pops, glow pulses. All animations start from explicit numbers (never NaN).</summary>
        public static void AnimateIn(Parts p, TimeSpan begin)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
            p.Ring.StrokeDashOffset = p.DashLength;
            p.Ring.BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(p.DashLength, 0, TimeSpan.FromSeconds(0.85)) { BeginTime = begin, EasingFunction = ease });
            var pop = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.45 };
            p.CoreScale.ScaleX = p.CoreScale.ScaleY = 0;
            var coreAt = begin + TimeSpan.FromSeconds(0.5);
            p.CoreScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.45)) { BeginTime = coreAt, EasingFunction = pop });
            p.CoreScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.45)) { BeginTime = coreAt, EasingFunction = pop });
            p.SparkScale.ScaleX = p.SparkScale.ScaleY = 0;
            var sparkAt = begin + TimeSpan.FromSeconds(0.8);
            p.SparkScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.35)) { BeginTime = sparkAt, EasingFunction = pop });
            p.SparkScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.35)) { BeginTime = sparkAt, EasingFunction = pop });
            var glow = new DoubleAnimationUsingKeyFrames { BeginTime = begin + TimeSpan.FromSeconds(0.75) };
            glow.KeyFrames.Add(new LinearDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            glow.KeyFrames.Add(new EasingDoubleKeyFrame(0.7, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.35)), new SineEase()));
            glow.KeyFrames.Add(new EasingDoubleKeyFrame(0.3, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.1)), new SineEase()));
            p.Glow.Opacity = 0;
            p.Glow.BeginAnimation(DropShadowEffect.OpacityProperty, glow);
        }

        /// <summary>"LUMEN" as single letters (WPF text has no letter-spacing), each fades up after the previous one.</summary>
        public static StackPanel Wordmark(double fontSize, TimeSpan begin, bool animate)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var word = "LUMEN";
            for (int i = 0; i < word.Length; i++)
            {
                var t = new TextBlock { Text = word[i].ToString(), FontSize = fontSize, FontWeight = FontWeights.Bold, Foreground = Brushes.White,
                                        FontFamily = HubOverlay.Display, Margin = new Thickness(i == 0 ? 0 : fontSize * 0.32, 0, 0, 0) };
                if (animate)
                {
                    var tt = new TranslateTransform(0, fontSize * 0.35); t.RenderTransform = tt; t.Opacity = 0;
                    var at = begin + TimeSpan.FromMilliseconds(70 * i);
                    var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                    t.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.5)) { BeginTime = at });
                    tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(fontSize * 0.35, 0, TimeSpan.FromSeconds(0.6)) { BeginTime = at, EasingFunction = ease });
                }
                sp.Children.Add(t);
            }
            return sp;
        }
    }
}
