using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace ConsoleHub
{
    public enum PadButton { Up, Down, Left, Right, A, B, X, Y, LB, RB, Start, Back, LS, RS, Guide }

    /// <summary>What the controller is currently controlling.</summary>
    public enum PadMode { None, Mouse, Tv }

    /// <summary>
    /// Reads Xbox/XInput controllers (DualSense/Switch Pro via Steam Input/DS4Windows also appear as XInput).
    ///  - hold View + Menu (0.5 s) -> quick menu, everywhere (also in-game)
    ///  - In the quick menu: buttons are passed on to the menu (with repeat while held)
    ///  - In browser/Discord: controller as mouse (Mouse) or as remote control (Tv)
    /// </summary>
    internal class Gamepad : IDisposable
    {
        private readonly Thread thread;
        private volatile bool running = true;
        private ushort prev, prevRaw;
        private DateTime comboSince = DateTime.MaxValue;
        private bool tickFailed;
        private bool comboFired;
        private readonly Dictionary<PadButton, DateTime> repeatAt = new Dictionary<PadButton, DateTime>();
        private double wheelAcc, hwheelAcc;

        /// <summary>Raised on the gamepad thread.</summary>
        public event Action ComboPressed;
        /// <summary>Menu inputs (incl. repeat), only when MenuActive.</summary>
        public event Action<PadButton> MenuButton;

        public volatile bool MenuActive;
        /// <summary>3.0: hub buttons (LB/RB = lists, B = back to world/console select), only when the hub is in front and no game is running.</summary>
        public event Action<PadButton> HubButton;
        public Func<bool> HubForeground = () => false;
        /// <summary>3.2: Playnite's details view in front (hub window closed)? Then Lumen forwards Ⓐ/Ⓑ itself (Ⓐ on chips, Ⓑ closes an open field first).</summary>
        public Func<bool> DetailsForeground = () => false;
        public event Action<PadButton> DetailsButton;
        /// <summary>Guide button: short = quick menu, hold 1.5 s = sleep mode question.</summary>
        public event Action GuidePressed, GuideHeld;
        /// <summary>Last input on the controller (for the screensaver).</summary>
        public DateTime LastInput { get; private set; } = DateTime.Now;
        private DateTime guideSince = DateTime.MaxValue; private bool guideHeldFired;
        private const ushort GUIDE = 0x0400;
        /// <summary>Returns the mode for the current foreground process.</summary>
        public Func<int, PadMode> ModeForProcess = pid => PadMode.None;
        public bool Connected { get; private set; }

        private int lastFgPid;
        private PadMode lastMode;

        public Gamepad()
        {
            thread = new Thread(Loop) { IsBackground = true, Name = "ConsoleHub-Gamepad", Priority = ThreadPriority.AboveNormal };
            thread.Start();
        }

        /// <summary>
        /// 4.0: is any controller button / stick direction physically down right now (direct XInput read)?
        /// Playnite's keyboard echo of a controller press can arrive before the 16 ms poll above has seen the press,
        /// so the time-based echo filter alone let the first press after idle count twice (S03 flake).
        /// </summary>
        public static bool AnyDownNow()
        {
            try
            {
                for (int i = 0; i < 4; i++)
                {
                    if (!Native.GetPad(i, out var s)) continue;
                    var g = s.Gamepad;
                    if (g.wButtons != 0 || Math.Abs((int)g.sThumbLX) > 20000 || Math.Abs((int)g.sThumbLY) > 20000) return true;
                }
            }
            catch { }
            return false;
        }

        private static readonly (ushort mask, PadButton btn)[] Map =
        {
            (Native.DPAD_UP, PadButton.Up), (Native.DPAD_DOWN, PadButton.Down), (Native.DPAD_LEFT, PadButton.Left), (Native.DPAD_RIGHT, PadButton.Right),
            (Native.A, PadButton.A), (Native.B, PadButton.B), (Native.X, PadButton.X), (Native.Y, PadButton.Y),
            (Native.LB, PadButton.LB), (Native.RB, PadButton.RB), (Native.START, PadButton.Start), (Native.BACK, PadButton.Back),
            (Native.LTHUMB, PadButton.LS), (Native.RTHUMB, PadButton.RS)
        };

        private void Loop()
        {
            var sw = Stopwatch.StartNew();
            while (running)
            {
                try { Tick(); } catch (Exception e) { if (!tickFailed) { tickFailed = true; ConsoleHubPlugin.Log.Error(e, "Gamepad tick"); } }   // N12: log once instead of failing silently
                // ~120 Hz for smooth mouse movement, otherwise ~60 Hz
                Thread.Sleep(lastMode == PadMode.Mouse ? 8 : 16);
            }
        }

        private void Tick()
        {
            Native.XINPUT_STATE st = default(Native.XINPUT_STATE);
            bool any = false;
            ushort buttons = 0; short lx = 0, ly = 0, rx = 0, ry = 0;
            for (int i = 0; i < 4; i++)
            {
                if (!Native.GetPad(i, out var s)) continue;
                if (!any) { st = s; lx = s.Gamepad.sThumbLX; ly = s.Gamepad.sThumbLY; rx = s.Gamepad.sThumbRX; ry = s.Gamepad.sThumbRY; }
                any = true;
                buttons |= s.Gamepad.wButtons;
            }
            Connected = any;
            if (!any) { prev = 0; guideSince = DateTime.MaxValue; comboSince = DateTime.MaxValue; comboFired = false; return; }   // N12: no phantom Guide press on reconnect
            if (buttons != prevRaw || Math.Abs((int)lx) > 9000 || Math.Abs((int)ly) > 9000 || Math.Abs((int)rx) > 9000 || Math.Abs((int)ry) > 9000) LastInput = DateTime.Now;
            prevRaw = buttons;

            // ---- Guide button (Xbox button)
            if ((buttons & GUIDE) != 0)
            {
                if (guideSince == DateTime.MaxValue) { guideSince = DateTime.Now; guideHeldFired = false; }
                if (!guideHeldFired && (DateTime.Now - guideSince).TotalMilliseconds > 1500) { guideHeldFired = true; GuideHeld?.Invoke(); }
            }
            else if (guideSince != DateTime.MaxValue)
            {
                if (!guideHeldFired) GuidePressed?.Invoke();
                guideSince = DateTime.MaxValue;
            }
            buttons = (ushort)(buttons & ~GUIDE);

            // left stick as D-pad (for menu/TV mode)
            ushort stickDirs = 0;
            if (ly > 20000) stickDirs |= Native.DPAD_UP; else if (ly < -20000) stickDirs |= Native.DPAD_DOWN;
            if (lx > 20000) stickDirs |= Native.DPAD_RIGHT; else if (lx < -20000) stickDirs |= Native.DPAD_LEFT;

            // ---- hold View + Menu combination -> quick menu
            bool combo = (buttons & (Native.BACK | Native.START)) == (Native.BACK | Native.START);
            if (combo)
            {
                if (comboSince == DateTime.MaxValue) comboSince = DateTime.Now;
                if (!comboFired && (DateTime.Now - comboSince).TotalMilliseconds > 450) { comboFired = true; ComboPressed?.Invoke(); }
            }
            else { comboSince = DateTime.MaxValue; comboFired = false; }

            if (MenuActive)
            {
                var effective = (ushort)(buttons | stickDirs);
                foreach (var (mask, btn) in Map)
                {
                    bool now = (effective & mask) != 0, before = (prev & mask) != 0;
                    if (combo && (btn == PadButton.Start || btn == PadButton.Back)) continue;
                    if (now && !before) { MenuButton?.Invoke(btn); repeatAt[btn] = DateTime.Now.AddMilliseconds(380); }
                    else if (now && IsRepeatable(btn) && repeatAt.TryGetValue(btn, out var t) && DateTime.Now >= t)
                    {
                        MenuButton?.Invoke(btn); repeatAt[btn] = DateTime.Now.AddMilliseconds(90);
                    }
                }
                prev = effective;
                return;
            }

            // ---- Hub buttons in fullscreen (LB/RB/RS)
            if (lastMode == PadMode.None && !combo)
            {
                bool hubPressed(ushort mask) => (buttons & mask) != 0 && (prev & mask) == 0;
                if ((hubPressed(Native.A) || hubPressed(Native.B)) && DetailsForeground())
                    DetailsButton?.Invoke(hubPressed(Native.A) ? PadButton.A : PadButton.B);
                if ((hubPressed(Native.LB) || hubPressed(Native.RB) || hubPressed(Native.B)) && HubForeground())
                {
                    if (hubPressed(Native.LB)) HubButton?.Invoke(PadButton.LB);
                    else if (hubPressed(Native.RB)) HubButton?.Invoke(PadButton.RB);
                    else HubButton?.Invoke(PadButton.B);
                }
            }

            // ---- Mode for foreground app
            var fg = Native.ForegroundPid();
            if (fg != lastFgPid) { lastFgPid = fg; lastMode = ModeForProcess(fg); }
            if (combo) { prev = buttons; return; }

            if (lastMode == PadMode.Mouse) MouseMode(buttons, lx, ly, rx, ry);
            else if (lastMode == PadMode.Tv) TvMode((ushort)(buttons | stickDirs));
            prev = lastMode == PadMode.Tv ? (ushort)(buttons | stickDirs) : buttons;
        }

        private static bool IsRepeatable(PadButton b) => b == PadButton.Up || b == PadButton.Down || b == PadButton.Left || b == PadButton.Right;

        private bool Pressed(ushort now, ushort mask) => (now & mask) != 0 && (prev & mask) == 0;
        private bool Released(ushort now, ushort mask) => (now & mask) == 0 && (prev & mask) != 0;

        private static double Axis(short v, double dead = 0.16)
        {
            var f = v / 32767.0;
            var a = Math.Abs(f);
            if (a < dead) return 0;
            return Math.Sign(f) * (a - dead) / (1 - dead);
        }

        /// <summary>Controller as mouse: L stick pointer, R stick scroll, A click, X right-click, B back, Y keyboard, LB/RB tabs.</summary>
        private void MouseMode(ushort b, short lx, short ly, short rx, short ry)
        {
            double ax = Axis(lx), ay = Axis(ly);
            if (ax != 0 || ay != 0)
            {
                var mag = Math.Min(1, Math.Sqrt(ax * ax + ay * ay));
                var speed = 2 + 30 * mag * mag;   // fine control at small deflection, fast at full
                Native.Mouse(Native.MOUSE_MOVE, (int)Math.Round(ax / Math.Max(mag, 0.001) * speed * mag), (int)Math.Round(-ay / Math.Max(mag, 0.001) * speed * mag));
            }
            double sy = Axis(ry, 0.22), sx = Axis(rx, 0.22);
            wheelAcc += sy * 40; hwheelAcc += sx * 40;
            if (Math.Abs(wheelAcc) >= 30) { Native.Mouse(Native.MOUSE_WHEEL, data: (int)wheelAcc); wheelAcc = 0; }
            if (Math.Abs(hwheelAcc) >= 30) { Native.Mouse(Native.MOUSE_HWHEEL, data: (int)hwheelAcc); hwheelAcc = 0; }

            if (Pressed(b, Native.A)) Native.Mouse(Native.MOUSE_LDOWN);
            if (Released(b, Native.A)) Native.Mouse(Native.MOUSE_LUP);
            if (Pressed(b, Native.X)) { Native.Mouse(Native.MOUSE_RDOWN); Native.Mouse(Native.MOUSE_RUP); }
            if (Pressed(b, Native.B)) Native.Keys(Native.VK_BROWSER_BACK);
            if (Pressed(b, Native.Y)) Native.ToggleTouchKeyboard();
            if (Pressed(b, Native.LB)) Native.Keys(Native.VK_CONTROL, Native.VK_SHIFT, Native.VK_TAB);
            if (Pressed(b, Native.RB)) Native.Keys(Native.VK_CONTROL, Native.VK_TAB);
            if (Pressed(b, Native.START)) { Native.Keys(Native.VK_CONTROL, (ushort)'L'); Native.ToggleTouchKeyboard(); }
            if (Pressed(b, Native.DPAD_UP)) Native.Keys(Native.VK_UP);
            if (Pressed(b, Native.DPAD_DOWN)) Native.Keys(Native.VK_DOWN);
            if (Pressed(b, Native.DPAD_LEFT)) Native.Keys(Native.VK_LEFT);
            if (Pressed(b, Native.DPAD_RIGHT)) Native.Keys(Native.VK_RIGHT);
        }

        /// <summary>Controller as remote (e.g. YouTube TV): arrows, A = OK, B = back, Y = keyboard.</summary>
        private void TvMode(ushort b)
        {
            void Rep(ushort mask, ushort vk, PadButton key)
            {
                if (Pressed(b, mask)) { Native.Keys(vk); repeatAt[key] = DateTime.Now.AddMilliseconds(380); }
                else if ((b & mask) != 0 && repeatAt.TryGetValue(key, out var t) && DateTime.Now >= t) { Native.Keys(vk); repeatAt[key] = DateTime.Now.AddMilliseconds(110); }
            }
            Rep(Native.DPAD_UP, Native.VK_UP, PadButton.Up); Rep(Native.DPAD_DOWN, Native.VK_DOWN, PadButton.Down);
            Rep(Native.DPAD_LEFT, Native.VK_LEFT, PadButton.Left); Rep(Native.DPAD_RIGHT, Native.VK_RIGHT, PadButton.Right);
            if (Pressed(b, Native.A)) Native.Keys(Native.VK_RETURN);
            if (Pressed(b, Native.B)) Native.Keys(Native.VK_ESCAPE);
            if (Pressed(b, Native.X)) Native.Keys(Native.VK_SPACE);
            if (Pressed(b, Native.Y)) Native.ToggleTouchKeyboard();
        }

        public void ResetMode() { lastFgPid = 0; }

        /// <summary>Battery level of the first controller: 0 empty, 1 low, 2 medium, 3 full; -1 = wired/unknown; null = none.</summary>
        public static int? Battery(out bool wired)
        {
            wired = false;
            for (int i = 0; i < 4; i++)
            {
                if (!Native.GetPad(i, out _)) continue;
                if (Native.XInputGetBatteryInformation(i, 0, out var b) != 0) return -1;
                if (b.BatteryType == 1) { wired = true; return -1; }       // BATTERY_TYPE_WIRED (many wireless receivers report this too)
                if (b.BatteryType == 0) return -1;                          // DISCONNECTED/unknown
                return b.BatteryLevel;
            }
            return null;
        }

        public void Dispose() { running = false; }
    }
}
