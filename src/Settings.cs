using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace MacBar
{
    /// <summary>Every change applies and saves immediately.</summary>
    class SettingsWindow : Window
    {
        static SettingsWindow cur;
        static string page = "General";
        readonly DispatcherTimer live = new DispatcherTimer();
        TextBlock usage; TimeSpan cpu0; DateTime at0;

        public static void Open(string on) { page = on; if (cur != null) cur.Build(); Open(); }
        public static void Open()
        {
            if (cur == null) { cur = new SettingsWindow(); cur.Show(); }
            cur.Activate();
        }
        public static bool IsOpen { get { return cur != null; } }
        public static void Rebuild() { if (cur != null) cur.Build(); }

        SettingsWindow()
        {
            Title = "MacBar Settings"; Width = 660; Height = 520; MinWidth = 560; MinHeight = 380; FontFamily = T.Font; UseLayoutRounding = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            live.Interval = TimeSpan.FromSeconds(2); live.Tick += delegate { Usage(); };
            Closed += delegate { cur = null; live.Stop(); App.Trim(); };
            SourceInitialized += delegate { Caption(); };
            Build();
        }

        void Caption() { IntPtr h = new WindowInteropHelper(this).Handle; int d = T.Dark ? 1 : 0; if (h != IntPtr.Zero) N.DwmSetWindowAttribute(h, 20, ref d, 4); }

        void Build()
        {
            Caption();
            Background = T.Solid; live.Stop(); usage = null;
            StackPanel nav = new StackPanel(); nav.Width = 164; nav.Margin = new Thickness(10, 12, 10, 12);
            string[,] pages = { { "General", "\uE713" }, { "Menu Bar", "\uE700" }, { "Dock", "\uE75B" }, { "Dynamic Island", "\uE91F" }, { "Music", "\uEC4F" }, { "Performance", "\uE9D9" } };
            for (int i = 0; i < pages.GetLength(0); i++)
            {
                string n = pages[i, 0]; bool on = n == page;
                TextBlock ic = U.Icon(pages[i, 1], 14, on ? T.White : T.Fg); ic.Width = 24;
                Btn b = new Btn(U.Row(ic, U.Text(n, 13, on ? T.White : T.Fg).M(6, 0, 0, 0)), 7, delegate { page = n; Build(); });
                b.Height = 32; b.Padding = new Thickness(6, 0, 6, 0); b.Margin = new Thickness(0, 1, 0, 1); b.Label = n; b.Focusable = true;
                if (on) { b.Hover = T.Accent; b.SetNormal(T.Accent); }
                nav.Children.Add(b);
            }
            StackPanel body = new StackPanel(); body.Margin = new Thickness(20, 16, 24, 20);
            body.Children.Add(U.Text(page, 20, T.Fg, true).M(0, 0, 0, 12));
            Fill(body);
            ScrollViewer s = new ScrollViewer(); s.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; s.Content = body; s.Focusable = false;
            Border left = new Border(); left.Child = nav; left.BorderBrush = T.Line; left.BorderThickness = new Thickness(0, 0, 1, 0);
            Content = U.Split(left, s, null);
        }

        void Fill(StackPanel p)
        {
            if (page == "General")
            {
                Group(p,
                    Row("Open at login", null, new Switch("Open at login", Cfg.LaunchAtLogin, delegate(bool v) { Cfg.LaunchAtLogin = v; })),
                    Row("Hide Windows taskbar", "Comes back when MacBar quits, even after a crash", Sw("Hide Windows taskbar", Cfg.ReplaceTaskbar, delegate(bool v) { Cfg.ReplaceTaskbar = v; })));
                Group(p,
                    Row("Appearance", null, Seg(new[] { "Auto", "Light", "Dark" }, Cfg.Theme, delegate(string v) { Cfg.Theme = v; })),
                    Row("Accent color", null, Colors_()),
                    Row("Bar height", null, Seg(new[] { "26", "30", "36" }, Cfg.BarHeight + "", delegate(string v) { Cfg.BarHeight = int.Parse(v); })));
            }
            else if (page == "Menu Bar")
            {
                Group(p, Row("App menus", "File, Edit, View, Go, Window", Sw("App menus", Cfg.AppMenus, delegate(bool v) { Cfg.AppMenus = v; })));
                Group(p,
                    Row("Battery", null, Sw("Battery", Cfg.ShowBattery, delegate(bool v) { Cfg.ShowBattery = v; })),
                    Row("Battery percentage", null, Sw("Battery percentage", Cfg.BatteryPercent, delegate(bool v) { Cfg.BatteryPercent = v; })),
                    Row("Wi-Fi", null, Sw("Wi-Fi", Cfg.ShowWifi, delegate(bool v) { Cfg.ShowWifi = v; })),
                    Row("Sound", "Scroll over the icon to change volume", Sw("Sound", Cfg.ShowVolume, delegate(bool v) { Cfg.ShowVolume = v; })),
                    Row("Search", null, Sw("Search", Cfg.ShowSearch, delegate(bool v) { Cfg.ShowSearch = v; })),
                    Row("Background app icons", "The arrow shows the Windows taskbar for 12 seconds", Sw("Background app icons", Cfg.ShowTray, delegate(bool v) { Cfg.ShowTray = v; })));
                Group(p,
                    Row("Camera, mic and location", "Green dot, orange dot and blue arrow while an app uses them", Sw("Camera, mic and location", Cfg.ShowPrivacy, delegate(bool v) { Cfg.ShowPrivacy = v; })),
                    Row("CPU usage", null, Sw("CPU usage", Cfg.ShowCpu, delegate(bool v) { Cfg.ShowCpu = v; })),
                    Row("Memory usage", null, Sw("Memory usage", Cfg.ShowMemory, delegate(bool v) { Cfg.ShowMemory = v; })),
                    Row("Download speed", null, Sw("Download speed", Cfg.ShowNetSpeed, delegate(bool v) { Cfg.ShowNetSpeed = v; })));
                Group(p,
                    Row("24-hour clock", null, Sw("24-hour clock", Cfg.Clock24, delegate(bool v) { Cfg.Clock24 = v; })),
                    Row("Show date", null, Sw("Show date", Cfg.ClockDate, delegate(bool v) { Cfg.ClockDate = v; })),
                    Row("Show seconds", "Updates every second instead of every minute", Sw("Show seconds", Cfg.ClockSeconds, delegate(bool v) { Cfg.ClockSeconds = v; })));
            }
            else if (page == "Dock")
            {
                Group(p,
                    Row("Show the Dock", null, Sw("Show the Dock", Cfg.Dock, delegate(bool v) { Cfg.Dock = v; })),
                    Row("Icon size", null, Seg(new[] { "Small", "Medium", "Large" }, Cfg.DockSize <= 34 ? "Small" : Cfg.DockSize >= 50 ? "Large" : "Medium", delegate(string v) { Cfg.DockSize = v == "Small" ? 32 : v == "Large" ? 52 : 40; })),
                    Row("Magnification", "Icons grow under the pointer", Sw("Magnification", Cfg.DockMagnify, delegate(bool v) { Cfg.DockMagnify = v; })),
                    Row("Hide the Dock", "Push the pointer to the bottom edge to bring it back", Seg(new[] { "When covered", "Always", "Never" }, Cfg.DockHide == "Covered" ? "When covered" : Cfg.DockHide, delegate(string v) { Cfg.DockHide = v == "When covered" ? "Covered" : v; })));
                Group(p,
                    Row("Downloads", null, Sw("Downloads", Cfg.DockDownloads, delegate(bool v) { Cfg.DockDownloads = v; })),
                    Row("Recycle Bin", null, Sw("Recycle Bin", Cfg.DockBin, delegate(bool v) { Cfg.DockBin = v; })));
                p.Children.Add(Note("Drag icons to rearrange them. Right-click an app to keep it in the Dock or remove it."));
            }
            else if (page == "Dynamic Island")
            {
                Group(p,
                    Row("Dynamic Island", null, Sw("Dynamic Island", Cfg.Island, delegate(bool v) { Cfg.Island = v; })),
                    Row("Expand on hover", "When off, click to expand", Sw("Expand on hover", Cfg.IslandHover, delegate(bool v) { Cfg.IslandHover = v; })),
                    Row("Hide when idle", null, Sw("Hide when idle", Cfg.IslandHideIdle, delegate(bool v) { Cfg.IslandHideIdle = v; })));
                Group(p,
                    Row("Volume changes", null, Sw("Volume changes", Cfg.IslandVolume, delegate(bool v) { Cfg.IslandVolume = v; })),
                    Row("New songs", null, Sw("New songs", Cfg.IslandTrack, delegate(bool v) { Cfg.IslandTrack = v; })),
                    Row("Charging and low battery", null, Sw("Charging and low battery", Cfg.IslandBattery, delegate(bool v) { Cfg.IslandBattery = v; })),
                    Row("Camera and mic in use", "Names the app when it starts", Sw("Camera and mic in use", Cfg.IslandPrivacy, delegate(bool v) { Cfg.IslandPrivacy = v; })));
            }
            else if (page == "Music")
            {
                Btn pick = Button("Choose…", Panels.PickFolder);
                Group(p, Row("Music folder", Library.Folder, pick));
                p.Children.Add(Note("The player also controls Spotify, browsers and any other app that reports what it is playing to Windows."));
            }
            else
            {
                Group(p,
                    Row("Low power mode", "Pauses the level bars, shortens animations, checks usage less often", Seg(new[] { "Auto", "On", "Off" }, Cfg.LowPower, delegate(string v) { Cfg.LowPower = v; })),
                    Row("Live level bars", "Moves with the music up to 10 times a second", Sw("Live level bars", Cfg.Visualizer, delegate(bool v) { Cfg.Visualizer = v; })),
                    Row("Animations", null, Sw("Animations", Cfg.Animations, delegate(bool v) { Cfg.Animations = v; })));
                usage = U.Text("Measuring…", 13, T.Fg2);
                Group(p, Row("MacBar is using", null, usage));
                p.Children.Add(Note("Auto turns low power mode on while you are on battery."));
                using (Process me = Process.GetCurrentProcess()) cpu0 = me.TotalProcessorTime;
                at0 = DateTime.UtcNow; live.Start();
            }
        }

        void Usage()
        {
            if (usage == null) return;
            using (Process me = Process.GetCurrentProcess())
            {
                TimeSpan c = me.TotalProcessorTime; DateTime n = DateTime.UtcNow;
                double pct = (c - cpu0).TotalMilliseconds / (n - at0).TotalMilliseconds / Environment.ProcessorCount * 100;
                cpu0 = c; at0 = n;
                usage.Text = pct.ToString("0.0") + "% CPU  ·  " + me.PrivateMemorySize64 / 1048576 + " MB";
            }
        }

        // ── Pieces

        static Switch Sw(string label, bool v, Action<bool> set) { return new Switch(label, v, delegate(bool x) { set(x); Cfg.Commit(); }); }

        static FrameworkElement Row(string title, string sub, FrameworkElement control)
        {
            StackPanel t = U.Col(U.Text(title, 13, T.Fg), null); t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(0, 0, 16, 0);
            if (sub != null) { TextBlock s = U.Text(sub, 11.5, T.Fg2); s.TextWrapping = TextWrapping.Wrap; t.Children.Add(s); }
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid g = U.Split(null, t, control); g.MinHeight = 40; g.Margin = new Thickness(12, 2, 12, 2);
            return g;
        }

        static void Group(StackPanel p, params FrameworkElement[] rows)
        {
            StackPanel s = new StackPanel();
            for (int i = 0; i < rows.Length; i++) { if (i > 0) s.Children.Add(U.Line().M(12, 0, 12, 0)); s.Children.Add(rows[i]); }
            Border c = U.Card(s, 0); c.Padding = new Thickness(0, 3, 0, 3); c.CornerRadius = new CornerRadius(9); c.Margin = new Thickness(0, 0, 0, 12);
            p.Children.Add(c);
        }

        static TextBlock Note(string s) { TextBlock t = U.Text(s, 12, T.Fg2).M(4, 0, 4, 0); t.TextWrapping = TextWrapping.Wrap; return t; }

        static Btn Button(string s, Action a)
        {
            Btn b = new Btn(U.Text(s, 12.5, T.Fg), 6, a); b.Padding = new Thickness(12, 5, 12, 5); b.SetNormal(T.Track); b.Focusable = true; b.Label = s;
            return b;
        }

        static FrameworkElement Seg(string[] opts, string cur, Action<string> set)
        {
            StackPanel r = U.Row(); Border c = new Border(); c.Background = T.Track; c.CornerRadius = new CornerRadius(7); c.Padding = new Thickness(2); c.Child = r;
            foreach (string o in opts)
            {
                string v = o;
                Btn b = new Btn(U.Text(o, 12.5, T.Fg), 5, null); b.Padding = new Thickness(12, 3, 12, 3); b.Focusable = true; b.Label = o;
                if (o == cur) { b.SetNormal(T.Accent); b.Hover = T.Accent; ((TextBlock)b.Child).Foreground = T.White; }
                b.Click += delegate { set(v); Cfg.Commit(); Rebuild(); };
                r.Children.Add(b);
            }
            return c;
        }

        static FrameworkElement Colors_()
        {
            StackPanel r = U.Row();
            string[,] cs = { { "#0A84FF", "Blue" }, { "#BF5AF2", "Purple" }, { "#FF375F", "Pink" }, { "#FF453A", "Red" }, { "#F08C00", "Orange" }, { "#28A745", "Green" }, { "#8E8E93", "Graphite" } };
            for (int i = 0; i < cs.GetLength(0); i++)
            {
                string v = cs[i, 0]; Color c = (Color)ColorConverter.ConvertFromString(v); Brush b = T.B(255, c.R, c.G, c.B);
                Btn d = new Btn(null, 9, delegate { Cfg.Accent = v; Cfg.Commit(); Rebuild(); });
                d.Width = d.Height = 18; d.Margin = new Thickness(5, 0, 0, 0); d.Hover = b; d.SetNormal(b); d.Tip = cs[i, 1]; d.Focusable = true;
                if (v == Cfg.Accent) { Border dot = new Border(); dot.Width = dot.Height = 6; dot.CornerRadius = new CornerRadius(3); dot.Background = T.White; d.Child = dot; }
                r.Children.Add(d);
            }
            return r;
        }
    }
}
