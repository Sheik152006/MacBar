using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MacBar
{
    class BatteryIcon : FrameworkElement
    {
        public BatteryIcon() { Width = 27; Height = 13; VerticalAlignment = VerticalAlignment.Center; }
        protected override void OnRender(DrawingContext d)
        {
            Pen p = new Pen(T.Fg2, 1); p.Freeze();
            d.DrawRoundedRectangle(null, p, new Rect(0.5, 0.5, 23, 12), 3.5, 3.5);
            d.DrawRoundedRectangle(T.Fg2, null, new Rect(25, 4.5, 1.6, 4), 0.8, 0.8);
            Brush f = Battery.Plugged ? T.Green : Battery.Percent <= 20 ? T.Red : T.Fg;
            d.DrawRoundedRectangle(f, null, new Rect(2.2, 2.2, Math.Max(2, 19.6 * Battery.Percent / 100), 8.6), 2, 2);
        }
    }

    /// <summary>The two-slider Control Center mark.</summary>
    class ControlIcon : FrameworkElement
    {
        public ControlIcon() { Width = 17; Height = 14; VerticalAlignment = VerticalAlignment.Center; }
        protected override void OnRender(DrawingContext d)
        {
            Pen p = new Pen(T.Fg, 1.2); p.Freeze();
            d.DrawRoundedRectangle(null, p, new Rect(0.6, 0.6, 15.8, 5.4), 2.7, 2.7);
            d.DrawEllipse(T.Fg, null, new Point(13.2, 3.3), 1.9, 1.9);
            d.DrawRoundedRectangle(T.Fg, null, new Rect(0, 7.8, 17, 6.2), 3.1, 3.1);
            d.DrawEllipse(T.Dark ? T.Black : T.White, null, new Point(3.4, 10.9), 1.9, 1.9);
        }
    }

    class LogoIcon : FrameworkElement
    {
        public LogoIcon() { Width = 15; Height = 15; VerticalAlignment = VerticalAlignment.Center; }
        protected override void OnRender(DrawingContext d)
        {
            for (int i = 0; i < 4; i++) d.DrawRoundedRectangle(T.Fg, null, new Rect(i % 2 * 8, i / 2 * 8, 7, 7), 2.2, 2.2);
        }
    }

    class BarWindow : Bare
    {
        const int WM_APPBAR = 0x8001;
        const int ESC_ID = 7;
        readonly Dictionary<string, Btn> items = new Dictionary<string, Btn>();
        readonly DispatcherTimer clock = new DispatcherTimer(DispatcherPriority.Background), stats = new DispatcherTimer(DispatcherPriority.Background);
        N.WinEventProc hookProc;   // field keeps the delegate alive for native code
        IntPtr hook;
        int taskbarCreated;
        bool docked, watching;
        TextBlock appName, clockText, wifiIcon, volIcon, cpuText, memText, netText, batText;
        BatteryIcon batIcon;
        FrameworkElement batItem, awakeItem;
        PrivacyDots marks; Btn markItem;

        public static IntPtr Target;           // last real app window
        static string targetPath = "";
        static readonly Dictionary<string, string> names = new Dictionary<string, string>();

        public BarWindow()
        {
            Title = App.WindowTitle;
            Left = 0; Top = 0; Width = N.ScreenW; Height = Cfg.BarHeight;
            Build();
            clock.Tick += delegate { Tick(); };
            stats.Tick += delegate { UpdateStats(); };
            Net.Changed += delegate { wifiIcon.Text = Net.Glyph; };
            Audio.Changed += delegate { volIcon.Text = Audio.Glyph; };
            Battery.Changed += UpdateBattery;
            KeepAwake.Changed += delegate { awakeItem.Visibility = KeepAwake.On ? Visibility.Visible : Visibility.Collapsed; };
            Privacy.Changed += SyncMarks;
            Pop.Changed += delegate { foreach (var k in items) k.Value.Held = k.Key == Pop.Id; };
        }

        // ── Content

        public void Build()
        {
            items.Clear();
            StackPanel left = U.Row(), right = U.Row();
            right.HorizontalAlignment = HorizontalAlignment.Right;
            left.Margin = new Thickness(8, 0, 0, 0); right.Margin = new Thickness(0, 0, 8, 0);

            Add(left, "menu:logo", new LogoIcon(), "Main menu");
            appName = U.Text("Desktop", 13, T.Fg, true); appName.MaxWidth = 170;
            Add(left, "menu:app", appName, "App menu");
            if (Cfg.AppMenus)
                foreach (string m in new[] { "File", "Edit", "View", "Go", "Window" })
                    Add(left, "menu:" + m.ToLower(), U.Text(m, 13, T.Fg), m + " menu");

            cpuText = Stat(right, Cfg.ShowCpu, "\uE950", 34, "stats");
            memText = Stat(right, Cfg.ShowMemory, "\uEEA0", 34, "stats");
            netText = Stat(right, Cfg.ShowNetSpeed, "\uE896", 66, "stats");

            if (Cfg.ShowTray && Cfg.ReplaceTaskbar) Add(right, "tray", U.Icon("\uE70E", 10, T.Fg), "Show icons of background apps");
            awakeItem = Add(right, "awake", U.Icon("\uEC32", 14, T.Orange), "Keep awake is on. Click to turn off");
            awakeItem.Visibility = KeepAwake.On ? Visibility.Visible : Visibility.Collapsed;

            batIcon = new BatteryIcon(); batText = U.Text("", 12, T.Fg); batText.Margin = new Thickness(0, 0, 6, 0);
            if (!Cfg.BatteryPercent) batText.Visibility = Visibility.Collapsed;
            batItem = Add(right, "battery", U.Row(batText, batIcon), "Battery");
            wifiIcon = U.Icon(Net.Glyph, 14, T.Fg);
            Add(right, "wifi", wifiIcon, "Wi-Fi").Visibility = Cfg.ShowWifi ? Visibility.Visible : Visibility.Collapsed;
            volIcon = U.Icon(Audio.Glyph, 14, T.Fg);
            Btn v = Add(right, "sound", volIcon, "Sound");
            v.Visibility = Cfg.ShowVolume ? Visibility.Visible : Visibility.Collapsed;
            v.MouseWheel += delegate(object s, MouseWheelEventArgs e) { Audio.Set(Audio.Volume + (e.Delta > 0 ? 0.02 : -0.02)); };
            if (Cfg.ShowSearch) Add(right, "search", U.Icon("\uE721", 13, T.Fg), "Search");
            marks = new PrivacyDots(); markItem = Add(right, "privacy", marks, ""); SyncMarks();
            Add(right, "control", new ControlIcon(), "Control Center");
            clockText = U.Text("", 13, T.Fg);
            Add(right, "calendar", clockText, "Date and calendar");

            Grid g = new Grid(); g.Background = Brushes.Transparent;
            g.Children.Add(left); g.Children.Add(right);
            Content = g;
            UpdateBattery();
            if (H != IntPtr.Zero) { Backdrop(T.BarTint, false); ShowApp(); Tick(); StartStats(); }
        }

        void SyncMarks()
        {
            marks.Sync(); markItem.Visibility = Privacy.Any ? Visibility.Visible : Visibility.Collapsed;
            if (Privacy.Any) markItem.Tip = Privacy.Summary + ": " + string.Join(", ", Privacy.Now.ConvertAll(u => u.App).ToArray());
        }

        Btn Add(StackPanel to, string id, UIElement child, string label)
        {
            Btn b = new Btn(child, 5, delegate { Open(id, true); });
            b.Padding = new Thickness(8, 0, 8, 0); b.Margin = new Thickness(0, 3, 0, 3);
            b.Label = label;
            // Like macOS: with one menu open, sliding along the bar opens its neighbours.
            b.MouseEnter += delegate { if (id.StartsWith("menu") && Pop.Id != null && Pop.Id.StartsWith("menu") && Pop.Id != id) Open(id, false); };
            items[id] = b; to.Children.Add(b);
            return b;
        }

        TextBlock Stat(StackPanel to, bool on, string glyph, double w, string id)
        {
            TextBlock t = U.Text("", 12, T.Fg); t.Width = w; t.Margin = new Thickness(5, 0, 0, 0); t.TextAlignment = TextAlignment.Right;
            if (on)
            {
                Btn b = new Btn(U.Row(U.Icon(glyph, 12, T.Fg2), t), 5, delegate { N.Run("taskmgr.exe"); });
                b.Padding = new Thickness(6, 0, 6, 0); b.Margin = new Thickness(0, 3, 0, 3); b.Tip = "Open Task Manager";
                to.Children.Add(b);
            }
            return t;
        }

        /// <summary>Opens a menu or panel by id; also the target of "MacBar.exe --open id".</summary>
        public void Open(string id, bool toggle)
        {
            if (id == "none") { Pop.Dismiss(); return; }
            if (id == "awake") { KeepAwake.Set(false); return; }
            if (id == "tray") { Pop.Dismiss(); Taskbar.Peek(); return; }
            if (id == "search") { Pop.Dismiss(); N.Keys(0x5B, 0x53); return; }
            if (id == "settings") { Pop.Dismiss(); SettingsWindow.Open(); return; }
            Func<FrameworkElement> f = null; Btn a; bool right = true;
            if (!items.TryGetValue(id, out a)) a = items["control"];
            if (a.Visibility != Visibility.Visible) a = items["control"];
            switch (id)
            {
                case "control": f = Panels.Control; break;
                case "music": f = Panels.Music; break;
                case "calendar": f = Panels.CalendarPanel; break;
                case "battery": f = Panels.BatteryPanel; break;
                case "wifi": f = Panels.WifiPanel; break;
                case "display": f = Panels.Display; break;
                case "tuneup": f = Panels.TunePanel; break;
                case "sound": f = Panels.Sound; break;
                case "bluetooth": f = Panels.BluetoothPanel; break;
                case "privacy": f = Panels.PrivacyPanel; break;
                case "timer": f = Panels.Timer; break;
                case "about": f = Panels.About; a = items["menu:logo"]; right = false; break;
                case "menu:logo": f = delegate { return Menu.Build(LogoMenu()); }; right = false; break;
                case "menu:app": f = delegate { return Menu.Build(AppMenu()); }; right = false; break;
                case "menu:file": f = delegate { return Menu.Build(FileMenu()); }; right = false; break;
                case "menu:edit": f = delegate { return Menu.Build(EditMenu()); }; right = false; break;
                case "menu:view": f = delegate { return Menu.Build(ViewMenu()); }; right = false; break;
                case "menu:go": f = delegate { return Menu.Build(GoMenu()); }; right = false; break;
                case "menu:window": f = delegate { return Menu.Build(WindowMenu()); }; right = false; break;
            }
            if (f == null) return;
            if (toggle) Pop.Toggle(id, a, right, f); else Pop.Open(id, a, right, f);
        }

        // ── Menus. App commands are real key presses sent to the app in front, which never loses focus.

        static Action Send(params int[] k) { return delegate { N.Keys(k); }; }
        static Action Go(string p) { return delegate { N.Run(p); }; }
        const int CTRL = 0x11, SHIFT = 0x10, WIN = 0x5B;

        static IEnumerable<MI> LogoMenu()
        {
            return new[] {
                new MI("About This PC", delegate { App.Bar.Open("about", false); }), MI.Line,
                new MI("System Settings…", Go("ms-settings:")), new MI("Microsoft Store…", Go("ms-windows-store:")), new MI("Task Manager", Go("taskmgr.exe")), MI.Line,
                new MI("MacBar Settings…", SettingsWindow.Open), MI.Line,
                new MI("Sleep", delegate { N.SetSuspendState(false, false, false); }),
                new MI("Restart…", delegate { N.Run("shutdown.exe", "/r /t 0"); }).Ask(),
                new MI("Shut Down…", delegate { N.Run("shutdown.exe", "/s /t 0"); }).Ask(), MI.Line,
                new MI("Lock Screen", "Win L", delegate { N.LockWorkStation(); }),
                new MI("Log Out…", delegate { N.Run("shutdown.exe", "/l"); }).Ask(), MI.Line,
                new MI("Quit MacBar", App.Quit) };
        }

        IEnumerable<MI> AppMenu()
        {
            IntPtr t = Target; string n = appName.Text, path = targetPath; bool no = !N.IsWindow(t);
            return new[] {
                new MI("New Window", delegate { string id = Shell.AppIdOf(t); if (id.IndexOf('!') > 0) N.Run("shell:AppsFolder\\" + id); else N.Run(path); }).Disabled(no || path.Length == 0),
                new MI("Show in File Explorer", delegate { N.Run("explorer.exe", "/select,\"" + path + "\""); }).Disabled(path.Length == 0), MI.Line,
                new MI("Hide " + n, delegate { N.ShowWindowAsync(t, 6); }).Disabled(no),
                new MI("Hide Others", "Win Home", Send(WIN, 0x24)).Disabled(no), MI.Line,
                new MI("Quit " + n, "Alt F4", delegate { N.PostMessage(t, 0x10, IntPtr.Zero, IntPtr.Zero); }).Disabled(no),
                new MI("Force quit " + n, delegate { Kill(t); }).Ask().Disabled(no || IsShell(path)) };
        }

        static bool IsShell(string path) { return path.EndsWith("explorer.exe", StringComparison.OrdinalIgnoreCase); }

        static void Kill(IntPtr h)
        {
            uint pid = N.OwnerOf(h);
            try { if (pid != 0) using (Process p = Process.GetProcessById((int)pid)) p.Kill(); } catch (Exception e) { App.Log(e); }
        }

        static IEnumerable<MI> FileMenu()
        {
            return new[] { new MI("New", "Ctrl N", Send(CTRL, 'N')), new MI("Open…", "Ctrl O", Send(CTRL, 'O')), MI.Line,
                new MI("Save", "Ctrl S", Send(CTRL, 'S')), new MI("Save As…", "Ctrl Shift S", Send(CTRL, SHIFT, 'S')), MI.Line,
                new MI("Print…", "Ctrl P", Send(CTRL, 'P')), new MI("Close Tab", "Ctrl W", Send(CTRL, 'W')) };
        }
        static IEnumerable<MI> EditMenu()
        {
            return new[] { new MI("Undo", "Ctrl Z", Send(CTRL, 'Z')), new MI("Redo", "Ctrl Y", Send(CTRL, 'Y')), MI.Line,
                new MI("Cut", "Ctrl X", Send(CTRL, 'X')), new MI("Copy", "Ctrl C", Send(CTRL, 'C')), new MI("Paste", "Ctrl V", Send(CTRL, 'V')),
                new MI("Clipboard History", "Win V", Send(WIN, 'V')), new MI("Select All", "Ctrl A", Send(CTRL, 'A')), MI.Line,
                new MI("Find…", "Ctrl F", Send(CTRL, 'F')), new MI("Emoji & Symbols", "Win .", Send(WIN, 0xBE)) };
        }
        static IEnumerable<MI> ViewMenu()
        {
            return new[] { new MI("Zoom In", "Ctrl +", Send(CTRL, 0xBB)), new MI("Zoom Out", "Ctrl −", Send(CTRL, 0xBD)), new MI("Actual Size", "Ctrl 0", Send(CTRL, '0')), MI.Line,
                new MI("Reload", "F5", Send(0x74)), new MI("Full Screen", "F11", Send(0x7A)) };
        }
        static IEnumerable<MI> GoMenu()
        {
            List<MI> l = new List<MI>();
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            l.Add(new MI("Home", Go(home)));
            l.Add(new MI("Desktop", Go("shell:Desktop"))); l.Add(new MI("Documents", Go("shell:Personal")));
            l.Add(new MI("Downloads", Go("shell:Downloads"))); l.Add(new MI("Pictures", Go("shell:My Pictures"))); l.Add(new MI("Music", Go("shell:My Music")));
            l.Add(MI.Line);
            l.Add(new MI("This PC", Go("shell:MyComputerFolder"))); l.Add(new MI("Applications", Go("shell:AppsFolder"))); l.Add(new MI("Recycle Bin", Go("shell:RecycleBinFolder")));
            return l;
        }
        static IEnumerable<MI> WindowMenu()
        {
            IntPtr t = Target; bool no = !N.IsWindow(t); bool top = !no && N.IsTopmost(t);
            return new[] {
                new MI("Minimize", delegate { N.ShowWindowAsync(t, 6); }).Disabled(no),
                new MI("Zoom", delegate { N.ShowWindowAsync(t, N.IsZoomed(t) ? 9 : 3); }).Disabled(no),
                new MI("Center", delegate { N.Center(t); }).Disabled(no), MI.Line,
                new MI("Left Half", delegate { N.Tile(t, 0, 0, .5, 1); }).Disabled(no), new MI("Right Half", delegate { N.Tile(t, .5, 0, .5, 1); }).Disabled(no),
                new MI("Top Half", delegate { N.Tile(t, 0, 0, 1, .5); }).Disabled(no), new MI("Bottom Half", delegate { N.Tile(t, 0, .5, 1, .5); }).Disabled(no), MI.Line,
                new MI("Keep on Top", delegate { N.SetWindowPos(t, top ? N.NOTOPMOST : N.TOPMOST, 0, 0, 0, 0, N.SWP_NOMOVE | N.SWP_NOSIZE | N.SWP_NOACTIVATE | N.SWP_ASYNC); }).Checked(top).Disabled(no), MI.Line,
                new MI("Mission Control", "Win Tab", Send(WIN, 9)), new MI("Show Desktop", "Win D", Send(WIN, 'D')) };
        }

        // ── Live values

        void Tick()
        {
            DateTime n = DateTime.Now;
            string t = n.ToString((Cfg.Clock24 ? "HH:mm" : "h:mm") + (Cfg.ClockSeconds ? ":ss" : "") + (Cfg.Clock24 ? "" : " tt"));
            clockText.Text = (Cfg.ClockDate ? n.ToString("ddd d MMM") + "   " : "") + t;
            if (!Cfg.ClockSeconds || n.Second == 0) { Battery.Refresh(); if (Net.Kind == 1) Net.Refresh(); }
            // Sleep exactly until the displayed text next changes.
            int ms = Cfg.ClockSeconds ? 1000 - n.Millisecond : 60000 - n.Second * 1000 - n.Millisecond;
            clock.Interval = TimeSpan.FromMilliseconds(ms + 15);
            if (!clock.IsEnabled) clock.Start();
        }

        void UpdateBattery()
        {
            batText.Text = Battery.Percent + "%";
            batIcon.InvalidateVisual();
            batItem.Visibility = Battery.Present && Cfg.ShowBattery ? Visibility.Visible : Visibility.Collapsed;
        }

        void StartStats()
        {
            stats.Stop();
            if (!(Cfg.ShowCpu || Cfg.ShowMemory || Cfg.ShowNetSpeed)) return;
            stats.Interval = TimeSpan.FromSeconds(Cfg.LowPowerNow ? 5 : 2);
            stats.Start(); UpdateStats();
        }

        void UpdateStats()
        {
            if (Cfg.ShowCpu) cpuText.Text = Stats.Cpu() + "%";
            if (Cfg.ShowMemory) memText.Text = Stats.Memory().Load + "%";
            if (Cfg.ShowNetSpeed) { double d, u; Net.Speed(out d, out u); netText.Text = Stats.Rate(d); }
        }

        void OnForeground(IntPtr h, uint ev, IntPtr hwnd, int obj, int child, uint th, uint time)
        {
            if (hwnd == IntPtr.Zero || hwnd != N.GetForegroundWindow()) return;
            string cls = N.ClassOf(hwnd);
            if (cls.StartsWith("Shell_") || cls == "XamlExplorerHostIslandWindow" || cls == "ForegroundStaging" || cls == "Windows.UI.Core.CoreWindow") return;
            Target = cls == "Progman" || cls == "WorkerW" ? IntPtr.Zero : hwnd;
            ShowApp();
            if (App.DockWin != null) App.DockWin.Refresh();
        }

        void ShowApp()
        {
            if (Target == IntPtr.Zero) { targetPath = ""; appName.Text = "Desktop"; return; }
            string path = N.PathOf(Target), name;
            targetPath = path;
            if (path.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)) { targetPath = ""; name = N.TitleOf(Target); }
            else if (path.Length == 0) name = N.TitleOf(Target);
            else if (IsShell(path)) name = "Explorer";
            else if (!names.TryGetValue(path, out name))
            {
                name = null;
                try { name = FileVersionInfo.GetVersionInfo(path).FileDescription; } catch (FileNotFoundException) { }
                if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileNameWithoutExtension(path);
                names[path] = name.Trim();
            }
            appName.Text = string.IsNullOrWhiteSpace(name) ? "App" : name.Trim();
        }

        // ── Docking and system messages

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            Backdrop(T.BarTint, false);
            taskbarCreated = N.RegisterWindowMessage("TaskbarCreated");
            Dock();
            hookProc = OnForeground;
            hook = N.SetWinEventHook(3, 3, IntPtr.Zero, hookProc, 0, 0, 2);   // foreground changes, skip own process
            OnForeground(IntPtr.Zero, 3, N.GetForegroundWindow(), 0, 0, 0, 0);
            Tick(); StartStats();
        }

        N.APPBARDATA Abd() { N.APPBARDATA d = new N.APPBARDATA(); d.cbSize = Marshal.SizeOf(d); d.hWnd = H; d.uCallbackMessage = WM_APPBAR; d.uEdge = 1; return d; }

        /// <summary>Reserves the top strip like the taskbar does, so maximized windows sit below the bar.</summary>
        public void Dock()
        {
            N.APPBARDATA d = Abd();
            if (!docked) { N.SHAppBarMessage(0, ref d); docked = true; }
            Place();
        }

        void Place()
        {
            double s = Scale;
            int w = N.GetSystemMetrics(0), h = (int)Math.Round(Cfg.BarHeight * s);
            N.APPBARDATA d = Abd();
            d.rc.R = w; d.rc.B = h;
            N.SHAppBarMessage(2, ref d);
            d.rc.B = d.rc.T + h;
            N.SHAppBarMessage(3, ref d);
            N.SetWindowPos(H, N.TOPMOST, d.rc.L, d.rc.T, d.rc.R - d.rc.L, h, N.SWP_NOACTIVATE);
            if (App.IslandWin != null) App.IslandWin.Place();
        }

        public void Undock()
        {
            if (hook != IntPtr.Zero) { N.UnhookWinEvent(hook); hook = IntPtr.Zero; }
            if (!docked) return;
            N.APPBARDATA d = Abd(); N.SHAppBarMessage(1, ref d); docked = false;
        }

        /// <summary>While a popup is open, watch for clicks elsewhere via raw input. Unlike a mouse hook it cannot slow the pointer.</summary>
        public void WatchOutside(bool on)
        {
            if (on == watching) return;
            watching = on;
            N.RAWDEV r = new N.RAWDEV(); r.Page = 1; r.Usage = 2; r.Flags = on ? 0x100 : 1; r.Hwnd = on ? H : IntPtr.Zero;
            N.RegisterRawInputDevices(new[] { r }, 1, Marshal.SizeOf(r));
            if (on) N.RegisterHotKey(H, ESC_ID, 0, 0x1B); else N.UnregisterHotKey(H, ESC_ID);
        }

        readonly byte[] raw = new byte[128];
        static readonly uint me = (uint)Process.GetCurrentProcess().Id;

        void OnRaw(IntPtr l)
        {
            int size = raw.Length;
            if (N.GetRawInputData(l, 0x10000003, raw, ref size, 8 + 2 * IntPtr.Size) <= 0 || raw[0] != 0) return;
            if ((raw[28] & 0x15) == 0) return;   // left, right or middle button down
            N.POINT p; uint pid;
            N.GetCursorPos(out p);
            N.GetWindowThreadProcessId(N.WindowFromPoint(p), out pid);
            if (pid != me) Dispatcher.BeginInvoke(new Action(Pop.Dismiss));
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { base.OnMouseLeftButtonDown(e); Pop.Dismiss(); }
        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) { base.OnMouseRightButtonUp(e); Open("settings", false); }

        protected override IntPtr Wnd(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            switch (msg)
            {
                case 0xFF: OnRaw(l); break;
                case 0x312: if (w.ToInt32() == ESC_ID) Pop.Dismiss(); break;
                case WM_APPBAR:
                    if (w.ToInt32() == 1) Dispatcher.BeginInvoke(new Action(Place));
                    else if (w.ToInt32() == 2) App.FullScreen(l != IntPtr.Zero);
                    handled = true; break;
                case 0x7E:   // display change
                case 0x2E0:  // DPI change
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { Pop.Dismiss(); Place(); if (App.DockWin != null) App.DockWin.Apply(); Privacy.Float(); })); break;
                case 0x218: Battery.Refresh(); Tick(); break;   // charger, sleep and wake
                case 0x1E: TimeZoneInfo.ClearCachedData(); System.Globalization.CultureInfo.CurrentCulture.ClearCachedData(); Tick(); break;   // clock or time zone changed
                case 0x1A:
                    if (l != IntPtr.Zero && Marshal.PtrToStringUni(l) == "ImmersiveColorSet") App.QueueTheme();
                    break;
                case 0x4A:
                    N.COPYDATA c = (N.COPYDATA)Marshal.PtrToStructure(l, typeof(N.COPYDATA));
                    if (c.dwData == App.CopyId && c.cbData > 0 && c.cbData < 256 && !App.Closing)
                    {
                        string cmd = Marshal.PtrToStringUni(c.lpData, c.cbData / 2);
                        Dispatcher.BeginInvoke(new Action(delegate { App.Command(cmd); }));
                        handled = true; return new IntPtr(1);
                    }
                    break;
                default:
                    if (msg == taskbarCreated) { docked = false; Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { Dock(); Taskbar.Apply(); if (App.DockWin != null) App.DockWin.Redock(); })); }   // Explorer restarted
                    break;
            }
            return base.Wnd(h, msg, w, l, ref handled);
        }
    }
}
