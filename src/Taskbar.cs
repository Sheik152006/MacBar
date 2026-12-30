using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace MacBar
{
    /// <summary>
    /// Hides the Windows taskbar while MacBar runs. Nothing permanent changes: the taskbar is put on auto-hide so it
    /// stops reserving space, then its windows are hidden. The state it was found in is kept on disk until it is restored.
    /// </summary>
    static class Taskbar
    {
        static bool hidden;
        static IntPtr hook;
        static N.WinEventProc proc;   // field keeps the delegate alive for native code
        static DateTime peekUntil;

        static string StateFile { get { return Path.Combine(Data.Dir, "taskbar.state"); } }

        static List<IntPtr> Windows()
        {
            List<IntPtr> l = new List<IntPtr>();
            foreach (string c in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
                for (IntPtr h = IntPtr.Zero; (h = N.FindWindowEx(IntPtr.Zero, h, c, null)) != IntPtr.Zero; ) l.Add(h);
            return l;
        }

        static N.APPBARDATA Abd(IntPtr tray) { N.APPBARDATA d = new N.APPBARDATA(); d.cbSize = Marshal.SizeOf(d); d.hWnd = tray; return d; }

        public static void Apply()
        {
            try { if (Cfg.ReplaceTaskbar) Hide(); else if (hidden) Restore(); } catch (Exception e) { App.Log(e); }
        }

        /// <summary>Safe to repeat. Also called when Explorer restarts with a fresh taskbar.</summary>
        public static void Hide()
        {
            IntPtr tray = N.FindWindow("Shell_TrayWnd", null);
            if (tray == IntPtr.Zero) return;
            N.APPBARDATA d = Abd(tray);
            if (!hidden && !File.Exists(StateFile)) File.WriteAllText(StateFile, Found(ref d).ToString());
            hidden = true;
            Guard.Ensure();
            d.lParam = new IntPtr(1);
            N.SHAppBarMessage(10, ref d);
            if (peek == null) foreach (IntPtr h in Windows()) N.ShowWindow(h, 0);
            // Explorer shows its taskbar again now and then. This hears only "window shown" from Explorer's own process.
            if (hook != IntPtr.Zero) N.UnhookWinEvent(hook);
            uint pid; N.GetWindowThreadProcessId(tray, out pid);
            proc = OnShow;
            hook = N.SetWinEventHook(0x8002, 0x8002, IntPtr.Zero, proc, pid, 0, 0);
        }

        /// <summary>
        /// The taskbar's state before MacBar. Auto-hide may be left over from a copy of MacBar that ended badly, so it counts
        /// only when Windows has it stored as the user's own choice.
        /// </summary>
        static long Found(ref N.APPBARDATA d)
        {
            long now = N.SHAppBarMessage(4, ref d).ToInt64();
            byte[] b = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects3", "Settings", null) as byte[];
            return b != null && b.Length > 8 && (b[8] & 1) == 0 ? now & ~1L : now;
        }

        static void OnShow(IntPtr hk, uint ev, IntPtr hwnd, int obj, int child, uint th, uint time)
        {
            if (!hidden || obj != 0 || hwnd == IntPtr.Zero || DateTime.UtcNow < peekUntil) return;
            string c = N.ClassOf(hwnd);
            if (c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd") N.ShowWindow(hwnd, 0);
        }

        /// <summary>Shows the real taskbar for a few seconds, to reach the notification-area icons of other apps.</summary>
        public static void Peek()
        {
            if (!hidden) return;
            if (peek != null) { EndPeek(); return; }   // a second click ends it early
            Peeking = true; peekUntil = DateTime.UtcNow.AddSeconds(12);
            if (App.DockWin != null) N.ShowWindow(App.DockWin.H, 0);
            foreach (IntPtr h in Windows()) N.ShowWindow(h, 5);
            N.SetForegroundWindow(N.FindWindow("Shell_TrayWnd", null));   // focus slides an auto-hidden taskbar in without resizing windows
            N.Keys(0x5B, 'B');   // keyboard focus on the notification area
            peek = new System.Windows.Threading.DispatcherTimer(); peek.Interval = TimeSpan.FromSeconds(12);
            peek.Tick += delegate { EndPeek(); };
            peek.Start();
        }
        static System.Windows.Threading.DispatcherTimer peek;
        public static bool Peeking;

        static void EndPeek()
        {
            peek.Stop(); peek = null; peekUntil = DateTime.MinValue;
            if (hidden) foreach (IntPtr h in Windows()) N.ShowWindow(h, 0);
            Peeking = false;
            if (App.DockWin != null && Cfg.Dock && !App.IsFullScreen) N.ShowWindow(App.DockWin.H, 4);
        }

        /// <summary>Puts the taskbar back exactly as it was found. Also run by the guard after a crash.</summary>
        public static void Restore()
        {
            hidden = false;
            if (hook != IntPtr.Zero) { N.UnhookWinEvent(hook); hook = IntPtr.Zero; }
            if (!File.Exists(StateFile)) return;
            long was; long.TryParse(File.ReadAllText(StateFile), out was);
            foreach (IntPtr h in Windows())
            {
                N.APPBARDATA d = Abd(h); d.lParam = new IntPtr(was);
                N.SHAppBarMessage(10, ref d);
                N.ShowWindow(h, 5);
            }
            File.Delete(StateFile);
        }
    }

    /// <summary>
    /// A second, idle MacBar.exe that only waits for this process to end. If MacBar is killed or crashes, it brings back
    /// the taskbar, the screen colours and the proxy setting. It loads no user interface, so it costs almost nothing.
    /// </summary>
    static class Guard
    {
        static bool started;

        public static void Ensure()
        {
            if (started) return; started = true;
            try
            {
                ProcessStartInfo p = new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, "--guard " + Process.GetCurrentProcess().Id);
                p.UseShellExecute = false;
                using (Process.Start(p)) { }
            }
            catch (Exception e) { App.Log(e); }
        }

        [DllImport("kernel32.dll")] public static extern bool SetProcessWorkingSetSize(IntPtr p, IntPtr min, IntPtr max);
        [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);

        public static void Run(string pid)
        {
            uint id;
            if (!uint.TryParse(pid, out id)) return;
            IntPtr h = N.OpenProcess(0x100000, false, id);
            if (h != IntPtr.Zero)
            {
                SetProcessWorkingSetSize(new IntPtr(-1), new IntPtr(-1), new IntPtr(-1));
                WaitForSingleObject(h, 0xFFFFFFFF);
                N.CloseHandle(h);
            }
            Thread.Sleep(400);
            if (Exists("MacBar.SingleInstance")) return;   // already running again and in charge
            try { Taskbar.Restore(); } catch (Exception e) { App.Log(e); }
            try { Rest(); } catch (Exception e) { App.Log(e); }
        }

        static bool Exists(string mutex) { Mutex m; if (!Mutex.TryOpenExisting(mutex, out m)) return false; m.Dispose(); return true; }

        // Separate method, so the tools' code is loaded only when it is needed.
        static void Rest()
        {
            if (WifiKit.Combine.Active && !Exists("WiFiToolkitCombining")) { WifiKit.Combine.SystemOff(); WifiKit.Extra.HealAll(); }
            Cfg.Load();
            if (Cfg.DisplayOn && !Exists(Screen.Key)) { Screen.FindFolder(); DisplayTuner.Driver.Recover(); }
        }
    }

    /// <summary>Where MacBar keeps small state files: next to the exe, or in AppData when that folder is read-only.</summary>
    static class Data
    {
        static string dir;
        public static string Dir
        {
            get
            {
                if (dir == null) { dir = Path.Combine(Path.GetDirectoryName(Cfg.FilePath), "data"); Directory.CreateDirectory(dir); }
                return dir;
            }
        }
    }
}
