using System;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace ConsoleHub
{
    /// <summary>
    /// 4.0 S3R/R1: real keyboard navigation for Lumen's screens.
    /// The hub window (main menu, console select) is shown without taking keyboard focus (it is owned by Playnite and only
    /// activated in some paths), so arrow/Enter/Esc keys landed in Playnite's hidden game list and nothing visible moved.
    /// This hook sees every key before Playnite does and
    ///   - while the hub is shown and the focus is in Playnite's main window: forwards the key to the hub (same mapping as HubOverlay.OnKey);
    ///   - on the shelf (focus in Playnite's game list, details closed): Esc/Backspace = Ⓑ = one level back (Worlds.Back).
    /// Only genuine keyboard events are handled: Playnite's controller echoes arrive as GameControllerInputEventArgs and are skipped,
    /// plus the existing 1.5 s echo guard (HubOverlay.IsPadEcho).
    /// </summary>
    internal static class KeyboardNav
    {
        /// <summary>True while keys must go to someone else (game running, quick menu open).</summary>
        internal static Func<bool> Blocked = () => false;
        private static bool hooked;

        internal static void Start()
        {
            if (hooked) return; hooked = true;
            try { InputManager.Current.PreProcessInput += OnPreProcessInput; }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "KeyboardNav: PreProcessInput"); }
            // debug only: who moves the keyboard focus (focus/keyboard regressions)
            EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((s, e) =>
            {
                if (!Diagnostics.Enabled || s != e.NewFocus) return;
                var d = e.NewFocus as DependencyObject;
                var st = new System.Diagnostics.StackTrace(2, false).GetFrames();
                var who = string.Join(" < ", (st ?? new System.Diagnostics.StackFrame[0]).Select(f => f.GetMethod()).Where(mm => mm?.DeclaringType?.Namespace == "ConsoleHub").Select(mm => mm.DeclaringType.Name + "." + mm.Name).Take(4));
                ConsoleHubPlugin.Log.Info($"Focus -> {e.NewFocus?.GetType().Name} '{(e.NewFocus as FrameworkElement)?.Name}' in {(d == null ? "-" : Window.GetWindow(d)?.GetType().Name)} by [{who}]");
            }), true);
        }

        private static void OnPreProcessInput(object sender, PreProcessInputEventArgs e)
        {
            try
            {
                if (e.StagingItem.Input is MouseButtonEventArgs m) { OnMouse(e, m); return; }
                var k = e.StagingItem.Input as KeyEventArgs;
                if (k == null || k.GetType() != typeof(KeyEventArgs)) return;          // controller echoes are a subclass
                if (k.RoutedEvent != Keyboard.PreviewKeyDownEvent || k.IsRepeat && k.Key != Key.Left && k.Key != Key.Right && k.Key != Key.Up && k.Key != Key.Down) return;
                var pw = HubOverlay.PlayniteWindow();
                var focused = Keyboard.FocusedElement as DependencyObject;
                var b = HubOverlay.KeyToPad(k.Key);
                if (b == null) return;
                if (Blocked()) return;
                if (pw == null || !pw.IsActive) return;
                if (focused != null && Window.GetWindow(focused) != pw) return;         // hub/quick-menu windows handle their own keys

                if (HubOverlay.IsOpen)
                {
                    e.Cancel();
                    HubOverlay.KeyboardInput(b.Value);
                    return;
                }
                if (b == PadButton.B && InGameList(focused))
                {
                    if (HubOverlay.IsPadEcho()) return;
                    e.Cancel();
                    ConsoleHubPlugin.Log.Info("Keyboard: back from shelf");
                    HubOverlay.SwallowKey = k.Key; HubOverlay.SwallowUntil = DateTime.Now.AddMilliseconds(400);   // the same press reaches the new hub window once more
                    Worlds.Back();
                }
            }
            catch (Exception ex) { ConsoleHubPlugin.Log.Warn(ex, "KeyboardNav"); }
        }

        /// <summary>Mouse back button (XButton1) or right-click on the shelf = one level back (the hub has its own right-click = back).</summary>
        private static void OnMouse(PreProcessInputEventArgs e, MouseButtonEventArgs m)
        {
            if (m.RoutedEvent != Mouse.PreviewMouseDownEvent) return;
            if (m.ChangedButton != MouseButton.XButton1 && m.ChangedButton != MouseButton.Right) return;
            if (Blocked()) return;
            if (HubOverlay.IsOpen)
            {
                if (m.ChangedButton == MouseButton.XButton1) { e.Cancel(); HubOverlay.KeyboardInput(PadButton.B); }   // right-click is handled by the hub itself
                return;
            }
            var pw = HubOverlay.PlayniteWindow();
            if (pw == null || !pw.IsActive) return;
            if (!InGameList(Keyboard.FocusedElement as DependencyObject)) return;   // details/filters open: leave the mouse to Playnite
            e.Cancel();
            ConsoleHubPlugin.Log.Info("Mouse: back from shelf (" + m.ChangedButton + ")");
            Worlds.Back();
        }

        private static bool InGameList(DependencyObject d)
        {
            for (var i = 0; d != null && i < 60; i++)
            {
                if (d is FrameworkElement fe && fe.Name == "PART_ListGameItems") return true;
                if (d is FrameworkElement de && de.Name == "PART_ElemGameDetails") return false;
                d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }
    }
}
