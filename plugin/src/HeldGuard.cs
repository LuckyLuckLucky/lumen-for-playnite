using System;
using System.Windows.Input;

namespace ConsoleHub
{
    /// <summary>
    /// 1.3-10 (RL A1): held-button carry-over. When control returns to Playnite (hub overlay or quick menu closed, game exited) a
    /// button can still be down - the press that closed the overlay or quit the game. Playnite reads its controller itself and would
    /// take that held button as a new press (Ⓐ = start the selected game again). Lumen remembers which buttons are down at that moment
    /// and cancels Playnite's controller input for exactly those buttons until they are released (at most 10 s).
    /// Lumen's own pad loop already ignores held buttons (edge detection on its previous state); the 1.5 s echo window stays for key echoes.
    /// </summary>
    internal static class HeldGuard
    {
        private static ushort armed;          // XInput masks still to be released
        private static DateTime armedAt;
        private static bool hooked;

        internal static void Start()
        {
            if (hooked) return; hooked = true;
            try { InputManager.Current.PreProcessInput += OnPreProcessInput; }
            catch (Exception e) { ConsoleHubPlugin.Log.Warn(e, "HeldGuard: PreProcessInput"); }
        }

        /// <summary>Control goes back to Playnite: remember the buttons that are down right now.</summary>
        internal static void Arm(string why)
        {
            var held = Gamepad.HeldNow();
            if (held == 0) { armed = 0; return; }
            armed = held; armedAt = DateTime.Now;
            ConsoleHubPlugin.Log.Info($"HeldGuard: {why} with buttons held (0x{held:X4}) - ignored until released");
        }

        private static void OnPreProcessInput(object sender, PreProcessInputEventArgs e)
        {
            if (armed == 0) return;
            try
            {
                if ((DateTime.Now - armedAt).TotalSeconds > 10) { armed = 0; return; }
                armed &= Gamepad.HeldNow();             // released buttons count normally again
                if (armed == 0) return;
                var input = e.StagingItem.Input;
                if (input == null || input.GetType().Name != "GameControllerInputEventArgs") return;
                var t = input.GetType();
                var button = t.GetProperty("Button")?.GetValue(input)?.ToString();
                var mask = Mask(button);
                if (mask == 0 || (armed & mask) == 0) return;
                e.Cancel();
                ConsoleHubPlugin.Log.Info($"HeldGuard: held {button} not passed to Playnite ({input.RoutedEvent?.Name})");
            }
            catch (Exception ex) { armed = 0; ConsoleHubPlugin.Log.Warn(ex, "HeldGuard"); }
        }

        /// <summary>Playnite's controller button name -> XInput mask (stick directions count as the d-pad, like Lumen's pad loop).</summary>
        internal static ushort Mask(string b)
        {
            if (string.IsNullOrEmpty(b)) return 0;
            var n = b.ToLowerInvariant();
            if (n == "a") return Native.A;
            if (n == "b") return Native.B;
            if (n == "x") return Native.X;
            if (n == "y") return Native.Y;
            if (n == "start") return Native.START;
            if (n == "back" || n == "select" || n == "view") return Native.BACK;
            if (n.Contains("leftshoulder") || n == "lb") return Native.LB;
            if (n.Contains("rightshoulder") || n == "rb") return Native.RB;
            if (n.EndsWith("up")) return Native.DPAD_UP;
            if (n.EndsWith("down")) return Native.DPAD_DOWN;
            if (n.EndsWith("left")) return Native.DPAD_LEFT;
            if (n.EndsWith("right")) return Native.DPAD_RIGHT;
            if (n == "leftstick") return Native.LTHUMB;
            if (n == "rightstick") return Native.RTHUMB;
            return 0;
        }
    }
}
