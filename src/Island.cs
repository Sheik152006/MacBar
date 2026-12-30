using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace MacBar
{
    /// <summary>Level bars driven by the real output peak at 10 fps. Its timer exists only while music plays and the bars are visible.</summary>
    class LevelBars : FrameworkElement
    {
        readonly double[] h = new double[5]; readonly int[] drawn = new int[5];
        readonly DispatcherTimer t = new DispatcherTimer(DispatcherPriority.Background);
        static readonly Random rnd = new Random();
        static readonly double[] rest = { 0.35, 0.65, 0.9, 0.55, 0.4 };
        readonly Brush brush;
        public LevelBars(Brush b)
        {
            brush = b; Width = 22; Height = 14; VerticalAlignment = VerticalAlignment.Center;
            t.Interval = TimeSpan.FromMilliseconds(100);
            t.Tick += delegate
            {
                double p = Math.Sqrt(Audio.Peak()); bool moved = false;
                for (int i = 0; i < 5; i++)
                {
                    double target = p * (0.45 + 0.55 * rnd.NextDouble()) * (i == 2 ? 1 : i % 2 == 1 ? 0.88 : 0.72);
                    h[i] += (target - h[i]) * (target > h[i] ? 0.7 : 0.35);
                    int px = (int)Math.Round(14 * Math.Min(1, h[i])); if (px != drawn[i]) { drawn[i] = px; moved = true; }
                }
                if (moved) InvalidateVisual();   // skip frames where no bar changes by a whole step
            };
            IsVisibleChanged += delegate { Sync(); };
        }
        public void Sync()
        {
            bool run = IsVisible && NowPlaying.Playing && Cfg.Visualizer && !Cfg.LowPowerNow && !App.IsFullScreen;
            if (run == t.IsEnabled) { if (!run) Rest(); return; }
            if (run) t.Start(); else { t.Stop(); Rest(); }
        }
        void Rest() { for (int i = 0; i < 5; i++) h[i] = NowPlaying.Playing ? rest[i] : 0; InvalidateVisual(); }
        protected override void OnRender(DrawingContext d)
        {
            for (int i = 0; i < 5; i++)
            {
                double b = Math.Max(3, 14 * Math.Min(1, h[i]));
                d.DrawRoundedRectangle(brush, null, new Rect(i * 4.6, 7 - b / 2, 2.8, b), 1.4, 1.4);
            }
        }
    }

    /// <summary>Cover, titles, scrubber and transport. Shared by the island, Control Center and Music panel.</summary>
    class Player : StackPanel
    {
        readonly Border cover; readonly TextBlock title, artist, left, right; readonly Slide scrub;
        readonly Btn play, prev, next, shuffle, repeat; readonly LevelBars bars;
        readonly DispatcherTimer t = new DispatcherTimer(DispatcherPriority.Background);
        readonly Brush fg;

        public Player(double coverSize, bool onBlack, bool extras)
        {
            fg = onBlack ? T.White : T.Fg;
            Brush fg2 = onBlack ? T.White2 : T.Fg2, hover = onBlack ? T.White3 : T.TileHover;
            cover = U.Cover(null, coverSize, coverSize / 5);
            title = U.Text("", 14, fg, true); artist = U.Text("", 12.5, fg2);
            StackPanel names = U.Col(title, artist); names.VerticalAlignment = VerticalAlignment.Center; names.Margin = new Thickness(12, 0, 10, 0);
            bars = new LevelBars(onBlack ? T.White : T.Accent);
            Children.Add(U.Split(cover, names, bars));

            left = U.Text("", 11, fg2); right = U.Text("", 11, fg2);
            left.Width = right.Width = 38; right.TextAlignment = TextAlignment.Right;
            scrub = new Slide("Playback position", 0); scrub.Thin = true; scrub.LiveWhileDragging = false; scrub.Height = 16;
            scrub.Fill = fg; scrub.Back = onBlack ? T.White3 : T.Track;
            scrub.Changed += NowPlaying.Seek;
            Children.Add(U.Split(left, scrub, right).M(0, 8, 0, 2));

            prev = Make("\uE892", 15, 34, hover, "Previous", NowPlaying.Prev);
            play = Make("\uE768", 20, 40, hover, "Play or pause", NowPlaying.Toggle);
            next = Make("\uE893", 15, 34, hover, "Next", NowPlaying.Next);
            shuffle = Make("\uE8B1", 13, 30, hover, "Shuffle", delegate { NowPlaying.SetShuffle(!NowPlaying.Shuffle); });
            repeat = Make("\uE8EE", 13, 30, hover, "Repeat", NowPlaying.CycleRepeat);
            StackPanel row = extras ? U.Row(shuffle, prev, play, next, repeat) : U.Row(prev, play, next);
            foreach (FrameworkElement e in row.Children) e.Margin = new Thickness(5, 0, 5, 0);
            row.HorizontalAlignment = HorizontalAlignment.Center;
            Children.Add(row);

            t.Interval = TimeSpan.FromSeconds(1);
            t.Tick += delegate { Time(); };
            NowPlaying.Changed += Sync;
            Sync();
        }

        Btn Make(string g, double s, double box, Brush hover, string label, Action a)
        {
            Btn b = new Btn(g, s, box, fg, a); b.Hover = hover; b.Label = label; b.VerticalAlignment = VerticalAlignment.Center;
            return b;
        }

        public void Detach() { NowPlaying.Changed -= Sync; t.Stop(); }

        static void Dim(Btn b, bool enabled) { b.Opacity = enabled ? 1 : 0.35; b.IsHitTestVisible = enabled; }

        void Sync()
        {
            bool a = NowPlaying.Active;
            U.SetCover(cover, NowPlaying.Art);
            title.Text = a ? NowPlaying.Title : "Nothing playing";
            artist.Text = !a ? "Play something in any app" : NowPlaying.Subtitle;
            title.ToolTip = title.Text;
            ((TextBlock)play.Child).Text = NowPlaying.Playing ? "\uE769" : "\uE768";
            Dim(play, a); Dim(prev, a && NowPlaying.CanPrev); Dim(next, a && NowPlaying.CanNext);
            Dim(shuffle, a && NowPlaying.CanShuffle); Dim(repeat, a && NowPlaying.CanRepeat);
            ((TextBlock)shuffle.Child).Foreground = NowPlaying.Shuffle ? T.Accent : fg;
            ((TextBlock)repeat.Child).Foreground = NowPlaying.Repeat != 0 ? T.Accent : fg;
            ((TextBlock)repeat.Child).Text = NowPlaying.Repeat == 1 ? "\uE8ED" : "\uE8EE";
            scrub.IsHitTestVisible = a && NowPlaying.CanSeek && NowPlaying.Duration > TimeSpan.Zero;
            bars.Sync(); Time();
            if (NowPlaying.Playing) t.Start(); else t.Stop();
        }

        void Time()
        {
            TimeSpan p = NowPlaying.Position, d = NowPlaying.Duration;
            bool has = d > TimeSpan.Zero;
            left.Text = has ? F(p) : ""; right.Text = has ? "-" + F(d - p) : "";
            scrub.Value = has ? p.TotalSeconds / d.TotalSeconds : 0;
        }
        static string F(TimeSpan s) { return s.TotalHours >= 1 ? s.ToString(@"h\:mm\:ss") : s.ToString(@"m\:ss"); }
    }

    class IslandWindow : Bare
    {
        const double W = 430, HMax = 240, HSmall = 64;
        readonly Border pill = new Border();
        readonly Grid host = new Grid();
        readonly DispatcherTimer hover = new DispatcherTimer(), hudTimer = new DispatcherTimer(), shrink = new DispatcherTimer();
        bool open, wantOpen; int openedAt;
        string mode = "";
        Action refresh, detach;
        // transient message
        string hudGlyph, hudText; Brush hudBrush; double hudValue; string hudKind = "";

        public IslandWindow()
        {
            AllowsTransparency = true;   // small window; WPF only uploads it while something animates
            Title = "MacBar Island"; Width = W; Height = HSmall; Top = 0;
            pill.Background = T.Black; pill.HorizontalAlignment = HorizontalAlignment.Center; pill.VerticalAlignment = VerticalAlignment.Top;
            pill.Child = host; pill.ClipToBounds = true;
            pill.SizeChanged += delegate { pill.CornerRadius = new CornerRadius(Math.Min(pill.ActualHeight / 2, 30)); };
            Content = pill;

            hover.Tick += delegate { hover.Stop(); if (open != wantOpen) { open = wantOpen; openedAt = Environment.TickCount; Update(); } };
            pill.MouseEnter += delegate { if (Cfg.IslandHover) Want(true, 170); else Want(open, 1); };
            pill.MouseLeave += delegate { Want(false, 380); };
            // Pointing at it opens it, so the click that often follows must not close it again.
            pill.MouseLeftButtonUp += delegate { if (!open) Want(true, 1); else if (Environment.TickCount - openedAt > 700) Want(false, 1); };
            pill.MouseWheel += delegate(object s, MouseWheelEventArgs e) { Audio.Set(Audio.Volume + (e.Delta > 0 ? 0.02 : -0.02)); Hud("volume", Audio.Glyph, T.White, null, Audio.Volume, 1200); };
            hudTimer.Tick += delegate { hudTimer.Stop(); hudKind = ""; Update(); };

            shrink.Tick += delegate { shrink.Stop(); Height = Need; };

            NowPlaying.Changed += Update;
            NowPlaying.TrackChanged += delegate { if (Cfg.IslandTrack && NowPlaying.Playing) Hud("track", null, null, null, -1, 2600); };
            Countdown.Changed += Update;
            Countdown.Done += delegate { System.Media.SystemSounds.Exclamation.Play(); Hud("done", "\uE916", T.Orange, "Time's up", -1, 6000); };
            Audio.Changed += delegate(bool external) { if (external && Cfg.IslandVolume) Hud("volume", Audio.Glyph, T.White, null, Audio.Muted ? 0 : Audio.Volume, 1400); };
            Privacy.Started += delegate(Use u) { if (Cfg.IslandPrivacy && Cfg.ShowPrivacy && u.Kind != Sensor.Location) Hud("privacy", Privacy.Glyph(u.Kind), Privacy.Tint(u.Kind), u.App, -1, 2600); };
            Battery.Alert += delegate(string k)
            {
                if (!Cfg.IslandBattery) return;
                if (k == "low") Hud("battery", "\uE851", T.Red, "Low battery  ·  " + Battery.Percent + "%", -1, 4000);
                else Hud("battery", k == "plugged" ? "\uE945" : "\uE83F", k == "plugged" ? T.Green : T.White, (k == "plugged" ? "Charging" : "On battery") + "  ·  " + Battery.Percent + "%", -1, 2400);
            };
        }

        void Want(bool o, int ms) { wantOpen = o; hover.Stop(); hover.Interval = TimeSpan.FromMilliseconds(ms); hover.Start(); }

        public void Toggle() { Pop.Dismiss(); if (IsVisible) Want(!open, 1); }

        public void Place()
        {
            Left = (N.ScreenW - W) / 2; Top = 0;
            if (H != IntPtr.Zero) N.SetWindowPos(H, N.TOPMOST, 0, 0, 0, 0, N.SWP_NOMOVE | N.SWP_NOSIZE | N.SWP_NOACTIVATE);
        }

        public void Apply()
        {
            pill.Margin = new Thickness(0, 3, 0, 0);
            if (Cfg.Island && App.IsFullScreen) return;   // comes back with the bar
            if (Cfg.Island) { if (!IsVisible) Show(); Place(); mode = ""; Update(); }
            else { if (detach != null) { detach(); detach = null; } refresh = null; host.Children.Clear(); mode = ""; Hide(); }
        }

        public void Hud(string kind, string glyph, Brush b, string text, double value, int ms)
        {
            if (!Cfg.Island || !IsVisible || open) return;
            hudKind = kind; hudGlyph = glyph; hudBrush = b; hudText = text; hudValue = value;
            hudTimer.Stop(); hudTimer.Interval = TimeSpan.FromMilliseconds(ms); hudTimer.Start();
            Update();
        }

        double Need { get { return open ? HMax : mode.StartsWith("hud") ? HSmall : Cfg.BarHeight; } }
        double Rest { get { return Cfg.BarHeight - 6; } }

        void Update()
        {
            if (!IsVisible) return;
            bool media = NowPlaying.Active && (NowPlaying.Playing || open), timer = Countdown.Running;
            string m = open ? "open" + (NowPlaying.Active ? "M" : "") + (timer ? "T" : "") : hudKind.Length > 0 ? "hud:" + hudKind
                : media && timer ? "both" : media ? "media" : timer ? "timer" : "idle";
            if (m == mode) { if (refresh != null) refresh(); return; }
            mode = m;
            if (detach != null) { detach(); detach = null; }
            refresh = null;
            double w, h = Rest; FrameworkElement v;
            if (open) { v = OpenView(timer, out h); w = NowPlaying.Active ? 372 : 330; }
            else if (m == "hud:track") { v = TrackView(); w = 330; h = 52; }
            else if (m.StartsWith("hud")) { v = HudView(); w = hudValue >= 0 ? 260 : 230; h = Math.Max(Rest, 34); }
            else if (m == "idle") { v = null; w = Cfg.IslandHideIdle ? 0 : 104; }
            else { v = CompactView(media, timer); w = m == "both" ? 232 : m == "media" ? 176 : 122; }
            Swap(v); Resize(w, h);
        }

        void Swap(FrameworkElement v)
        {
            host.Children.Clear();
            if (v == null) return;
            host.Children.Add(v);
            v.Opacity = 0; U.Fade(v, 1, 220);
        }

        void Resize(double w, double h)
        {
            // A layered window is copied whole on every frame, so keep it only as tall as the current state needs.
            shrink.Stop();
            if (Height < Need) Height = Need; else if (Height > Need) { shrink.Interval = TimeSpan.FromMilliseconds(320); shrink.Start(); }
            bool grow = h > pill.ActualHeight + 1 || w > pill.ActualWidth + 1;
            EasingFunctionBase e;
            if (grow) { BackEase b = new BackEase(); b.Amplitude = 0.28; e = b; } else e = new CubicEase();
            e.EasingMode = EasingMode.EaseOut;
            foreach (bool width in new[] { true, false })
            {
                double from = width ? pill.ActualWidth : pill.ActualHeight;
                DoubleAnimation a = new DoubleAnimation(from, width ? w : h, T.Ms(grow ? 380 : 260)); a.EasingFunction = e;
                pill.BeginAnimation(width ? WidthProperty : HeightProperty, a);
            }
        }

        // ── Views

        FrameworkElement CompactView(bool media, bool timer)
        {
            Border cover = null; LevelBars bars = null; TextBlock time = null;
            if (media) { cover = U.Cover(NowPlaying.Art, Rest - 7, 5); cover.Margin = new Thickness(7, 0, 0, 0); bars = new LevelBars(T.Green); }
            if (timer) { time = U.Text(Countdown.Text, 12, T.Orange, true); }
            FrameworkElement l = media ? (FrameworkElement)cover : U.Icon("\uE916", 13, T.Orange).M(11, 0, 0, 0);
            FrameworkElement r = media && timer ? U.Row(time.M(0, 0, 10, 0), bars) : media ? (FrameworkElement)bars : time;
            r.Margin = new Thickness(0, 0, 12, 0);
            object art = NowPlaying.Art;
            refresh = delegate
            {
                if (cover != null && art != (object)NowPlaying.Art) { art = NowPlaying.Art; U.SetCover(cover, NowPlaying.Art); }
                if (bars != null) bars.Sync();
                if (time != null) time.Text = Countdown.Text;
            };
            return U.Split(l, null, r);
        }

        FrameworkElement HudView()
        {
            TextBlock icon = U.Icon(hudGlyph, 15, hudBrush); icon.Margin = new Thickness(16, 0, 0, 0); icon.Width = 18;
            if (hudValue < 0)
            {
                TextBlock t = U.Text(hudText, 13, T.White, true); t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(8, 0, 20, 0);
                refresh = delegate { icon.Text = hudGlyph; icon.Foreground = hudBrush; t.Text = hudText; };
                return U.Split(icon, t, null);
            }
            Slide s = new Slide("Volume", hudValue); s.Thin = true; s.Fill = T.White; s.Back = T.White3; s.IsHitTestVisible = false; s.Margin = new Thickness(12, 0, 10, 0);
            s.VerticalAlignment = VerticalAlignment.Center;
            TextBlock p = U.Text(Math.Round(hudValue * 100) + "", 12, T.White2, true); p.Width = 24; p.TextAlignment = TextAlignment.Right; p.Margin = new Thickness(0, 0, 16, 0);
            refresh = delegate { icon.Text = hudGlyph; s.Value = hudValue; p.Text = Math.Round(hudValue * 100) + ""; };
            return U.Split(icon, s, p);
        }

        FrameworkElement TrackView()
        {
            Border c = U.Cover(NowPlaying.Art, 36, 8); c.Margin = new Thickness(9, 0, 0, 0);
            TextBlock a = U.Text(NowPlaying.Title, 13, T.White, true), b = U.Text(NowPlaying.Subtitle, 12, T.White2);
            StackPanel n = U.Col(a, b); n.VerticalAlignment = VerticalAlignment.Center; n.Margin = new Thickness(11, 0, 10, 0);
            LevelBars l = new LevelBars(T.Green); l.Margin = new Thickness(0, 0, 18, 0);
            refresh = delegate { U.SetCover(c, NowPlaying.Art); a.Text = NowPlaying.Title; b.Text = NowPlaying.Subtitle; l.Sync(); };
            return U.Split(c, n, l);
        }

        FrameworkElement OpenView(bool timer, out double h)
        {
            StackPanel p = new StackPanel(); p.Margin = new Thickness(18, 15, 18, 0);
            h = 0;
            if (NowPlaying.Active)
            {
                Player pl = new Player(54, true, true); detach = pl.Detach;
                p.Children.Add(pl); h = 150;
            }
            else
            {
                TextBlock d = U.Text(DateTime.Now.ToString("dddd, d MMMM"), 14, T.White, true), s = U.Text("Nothing playing", 12.5, T.White2);
                Btn music = Pill("Music", delegate { Want(false, 1); App.Bar.Open("music", false); });
                p.Children.Add(U.Split(U.Col(d, s), null, music)); h = 66;
            }
            StackPanel row = U.Row(); row.HorizontalAlignment = HorizontalAlignment.Center;
            if (timer)
            {
                TextBlock left = U.Text(Countdown.Text, 14, T.Orange, true); left.Width = 60;
                row.Children.Add(U.Icon("\uE916", 14, T.Orange).M(0, 0, 8, 0)); row.Children.Add(left); row.Children.Add(Pill("Stop timer", Countdown.Stop));
                refresh = delegate { left.Text = Countdown.Text; };
                h += 38;
            }
            else if (!NowPlaying.Active)
            {
                foreach (int m in new[] { 5, 10, 25 }) { int min = m; row.Children.Add(Pill(m + " min timer", delegate { Countdown.Start(min); }).M(3, 0, 3, 0)); }
                h += 40;
            }
            p.Children.Add(row.M(0, 8, 0, 0));
            return p;
        }

        static Btn Pill(string text, Action a)
        {
            Btn b = new Btn(U.Text(text, 12, T.White), 13, a); b.Label = text;
            b.Padding = new Thickness(11, 0, 11, 0); b.Height = 26; b.Hover = T.B(80, 255, 255, 255); b.SetNormal(T.White3);
            return b;
        }
    }
}
