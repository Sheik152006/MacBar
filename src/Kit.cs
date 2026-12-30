using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace MacBar
{
    /// <summary>Frozen brushes for the current theme. Panels are built fresh on open, so they just read these.</summary>
    static class T
    {
        public static bool Dark;
        public static Brush Fg, Fg2, Fg3, Tile, TileHover, Line, Accent, Track, Knob, Solid;
        public static Color BarTint, PanelTint, DockTint;
        public static readonly Brush White = B(255, 255, 255, 255), White2 = B(165, 255, 255, 255), White3 = B(46, 255, 255, 255), Black = B(255, 0, 0, 0);
        public static readonly Brush Green = B(255, 48, 209, 88), Orange = B(255, 255, 159, 10), Red = B(255, 255, 69, 58), Blue = B(255, 10, 132, 255);
        public static readonly FontFamily Font = new FontFamily("Segoe UI Variable Text, Segoe UI");
        public static readonly FontFamily Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

        public static Brush B(byte a, byte r, byte g, byte b) { SolidColorBrush s = new SolidColorBrush(Color.FromArgb(a, r, g, b)); s.Freeze(); return s; }

        public static void Load()
        {
            Dark = Cfg.Theme == "Dark" || (Cfg.Theme == "Auto" && Cfg.WindowsDark);
            byte k = (byte)(Dark ? 255 : 0);
            Fg = Dark ? B(255, 255, 255, 255) : B(255, 24, 24, 28);
            Fg2 = B(Dark ? (byte)168 : (byte)160, k, k, k);
            Fg3 = B(Dark ? (byte)110 : (byte)110, k, k, k);
            Tile = Dark ? B(26, 255, 255, 255) : B(150, 255, 255, 255);
            TileHover = Dark ? B(44, 255, 255, 255) : B(26, 0, 0, 0);
            Line = B(28, k, k, k);
            Track = B(Dark ? (byte)44 : (byte)30, k, k, k);
            Knob = White;
            Solid = Dark ? B(255, 32, 32, 36) : B(255, 243, 243, 246);
            Color c;
            try { c = (Color)ColorConverter.ConvertFromString(Cfg.Accent); } catch (FormatException) { c = Color.FromRgb(10, 132, 255); }
            Accent = B(255, c.R, c.G, c.B);
            BarTint = Dark ? Color.FromRgb(24, 24, 28) : Color.FromRgb(246, 246, 250);
            PanelTint = Dark ? Color.FromRgb(32, 32, 36) : Color.FromRgb(240, 240, 245);
            DockTint = Dark ? Color.FromRgb(38, 38, 43) : Color.FromRgb(236, 236, 241);
        }

        public static Duration Ms(int ms) { return new Duration(TimeSpan.FromMilliseconds(!Cfg.Animations ? 1 : Cfg.LowPowerNow ? ms * 0.6 : ms)); }
    }

    static class U
    {
        public static TextBlock Icon(string g, double size, Brush b)
        {
            TextBlock t = new TextBlock();
            t.Text = g; t.FontFamily = T.Icons; t.FontSize = size; t.Foreground = b;
            t.VerticalAlignment = VerticalAlignment.Center; t.HorizontalAlignment = HorizontalAlignment.Center;
            return t;
        }
        public static TextBlock Text(string s, double size, Brush b, bool bold)
        {
            TextBlock t = new TextBlock();
            t.Text = s; t.FontSize = size; t.Foreground = b;
            t.FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal;
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            t.VerticalAlignment = VerticalAlignment.Center;
            return t;
        }
        public static TextBlock Text(string s, double size, Brush b) { return Text(s, size, b, false); }
        public static StackPanel Col(params UIElement[] c) { return Stack(Orientation.Vertical, c); }
        public static StackPanel Row(params UIElement[] c) { return Stack(Orientation.Horizontal, c); }
        static StackPanel Stack(Orientation o, UIElement[] c)
        {
            StackPanel p = new StackPanel(); p.Orientation = o;
            foreach (UIElement e in c) if (e != null) p.Children.Add(e);
            return p;
        }
        /// <summary>left | stretching middle | right</summary>
        public static Grid Split(UIElement l, UIElement m, UIElement r)
        {
            Grid g = new Grid();
            GridLength[] w = { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto };
            UIElement[] e = { l, m, r };
            for (int i = 0; i < 3; i++)
            {
                ColumnDefinition c = new ColumnDefinition(); c.Width = w[i]; g.ColumnDefinitions.Add(c);
                if (e[i] == null) continue;
                Grid.SetColumn(e[i], i); g.Children.Add(e[i]);
            }
            return g;
        }
        public static X M<X>(this X e, double l, double t, double r, double b) where X : FrameworkElement { e.Margin = new Thickness(l, t, r, b); return e; }
        public static X Size<X>(this X e, double w, double h) where X : FrameworkElement { e.Width = w; e.Height = h; return e; }
        public static Border Card(UIElement child, double pad)
        {
            Border b = new Border();
            b.Background = T.Tile; b.CornerRadius = new CornerRadius(12); b.Padding = new Thickness(pad); b.Child = child;
            return b;
        }
        public static FrameworkElement Line()
        {
            Border b = new Border(); b.Height = 1; b.Background = T.Line; b.Margin = new Thickness(10, 5, 10, 5); b.SnapsToDevicePixels = true;
            return b;
        }
        /// <summary>Vertical scrolling with a slim thumb.</summary>
        public static ScrollViewer Scroll(UIElement c, double height)
        {
            if (scrollStyle == null) scrollStyle = (Style)System.Windows.Markup.XamlReader.Parse(
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ScrollBar'><Setter Property='Width' Value='8'/><Setter Property='MinWidth' Value='8'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>" +
                "<Track Name='PART_Track' IsDirectionReversed='True'><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Border CornerRadius='2.5' Background='#90808088' Margin='3,1,0,1'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track>" +
                "</ControlTemplate></Setter.Value></Setter></Style>");
            ScrollViewer s = new ScrollViewer(); s.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; s.Focusable = false; s.Content = c;
            s.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), scrollStyle);
            if (height > 0) s.Height = height;
            return s;
        }
        static Style scrollStyle;
        public static void Fade(UIElement e, double to, int ms) { e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(to, T.Ms(ms))); }

        /// <summary>Album cover with rounded corners, or a note when there is none.</summary>
        public static Border Cover(BitmapSource art, double size, double radius)
        {
            Border b = new Border();
            b.Width = b.Height = size; b.CornerRadius = new CornerRadius(radius);
            SetCover(b, art);
            return b;
        }
        public static void SetCover(Border b, BitmapSource art)
        {
            if (art != null)
            {
                ImageBrush i = new ImageBrush(art); i.Stretch = Stretch.UniformToFill; i.Freeze();
                b.Background = i; b.Child = null;
            }
            else
            {
                b.Background = T.B(255, 72, 72, 80);
                b.Child = Icon("\uEC4F", b.Width * 0.45, T.White);
            }
        }
    }

    /// <summary>Rounded hover/press surface used for every clickable thing.</summary>
    class Btn : Border
    {
        public Brush Normal = Brushes.Transparent, Hover = T.TileHover;
        public event Action Click;
        bool down, held;

        public Btn(UIElement child, double radius, Action click)
        {
            Child = child; CornerRadius = new CornerRadius(radius); Background = Normal;
            if (click != null) Click += click;
        }
        /// <summary>Round icon button.</summary>
        public Btn(string glyph, double size, double box, Brush fg, Action click) : this(U.Icon(glyph, size, fg), box / 2, click)
        {
            Width = box; Height = box;
        }
        public string Label { set { AutomationProperties.SetName(this, value); } }
        public string Tip { set { ToolTip = value; Label = value; } }
        public bool Held { set { held = value; Paint(); } }
        public void SetNormal(Brush b) { Normal = b; Paint(); }
        void Paint() { Background = held || IsMouseOver ? Hover : Normal; }
        protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); Paint(); }
        protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); down = false; Paint(); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { down = true; e.Handled = Click != null; }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (down) { down = false; e.Handled = Click != null; Fire(); } }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.Key == Key.Space || e.Key == Key.Enter) { e.Handled = true; Fire(); } base.OnKeyDown(e); }
        internal void Fire() { if (Click != null) Click(); }
        protected override AutomationPeer OnCreateAutomationPeer() { return new Peer(this); }
        class Peer : FrameworkElementAutomationPeer, IInvokeProvider
        {
            public Peer(Btn b) : base(b) { }
            protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.Button; }
            public override object GetPattern(PatternInterface p) { return p == PatternInterface.Invoke ? this : base.GetPattern(p); }
            public void Invoke() { Dispatcher.BeginInvoke(new Action(((Btn)Owner).Fire)); }
        }
    }

    class Switch : Border
    {
        public static readonly DependencyProperty PProperty = DependencyProperty.Register("P", typeof(double), typeof(Switch),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        bool on, down;
        readonly Action<bool> change;
        public Switch(string label, bool value, Action<bool> changed)
        {
            on = value; change = changed;
            Width = 38; Height = 22; Focusable = true; Background = Brushes.Transparent; Cursor = Cursors.Hand;
            VerticalAlignment = VerticalAlignment.Center; FocusVisualStyle = null;
            AutomationProperties.SetName(this, label);
            SetValue(PProperty, on ? 1.0 : 0.0);
        }
        void Flip()
        {
            on = !on;
            BeginAnimation(PProperty, new DoubleAnimation(on ? 1 : 0, T.Ms(160)));
            change(on);
        }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { e.Handled = true; down = true; }
        protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); down = false; }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { e.Handled = true; if (down) { down = false; Flip(); } }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.Key == Key.Space || e.Key == Key.Enter) { e.Handled = true; Flip(); } }
        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { InvalidateVisual(); }
        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { InvalidateVisual(); }
        protected override void OnRender(DrawingContext d)
        {
            double p = (double)GetValue(PProperty);
            Rect r = new Rect(0, 0, 38, 22);
            d.DrawRoundedRectangle(T.Track, IsKeyboardFocused ? new Pen(T.Fg2, 1.5) : null, r, 11, 11);
            if (p > 0) { d.PushOpacity(p); d.DrawRoundedRectangle(T.Accent, null, r, 11, 11); d.Pop(); }
            d.DrawEllipse(T.White, null, new Point(11 + 16 * p, 11), 9, 9);
        }
        protected override AutomationPeer OnCreateAutomationPeer() { return new Peer(this); }
        class Peer : FrameworkElementAutomationPeer, IToggleProvider
        {
            public Peer(Switch s) : base(s) { }
            protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.CheckBox; }
            public override object GetPattern(PatternInterface p) { return p == PatternInterface.Toggle ? this : base.GetPattern(p); }
            public void Toggle() { ((Switch)Owner).Flip(); }
            public ToggleState ToggleState { get { return ((Switch)Owner).on ? ToggleState.On : ToggleState.Off; } }
        }
    }

    /// <summary>One element, one OnRender: the thick Control Center slider and the thin scrubber.</summary>
    class Slide : FrameworkElement
    {
        double v; bool drag;
        public string Glyph;
        public bool Thin, LiveWhileDragging = true;
        public Brush Fill = T.Dark ? T.White : T.Accent, Back = T.Track;
        public event Action<double> Changed;
        public Slide(string label, double value) { v = value; Height = 26; Cursor = Cursors.Hand; AutomationProperties.SetName(this, label); }
        public bool Dragging { get { return drag; } }
        public double Value
        {
            get { return v; }
            set { if (drag) return; value = Clamp(value); if (Math.Abs(value - v) < 0.0005) return; v = value; InvalidateVisual(); }
        }
        static double Clamp(double d) { return double.IsNaN(d) ? 0 : d < 0 ? 0 : d > 1 ? 1 : d; }
        void At(MouseEventArgs e, bool raise)
        {
            double pad = Thin ? 0 : ActualHeight / 2;
            v = Clamp((e.GetPosition(this).X - pad) / (ActualWidth - 2 * pad));
            InvalidateVisual();
            if (raise && Changed != null) Changed(v);
        }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { e.Handled = true; drag = true; CaptureMouse(); At(e, LiveWhileDragging); }
        protected override void OnMouseMove(MouseEventArgs e) { if (drag) At(e, LiveWhileDragging); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (!drag) return; e.Handled = true; At(e, true); drag = false; ReleaseMouseCapture(); }
        protected override void OnLostMouseCapture(MouseEventArgs e) { drag = false; InvalidateVisual(); }
        protected override void OnMouseEnter(MouseEventArgs e) { if (Thin) InvalidateVisual(); }
        protected override void OnMouseLeave(MouseEventArgs e) { if (Thin) InvalidateVisual(); }
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if (Thin) return;
            e.Handled = true; v = Clamp(v + (e.Delta > 0 ? 0.02 : -0.02)); InvalidateVisual();
            if (Changed != null) Changed(v);
        }
        protected override void OnRender(DrawingContext d)
        {
            double w = ActualWidth, h = ActualHeight;
            d.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
            if (Thin)
            {
                double y = h / 2;
                d.DrawRoundedRectangle(Back, null, new Rect(0, y - 2, w, 4), 2, 2);
                if (v > 0) d.DrawRoundedRectangle(Fill, null, new Rect(0, y - 2, Math.Max(4, w * v), 4), 2, 2);
                if (IsMouseOver || drag) d.DrawEllipse(Fill, null, new Point(Math.Max(5, Math.Min(w - 5, w * v)), y), 5, 5);
                return;
            }
            d.DrawRoundedRectangle(Back, null, new Rect(0, 0, w, h), h / 2, h / 2);
            d.DrawRoundedRectangle(Fill, null, new Rect(0, 0, h + (w - h) * v, h), h / 2, h / 2);
            if (Glyph != null)
            {
                FormattedText f = new FormattedText(Glyph, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface(T.Icons, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 13, T.Dark ? T.B(190, 40, 40, 46) : T.White, 1.25);
                d.DrawText(f, new Point(h / 2 - f.Width / 2 + 1, h / 2 - f.Height / 2));
            }
        }
        protected override AutomationPeer OnCreateAutomationPeer() { return new Peer(this); }
        class Peer : FrameworkElementAutomationPeer, IRangeValueProvider
        {
            public Peer(Slide s) : base(s) { }
            Slide S { get { return (Slide)Owner; } }
            protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.Slider; }
            public override object GetPattern(PatternInterface p) { return p == PatternInterface.RangeValue ? this : base.GetPattern(p); }
            public void SetValue(double x) { S.v = Clamp(x / 100); S.InvalidateVisual(); if (S.Changed != null) S.Changed(S.v); }
            public double Value { get { return Math.Round(S.v * 100); } }
            public bool IsReadOnly { get { return false; } }
            public double Maximum { get { return 100; } }
            public double Minimum { get { return 0; } }
            public double LargeChange { get { return 10; } }
            public double SmallChange { get { return 2; } }
        }
    }

    // ───────────────────────────────────────────────────────────── Windows

    /// <summary>Borderless topmost window that never takes focus from the app you are using.</summary>
    class Bare : Window
    {
        public IntPtr H;
        public Bare()
        {
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Background = Brushes.Transparent; FontFamily = T.Font; UseLayoutRounding = true; SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        }
        public double Scale { get { PresentationSource s = PresentationSource.FromVisual(this); return s == null ? 1 : s.CompositionTarget.TransformToDevice.M11; } }
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            HwndSource s = (HwndSource)PresentationSource.FromVisual(this);
            H = s.Handle;
            N.SetWindowLong(H, -20, N.GetWindowLong(H, -20) | 0x08000000 | 0x80);   // NOACTIVATE | TOOLWINDOW
            s.AddHook(Wnd);
            if (!AllowsTransparency)
            {
                s.CompositionTarget.BackgroundColor = Colors.Transparent;
                N.MARGINS m = new N.MARGINS(); m.L = m.R = m.T = m.B = -1;
                N.DwmExtendFrameIntoClientArea(H, ref m);
            }
        }
        protected virtual IntPtr Wnd(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == 0x21) { handled = true; return new IntPtr(3); }   // WM_MOUSEACTIVATE → MA_NOACTIVATE
            return IntPtr.Zero;
        }
        protected void Backdrop(Color tint, bool round)
        {
            int corner = round ? 2 : 1, dark = T.Dark ? 1 : 0;
            N.DwmSetWindowAttribute(H, 33, ref corner, 4);
            N.DwmSetWindowAttribute(H, 20, ref dark, 4);
            Background = new SolidColorBrush(tint);   // always opaque: nothing behind it is ever composited
        }
    }

    /// <summary>The single open popup. Built when opened, thrown away when closed, so idle cost is zero.</summary>
    class Pop : Bare
    {
        static Pop cur;
        public static string Id { get { return cur == null ? null : cur.id; } }
        public static event Action Changed;
        static readonly List<Action> cleanup = new List<Action>();
        string id;

        /// <summary>Called by panels while building, to undo their event subscriptions.</summary>
        public static void OnClose(Action a) { cleanup.Add(a); }

        public static void Toggle(string id, FrameworkElement anchor, bool alignRight, Func<FrameworkElement> build)
        {
            if (Id == id) { Dismiss(); return; }
            Open(id, anchor, alignRight, build);
        }

        public static void Open(string id, FrameworkElement anchor, bool alignRight, Func<FrameworkElement> build)
        {
            Dismiss();
            Pop p = new Pop(); p.id = id;
            FrameworkElement c = build();
            Border pad = new Border(); pad.Padding = new Thickness(id.StartsWith("menu") || id.StartsWith("dock") ? 5 : 12); 
            Window host = Window.GetWindow(anchor); bool above = host != App.Bar;
            ScrollViewer sv = U.Scroll(c, 0); pad.Child = sv;   // scrolls only when the screen is too low for the whole panel
            sv.MaxHeight = Math.Max(120, (above ? App.DockWin.BarTop - Cfg.BarHeight : N.ScreenH - Cfg.BarHeight) - 16 - 2 * pad.Padding.Top);
            pad.RenderTransformOrigin = new Point(0.5, 0);
            p.Content = pad;
            p.SizeToContent = SizeToContent.WidthAndHeight;
            pad.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Point a = anchor.TranslatePoint(new Point(above ? anchor.ActualWidth / 2 : 0, 0), host); a.X += host.Left; a.Y += host.Top;
            double w = pad.DesiredSize.Width, sw = N.ScreenW;
            double x = above ? a.X - w / 2 : alignRight ? a.X + anchor.ActualWidth - w : a.X;
            p.Left = Math.Max(8, Math.Min(sw - w - 8, x));
            p.Top = above ? App.DockWin.BarTop - pad.DesiredSize.Height - 8 : Cfg.BarHeight + 6;
            cur = p;
            double sc = N.ScreenScale; int px = (int)Math.Round(p.Left * sc), py = (int)Math.Round(p.Top * sc);
            p.Show();
            N.SetWindowPos(p.H, IntPtr.Zero, px, py, 0, 0, N.SWP_NOSIZE | N.SWP_NOZORDER | N.SWP_NOACTIVATE);   // exact, also after the display scale was changed
            if (Cfg.Animations)
            {
                TranslateTransform t = new TranslateTransform(); pad.RenderTransform = t;
                CubicEase ease = new CubicEase(); ease.EasingMode = EasingMode.EaseOut;
                DoubleAnimation m = new DoubleAnimation(above ? 8 : -8, 0, T.Ms(160)); m.EasingFunction = ease;
                t.BeginAnimation(TranslateTransform.YProperty, m);
                pad.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, T.Ms(120)));
            }
            App.Bar.WatchOutside(true);
            if (Changed != null) Changed();
        }

        public static void Dismiss()
        {
            if (cur == null) return;
            Pop p = cur; cur = null;
            foreach (Action a in cleanup) a();
            cleanup.Clear();
            p.Close();
            App.Bar.WatchOutside(false);
            if (Changed != null) Changed();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            Backdrop(T.PanelTint, true);
        }
    }

    // ───────────────────────────────────────────────────────────── Menus

    class MI
    {
        public string Text, Key; public Action Do; public bool Sep, Check, Off, Confirm;
        public MI(string t, string key, Action a) { Text = t; Key = key; Do = a; }
        public MI(string t, Action a) : this(t, "", a) { }
        public static MI Line { get { MI m = new MI("", null); m.Sep = true; return m; } }
        /// <summary>Destructive entries ask for a second click in place.</summary>
        public MI Ask() { Confirm = true; return this; }
        public MI Checked(bool b) { Check = b; return this; }
        public MI Disabled(bool b) { Off = b; return this; }
    }

    static class Menu
    {
        public static FrameworkElement Build(IEnumerable<MI> items)
        {
            StackPanel p = new StackPanel(); p.MinWidth = 210;
            foreach (MI i in items) p.Children.Add(i.Sep ? U.Line() : Item(i));
            return p;
        }
        static FrameworkElement Item(MI i)
        {
            TextBlock check = U.Icon(i.Check ? "\uE73E" : "", 10, T.Fg); check.Width = 18;
            TextBlock text = U.Text(i.Text, 13, i.Off ? T.Fg3 : T.Fg), key = U.Text(i.Key, 12, T.Fg3);
            key.Margin = new Thickness(28, 0, 6, 0);
            Btn b = new Btn(U.Split(check, text, key), 5, null);
            b.Height = 26; b.Hover = T.Accent; b.Label = i.Text;
            if (i.Off) { b.IsHitTestVisible = false; return b; }
            b.MouseEnter += delegate { text.Foreground = check.Foreground = key.Foreground = T.White; };
            b.MouseLeave += delegate { text.Foreground = check.Foreground = T.Fg; key.Foreground = T.Fg3; };
            bool armed = !i.Confirm;
            b.Click += delegate
            {
                if (!armed) { armed = true; text.Text = "Click again to " + char.ToLower(i.Text[0]) + i.Text.Substring(1); b.Hover = T.Red; b.Held = true; return; }
                Pop.Dismiss();
                if (i.Do != null) i.Do();
            };
            return b;
        }
    }
}
