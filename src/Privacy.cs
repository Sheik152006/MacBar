using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace MacBar
{
    enum Sensor { Camera, Mic, Location }

    class Use { public Sensor Kind; public string App; public DateTime Ended; }

    /// <summary>
    /// Who is using the camera, microphone or location right now. Windows calls in when something changes; nothing is polled,
    /// and the camera, microphone and location themselves are never opened.
    /// </summary>
    static class Privacy
    {
        public static List<Use> Now = new List<Use>();
        public static readonly List<Use> Recent = new List<Use>();   // since MacBar started; kept in memory only
        public static event Action Changed;
        public static event Action<Use> Started;
        public static bool Any { get { return Cfg.ShowPrivacy && Now.Count > 0; } }
        public static bool Has(Sensor s) { return Cfg.ShowPrivacy && Now.Any(u => u.Kind == s); }

        static readonly List<string>[] raw = { new List<string>(), new List<string>(), new List<string>() };
        static DispatcherTimer linger; static bool started;

        public static void Init()
        {
            if (started || !Cfg.ShowPrivacy) return;
            started = true;
            linger = new DispatcherTimer(); linger.Interval = TimeSpan.FromSeconds(1.5); linger.Tick += delegate { linger.Stop(); Publish(true); };
            // On a pool thread: these interfaces must not belong to the UI thread.
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { Audio.WatchMic(); } catch (Exception e) { App.Log(e); }
                try { WatchCamera(); } catch (Exception e) { App.Log(e); }
                try { WatchLocation(); } catch (Exception e) { App.Log(e); }
            });
        }

        /// <summary>The full list of apps using one sensor. Called from any thread.</summary>
        public static void Report(Sensor s, IEnumerable<uint> pids) { Set(s, pids.Distinct().Select(p => NameOf(p)).Distinct().ToList()); }

        static void Set(Sensor s, List<string> apps) { App.Post(delegate { raw[(int)s] = apps; Publish(false); }); }

        static void Publish(bool final)
        {
            List<Use> next = new List<Use>();
            for (int k = 0; k < 3; k++) foreach (string a in raw[k]) { Use u = new Use(); u.Kind = (Sensor)k; u.App = a; next.Add(u); }
            List<Use> gone = Now.Where(o => !next.Any(n => n.Kind == o.Kind && n.App == o.App)).ToList(), came = next.Where(n => !Now.Any(o => n.Kind == o.Kind && n.App == o.App)).ToList();
            // A very short use still stays visible long enough to notice.
            if (gone.Count > 0 && !final) { next.AddRange(gone); linger.Stop(); linger.Start(); }
            else foreach (Use g in gone)
            {
                g.Ended = DateTime.Now; Recent.RemoveAll(r => r.Kind == g.Kind && r.App == g.App); Recent.Insert(0, g);
                if (Recent.Count > 6) Recent.RemoveAt(6);
            }
            if (came.Count == 0 && (gone.Count == 0 || !final)) return;
            Now = next;
            if (Changed != null) Changed();
            Float();
            if (Started != null) foreach (Use c in came) Started(c);
        }

        // ── Names

        static string NameOf(uint pid)
        {
            string path = N.PathOfPid(pid);
            // A web view belongs to the app that shows it.
            for (int i = 0; i < 6 && path.EndsWith("msedgewebview2.exe", StringComparison.OrdinalIgnoreCase); i++) { pid = N.ParentOf(pid); path = N.PathOfPid(pid); }
            if (path.Length == 0 || path.EndsWith("svchost.exe", StringComparison.OrdinalIgnoreCase)) return "Windows";
            string name = null;
            try { name = FileVersionInfo.GetVersionInfo(path).FileDescription; } catch (FileNotFoundException) { }
            return string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(path) : name.Trim();
        }

        // ── Camera: Media Foundation's activity monitor

        [ComImport, Guid("D0CEF145-B3F4-4340-A2E5-7A5080CA05CB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMonitor { [PreserveSig] int Start(); [PreserveSig] int Stop(); }
        [ComImport, Guid("DE5072EE-DBE3-46DC-8A87-B6F631194751"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IReportCallback { [PreserveSig] int OnActivitiesReport(IReports r); }
        [ComImport, Guid("683F7A5E-4A19-43CD-B1A9-DBF4AB3F7777"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IReports { void GetCount(out uint n); void GetActivityReport(uint i, out IReport r); }
        [ComImport, Guid("3E8C4BE1-A8C2-4528-90DE-2851BDE5FEAD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IReport { void _0(); void _1(); void GetProcessCount(out uint n); void GetProcessActivity(uint i, out IActivity a); }
        [ComImport, Guid("39DC7F4A-B141-4719-813C-A7F46162A2B8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IActivity { void GetProcessId(out uint p); void GetStreamingState([MarshalAs(UnmanagedType.Bool)] out bool on); }
        [DllImport("mfplat.dll")] static extern int MFStartup(int version, int flags);
        [DllImport("mfsensorgroup.dll")] static extern int MFCreateSensorActivityMonitor(IReportCallback cb, out IMonitor m);

        class CameraSink : IReportCallback
        {
            public int OnActivitiesReport(IReports r)
            {
                try
                {
                    List<uint> pids = new List<uint>(); uint n; r.GetCount(out n);
                    for (uint i = 0; i < n; i++)
                    {
                        IReport d; r.GetActivityReport(i, out d); uint c; d.GetProcessCount(out c);
                        for (uint j = 0; j < c; j++) { IActivity a; d.GetProcessActivity(j, out a); bool on; a.GetStreamingState(out on); uint p; a.GetProcessId(out p); if (on) pids.Add(p); }
                    }
                    Report(Sensor.Camera, pids);
                }
                catch (Exception e) { App.Log(e); }
                return 0;
            }
        }
        static readonly CameraSink cameraSink = new CameraSink(); static IMonitor monitor;

        static void WatchCamera()
        {
            Marshal.ThrowExceptionForHR(MFStartup(0x20070, 1));
            Marshal.ThrowExceptionForHR(MFCreateSensorActivityMonitor(cameraSink, out monitor));
            Marshal.ThrowExceptionForHR(monitor.Start());
        }

        // ── Location: the signal behind Windows' own location icon. It says that location is in use, not by whom.

        delegate int StateCallback(ulong name, uint stamp, IntPtr type, IntPtr ctx, IntPtr data, uint size);
        [DllImport("ntdll.dll")] static extern int RtlSubscribeWnfStateChangeNotification(out IntPtr sub, ulong name, uint stamp, StateCallback cb, IntPtr ctx, IntPtr type, uint group, uint flags);
        static StateCallback locationChanged; static IntPtr locationSub;   // the field keeps the delegate alive for native code

        static void WatchLocation()
        {
            locationChanged = delegate(ulong n, uint st, IntPtr t, IntPtr c, IntPtr data, uint size)
            {
                bool on = size >= 4 && data != IntPtr.Zero && Marshal.ReadInt32(data) != 0;
                Set(Sensor.Location, on ? new List<string> { "An app or Windows" } : new List<string>());
                return 0;
            };
            int r = RtlSubscribeWnfStateChangeNotification(out locationSub, 0x41950821A3BC0875, 0, locationChanged, IntPtr.Zero, IntPtr.Zero, 0, 0);
            if (r != 0) App.Log(new InvalidOperationException("Location signal unavailable: 0x" + r.ToString("X")));
        }

        // ── Looks

        public static Brush Tint(Sensor s) { return s == Sensor.Camera ? T.Green : s == Sensor.Mic ? T.Orange : T.Blue; }
        public static string Glyph(Sensor s) { return s == Sensor.Camera ? "\uE722" : "\uE720"; }
        public static string Noun(Sensor s) { return s == Sensor.Camera ? "Camera" : s == Sensor.Mic ? "Microphone" : "Location"; }
        public static string Summary { get { return string.Join(", ", Now.Select(u => Noun(u.Kind)).Distinct()) + " in use"; } }

        // The bar is hidden in full screen, so the dots get a tiny window of their own there.
        static DotsWindow dots;
        public static void Float()
        {
            bool want = Any && App.IsFullScreen;
            if (want && dots == null) { dots = new DotsWindow(); dots.Show(); }
            else if (!want && dots != null) { dots.Close(); dots = null; }
            else if (want) dots.Place();
        }
    }

    /// <summary>iPhone's marks: green dot for the camera, orange dot for the microphone, blue arrow for location.</summary>
    class PrivacyDots : FrameworkElement
    {
        public static readonly Geometry Arrow = Make();
        static Geometry Make() { Geometry g = Geometry.Parse("M0,5.2 L10.5,0 L5.3,10.5 L4.6,5.9 Z"); g.Freeze(); return g; }
        public PrivacyDots() { Height = 11; VerticalAlignment = VerticalAlignment.Center; Sync(); }
        public void Sync()
        {
            double w = (Privacy.Has(Sensor.Location) ? 16 : 0) + (Privacy.Has(Sensor.Mic) ? 13 : 0) + (Privacy.Has(Sensor.Camera) ? 13 : 0);
            Width = Math.Max(0, w - 5); InvalidateVisual();
        }
        protected override void OnRender(DrawingContext d)
        {
            double x = 0;
            if (Privacy.Has(Sensor.Location)) { d.DrawGeometry(T.Blue, null, Arrow); x += 16; }
            if (Privacy.Has(Sensor.Mic)) { d.DrawEllipse(T.Orange, null, new Point(x + 4, 5.5), 4, 4); x += 13; }
            if (Privacy.Has(Sensor.Camera)) d.DrawEllipse(T.Green, null, new Point(x + 4, 5.5), 4, 4);
        }
    }

    /// <summary>The marks on their own over a full-screen app. Clicks pass through.</summary>
    class DotsWindow : Bare
    {
        readonly PrivacyDots marks = new PrivacyDots();
        public DotsWindow()
        {
            AllowsTransparency = true; Title = "MacBar Privacy"; IsHitTestVisible = false; Height = 20; Top = 6;
            Border b = new Border(); b.Background = T.Black; b.CornerRadius = new CornerRadius(10); b.Child = marks; marks.HorizontalAlignment = HorizontalAlignment.Center;
            Content = b; Place();
        }
        public void Place() { marks.Sync(); Width = marks.Width + 16; Left = SystemParameters.PrimaryScreenWidth - Width - 10; }
        protected override void OnSourceInitialized(EventArgs e) { base.OnSourceInitialized(e); N.SetWindowLong(H, -20, N.GetWindowLong(H, -20) | 0x20); }
    }

    // ── Microphone: Windows' audio sessions on every recording device

    static partial class Audio
    {
        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISessions { void _0(); void _1(); void GetSessionEnumerator(out ISessionList l); void RegisterSessionNotification(ISessionCreated n); }
        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISessionList { void GetCount(out int n); void GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object s); }
        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISession
        {
            void GetState(out int s); void _1(); void _2(); void _3(); void _4(); void _5(); void _6();
            void RegisterAudioSessionNotification(ISessionEvents e); void UnregisterAudioSessionNotification(ISessionEvents e);
            void GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id); void GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetProcessId(out uint pid);
        }
        [Guid("641DD20B-4D41-49CC-ABA3-174B9477BB08"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown), ComVisible(true)]
        public interface ISessionCreated { [PreserveSig] int OnSessionCreated(IntPtr s); }
        [Guid("24918ACC-64B3-37C1-8CA9-74A66E9957A8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown), ComVisible(true)]
        public interface ISessionEvents
        {
            [PreserveSig] int OnDisplayNameChanged(IntPtr a, IntPtr b); [PreserveSig] int OnIconPathChanged(IntPtr a, IntPtr b);
            [PreserveSig] int OnSimpleVolumeChanged(float v, int m, IntPtr c); [PreserveSig] int OnChannelVolumeChanged(uint n, IntPtr v, uint c, IntPtr x);
            [PreserveSig] int OnGroupingParamChanged(IntPtr a, IntPtr b); [PreserveSig] int OnStateChanged(int s); [PreserveSig] int OnSessionDisconnected(int why);
        }
        class MicSink : ISessionCreated, ISessionEvents
        {
            public int OnSessionCreated(IntPtr s) { MicChanged(); return 0; }
            public int OnStateChanged(int s) { MicChanged(); return 0; }
            public int OnSessionDisconnected(int why) { MicChanged(); return 0; }
            public int OnDisplayNameChanged(IntPtr a, IntPtr b) { return 0; }
            public int OnIconPathChanged(IntPtr a, IntPtr b) { return 0; }
            public int OnSimpleVolumeChanged(float v, int m, IntPtr c) { return 0; }
            public int OnChannelVolumeChanged(uint n, IntPtr v, uint c, IntPtr x) { return 0; }
            public int OnGroupingParamChanged(IntPtr a, IntPtr b) { return 0; }
        }

        static readonly MicSink micSink = new MicSink();
        static readonly Dictionary<string, ISessions> mics = new Dictionary<string, ISessions>();          // device → its sessions
        static readonly Dictionary<string, ISession> micSessions = new Dictionary<string, ISession>();    // held, or the callbacks stop
        static IEnumerator micEnum; static int micQueued; static readonly object micLock = new object();

        public static void WatchMic() { lock (micLock) { micEnum = (IEnumerator)new MMDeviceEnumerator(); ScanMics(); } }

        /// <summary>Several notifications arrive together, and calling back into audio from inside one can deadlock.</summary>
        static void MicChanged()
        {
            if (micEnum == null || Interlocked.Exchange(ref micQueued, 1) == 1) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                Thread.Sleep(40); Interlocked.Exchange(ref micQueued, 0);
                lock (micLock) try { ScanMics(); } catch (Exception e) { App.Log(e); }
            });
        }

        static void ScanMics()
        {
            List<uint> users = new List<uint>(); HashSet<string> devices = new HashSet<string>(), alive = new HashSet<string>();
            ICollection c; micEnum.EnumAudioEndpoints(1, 1, out c); int n; c.GetCount(out n);
            for (int i = 0; i < n; i++)
            {
                try
                {
                    IDevice d; c.Item(i, out d); string id; d.GetId(out id); devices.Add(id);
                    ISessions m;
                    if (!mics.TryGetValue(id, out m)) { object o; Guid g = typeof(ISessions).GUID; d.Activate(ref g, 23, IntPtr.Zero, out o); m = (ISessions)o; m.RegisterSessionNotification(micSink); mics[id] = m; }
                    ISessionList l; m.GetSessionEnumerator(out l); int k; l.GetCount(out k);
                    for (int j = 0; j < k; j++)
                    {
                        object o; l.GetSession(j, out o); ISession s = (ISession)o; string sid; s.GetSessionInstanceIdentifier(out sid); int state; s.GetState(out state);
                        if (state == 2) continue;   // expired
                        alive.Add(sid);
                        if (!micSessions.ContainsKey(sid)) { s.RegisterAudioSessionNotification(micSink); micSessions[sid] = s; s.GetState(out state); }
                        uint pid; if (state == 1 && s.GetProcessId(out pid) >= 0) users.Add(pid);
                    }
                }
                catch (COMException) { }   // the device left while it was being read; its removal is announced too
            }
            foreach (string k in mics.Keys.Where(x => !devices.Contains(x)).ToList()) mics.Remove(k);
            foreach (string k in micSessions.Keys.Where(x => !alive.Contains(x)).ToList()) { try { micSessions[k].UnregisterAudioSessionNotification(micSink); } catch (COMException) { } micSessions.Remove(k); }
            Privacy.Report(Sensor.Mic, users);
        }
    }

    static partial class Panels
    {
        static FrameworkElement UseRow(Use u, string sub)
        {
            Border dot = new Border(); dot.Width = dot.Height = 28; dot.CornerRadius = new CornerRadius(14); dot.Background = Privacy.Tint(u.Kind); 
            if (u.Kind != Sensor.Location) dot.Child = U.Icon(Privacy.Glyph(u.Kind), 13, T.White);
            else { System.Windows.Shapes.Path a = new System.Windows.Shapes.Path(); a.Data = PrivacyDots.Arrow; a.Fill = T.White; a.HorizontalAlignment = HorizontalAlignment.Center; a.VerticalAlignment = VerticalAlignment.Center; a.Margin = new Thickness(0, 1, 2, 0); dot.Child = a; }
            return U.Split(dot, U.Col(U.Text(u.App, 12.5, T.Fg, true), U.Text(sub, 11.5, T.Fg2)).M(10, 0, 0, 0), null).M(4, 4, 4, 4);
        }

        static string Ago(DateTime t)
        {
            int m = (int)(DateTime.Now - t).TotalMinutes;
            return m < 1 ? "just now" : m < 60 ? m + " min ago" : t.ToString(Cfg.Clock24 ? "HH:mm" : "h:mm tt");
        }

        public static FrameworkElement PrivacyPanel()
        {
            StackPanel p = Panel(290), list = new StackPanel();
            Action fill = delegate
            {
                list.Children.Clear();
                foreach (Use u in Privacy.Now) list.Children.Add(UseRow(u, u.Kind == Sensor.Location ? "Location. Windows doesn't say which app" : Privacy.Noun(u.Kind) + " in use"));
                if (Privacy.Now.Count == 0) list.Children.Add(U.Text("Nothing is using them right now.", 12.5, T.Fg2).M(4, 2, 0, 4));
                if (Privacy.Recent.Count > 0) list.Children.Add(U.Text("Recently", 11.5, T.Fg2, true).M(4, 8, 0, 2));
                foreach (Use u in Privacy.Recent) list.Children.Add(UseRow(u, Privacy.Noun(u.Kind) + ", " + Ago(u.Ended)));
            };
            fill(); Privacy.Changed += fill; Pop.OnClose(delegate { Privacy.Changed -= fill; });
            p.Children.Add(Top("Camera, Mic & Location", null)); p.Children.Add(list); p.Children.Add(U.Line());
            p.Children.Add(Link("Camera Access…", "ms-settings:privacy-webcam"));
            p.Children.Add(Link("Microphone Access…", "ms-settings:privacy-microphone"));
            p.Children.Add(Link("Location Access…", "ms-settings:privacy-location"));
            return p;
        }

        /// <summary>First row of Control Center while something is in use, or was a moment ago.</summary>
        static void PrivacyRow(StackPanel p)
        {
            if (!Cfg.ShowPrivacy || Privacy.Now.Count + Privacy.Recent.Count == 0) return;
            Use u = Privacy.Now.Count > 0 ? Privacy.Now[0] : Privacy.Recent[0]; int more = Privacy.Now.Count - 1;
            string sub = Privacy.Now.Count == 0 ? Privacy.Noun(u.Kind) + ", " + Ago(u.Ended) : Privacy.Noun(u.Kind) + " in use" + (more > 0 ? ", " + more + " more" : "");
            Btn b = new Btn(UseRow(u, sub), 12, delegate { App.Bar.Open("privacy", false); }); b.SetNormal(T.Tile); b.Padding = new Thickness(5, 2, 5, 2); b.Margin = new Thickness(0, 0, 0, 8); b.Label = u.App + ", " + sub;
            p.Children.Add(b);
        }
    }
}
