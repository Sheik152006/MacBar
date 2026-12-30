using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

[assembly: AssemblyTitle("MacBar")]
[assembly: AssemblyDescription("MacBar")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace MacBar
{
    static class App
    {
        public const string WindowTitle = "MacBarMain";
        public static readonly IntPtr CopyId = new IntPtr(0x4D42);
        public static BarWindow Bar;
        public static IslandWindow IslandWin;
        public static DockWindow DockWin;
        public static bool IsFullScreen, Closing;
        static Dispatcher ui;
        static DispatcherTimer themeTimer;

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--guard") { Guard.Run(args[1]); return 0; }
            if (args.Length > 1 && args[0] == "--admin") return TuneHelper(args);
            if (args.Length > 1 && args[0] == "--wifi-admin") return WifiHelper(args);
            bool mine;
            using (Mutex m = new Mutex(true, "MacBar.SingleInstance", out mine))
            {
                string cmd = args.Length == 2 && args[0] == "--open" ? args[1] : args.Length == 1 && args[0] == "--quit" ? "quit" : null;
                // The other copy may still be starting, or be about to end: hand the command over, or take its place.
                for (int i = 0; !mine && i < 60; i++)
                {
                    if (Forward(cmd ?? "settings")) return 0;
                    try { mine = m.WaitOne(100); } catch (AbandonedMutexException) { mine = true; }
                }
                if (!mine) return 1;
                if (cmd == "quit") return 0;
                Run(cmd);
            }
            return 0;
        }

        // Elevated one-shot helpers. Separate methods, so each loads only its own code.
        static int TuneHelper(string[] a) { return PcTuneUp.Admin.Handle(Rest(a)); }
        static int WifiHelper(string[] a) { return WifiKit.Admin.Exec(Rest(a)); }
        static string[] Rest(string[] a) { string[] r = new string[a.Length - 1]; Array.Copy(a, 1, r, 0, r.Length); return r; }

        static void Run(string cmd)
        {
            try
            {
                System.Runtime.ProfileOptimization.SetProfileRoot(AppDomain.CurrentDomain.BaseDirectory);
                System.Runtime.ProfileOptimization.StartProfile("MacBar.profile");   // background JIT on the next launches
            }
            catch (Exception) { }   // only a startup speed-up
            N.SetCurrentProcessExplicitAppUserModelID("MacBar");
            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ui = app.Dispatcher;
            // Async work started before app.Run must still come back to this thread.
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(ui));
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) { Log(e.ExceptionObject as Exception); Screen.Stop(); };
            app.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e) { Log(e.Exception); e.Handled = true; };
            app.SessionEnding += delegate { Cleanup(); };
            app.Exit += delegate { Cleanup(); };

            // These windows are tiny: the CPU rasterizer measured lower memory and CPU than Direct3D, and lets the GPU sleep.
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
            Cfg.Load(); Battery.Refresh(); T.Load();
            Audio.Init();
            Bar = new BarWindow(); Bar.Show();
            IslandWin = new IslandWindow(); IslandWin.Apply();
            Taskbar.Apply();   // before the Dock, which takes its place
            DockWin = new DockWindow(); DockWin.Apply();
            Cfg.Changed += Apply;
            bool low = Cfg.LowPowerNow;
            Battery.Changed += delegate { if (low != Cfg.LowPowerNow) { low = Cfg.LowPowerNow; Bar.Build(); IslandWin.Apply(); } };
            Pop.Changed += Trim; Trim();
            // Everything slower starts after the bar is on screen.
            ui.BeginInvoke(DispatcherPriority.Background, new Action(delegate { Net.Init(); NowPlaying.Init(); Privacy.Init(); Screen.Resume(); if (cmd != null) Command(cmd); }));
            app.Run();
        }

        /// <summary>Handles "MacBar.exe --open name", so panels and playback can be bound to shortcuts.</summary>
        public static void Command(string c)
        {
            if (c == "quit") Quit();
            else if (c == "island") IslandWin.Toggle();
            else if (c == "playpause") NowPlaying.Toggle();
            else if (c == "next") NowPlaying.Next();
            else if (c == "previous") NowPlaying.Prev();
            else if (c == "mymusic") Library.PlayAll();
            else Bar.Open(Panels.Tab(c), false);
        }

        /// <summary>True when the running copy accepted the command.</summary>
        static bool Forward(string cmd)
        {
            IntPtr h = N.FindWindow(null, WindowTitle), took;
            if (h == IntPtr.Zero) return false;
            N.COPYDATA d = new N.COPYDATA();
            d.dwData = CopyId; d.cbData = cmd.Length * 2; d.lpData = Marshal.StringToHGlobalUni(cmd);
            try { return N.SendMessageTimeout(h, 0x4A, IntPtr.Zero, ref d, 2, 3000, out took) != IntPtr.Zero && took != IntPtr.Zero; }
            finally { Marshal.FreeHGlobal(d.lpData); }
        }

        static void Apply()
        {
            bool dark = T.Dark;
            T.Load();
            Bar.Build(); Bar.Dock(); IslandWin.Apply(); Taskbar.Apply(); DockWin.Apply(); Privacy.Init(); Privacy.Float();
            if (dark != T.Dark) SettingsWindow.Rebuild();
        }

        /// <summary>Windows sends several theme messages per switch; apply once.</summary>
        public static void QueueTheme()
        {
            if (themeTimer == null)
            {
                themeTimer = new DispatcherTimer(); themeTimer.Interval = TimeSpan.FromMilliseconds(150);
                themeTimer.Tick += delegate { themeTimer.Stop(); string open = Pop.Id; Apply(); if (open != null) Bar.Open(open, false); };
            }
            themeTimer.Stop(); themeTimer.Start();
        }

        public static void FullScreen(bool on)
        {
            if (on == IsFullScreen) return;
            IsFullScreen = on;
            ui.BeginInvoke(new Action(delegate
            {
                Pop.Dismiss();
                N.ShowWindow(Bar.H, on ? 0 : 4);
                if (Cfg.Dock) N.ShowWindow(DockWin.H, on ? 0 : 4);
                if (Cfg.Island) { if (on) IslandWin.Hide(); else IslandWin.Apply(); }
                Privacy.Float();
            }));
        }

        static DispatcherTimer trim;
        /// <summary>
        /// Start-up and panels touch far more memory than the resting bar needs. Ten seconds after either, it goes back
        /// to Windows once. Never on a repeating timer: that would only cause page faults.
        /// </summary>
        public static void Trim()
        {
            if (trim == null)
            {
                trim = new DispatcherTimer(DispatcherPriority.Background); trim.Interval = TimeSpan.FromSeconds(10);
                trim.Tick += delegate
                {
                    trim.Stop(); if (Pop.Id != null || SettingsWindow.IsOpen) return;
                    GC.Collect(); GC.WaitForPendingFinalizers();
                    IntPtr all = new IntPtr(-1); Guard.SetProcessWorkingSetSize(all, all, all);
                };
            }
            trim.Stop(); if (Pop.Id == null) trim.Start();
        }

        public static void Quit() { Closing = true; Application.Current.Shutdown(); }

        static bool cleaned;
        static void Cleanup()
        {
            Closing = true;
            if (cleaned) return; cleaned = true;
            if (DockWin != null) DockWin.Undock();
            try { Taskbar.Restore(); } catch (Exception e) { Log(e); }
            Wifi.ShareOff(true); Screen.Stop();
            if (KeepAwake.On) KeepAwake.Set(false);
            Library.Dispose();
            if (Bar != null) Bar.Undock();
        }

        public static void Post(Action a) { if (ui != null && !ui.HasShutdownStarted) ui.BeginInvoke(DispatcherPriority.Normal, a); }

        static readonly object logLock = new object();
        public static void Log(Exception e)
        {
            try
            {
                lock (logLock)
                {
                    string p = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "MacBar.log");
                    if (File.Exists(p) && new FileInfo(p).Length > 200000) File.Delete(p);
                    File.AppendAllText(p, DateTime.Now.ToString("s") + " " + e + Environment.NewLine);
                }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
