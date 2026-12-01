using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ConsoleHub
{
    /// <summary>
    /// 4.0 S5h (IDEAS): controller test page in the Dev tab. Shows every button, both sticks and both triggers of the first
    /// connected XInput pad live (direct XInput read, ~30 Hz). All pad input is swallowed here; hold Ⓑ for 1 s to close
    /// (goes back to Settings, one level).
    /// </summary>
    internal static class ControllerTest
    {
        private static DispatcherTimer timer;
        private static readonly Dictionary<ushort, Border> keys = new Dictionary<ushort, Border>();
        private static Ellipse dotL, dotR, ringL, ringR;
        private static Border trigL, trigR;
        private static TextBlock status, raw;
        private static DateTime bSince = DateTime.MaxValue;
        private const double StickR = 70;

        public static void Open()
        {
            keys.Clear();
            var root = new Grid { Background = Tokens.Brush(Tokens.Base) };
            var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            col.Children.Add(HubOverlay.T(L.T("Controller test"), 54, HubOverlay.TextBrush, HubOverlay.Display, FontWeights.ExtraBold));
            status = HubOverlay.T("", 21, HubOverlay.DimBrush); status.Margin = new Thickness(2, 8, 0, 40);
            col.Children.Add(status);

            // triggers + shoulder buttons
            var top = new Grid { Margin = new Thickness(0, 0, 0, 28) };
            top.ColumnDefinitions.Add(new ColumnDefinition()); top.ColumnDefinitions.Add(new ColumnDefinition());
            var left = Row(Trigger("LT", out trigL), Key("LB", Native.LB)); var right = Row(Key("RB", Native.RB), Trigger("RT", out trigR));
            right.HorizontalAlignment = HorizontalAlignment.Right; Grid.SetColumn(right, 1);
            top.Children.Add(left); top.Children.Add(right);
            col.Children.Add(top);

            // sticks, d-pad, middle buttons, face buttons
            var mid = new StackPanel { Orientation = Orientation.Horizontal };
            mid.Children.Add(Stick(out ringL, out dotL, "LS", Native.LTHUMB));
            mid.Children.Add(Cross(Key("▲", Native.DPAD_UP), Key("◀", Native.DPAD_LEFT), Key("▶", Native.DPAD_RIGHT), Key("▼", Native.DPAD_DOWN)));
            var centre = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(28, 0, 28, 0) };
            centre.Children.Add(Key("View", Native.BACK)); centre.Children.Add(Key("Menu", Native.START));
            mid.Children.Add(centre);
            mid.Children.Add(Cross(Key("Y", Native.Y), Key("X", Native.X), Key("B", Native.B), Key("A", Native.A)));
            mid.Children.Add(Stick(out ringR, out dotR, "RS", Native.RTHUMB));
            col.Children.Add(mid);

            raw = HubOverlay.T("", 17, HubOverlay.DimBrush); raw.Margin = new Thickness(2, 36, 0, 0); raw.FontFamily = new FontFamily("Consolas");
            col.Children.Add(raw);
            var hint = HubOverlay.T(L.T("Hold Ⓑ for 1 second to close"), 21, HubOverlay.TextBrush, null, FontWeights.SemiBold); hint.Margin = new Thickness(2, 30, 0, 0);
            col.Children.Add(hint);
            root.Children.Add(col);

            timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
            timer.Tick += (s, e) => Poll();
            root.Unloaded += (s, e) => timer?.Stop();
            bSince = DateTime.MaxValue;
            HubOverlay.ShowContent(root, OverlayLayout.Full, b => true, () => { timer?.Stop(); timer = null; });
            timer.Start();
        }

        private static void Poll()
        {
            Native.XINPUT_STATE st = default(Native.XINPUT_STATE); int slot = -1;
            for (int i = 0; i < 4 && slot < 0; i++) if (Native.GetPad(i, out var s)) { st = s; slot = i; }
            if (slot < 0) { status.Text = L.T("No controller connected"); return; }
            var g = st.Gamepad;
            status.Text = L.T($"Controller {slot + 1} connected");
            foreach (var kv in keys)
            {
                var on = (g.wButtons & kv.Key) != 0;
                kv.Value.Background = on ? HubOverlay.PillBrush : Tokens.Brush(Tokens.White(0x14));
                ((TextBlock)kv.Value.Child).Foreground = on ? HubOverlay.PillTextBrush : HubOverlay.TextBrush;
                ((TextBlock)kv.Value.Child).FontWeight = on ? FontWeights.Bold : FontWeights.Normal;   // 1.3-4: pressed is not colour alone
                kv.Value.BorderThickness = new Thickness(on ? 3 : 0); kv.Value.BorderBrush = HubOverlay.TextBrush;
            }
            Place(dotL, g.sThumbLX, g.sThumbLY); Place(dotR, g.sThumbRX, g.sThumbRY);
            trigL.Width = 4 + 116 * g.bLeftTrigger / 255.0; trigR.Width = 4 + 116 * g.bRightTrigger / 255.0;
            raw.Text = $"buttons 0x{g.wButtons:X4}   LS {g.sThumbLX,6} {g.sThumbLY,6}   RS {g.sThumbRX,6} {g.sThumbRY,6}   LT {g.bLeftTrigger,3}   RT {g.bRightTrigger,3}";
            // hold Ⓑ to leave (a short Ⓑ is just shown like every other button)
            if ((Gamepad.Logical(g.wButtons) & Native.B) != 0)   // 1.3-2: "hold Ⓑ" = the back button of the chosen layout
            {
                if (bSince == DateTime.MaxValue) bSince = DateTime.Now;
                else if ((DateTime.Now - bSince).TotalMilliseconds > 1000) { bSince = DateTime.MaxValue; timer.Stop(); HubOverlay.Close(); HubPanels.ReopenSettings(L.T("Controller test")); }
            }
            else bSince = DateTime.MaxValue;
        }

        private static void Place(Ellipse dot, short x, short y)
        {
            var t = (TranslateTransform)dot.RenderTransform;
            t.X = x / 32768.0 * (StickR - 14); t.Y = -y / 32768.0 * (StickR - 14);
        }

        private static Border Key(string text, ushort mask)
        {
            var b = new Border { MinWidth = 60, Height = 48, CornerRadius = new CornerRadius(24), Margin = new Thickness(5), Padding = new Thickness(14, 0, 14, 0),
                                 Child = new TextBlock { Text = text, FontSize = 19, FontWeight = FontWeights.Bold, FontFamily = HubOverlay.Ui, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            keys[mask] = b;
            return b;
        }

        private static StackPanel Row(params UIElement[] els)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var e in els) p.Children.Add(e);
            return p;
        }

        private static UIElement Trigger(string name, out Border fill)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 12, 0) };
            p.Children.Add(HubOverlay.T(name, 19, HubOverlay.DimBrush, null, FontWeights.Bold));
            var track = new Grid { Width = 120, Height = 12, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            track.Children.Add(new Border { CornerRadius = new CornerRadius(6), Background = Tokens.Brush(Tokens.White(0x1F)) });
            fill = new Border { CornerRadius = new CornerRadius(6), Background = HubOverlay.PillBrush, HorizontalAlignment = HorizontalAlignment.Left, Width = 4 };
            track.Children.Add(fill);
            p.Children.Add(track);
            return p;
        }

        private static UIElement Cross(UIElement up, UIElement left, UIElement right, UIElement down)
        {
            var g = new Grid { Margin = new Thickness(18, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };
            for (int i = 0; i < 3; i++) { g.RowDefinitions.Add(new RowDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition()); }
            Grid.SetColumn(up, 1); Grid.SetRow(left, 1); Grid.SetRow(right, 1); Grid.SetColumn(right, 2); Grid.SetRow(down, 2); Grid.SetColumn(down, 1);
            g.Children.Add(up); g.Children.Add(left); g.Children.Add(right); g.Children.Add(down);
            return g;
        }

        private static UIElement Stick(out Ellipse ring, out Ellipse dot, string name, ushort click)
        {
            var p = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 18, 0) };
            var g = new Grid { Width = StickR * 2, Height = StickR * 2 };
            ring = new Ellipse { Stroke = Tokens.Brush(Tokens.White(0x40)), StrokeThickness = 2, Fill = Tokens.Brush(Tokens.White(0x0A)) };
            dot = new Ellipse { Width = 28, Height = 28, Fill = HubOverlay.PillBrush, RenderTransform = new TranslateTransform() };
            g.Children.Add(ring); g.Children.Add(dot);
            p.Children.Add(g);
            var k = Key(name, click); k.HorizontalAlignment = HorizontalAlignment.Center; k.Margin = new Thickness(0, 12, 0, 0);
            p.Children.Add(k);
            return p;
        }
    }
}
