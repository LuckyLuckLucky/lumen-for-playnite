using Playnite.SDK;
using Playnite.SDK.Controls;
using Playnite.SDK.Models;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ConsoleHub
{
    /// <summary>
    /// Theme element "ConsoleHub_Shelf": 3D shelf with cases/modules per console.
    /// Playnite's own game list stays underneath, invisible, and handles selection, controller input and launch -
    /// this element only displays (and accepts mouse clicks/wheel). If the plugin is missing, the normal list is shown.
    /// </summary>
    public class ShelfControl : PluginUserControl
    {
        internal static IPlayniteAPI Api;
        internal static ShelfControl Current;
        /// <summary>Selection has settled (for the background) - not on every step during fast scrolling.</summary>
        internal static event Action<Game> Settled;
        internal static Game LastSettled;

        // ---- Layout (world units) ----
        private const double Step1 = 1.46;      // distance centre -> first neighbour
        private const double StepN = 1.14;      // distance between further neighbours
        private const double PopZ = 0.62;       // the selected case comes to the front
        private const double Baseline = -0.72;  // shelf floor (bottom edge of all cases)
        private const double CamZ = 7.4, CamY = -0.18;
        private static double Fov => new[] { 46.0, 40.0, 35.0 }[Math.Max(0, Math.Min(2, HubSettings.Current.CoverSize))];   // N3 cover size S/M/L = camera zoom
        private const int Range = 7;

        private readonly Grid root = new Grid { ClipToBounds = false };
        private readonly Viewport3D view = new Viewport3D { ClipToBounds = false, IsHitTestVisible = true };
        private readonly ModelVisual3D boxesHost = new ModelVisual3D();
        // reflection: second view with the same models, mirrored and with dimmed light (no expensive opacity mask)
        private readonly Viewport3D mirrorView = new Viewport3D { ClipToBounds = true, IsHitTestVisible = false };
        private readonly ModelVisual3D mirrorsHost = new ModelVisual3D { Transform = new ScaleTransform3D(1, -1, 1, 0, Baseline, 0) };
        private readonly Rectangle mirrorFade = new Rectangle { IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top };
        private readonly LinearGradientBrush mirrorFadeBrush = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute };
        private readonly GradientStop haloStop = new GradientStop(Tokens.Alpha(Tokens.Glow, 150), 0);
        private readonly Ellipse halo = new Ellipse { IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        private readonly Border shelfLine = new Border { IsHitTestVisible = false, Height = 2, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };
        private readonly TextBlock counter = new TextBlock { IsHitTestVisible = false, FontSize = 20, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Right };
        // 4.0 S3R/F5 (concept v2 "Shelf"): position "167 / 320" + thin progress line, bottom right opposite the info block
        private readonly StackPanel counterBox = new StackPanel { IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 64, 30) };
        private readonly Border progressFill = new Border { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        private const double ProgressWidth = 220;
        private readonly TranslateTransform shift = new TranslateTransform();
        private readonly ScaleTransform shrink = new ScaleTransform(1, 1);
        private readonly TranslateTransform enter = new TranslateTransform();

        private ListBox list;
        private INotifyPropertyChanged vm;
        private PropertyInfo detailsProp;
        private Window window;
        private TabFollower tabs;
        private readonly Dictionary<int, Box> boxes = new Dictionary<int, Box>();
        private readonly Dictionary<ModelVisual3D, Box> byVisual = new Dictionary<ModelVisual3D, Box>();
        private readonly Stack<Box> pool = new Stack<Box>();
        private double pos, vel;
        private volatile int target;
        internal static double PosSnapshot;
        private bool rendering, hooked, rebuildPending;
        private TimeSpan lastFrame;
        private readonly DispatcherTimer focusGuard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        private readonly DispatcherTimer settleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        private readonly DispatcherTimer rebuildTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70) };
        // 2.0: when the selection rests, the case slowly turns back and forth (back and depth visible)
        private readonly DispatcherTimer sway = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        private DateTime swayStart, lastSwayTick = DateTime.Now;

        // frame-rate measurement (during animation)
        private int statFrames, statSlow;
        private double statTime, statWorst;

        public ShelfControl()
        {
            Focusable = false;
            Textures.Ui = Dispatcher;
            view.Camera = new PerspectiveCamera(new Point3D(0, CamY, CamZ), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), Fov);
            var lights = new Model3DGroup();
            lights.Children.Add(new AmbientLight(Color.FromRgb(0xA6, 0xA6, 0xA6)));
            lights.Children.Add(new DirectionalLight(Color.FromRgb(0x6A, 0x6A, 0x6A), new Vector3D(0.35, -0.45, -1)));
            view.Children.Add(new ModelVisual3D { Content = lights });
            view.Children.Add(boxesHost);
            mirrorView.Camera = new PerspectiveCamera(new Point3D(0, CamY, CamZ), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), Fov);
            var mlights = new Model3DGroup();
            mlights.Children.Add(new AmbientLight(Color.FromRgb(0x30, 0x30, 0x34)));
            mlights.Children.Add(new DirectionalLight(Color.FromRgb(0x1E, 0x1E, 0x20), new Vector3D(0.35, 0.45, -1)));
            mirrorView.Children.Add(new ModelVisual3D { Content = mlights });
            mirrorView.Children.Add(mirrorsHost);
            mirrorFadeBrush.GradientStops.Add(new GradientStop(Tokens.Alpha(Tokens.Floor, 0), 0));
            mirrorFadeBrush.GradientStops.Add(new GradientStop(Tokens.Alpha(Tokens.Floor, 250), 1));
            mirrorFade.Fill = mirrorFadeBrush;

            halo.Fill = new RadialGradientBrush(new GradientStopCollection { haloStop, new GradientStop(Tokens.Alpha(Tokens.Glow, 0), 1) });
            halo.Opacity = 0.75;
            shelfLine.Background = new LinearGradientBrush(new GradientStopCollection
            {
                new GradientStop(Tokens.White(0), 0), new GradientStop(Tokens.White(46), 0.5),
                new GradientStop(Tokens.White(0), 1)
            }, 0);
            counter.Foreground = Tokens.Brush(Tokens.Text);
            counter.FontFamily = Textures.Font;
            progressFill.Background = Tokens.Brush(Tokens.Text);
            var track = new Grid { Width = ProgressWidth, Height = 4, Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
            track.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = Tokens.Brush(Tokens.White(0x1F)) });
            track.Children.Add(progressFill);
            counterBox.Children.Add(counter); counterBox.Children.Add(track);

            // 3.0: no coloured aura behind the case any more
            root.Children.Add(mirrorView);
            root.Children.Add(mirrorFade);
            root.Children.Add(shelfLine);
            root.Children.Add(view);
            root.Children.Add(counterBox);
            root.RenderTransform = new TransformGroup { Children = { shrink, shift, enter } };
            root.RenderTransformOrigin = new Point(0.5, 0.5);
            root.Background = Brushes.Transparent; // mouse wheel also between the cases
            Content = root;

            Loaded += (s, e) => Dispatcher.BeginInvoke(new Action(Hook), DispatcherPriority.Loaded);
            Unloaded += (s, e) => { StopRendering(); focusGuard.Stop(); };
            SizeChanged += (s, e) => { PlaceOverlays(); RenderFrame(); };
            view.MouseLeftButtonDown += OnClick;
            // S5g mouse: right-click = Ⓑ (one level back), hand cursor over a case (hover does not move focus: the carousel would run away under the cursor)
            root.MouseRightButtonUp += (s, e) => { e.Handled = true; Worlds.Back(); };
            view.MouseMove += OnHover;
            root.PreviewMouseWheel += OnWheel;
            focusGuard.Tick += (s, e) => EnsureListFocus(false);
            settleTimer.Tick += (s, e) => { settleTimer.Stop(); RaiseSettled(); };
            rebuildTimer.Tick += (s, e) => { rebuildTimer.Stop(); Rebuild(true); };
        }

        // ---------------- Connection to Playnite's main view ----------------
        private void Hook()
        {
            if (hooked) return;
            try
            {
                Control main = null;
                for (DependencyObject p = this; p != null; p = VisualTreeHelper.GetParent(p))
                {
                    if (p is Control c && c.Template?.FindName("PART_ListGameItems", c) is ListBox lb) { main = c; list = lb; break; }
                }
                if (list == null) return; // not in the main view -> do nothing
                hooked = true;
                Current = this;
                list.Opacity = 0;               // stays focusable and controls the selection
                list.IsHitTestVisible = false;
                LightenList();
                list.SelectionChanged += (s, e) => OnSelection();
                ((INotifyCollectionChanged)list.Items).CollectionChanged += (s, e) => OnItemsChanged();

                vm = main.DataContext as INotifyPropertyChanged;
                detailsProp = vm?.GetType().GetProperty("GameDetailsVisible");
                if (vm != null) vm.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName == "GameDetailsVisible" || e.PropertyName == "FilterPanelVisible" || e.PropertyName == "FilterAdditionalPanelVisible") UiClosedAt = DateTime.Now;
                    if (e.PropertyName == "GameDetailsVisible")
                    {
                        UpdateDetailsShift();
                        if (!IsDetailsOpen()) Dispatcher.BeginInvoke(new Action(() => EnsureListFocus(true, true)), DispatcherPriority.Input);   // R7: reclaim from top bar after details close
                    }
                };
                window = Window.GetWindow(this);
                if (window != null) window.Activated += (s, e) => Dispatcher.BeginInvoke(new Action(() => EnsureListFocus(true, true)), DispatcherPriority.Input);
                tabs = TabFollower.Attach(main, vm);
                // music per tab (volume as in Playnite's fullscreen setting "Background music")
                double vol = 0.35;
                try
                {
                    var cfgText = File.ReadAllText(System.IO.Path.Combine(Api.Paths.ConfigurationPath, "fullscreenConfig.json"));
                    var mt = System.Text.RegularExpressions.Regex.Match(cfgText, "\"BackgroundVolume\"\\s*:\\s*([0-9.]+)");
                    if (mt.Success) vol = double.Parse(mt.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                }
                catch { }
                MusicPlayer.DefaultTrack = System.IO.Path.Combine(Api.Paths.ApplicationPath, "Themes", "Fullscreen", "Default", "audio", "background.mp3");
                MusicPlayer.Attach(vm, window, vol);
                Rebuild(false);
                focusGuard.Start();
                Dispatcher.BeginInvoke(new Action(() => EnsureListFocus(true)), DispatcherPriority.ContextIdle);
                RaiseSettled();
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Error(e, "Shelf: binding failed"); RestoreList(); }
        }

        /// <summary>
        /// The invisible list should do no more work: no loading covers, no tile effects, no animated scrolling.
        /// </summary>
        private void LightenList()
        {
            try
            {
                var tpl = new ControlTemplate(typeof(ListBoxItem)) { VisualTree = new FrameworkElementFactory(typeof(Border)) };
                tpl.Seal();
                var st = new Style(typeof(ListBoxItem));
                st.Setters.Add(new Setter(Control.TemplateProperty, tpl));
                st.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));
                st.Seal();
                list.ItemContainerStyle = st;
                list.ItemTemplate = new DataTemplate();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    var panel = FindChild(list, d => d.GetType().Name == "FullscreenTilePanel");
                    panel?.GetType().GetProperty("SmoothScrollEnabled")?.SetValue(panel, false);
                }), DispatcherPriority.Loaded);
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Shelf: relieve list"); }
        }

        internal static DependencyObject FindChild(DependencyObject parent, Func<DependencyObject, bool> match)
        {
            if (parent == null) return null;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var c = VisualTreeHelper.GetChild(parent, i);
                if (match(c)) return c;
                var r = FindChild(c, match);
                if (r != null) return r;
            }
            return null;
        }

        /// <summary>3.2 (R10): time of the last change of details/filter - Ⓑ, which Playnite just used to close, must not also trigger "one level back".</summary>
        internal static DateTime UiClosedAt = DateTime.MinValue;

        private bool IsDetailsOpen() => detailsProp?.GetValue(vm) is bool b && b;
        /// <summary>R7: entering another world/console while Playnite's details view is open kept it open on the new shelf.</summary>
        internal void CloseDetails()
        {
            try { if (IsDetailsOpen() && detailsProp.CanWrite) detailsProp.SetValue(vm, false); }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Close details"); }
        }

        /// <summary>
        /// Playnite does not always give keyboard focus back to the (invisible) list. If nobody has focus in the active main window,
        /// the selected case gets it. Menus, search, filters etc. are never disturbed.
        /// </summary>
        /// <summary>After closing a hub window: keyboard/controller focus back to the shelf.</summary>
        internal void FocusSoon()
        {
            // 3.2 (R3): Playnite likes to put focus on the notification button when unlocking/switching lists -> take it back twice
            foreach (var ms in new[] { 180, 650 })
            {
                var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
                t.Tick += (s, e) => { t.Stop(); EnsureListFocus(false, true); };
                t.Start();
            }
        }

        /// <summary>Is focus on a button of the top bar (PART_Button...)?</summary>
        private static bool OnTopBarButton(DependencyObject d)
        {
            for (; d != null; d = (d is Visual || d is System.Windows.Media.Media3D.Visual3D) ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
                if (d is FrameworkElement f && f.Name != null && f.Name.StartsWith("PART_Button", StringComparison.Ordinal)) return true;
            return false;
        }

        private void EnsureListFocus(bool log, bool reclaim = false)
        {
            try
            {
                if (list == null || window == null || !window.IsActive || IsDetailsOpen() || list.Items.Count == 0) return;
                var fe = Keyboard.FocusedElement as DependencyObject;
                if (fe != null && !(fe is Window) && !(reclaim && OnTopBarButton(fe))) return;
                var i = Math.Max(0, Math.Min(list.Items.Count - 1, list.SelectedIndex));
                if (list.SelectedIndex != i) list.SelectedIndex = i;
                var c = list.ItemContainerGenerator.ContainerFromIndex(i) as UIElement;
                var ok = c != null ? c.Focus() : list.Focus();
                if (log) ConsoleHubPlugin.Log.Info($"Shelf: focus back to list (index {i}, ok={ok})");
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Error(e, "Shelf: focus"); }
        }

        internal string Diagnose()
        {
            var fe = Keyboard.FocusedElement;
            var fps = statTime > 0 ? statFrames / statTime : 0;
            var res = $"Shelf diagnostics: focus={fe?.GetType().Name ?? "null"}, window active={window?.IsActive}, list: index={list?.SelectedIndex}, " +
                      $"Count={list?.Items.Count}, details={IsDetailsOpen()}, render tier={RenderCapability.Tier >> 16} | " +
                      $"Animation: {statFrames} frames in {statTime:0.00}s = {fps:0} FPS, slowest {statWorst * 1000:0} ms, frames >25ms: {statSlow}";
            statFrames = 0; statTime = 0; statWorst = 0; statSlow = 0;
            return res;
        }

        private void RestoreList()
        {
            if (list == null) return;
            list.Opacity = 1; list.IsHitTestVisible = true;
        }

        // ---------------- List/selection ----------------
        private void OnItemsChanged()
        {
            // tab switch: Playnite swaps the list in several steps -> hide briefly, rebuild only after things settle
            if (!rebuildPending)
            {
                rebuildPending = true;
                root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, new Duration(Tokens.MotionPress)));
            }
            rebuildTimer.Stop(); rebuildTimer.Start();
        }

        private void Rebuild(bool animate)
        {
            rebuildPending = false;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (var b in boxes.Values.ToList()) Release(b);
            boxes.Clear();
            boxesHost.Children.Clear(); mirrorsHost.Children.Clear();
            target = Math.Max(0, list.SelectedIndex);
            pos = target; vel = 0; PosSnapshot = pos;
            var t0 = sw.ElapsedMilliseconds;
            RenderFrame();
            var t1 = sw.ElapsedMilliseconds;
            UpdateHalo();
            UpdateCounter();
            HubPanels.Rep?.Line($"Shelf rebuild: release {t0} ms, boxes {t1 - t0} ms, total {sw.ElapsedMilliseconds} ms ({boxes.Count} boxes, {list.Items.Count} items)");
            settleTimer.Stop(); settleTimer.Start();
            if (animate)
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, new Duration(Tokens.MotionStd)));
                enter.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, new Duration(Tokens.MotionStd)) { EasingFunction = ease });
            }
            else root.BeginAnimation(OpacityProperty, null);
        }

        private void OnSelection()
        {
            if (list == null || rebuildPending) return;
            var t = list.SelectedIndex;
            if (t < 0) return;
            // do not animate through all cases on long jumps (search, mouse-wheel jump)
            if (Math.Abs(t - pos) > 5) pos = t - Math.Sign(t - pos) * 3;
            target = t;
            UpdateHalo();
            UpdateCounter();
            settleTimer.Stop(); settleTimer.Start();
            StartRendering();
        }

        private void RaiseSettled()
        {
            LastSettled = list == null || target < 0 || target >= list.Items.Count ? null : GameOf(list.Items[target]);
            Settled?.Invoke(LastSettled);
        }

        private void UpdateCounter()
        {
            var n = list?.Items.Count ?? 0;
            counterBox.Visibility = n > 1 ? Visibility.Visible : Visibility.Collapsed;
            if (n <= 1) return;
            counter.Inlines.Clear();
            counter.Inlines.Add(new Run((target + 1).ToString()));
            counter.Inlines.Add(new Run(" / " + n) { Foreground = HubOverlay.DimBrush, FontWeight = FontWeights.Normal });
            progressFill.Width = Math.Max(4, ProgressWidth * (target + 1) / n);
        }

        private void UpdateDetailsShift()
        {
            var open = IsDetailsOpen();
            var w = ActualWidth > 0 ? ActualWidth : 1920;
            var dur = new Duration(Tokens.MotionSlow);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(open ? -w * 0.205 : 0, dur) { EasingFunction = ease });
            shrink.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(open ? 0.94 : 1, dur) { EasingFunction = ease });
            shrink.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(open ? 0.94 : 1, dur) { EasingFunction = ease });
            counterBox.BeginAnimation(OpacityProperty, new DoubleAnimation(open ? 0 : 1, new Duration(Tokens.MotionStd)));
            foreach (var bx in boxes.Values) bx.SideDim = open ? 0.35 : 1;
            RenderFrame();
        }

        // ---------------- Mouse ----------------
        private void OnClick(object sender, MouseButtonEventArgs e)
        {
            if (list == null) return;
            var hit = VisualTreeHelper.HitTest(view, e.GetPosition(view)) as RayHitTestResult;
            if (hit?.VisualHit is ModelVisual3D mv && byVisual.TryGetValue(mv, out var box))
            {
                if (box.Index == target) Execute("ToggleGameDetailsCommand");
                else SelectIndex(box.Index);
                e.Handled = true;
            }
        }

        private DateTime lastHover;
        private void OnHover(object sender, MouseEventArgs e)
        {
            var now = DateTime.UtcNow;
            if ((now - lastHover).TotalMilliseconds < 60) return;
            lastHover = now;
            var hit = VisualTreeHelper.HitTest(view, e.GetPosition(view)) as RayHitTestResult;
            view.Cursor = hit?.VisualHit is ModelVisual3D mv && byVisual.ContainsKey(mv) ? Cursors.Hand : null;
        }

        private void OnWheel(object sender, MouseWheelEventArgs e)
        {
            if (list == null || list.Items.Count == 0) return;
            SelectIndex(Math.Max(0, Math.Min(list.Items.Count - 1, target + (e.Delta < 0 ? 1 : -1))));
            e.Handled = true;
        }

        private void SelectIndex(int i)
        {
            if (i < 0 || i >= list.Items.Count) return;
            list.SelectedIndex = i;
            list.ScrollIntoView(list.Items[i]);
            Dispatcher.BeginInvoke(new Action(() => (list.ItemContainerGenerator.ContainerFromIndex(i) as UIElement)?.Focus()), DispatcherPriority.Loaded);
        }

        private void Execute(string command)
        {
            try
            {
                var cmd = vm?.GetType().GetProperty(command)?.GetValue(vm) as ICommand;
                if (cmd != null && cmd.CanExecute(null)) cmd.Execute(null);
            }
            catch (Exception ex) { ConsoleHubPlugin.Log.Error(ex, "Shelf: " + command); }
        }

        // ---------------- Animation ----------------
        private void StartRendering()
        {
            if (rendering) return;
            sway.Stop();
            rendering = true; lastFrame = TimeSpan.Zero;
            CompositionTarget.Rendering += OnRendering;
        }

        // 3.0: the case bounces briefly on game start (feedback "pressed")
        private double pressK = 1; private DateTime pressStart; private DispatcherTimer pressTimer;
        internal void PulseSelected()
        {
            pressStart = DateTime.Now;
            if (pressTimer == null)
            {
                pressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
                pressTimer.Tick += (s, e) =>
                {
                    var t = (DateTime.Now - pressStart).TotalSeconds;
                    pressK = t >= 0.4 ? 1 : 1 - 0.08 * Math.Sin(Math.PI * t / 0.4);
                    RenderFrame();
                    if (t >= 0.4) pressTimer.Stop();
                };
            }
            pressTimer.Start();
            HubSound.Play("switch", 0.3);
        }

        /// <summary>4.0 S5d: true while something covers the shelf (quick menu) - the idle sway pauses.</summary>
        internal static Func<bool> PauseSway;

        private void StartSway()
        {
            if (!HubSettings.Current.ShelfSway || HubSettings.Current.ReducedMotion) return;   // 4.0 S5h: Dev tab switch; N3: reduced motion
            swayStart = DateTime.Now.AddSeconds(1.6);
            if (sway.Tag == null) { sway.Tag = 1; sway.Tick += (s, e) => SwayStep(); }
            sway.Start();
        }

        private void SwayStep()
        {
            if (rendering || !IsVisible || !HubSettings.Current.ShelfSway || HubSettings.Current.ReducedMotion) { sway.Stop(); return; }
            var now = DateTime.Now; var dt = now - lastSwayTick; lastSwayTick = now;
            // 4.0 S5d: no 3D re-render every 33 ms behind details / quick menu (P01 S14/S21); the sway clock is frozen meanwhile (no jump)
            if (IsDetailsOpen() || PauseSway?.Invoke() == true) { if (dt.TotalSeconds < 1) swayStart += dt; return; }
            var t = (DateTime.Now - swayStart).TotalSeconds;
            if (t < 0) return;
            var idx = (int)Math.Round(pos);
            if (!boxes.TryGetValue(idx, out var b)) return;
            var ramp = Math.Min(1, t / 2.0);
            b.Rot.Angle = -7 + 24 * Math.Sin(t * 0.8) * ramp * ramp;
        }

        private void StopRendering()
        {
            if (!rendering) return;
            rendering = false;
            CompositionTarget.Rendering -= OnRendering;
        }

        private void OnRendering(object sender, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime;
            if (now == lastFrame) return;
            var raw = lastFrame == TimeSpan.Zero ? 1 / 60.0 : (now - lastFrame).TotalSeconds;
            if (lastFrame != TimeSpan.Zero)
            {
                statFrames++; statTime += raw;
                if (raw > statWorst) statWorst = raw;
                if (raw > 0.025) statSlow++;
            }
            var dt = Math.Min(0.05, raw);
            lastFrame = now;
            // critically damped spring: fast, soft, no overshoot - even with a held button
            const double k = 150, c = 24.5;
            vel += ((target - pos) * k - vel * c) * dt;
            pos += vel * dt;
            if (Math.Abs(target - pos) < 0.0015 && Math.Abs(vel) < 0.002) { pos = target; vel = 0; StopRendering(); StartSway(); }
            PosSnapshot = pos;
            try { RenderFrame(); } catch (Exception ex) { ConsoleHubPlugin.Log.Error(ex, "Shelf: frame"); StopRendering(); }   // N12: never throw from Rendering
        }

        private void RenderFrame()
        {
            if (list == null || rebuildPending) return;
            var count = list.Items.Count;
            var first = Math.Max(0, (int)Math.Floor(pos) - Range);
            var last = Math.Min(count - 1, (int)Math.Ceiling(pos) + Range);
            List<int> drop = null;
            foreach (var idx in boxes.Keys) if (idx < first || idx > last) (drop ?? (drop = new List<int>())).Add(idx);
            if (drop != null) foreach (var idx in drop) { Release(boxes[idx]); boxes.Remove(idx); }
            // build from the centre outwards -> centre textures first
            var center = (int)Math.Round(pos);
            for (int o = 0; o <= Range + 1; o++)
            {
                for (int sgn = 1; sgn >= -1; sgn -= 2)
                {
                    if (o == 0 && sgn == -1) continue;
                    var i = center + o * sgn;
                    if (i < first || i > last) continue;
                    if (!boxes.ContainsKey(i))
                    {
                        var box = Acquire();
                        boxes[i] = box;
                        Assign(box, i, list.Items[i]);
                    }
                }
            }
            foreach (var kv in boxes) Layout(kv.Value, kv.Key - pos);

            // draw order: back first (for the semi-transparent gloss surfaces)
            var ordered = boxes.Values.OrderByDescending(b => Math.Abs(b.Index - pos)).ToList();
            var children = boxesHost.Children;
            bool same = children.Count == ordered.Count;
            for (int i = 0; same && i < ordered.Count; i++) same = children[i] == ordered[i].Visual;
            if (!same)
            {
                children.Clear();
                mirrorsHost.Children.Clear();
                foreach (var b in ordered) { children.Add(b.Visual); mirrorsHost.Children.Add(b.Mirror); }
            }
        }

        private void Layout(Box b, double d)
        {
            var a = Math.Abs(d);
            var s = Math.Sign(d);
            var near = Math.Min(a, 1);
            var x = s * (a <= 1 ? a * Step1 : Step1 + (a - 1) * StepN);
            var z = PopZ * (1 - near) - 0.12 * Math.Max(0, a - 1);
            var scale = (1 - 0.16 * near) * (a < 0.5 ? pressK : 1);
            var rot = s * 16 * near - 7 * (1 - near); // neighbours turned outwards, centre slightly angled -> back visible
            var y = Baseline + b.H * scale / 2;

            b.Scale.ScaleX = scale; b.Scale.ScaleY = scale; b.Scale.ScaleZ = scale;
            b.Rot.Angle = rot;
            b.Move.OffsetX = x; b.Move.OffsetY = y; b.Move.OffsetZ = z;

            var light = Math.Max(0.12, 1 - 0.40 * near - 0.11 * Math.Max(0, a - 1)) * (a < 0.5 ? 1 : b.SideDim);
            b.SetLight(light);
            b.SetFrame(Math.Max(0, 1 - a * 2.2));
        }

        // ---------------- Overlays (glow, shelf edge, reflection fade-out, counter) ----------------
        private void PlaceOverlays()
        {
            var w = ActualWidth; var h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            var c = Project(new Point3D(0, Baseline + 0.7, PopZ));
            var shelf = Project(new Point3D(0, Baseline, PopZ)); // 3.1: floor at the bottom edge of the selected case
            halo.Width = w * 0.62; halo.Height = h * 1.05;
            halo.Margin = new Thickness(c.X - halo.Width / 2, c.Y - halo.Height / 2, 0, 0);
            shelfLine.Width = w * 0.9;
            shelfLine.Margin = new Thickness(w * 0.05, shelf.Y + 2, 0, 0);
            // reflection fades into the floor after ~165 px from the shelf edge
            mirrorFade.Margin = new Thickness(0, shelf.Y, 0, 0);
            mirrorFade.Height = Math.Max(0, h - shelf.Y);
            mirrorFadeBrush.StartPoint = new Point(0, 0);
            mirrorFadeBrush.EndPoint = new Point(0, 150);
        }

        private Point Project(Point3D p)
        {
            var w = ActualWidth; var h = ActualHeight;
            var f = (w / 2) / Math.Tan(Fov * Math.PI / 360);
            var dz = CamZ - p.Z;
            return new Point(w / 2 + p.X * f / dz, h / 2 - (p.Y - CamY) * f / dz);
        }

        private void UpdateHalo()
        {
            if (list == null || target < 0 || target >= list.Items.Count) return;
            var col = Tokens.Alpha(Tokens.Glow, 150);
            if (boxes.TryGetValue(target, out var b) && b.Glow.HasValue) col = b.Glow.Value;
            haloStop.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(col, new Duration(Tokens.MotionSlow)));
        }

        // ---------------- Cases ----------------
        private Box Acquire()
        {
            var b = pool.Count > 0 ? pool.Pop() : new Box();
            byVisual[b.Visual] = b;
            return b;
        }

        private void Release(Box b)
        {
            b.Index = -1; b.Item = null; b.Glow = null;
            byVisual.Remove(b.Visual);
            pool.Push(b);
        }

        private void Assign(Box b, int index, object item)
        {
            b.Index = index; b.Item = item;
            b.SideDim = IsDetailsOpen() ? 0.35 : 1;
            var g = GameOf(item);
            var info = PlatformInfo.Of(g);
            var st = info.Case;
            var model = ExternalModel.For(info.Key);
            if (model != null)
            {
                b.ApplyExternal(model, info.Key);
                st = Textures.LabelStyle(info.Key, model.LabelAspect); // only the cover, matching the label
            }
            else b.ApplyStyle(st);
            var cover = CoverPath(g);
            var title = g?.Name ?? "";

            // front: finished texture immediately, otherwise a solid colour until the background thread is done
            var front = Textures.TryFront(Textures.FrontKey(st, g, cover));
            if (front != null) { b.Front.Brush = front.Brush; b.Glow = front.Glow; }
            else
            {
                b.Front.Brush = Textures.Solid(st.Form == CaseForm.Cart ? st.Body : Textures.Darker(st.Body, 0.7));
                Textures.RequestFront(st, g, cover, t =>
                {
                    if (b.Item != item) return;
                    b.Front.Brush = t.Brush; b.Glow = t.Glow;
                    if (b.Index == target) UpdateHalo();
                }, () => Math.Abs(index - PosSnapshot), () => b.Item == item);
            }

            // back
            if (b.External) { }
            else if (st.SpineTitle)
            {
                var spine = Textures.TrySpine(Textures.SpineKey(st, title));
                b.Spine.Brush = spine ?? Textures.Solid(st.Body);
                if (spine == null)
                    Textures.RequestSpine(st, title, br => { if (b.Item == item) b.Spine.Brush = br; },
                                          () => Math.Abs(index - PosSnapshot), () => b.Item == item);
            }
            else b.Spine.Brush = Textures.Solid(Textures.Darker(st.Body, 0.82));
        }

        private static readonly ConcurrentDictionary<Type, PropertyInfo> gameProps = new ConcurrentDictionary<Type, PropertyInfo>();
        internal static Game GameOf(object entry)
        {
            if (entry == null) return null;
            if (entry is Game g) return g;
            var p = gameProps.GetOrAdd(entry.GetType(), t => t.GetProperty("Game"));
            return p?.GetValue(entry) as Game;
        }

        internal static string CoverPath(Game g) => ImagePath(g?.CoverImage);

        internal static string ImagePath(string img)
        {
            if (string.IsNullOrEmpty(img) || img.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return null;
            try
            {
                var p = Api.Database.GetFullFilePath(img);
                return File.Exists(p) ? p : null;
            }
            catch { return null; }
        }

        internal class Box
        {
            private static readonly Brush GlossyGlare = MakeGlare(1.0), MatteGlare = MakeGlare(0.45);

            public readonly ModelVisual3D Visual = new ModelVisual3D(), Mirror = new ModelVisual3D();
            public readonly DiffuseMaterial Front = new DiffuseMaterial(), Spine = new DiffuseMaterial(), Back = new DiffuseMaterial(), Edge = new DiffuseMaterial();
            private readonly DiffuseMaterial frameMat, glareMat = new DiffuseMaterial();
            private readonly GeometryModel3D front, back, spine, band, bevel, frame, glare;
            private readonly Model3DGroup ext = new Model3DGroup();
            private readonly List<DiffuseMaterial> extMats = new List<DiffuseMaterial>();
            public bool External;
            private readonly SolidColorBrush frameBrush = new SolidColorBrush(Color.FromRgb(0xF3, 0xF5, 0xFB));
            public readonly ScaleTransform3D Scale = new ScaleTransform3D(1, 1, 1);
            public readonly TranslateTransform3D Move = new TranslateTransform3D();
            public readonly AxisAngleRotation3D Rot = new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0);
            public double W = 1, H = 1.40, D = 0.10, SideDim = 1;
            public int Index = -1;
            public object Item;
            public Color? Glow;
            private string styleKey;
            private double lastLight = -1, lastFrame = -1;

            public Box()
            {
                // BackMaterial = same side: in the mirrored view the face direction flips
                front = new GeometryModel3D { Material = Front, BackMaterial = Front };
                back = new GeometryModel3D { Material = Back, BackMaterial = Back };
                spine = new GeometryModel3D { Material = Spine, BackMaterial = Spine };
                band = new GeometryModel3D { Material = Edge, BackMaterial = Edge };
                bevel = new GeometryModel3D { Material = Edge, BackMaterial = Edge };
                frameMat = new DiffuseMaterial(frameBrush);
                frame = new GeometryModel3D();
                glare = new GeometryModel3D { Material = glareMat, BackMaterial = glareMat };
                var group = new Model3DGroup();
                group.Children.Add(frame);
                group.Children.Add(back); group.Children.Add(band); group.Children.Add(spine); group.Children.Add(bevel); group.Children.Add(front);
                group.Children.Add(glare);
                group.Children.Add(ext);
                group.Transform = new Transform3DGroup { Children = { Scale, new RotateTransform3D(Rot), Move } };
                Visual.Content = group;
                Mirror.Content = group; // same models, just hung differently
            }

            public void ApplyStyle(CaseStyle st)
            {
                if (styleKey == st.Key) return;
                styleKey = st.Key;
                External = false;
                ext.Children.Clear(); extMats.Clear();
                var m = CaseModel.For(st);
                W = m.W; H = m.H; D = m.D;
                front.Geometry = m.Front; back.Geometry = m.Back; spine.Geometry = m.Spine; band.Geometry = m.Band;
                bevel.Geometry = m.Bevel; frame.Geometry = m.Frame; glare.Geometry = m.Glare;
                Back.Brush = Textures.Solid(Textures.Darker(st.Body, 0.62));
                Edge.Brush = Textures.Solid(st.Form == CaseForm.Cart ? Textures.Darker(st.Body, 0.9) : Textures.Darker(st.Body, 0.75));
                glareMat.Brush = st.Gloss >= 0.9 ? GlossyGlare : MatteGlare;
            }

            /// <summary>Real 3D model (glTF) instead of the computed shape; the label gets the cover.</summary>
            public void ApplyExternal(ExternalModel m, string key)
            {
                if (styleKey == "ext:" + key) return;
                styleKey = "ext:" + key;
                External = true;
                W = m.W; H = m.H; D = m.D;
                front.Geometry = back.Geometry = spine.Geometry = band.Geometry = bevel.Geometry = frame.Geometry = glare.Geometry = null;
                ext.Children.Clear(); extMats.Clear();
                foreach (var p in m.Parts)
                {
                    if (p.IsLabel) { ext.Children.Add(new GeometryModel3D(p.Mesh, Front) { BackMaterial = Front }); continue; }
                    var d = new DiffuseMaterial(p.Brush);
                    extMats.Add(d);
                    Material mat = d;
                    if (m.Gloss > 0.01)
                    {
                        var mg = new MaterialGroup();
                        mg.Children.Add(d);
                        mg.Children.Add(new SpecularMaterial(Textures.Solid(Color.FromArgb((byte)(255 * Math.Min(1, m.Gloss)), 255, 255, 255)), 40));
                        mat = mg;
                    }
                    ext.Children.Add(new GeometryModel3D(p.Mesh, mat) { BackMaterial = d });
                }
                lastLight = -1;
            }

            public void SetLight(double l)
            {
                if (Math.Abs(l - lastLight) < 0.01) return;
                lastLight = l;
                var v = (byte)(255 * Math.Max(0, Math.Min(1, l)));
                var c = Color.FromRgb(v, v, v);
                Front.Color = c; Front.AmbientColor = c;
                Spine.Color = c; Spine.AmbientColor = c;
                Back.Color = c; Back.AmbientColor = c;
                Edge.Color = c; Edge.AmbientColor = c;
                foreach (var d in extMats) { d.Color = c; d.AmbientColor = c; }
            }

            public void SetFrame(double o)
            {
                if (Math.Abs(o - lastFrame) < 0.01) return;
                lastFrame = o;
                if (External) return;
                o = 0; // 2.0: no white selection frame any more (the case is highlighted by size, light and glow)
                frame.Material = o < 0.02 ? null : frameMat;
                frame.BackMaterial = frame.Material;
                frameBrush.Opacity = o * 0.85;
            }

            private static Brush MakeGlare(double k)
            {
                // slanted gloss streak like on a plastic case (modules more matte)
                var b = new LinearGradientBrush { StartPoint = new Point(0, 0.15), EndPoint = new Point(1, 0.85) };
                b.GradientStops.Add(new GradientStop(Tokens.White(0), 0.0));
                b.GradientStops.Add(new GradientStop(Tokens.White(0), 0.30));
                b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(30 * k), 255, 255, 255), 0.42));
                b.GradientStops.Add(new GradientStop(Tokens.White(0), 0.56));
                b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(12 * k), 255, 255, 255), 0.80));
                b.GradientStops.Add(new GradientStop(Tokens.White(0), 1.0));
                b.Freeze();
                return b;
            }
        }

        internal static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }
    }

    /// <summary>
    /// Keeps the active tab in the top bar visible and centred (important with many console tabs), with smooth scrolling.
    /// </summary>
    internal class TabFollower
    {
        private ScrollViewer sv;
        private ItemsControl items;
        private INotifyPropertyChanged vm;
        private readonly DispatcherTimer anim = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        private double from, to, t;

        public static TabFollower Attach(Control main, INotifyPropertyChanged vm)
        {
            try
            {
                var sel = main.Template?.FindName("PART_FilterPresetSelector", main) as Control;
                if (sel == null || vm == null) return null;
                var f = new TabFollower { vm = vm };
                f.items = ShelfControl.FindChild(sel, d => d is ItemsControl) as ItemsControl;
                f.sv = ShelfControl.FindChild(sel, d => d is ScrollViewer) as ScrollViewer;
                if (f.items == null || f.sv == null) return null;
                vm.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName == "ActiveFilterPreset")
                        sel.Dispatcher.BeginInvoke(new Action(f.Follow), DispatcherPriority.Loaded);
                };
                f.anim.Tick += (s, e) => f.Step();
                sel.Dispatcher.BeginInvoke(new Action(f.Follow), DispatcherPriority.ContextIdle);
                return f;
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Tab bar"); return null; }
        }

        private void Follow()
        {
            try
            {
                var active = vm.GetType().GetProperty("ActiveFilterPreset")?.GetValue(vm) as FilterPreset;
                if (active == null || sv.ExtentWidth <= sv.ViewportWidth + 1) return;
                FrameworkElement c = null;
                foreach (var it in items.Items)
                {
                    if ((it as FilterPreset)?.Id == active.Id) { c = items.ItemContainerGenerator.ContainerFromItem(it) as FrameworkElement; break; }
                }
                if (c == null) return;
                var p = c.TransformToAncestor(sv).Transform(new Point(0, 0));
                var goal = sv.HorizontalOffset + p.X + c.ActualWidth / 2 - sv.ViewportWidth / 2;
                goal = Math.Max(0, Math.Min(sv.ExtentWidth - sv.ViewportWidth, goal));
                from = sv.HorizontalOffset; to = goal; t = 0;
                anim.Start();
            }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "Follow tab bar"); }
        }

        private void Step()
        {
            t = Math.Min(1, t + 0.09);
            var e = 1 - Math.Pow(1 - t, 3);
            sv.ScrollToHorizontalOffset(from + (to - from) * e);
            if (t >= 1) anim.Stop();
        }
    }
}
