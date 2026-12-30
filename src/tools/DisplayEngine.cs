using System;
using System.Collections.Generic;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;

namespace DisplayTuner
{
    /// <summary>One picture mode. Percent-style values run 0-100 unless noted.</summary>
    public class Mode
    {
        public string Name = "";
        public string Desc = "";
        public bool BuiltIn;
        public double Gamma = 2.2;       // target display gamma
        public double Contrast;          // mid-tone S-curve
        public double BlackDepth;        // pulls near-black down
        public double Shadow;            // lifts shadow detail
        public double Temp = 6500;       // white point, kelvin
        public double Tint;              // -50 green .. +50 magenta
        public double Vibrance;          // -100 .. 100
        public double Gamut;             // compensation for the panel's own primaries
        public double Backlight = -1;    // -1 = leave the user's level alone
        public bool Dynamic;             // content-driven backlight dimming
        public double Text;              // ClearType contrast 1000-2200, 0 = leave alone

        public Mode Clone() { return (Mode)MemberwiseClone(); }

        public static List<Mode> Defaults()
        {
            var l = new List<Mode>();
            l.Add(new Mode { Name = "Standard", Desc = "The panel close to its factory look, at your own brightness." });
            l.Add(new Mode { Name = "Filmmaker", Desc = "What the colourist saw: D65 white, 2.4 gamma, no added colour. Best in a dim room.", Gamma = 2.4, Gamut = 70, Backlight = 50 });
            l.Add(new Mode { Name = "Cinema", Desc = "Warmer and a little richer than Filmmaker, for evening films with a lamp on.", Gamma = 2.3, Contrast = 15, BlackDepth = 15, Temp = 5800, Vibrance = 12, Gamut = 60, Backlight = 65 });
            l.Add(new Mode { Name = "OLED Black", Desc = "Deep blacks for an LCD. The backlight drops in dark scenes while the picture is held up to match.", Gamma = 2.25, Contrast = 25, BlackDepth = 55, Temp = 6700, Vibrance = 22, Gamut = 60, Backlight = 80, Dynamic = true });
            l.Add(new Mode { Name = "Vivid", Desc = "Cool white, strong colour, full brightness. The showroom look.", Gamma = 2.15, Contrast = 35, BlackDepth = 20, Temp = 7600, Vibrance = 45, Gamut = 50, Backlight = 100 });
            l.Add(new Mode { Name = "HDR Effect", Desc = "Opens shadows and adds punch, so ordinary video feels closer to HDR.", Gamma = 2.1, Contrast = 45, Shadow = 35, Vibrance = 30, Gamut = 60, Backlight = 100, Dynamic = true });
            l.Add(new Mode { Name = "Game", Desc = "Lifts dark corners so you can see into them. No dimming, no surprises.", Gamma = 2.0, Contrast = 10, Shadow = 55, Temp = 7000, Vibrance = 20, Gamut = 40, Backlight = 90 });
            l.Add(new Mode { Name = "Photo sRGB", Desc = "For editing and judging photos: sRGB colour corrected for this panel.", Gamut = 100, Backlight = 60 });
            l.Add(new Mode { Name = "Crisp Text", Desc = "Darker, sharper letters for documents and slides.", Gamma = 2.3, Contrast = 30, BlackDepth = 20, Backlight = 80, Text = 1000 });
            l.Add(new Mode { Name = "Reading", Desc = "Paper-like white and quiet colour for long study sessions.", Temp = 5000, Vibrance = -25, Backlight = 45, Text = 1000 });
            l.Add(new Mode { Name = "Night", Desc = "Low, warm light with much less blue.", Temp = 3200, Backlight = 25 });
            foreach (var m in l) m.BuiltIn = true;
            return l;
        }
    }

    /// <summary>What the by-eye calibration learned about this panel.</summary>
    public class PanelProfile
    {
        public double[] Native = { 2.2, 2.2, 2.2 };
        public double Lift;         // near-black offset, in 8-bit codes
        public double TrimWarm;     // -50 .. 50
        public double TrimTint;     // -50 .. 50
        public bool Calibrated;
        public PanelProfile Clone()
        {
            var p = (PanelProfile)MemberwiseClone();
            p.Native = (double[])Native.Clone();
            return p;
        }
    }

    public class Settings
    {
        public List<Mode> Modes = Mode.Defaults();
        public string Selected = "Standard";
        public bool Enabled = true;
        public PanelProfile Profile = new PanelProfile();

        public static string Dir = AppDomain.CurrentDomain.BaseDirectory;   // MacBar points this at Display Tuner's folder, so both share one set of settings
        static string FilePath { get { return Path.Combine(Dir, "settings.json"); } }

        public static Settings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var s = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(FilePath));
                    if (s != null && s.Modes != null && s.Modes.Count > 0 && s.Profile != null
                        && s.Profile.Native != null && s.Profile.Native.Length == 3) return s;
                }
            }
            catch (Exception) { /* unreadable file: fall back to defaults, keep a copy */
                try { File.Copy(FilePath, FilePath + ".bad", true); } catch (Exception) { }
            }
            return new Settings();
        }

        public string Save()
        {
            try
            {
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(this));
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);
                return null;
            }
            catch (Exception e) { return e.Message; }
        }
    }

    /// <summary>Pure colour maths. No system calls, so it can be tested on its own.</summary>
    public static class ColorMath
    {
        static readonly double[] SRgb = { 0.64, 0.33, 0.30, 0.60, 0.15, 0.06 };
        const double D65x = 0.3127, D65y = 0.3290;

        public static double[,] Mul(double[,] a, double[,] b)
        {
            var r = new double[3, 3];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++)
                for (int k = 0; k < 3; k++) r[i, j] += a[i, k] * b[k, j];
            return r;
        }
        public static double[] Mul(double[,] a, double[] v)
        {
            var r = new double[3];
            for (int i = 0; i < 3; i++) for (int k = 0; k < 3; k++) r[i] += a[i, k] * v[k];
            return r;
        }
        public static double[,] Inv(double[,] m)
        {
            double a = m[0, 0], b = m[0, 1], c = m[0, 2], d = m[1, 0], e = m[1, 1], f = m[1, 2], g = m[2, 0], h = m[2, 1], i = m[2, 2];
            double det = a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
            return new double[,] {
                { (e*i-f*h)/det, (c*h-b*i)/det, (b*f-c*e)/det },
                { (f*g-d*i)/det, (a*i-c*g)/det, (c*d-a*f)/det },
                { (d*h-e*g)/det, (b*g-a*h)/det, (a*e-b*d)/det } };
        }
        static double[] XyToXyz(double x, double y) { return new[] { x / y, 1.0, (1 - x - y) / y }; }

        static double[,] RgbToXyz(double[] p, double wx, double wy)
        {
            var m = new double[3, 3];
            for (int c = 0; c < 3; c++)
            {
                var v = XyToXyz(p[c * 2], p[c * 2 + 1]);
                for (int r = 0; r < 3; r++) m[r, c] = v[r];
            }
            var s = Mul(Inv(m), XyToXyz(wx, wy));
            for (int c = 0; c < 3; c++) for (int r = 0; r < 3; r++) m[r, c] *= s[c];
            return m;
        }

        /// <summary>White point chromaticity: daylight locus above 5000 K, blackbody below 4000 K, blended between.</summary>
        public static double[] WhiteXy(double k)
        {
            double t = Math.Max(2000, Math.Min(12000, k));
            double px = t <= 4000
                ? -0.2661239e9 / (t * t * t) - 0.2343589e6 / (t * t) + 0.8776956e3 / t + 0.179910
                : -3.0258469e9 / (t * t * t) + 2.1070379e6 / (t * t) + 0.2226347e3 / t + 0.240390;
            double py = t <= 2222
                ? -1.1063814 * px * px * px - 1.34811020 * px * px + 2.18555832 * px - 0.20219683
                : t <= 4000
                    ? -0.9549476 * px * px * px - 1.37418593 * px * px + 2.09137015 * px - 0.16748867
                    : 3.0817580 * px * px * px - 5.87338670 * px * px + 3.75112997 * px - 0.37001483;
            if (t <= 4000) return new[] { px, py };
            double dx = t <= 7000
                ? -4.6070e9 / (t * t * t) + 2.9678e6 / (t * t) + 0.09911e3 / t + 0.244063
                : -2.0064e9 / (t * t * t) + 1.9018e6 / (t * t) + 0.24748e3 / t + 0.237040;
            double dy = -3.0 * dx * dx + 2.870 * dx - 0.275;
            double w = Math.Min(1, (t - 4000) / 1000);
            return new[] { px + (dx - px) * w, py + (dy - py) * w };
        }

        /// <summary>Linear-light gain per channel that moves this panel's white to the requested one.</summary>
        public static double[] WhiteGains(PanelInfo panel, double kelvin, double tint)
        {
            var m = RgbToXyz(panel.Primaries, panel.WhiteX, panel.WhiteY);
            var xy = WhiteXy(kelvin);
            var g = Mul(Inv(m), XyToXyz(xy[0], xy[1]));
            g[1] *= 1 - tint / 50.0 * 0.12;
            double max = Math.Max(g[0], Math.Max(g[1], g[2]));
            for (int i = 0; i < 3; i++) g[i] = Math.Max(0.02, g[i] / max);
            return g;
        }

        static double[,] Identity() { return new double[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } }; }

        /// <summary>
        /// sRGB to panel primaries. Windows applies the matrix to gamma-encoded pixels, so the exact
        /// linear-light matrix is refitted by least squares in encoded space, keeping greys neutral.
        /// </summary>
        public static double[,] GamutMatrix(PanelInfo panel)
        {
            var lin = Mul(Inv(RgbToXyz(panel.Primaries, D65x, D65y)), RgbToXyz(SRgb, D65x, D65y));
            var fit = new double[3, 3];
            for (int row = 0; row < 3; row++)
            {
                double aa = 0, ab = 0, bb = 0, ay = 0, by = 0;
                for (int r = 0; r <= 8; r++) for (int g = 0; g <= 8; g++) for (int b = 0; b <= 8; b++)
                {
                    double er = r / 8.0, eg = g / 8.0, eb = b / 8.0;
                    double o = lin[row, 0] * Math.Pow(er, 2.2) + lin[row, 1] * Math.Pow(eg, 2.2) + lin[row, 2] * Math.Pow(eb, 2.2);
                    if (o <= 0.0005 || o >= 1) continue; // out of the panel's reach, would skew the fit
                    double p = er - eb, q = eg - eb, y = Math.Pow(o, 1 / 2.2) - eb;
                    aa += p * p; ab += p * q; bb += q * q; ay += p * y; by += q * y;
                }
                double det = aa * bb - ab * ab;
                double k1 = (ay * bb - by * ab) / det, k2 = (by * aa - ay * ab) / det;
                fit[row, 0] = k1; fit[row, 1] = k2; fit[row, 2] = 1 - k1 - k2;
            }
            return fit;
        }

        public static double[,] Matrix(Mode m, PanelProfile p, PanelInfo panel)
        {
            var g = GamutMatrix(panel);
            double a = m.Gamut / 100;
            var id = Identity();
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) g[i, j] = id[i, j] + (g[i, j] - id[i, j]) * a;
            double s = 1 + m.Vibrance / 100 * (m.Vibrance > 0 ? 0.6 : 1.0);
            double[] w = { 0.2126, 0.7152, 0.0722 };
            var sat = new double[3, 3];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) sat[i, j] = (1 - s) * w[j] + (i == j ? s : 0);
            var r = Mul(sat, g);
            var white = White(m, p, panel);
            for (int i = 0; i < 3; i++)
            {
                double rest = Math.Min(1, Math.Pow(white[i], 1 / p.Native[i]) / RampFloor);
                for (int j = 0; j < 3; j++) r[i, j] *= rest;
            }
            return r;
        }

        public static bool IsIdentity(double[,] m)
        {
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++)
                if (Math.Abs(m[i, j] - (i == j ? 1 : 0)) > 0.002) return false;
            return true;
        }

        /// <summary>Tone shaping in encoded space, before gamma.</summary>
        static double Shape(double v, Mode m)
        {
            double c = m.Contrast / 100 * 0.6;
            double x = v + (v * v * (3 - 2 * v) - v) * c;
            double k = 0.8 * m.Shadow / 100 - 0.75 * m.BlackDepth / 100;
            return Math.Max(0, Math.Min(1, x * (1 + k * Math.Exp(-x / 0.15))));
        }

        // Windows rejects tables whose white falls too far. Channels that need less than this
        // (strong warm tints) get the rest of the cut from the colour matrix instead.
        const double RampFloor = 0.75;

        /// <summary>White-point gains for a mode plus the user's own white-balance trim, brightest channel = 1.</summary>
        static double[] White(Mode m, PanelProfile p, PanelInfo panel)
        {
            var gain = WhiteGains(panel, m.Temp, m.Tint);
            var trim = WhiteGains(panel, 6500 - p.TrimWarm * 30, p.TrimTint);
            var zero = WhiteGains(panel, 6500, 0);
            double max = 0;
            for (int c = 0; c < 3; c++) { gain[c] *= trim[c] / zero[c]; max = Math.Max(max, gain[c]); }
            for (int c = 0; c < 3; c++) gain[c] /= max;
            return gain;
        }

        /// <summary>
        /// 3 x 256 lookup table. dim is the backlight fraction in use (1 = no dimming); the table is
        /// raised by the same factor so mid-tones hold their brightness while black falls.
        /// </summary>
        public static ushort[] Ramp(Mode m, PanelProfile p, PanelInfo panel, double dim)
        {
            var ramp = new ushort[768];
            var gain = White(m, p, panel);
            for (int c = 0; c < 3; c++) gain[c] = Math.Max(gain[c], Math.Pow(RampFloor, p.Native[c]));
            double boost = 1 / Math.Max(0.2, dim);
            double knee = 1 - 0.15 * Math.Min(1, (boost - 1) / 0.3);
            for (int c = 0; c < 3; c++)
            {
                double prev = 0;
                for (int i = 0; i < 256; i++)
                {
                    double L = Math.Pow(Shape(i / 255.0, m), m.Gamma) * boost;
                    if (knee < 1 && L > knee) L = knee + (1 - knee) * (1 - Math.Exp(-(L - knee) / (1 - knee)));
                    L = Math.Min(1, L) * gain[c];
                    double o = Math.Pow(L, 1 / p.Native[c]);
                    if (i > 0 && p.Lift > 0) o = p.Lift / 255 + (1 - p.Lift / 255) * o;
                    o = Math.Max(prev, Math.Min(1, o));
                    prev = o;
                    ramp[c * 256 + i] = (ushort)Math.Round(o * 65535);
                }
            }
            return ramp;
        }

        public static ushort[] IdentityRamp()
        {
            var r = new ushort[768];
            for (int c = 0; c < 3; c++) for (int i = 0; i < 256; i++) r[c * 256 + i] = (ushort)(i * 257);
            return r;
        }

        /// <summary>Share of the sRGB triangle this panel can show (CIE xy area).</summary>
        public static double SrgbCoverage(PanelInfo panel)
        {
            var poly = new List<double[]>();
            for (int i = 0; i < 3; i++) poly.Add(new[] { SRgb[i * 2], SRgb[i * 2 + 1] });
            double full = Area(poly);
            var q = panel.Primaries;
            for (int e = 0; e < 3 && poly.Count > 0; e++)
            {
                double ax = q[e * 2], ay = q[e * 2 + 1], bx = q[(e + 1) % 3 * 2], by = q[(e + 1) % 3 * 2 + 1];
                var next = new List<double[]>();
                for (int i = 0; i < poly.Count; i++)
                {
                    var s = poly[i]; var t = poly[(i + 1) % poly.Count];
                    double ds = (bx - ax) * (s[1] - ay) - (by - ay) * (s[0] - ax);
                    double dt = (bx - ax) * (t[1] - ay) - (by - ay) * (t[0] - ax);
                    if (ds >= 0) next.Add(s);
                    if (ds >= 0 != dt >= 0)
                    {
                        double u = ds / (ds - dt);
                        next.Add(new[] { s[0] + (t[0] - s[0]) * u, s[1] + (t[1] - s[1]) * u });
                    }
                }
                poly = next;
            }
            return poly.Count < 3 ? 0 : Area(poly) / full;
        }
        static double Area(List<double[]> p)
        {
            double a = 0;
            for (int i = 0; i < p.Count; i++) { var s = p[i]; var t = p[(i + 1) % p.Count]; a += s[0] * t[1] - t[0] * s[1]; }
            return Math.Abs(a) / 2;
        }
    }

    /// <summary>Colour data the panel reports about itself (EDID, through WMI).</summary>
    public class PanelInfo
    {
        public double[] Primaries = { 0.64, 0.33, 0.30, 0.60, 0.15, 0.06 };
        public double WhiteX = 0.3127, WhiteY = 0.3290;
        public string Id = "Display";
        public bool FromPanel;

        public static PanelInfo Read()
        {
            var p = new PanelInfo();
            try
            {
                using (var s = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM WmiMonitorColorCharacteristics"))
                    foreach (ManagementObject o in s.Get())
                    {
                        var v = new double[8];
                        string[] names = { "Red", "Green", "Blue", "DefaultWhite" };
                        // Windows reports these as 10-bit EDID fractions, or on some drivers only the top 8 bits.
                        double max = 0;
                        for (int i = 0; i < 4; i++)
                        {
                            var c = (ManagementBaseObject)o[names[i]];
                            v[i * 2] = Convert.ToDouble(c["X"]); v[i * 2 + 1] = Convert.ToDouble(c["Y"]);
                            max = Math.Max(max, Math.Max(v[i * 2], v[i * 2 + 1]));
                        }
                        double scale = max > 256 ? 1024.0 : 256.0;
                        for (int i = 0; i < 8; i++) v[i] /= scale;
                        if (!Plausible(v)) continue;
                        Array.Copy(v, p.Primaries, 6);
                        p.WhiteX = v[6]; p.WhiteY = v[7];
                        string inst = Convert.ToString(o["InstanceName"]);
                        var parts = inst.Split('\\');
                        if (parts.Length > 1) p.Id = parts[1];
                        p.FromPanel = true;
                        break;
                    }
            }
            catch (Exception) { /* no EDID data: sRGB is assumed and the UI says so */ }
            return p;
        }
        static bool Plausible(double[] v)
        {
            return v[0] > 0.5 && v[0] < 0.75 && v[1] > 0.25 && v[1] < 0.40
                && v[2] > 0.10 && v[2] < 0.42 && v[3] > 0.45 && v[3] < 0.85
                && v[4] > 0.10 && v[4] < 0.20 && v[5] > 0.01 && v[5] < 0.16
                && v[6] > 0.25 && v[6] < 0.40 && v[7] > 0.25 && v[7] < 0.42;
        }
    }

    public enum Bypass { None, Identity, ProfileOnly }

    /// <summary>State to put things back to, kept on disk so a crash cannot strand the display.</summary>
    public class RestorePoint
    {
        public Dictionary<string, int[]> Ramps = new Dictionary<string, int[]>();
        public int Backlight = -1;
        public int TextContrast = -1;
    }

    /// <summary>Owns every change to the real display. All system calls happen on one worker thread.</summary>
    public class Driver
    {
        #region native
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateDC(string drv, string dev, string port, IntPtr mode);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool SetDeviceGammaRamp(IntPtr dc, ushort[] ramp);
        [DllImport("gdi32.dll")] static extern bool GetDeviceGammaRamp(IntPtr dc, [Out] ushort[] ramp);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr w);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr w, IntPtr dc);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int m);
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, int sw, int sh, int rop);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER bi, uint usage, out IntPtr bits, IntPtr sec, uint off);
        [DllImport("Magnification.dll")] static extern bool MagInitialize();
        [DllImport("Magnification.dll")] static extern bool MagUninitialize();
        [DllImport("Magnification.dll")] static extern bool MagSetFullscreenColorEffect([In] float[] m);
        [DllImport("Magnification.dll")] static extern bool MagGetFullscreenColorEffect([Out] float[] m);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfo(uint a, uint u, IntPtr p, uint f);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfo(uint a, uint u, ref uint p, uint f);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string dev, uint i, ref DISPLAY_DEVICE d, uint f);
        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonProc p, IntPtr data);
        delegate bool MonProc(IntPtr mon, IntPtr dc, IntPtr rect, IntPtr data);
        [DllImport("dxva2.dll")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr m, out uint n);
        [DllImport("dxva2.dll")] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr m, uint n, [Out] PHYSICAL_MONITOR[] a);
        [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitors(uint n, PHYSICAL_MONITOR[] a);
        [DllImport("dxva2.dll")] static extern bool GetMonitorBrightness(IntPtr h, out uint min, out uint cur, out uint max);
        [DllImport("dxva2.dll")] static extern bool SetMonitorBrightness(IntPtr h, uint v);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PHYSICAL_MONITOR { public IntPtr h; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string d; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Str;
            public int Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER
        {
            public int size, w, h; public short planes, bpp; public int comp, img, xp, yp, used, imp;
        }
        #endregion

        const int SW = 160, SH = 90;
        const double MinDim = 0.4;

        readonly object gate = new object();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly ManualResetEvent idle = new ManualResetEvent(false);
        readonly Thread worker;
        readonly string restoreFile;
        RestorePoint original;
        Mode mode = new Mode();
        PanelProfile profile = new PanelProfile();
        bool enabled, dirty, quit;
        Bypass bypass;

        // worker-thread state
        double dim = 1, blackFor;
        int lastBacklight = -1;
        double baseOverride = -1;
        ushort[] lastRamp;
        bool magOn, textTouched;
        IntPtr memDc, bmp, bits;
        byte[] sample = new byte[SW * SH * 4], line = new byte[SW * 4];
        readonly int[] hist = new int[256];
        int probe; double sinceFull; long lastRead; ushort[] steadyRamp;

        public Action Moved;   // raised on the worker when the user changes the brightness
        public readonly PanelInfo Panel;
        // Read by the UI for its status line.
        public volatile bool HasBacklight;
        public volatile int BacklightNow = -1;
        public volatile bool RampRefused;
        public volatile bool ColorFailed;
        public volatile int RampStrength = 100;
        public volatile int DimPercent = 100;
        public volatile string LastError;
        public int OriginalBacklight { get { return original.Backlight; } }

        public Driver()
        {
            Panel = PanelInfo.Read();
            restoreFile = Path.Combine(Settings.Dir, "restore.json");
            LoadRestorePoint();
            worker = new Thread(Run) { IsBackground = true, Name = "display" };
            worker.Start();
        }

        public void Set(Mode m, PanelProfile p, bool on)
        {
            lock (gate)
            {
                if (m.Name != mode.Name || m.Dynamic != mode.Dynamic) { holdFloor = 0; if (m.Name != mode.Name) baseOverride = -1; }
                else if (m.Backlight != mode.Backlight && (int)m.Backlight != (int)Math.Round(baseOverride))
                {
                    baseOverride = -1; holdFloor = 1; // moved by hand: hold exactly what was asked for
                }
                if (m.Name != mode.Name || on != enabled) switched = true;
                mode = m.Clone(); profile = p.Clone(); enabled = on; dirty = true;
                idle.Reset();
            }
            wake.Set();
        }
        public void SetBypass(Bypass b) { lock (gate) { bypass = b; dirty = true; idle.Reset(); } wake.Set(); }
        /// <summary>Blocks until the last request has reached the display.</summary>
        public bool WaitIdle(int ms) { return idle.WaitOne(ms); }

        /// <summary>Puts everything back the way it was found, then stops.</summary>
        public void Shutdown()
        {
            lock (gate) { quit = true; }
            wake.Set();
            worker.Join(4000);
        }

        void LoadRestorePoint()
        {
            try
            {
                if (File.Exists(restoreFile)) // left by a crash: it holds the true originals
                    original = new JavaScriptSerializer().Deserialize<RestorePoint>(File.ReadAllText(restoreFile));
            }
            catch (Exception) { original = null; }
            if (original != null && original.Ramps != null) { HasBacklight = ReadBacklight() >= 0 || Ddc(-1) >= 0; return; }
            original = new RestorePoint();
            foreach (var d in Displays())
            {
                var r = GetRamp(d);
                if (r != null) original.Ramps[d] = Array.ConvertAll(r, x => (int)x);
            }
            int b = ReadBacklight();
            if (b < 0) b = Ddc(-1);
            original.Backlight = b;
            HasBacklight = b >= 0;
            uint t = 0;
            if (SystemParametersInfo(0x200C, 0, ref t, 0)) original.TextContrast = (int)t;
            SaveRestorePoint();
        }
        void SaveRestorePoint()
        {
            try { File.WriteAllText(restoreFile, new JavaScriptSerializer().Serialize(original)); }
            catch (Exception e) { LastError = "Can't write to the app folder: " + e.Message; }
        }

        public static List<string> Displays()
        {
            var l = new List<string>();
            var d = new DISPLAY_DEVICE();
            d.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
            for (uint i = 0; EnumDisplayDevices(null, i, ref d, 0); i++)
            {
                if ((d.Flags & 1) != 0) l.Add(d.Name);
                d.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
            }
            return l;
        }

        public static ushort[] GetRamp(string dev)
        {
            IntPtr dc = CreateDC(dev, dev, null, IntPtr.Zero);
            if (dc == IntPtr.Zero) return null;
            try { var r = new ushort[768]; return GetDeviceGammaRamp(dc, r) ? r : null; }
            finally { DeleteDC(dc); }
        }

        /// <summary>
        /// Windows refuses tables too far from linear unless a registry limit is lifted. Rather than
        /// silently doing nothing, back off toward linear until it accepts, and report how far.
        /// </summary>
        static int SetRamp(string dev, ushort[] ramp)
        {
            IntPtr dc = CreateDC(dev, dev, null, IntPtr.Zero);
            if (dc == IntPtr.Zero) return 0;
            try
            {
                if (SetDeviceGammaRamp(dc, ramp)) return 100;
                var t = new ushort[768];
                for (int s = 95; s > 0; s -= 5)
                {
                    for (int i = 0; i < 768; i++)
                    {
                        double id = (i % 256) * 257.0;
                        t[i] = (ushort)(id + (ramp[i] - id) * s / 100.0);
                    }
                    if (SetDeviceGammaRamp(dc, t)) return s;
                }
                return 0;
            }
            finally { DeleteDC(dc); }
        }

        public static int ReadBacklight()
        {
            try
            {
                using (var s = new ManagementObjectSearcher(@"root\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE"))
                    foreach (ManagementObject o in s.Get()) return Convert.ToInt32(o["CurrentBrightness"]);
            }
            catch (Exception) { }
            return -1;
        }

        ManagementObject blMethods;
        bool WriteBacklight(int pct)
        {
            pct = Math.Max(1, Math.Min(100, pct));
            try
            {
                if (blMethods == null)
                    using (var s = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE"))
                        foreach (ManagementObject o in s.Get()) { blMethods = o; break; }
                if (blMethods != null)
                {
                    blMethods.InvokeMethod("WmiSetBrightness", new object[] { (uint)0, (byte)pct });
                    return true;
                }
            }
            catch (Exception) { blMethods = null; }
            return Ddc(pct) >= 0;
        }

        /// <summary>External monitors over DDC/CI. pct below 0 reads instead of writing.</summary>
        static int Ddc(int pct)
        {
            int result = -1;
            MonProc cb = delegate(IntPtr mon, IntPtr dc, IntPtr rc, IntPtr data)
            {
                uint n;
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(mon, out n) || n == 0) return true;
                var a = new PHYSICAL_MONITOR[n];
                if (!GetPhysicalMonitorsFromHMONITOR(mon, n, a)) return true;
                foreach (var m in a)
                {
                    uint lo, cur, hi;
                    if (!GetMonitorBrightness(m.h, out lo, out cur, out hi) || hi <= lo) continue;
                    if (pct >= 0) { if (SetMonitorBrightness(m.h, lo + (uint)((hi - lo) * pct / 100.0))) result = pct; }
                    else if (result < 0) result = (int)((cur - lo) * 100 / (hi - lo));
                }
                DestroyPhysicalMonitors(n, a);
                return true;
            };
            try { EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, cb, IntPtr.Zero); } catch (Exception) { }
            GC.KeepAlive(cb);
            return result;
        }

        void SetMatrix(double[,] m)
        {
            if (m == null || ColorMath.IsIdentity(m))
            {
                if (magOn) { MagUninitialize(); magOn = false; }
                ActiveMatrix = null;
                ColorFailed = false;
                return;
            }
            if (!magOn) { magOn = MagInitialize(); }
            var e = new float[25];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) e[i * 5 + j] = (float)m[j, i];
            e[18] = 1; e[24] = 1;
            ColorFailed = !magOn || !MagSetFullscreenColorEffect(e);
            var b = new float[25];
            ActiveMatrix = !ColorFailed && MagGetFullscreenColorEffect(b) ? b : null;
        }

        /// <summary>The matrix Windows reports as active, or null when none is.</summary>
        public volatile float[] ActiveMatrix;

        void SetText(double v)
        {
            uint want;
            if (v > 0) { want = (uint)Math.Max(1000, Math.Min(2200, v)); textTouched = true; }
            else { if (!textTouched || original.TextContrast < 0) return; want = (uint)original.TextContrast; textTouched = false; }
            uint now = 0;
            if (SystemParametersInfo(0x200C, 0, ref now, 0) && now == want) return;
            // Not written to the user's profile, so signing out also undoes it.
            SystemParametersInfo(0x200D, 0, (IntPtr)want, 0);
        }

        /// <summary>
        /// Compares two one-pixel lines with the last full sample, at a tenth of its cost. The lines move over the
        /// whole screen from check to check. Returns how many of a line's 160 points differ.
        /// </summary>
        int LineChange()
        {
            if (bits == IntPtr.Zero) return SW;
            int most = 0;
            IntPtr scr = GetDC(IntPtr.Zero);
            try
            {
                int w = GetSystemMetrics(0), h = GetSystemMetrics(1);
                for (int k = 0; k < 2; k++)
                {
                    probe = (probe + 37) % SH;
                    if (!StretchBlt(memDc, 0, probe, SW, 1, scr, 0, (2 * probe + 1) * h / (2 * SH), w, 1, 0x00CC0020)) return SW;
                    Marshal.Copy(bits + probe * SW * 4, line, 0, line.Length);
                    int off = 0;
                    for (int i = 0, j = probe * SW * 4; i < line.Length; i += 4, j += 4)
                        if (Math.Abs(line[i] - sample[j]) + Math.Abs(line[i + 1] - sample[j + 1]) + Math.Abs(line[i + 2] - sample[j + 2]) > 24) off++;
                    most = Math.Max(most, off);
                }
                return most;
            }
            finally { ReleaseDC(IntPtr.Zero, scr); }
        }

        /// <summary>Peak level on screen, 0-1, ignoring the brightest 1.5% of samples.</summary>
        double SamplePeak()
        {
            IntPtr scr = GetDC(IntPtr.Zero);
            try
            {
                if (memDc == IntPtr.Zero)
                {
                    memDc = CreateCompatibleDC(scr);
                    var bi = new BITMAPINFOHEADER { size = 40, w = SW, h = -SH, planes = 1, bpp = 32 };
                    bmp = CreateDIBSection(memDc, ref bi, 0, out bits, IntPtr.Zero, 0);
                    SelectObject(memDc, bmp);
                    SetStretchBltMode(memDc, 3);
                }
                if (bits == IntPtr.Zero) return -1;
                if (!StretchBlt(memDc, 0, 0, SW, SH, scr, 0, 0, GetSystemMetrics(0), GetSystemMetrics(1), 0x00CC0020)) return -1;
            }
            finally { ReleaseDC(IntPtr.Zero, scr); }
            Marshal.Copy(bits, sample, 0, sample.Length);
            Array.Clear(hist, 0, 256);
            for (int i = 0; i < sample.Length; i += 4) hist[Math.Max(sample[i], Math.Max(sample[i + 1], sample[i + 2]))]++;
            int skip = SW * SH * 15 / 1000, n = 0;
            for (int v = 255; v >= 0; v--) { n += hist[v]; if (n > skip) return v / 255.0; }
            return 0;
        }

        void UpdateDim(double seconds)
        {
            double peak = SamplePeak();
            double target;
            if (peak < 0) target = 1;
            else if (peak < 0.02)
            {
                // Either a real black frame or protected video that captures as black. Hold, then play safe.
                blackFor += seconds;
                target = blackFor > 3 ? 1 : dim;
            }
            else { blackFor = 0; target = Math.Max(MinDim, Math.Min(1, Math.Pow(peak, 2.2) * 1.05)); }
            lock (gate) target = Math.Max(target, holdFloor);
            double d = target - dim;
            if (Math.Abs(d) < 0.015) return;
            dim += Math.Sign(d) * Math.Min(Math.Abs(d), Math.Max(0.01, Math.Abs(d) * (d > 0 ? 0.6 : 0.22)));
        }

        static bool Same(ushort[] a, ushort[] b, int tol)
        {
            if (a == null || b == null) return false;
            for (int i = 0; i < 768; i++) if (Math.Abs(a[i] - b[i]) > tol) return false;
            return true;
        }

        /// <summary>
        /// Laptop firmware can apply a brightness write late or drop it, so only one write is ever in
        /// flight and each is read back. Until it lands, a reading can only be the new level or the one
        /// it replaced; anything else is the user's own change, and that wins. For a moment after a
        /// user change, one of our writes may still land on top of it, so the user's level is put back.
        /// </summary>
        void TrackBacklight(Mode m, bool full, bool dyn)
        {
            if (lastBacklight < 0) return;
            int now = ReadBacklight();
            if (now < 0) { settled = true; return; } // external monitor: nothing quick to read back
            BacklightNow = now;
            long t = uptime.ElapsedMilliseconds;
            bool guarding = t < guardUntil;
            if (Math.Abs(now - lastBacklight) <= 1)
            {
                settled = true; tries = 0;
                if (!guarding && t >= switchUntil) ours.Clear();
                return;
            }
            if (ours.Contains(now))
            {
                settled = false;
                if (guarding || ++tries % 3 == 0) WriteBacklight(lastBacklight);
                if (tries > 20) { settled = true; tries = 0; LastError = "The backlight is not following. Another program may be controlling it."; }
                return;
            }
            // Even a confirmed write of ours can bounce back over a press that raced with it.
            if (!userLevel) ours.Add(lastBacklight);
            userLevel = true;
            guardUntil = t + 500;
            settled = true; lastBacklight = now;
            lock (gate)
            {
                if (dirty) return; // a new request is already on its way
                if (!full || m.Backlight < 0) { original.Backlight = now; SaveRestorePoint(); return; }
                double b = dyn ? Math.Min(100, now / dim) : now;
                baseOverride = b;
                if (dyn) { dim = now / b; holdFloor = dim; }
                if (Moved != null) Moved();
            }
        }
        readonly HashSet<int> ours = new HashSet<int>(); // levels a late write of ours could still produce
        readonly System.Diagnostics.Stopwatch uptime = System.Diagnostics.Stopwatch.StartNew();
        long guardUntil, lastWrite;
        long switchUntil;  // just after a mode switch, levels from several modes back can still echo
        bool switched;
        bool userLevel; // lastBacklight came from the user, not from us
        double holdFloor; // dimming never goes below this fraction once the user has set a level

        /// <summary>Forget a level the user set by hand and let the mode control the backlight again.</summary>
        public void Release() { lock (gate) { baseOverride = -1; holdFloor = 0; dirty = true; idle.Reset(); } wake.Set(); }
        /// <summary>Backlight level chosen with the brightness keys, or -1.</summary>
        public int KeyLevel { get { lock (gate) return (int)Math.Round(baseOverride); } }
        public bool Holding { get { lock (gate) return holdFloor > 0 && mode.Dynamic; } }

        bool settled = true;
        int tries;

        void Run()
        {
            int watchdog = 0; int calm = 0;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                bool dyn;
                lock (gate) dyn = enabled && mode.Dynamic && bypass == Bypass.None && HasBacklight && blMethodsUsable;
                wake.WaitOne(dyn ? (calm >= 20 ? 200 : 100) : settled ? 1000 : 80);   // a steady picture is checked half as often
                double dt = clock.Elapsed.TotalSeconds; clock.Restart();

                Mode m; PanelProfile p; bool on, was; Bypass by;
                lock (gate)
                {
                    if (quit) break;
                    m = mode; p = profile; on = enabled; by = bypass; was = dirty; dirty = false;
                    dyn = on && m.Dynamic && by == Bypass.None && HasBacklight && blMethodsUsable;
                }
                try
                {
                    double before = dim;
                    if (!dyn) dim = 1;
                    else if (was || settled && uptime.ElapsedMilliseconds >= Math.Max(guardUntil, lastWrite + 180))
                    {
                        // Steady picture: a cheap look each time, a full one every second or as soon as something moved.
                        sinceFull += dt;
                        // Scrolling text moves a few points and can wait a little; a window opening moves many and cannot.
                        bool look = was || calm < 20 || sinceFull >= 1;
                        if (!look) { int moved = LineChange(); look = moved > SW / 4 || moved > 3 && sinceFull >= 0.6; }
                        if (look) { UpdateDim(sinceFull); sinceFull = 0; }
                    }
                    calm = was || !settled || dim != before ? 0 : calm + 1;
                    bool full = on && by == Bypass.None;

                    ushort[] ramp;
                    if (by == Bypass.Identity) ramp = ColorMath.IdentityRamp();
                    else if (by == Bypass.ProfileOnly) ramp = ColorMath.Ramp(new Mode(), p, Panel, 1);
                    else if (!on) ramp = null;
                    else if (!was && dim == before && steadyRamp != null) ramp = steadyRamp;
                    else ramp = ColorMath.Ramp(m, p, Panel, dim);
                    steadyRamp = on && by == Bypass.None ? ramp : null;

                    watchdog++;
                    bool check = watchdog >= (dyn ? 30 : 3) && settled;
                    if (check) watchdog = 0;
                    if (was || !Same(ramp, lastRamp, 60) && ramp != null || check && ramp != null && Drifted())
                        ApplyRamp(ramp);

                    if (was)
                    {
                        SetMatrix(full ? ColorMath.Matrix(m, p, Panel) : null);
                        SetText(full ? m.Text : 0);
                    }

                    if (HasBacklight)
                    {
                        if (was) { guardUntil = 0; lock (gate) if (switched) { switched = false; switchUntil = uptime.ElapsedMilliseconds + 1000; } }
                        // Asking for the level is slow, so: always right before changing it, else once a second for the brightness keys.
                        else if (Level(m, full) != lastBacklight || !settled || uptime.ElapsedMilliseconds < guardUntil || uptime.ElapsedMilliseconds - lastRead >= 900) { TrackBacklight(m, full, dyn); lastRead = uptime.ElapsedMilliseconds; }
                        int level = Level(m, full);
                        if (level != lastBacklight && (was || full && settled && uptime.ElapsedMilliseconds >= guardUntil))
                        {
                            // the level being replaced is what a late reading would show
                            ours.Add(lastBacklight); ours.Add(level); lastWrite = uptime.ElapsedMilliseconds;
                            WriteBacklight(level);
                            lastBacklight = level; BacklightNow = level;
                            settled = false; tries = 0; userLevel = false;
                        }
                    }
                    DimPercent = (int)Math.Round(dim * 100);
                }
                catch (Exception e) { LastError = e.Message; }
                lock (gate) if (!dirty && settled) idle.Set();
            }
            Restore();
            idle.Set();
        }

        int Level(Mode m, bool full)
        {
            double want = !full ? original.Backlight
                : baseOverride >= 0 ? baseOverride
                : m.Backlight >= 0 ? m.Backlight : original.Backlight;
            return Math.Max(1, (int)Math.Round(want * dim));
        }

        // Dimming needs a fast backlight. External monitors over DDC/CI are too slow for it.
        bool blMethodsUsable { get { if (!canDimKnown) { canDim = ReadBacklight() >= 0; canDimKnown = true; } return canDim; } }
        bool canDim, canDimKnown;
        public bool CanDim { get { return blMethodsUsable; } }

        ushort[] accepted; // what Windows actually stored, for the drift check
        string acceptedDev;

        void ApplyRamp(ushort[] ramp)
        {
            int worst = 100;
            foreach (var d in Displays())
            {
                ushort[] r = ramp;
                if (r == null)
                {
                    int[] o;
                    r = original.Ramps.TryGetValue(d, out o) ? Array.ConvertAll(o, x => (ushort)x) : ColorMath.IdentityRamp();
                }
                worst = Math.Min(worst, SetRamp(d, r));
                if (acceptedDev == null || acceptedDev == d) { acceptedDev = d; accepted = GetRamp(d); }
            }
            RampStrength = worst;
            RampRefused = worst == 0;
            lastRamp = ramp;
        }

        /// <summary>Sleep, a resolution change or a driver panel can reset the table.</summary>
        bool Drifted()
        {
            if (acceptedDev == null || accepted == null) return false;
            var now = GetRamp(acceptedDev);
            if (now == null) { acceptedDev = null; return true; }
            return !Same(now, accepted, 512);
        }

        /// <summary>Undoes a tuning left behind by a process that was killed.</summary>
        public static void Recover()
        {
            string f = Path.Combine(Settings.Dir, "restore.json");
            if (!File.Exists(f)) return;
            RestorePoint o = new JavaScriptSerializer().Deserialize<RestorePoint>(File.ReadAllText(f));
            if (o == null || o.Ramps == null) return;
            foreach (var r in o.Ramps) SetRamp(r.Key, Array.ConvertAll(r.Value, x => (ushort)x));
            if (o.TextContrast > 0) SystemParametersInfo(0x200D, 0, (IntPtr)o.TextContrast, 0);
            // The file stays: the next start still needs the original brightness.
        }

        void Restore()
        {
            try { ApplyRamp(null); } catch (Exception) { }
            try { SetMatrix(null); } catch (Exception) { }
            try { SetText(0); } catch (Exception) { }
            if (original.Backlight >= 0 && lastBacklight >= 0)
                for (int i = 0, good = 0; i < 15 && good < 2; i++)
                {
                    int now = ReadBacklight();
                    if (now == original.Backlight) good++;
                    else { good = 0; WriteBacklight(original.Backlight); if (now < 0) break; }
                    Thread.Sleep(90);
                }
            if (memDc != IntPtr.Zero) { DeleteDC(memDc); DeleteObject(bmp); memDc = IntPtr.Zero; }
            try { File.Delete(restoreFile); } catch (Exception) { }
        }
    }
}
