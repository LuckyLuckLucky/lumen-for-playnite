using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace ConsoleHub
{
    /// <summary>Actions triggered by the quick menu (implemented in the plugin).</summary>
    internal interface IQuickMenuHost
    {
        string RunningGameName { get; }
        bool AppSessionActive { get; }
        void CloseRunningGame();
        void OpenApp(string id);
        void DiscordToggleMute();
        void DiscordToggleDeafen();
        void BackToPlaynite();
        void SwitchToDesktopMode();
        void Sleep();
        void Restart();
        void Shutdown();
        void OpenHub(string what);
        void Screenshot();
        bool RunningGameHasAchievements { get; }
        void BackupNow();
    }

    /// <summary>Quick menu: side panel on the right, operable by controller (hold View+Menu), mouse or keyboard.</summary>
    internal class QuickMenu
    {
        public const string WindowTitle = "Konsolen-Hub Quick-Menü";   // 1.2: matched by HubOverlay/Diagnostics/smoke - keep the value
        private static CultureInfo De => HubOverlay.De;   // 4.0 S5c
        private readonly IQuickMenuHost host;
        private readonly SystemStats stats = new SystemStats();
        private Window win;
        private ScrollViewer scroll;
        private readonly List<Row> rows = new List<Row>();
        private int sel;
        private IntPtr prevForeground;
        private DispatcherTimer clockTimer;
        private TextBlock clock, date, cpuV, gpuV, tempV, ramV, padV, gameName;
        private Border gameCard;
        private Row volumeRow, brightnessRow, muteRow, closeGameRow, backRow, resumeRow, achRow, saveRow, randomRow, keysRow;
        private int volume = -1, brightness = -1;
        private Row armed; private DateTime armedUntil, armedAt;

        public bool IsOpen => win != null && win.IsVisible && !closing;
        public event Action Closed;

        public QuickMenu(IQuickMenuHost host) { this.host = host; }

        // ======================= Build =======================
        private class Row
        {
            public Border Root; public TextBlock Label, Value, Icon; public Border Bar; public Grid BarHost;
            public Action Invoke; public Action<int> Adjust; public bool Confirm; public string Text;
            public bool Visible => Root.Visibility == Visibility.Visible;
        }

        // 4.0 (S2): same palette as the hub overlays (Tokens)
        private static readonly Brush Text = HubOverlay.TextBrush;
        private static Brush TextDim => HubOverlay.DimBrush;   // 1.3-3: follows High contrast
        private static Brush Hair => HubOverlay.HairBrush;
        private static Brush RingBrush => HubOverlay.AccentRing;   // 1.4-5: follows the accent colour
        private static readonly Brush Accent = Tokens.Brush(Tokens.Pill);   // R7: neutral slider fill (owner: no accent tint)
        private static readonly Brush Warn = HubOverlay.WarnBrush;
        private static readonly FontFamily Ui = new FontFamily("Segoe UI Variable Text, Segoe UI");
        private static readonly FontFamily Display = new FontFamily("Segoe UI Variable Display, Segoe UI");
        private static readonly FontFamily Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

        private void Build()
        {
            win = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = false,
                ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, Title = WindowTitle,
                Width = SheetWidth, Height = SystemParameters.PrimaryScreenHeight, Left = SystemParameters.PrimaryScreenWidth - SheetWidth, Top = 0
            };
            var root = new Border
            {
                // 4.0 S3R/F8 (concept v2): sheet from the right edge that fades out of the game - no box, border or shadow
                Background = HubOverlay.SheetBrush(true), Padding = new Thickness(SheetWidth * 0.3, 44, 56, 30),
                RenderTransform = new TranslateTransform(60, 0), Opacity = 0
            };
            // 4.0 (P01): cache the panel including its shadow as an image - fading in/out and moving do not redraw the shadow
            root.CacheMode = new BitmapCache { EnableClearType = true, SnapsToDevicePixels = true };
            win.Content = root;

            var dock = new DockPanel();
            root.Child = dock;

            // header: time + date
            var head = new StackPanel { Margin = new Thickness(4, 0, 0, 18) };
            clock = T("", 52, Text, Display); clock.FontWeight = FontWeights.SemiBold;
            date = T("", Tokens.TypeSmall, TextDim);
            head.Children.Add(clock); head.Children.Add(date);
            DockPanel.SetDock(head, Dock.Top); dock.Children.Add(head);

            // footer: control hints
            var foot = Hints.Bar(L.T("Ⓐ Select   ◀ ▶ Change   Ⓑ Close"));
            foot.Margin = new Thickness(0, 14, 0, 0);
            DockPanel.SetDock(foot, Dock.Bottom); dock.Children.Add(foot);

            scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
            // 4.0 S5g: wheel moves the selection (hover paused briefly so rows sliding under the pointer don't steal it)
            scroll.PreviewMouseWheel += (s, e) => { e.Handled = true; wheelAt = DateTime.Now; Move(e.Delta < 0 ? 1 : -1); };
            var list = new StackPanel();
            scroll.Content = list;
            dock.Children.Add(scroll);

            // running game
            gameCard = new Border { Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(0, 0, 0, 16) };   // F8: no card box
            var gsp = new StackPanel();
            gsp.Children.Add(T(L.T("NOW PLAYING"), Tokens.TypeCaption, TextDim));
            gameName = T("", Tokens.TypeTitle, Text, Display); gameName.FontWeight = FontWeights.SemiBold; gameName.TextTrimming = TextTrimming.CharacterEllipsis;
            gsp.Children.Add(gameName);
            gameCard.Child = gsp;
            list.Children.Add(gameCard);
            resumeRow = AddRow(list, "\uE768", L.T("Resume"), () => Close(true));
            achRow = AddRow(list, "\uE735", L.T("Achievements for this game"), () => { Close(false); host.OpenHub("gameach"); });
            saveRow = AddRow(list, "\uE74E", L.T("Back up save now"), () => { host.BackupNow(); Close(true); });
            keysRow = AddRow(list, "\uE765", L.T("Controller shortcuts"), () => { Close(false); host.OpenHub("hotkeys"); });   // 1.5-2 legend
            closeGameRow = AddRow(list, "", L.T("Quit game"), () => { host.CloseRunningGame(); Close(false); }, confirm: true);
            backRow = AddRow(list, "", L.T("Back to Playnite"), () => { host.BackToPlaynite(); Close(false); });
            AddRow(list, "\uE722", L.T("Screenshot"), () => { Close(true); host.Screenshot(); });

            // system values
            var statGrid = new UniformGrid { Columns = 5, Margin = new Thickness(0, 6, 0, 14) };
            statGrid.Children.Add(Stat("CPU", out cpuV)); statGrid.Children.Add(Stat("GPU", out gpuV));
            statGrid.Children.Add(Stat("GPU °C", out tempV)); statGrid.Children.Add(Stat("RAM", out ramV)); statGrid.Children.Add(Stat("Pad", out padV));
            list.Children.Add(statGrid);

            list.Children.Add(Section(L.T("Sound & picture")));
            volumeRow = AddSlider(list, "", L.T("Volume"), d => { if (volume < 0) volume = AudioVolume.Get(); if (volume < 0) return; volume = Clamp(volume + d);   // 1.2: unknown volume (-1) must not jump to 4 %
                AudioVolume.Set(volume); if (volume > 0 && AudioVolume.GetMute()) AudioVolume.SetMute(false); Refresh(); });
            muteRow = AddRow(list, "", L.T("Mute"), () => { AudioVolume.SetMute(!AudioVolume.GetMute()); Refresh(); });
            brightnessRow = AddSlider(list, "", L.T("Brightness"), d => { brightness = Clamp(brightness + d); ApplyBrightness(); Refresh(); });

            list.Children.Add(Section("Lumen"));
            randomRow = AddRow(list, "", L.T("Random game"), () => { Close(false); host.OpenHub("random"); });   // S5: selects only, never starts
            AddRow(list, "\uE735", L.T("Achievements"), () => { Close(false); host.OpenHub("ach"); });
            AddRow(list, "\uE9D2", L.T("Stats & year in review"), () => { Close(false); host.OpenHub("stats"); });
            AddRow(list, "\uE77B", L.T("Switch profile"), () => { Close(false); host.OpenHub("profile"); });
            AddRow(list, "\uE713", L.T("Settings"), () => { Close(false); host.OpenHub("settings"); });
            AddRow(list, "\uE9D9", L.T("Status"), () => { Close(false); host.OpenHub("status"); });

            list.Children.Add(Section(L.T("Apps & Discord")));
            AddRow(list, "", L.T("Browser"), () => { Close(false); host.OpenApp("browser"); });
            AddRow(list, "", L.T("YouTube"), () => { Close(false); host.OpenApp("youtube"); });
            AddRow(list, "", L.T("Open Discord"), () => { Close(false); host.OpenApp("discord"); });
            AddRow(list, "", L.T("Discord: mic on/off"), () => host.DiscordToggleMute());
            AddRow(list, "", L.T("Discord: sound on/off"), () => host.DiscordToggleDeafen());

            list.Children.Add(Section(L.T("System")));
            AddRow(list, "", L.T("Sleep"), () => { Close(false); host.Sleep(); }, confirm: true);
            AddRow(list, "", L.T("Restart"), () => host.Restart(), confirm: true);
            AddRow(list, "", L.T("Shut down"), () => host.Shutdown(), confirm: true);
            AddRow(list, "", L.T("Playnite desktop mode"), () => { Close(false); host.SwitchToDesktopMode(); });

            win.PreviewKeyDown += OnKey;
            // 3.2: Alt+F4 must not destroy the menu (otherwise it is dead until restart and the game stays paused)
            win.Closing += (s, e) =>
            {
                if (HubOverlay.Exiting || Application.Current == null || Application.Current.Dispatcher.HasShutdownStarted) return;
                e.Cancel = true; if (IsOpen) Close(true);
            };
            // focus loss closes the menu only if it has been open a while (focus jumps briefly on opening)
            win.Deactivated += (s, e) =>
            {
                if (!IsOpen || closing || (DateTime.Now - openedAt).TotalMilliseconds < 1500) return;
                ConsoleHubPlugin.Log.Info("Quick menu: focus lost -> closing");
                Close(false);
            };
            clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            clockTimer.Tick += (s, e) => Refresh();
        }

        private bool closing; private int closeGen;
        private DateTime openedAt;

        private static int Clamp(int v) => Math.Max(0, Math.Min(100, v));

        private static TextBlock T(string s, double size, Brush fg, FontFamily f = null) =>
            new TextBlock { Text = s, FontSize = Tokens.Font(size), Foreground = fg, FontFamily = f ?? Ui };   // 1.3-1

        private static FrameworkElement Section(string s)
        {
            var t = T(s.ToUpper(De), Tokens.TypeCaption, TextDim); t.Margin = new Thickness(6, 16, 0, 8); t.FontWeight = FontWeights.SemiBold;
            return t;
        }

        private static FrameworkElement Stat(string label, out TextBlock value)
        {
            var b = new Border { Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(6, 6, 6, 6) };   // F8: plain numbers, no boxes
            var sp = new StackPanel();
            sp.Children.Add(T(label, Tokens.TypeCaption, TextDim));
            value = T("–", Tokens.TypeBody, Text, Display); value.FontWeight = FontWeights.SemiBold;
            sp.Children.Add(value);
            b.Child = sp;
            return b;
        }

        private Row MakeRow(Panel parent, string icon, string text)
        {
            var r = new Row { Text = text };
            r.Root = new Border { CornerRadius = new CornerRadius(Tokens.RadiusRow), Padding = new Thickness(18, 12, 18, 12), Margin = new Thickness(0, 0, 0, 4), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var ic = T(icon, Tokens.TypeBody, Text, Icons); ic.VerticalAlignment = VerticalAlignment.Center; r.Icon = ic;
            r.Label = T(text, Tokens.TypeBody, Text); r.Label.VerticalAlignment = VerticalAlignment.Center; r.Label.FontWeight = FontWeights.SemiBold;
            r.Value = T("", Tokens.TypeSmall, TextDim); r.Value.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(r.Label, 1); Grid.SetColumn(r.Value, 2);
            g.Children.Add(ic); g.Children.Add(r.Label); g.Children.Add(r.Value);
            r.Root.Child = g;
            var idx = rows.Count;
            r.Root.MouseEnter += (s, e) => { if ((DateTime.Now - wheelAt).TotalMilliseconds > 300) Select(rows.IndexOf(r)); };
            r.Root.MouseLeftButtonUp += (s, e) => { Select(rows.IndexOf(r)); if (r.Adjust == null) Activate(r); };
            parent.Children.Add(r.Root);
            rows.Add(r);
            return r;
        }

        private Row AddRow(Panel parent, string icon, string text, Action a, bool confirm = false)
        {
            var r = MakeRow(parent, icon, text); r.Invoke = a; r.Confirm = confirm; return r;
        }

        private Row AddSlider(Panel parent, string icon, string text, Action<int> adjust)
        {
            var r = MakeRow(parent, icon, text);
            r.Adjust = adjust;
            var grid = (Grid)r.Root.Child;
            grid.RowDefinitions.Add(new RowDefinition()); grid.RowDefinitions.Add(new RowDefinition());
            r.BarHost = new Grid { Height = 8, Margin = new Thickness(0, 10, 0, 2), Background = Hair, Cursor = Cursors.Hand };
            r.Bar = new Border { CornerRadius = new CornerRadius(Tokens.RadiusXS), Background = Accent, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            r.BarHost.Children.Add(r.Bar);
            r.BarHost.Clip = null;
            Grid.SetRow(r.BarHost, 1); Grid.SetColumn(r.BarHost, 1); Grid.SetColumnSpan(r.BarHost, 2);
            grid.Children.Add(r.BarHost);
            r.BarHost.MouseLeftButtonDown += (s, e) =>
            {
                var pct = (int)(e.GetPosition(r.BarHost).X / r.BarHost.ActualWidth * 100);
                if (r == volumeRow) { volume = Clamp(pct); AudioVolume.Set(volume); }
                else { brightness = Clamp(pct); ApplyBrightness(); }
                Refresh();
            };
            return r;
        }

        // ======================= Show/close =======================
        public void Toggle()
        {
            if (IsOpen) Close(true); else Open();
        }

        public void Open()
        {
            if (win == null) Build();
            closeGen++; closing = false;
            if (!win.IsVisible) prevForeground = Native.GetForegroundWindow();
            volume = AudioVolume.Get();
            // N11: DDC/CI brightness read takes 50-500 ms (can hang on TVs) - read in the background, the row appears when known
            brightnessRow.Root.Visibility = brightness >= 0 ? Visibility.Visible : Visibility.Collapsed;
            System.Threading.Tasks.Task.Run(() =>
            {
                var b = Native.GetBrightness();
                win?.Dispatcher.BeginInvoke(new Action(() => { brightness = b; brightnessRow.Root.Visibility = b >= 0 ? Visibility.Visible : Visibility.Collapsed; Refresh(); }));
            });
            var game = host.RunningGameName;
            gameCard.Visibility = closeGameRow.Root.Visibility = resumeRow.Root.Visibility = saveRow.Root.Visibility = keysRow.Root.Visibility = game != null ? Visibility.Visible : Visibility.Collapsed;
            randomRow.Root.Visibility = game == null && !host.AppSessionActive && !Worlds.InMenu ? Visibility.Visible : Visibility.Collapsed;
            achRow.Root.Visibility = game != null && host.RunningGameHasAchievements ? Visibility.Visible : Visibility.Collapsed;
            backRow.Root.Visibility = (game != null || host.AppSessionActive) ? Visibility.Visible : Visibility.Collapsed;
            gameName.Text = game ?? "";
            armed = null;
            stats.Start();
            Refresh();
            // 4.0 (S3.3): same scale factor as the hub overlays (1.0 at 1080p)
            var k = HubOverlay.UiScale; var rootB = (Border)win.Content;
            rootB.LayoutTransform = k == 1.0 ? Transform.Identity : new ScaleTransform(k, k);
            win.Width = SheetWidth * k;
            win.Height = SystemParameters.PrimaryScreenHeight; win.Left = SystemParameters.PrimaryScreenWidth - win.Width; win.Top = 0;
            // 4.0 (X2): "always on top" only above games/apps - otherwise task manager & dialogs stay reachable
            win.Topmost = HubOverlay.GameRunning() || host.AppSessionActive;
            openedAt = DateTime.Now;
            win.Show();
            ConsoleHubPlugin.Log.Info("Quick menu opened");
            var helper = new System.Windows.Interop.WindowInteropHelper(win);
            Native.ForceForeground(helper.Handle);
            win.Activate();
            sel = -1; Select(FirstVisible());
            var root = (Border)win.Content;
            root.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, Tokens.MotionFast));
            ((TranslateTransform)root.RenderTransform).BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(60, 0, Tokens.MotionStd) { EasingFunction = Tokens.EaseOut });
            clockTimer.Start();
        }

        // N11: brightness writes go to a background thread; only the newest value is sent (holding ◀ ▶ queued many slow DDC/CI calls)
        private int brightnessWanted = -1, brightnessBusy;
        private void ApplyBrightness()
        {
            brightnessWanted = brightness;
            if (System.Threading.Interlocked.Exchange(ref brightnessBusy, 1) == 1) return;
            System.Threading.Tasks.Task.Run(() =>
            {
                try { int sent = -2; while (sent != brightnessWanted) { sent = brightnessWanted; Native.SetBrightness(sent); } }
                finally { System.Threading.Interlocked.Exchange(ref brightnessBusy, 0); }
            });
        }

        public void Close(bool restoreFocus)
        {
            if (win == null || !win.IsVisible || closing) return;
            closing = true;
            clockTimer.Stop(); stats.Stop();
            var root = (Border)win.Content;
            var gen = ++closeGen;
            var a = new DoubleAnimation(0, Tokens.MotionFast);
            a.Completed += (s, e) =>
            {
                if (gen != closeGen) return;
                win.Hide();
                closing = false;
                // 1.2.1: with a game running always back to the game (prevForeground may be Playnite or a hub window -> "is running" screen)
                var target = HubOverlay.GameRunning() ? HubOverlay.GameFocusTarget(prevForeground) : prevForeground;
                if (restoreFocus && target != IntPtr.Zero) Native.ForceForeground(target);
            };
            root.BeginAnimation(UIElement.OpacityProperty, a);
            ((TranslateTransform)root.RenderTransform).BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(50, Tokens.MotionFast) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } });
            Closed?.Invoke();
        }

        // ======================= Input =======================
        private DateTime lastPad = DateTime.MinValue;
        public void PadInput(PadButton b) { lastPad = DateTime.Now; Pad(b); }

        public void Pad(PadButton b)
        {
            if (!IsOpen) return;
            switch (b)
            {
                case PadButton.Up: Move(-1); break;
                case PadButton.Down: Move(1); break;
                case PadButton.Left: rows[sel].Adjust?.Invoke(-5); break;
                case PadButton.Right: rows[sel].Adjust?.Invoke(5); break;
                case PadButton.A: Activate(rows[sel]); break;
                case PadButton.B: case PadButton.Back: case PadButton.Start: Close(true); break;
                case PadButton.LB: rows[sel].Adjust?.Invoke(-20); break;
                case PadButton.RB: rows[sel].Adjust?.Invoke(20); break;
            }
        }

        private void OnKey(object s, KeyEventArgs e)
        {
            if ((DateTime.Now - lastPad).TotalSeconds < 1.5 || Gamepad.AnyDownNow()) { e.Handled = true; return; } // echo of the controller input (4.0: also when the pad poll hasn't seen the press yet)
            if (e.IsRepeat && e.Key != Key.Up && e.Key != Key.Down && e.Key != Key.Left && e.Key != Key.Right) { e.Handled = true; return; }   // R7: held Enter/Esc must not repeat
            switch (e.Key)
            {
                case Key.Up: Pad(PadButton.Up); break;
                case Key.Down: Pad(PadButton.Down); break;
                case Key.Left: Pad(PadButton.Left); break;
                case Key.Right: Pad(PadButton.Right); break;
                case Key.Enter: case Key.Space: Pad(PadButton.A); break;
                case Key.Escape: case Key.Back: Pad(PadButton.B); break;
                default: return;
            }
            e.Handled = true;
        }

        private int FirstVisible() { for (int i = 0; i < rows.Count; i++) if (rows[i].Visible) return i; return 0; }

        private DateTime wheelAt;
        private void Move(int d)
        {
            var i = sel;
            do { i += d; } while (i >= 0 && i < rows.Count && !rows[i].Visible);
            if (i >= 0 && i < rows.Count) Select(i); else HubOverlay.Edge();   // 4.0 S5g: end-of-list bump
        }

        private void Select(int i)
        {
            if (i < 0 || i >= rows.Count) return;
            if (sel >= 0 && sel < rows.Count) Paint(rows[sel], false);
            sel = i;
            Paint(rows[sel], true);
            rows[sel].Root.BringIntoView();
            if (armed != null && armed != rows[sel]) Disarm();
        }

        /// <summary>4.0 S3R/F8: focus = solid light pill with dark ink (same as every Lumen list); armed = warning colour.</summary>
        private void Paint(Row r, bool f)
        {
            r.Root.Background = f ? PillBg : Brushes.Transparent;
            if (Tokens.RingScale > 1) { r.Root.BorderThickness = new Thickness(3); r.Root.BorderBrush = f ? RingBrush : Brushes.Transparent; }   // 1.3-3 large focus ring
            r.Label.Foreground = armed == r ? (f ? WarnOnPill : Warn) : (f ? PillInk : Text);
            if (r.Icon != null) r.Icon.Foreground = f ? PillInk : Text;
            if (r.Value != null) r.Value.Foreground = f ? PillInkDim : TextDim;
            if (r.BarHost != null) { r.BarHost.Background = f ? PillTrack : Hair; r.Bar.Background = f ? PillInk : Accent; }
            AutomationProperties.SetName(r.Label, string.IsNullOrEmpty(r.Value?.Text) ? r.Label.Text : r.Label.Text + ", " + r.Value.Text);   // 1.3-8 Narrator / UI Automation
        }
        private const double SheetWidth = 900;
        private static Brush PillInkDim => HubOverlay.PillDimBrush;   // 1.3-3: follows High contrast
        private static readonly Brush PillBg = Tokens.Brush(Tokens.Pill), PillInk = Tokens.Brush(Tokens.PillText),
                                      WarnOnPill = Tokens.Brush(Tokens.WarningOnPill), PillTrack = Tokens.Brush(Tokens.Alpha(Tokens.PillText, 0x30));

        private void Activate(Row r)
        {
            if (r.Invoke == null) return;
            if (r.Confirm && armed == r && DateTime.Now < armedAt.AddMilliseconds(300)) return;   // 1.3-5: a double-tap / bounce never confirms
            if (r.Confirm && (armed != r || DateTime.Now > armedUntil))
            {
                Disarm();
                armed = r; armedAt = DateTime.Now; armedUntil = DateTime.Now.AddSeconds(4);
                r.Label.Text = r.Text + L.T(" – press Ⓐ again to confirm");
                Paint(r, rows.IndexOf(r) == sel);
                return;
            }
            Disarm();
            PressFx.Pulse(r.Root, 0.95);
            try { r.Invoke(); } catch (Exception e) { ConsoleHubPlugin.Log.Error(e, "Quick menu action failed"); }
        }

        private void Disarm()
        {
            if (armed == null) return;
            var was = armed; armed.Label.Text = armed.Text; armed = null; Paint(was, rows.IndexOf(was) == sel);
        }

        private void Refresh()
        {
            if (win == null) return;
            var now = DateTime.Now;
            clock.Text = Tokens.Clock(now);
            date.Text = now.ToString("dddd, d. MMMM", De);
            cpuV.Text = stats.Cpu.HasValue ? $"{stats.Cpu:0}%" : "–";
            gpuV.Text = stats.Gpu.HasValue ? $"{stats.Gpu:0}%" : "–";
            tempV.Text = stats.GpuTemp.HasValue ? $"{stats.GpuTemp:0}°" : "–";
            ramV.Text = stats.Ram.HasValue ? $"{stats.Ram:0}%" : "–";
            var bat = Gamepad.Battery(out var wired);
            padV.Text = bat == null ? "–" : bat < 0 ? "✓" : new[] { L.T("empty"), "25%", "60%", L.T("full") }[Math.Min(3, bat.Value)];
            var muted = AudioVolume.GetMute();
            volumeRow.Value.Text = volume < 0 ? "–" : muted ? L.T("muted") : volume + "%";
            muteRow.Label.Text = muted ? L.T("Unmute") : L.T("Mute");
            if (volume >= 0) SetBar(volumeRow, muted ? 0 : volume);
            if (brightness >= 0) { brightnessRow.Value.Text = brightness + "%"; SetBar(brightnessRow, brightness); }
            if (armed != null && DateTime.Now > armedUntil) Disarm();
        }

        private static void SetBar(Row r, int pct)
        {
            var w = r.BarHost.ActualWidth > 0 ? r.BarHost.ActualWidth : 440;
            r.Bar.Width = w * pct / 100.0;
        }
    }
}
