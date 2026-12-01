using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ConsoleHub
{
    /// <summary>An object on the stage (world or console).</summary>
    internal class StageItem
    {
        public string Key, Title, Sub, Hint;
        public PlatformInfo Info;           // case/module shape
        public Game Game;                   // whose cover is on the case
        public string Background;           // background image of the stage
        public Color Accent = Tokens.Accent;
        public string Music;                // music channel while the object is selected
        public string Hardware;             // 3.1: "pc", "server", "apps", "console:<key>" - otherwise case with cover
        public string Recent;               // 4.0 S3R/F4: last played game -> "Zuletzt <name>" pill under the title (null = Hint text instead)
    }

    /// <summary>
    /// 3.0 - reusable 3D stage (main menu, console select, more later): the same cases/modules as on the shelf,
    /// mirror floor, spring motion, rotating object in the centre, camera move on opening.
    /// </summary>
    internal class Stage3D
    {
        private const double Step = 2.55, Baseline = -0.95, CamZ = 8.6, CamY = -0.35, Fov = 38;
        private readonly List<StageItem> items;
        private readonly List<IStageObj> boxes = new List<IStageObj>();
        // 4.0 R7: camera sees about ±3 units at the stage line; an object 2 steps away sits at x≈4.5 -> off-screen
        private const double LiveRange = 2.5;
        private readonly List<bool> attached = new List<bool>();
        private readonly Action<StageItem> pick; private readonly Action back; private readonly Func<PadButton, bool> extra;
        // 4.0 (owner 2026-11-25): the "Continue <game>" chip is selectable - ▼ focuses it, Ⓐ there starts that game (resume); ▲ / ◀ ▶ back to the worlds
        private readonly Action<StageItem> resume; private bool onRecent;
        private Border playCircle; private TextBlock continueText; private DateTime resumedAt = DateTime.MinValue;
        private readonly Grid root = new Grid { ClipToBounds = true, Background = new SolidColorBrush(Color.FromRgb(7, 8, 12)) };
        private readonly Image bgA = new Image { Stretch = Stretch.UniformToFill, Opacity = 0 }, bgB = new Image { Stretch = Stretch.UniformToFill, Opacity = 0 };
        private readonly Viewport3D view = new Viewport3D(), mirror = new Viewport3D { IsHitTestVisible = false };
        private readonly ModelVisual3D host = new ModelVisual3D(), mirrorHost = new ModelVisual3D { Transform = new ScaleTransform3D(1, -1, 1, 0, Baseline, 0) };
        private readonly TextBlock title, sub, hint, heading, recentName;
        private readonly Border recentPill;
        /// <summary>4.0 S3R/F4: few items (main menu) = labelled switcher (label + underline); many (console select) = dots.</summary>
        private readonly List<Tuple<TextBlock, Border>> tabs = new List<Tuple<TextBlock, Border>>();
        private const int MaxTabs = 6;
        /// <summary>Stage moved up by this share of the screen height (title block room).</summary>
        private const double StageLift = 0.085;
        private readonly StackPanel dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 0) };
        private readonly PerspectiveCamera cam = new PerspectiveCamera(new Point3D(0, CamY, CamZ), new Vector3D(0, -0.02, -1), new Vector3D(0, 1, 0), Fov);
        private int sel; private double pos, vel; private bool rendering, leaving;
        private readonly DirectionalLight rim = new DirectionalLight(Colors.Black, new Vector3D(-0.85, -0.25, -0.45));
        private TimeSpan lastFrame; private DateTime selectedAt = DateTime.Now;

        public Stage3D(string headingText, List<StageItem> items, int selected, Action<StageItem> pick, Action back, Func<PadButton, bool> extra = null, string footer = null, Action<StageItem> resume = null)
        {
            this.items = items; this.pick = pick; this.back = back; this.extra = extra; this.resume = resume;
            sel = Math.Max(0, Math.Min(items.Count - 1, selected)); pos = sel;

            // background: image of the selected object, blurred and darkened (cross-fade on change)
            // 3.2 (Perf): no BlurEffect any more (it recomputed every image on the CPU/GPU) - a tiny image, softly upscaled, looks equally blurred
            foreach (var bg in new[] { bgA, bgB }) { RenderOptions.SetBitmapScalingMode(bg, BitmapScalingMode.Linear); bg.Margin = new Thickness(-60); root.Children.Add(bg); }
            root.Children.Add(new Rectangle { Fill = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Tokens.Alpha(Tokens.StageBackdrop, 0x90), 0), new GradientStop(Tokens.Alpha(Tokens.StageBackdrop, 0xC8), 0.6), new GradientStop(Tokens.StageBackdrop, 1) }, 90) });
            root.Children.Add(new Rectangle { Fill = new RadialGradientBrush(Tokens.Black(0), Tokens.Black(0xB0)) { RadiusX = 0.75, RadiusY = 0.85 } });

            // 3D: light as on the shelf, reflection dimmed
            var lights = new Model3DGroup();
            lights.Children.Add(new AmbientLight(Color.FromRgb(0xA6, 0xA6, 0xA6)));
            lights.Children.Add(new DirectionalLight(Color.FromRgb(0x6A, 0x6A, 0x6A), new Vector3D(0.35, -0.45, -1)));
            // 4.0 (S3.5, DESIGN.md "3D"): accent-tinted rim light from the side/back - follows the selection (Selected)
            lights.Children.Add(rim);
            view.Camera = cam;
            view.Children.Add(new ModelVisual3D { Content = lights }); view.Children.Add(host);
            var ml = new Model3DGroup();
            ml.Children.Add(new AmbientLight(Color.FromRgb(0x50, 0x50, 0x56)));
            ml.Children.Add(new DirectionalLight(Color.FromRgb(0x30, 0x30, 0x34), new Vector3D(0.35, 0.45, -1)));
            mirror.Camera = new PerspectiveCamera(cam.Position, cam.LookDirection, cam.UpDirection, Fov);
            cam.LookDirection = new Vector3D(0, 0, -1); ((PerspectiveCamera)mirror.Camera).LookDirection = cam.LookDirection;
            mirror.Children.Add(new ModelVisual3D { Content = ml }); mirror.Children.Add(mirrorHost);
            var mirrorWrap = new Grid(); mirrorWrap.Children.Add(mirror);
            // reflection starts exactly at the bottom edge of the front object and fades out over ~170 px
            double sw = SystemParameters.PrimaryScreenWidth, sh = SystemParameters.PrimaryScreenHeight;
            var floorFront = Project(new Point3D(0, Baseline, 0.9), sw, sh).Y;
            var floorBack = Project(new Point3D(0, Baseline, -0.6), sw, sh).Y;
            mirrorWrap.OpacityMask = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Tokens.Black(0x90), 0), new GradientStop(Tokens.Black(0x60), 0.35), new GradientStop(Tokens.Black(0), 1) },
                                                              new Point(0, floorBack), new Point(0, floorFront + 170)) { MappingMode = BrushMappingMode.Absolute };
            root.Children.Add(mirrorWrap);
            var floorLine = new Rectangle { Height = 1, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, floorFront, 0, 0), Fill = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Tokens.White(0), 0), new GradientStop(Tokens.White(36), 0.5), new GradientStop(Tokens.White(0), 1) }, 0) };
            root.Children.Add(floorLine);
            root.Children.Add(view);
            // 4.0 board parity (MainMenu-new): the scene fades to the base colour at the top and bottom
            root.Children.Add(new Rectangle { Height = 240, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
                Fill = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Tokens.Base, 0), new GradientStop(Tokens.Base, 0.3), new GradientStop(Tokens.Alpha(Tokens.Base, 0), 1) }, 90) });
            root.Children.Add(new Rectangle { Height = 450, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false,
                Fill = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Tokens.Alpha(Tokens.Base, 0), 0), new GradientStop(Tokens.Base, 0.55), new GradientStop(Tokens.Base, 1) }, 90) });
            // 4.0 S3R/F4 (concept v2): the stage sits higher so the title block below never covers the object -
            // the 3D view, its reflection and the floor line move together (reflection mask stays aligned)
            var lift = new TranslateTransform(0, -sh * StageLift);
            foreach (var el in new UIElement[] { mirrorWrap, floorLine, view }) el.RenderTransform = lift;

            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                Func<IStageObj> make = () =>
                {
                    if (it.Hardware != null) return ConsoleHub.Hardware.Create(it.Hardware, it.Info);
                    var box = new ShelfControl.Box(); Dress(box, it); box.SetFrame(0); return new BoxObj(box);
                };
                // 4.0 (S3.4/P01): only the selection and its neighbours now; the rest after the first frames (see RealizeNext)
                IStageObj b = Math.Abs(i - sel) <= 2 ? make() : new LazyObj(make);
                boxes.Add(b);
                var live = Math.Abs(i - sel) <= LiveRange; attached.Add(live);   // 4.0 R7: far objects stay detached (see Layout)
                if (live) { host.Children.Add(b.Visual); mirrorHost.Children.Add(b.Mirror); }
            }
            // 4.0 (S3.5): a translucent contact-shadow quad was tried here - WPF 3D drew white speckles at the grazing floor angle -> removed
            if (boxes.Any(x => x is LazyObj l && l.Inner == null))
                root.Dispatcher.BeginInvoke(new Action(RealizeNext), DispatcherPriority.Background);

            // Texts - 4.0 S3R/F4 (concept v2 "Main menu"): top bar = wordmark + status pill, title block, switcher, hint bar
            heading = HubOverlay.T(headingText, 24, HubOverlay.TextBrush, HubOverlay.Display, FontWeights.Bold);
            var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(72, 52, 0, 0), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };
            brand.Children.Add(new Ellipse { Width = 14, Height = 14, Fill = HubOverlay.TextBrush, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center });
            heading.VerticalAlignment = VerticalAlignment.Center; brand.Children.Add(heading);
            // 4.0 board parity: the main-menu wordmark is letter-spaced (board: 17 px, 5 px tracking)
            if (headingText == "LUMEN")
            {
                heading.Visibility = Visibility.Collapsed;
                var wm = LumenLogo.Wordmark(25, TimeSpan.Zero, false); wm.VerticalAlignment = VerticalAlignment.Center;
                foreach (TextBlock ch in wm.Children) { ch.FontWeight = FontWeights.ExtraBold; ch.Foreground = HubOverlay.TextBrush; ch.Margin = new Thickness(ch.Margin.Left > 0 ? 7.5 : 0, 0, 0, 0); }
                brand.Children.Add(wm);
            }
            root.Children.Add(brand);
            var clock = HubOverlay.T(Tokens.Clock(DateTime.Now), 22, HubOverlay.TextBrush, HubOverlay.Display, FontWeights.Bold);
            clock.VerticalAlignment = VerticalAlignment.Center;
            // 4.0 S5e: status pill = controller (+ battery level when the pad reports one) · clock, like the concept board
            var padIcon = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 20, Foreground = HubOverlay.TextBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            var padText = new TextBlock { FontSize = 17, Foreground = HubOverlay.DimBrush, FontFamily = HubOverlay.Ui, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
            var statusRow = new StackPanel { Orientation = Orientation.Horizontal };
            // board: pad · level · bell · clock in its own inner chip
            var bell = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 20, Foreground = HubOverlay.TextBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
            var clockChip = new Border { Height = 45, CornerRadius = new CornerRadius(22.5), Padding = new Thickness(18, 0, 18, 0), Margin = new Thickness(9, 0, 0, 0), Background = new SolidColorBrush(Tokens.White(0x1A)), Child = clock };
            statusRow.Children.Add(padIcon); statusRow.Children.Add(padText); statusRow.Children.Add(bell); statusRow.Children.Add(clockChip);
            Action refreshStatus = () =>
            {
                clock.Text = Tokens.Clock(DateTime.Now);
                int? b = null; var wired = false;
                try { b = Gamepad.Battery(out wired); } catch { }
                padIcon.Visibility = b == null ? Visibility.Collapsed : Visibility.Visible;
                var low = b != null && !wired && b >= 0 && b <= 1;
                padIcon.Foreground = low ? HubOverlay.WarnBrush : HubOverlay.TextBrush;
                padText.Text = b == null || b < 0 ? "" : new[] { L.T("empty"), L.T("low"), L.T("medium"), L.T("full") }[Math.Min(3, b.Value)];
                padText.Visibility = string.IsNullOrEmpty(padText.Text) ? Visibility.Collapsed : Visibility.Visible;
                if (padText.Visibility != Visibility.Visible) padIcon.Margin = new Thickness(0, 0, 16, 0); else padIcon.Margin = new Thickness(0, 0, 8, 0);
            };
            var status = new Border { Height = 66, CornerRadius = new CornerRadius(33), Padding = new Thickness(21, 0, 10, 0), Background = new SolidColorBrush(Tokens.White(0x0F)), Child = statusRow,
                                      BorderBrush = new SolidColorBrush(Tokens.White(0x1F)), BorderThickness = new Thickness(1.5),
                                      Margin = new Thickness(0, 40, 72, 0), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right };
            root.Children.Add(status);
            // 4.0 R7: a running DispatcherTimer is rooted by the dispatcher and kept replaced stages (30 models) alive -> runs only while shown
            var tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) }; tick.Tick += (s, e) => refreshStatus();
            root.Loaded += (s, e) => { refreshStatus(); tick.Start(); };
            root.Unloaded += (s, e) => tick.Stop();
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 104) };
            title = HubOverlay.T("", 72, HubOverlay.TextBrush, HubOverlay.Display, FontWeights.Bold); title.HorizontalAlignment = HorizontalAlignment.Center;
            title.Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 0, Opacity = 0.7 };            sub = HubOverlay.T("", 22, new SolidColorBrush(Tokens.White(0xD8))); sub.HorizontalAlignment = HorizontalAlignment.Center; sub.Margin = new Thickness(0, 6, 0, 0);
            hint = HubOverlay.T("", 18, HubOverlay.DimBrush); hint.HorizontalAlignment = HorizontalAlignment.Center; hint.Margin = new Thickness(0, 10, 0, 0);
            // 4.0 board parity: "Continue <game>" chip with a play circle (board MainMenu-new)
            var rp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var play = new Border { Width = 39, Height = 39, CornerRadius = new CornerRadius(19.5), Background = HubOverlay.PillBrush, Margin = new Thickness(0, 0, 15, 0),
                                    Child = new System.Windows.Shapes.Path { Data = Geometry.Parse("M7,4 L20,12 L7,20 Z"), Fill = new SolidColorBrush(Tokens.Base), Width = 14, Height = 14, Stretch = Stretch.Uniform, Margin = new Thickness(3, 0, 0, 0) } };
            rp.Children.Add(play); playCircle = play;
            continueText = new TextBlock { Text = L.T("Continue"), FontSize = 21, Foreground = new SolidColorBrush(Tokens.White(0xBF)), FontFamily = HubOverlay.Ui, Margin = new Thickness(0, 0, 15, 0), VerticalAlignment = VerticalAlignment.Center };
            rp.Children.Add(continueText);
            recentName = new TextBlock { FontSize = 21, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Foreground = HubOverlay.TextBrush, FontFamily = HubOverlay.Ui, MaxWidth = 700, TextTrimming = TextTrimming.CharacterEllipsis };
            rp.Children.Add(recentName);
            recentPill = new Border { Height = 54, CornerRadius = new CornerRadius(27), Padding = new Thickness(7, 0, 21, 0), Background = new SolidColorBrush(Tokens.White(0x14)), Child = rp,
                                      BorderBrush = new SolidColorBrush(Tokens.White(0x1F)), BorderThickness = new Thickness(1.5),
                                      HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0), Visibility = Visibility.Collapsed };
            if (resume != null)
            {
                recentPill.Cursor = System.Windows.Input.Cursors.Hand;
                recentPill.MouseLeftButtonUp += (s, e) => { e.Handled = true; if (leaving) return; SetRecentFocus(true); Resume(); };
            }
            text.Children.Add(title); text.Children.Add(sub); text.Children.Add(hint); text.Children.Add(recentPill); text.Children.Add(dots);
            root.Children.Add(text);
            var foot = Hints.Bar(footer ?? L.T("Ⓐ Open   ◀ ▶ Choose") + (back != null ? L.T("   Ⓑ Back") : ""), false, true);
            foot.VerticalAlignment = VerticalAlignment.Bottom; foot.HorizontalAlignment = HorizontalAlignment.Center; foot.Margin = new Thickness(0, 0, 0, 30);
            root.Children.Add(foot);
            if (items.Count <= MaxTabs)
            {
                dots.Margin = new Thickness(0, 26, 0, 0);
                foreach (var it in items)
                {
                    var lbl = HubOverlay.T(it.Title, 20, HubOverlay.TextBrush, HubOverlay.Ui, FontWeights.SemiBold); lbl.HorizontalAlignment = HorizontalAlignment.Center;
                    var bar = new Border { Height = 4, Width = 36, CornerRadius = new CornerRadius(2), Background = HubOverlay.TextBrush, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
                    var col = new StackPanel { Margin = new Thickness(22, 0, 22, 0) }; col.Children.Add(lbl); col.Children.Add(bar);
                    var target = items.IndexOf(it);
                    col.MouseLeftButtonUp += (s, e) => { e.Handled = true; if (leaving) return; if (target != sel) { sel = target; HubSound.Play("tick", 0.3); Selected(false); Start(); } else Pad(PadButton.A); };
                    dots.Children.Add(col); tabs.Add(Tuple.Create(lbl, bar));
                }
            }
            else
                for (int i = 0; i < items.Count; i++) dots.Children.Add(new Ellipse { Width = 8, Height = 8, Margin = new Thickness(5, 0, 5, 0), Fill = Brushes.White });

            // 4.0 S5g: click on another model selects it (like its tab); click on the selected model (or empty space) = Ⓐ
            root.MouseLeftButtonUp += (s, e) =>
            {
                var hit = HitIndex(e.GetPosition(view));
                if (onRecent) SetRecentFocus(false);   // a click outside the Continue chip never starts the game (the chip has its own click)
                if (hit >= 0 && hit != sel && !leaving) { sel = hit; HubSound.Play("tick", 0.3); Selected(false); Start(); }
                else Pad(PadButton.A);
            };
            // replaced by another view -> do not keep computing in the background. 4.0 (S3.1): first check whether the stage is not re-attached
            // right away (backdrop under a panel -> Reopen moves root out of a live tree)
            root.Unloaded += (s, e) => root.Dispatcher.BeginInvoke(new Action(() => { if (!root.IsLoaded) StopRender(); }), System.Windows.Threading.DispatcherPriority.Background);
            root.MouseWheel += (s, e) => Pad(e.Delta < 0 ? PadButton.Right : PadButton.Left);
        }

        /// <summary>Screen position of a point (camera as above, horizontal field of view as in WPF).</summary>
        private static Point Project(Point3D p, double w, double h)
        {
            var f = (w / 2) / Math.Tan(Fov * Math.PI / 360);
            var dz = CamZ - p.Z;
            return new Point(w / 2 + p.X * f / dz, h / 2 - (p.Y - CamY) * f / dz);
        }

        /// <summary>3.2: current stage (diagnostics only).</summary>
        internal static Stage3D Active;
        private string headingText;
        internal Dictionary<string, object> Describe() => new Dictionary<string, object>
        {
            { "heading", headingText }, { "selected", sel }, { "selectedKey", items.Count > sel ? items[sel].Key : null }, { "count", items.Count },
            { "leaving", leaving }, { "rendering", rendering }, { "onRecent", onRecent }
        };

        /// <summary>3.3: reuse a built stage (building takes ~3 s) - back to the main menu is then instant.</summary>
        public void Reopen(int selected)
        {
            leaving = false; vel = 0;
            foreach (var b in boxes) b.Move.BeginAnimation(TranslateTransform3D.OffsetZProperty, null);   // reset the fly-in of the selected case
            sel = Math.Max(0, Math.Min(items.Count - 1, selected)); pos = sel;
            onRecent = false;   // focus rule: back on the main menu = focus on the world, not on the chip
            Show();
        }

        public void Show()
        {
            // possibly still attached to the old window container
            if (root.Parent is Decorator pd) pd.Child = null; else if (root.Parent is Panel pp) pp.Children.Remove(root);
            root.IsHitTestVisible = true; root.CacheMode = null;   // 4.0 (S3.1): was a frozen backdrop under a panel
            Active = this; headingText = heading.Text;
            HubOverlay.Tag = "stage";
            HubOverlay.ShowContent(root, OverlayLayout.Full, Pad, Closed, null, 0.45, 0.35);
            Selected(true);
            Layout(); Start();
            // fly-in: the camera moves in gently
            var a = new Point3DAnimation(new Point3D(0, CamY + 0.4, CamZ + 3), new Point3D(0, CamY, CamZ), Tokens.MotionLong) { EasingFunction = Tokens.EaseOut };
            cam.BeginAnimation(ProjectionCamera.PositionProperty, a);
            ((PerspectiveCamera)mirror.Camera).BeginAnimation(ProjectionCamera.PositionProperty, a);
        }

        private void Closed() { StopRender(); }

        /// <summary>Dress up a case like on the shelf (console shape, game cover).</summary>
        internal static void Dress(ShelfControl.Box b, StageItem it)
        {
            var info = it.Info ?? PlatformInfo.Pc;
            var st = info.Case;
            var model = ExternalModel.For(info.Key);
            if (model != null) { b.ApplyExternal(model, info.Key); st = Textures.LabelStyle(info.Key, model.LabelAspect); }
            else b.ApplyStyle(st);
            var cover = it.Game != null ? GameMedia.Full(it.Game.CoverImage) : null;
            var key = Textures.FrontKey(st, it.Game, cover);
            var front = Textures.TryFront(key);
            if (front != null) b.Front.Brush = front.Brush;
            else
            {
                b.Front.Brush = Textures.Solid(st.Form == CaseForm.Cart ? st.Body : Textures.Darker(st.Body, 0.7));
                Textures.RequestFront(st, it.Game, cover, t => b.Front.Brush = t.Brush, () => 0, () => true);
            }
            if (!b.External && st.SpineTitle)
            {
                var title = it.Game?.Name ?? it.Title;
                var sp = Textures.TrySpine(Textures.SpineKey(st, title));
                b.Spine.Brush = sp ?? Textures.Solid(st.Body);
                if (sp == null) Textures.RequestSpine(st, title, br => b.Spine.Brush = br, () => 0, () => true);
            }
            else if (!b.External) b.Spine.Brush = Textures.Solid(Textures.Darker(st.Body, 0.82));
        }

        // ---------------- Motion ----------------
        private void Start() { if (rendering) return; rendering = true; lastFrame = TimeSpan.Zero; CompositionTarget.Rendering += Frame; }
        private void StopRender() { if (Active == this) Active = null; if (!rendering) return; rendering = false; CompositionTarget.Rendering -= Frame; }

        private void Frame(object s, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime;
            if (now == lastFrame) return;
            var dt = lastFrame == TimeSpan.Zero ? 1 / 60.0 : Math.Min(0.05, (now - lastFrame).TotalSeconds);
            lastFrame = now;
            const double k = 120, c = 22;
            vel += ((sel - pos) * k - vel * c) * dt; pos += vel * dt;
            // N12: an exception in a Rendering handler ends Playnite (e.g. a corrupt model file) - log once and stop this stage
            try { Layout(); } catch (Exception ex) { ConsoleHubPlugin.Log.Error(ex, "Stage: frame"); StopRender(); }
        }

        /// <summary>4.0 (S3.4): build one deferred object (nearest to the current position first) per idle dispatch.</summary>
        private void RealizeNext()
        {
            LazyObj next = null; double best = double.MaxValue;
            for (int i = 0; i < boxes.Count; i++)
                if (boxes[i] is LazyObj l && l.Inner == null && Math.Abs(i - pos) < best) { best = Math.Abs(i - pos); next = l; }
            if (next == null) return;
            try { next.Realize(); } catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Stage: reload object"); return; }
            root.Dispatcher.BeginInvoke(new Action(RealizeNext), DispatcherPriority.Background);
        }

        private void Layout()
        {
            var t = (DateTime.Now - selectedAt).TotalSeconds;
            // 4.0 (S3.4): never show a gap - objects coming close are built at once
            for (int i = Math.Max(0, (int)Math.Floor(pos) - 3); i <= Math.Min(boxes.Count - 1, (int)Math.Ceiling(pos) + 3); i++)
                if (boxes[i] is LazyObj l && l.Inner == null) l.Realize();
            for (int i = 0; i < boxes.Count; i++)
            {
                var b = boxes[i];
                var d = i - pos; var a = Math.Abs(d); var near = Math.Min(1, a);
                // 4.0 R7 (P01): WPF 3D draws every attached model (no culling), twice with the mirror. With ~20 textured
                // console models that cost the console select 49–54 FPS. Only the selection ±LiveRange stays attached.
                var live = a <= LiveRange;
                if (live != attached[i])
                {
                    attached[i] = live;
                    if (live) { host.Children.Add(b.Visual); mirrorHost.Children.Add(b.Mirror); }
                    else { host.Children.Remove(b.Visual); mirrorHost.Children.Remove(b.Mirror); }
                }
                if (!live) continue;
                var scale = (1.18 - 0.36 * near) * (a > 1 ? Math.Max(0.6, 1 - 0.1 * (a - 1)) : 1);
                var x = Math.Sign(d) * (a <= 1 ? a * Step : Step + (a - 1) * Step * 0.78);
                var z = 0.9 * (1 - near) - 0.5 * Math.Max(0, a - 1);
                var rot = Math.Sign(d) * 24 * near;
                if (i == sel && a < 0.05 && !HubSettings.Current.ReducedMotion) { var ramp = Math.Min(1, Math.Max(0, t - 0.6) / 1.5); rot = 18 * Math.Sin(t * 0.7) * ramp; }   // 1.3-6: no idle sway with reduced motion
                if (((b as LazyObj)?.Inner ?? b) is HwObj) scale *= Math.Min(1.0, 1.45 / Math.Max(0.1, b.H));   // scale tall devices (tower, server) down to fit
                b.Scale.ScaleX = b.Scale.ScaleY = b.Scale.ScaleZ = scale;
                b.Rot.Angle = rot;
                b.Move.OffsetX = x; b.Move.OffsetY = Baseline + b.H * scale / 2; b.Move.OffsetZ = leaving && i == sel ? b.Move.OffsetZ : z;
                b.SetLight(Math.Max(0.18, 1 - 0.45 * near - 0.15 * Math.Max(0, a - 1)));
            }
        }

        /// <summary>4.0 S5g: index of the stage object under a point of the 3D view, -1 if none.</summary>
        private int HitIndex(Point p)
        {
            try
            {
                if (!(VisualTreeHelper.HitTest(view, p) is RayHitTestResult r) || r.VisualHit == null) return -1;
                for (DependencyObject v = r.VisualHit; v != null && v != view; v = VisualTreeHelper.GetParent(v))
                    for (int i = 0; i < boxes.Count; i++)
                        if (ReferenceEquals(boxes[i].Visual, v)) return i;
            }
            catch { }
            return -1;
        }

        private void Selected(bool first)
        {
            var it = items[sel];
            selectedAt = DateTime.Now;
            title.Text = it.Title; sub.Text = it.Sub ?? "";
            var recent = !string.IsNullOrEmpty(it.Recent);
            hint.Text = recent ? "" : it.Hint ?? ""; hint.Visibility = string.IsNullOrEmpty(hint.Text) ? Visibility.Collapsed : Visibility.Visible;
            recentName.Text = it.Recent ?? ""; recentPill.Visibility = recent ? Visibility.Visible : Visibility.Collapsed;
            if (!recent) onRecent = false;
            PaintRecent();
            // 4.0 S3R/F4 (owner: no tint): neutral rim light, same for every item
            var rc = Color.FromRgb(0x46, 0x48, 0x4E);
            rim.BeginAnimation(DirectionalLight.ColorProperty, new ColorAnimation(rc, first ? TimeSpan.FromMilliseconds(1) : Tokens.MotionSlow));
            for (int i = 0; i < tabs.Count; i++)
            {
                tabs[i].Item1.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(i == sel ? 1 : 0.55, Tokens.MotionStd));
                tabs[i].Item2.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(i == sel ? 1 : 0, Tokens.MotionStd));
            }
            foreach (var tb in new FrameworkElement[] { title, sub, recentPill })
            {
                tb.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, Tokens.MotionMedium));
                var tt = new TranslateTransform(); tb.RenderTransform = tt;
                tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, Tokens.MotionMedium) { EasingFunction = Tokens.EaseOut });
            }
            for (int i = 0; i < dots.Children.Count && tabs.Count == 0; i++)
            {
                var el = (Ellipse)dots.Children[i];
                el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(i == sel ? 1 : 0.3, Tokens.MotionStd));
                el.BeginAnimation(FrameworkElement.WidthProperty, new DoubleAnimation(double.IsNaN(el.Width) ? 8 : el.ActualWidth, i == sel ? 22 : 8, Tokens.MotionStd));
            }
            // cross-fade the background
            var top = bgA.Opacity < 0.5 ? bgA : bgB; var bottom = top == bgA ? bgB : bgA;
            top.Source = GameMedia.Bitmap(it.Background, 128);
            top.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.85, TimeSpan.FromMilliseconds(first ? 10 : 600)));
            bottom.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(first ? 10 : 600)));
            if (!string.IsNullOrEmpty(it.Music)) MusicPlayer.Current?.PlayChannel(it.Music);
        }

        private bool Pad(PadButton b)
        {
            if (leaving) return true;
            if (extra != null && extra(b)) return true;
            if (resume != null)
            {
                var chip = recentPill.Visibility == Visibility.Visible;
                if (b == PadButton.Down && chip && !onRecent) { HubSound.Play("tick", 0.3); SetRecentFocus(true); return true; }
                if (b == PadButton.Up && onRecent) { HubSound.Play("tick", 0.3); SetRecentFocus(false); return true; }
                if (b == PadButton.A && onRecent) { Resume(); return true; }
                if (onRecent && (b == PadButton.Left || b == PadButton.Right || b == PadButton.LB || b == PadButton.RB)) SetRecentFocus(false);
            }
            switch (b)
            {
                case PadButton.Left: case PadButton.LB: if (sel > 0) { sel--; HubSound.Play("tick", 0.3); Selected(false); Start(); } return true;
                case PadButton.Right: case PadButton.RB: if (sel < items.Count - 1) { sel++; HubSound.Play("tick", 0.3); Selected(false); Start(); } return true;
                case PadButton.A: Enter(); return true;
                case PadButton.B: case PadButton.Back: if (back != null) { HubSound.Play("back", 0.3); back(); } return true;
            }
            return false;
        }

        private void SetRecentFocus(bool on) { onRecent = on; PaintRecent(); }

        /// <summary>Continue chip: focused = solid light pill with dark ink (same focus look as panel rows), else the quiet glass chip.</summary>
        private void PaintRecent()
        {
            if (recentPill == null) return;
            recentPill.Background = onRecent ? HubOverlay.PillBrush : new SolidColorBrush(Tokens.White(0x14));
            recentName.Foreground = onRecent ? HubOverlay.PillTextBrush : HubOverlay.TextBrush;
            continueText.Foreground = onRecent ? HubOverlay.PillTextBrush : new SolidColorBrush(Tokens.White(0xBF));
            playCircle.Background = onRecent ? new SolidColorBrush(Tokens.Base) : HubOverlay.PillBrush;
            ((System.Windows.Shapes.Path)playCircle.Child).Fill = onRecent ? HubOverlay.PillBrush : new SolidColorBrush(Tokens.Base);
        }

        private void Resume()
        {
            var it = items[sel];
            if (it.Game == null || leaving) return;
            if ((DateTime.Now - resumedAt).TotalSeconds < 3) return;   // a double Ⓐ starts the game once
            resumedAt = DateTime.Now;
            HubSound.Play("launch", 0.5);
            try { resume(it); } catch (Exception ex) { ConsoleHubPlugin.Log.Error(ex, "Stage3D resume"); }
        }

        /// <summary>Object flies forward, stage fades out, then the selection is executed.</summary>
        private void Enter()
        {
            var it = items[sel]; var b = boxes[sel];
            leaving = true;
            HubSound.Play("select", 0.4);
            var fly = new DoubleAnimation(b.Move.OffsetZ, 4.2, Tokens.MotionMedium) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
            b.Move.BeginAnimation(TranslateTransform3D.OffsetZProperty, fly);
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            t.Tick += (s, e) =>
            {
                t.Stop();
                try { pick(it); }
                catch (Exception ex) { ConsoleHubPlugin.Log.Error(ex, "Stage3D pick"); leaving = false; b.Move.BeginAnimation(TranslateTransform3D.OffsetZProperty, null); Layout(); }   // R7: stay usable
            };
            t.Start();
        }
    }
}
