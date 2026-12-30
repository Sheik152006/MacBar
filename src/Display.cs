using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using DisplayTuner;
using Path = System.IO.Path;

namespace MacBar
{
    /// <summary>
    /// Runs Display Tuner's engine inside MacBar, on the same settings file. Two engines would fight over the screen,
    /// so MacBar holds Display Tuner's own single-instance lock while it is in charge, and leaves the screen alone
    /// while the separate app has it. Using a control here takes over from the app, which first restores the screen.
    /// </summary>
    static class Screen
    {
        public const string Key = "DisplayTuner.7c1e";
        public static Driver Drv;
        public static DisplayTuner.Settings Set;
        public static event Action Changed;
        static Mutex own;
        static bool taking;
        static DispatcherTimer save;

        public static bool Elsewhere
        {
            get { Mutex m; if (own != null || !Mutex.TryOpenExisting(Key, out m)) return false; m.Dispose(); return true; }
        }

        public static Mode Cur { get { return Set.Modes.FirstOrDefault(m => m.Name == Set.Selected) ?? Set.Modes[0]; } }
        public static bool On { get { return Set.Enabled && (Drv != null || Elsewhere); } }

        /// <summary>Display Tuner's own folder when it is on this PC, so modes and calibration are shared both ways.</summary>
        public static void FindFolder()
        {
            string dir = Cfg.DisplayFolder;
            if (dir.Length == 0 || !File.Exists(Path.Combine(dir, "settings.json")))
            {
                dir = null;
                foreach (Process p in Process.GetProcessesByName("DisplayTuner"))
                    using (p) try { dir = Path.GetDirectoryName(p.MainModule.FileName); } catch (System.ComponentModel.Win32Exception) { }
                if (dir == null)
                    using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                    {
                        string v = k == null ? null : k.GetValue("DisplayTuner") as string;
                        if (v != null && v.StartsWith("\"")) dir = Path.GetDirectoryName(v.Split('"')[1]);
                    }
                if (dir == null || !File.Exists(Path.Combine(dir, "settings.json"))) dir = Data.Dir;
                else { Cfg.DisplayFolder = dir; Cfg.Save(); }
            }
            DisplayTuner.Settings.Dir = dir;
        }

        public static void Load() { if (Drv != null) return; FindFolder(); Set = DisplayTuner.Settings.Load(); }

        /// <summary>At start-up: resume the picture mode, unless the separate app is already doing it.</summary>
        public static async void Resume()
        {
            if (!Cfg.DisplayOn || Elsewhere) return;
            await Take();
        }

        static async Task<bool> Take()
        {
            if (Drv != null) return true;
            if (taking) return false;
            taking = true;
            try
            {
                Load();
                if (Elsewhere)
                {
                    EventWaitHandle quit;
                    if (EventWaitHandle.TryOpenExisting(Key + ".quit", out quit)) using (quit) quit.Set();
                    for (int i = 0; i < 80 && Elsewhere; i++) await Task.Delay(100);
                    if (Elsewhere) return false;
                    Set = DisplayTuner.Settings.Load();   // it saved on the way out
                }
                bool first; own = new Mutex(true, Key, out first);
                DateTime born = DateTime.UtcNow;
                var show = new EventWaitHandle(false, EventResetMode.AutoReset, Key + ".show");
                // Opening Display Tuner while MacBar runs it brings up this panel instead. Its start at sign-in is ignored.
                ThreadPool.RegisterWaitForSingleObject(show, delegate { if ((DateTime.UtcNow - born).TotalSeconds > 90) App.Post(delegate { App.Bar.Open("display", false); }); }, null, -1, false);
                Drv = await Task.Run(() => new Driver());
                Drv.Moved = delegate { App.Post(KeepLevel); };
                Guard.Ensure();
                if (!Cfg.DisplayOn) { Cfg.DisplayOn = true; Cfg.Save(); }
                Microsoft.Win32.SystemEvents.DisplaySettingsChanged += delegate { App.Post(Apply); };
                Apply();
                return true;
            }
            catch (Exception e) { App.Log(e); return Drv != null; }
            finally { taking = false; }
        }

        /// <summary>Takes over if needed, then changes something and applies it.</summary>
        public static async void Do(Action change, bool quiet = false)
        {
            bool had = Drv != null;
            if (await Take()) { change(); Apply(); }
            if ((!quiet || !had) && Changed != null) Changed();
        }

        static void Apply()
        {
            if (Drv == null) return;
            Drv.Set(Cur, Set.Profile, Set.Enabled);
            if (save == null) { save = new DispatcherTimer(); save.Interval = TimeSpan.FromMilliseconds(600); save.Tick += delegate { save.Stop(); Set.Save(); }; }
            save.Stop(); save.Start();
        }

        /// <summary>A level set with the brightness keys is remembered by the mode, as in Display Tuner.</summary>
        static void KeepLevel()
        {
            if (Drv == null || !Set.Enabled) return;
            int k = Drv.KeyLevel;
            if (k < 1 || (int)Cur.Backlight == k) return;
            Cur.Backlight = k; Apply();
            if (Changed != null) Changed();
        }

        public static void Pick(Mode m)
        {
            bool same = Drv != null && Set.Enabled && Set.Selected == m.Name;
            string n = m.Name;
            Do(delegate { Set.Selected = n; Set.Enabled = true; if (same) Drv.Release(); });
        }

        public static void Compare(bool original) { if (Drv != null) Drv.Set(Cur, Set.Profile, !original && Set.Enabled); }

        /// <summary>The level the user chose, not the momentarily dimmed one.</summary>
        public static int Level
        {
            get { return Drv == null || !Set.Enabled ? -1 : Drv.KeyLevel > 0 ? Drv.KeyLevel : Cur.Backlight > 0 ? (int)Cur.Backlight : -1; }
        }
        /// <summary>False when the tuning engine is not in charge and the caller should set the brightness itself.</summary>
        public static bool SetLevel(int v)
        {
            if (Drv == null || !Set.Enabled || Cur.Backlight < 0) return false;
            Cur.Backlight = Math.Max(1, v); Apply();
            return true;
        }

        public static string Warning
        {
            get
            {
                if (Drv == null || !Set.Enabled) return null;
                if (Drv.RampRefused) return "Windows refused the tone adjustment. Turn off HDR and Night light, then switch this off and on.";
                if (Drv.RampStrength < 100) return "Windows is limiting this tone curve to " + Drv.RampStrength + "% of what you asked for.";
                if (Drv.ColorFailed) return "Windows refused the colour adjustment. Close Magnifier or colour filters, then switch this off and on.";
                return Drv.LastError;
            }
        }

        static Window Styles()
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Display.xaml"))
                return (Window)System.Windows.Markup.XamlReader.Load(s);
        }

        public static async void Calibrate()
        {
            Pop.Dismiss();
            if (!await Take()) return;
            Window styles = Styles();
            App.FullScreen(true);
            try
            {
                Wizard w = new Wizard(Drv, Set.Profile, styles, p => Drv.Set(Cur, p, true));
                w.SourceInitialized += delegate { w.Activate(); };
                if (w.ShowDialog() == true) { Set.Profile = w.Result; Set.Enabled = true; }
            }
            finally { Drv.SetBypass(Bypass.None); Apply(); styles.Close(); App.FullScreen(false); }
        }

        public static void Patterns()
        {
            Pop.Dismiss(); App.FullScreen(true);
            try { new FullScreenPattern(Pattern.Scene, null).ShowDialog(); } finally { App.FullScreen(false); }
        }

        public static void SaveAs()
        {
            Pop.Dismiss();
            string from = Cur.Name;
            Dlg.Ask("Save as a new mode", "Keeps the current picture under its own name. " + from + " goes back to its defaults.", Unique("My " + from), false, "Save mode", delegate(string name)
            {
                Do(delegate
                {
                    Mode old = Cur, m = old.Clone(); int i = Set.Modes.IndexOf(old);
                    m.BuiltIn = false; m.Name = Unique(name.Trim().Length == 0 ? "My mode" : name.Trim()); m.Desc = "Your own mode, based on " + old.Name + ".";
                    Mode d = old.BuiltIn ? Mode.Defaults().FirstOrDefault(x => x.Name == old.Name) : null;
                    if (d != null) Set.Modes[i] = d;
                    Set.Modes.Add(m); Set.Selected = m.Name;
                });
            });
        }
        static string Unique(string n)
        {
            string r = n; int k = 2;
            while (Set.Modes.Any(m => string.Equals(m.Name, r, StringComparison.OrdinalIgnoreCase))) r = n + " " + k++;
            return r;
        }

        public static void Reset()
        {
            Do(delegate
            {
                Mode c = Cur; int i = Set.Modes.IndexOf(c);
                if (c.BuiltIn) { Mode d = Mode.Defaults().FirstOrDefault(m => m.Name == c.Name); if (d != null) Set.Modes[i] = d; }
                else { Set.Modes.RemoveAt(i); Set.Selected = Set.Modes[Math.Max(0, i - 1)].Name; }
                Drv.Release();
            });
        }

        /// <summary>Puts the screen back the way it was found.</summary>
        public static void Stop()
        {
            if (Drv == null) return;
            Set.Save(); Drv.Shutdown(); Drv = null;
        }
    }

    static partial class Panels
    {
        static bool tuneOpen;

        public static FrameworkElement Display()
        {
            Screen.Load();
            StackPanel p = Panel(W + 24);
            ContentControl sw = new ContentControl(); sw.Focusable = false;
            p.Children.Add(Top("Display", sw));
            StackPanel body = new StackPanel();
            p.Children.Add(U.Scroll(body, Room(560)));
            Action fill = null;
            fill = delegate
            {
                body.Children.Clear();
                bool on = Screen.On; Mode cur = Screen.Cur;
                sw.Content = new Switch("Picture tuning", on, delegate(bool v) { Screen.Do(delegate { Screen.Set.Enabled = v; }); });

                Slide bright = new Slide("Display brightness", 0.5); bright.Glyph = "\uE706";
                FrameworkElement bc = bright.M(0, 0, 4, 8); bc.Visibility = Visibility.Collapsed;
                LoadBrightness(bright, bc); body.Children.Add(bc);

                UniformGrid g = new UniformGrid(); g.Columns = 2; g.Margin = new Thickness(-3, 0, 1, 4);
                foreach (Mode m in Screen.Set.Modes)
                {
                    Mode mm = m; bool sel = on && m == cur;
                    FrameworkElement glyph = Curve(m, sel);
                    Btn b = new Btn(U.Split(glyph, U.Text(m.Name, 12.5, sel ? T.White : T.Fg, sel).M(8, 0, 0, 0), null), 9, delegate { Screen.Pick(mm); });
                    b.Height = 34; b.Padding = new Thickness(9, 0, 6, 0); b.Margin = new Thickness(3); b.Label = m.Name;
                    b.SetNormal(sel ? T.Accent : T.Tile); if (sel) b.Hover = T.Accent;
                    g.Children.Add(b);
                }
                body.Children.Add(g);
                body.Children.Add(Wrap(on ? cur.Desc : "Tuning is off. The screen shows its normal colours.", T.Fg2));
                if (Screen.Warning != null) body.Children.Add(Wrap(Screen.Warning, T.Orange));

                Btn hold = Chip("Hold to compare", null);
                hold.PreviewMouseLeftButtonDown += delegate { Screen.Compare(true); };
                hold.PreviewMouseLeftButtonUp += delegate { Screen.Compare(false); };
                hold.MouseLeave += delegate { Screen.Compare(false); };
                hold.Opacity = Screen.Drv != null && on ? 1 : 0.45; hold.IsHitTestVisible = hold.Opacity == 1;
                body.Children.Add(Pair(hold, Chip(tuneOpen ? "Hide fine tuning" : "Fine tuning", delegate { tuneOpen = !tuneOpen; fill(); })));

                if (tuneOpen) body.Children.Add(FineTune(cur));

                body.Children.Add(Sub("Calibration"));
                PanelProfile pr = Screen.Set.Profile;
                body.Children.Add(Wrap(pr.Calibrated ? string.Format("Calibrated by eye: gamma {0:0.00}, {1:0.00}, {2:0.00}.", pr.Native[0], pr.Native[1], pr.Native[2])
                    : "Not calibrated yet. It takes about two minutes and makes every mode more accurate.", T.Fg2));
                body.Children.Add(Pair(Chip(pr.Calibrated ? "Calibrate again…" : "Calibrate by eye…", Screen.Calibrate), Chip("Test patterns", Screen.Patterns)));
                if (Screen.Elsewhere) body.Children.Add(Wrap("Display Tuner is running these modes now. Changing anything here closes it, and MacBar takes over with the same settings.", T.Fg3));
            };
            fill();
            Screen.Changed += fill; Pop.OnClose(delegate { Screen.Changed -= fill; });
            return p;
        }

        static FrameworkElement FineTune(Mode c)
        {
            StackPanel s = new StackPanel();
            Func<double, string> pct = v => v.ToString("0"), sgn = v => v.ToString("+0;-0;0");
            s.Children.Add(Fine("Black depth", 0, 100, 1, c.BlackDepth, (m, v) => m.BlackDepth = v, pct));
            s.Children.Add(Fine("Shadow detail", 0, 100, 1, c.Shadow, (m, v) => m.Shadow = v, pct));
            s.Children.Add(Fine("Contrast", 0, 100, 1, c.Contrast, (m, v) => m.Contrast = v, pct));
            s.Children.Add(Fine("Gamma", 1.8, 2.8, 0.05, c.Gamma, (m, v) => m.Gamma = v, v => v.ToString("0.00")));
            s.Children.Add(Fine("White point", 2700, 9500, 100, c.Temp, (m, v) => m.Temp = v, v => v.ToString("0") + " K"));
            s.Children.Add(Fine("Tint", -50, 50, 1, c.Tint, (m, v) => m.Tint = v, sgn));
            s.Children.Add(Fine("Vibrance", -100, 100, 1, c.Vibrance, (m, v) => m.Vibrance = v, sgn));
            s.Children.Add(Fine("Panel correction", 0, 100, 1, c.Gamut, (m, v) => m.Gamut = v, v => v.ToString("0") + "%"));
            s.Children.Add(Fine("Letter weight", 0, 100, 5, c.Text <= 0 ? 0 : (2200 - c.Text) / 12, (m, v) => m.Text = v <= 0 ? 0 : 2200 - v * 12, v => v <= 0 ? "Default" : v.ToString("0")));
            s.Children.Add(U.Split(null, U.Text("Dim backlight in dark scenes", 12.5, T.Fg), new Switch("Dim backlight in dark scenes", c.Dynamic, delegate(bool v) { Screen.Do(delegate { Screen.Cur.Dynamic = v; }, true); })).M(2, 8, 4, 6));
            s.Children.Add(Pair(Chip("Save as new…", Screen.SaveAs), c.BuiltIn ? Chip("Reset mode", Screen.Reset) : Confirm("Delete mode", Screen.Reset)));
            return U.Card(s, 10).M(0, 6, 4, 0);
        }

        static FrameworkElement Fine(string name, double min, double max, double step, double val, Action<Mode, double> put, Func<double, string> show)
        {
            TextBlock num = U.Text(show(val), 12, T.Fg2);
            Slide s = new Slide(name, (val - min) / (max - min)); s.Thin = true; s.Height = 18; s.Fill = T.Accent;
            s.Changed += delegate(double f)
            {
                double v = min + Math.Round(f * (max - min) / step) * step;
                num.Text = show(v); Screen.Do(delegate { put(Screen.Cur, v); }, true);   // quiet: rebuilding would drop the drag
            };
            return U.Col(U.Split(U.Text(name, 12.5, T.Fg), null, num), s).M(2, 2, 4, 2);
        }

        /// <summary>The mode's own tone curve in its own white. The differences are subtle, so they are drawn three times larger.</summary>
        static FrameworkElement Curve(Mode m, bool sel)
        {
            ushort[] r = ColorMath.Ramp(m, new PanelProfile(), panelInfo, 1), o = new ushort[768];
            for (int i = 0; i < 768; i++)
            {
                double id = (i % 256) * 257.0, top = r[i / 256 * 256 + 255] / 65535.0;
                o[i] = (ushort)Math.Max(0, Math.Min(65535, id + (r[i] / top - id) * 3));
            }
            System.Windows.Shapes.Path p = new System.Windows.Shapes.Path();
            p.Data = CurveView.Line(o, 1, 0, 1, 20, 15); p.StrokeThickness = 1.6; p.Width = 22; p.Height = 17; p.VerticalAlignment = VerticalAlignment.Center;
            p.Stroke = sel ? T.White : T.Dark ? T.B(255, (byte)(r[255] >> 8), (byte)(r[511] >> 8), (byte)(r[767] >> 8)) : T.Fg2;
            return p;
        }
        static readonly PanelInfo panelInfo = new PanelInfo();
    }
}
