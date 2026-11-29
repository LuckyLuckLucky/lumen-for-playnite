using System;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ConsoleHub
{
    /// <summary>
    /// 3.0 – visible "pressed" feedback for all buttons in Playnite and in the hub, also with controller operation
    /// (there is no IsPressed there – hence a short spring-in on the click event).
    /// </summary>
    internal static class PressFx
    {
        private static bool installed;

        public static void Install()
        {
            if (installed) return;
            installed = true;
            EventManager.RegisterClassHandler(typeof(ButtonBase), ButtonBase.ClickEvent, new RoutedEventHandler((s, e) => Pulse(s as FrameworkElement)), true);
        }

        /// <summary>Let an element spring in briefly (0.92 → 1 with slight overshoot).</summary>
        public static void Pulse(FrameworkElement el, double depth = 0.92)
        {
            if (el == null) return;
            try
            {
                ScaleTransform st;
                if (el.RenderTransform is ScaleTransform existing && !existing.IsFrozen) st = existing;
                else if (el.RenderTransform == null || el.RenderTransform == Transform.Identity || el.RenderTransform is MatrixTransform mt && mt.Matrix.IsIdentity)
                { st = new ScaleTransform(1, 1); el.RenderTransform = st; }
                else return; // do not overwrite a foreign transform
                el.RenderTransformOrigin = new Point(0.5, 0.5);
                var down = new DoubleAnimation(depth, Tokens.MotionPress);
                var up = new DoubleAnimation(depth, 1, Tokens.MotionStd) { BeginTime = Tokens.MotionPress, EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 } };
                var sb = new Storyboard();
                foreach (var prop in new[] { "ScaleX", "ScaleY" })
                {
                    var d = down.Clone(); var u = up.Clone();
                    Storyboard.SetTarget(d, el); Storyboard.SetTargetProperty(d, new PropertyPath("RenderTransform." + prop));
                    Storyboard.SetTarget(u, el); Storyboard.SetTargetProperty(u, new PropertyPath("RenderTransform." + prop));
                    sb.Children.Add(d); sb.Children.Add(u);
                }
                sb.Begin();
            }
            catch { }
        }
    }
}
