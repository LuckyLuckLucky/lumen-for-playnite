using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace ConsoleHub
{
    /// <summary>Win32/COM interfaces (XInput, input simulation, audio, brightness, GPU data, power).</summary>
    internal static class Native
    {
        // ---------------- XInput ----------------
        [StructLayout(LayoutKind.Sequential)]
        public struct XINPUT_GAMEPAD { public ushort wButtons; public byte bLeftTrigger; public byte bRightTrigger; public short sThumbLX; public short sThumbLY; public short sThumbRX; public short sThumbRY; }
        [StructLayout(LayoutKind.Sequential)]
        public struct XINPUT_STATE { public uint dwPacketNumber; public XINPUT_GAMEPAD Gamepad; }

        [DllImport("xinput1_4.dll", EntryPoint = "#100")] private static extern int XInputGetStateEx(int idx, out XINPUT_STATE s);
        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] private static extern int XInputGetStateStd(int idx, out XINPUT_STATE s);
        private static bool exAvailable = true;
        [StructLayout(LayoutKind.Sequential)] public struct XINPUT_BATTERY_INFORMATION { public byte BatteryType; public byte BatteryLevel; }
        [DllImport("xinput1_4.dll")] public static extern int XInputGetBatteryInformation(int idx, byte devType, out XINPUT_BATTERY_INFORMATION info);
        public static bool GetPad(int idx, out XINPUT_STATE s)
        {
            if (exAvailable)
            {
                try { return XInputGetStateEx(idx, out s) == 0; }
                catch (EntryPointNotFoundException) { exAvailable = false; }
            }
            return XInputGetStateStd(idx, out s) == 0;
        }

        public const ushort DPAD_UP = 0x0001, DPAD_DOWN = 0x0002, DPAD_LEFT = 0x0004, DPAD_RIGHT = 0x0008, START = 0x0010, BACK = 0x0020,
            LTHUMB = 0x0040, RTHUMB = 0x0080, LB = 0x0100, RB = 0x0200, GUIDE = 0x0400, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;

        // ---------------- Input simulation ----------------
        [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Explicit)] struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public INPUTUNION u; }
        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);

        public const uint MOUSE_MOVE = 0x0001, MOUSE_LDOWN = 0x0002, MOUSE_LUP = 0x0004, MOUSE_RDOWN = 0x0008, MOUSE_RUP = 0x0010, MOUSE_WHEEL = 0x0800, MOUSE_HWHEEL = 0x01000;

        public static void Mouse(uint flags, int dx = 0, int dy = 0, int data = 0)
        {
            var i = new INPUT { type = 0 };
            i.u.mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = unchecked((uint)data), dwFlags = flags };
            SendInput(1, new[] { i }, Marshal.SizeOf(typeof(INPUT)));
        }

        public const ushort VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_ESCAPE = 0x1B, VK_RETURN = 0x0D, VK_TAB = 0x09, VK_BACK = 0x08,
            VK_LEFT = 0x25, VK_UP = 0x26, VK_RIGHT = 0x27, VK_DOWN = 0x28, VK_F5 = 0x74, VK_F11 = 0x7A, VK_BROWSER_BACK = 0xA6, VK_SPACE = 0x20;

        private static INPUT Key(ushort vk, bool up)
        {
            var i = new INPUT { type = 1 };
            uint flags = up ? 0x0002u : 0u;
            if (vk >= 0x21 && vk <= 0x2E) flags |= 0x0001; // extended keys (arrows etc.)
            i.u.ki = new KEYBDINPUT { wVk = vk, dwFlags = flags };
            return i;
        }

        /// <summary>Press a key combination, e.g. Keys(VK_CONTROL, VK_SHIFT, 'M').</summary>
        public static void Keys(params ushort[] vks)
        {
            var list = new List<INPUT>();
            foreach (var v in vks) list.Add(Key(v, false));
            foreach (var v in vks.Reverse()) list.Add(Key(v, true));
            SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf(typeof(INPUT)));
        }

        // ---------------- Windows ----------------
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

        public static int ForegroundPid()
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
            return (int)pid;
        }

        /// <summary>Reliably bring a window to the foreground (even if another program is active).</summary>
        public static void ForceForeground(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            var fg = GetForegroundWindow();
            var fgThread = GetWindowThreadProcessId(fg, out _);
            var me = GetCurrentThreadId();
            // ALT trick against the focus lock - 4.0 S3R/R1: only when another process is in front. A lone Alt tap puts the target
            // window into keyboard menu mode, which swallowed the next arrow/Enter/Esc keys after every Lumen screen change.
            GetWindowThreadProcessId(fg, out var fgPid);
            if (fgPid != (uint)Native.OwnPid)
            { keybd_event(0x12, 0, 0, UIntPtr.Zero); keybd_event(0x12, 0, 2, UIntPtr.Zero); }
            AttachThreadInput(me, fgThread, true);
            ShowWindow(hwnd, 9); // SW_RESTORE
            SetForegroundWindow(hwnd);
            AttachThreadInput(me, fgThread, false);
        }

        // ---------------- Power ----------------
        [DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint flags);
        public const uint ES_CONTINUOUS = 0x80000000, ES_SYSTEM_REQUIRED = 0x00000001, ES_DISPLAY_REQUIRED = 0x00000002;
        [DllImport("powrprof.dll")] public static extern bool SetSuspendState(bool hibernate, bool force, bool disableWake);

        // ---------------- Memory ----------------
        [StructLayout(LayoutKind.Sequential)]
        public class MEMORYSTATUSEX { public uint dwLength = 64; public uint dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual; }
        [DllImport("kernel32.dll")] public static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX m);

        // ---------------- GPU temperature (like in Task Manager) ----------------
        [StructLayout(LayoutKind.Sequential)] struct LUID { public uint Low; public int High; }
        [StructLayout(LayoutKind.Sequential)] struct D3DKMT_OPENADAPTERFROMLUID { public LUID AdapterLuid; public uint hAdapter; }
        [StructLayout(LayoutKind.Sequential)] struct D3DKMT_CLOSEADAPTER { public uint hAdapter; }
        [StructLayout(LayoutKind.Sequential)] struct D3DKMT_QUERYADAPTERINFO { public uint hAdapter; public int Type; public IntPtr pPrivateDriverData; public uint PrivateDriverDataSize; }
        [StructLayout(LayoutKind.Sequential)]
        struct D3DKMT_ADAPTER_PERFDATA
        {
            public uint PhysicalAdapterIndex; public ulong MemoryFrequency; public ulong MaxMemoryFrequency; public ulong MaxMemoryFrequencyOC;
            public ulong MemoryBandwidth; public ulong PCIEBandwidth; public uint FanRPM; public uint Power; public uint Temperature; public byte PowerStateOverride;
        }
        [DllImport("gdi32.dll")] static extern int D3DKMTOpenAdapterFromLuid(ref D3DKMT_OPENADAPTERFROMLUID a);
        [DllImport("gdi32.dll")] static extern int D3DKMTCloseAdapter(ref D3DKMT_CLOSEADAPTER a);
        [DllImport("gdi32.dll")] static extern int D3DKMTQueryAdapterInfo(ref D3DKMT_QUERYADAPTERINFO q);

        /// <summary>GPU temperature in °C or null. luid e.g. "luid_0x00000000_0x00009b84".</summary>
        public static double? GpuTemperature(string luid)
        {
            try
            {
                var parts = luid.Replace("luid_", "").Split('_');
                var o = new D3DKMT_OPENADAPTERFROMLUID { AdapterLuid = new LUID { High = Convert.ToInt32(parts[0], 16), Low = Convert.ToUInt32(parts[1], 16) } };
                if (D3DKMTOpenAdapterFromLuid(ref o) != 0) return null;
                var size = Marshal.SizeOf(typeof(D3DKMT_ADAPTER_PERFDATA));
                var buf = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(new D3DKMT_ADAPTER_PERFDATA(), buf, false);
                    var q = new D3DKMT_QUERYADAPTERINFO { hAdapter = o.hAdapter, Type = 62, pPrivateDriverData = buf, PrivateDriverDataSize = (uint)size };
                    var rc = D3DKMTQueryAdapterInfo(ref q);
                    var c = new D3DKMT_CLOSEADAPTER { hAdapter = o.hAdapter }; D3DKMTCloseAdapter(ref c);
                    if (rc != 0) return null;
                    var d = (D3DKMT_ADAPTER_PERFDATA)Marshal.PtrToStructure(buf, typeof(D3DKMT_ADAPTER_PERFDATA));
                    if (d.Temperature == 0 || d.Temperature > 1500) return null;
                    return d.Temperature / 10.0;
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            catch { return null; }
        }

        // ---------------- Monitor brightness (DDC/CI) ----------------
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PHYSICAL_MONITOR { public IntPtr hPhysicalMonitor; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string desc; }
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("dxva2.dll")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMon, out uint n);
        [DllImport("dxva2.dll")] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMon, uint n, [Out] PHYSICAL_MONITOR[] arr);
        [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitors(uint n, PHYSICAL_MONITOR[] arr);
        [DllImport("dxva2.dll")] static extern bool GetMonitorBrightness(IntPtr h, out uint min, out uint cur, out uint max);
        [DllImport("dxva2.dll")] static extern bool SetMonitorBrightness(IntPtr h, uint value);

        private static T WithMonitor<T>(Func<IntPtr, T> f, T fallback)
        {
            try
            {
                var hMon = MonitorFromWindow(GetForegroundWindow(), 2);
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out var n) || n == 0) return fallback;
                var arr = new PHYSICAL_MONITOR[n];
                if (!GetPhysicalMonitorsFromHMONITOR(hMon, n, arr)) return fallback;
                try { return f(arr[0].hPhysicalMonitor); } finally { DestroyPhysicalMonitors(n, arr); }
            }
            catch { return fallback; }
        }

        /// <summary>Brightness 0..100 or -1 (monitor does not support DDC/CI).</summary>
        public static int GetBrightness() => WithMonitor(h => GetMonitorBrightness(h, out var min, out var cur, out var max) && max > min ? (int)((cur - min) * 100 / (max - min)) : -1, -1);
        public static bool SetBrightness(int percent) => WithMonitor(h =>
        {
            if (!GetMonitorBrightness(h, out var min, out var cur, out var max)) return false;
            return SetMonitorBrightness(h, (uint)(min + (max - min) * Math.Max(0, Math.Min(100, percent)) / 100));
        }, false);

        // ---------------- On-screen keyboard (touch keyboard) ----------------
        [ComImport, Guid("37c994e7-432b-4834-a2f7-dce1f13b834b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ITipInvocation { void Toggle(IntPtr hwnd); }

        // 1.2: Lumen is a 32-bit process - SpecialFolder.ProgramFiles/CommonProgramFiles point to "(x86)" there
        public static string ProgramFiles64 => Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        public static string ProgramFilesX86 => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        public static string CommonFiles64 => Environment.GetEnvironmentVariable("CommonProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles);
        public static readonly int OwnPid = Process.GetCurrentProcess().Id;   // 1.2: one lookup instead of undisposed GetCurrentProcess() calls

        // ---------------- Game window (1.2.1) ----------------
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PROCESSENTRY32 { public uint dwSize, cntUsage, th32ProcessID; public IntPtr th32DefaultHeapID; public uint th32ModuleID, cntThreads, th32ParentProcessID; public int pcPriClassBase; public uint dwFlags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile; }
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr snap, ref PROCESSENTRY32 e);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr snap, ref PROCESSENTRY32 e);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
        [DllImport("user32.dll", EntryPoint = "IsWindowVisible")] public static extern bool IsVisible(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int idx);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }

        public static int WindowPid(IntPtr h) { GetWindowThreadProcessId(h, out var pid); return (int)pid; }

        /// <summary>1.2.1: the largest visible top-level window of a process and its descendants (the game behind an emulator/launcher).
        /// Toolhelp snapshot + EnumWindows: a few ms, safe on the UI thread (the WMI tree in GamePause takes up to 1 s).</summary>
        public static IntPtr GameWindow(int rootPid)
        {
            if (rootPid <= 0 || rootPid == OwnPid) return IntPtr.Zero;
            var tree = new HashSet<int> { rootPid };
            var snap = CreateToolhelp32Snapshot(2 /* TH32CS_SNAPPROCESS */, 0);
            if (snap != IntPtr.Zero && snap != new IntPtr(-1))
            {
                try
                {
                    var parent = new Dictionary<int, int>();
                    var e = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32)) };
                    if (Process32FirstW(snap, ref e)) do { parent[(int)e.th32ProcessID] = (int)e.th32ParentProcessID; } while (Process32NextW(snap, ref e));
                    for (bool grew = true; grew && tree.Count < 256;)
                    {
                        grew = false;
                        foreach (var kv in parent) if (kv.Key != kv.Value && !tree.Contains(kv.Key) && tree.Contains(kv.Value)) { tree.Add(kv.Key); grew = true; }
                    }
                }
                finally { CloseHandle(snap); }
            }
            tree.Remove(OwnPid);
            IntPtr best = IntPtr.Zero; long bestArea = -1;
            EnumWindows((h, l) =>
            {
                if (!IsVisible(h) || GetWindow(h, 4 /* GW_OWNER */) != IntPtr.Zero) return true;
                if ((GetWindowLong(h, -20 /* GWL_EXSTYLE */) & 0x80 /* WS_EX_TOOLWINDOW */) != 0) return true;
                if (!tree.Contains(WindowPid(h))) return true;
                GetWindowRect(h, out var r);
                long area = (long)Math.Max(1, r.R - r.L) * Math.Max(1, r.B - r.T);   // minimized windows still count (smallest)
                if (!IsIconic(h) && (r.R - r.L < 160 || r.B - r.T < 120)) return true;   // 1.3-11: splash/helper windows below 160x120 are never the game
                if (area > bestArea) { bestArea = area; best = h; }
                return true;
            }, IntPtr.Zero);
            if (best != IntPtr.Zero) { lastGame = best; lastGamePid = WindowPid(best); lastGameStart = ProcessStart(lastGamePid); }
            else if (lastGame != IntPtr.Zero && IsWindow(lastGame) && IsVisible(lastGame) && WindowPid(lastGame) == lastGamePid && ProcessStart(lastGamePid) == lastGameStart)
                best = lastGame;   // 1.3-11: launcher gone (tree empty) - the last game window is still the same process (PID + start time, no reused PID)
            return best;
        }
        private static IntPtr lastGame; private static int lastGamePid; private static DateTime lastGameStart;
        public static void ForgetGameWindow() { lastGame = IntPtr.Zero; lastGamePid = 0; }
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        private static DateTime ProcessStart(int pid) { try { using (var p = System.Diagnostics.Process.GetProcessById(pid)) return p.StartTime; } catch { return DateTime.MinValue; } }

        /// <summary>1.3-11: window covers its whole monitor without a caption (borderless fullscreen) - for logs/diagnostics.</summary>
        public static bool IsBorderless(IntPtr h)
        {
            if (h == IntPtr.Zero || !GetWindowRect(h, out var r)) return false;
            var mon = System.Windows.Forms.Screen.FromHandle(h).Bounds;
            var noCaption = (GetWindowLong(h, -16 /* GWL_STYLE */) & 0x00C00000 /* WS_CAPTION */) != 0x00C00000;
            return noCaption && r.L <= mon.Left && r.T <= mon.Top && r.R >= mon.Right && r.B >= mon.Bottom;
        }

        /// <summary>1.2: runs on its own STA thread - the start wait (400 ms) and COM activation must not stall the gamepad poll loop.</summary>
        public static void ToggleTouchKeyboard()
        {
            var target = GetForegroundWindow();
            var th = new Thread(() => ToggleTouchKeyboardNow(target)) { IsBackground = true, Name = "Lumen touch keyboard" };
            th.SetApartmentState(ApartmentState.STA);
            th.Start();
        }

        private static void ToggleTouchKeyboardNow(IntPtr target)
        {
            try
            {
                var tabTip = System.IO.Path.Combine(CommonFiles64, "microsoft shared", "ink", "TabTip.exe");
                if (!Process.GetProcessesByName("TabTip").Any() && System.IO.File.Exists(tabTip))
                {
                    Process.Start(new ProcessStartInfo(tabTip) { UseShellExecute = true });
                    Thread.Sleep(400);
                }
                var t = Type.GetTypeFromCLSID(new Guid("4ce576fa-83dc-4F88-951c-9d0782b4e376"));
                var tip = (ITipInvocation)Activator.CreateInstance(t);
                tip.Toggle(target);
                Marshal.ReleaseComObject(tip);
            }
            catch
            {
                try { Process.Start(new ProcessStartInfo("osk.exe") { UseShellExecute = true }); } catch { }
            }
        }
    }

    /// <summary>System volume via Core Audio (default playback device).</summary>
    internal static class AudioVolume
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCom { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            int NotImpl1();
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppDevice);
        }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        }
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            int RegisterControlChangeNotify(IntPtr p); int UnregisterControlChangeNotify(IntPtr p); int GetChannelCount(out int c);
            int SetMasterVolumeLevel(float db, ref Guid ctx); int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
            int GetMasterVolumeLevel(out float db); int GetMasterVolumeLevelScalar(out float level);
            int SetChannelVolumeLevel(uint ch, float db, ref Guid ctx); int SetChannelVolumeLevelScalar(uint ch, float level, ref Guid ctx);
            int GetChannelVolumeLevel(uint ch, out float db); int GetChannelVolumeLevelScalar(uint ch, out float level);
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx); int GetMute(out bool mute);
        }

        private static IAudioEndpointVolume Endpoint()
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            en.GetDefaultAudioEndpoint(0, 1, out var dev);
            var iid = typeof(IAudioEndpointVolume).GUID;
            dev.Activate(ref iid, 23, IntPtr.Zero, out var o);
            // 1.2: release the enumerator and device right away (they were left to the finalizer on every call)
            try { Marshal.ReleaseComObject(dev); Marshal.ReleaseComObject(en); } catch { }
            return (IAudioEndpointVolume)o;
        }

        private static T With<T>(Func<IAudioEndpointVolume, T> f, T fallback)
        {
            IAudioEndpointVolume ep = null;
            try { ep = Endpoint(); return f(ep); }
            catch { return fallback; }
            finally { if (ep != null) try { Marshal.ReleaseComObject(ep); } catch { } }
        }

        public static int Get() => With(ep => { ep.GetMasterVolumeLevelScalar(out var v); return (int)Math.Round(v * 100); }, -1);
        public static void Set(int percent) => With(ep => { var g = Guid.Empty; ep.SetMasterVolumeLevelScalar(Math.Max(0, Math.Min(100, percent)) / 100f, ref g); return 0; }, 0);
        public static bool GetMute() => With(ep => { ep.GetMute(out var m); return m; }, false);
        public static void SetMute(bool m) => With(ep => { var g = Guid.Empty; ep.SetMute(m, ref g); return 0; }, 0);
    }
}
