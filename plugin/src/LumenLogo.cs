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
    /// 4.0 S5f – the Lumen mark: a ring of light (lens) around a solid core dot, drawn as vectors so it stays sharp at
    /// any size. Same idea as the dot in the main-menu brand ("● LUMEN"). <see cref="Build"/> returns the static mark;
    /// <see cref="AnimateIn"/> draws it in (ring stroke, core pop, glow pulse).
    /// </summary>
    internal static class LumenLogo
    {
        internal sealed class Parts
        {
            public Grid Root; public Path Ring; public Ellipse Core; public ScaleTransform CoreScale; public DropShadowEffect Glow;
            public double DashLength;
        }

        public static Parts Build(double size)
        {
            var p = new Parts();
            var thick = size * 0.075;
            var r = size / 2 - thick / 2;
            p.Root = new Grid { Width = size, Height = size };
            var ringBrush = new LinearGradientBrush(Colors.White, Color.FromRgb(0xC9, 0xD6, 0xFF), new Point(0, 0), new Point(1, 1));
            ringBrush.Freeze();
            // dash units are multiples of the stroke thickness: circumference / thickness (+ a little so the cap closes)
            p.DashLength = 2 * Math.PI * r / thick + 1;
            p.Ring = new Path
            {
                Data = new EllipseGeometry(new Point(size / 2, size / 2), r, r),
                Stroke = ringBrush, StrokeThickness = thick,
                StrokeDashArray = new DoubleCollection { p.DashLength, p.DashLength },
                StrokeDashCap = PenLineCap.Round, StrokeDashOffset = 0,
                RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(-90)
            };
            p.Root.Children.Add(p.Ring);
            var core = size * 0.30;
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
