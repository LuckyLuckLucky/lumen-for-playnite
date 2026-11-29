using Playnite.SDK.Controls;
using Playnite.SDK.Models;
using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace ConsoleHub
{
    /// <summary>
    /// Theme-Element "ConsoleHub_Backdrop": Hintergrundbild des ausgewählten Spiels.
    /// Ersetzt Playnites Hintergrund (der bei jedem Schritt ein Vollbild weichzeichnet und überblendet):
    /// - wechselt erst, wenn die Auswahl zur Ruhe kommt (schnelles Blättern kostet nichts)
    /// - Bild wird klein dekodiert und weich hochskaliert -> natürliche Unschärfe ohne Weichzeichner-Effekt
    /// </summary>
    public class BackdropControl : PluginUserControl
    {
        private readonly Image a = new Image { Stretch = Stretch.UniformToFill, Opacity = 0 };
        private readonly Image b = new Image { Stretch = Stretch.UniformToFill, Opacity = 0 };
        private bool aOnTop;
        private string current;
        private int request;

        public BackdropControl()
        {
            IsHitTestVisible = false;
            Focusable = false;
            RenderOptions.SetBitmapScalingMode(a, BitmapScalingMode.HighQuality);
            RenderOptions.SetBitmapScalingMode(b, BitmapScalingMode.HighQuality);
            var g = new Grid { ClipToBounds = true };
            g.Children.Add(a); g.Children.Add(b);
            Content = g;
            Loaded += (s, e) => { ShelfControl.Settled += OnSettled; if (ShelfControl.LastSettled != null) OnSettled(ShelfControl.LastSettled); };
            Unloaded += (s, e) => ShelfControl.Settled -= OnSettled;
        }

        private void OnSettled(Game g)
        {
            var path = ShelfControl.ImagePath(g?.BackgroundImage) ?? ShelfControl.CoverPath(g);
            if (path == current) return;
            current = path;
            var id = ++request;
            if (path == null) { Show(null, id); return; }
            Task.Run(() =>
            {
                try
                {
                    var bmp = new BitmapImage();
                    using (var fs = File.OpenRead(path))
                    {
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.StreamSource = fs;
                        bmp.DecodePixelWidth = 420; // klein = weich, spart Speicher und Füllrate
                        bmp.EndInit();
                    }
                    bmp.Freeze();
                    return (ImageSource)bmp;
                }
                catch { return null; }
            }).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() => Show(t.Result, id))));
        }

        private void Show(ImageSource src, int id)
        {
            if (id != request) return; // inzwischen schon weitergeblättert
            var incoming = aOnTop ? b : a;
            var outgoing = aOnTop ? a : b;
            aOnTop = !aOnTop;
            Panel.SetZIndex(incoming, 1); Panel.SetZIndex(outgoing, 0);
            incoming.Source = src;
            var dur = new Duration(Tokens.MotionSlow);
            incoming.BeginAnimation(OpacityProperty, new DoubleAnimation(0, src == null ? 0 : 1, dur));
            var fadeOut = new DoubleAnimation(0, dur) { BeginTime = Tokens.MotionStd };
            fadeOut.Completed += (s, e) => { if (outgoing.Opacity < 0.01) outgoing.Source = null; };
            outgoing.BeginAnimation(OpacityProperty, fadeOut);
        }
    }
}
