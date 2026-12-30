using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace MacBar
{
    /// <summary>Popup contents. Each method builds a fresh tree and registers its clean-up with Pop.OnClose.</summary>
    static partial class Panels
    {
        const double W = 316;

        static StackPanel Panel(double w) { StackPanel p = new StackPanel(); p.Width = w; return p; }
        static TextBlock Head(string s) { return U.Text(s, 14, T.Fg, true).M(4, 0, 0, 8); }
        static TextBlock Sub(string s) { return U.Text(s, 12, T.Fg2, true).M(4, 10, 0, 4); }

        static Btn Link(string text, Action a)
        {
            Btn b = new Btn(U.Text(text, 13, T.Fg), 6, delegate { Pop.Dismiss(); a(); });
            b.Height = 28; b.Padding = new Thickness(8, 0, 8, 0); b.Label = text;
            return b;
        }
        static Btn Link(string text, string target) { return Link(text, delegate { N.Run(target); }); }

        // ── Control Center

        class ToggleRow
        {
            public FrameworkElement View; readonly Btn dot; readonly TextBlock sub;
            public ToggleRow(string glyph, string name, Action click, Action more)
            {
                dot = new Btn(glyph, 14, 30, T.Fg, click); dot.Label = name;
                sub = U.Text("", 11, T.Fg2);
                Btn txt = new Btn(U.Col(U.Text(name, 12.5, T.Fg, true), sub), 6, more ?? click); txt.Padding = new Thickness(6, 1, 4, 1); txt.Margin = new Thickness(3, 0, 0, 0);
                txt.Label = name + (more == null ? "" : " details"); txt.Hover = Brushes.Transparent;
                View = U.Split(dot, txt, null).M(0, 4, 0, 4);
            }
            public void Set(bool on, string s)
            {
                dot.Hover = on ? T.Accent : T.TileHover; dot.SetNormal(on ? T.Accent : T.Track);
                ((TextBlock)dot.Child).Foreground = on ? T.White : T.Fg; sub.Text = s;
            }
        }

        public static FrameworkElement Control()
        {
            StackPanel p = Panel(W);
            PrivacyRow(p);

            // Connectivity + modes
            ToggleRow wifi = new ToggleRow("\uE701", "Wi-Fi", async delegate { await Radios.SetWifi(!Radios.WifiOn); }, delegate { App.Bar.Open("wifi", false); });
            ToggleRow bt = new ToggleRow("\uE702", "Bluetooth", async delegate { await Radios.SetBluetooth(!Radios.BluetoothOn); }, delegate { App.Bar.Open("bluetooth", false); });
            ToggleRow awake = new ToggleRow("\uEC32", "Keep Awake", delegate { KeepAwake.Set(!KeepAwake.On); }, null);
            ToggleRow dark = new ToggleRow("\uE708", "Dark Mode", delegate { Cfg.WindowsDark = !Cfg.WindowsDark; }, null);
            ToggleRow timer = new ToggleRow("\uE916", "Timer", delegate { App.Bar.Open("timer", false); }, null);
            ToggleRow focus = new ToggleRow("\uE7ED", "Focus", delegate { Pop.Dismiss(); N.Run("ms-settings:quiethours"); }, null);
            string btNow = BtSummary();
            Action sync = delegate
            {
                wifi.Set(Radios.WifiOn, !Radios.WifiOn ? "Off" : Net.Kind == 1 ? Net.Name : "On");
                bt.Set(Radios.BluetoothOn, !Radios.HasBluetooth ? Radios.Looked ? "Not available" : "" : !Radios.BluetoothOn ? "Off" : btNow);
                awake.Set(KeepAwake.On, KeepAwake.On ? "Screen stays on" : "Off");
                dark.Set(Cfg.WindowsDark, Cfg.WindowsDark ? "On" : "Off");
                timer.Set(Countdown.Running, Countdown.Running ? Countdown.Text : "Off");
                focus.Set(false, "Open settings");
            };
            sync(); Action outs = delegate { btNow = BtSummary(); sync(); };
            Audio.OutputsChanged += outs; Radios.Changed += sync; Net.Changed += sync; KeepAwake.Changed += sync; Countdown.Changed += sync;
            Pop.OnClose(delegate { Audio.OutputsChanged -= outs; Radios.Changed -= sync; Net.Changed -= sync; KeepAwake.Changed -= sync; Countdown.Changed -= sync; });
            Radios.Ensure();
            Border a = U.Card(U.Col(wifi.View, bt.View, awake.View), 9), b = U.Card(U.Col(dark.View, timer.View, focus.View), 9);
            Grid g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition());
            a.Margin = new Thickness(0, 0, 4, 0); b.Margin = new Thickness(4, 0, 0, 0); Grid.SetColumn(b, 1);
            g.Children.Add(a); g.Children.Add(b);
            p.Children.Add(g);

            // The three tools
            p.Children.Add(Tools());

            // Brightness: shown only when the display supports it
            Slide bright = new Slide("Display brightness", 0.5); bright.Glyph = "\uE706";
            Border bc = U.Card(U.Col(U.Text("Display", 12.5, T.Fg, true).M(2, 0, 0, 6), bright), 11).M(0, 8, 0, 0);
            bc.Visibility = Visibility.Collapsed;
            LoadBrightness(bright, bc);
            p.Children.Add(bc);

            // Sound
            Btn out_ = new Btn("\uE7F6", 14, 26, T.Fg, delegate { App.Bar.Open("sound", false); }); out_.SetNormal(T.Track); out_.Label = "Sound output"; out_.Margin = new Thickness(8, 0, 0, 0);
            p.Children.Add(U.Card(U.Col(U.Text("Sound", 12.5, T.Fg, true).M(2, 0, 0, 6), U.Split(null, Volume(), out_)), 11).M(0, 8, 0, 0));

            // Music
            Player pl = new Player(44, false, false); Pop.OnClose(pl.Detach);
            Btn lib = new Btn(U.Text("Open Music", 12, T.Fg2), 6, delegate { App.Bar.Open("music", false); }); lib.Label = "Open Music";
            lib.HorizontalAlignment = HorizontalAlignment.Center; lib.Padding = new Thickness(10, 3, 10, 3); lib.Margin = new Thickness(0, 4, 0, 0);
            pl.Children.Add(lib);
            p.Children.Add(U.Card(pl, 11).M(0, 8, 0, 0));

            // Shortcuts
            Grid q = new Grid(); q.Margin = new Thickness(-4, 8, -4, 0);
            string[] gl = { "\uE7A8", "\uE793", "\uEC15", "\uE8EF", "\uE72E", "\uE713" }, nm = { "Capture", "Night light", "Cast", "Calculator", "Lock", "Settings" };
            Action[] act = { delegate { N.Keys(0x5B, 0x10, 'S'); }, delegate { N.Run("ms-settings:nightlight"); }, delegate { N.Keys(0x5B, 'K'); }, delegate { N.Run("calc.exe"); },
                delegate { N.LockWorkStation(); }, SettingsWindow.Open };
            for (int i = 0; i < gl.Length; i++)
            {
                Action go = act[i];
                Btn x = new Btn(U.Icon(gl[i], 16, T.Fg), 12, delegate { Pop.Dismiss(); go(); });
                x.SetNormal(T.Tile); x.Height = 44; x.Margin = new Thickness(4, 0, 4, 0); x.Tip = nm[i];
                q.ColumnDefinitions.Add(new ColumnDefinition()); Grid.SetColumn(x, i); q.Children.Add(x);
            }
            p.Children.Add(q);
            return p;
        }

        static string BtSummary()
        {
            List<BtDevice> l = Audio.BtDevices().FindAll(d => d.Connected);
            return l.Count == 0 ? "On" : l.Count == 1 ? l[0].Name : l.Count + " devices";
        }

        static async void LoadBrightness(Slide s, FrameworkElement card)
        {
            int v = Screen.Level;   // the chosen level, when picture tuning is dimming a dark scene
            if (v < 0) v = await Brightness.Get();
            if (v < 0) return;
            s.Value = v / 100.0; card.Visibility = Visibility.Visible;
            s.Changed += delegate(double x) { int l = (int)Math.Round(x * 100); if (!Screen.SetLevel(l)) Brightness.Set(l); };
        }

        static Slide Volume()
        {
            Slide s = new Slide("Volume", Audio.Muted ? 0 : Audio.Volume); s.Glyph = Audio.Glyph;
            Action<bool> sync = delegate { s.Value = Audio.Muted ? 0 : Audio.Volume; if (s.Glyph != Audio.Glyph) { s.Glyph = Audio.Glyph; s.InvalidateVisual(); } };
            s.Changed += Audio.Set;
            Audio.Changed += sync; Pop.OnClose(delegate { Audio.Changed -= sync; });
            return s;
        }

        // ── Sound, Wi-Fi, battery, timer

        public static FrameworkElement Sound()
        {
            StackPanel p = Panel(280);
            Btn mute = new Btn(Audio.Muted ? "\uE74F" : "\uE767", 13, 26, T.Fg, Audio.ToggleMute); mute.Label = "Mute"; mute.Margin = new Thickness(8, 0, 0, 0);
            Action<bool> sync = delegate { ((TextBlock)mute.Child).Text = Audio.Muted ? "\uE74F" : "\uE767"; mute.SetNormal(Audio.Muted ? T.Accent : T.Track); };
            sync(false); Audio.Changed += sync; Pop.OnClose(delegate { Audio.Changed -= sync; });
            p.Children.Add(Head("Sound"));
            p.Children.Add(U.Split(null, Volume(), mute));
            p.Children.Add(Sub("Output"));
            StackPanel list = new StackPanel(); p.Children.Add(list);
            Action fill = delegate
            {
                list.Children.Clear();
                foreach (AudioDevice x in Audio.Outputs())
                {
                    AudioDevice d = x; string sub = d.Bt == null ? null : Audio.Doing(d.Bt.Id) ?? (d.Bt.Connected ? "Bluetooth" : "Bluetooth, not connected");
                    list.Children.Add(OutRow(d.Head ? Head_ : Speaker, d.Name, sub, d.Default, d.Bt != null && !d.Bt.Connected ? "Connect " : "Play sound on ",
                        delegate { if (d.Bt != null) BtUse(d.Bt); else Audio.SetOutput(d.Id); }, null));
                }
                if (list.Children.Count == 0) list.Children.Add(Wrap("No sound output found.", T.Fg2));
            };
            fill(); Audio.OutputsChanged += fill; Pop.OnClose(delegate { Audio.OutputsChanged -= fill; });
            p.Children.Add(U.Line());
            p.Children.Add(Link("Volume Mixer…", "ms-settings:apps-volume"));
            p.Children.Add(Link("Sound Settings…", "ms-settings:sound"));
            return p;
        }

        public static FrameworkElement BatteryPanel()
        {
            StackPanel p = Panel(260);
            string left = Battery.SecondsLeft > 0 ? (Battery.SecondsLeft / 3600) + " h " + (Battery.SecondsLeft / 60 % 60) + " min left" : "";
            p.Children.Add(U.Split(Head("Battery"), null, U.Text(Battery.Percent + "%", 14, T.Fg2).M(0, 0, 4, 8)));
            p.Children.Add(U.Text("Power source: " + (Battery.Plugged ? "Power adapter" : "Battery"), 12.5, T.Fg2).M(4, 0, 0, 2));
            if (left.Length > 0 && !Battery.Plugged) p.Children.Add(U.Text(left, 12.5, T.Fg2).M(4, 0, 0, 2));
            p.Children.Add(U.Line());
            p.Children.Add(Link("Battery Settings…", "ms-settings:batterysaver"));
            p.Children.Add(Link("Power & Sleep…", "ms-settings:powersleep"));
            return p;
        }

        public static FrameworkElement Timer()
        {
            StackPanel p = Panel(260);
            p.Children.Add(Head("Timer"));
            StackPanel body = new StackPanel(); p.Children.Add(body);
            Action fill = null; TextBlock t = null;
            fill = delegate
            {
                if (Countdown.Running && t != null) { t.Text = Countdown.Text; return; }
                body.Children.Clear(); t = null;
                if (Countdown.Running)
                {
                    t = U.Text(Countdown.Text, 40, T.Fg); t.HorizontalAlignment = HorizontalAlignment.Center; body.Children.Add(t);
                    Btn s = Chip("Stop", Countdown.Stop); s.Margin = new Thickness(0, 8, 0, 0); body.Children.Add(s);
                    return;
                }
                System.Windows.Controls.Primitives.UniformGrid g = new System.Windows.Controls.Primitives.UniformGrid(); g.Columns = 4;
                foreach (int m in new[] { 1, 3, 5, 10, 15, 25, 45, 60 }) { int min = m; g.Children.Add(Chip(m + " min", delegate { Countdown.Start(min); }).M(3, 3, 3, 3)); }
                body.Children.Add(g);
            };
            fill(); Countdown.Changed += fill; Pop.OnClose(delegate { Countdown.Changed -= fill; });
            return p;
        }

        static Btn Chip(string s, Action a)
        {
            TextBlock t = U.Text(s, 12.5, T.Fg); t.HorizontalAlignment = HorizontalAlignment.Center;
            Btn b = new Btn(t, 8, a); b.Height = 34; b.SetNormal(T.Tile); b.Label = s;
            return b;
        }

        // ── Music

        public static FrameworkElement Music()
        {
            StackPanel p = Panel(340);
            Player pl = new Player(72, false, true); Pop.OnClose(pl.Detach);
            p.Children.Add(pl);
            p.Children.Add(Volume().M(0, 12, 0, 0));
            TextBlock count = U.Text("", 12, T.Fg2);
            Btn pick = new Btn(U.Text("Choose folder…", 12, T.Fg), 6, PickFolder); pick.Padding = new Thickness(9, 4, 9, 4); pick.SetNormal(T.Tile); pick.Label = "Choose music folder";
            p.Children.Add(U.Split(U.Col(U.Text("My Music", 13, T.Fg, true), count).M(4, 0, 0, 0), null, pick).M(0, 14, 0, 6));

            ListBox list = new ListBox();   // virtualized: only visible rows exist, even with thousands of tracks
            list.Background = Brushes.Transparent; list.BorderThickness = new Thickness(0); list.MaxHeight = 220; list.Foreground = T.Fg;
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
            list.ItemContainerStyle = RowStyle();
            list.PreviewMouseLeftButtonUp += delegate(object s, System.Windows.Input.MouseButtonEventArgs e)
            {
                ListBoxItem i = ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) as ListBoxItem;
                if (i != null) Library.Play(list.ItemContainerGenerator.IndexFromContainer(i));
            };
            Action fill = delegate
            {
                List<string> n = new List<string>(Library.Files.Count);
                foreach (string f in Library.Files) n.Add(Path.GetFileNameWithoutExtension(f));
                list.ItemsSource = n;
                count.Text = n.Count == 0 ? "No audio files in " + Path.GetFileName(Library.Folder) : n.Count + (n.Count == 1 ? " track" : " tracks");
            };
            if (Library.LoadedFolder == Library.Folder) fill(); else count.Text = "Looking for music…";
            Library.Changed += fill; Pop.OnClose(delegate { Library.Changed -= fill; });
            Library.Scan();
            p.Children.Add(list);
            return p;
        }

        static Style RowStyle()
        {
            const string x = "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ListBoxItem'>" +
                "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBoxItem'><Border x:Name='b' CornerRadius='6' Padding='8,5' Background='Transparent'>" +
                "<TextBlock Text='{Binding}' FontSize='13' TextTrimming='CharacterEllipsis'/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'>" +
                "<Setter TargetName='b' Property='Background' Value='#22808080'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(x);
        }

        public static void PickFolder()
        {
            Pop.Dismiss();
            using (var d = new System.Windows.Forms.FolderBrowserDialog())
            {
                d.Description = "Choose the folder that holds your music"; d.SelectedPath = Library.Folder; d.ShowNewFolderButton = false;
                if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK) { Cfg.MusicFolder = d.SelectedPath; Cfg.Commit(); }
            }
            App.Bar.Open("music", false);
        }

        // ── Calendar

        public static FrameworkElement CalendarPanel()
        {
            StackPanel p = Panel(266);
            DateTime today = DateTime.Today, month = new DateTime(today.Year, today.Month, 1);
            p.Children.Add(U.Text(today.ToString("dddd"), 13, T.Accent, true).M(6, 0, 0, 0));
            p.Children.Add(U.Text(today.ToString("d MMMM yyyy"), 20, T.Fg, true).M(6, 0, 0, 10));
            TextBlock name = U.Text("", 13, T.Fg, true).M(6, 0, 0, 0);
            var grid = new System.Windows.Controls.Primitives.UniformGrid(); grid.Columns = 7;
            Action fill = delegate
            {
                name.Text = month.ToString("MMMM yyyy");
                grid.Children.Clear();
                DateTimeFormatInfo f = CultureInfo.CurrentCulture.DateTimeFormat;
                int first = (int)f.FirstDayOfWeek;
                for (int i = 0; i < 7; i++) grid.Children.Add(Cell(f.ShortestDayNames[(first + i) % 7], T.Fg3, false));
                DateTime d = month.AddDays(-(((int)month.DayOfWeek - first + 7) % 7));
                for (int i = 0; i < 42; i++, d = d.AddDays(1)) grid.Children.Add(Cell(d.Day + "", d == today ? T.White : d.Month == month.Month ? T.Fg : T.Fg3, d == today));
            };
            Btn prev = new Btn("\uE76B", 11, 26, T.Fg, delegate { month = month.AddMonths(-1); fill(); }), next = new Btn("\uE76C", 11, 26, T.Fg, delegate { month = month.AddMonths(1); fill(); });
            prev.Label = "Previous month"; next.Label = "Next month";
            Btn now = new Btn(U.Text("Today", 12, T.Fg), 6, delegate { month = new DateTime(today.Year, today.Month, 1); fill(); }); now.Padding = new Thickness(8, 0, 8, 0); now.Label = "Today";
            fill();
            p.Children.Add(U.Card(U.Col(U.Split(name, null, U.Row(prev, now, next)).M(0, 0, 0, 4), grid), 8));
            p.Children.Add(Link("Notifications", delegate { N.Keys(0x5B, 'N'); }).M(0, 8, 0, 0));
            p.Children.Add(Link("Date & Time Settings…", "ms-settings:dateandtime"));
            return p;
        }

        static FrameworkElement Cell(string s, Brush fg, bool on)
        {
            TextBlock t = U.Text(s, 12, fg, on); t.HorizontalAlignment = HorizontalAlignment.Center;
            Border b = new Border(); b.Width = b.Height = 28; b.CornerRadius = new CornerRadius(14); b.Child = t; if (on) b.Background = T.Accent;
            return b;
        }

        // ── About

        public static FrameworkElement About()
        {
            StackPanel p = Panel(300);
            string cpu = "", build = "0", disp = "";
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0")) if (k != null) cpu = (k.GetValue("ProcessorNameString") + "").Trim();
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                if (k != null) { build = k.GetValue("CurrentBuildNumber") + ""; disp = k.GetValue("DisplayVersion") + ""; }
            int bn; int.TryParse(build, out bn);
            N.MEMSTAT m = Stats.Memory();
            DriveInfo c = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
            TimeSpan up = TimeSpan.FromMilliseconds(System.Diagnostics.Stopwatch.GetTimestamp() * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            LogoIcon logo = new LogoIcon(); logo.LayoutTransform = new ScaleTransform(3, 3); logo.HorizontalAlignment = HorizontalAlignment.Center;
            p.Children.Add(logo.M(0, 10, 0, 10));
            TextBlock n = U.Text(Environment.MachineName, 18, T.Fg, true); n.HorizontalAlignment = HorizontalAlignment.Center; p.Children.Add(n.M(0, 0, 0, 10));
            string[,] rows = { { "Processor", cpu }, { "Memory", Math.Round(m.Total / 1073741824.0) + " GB, " + m.Load + "% used" },
                { "Storage", (c.AvailableFreeSpace / 1073741824) + " GB free of " + (c.TotalSize / 1073741824) + " GB" },
                { "Windows", (bn >= 22000 ? "11 " : "10 ") + disp + " (" + build + ")" }, { "Running for", (int)up.TotalDays + " d " + up.Hours + " h " + up.Minutes + " min" } };
            for (int i = 0; i < rows.GetLength(0); i++)
            {
                TextBlock a = U.Text(rows[i, 0], 12, T.Fg2), b = U.Text(rows[i, 1], 12, T.Fg); a.Width = 84; a.VerticalAlignment = VerticalAlignment.Top; b.TextWrapping = TextWrapping.Wrap;
                p.Children.Add(U.Split(a, b, null).M(4, 3, 4, 3));
            }
            p.Children.Add(U.Line()); p.Children.Add(Link("More Info…", "ms-settings:about"));
            return p;
        }
    }
}
