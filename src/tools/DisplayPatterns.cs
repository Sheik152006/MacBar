using System;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DisplayTuner
{
    public enum Pattern { Scene, Shadows, Highlights, Gradient, Colour, Sharpness, Photo, Black, White, Red, Green, Blue, Dark }

    /// <summary>Draws reference images at exact device pixels. The tuning itself happens downstream, in the display.</summary>
    public class PatternView : FrameworkElement
    {
        Pattern kind;
        public Pattern Kind { get { return kind; } set { kind = value; cache = null; RenderOptions.SetBitmapScalingMode(this, value == Pattern.Photo ? BitmapScalingMode.HighQuality : BitmapScalingMode.NearestNeighbor); InvalidateVisual(); } }
        public BitmapSource Photo;
        BitmapSource cache;

        public PatternView()
        {
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
            SnapsToDevicePixels = true;
        }
        protected override void OnRenderSizeChanged(SizeChangedInfo i) { cache = null; base.OnRenderSizeChanged(i); }

        static readonly Typeface Face = new Typeface("Segoe UI");
        static void Text(DrawingContext dc, string s, double x, double y, double size, Color c)
        {
            dc.DrawText(new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, new SolidColorBrush(c)), new Point(x, y));
        }
        static Color Grey(int v) { return Color.FromRgb((byte)v, (byte)v, (byte)v); }
        static Brush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 2 || h < 2) return;
            var src = PresentationSource.FromVisual(this);
            double scale = src == null ? 1 : src.CompositionTarget.TransformToDevice.M11;
            int pw = (int)Math.Round(w * scale), ph = (int)Math.Round(h * scale);
            var all = new Rect(0, 0, w, h);
            switch (kind)
            {
                case Pattern.Scene:
                    if (cache == null) cache = DuskScene(pw, ph);
                    dc.DrawImage(cache, all); break;
                case Pattern.Photo:
                    dc.DrawRectangle(Brushes.Black, null, all);
                    if (Photo != null)
                    {
                        double s = Math.Min(w / Photo.PixelWidth, h / Photo.PixelHeight);
                        double iw = Photo.PixelWidth * s, ih = Photo.PixelHeight * s;
                        dc.DrawImage(Photo, new Rect((w - iw) / 2, (h - ih) / 2, iw, ih));
                    }
                    break;
                case Pattern.Shadows: Bars(dc, w, h, 0, 24, 0, "Level {0}", 110, "On a well-set screen the bars fade in from about level 3 to 5. Level 0 should vanish."); break;
                case Pattern.Highlights: Bars(dc, w, h, 231, 255, 255, "{0}", 60, "You should be able to tell most of these apart from the white around them."); break;
                case Pattern.Gradient: Gradient(dc, w, h, pw, ph); break;
                case Pattern.Colour: Colours(dc, w, h, pw, ph); break;
                case Pattern.Sharpness: Sharp(dc, w, h, scale); break;
                case Pattern.Dark:
                    dc.DrawRectangle(Brushes.Black, null, all);
                    dc.DrawRectangle(B(Grey(70)), null, new Rect(w * .35, h * .35, w * .3, h * .3)); break;
                default:
                    Color c = kind == Pattern.Black ? Colors.Black : kind == Pattern.White ? Colors.White
                        : kind == Pattern.Red ? Color.FromRgb(255, 0, 0) : kind == Pattern.Green ? Color.FromRgb(0, 255, 0) : Color.FromRgb(0, 0, 255);
                    dc.DrawRectangle(B(c), null, all); break;
            }
        }

        static void Bars(DrawingContext dc, double w, double h, int from, int to, int bg, string fmt, int ink, string note)
        {
            dc.DrawRectangle(B(Grey(bg)), null, new Rect(0, 0, w, h));
            int n = 13;
            double gap = w * 0.012, bw = (w * 0.94 - gap * (n - 1)) / n, x = w * 0.03;
            for (int i = 0; i < n; i++)
            {
                int v = from + (to - from) * i / (n - 1);
                dc.DrawRectangle(B(Grey(v)), null, new Rect(Math.Round(x), Math.Round(h * .12), Math.Round(bw), Math.Round(h * .62)));
                Text(dc, v.ToString(), x + 2, h * .76, Math.Max(10, h * .032), Grey(bg == 0 ? ink : 255 - ink * 2));
                x += bw + gap;
            }
            Text(dc, note, w * .03, h * .87, Math.Max(11, h * .034), Grey(bg == 0 ? 130 : 90));
        }

        static BitmapSource Make(int w, int h, Func<int, int, int> rgb)
        {
            var px = new int[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) px[y * w + x] = rgb(x, y);
            var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4);
            b.Freeze();
            return b;
        }
        static int Rgb(double r, double g, double b)
        {
            Func<double, int> c = v => (int)Math.Max(0, Math.Min(255, v * 255 + 0.5));
            return c(r) << 16 | c(g) << 8 | c(b);
        }

        void Gradient(DrawingContext dc, double w, double h, int pw, int ph)
        {
            if (cache == null)
                cache = Make(pw, ph, (x, y) =>
                {
                    double t = x / (double)(pw - 1), r = y / (double)ph;
                    if (r < .4) return Rgb(t, t, t);
                    if (r < .6) { t = Math.Floor(t * 16) / 15; return Rgb(t, t, t); }
                    if (r < .73) return Rgb(t, 0, 0);
                    if (r < .87) return Rgb(0, t, 0);
                    return Rgb(0, 0, t);
                });
            dc.DrawImage(cache, new Rect(0, 0, w, h));
        }

        void Colours(DrawingContext dc, double w, double h, int pw, int ph)
        {
            if (cache == null)
                cache = Make(pw, ph, (x, y) =>
                {
                    double t = x / (double)(pw - 1), r = y / (ph * .62);
                    if (r >= 1) return 0x202020;
                    double sat = r;
                    double hue = t * 6; int k = (int)hue % 6; double f = hue - Math.Floor(hue);
                    double p = 1 - sat, q = 1 - sat * f, u = 1 - sat * (1 - f), v = .92;
                    double[] c = k == 0 ? new[] { 1, u, p } : k == 1 ? new[] { q, 1, p } : k == 2 ? new[] { p, 1, u }
                        : k == 3 ? new[] { p, q, 1 } : k == 4 ? new[] { u, p, 1 } : new[] { 1, p, q };
                    return Rgb(c[0] * v, c[1] * v, c[2] * v);
                });
            dc.DrawImage(cache, new Rect(0, 0, w, h));
            // skin tones light to deep, then foliage, sky, neutral
            int[] sw = { 0xF6D7C3, 0xE3B08F, 0xC68A66, 0x9A6144, 0x6B4030, 0x3E261D, 0x5A7A3A, 0x6F9FD0, 0xC8C8C8, 0x808080 };
            double bw = w * .94 / sw.Length;
            for (int i = 0; i < sw.Length; i++)
                dc.DrawRectangle(B(Color.FromRgb((byte)(sw[i] >> 16), (byte)(sw[i] >> 8), (byte)sw[i])), null,
                    new Rect(Math.Round(w * .03 + i * bw), Math.Round(h * .68), Math.Round(bw - 4), Math.Round(h * .26)));
        }

        void Sharp(DrawingContext dc, double w, double h, double scale)
        {
            dc.DrawRectangle(B(Grey(245)), null, new Rect(0, 0, w, h));
            double x = Math.Round(w * .04), s = Math.Min(w * .2, h * .4);
            int n = (int)(s * scale); s = n / scale;
            for (int k = 0; k < 4; k++)
            {
                int kk = k;
                var b = Make(n, n, (px, py) => (kk == 0 ? py % 2 : kk == 1 ? px % 2 : kk == 2 ? (px + py) % 2 : (px / 2) % 2) == 0 ? 0xFFFFFF : 0);
                dc.DrawImage(b, new Rect(Math.Round(x * scale) / scale, Math.Round(h * .08 * scale) / scale, s, s));
                x += s + w * .035;
            }
            double y = h * .08 + s + h * .05;
            foreach (double size in new[] { 9.0, 11, 13, 16, 21 })
            {
                Text(dc, "Hydronephrosis 0O 1lI rn m 8B, clear strokes at " + size + " px", w * .04, y, size, Colors.Black);
                y += size * 1.55;
            }
        }

        static double Hash(int x, int y)
        {
            unchecked { int n = x * 374761393 + y * 668265263; n = (n ^ (n >> 13)) * 1274126177; return ((n ^ (n >> 16)) & 0xFFFF) / 65535.0; }
        }
        static double Noise(double x, double y)
        {
            int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y); double fx = x - xi, fy = y - yi;
            fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
            double a = Hash(xi, yi), b = Hash(xi + 1, yi), c = Hash(xi, yi + 1), d = Hash(xi + 1, yi + 1);
            return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
        }

        /// <summary>A dusk seascape: near-black hills, a bright sun, stars and smooth sky, to show every slider at work.</summary>
        static BitmapSource DuskScene(int w, int h)
        {
            double asp = w / (double)h, horizon = .62, sx = .64 * asp, sy = .565;
            return Make(w, h, (px, py) =>
            {
                double x = px / (double)h, y = py / (double)h;
                double r, g, b, dither = (Hash(px, py) - .5) / 255;
                double my = y <= horizon ? y : 2 * horizon - y; // water mirrors the sky
                double wob = 0;
                if (y > horizon)
                {
                    double depth = (y - horizon) / (1 - horizon);
                    wob = (Noise(x * 14 / (depth + .12), y * 90 / (depth * .8 + .2)) - .5);
                    my += wob * .10 * (depth + .25);
                }
                double t = Math.Max(0, Math.Min(1, my / horizon));
                double up = Math.Pow(t, 2.1), hot = Math.Pow(t, 7);
                r = .015 + .55 * up + .36 * hot; g = .022 + .22 * up + .30 * hot; b = .075 + .27 * up - .10 * hot;
                double cl = Noise(x * 2.2 + 3, my * 13) * .6 + Noise(x * 5, my * 31) * .4;
                double band = Math.Max(0, cl - .52) * 2.2 * Math.Exp(-Math.Pow((my - .36) / .13, 2));
                r += band * .42; g += band * .13; b += band * .16;
                double d = Math.Sqrt((x - sx) * (x - sx) + (my - sy) * (my - sy));
                double glow = Math.Exp(-d * 5.5) * .55, disc = 1 / (1 + Math.Exp((d - .042) * 420));
                r += glow + disc; g += glow * .55 + disc * .9; b += glow * .12 + disc * .62;
                if (y < .4)
                {
                    int cx = px / 9, cy = py / 9;
                    if (Hash(cx + 71, cy + 13) > .986 && px % 9 == 4 && py % 9 == 4) { double s = (1 - y / .4) * (.35 + .65 * Hash(cx, cy)); r += s; g += s; b += s; }
                }
                if (y > horizon)
                {
                    double depth = (y - horizon) / (1 - horizon);
                    double k = .62 - .38 * depth + wob * .35;
                    double path = Math.Exp(-Math.Pow((x - sx) / (.035 + depth * .16), 2)) * Math.Max(0, wob + .22) * 1.5;
                    r = r * k + path * .95; g = g * k + path * .62; b = b * k + .012 + path * .30;
                }
                else
                {
                    double far = horizon - .035 - .05 * Noise(x * 3.1, 1.5) - .012 * Noise(x * 14, 4.2) + (x > sx - .3 && x < sx + .3 ? .055 * Math.Pow(Math.Cos((x - sx) / .3 * 1.5708), 2) : 0);
                    if (y > far) { double m = .5 + .5 * (y - far) / .1; r = .10 * m + glow * .16; g = .055 * m + glow * .06; b = .088 * m; }
                }
                // near headland, deliberately in the 2-6% range so black-level changes are visible
                double head = 1.10 - .64 * Math.Exp(-Math.Pow(x / (.42 * asp), 2)) - .02 * Noise(x * 16, 9) - .008 * Noise(x * 60, 2);
                if (y > head) { double tex = .022 + .035 * Noise(x * 38, y * 60) * Math.Exp(-(y - head) * 9); r = tex * 1.1; g = tex; b = tex * .95; }
                return Rgb(r + dither, g + dither, b + dither);
            });
        }
    }

    /// <summary>Plots the live lookup table for each channel against a straight line.</summary>
    public class CurveView : FrameworkElement
    {
        ushort[] ramp;
        public void Show(ushort[] r) { ramp = r; InvalidateVisual(); }
        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight, p = 10;
            dc.DrawRectangle(B(0x15, 0x15, 0x15), null, new Rect(0, 0, w, h));
            var grid = new Pen(B(0x33, 0x33, 0x33), 1);
            dc.DrawLine(grid, new Point(p, h - p), new Point(w - p, p));
            dc.DrawLine(grid, new Point(p, h - p), new Point(w - p, h - p));
            dc.DrawLine(grid, new Point(p, p), new Point(p, h - p));
            if (ramp == null) return;
            Brush[] c = { B(0xF0, 0x6A, 0x5E), B(0x7B, 0xD0, 0x7F), B(0x6F, 0xA8, 0xF5) };
            for (int k = 0; k < 3; k++) dc.DrawGeometry(null, new Pen(c[k], 1.4), Line(ramp, k, p, p, w - 2 * p, h - 2 * p));
        }
        static Brush B(byte r, byte g, byte b) { return new SolidColorBrush(Color.FromRgb(r, g, b)); }
        public static Geometry Line(ushort[] ramp, int ch, double x, double y, double w, double h)
        {
            var g = new StreamGeometry();
            using (var s = g.Open())
                for (int i = 0; i <= 255; i += 5)
                {
                    var pt = new Point(x + w * i / 255.0, y + h - h * ramp[ch * 256 + i] / 65535.0);
                    if (i == 0) s.BeginFigure(pt, false, false); else s.LineTo(pt, true, true);
                }
            g.Freeze();
            return g;
        }
    }

    public class FullScreenPattern : Window
    {
        readonly PatternView view = new PatternView();
        public FullScreenPattern(Pattern start, BitmapSource photo)
        {
            Title = "Display Tuner test pattern"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized; Topmost = true; Background = Brushes.Black; Cursor = Cursors.None; ShowInTaskbar = false;
            view.Photo = photo; view.Kind = start; Content = view;
            MouseLeftButtonUp += (s, e) => Step(1);
            KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) Close();
                else if (e.Key == Key.Right || e.Key == Key.Space) Step(1);
                else if (e.Key == Key.Left) Step(-1);
            };
        }
        void Step(int d)
        {
            int n = (int)Pattern.Blue + 1;
            int k = (int)view.Kind;
            do k = (k + d + n) % n; while (k == (int)Pattern.Photo && view.Photo == null);
            view.Kind = (Pattern)k;
        }
    }
}
