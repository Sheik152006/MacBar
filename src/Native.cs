using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace MacBar
{
    /// <summary>Win32 interop and small window/keyboard helpers built on it.</summary>
    static class N
    {
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct MARGINS { public int L, R, T, B; }
        [StructLayout(LayoutKind.Sequential)] public struct COPYDATA { public IntPtr dwData; public int cbData; public IntPtr lpData; }
        [StructLayout(LayoutKind.Sequential)]
        public struct APPBARDATA { public int cbSize; public IntPtr hWnd; public int uCallbackMessage; public int uEdge; public RECT rc; public IntPtr lParam; }
        [StructLayout(LayoutKind.Sequential)] public struct RAWDEV { public ushort Page, Usage; public int Flags; public IntPtr Hwnd; }
        [StructLayout(LayoutKind.Sequential)]
        public struct POWER { public byte AC, Flag, Percent, Saver; public int Life, FullLife; }
        [StructLayout(LayoutKind.Sequential)]
        public struct MEMSTAT { public int Len, Load; public ulong Total, Avail, TotalPage, AvailPage, TotalVirt, AvailVirt, Ext; }
        [StructLayout(LayoutKind.Sequential)] struct KEYBD { public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra; }
        [StructLayout(LayoutKind.Sequential)] struct MOUSE { public int X, Y; public uint Data, Flags, Time; public IntPtr Extra; }
        [StructLayout(LayoutKind.Explicit)] struct UNION { [FieldOffset(0)] public MOUSE M; [FieldOffset(0)] public KEYBD K; }
        [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint Type; public UNION U; }

        public delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);

        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] public static extern bool ShowWindowAsync(IntPtr h, int cmd);
        [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessage(string s);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessageTimeout(IntPtr h, int m, IntPtr w, string l, int flags, int ms, out IntPtr res);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessageTimeout(IntPtr h, int m, IntPtr w, ref COPYDATA l, int flags, int ms, out IntPtr res);
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
        [DllImport("user32.dll")] static extern uint GetDpiForSystem();
        [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, int f);
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int Size; public RECT All, Work; public int Flags; }
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO i);
        [DllImport("user32.dll")]
        public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc cb, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr h);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, int mod, int vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] public static extern bool RegisterRawInputDevices(RAWDEV[] d, int n, int size);
        [DllImport("user32.dll")] public static extern int GetRawInputData(IntPtr h, int cmd, byte[] data, ref int size, int hdr);
        [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] i, int size);
        public delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, int cmd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] public static extern bool RegisterShellHookWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool DeregisterShellHookWindow(IntPtr h);
        [DllImport("user32.dll")] static extern void SwitchToThisWindow(IntPtr h, bool alt);
        [DllImport("user32.dll")] static extern IntPtr GetLastActivePopup(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, int kind);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern int GetDoubleClickTime();
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);
        [DllImport("user32.dll")] public static extern bool LockWorkStation();
        [DllImport("user32.dll")] public static extern bool SystemParametersInfo(int a, int b, ref RECT r, int f);
        [DllImport("shell32.dll")] public static extern IntPtr SHAppBarMessage(int msg, ref APPBARDATA d);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern int SetCurrentProcessExplicitAppUserModelID(string id);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT v, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref MARGINS m);
        [DllImport("kernel32.dll")] public static extern bool GetSystemPowerStatus(out POWER p);
        [DllImport("kernel32.dll")] public static extern bool GlobalMemoryStatusEx(ref MEMSTAT m);
        [DllImport("kernel32.dll")] public static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint f);
        [DllImport("kernel32.dll")] public static extern IntPtr OpenProcess(int access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(IntPtr h, int f, StringBuilder s, ref int n);
        [DllImport("powrprof.dll")] public static extern bool SetSuspendState(bool hibernate, bool force, bool noWake);

        public static readonly IntPtr TOPMOST = new IntPtr(-1), NOTOPMOST = new IntPtr(-2);
        public const int SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4, SWP_NOACTIVATE = 16, SWP_ASYNC = 0x4000;

        /// <summary>Scale of the main screen now. WPF's own screen sizes keep the scale MacBar was started with.</summary>
        public static double ScreenScale { get { return App.Bar != null && App.Bar.H != IntPtr.Zero ? App.Bar.Scale : GetDpiForSystem() / 96.0; } }
        public static double ScreenW { get { return GetSystemMetrics(0) / ScreenScale; } }
        public static double ScreenH { get { return GetSystemMetrics(1) / ScreenScale; } }
        public static double WorkBottom { get { RECT r = new RECT(); SystemParametersInfo(0x30, 0, ref r, 0); return r.B / ScreenScale; } }

        public static string ClassOf(IntPtr h) { StringBuilder s = new StringBuilder(128); GetClassName(h, s, 128); return s.ToString(); }
        public static string TitleOf(IntPtr h) { StringBuilder s = new StringBuilder(256); GetWindowText(h, s, 256); return s.ToString(); }

        public static string PathOf(IntPtr h)
        {
            uint pid; GetWindowThreadProcessId(h, out pid);
            return PathOfPid(pid);
        }

        [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr p, int what, IntPtr[] info, int size, IntPtr got);
        public static uint ParentOf(uint pid)
        {
            IntPtr p = OpenProcess(0x1000, false, pid); if (p == IntPtr.Zero) return 0;
            IntPtr[] i = new IntPtr[6];
            try { return NtQueryInformationProcess(p, 0, i, 48, IntPtr.Zero) == 0 ? (uint)i[5].ToInt64() : 0; } finally { CloseHandle(p); }
        }

        public static string PathOfPid(uint pid)
        {
            IntPtr p = OpenProcess(0x1000, false, pid);
            if (p == IntPtr.Zero) return "";
            try
            {
                StringBuilder s = new StringBuilder(1024); int n = 1024;
                return QueryFullProcessImageName(p, 0, s, ref n) ? s.ToString() : "";
            }
            finally { CloseHandle(p); }
        }

        /// <summary>Presses a chord such as (Ctrl, Shift, S): all down in order, all up in reverse.</summary>
        public static void Keys(params int[] vk)
        {
            INPUT[] a = new INPUT[vk.Length * 2];
            for (int i = 0; i < vk.Length; i++)
            {
                a[i] = Key(vk[i], false);
                a[a.Length - 1 - i] = Key(vk[i], true);
            }
            SendInput((uint)a.Length, a, Marshal.SizeOf(typeof(INPUT)));
        }

        static INPUT Key(int vk, bool up)
        {
            INPUT i = new INPUT(); i.Type = 1;
            i.U.K.Vk = (ushort)vk;
            bool ext = vk == 0x5B || (vk >= 0x21 && vk <= 0x2E);
            i.U.K.Flags = (uint)((up ? 2 : 0) | (ext ? 1 : 0));
            return i;
        }

        /// <summary>Places a window on a fraction of the work area, compensating for Windows' invisible resize borders.</summary>
        public static void Tile(IntPtr h, double x, double y, double w, double hh)
        {
            RECT wa, full, vis;
            if (!Free(h, out wa)) return;
            GetWindowRect(h, out full);
            if (DwmGetWindowAttribute(h, 9, out vis, 16) != 0) vis = full;
            int W = wa.R - wa.L, H = wa.B - wa.T;
            int l = wa.L + (int)(W * x) - (vis.L - full.L);
            int t = wa.T + (int)(H * y) - (vis.T - full.T);
            int cw = (int)(W * w) + (vis.L - full.L) + (full.R - vis.R);
            int ch = (int)(H * hh) + (vis.T - full.T) + (full.B - vis.B);
            SetWindowPos(h, IntPtr.Zero, l, t, cw, ch, SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNC);
        }

        public static void Center(IntPtr h)
        {
            RECT wa, r;
            if (!Free(h, out wa)) return;
            GetWindowRect(h, out r);
            SetWindowPos(h, IntPtr.Zero, wa.L + (wa.R - wa.L - r.R + r.L) / 2, wa.T + (wa.B - wa.T - r.B + r.T) / 2, 0, 0,
                SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNC);
        }

        /// <summary>Readies a window for moving and finds the free area of the screen it is on. False for one that is gone or not responding.</summary>
        static bool Free(IntPtr h, out RECT work)
        {
            work = new RECT();
            if (!IsWindow(h) || IsHungAppWindow(h)) return false;
            if (IsZoomed(h) || IsIconic(h)) ShowWindow(h, 9);
            MONITORINFO i = new MONITORINFO(); i.Size = Marshal.SizeOf(i);
            if (!GetMonitorInfo(MonitorFromWindow(h, 2), ref i)) return false;
            work = i.Work; return true;
        }

        /// <summary>The main window behind a dialog, or the window itself.</summary>
        public static IntPtr RootOf(IntPtr h) { IntPtr r = h == IntPtr.Zero ? h : GetAncestor(h, 3); return r == IntPtr.Zero ? h : r; }
        /// <summary>Read from the keyboard itself: these windows never have the focus, so WPF's own answer can be old.</summary>
        public static bool ShiftDown { get { return GetAsyncKeyState(0x10) < 0; } }
        public static readonly int DoubleClick = Math.Max(200, Math.Min(600, GetDoubleClickTime()));

        /// <summary>Opens or closes Start. Windows drops key presses while a program running as administrator is in front, so then the taskbar is asked instead.</summary>
        public static async void StartMenu()
        {
            IntPtr before = GetForegroundWindow(); Keys(0x5B);
            await Task.Delay(700);
            if (GetForegroundWindow() == before) PostMessage(FindWindow("Shell_TrayWnd", null), 0x112, new IntPtr(0xF130), IntPtr.Zero);
        }

        /// <summary>Brings a window to the front the way the taskbar does: restored, and with its open dialog on top.</summary>
        public static async void Front(IntPtr h)
        {
            IntPtr before = GetForegroundWindow(), top = GetLastActivePopup(h); if (top == IntPtr.Zero || !IsWindowVisible(top)) top = h;
            if (IsIconic(h)) ShowWindowAsync(h, 9);
            if (!SetForegroundWindow(top)) SwitchToThisWindow(top, true);
            // Windows can refuse without saying so, and a program running as administrator ignores the restore request.
            await Task.Delay(180);
            if (IsWindow(h) && (IsIconic(h) || GetForegroundWindow() == before && RootOf(before) != RootOf(h))) SwitchToThisWindow(h, true);
        }

        /// <summary>The process behind a window. Store apps are framed by a shared Windows process, which must not be taken for the app.</summary>
        public static uint OwnerOf(IntPtr h)
        {
            uint pid; GetWindowThreadProcessId(h, out pid);
            if (ClassOf(h) != "ApplicationFrameWindow") return pid;
            IntPtr app = FindWindowEx(h, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null); uint own = 0;
            if (app != IntPtr.Zero) GetWindowThreadProcessId(app, out own);
            return own == pid ? 0 : own;
        }

        public static bool IsTopmost(IntPtr h) { return (GetWindowLong(h, -20) & 8) != 0; }

        /// <summary>Opens a program, folder or address. Off the UI thread: Windows can take seconds, for example while it scans a new program.</summary>
        public static void Run(string file, string args, Action failed = null)
        {
            Task.Run(delegate
            {
                try
                {
                    ProcessStartInfo p = new ProcessStartInfo(file, args); p.UseShellExecute = true;
                    // Many programs look for their files in the folder they are started from.
                    if (file.Length > 2 && file[1] == ':' && File.Exists(file)) p.WorkingDirectory = Path.GetDirectoryName(file);
                    using (Process.Start(p)) { }
                }
                catch (Exception e)
                {
                    System.ComponentModel.Win32Exception w = e as System.ComponentModel.Win32Exception;
                    if (w != null && w.NativeErrorCode == 1223) return;   // the user said no to the permission question
                    App.Log(e); if (failed != null) App.Post(failed);
                }
            });
        }
        public static void Run(string file) { Run(file, ""); }
    }
}
