using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using WifiKit;

namespace MacBar
{
    class Adapter
    {
        public Guid Id; public string Name = "", Desc = ""; public Conn C = new Conn { State = 4 }; public IPAddress Ip, Gw; public int Ms = -2, Metric = int.MaxValue; public bool Main;
        public bool Up { get { return C.State == 1; } }
        public string Short { get { return Desc.Contains("TP-Link") ? "TP-Link USB" : Desc.Contains("Intel") ? "Built-in Intel" : Desc; } }
        public string Band { get { return Up ? Wlan.Band(C.Freq) : ""; } }
    }

    /// <summary>WiFi Toolkit's logic without its window. It polls only while its panel is open or sharing is on.</summary>
    static class Wifi
    {
        public static List<Adapter> All = new List<Adapter>();
        public static string Status = "", Error;
        public static bool Busy, Sharing;
        public static event Action Changed;
        static readonly DispatcherTimer poll = new DispatcherTimer(DispatcherPriority.Background);
        static bool open, refreshing;
        public static bool Looked; public static int Tries;   // read at least once; counts switch requests, so a refused one is drawn back

        static Wifi()
        {
            poll.Interval = TimeSpan.FromSeconds(4); poll.Tick += delegate { Refresh(); };
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; ServicePointManager.DefaultConnectionLimit = 32;
        }

        public static void Watch(bool on)
        {
            open = on;
            if (open || Sharing) { if (!poll.IsEnabled) poll.Start(); if (on) Refresh(); } else poll.Stop();
        }

        static void Raise() { if (Changed != null) Changed(); }
        public static void Say(string s) { Status = s; Raise(); }
        public static string Text(Exception x)
        {
            WlanError e = x as WlanError;
            if (x is DllNotFoundException || e != null && e.Code == 1062) return "Wi-Fi isn't available on this PC, or its Windows service is off.";
            return e != null && e.Code == 5 ? "Windows blocked this. Turn on Location for desktop apps in Settings, Privacy & security, Location." : x.Message;
        }

        public static async void Refresh() { await RefreshNow(); }

        public static async Task RefreshNow()
        {
            if (refreshing) return; refreshing = true;
            try
            {
                List<Adapter> l = await Task.Run(() => Read());
                Adapter main = l.OrderBy(x => x.Metric).FirstOrDefault(); if (main != null) main.Main = true;
                All = l.OrderBy(x => x.Metric).ToList(); Error = null;
                Sync();
            }
            catch (Exception x) { Error = Text(x); }
            finally { refreshing = false; Looked = true; }
            Raise();
        }

        static List<Adapter> Read()
        {
            NetworkInterface[] nis = NetworkInterface.GetAllNetworkInterfaces();
            return Wlan.Interfaces().Select(k =>
            {
                Adapter v = new Adapter { Id = k.Key, Desc = k.Value, Name = k.Value };
                NetworkInterface n = nis.FirstOrDefault(x => new Guid(x.Id) == k.Key);
                if (n != null)
                {
                    v.Name = n.Name; v.Desc = n.Description;
                    IPInterfaceProperties p = n.GetIPProperties();
                    v.Ip = p.UnicastAddresses.Select(x => x.Address).FirstOrDefault(x => x.AddressFamily == AddressFamily.InterNetwork && !x.ToString().StartsWith("169.254"));
                    v.Gw = p.GatewayAddresses.Select(x => x.Address).FirstOrDefault(x => x.AddressFamily == AddressFamily.InterNetwork);
                }
                v.Metric = Extra.Metric(n);
                v.C = Wlan.Current(k.Key);
                if (v.C.State != 1) v.Ip = v.Gw = null;
                v.Ms = v.Ip != null && v.Gw != null ? Wlan.Ping(v.Ip, v.Gw, 1000) : -2;
                return v;
            }).ToList();
        }

        /// <summary>Runs one change in an elevated helper; Windows asks first.</summary>
        public static async Task<bool> Admin(string doing, string done, params string[] a)
        {
            if (Busy) { Say("Please wait for the current change to finish."); return false; }
            Busy = true; Say(doing + " Click Yes if Windows asks.");
            int c = await WifiKit.Admin.Ask(a); Busy = false;
            Say(c == 0 ? done : c == 9 ? "Nothing changed: Windows permission was not given." : c == 2 ? "Couldn't reconnect with that setting, so the old one was put back." : "Windows couldn't make that change.");
            await RefreshNow();
            return c == 0;
        }

        // ── Joining

        public static async Task Join(Adapter a, NearNet n)
        {
            if (Busy || a == null) return;
            if (n.Connected)
            {
                try { Wlan.Disconnect(a.Id); Say("Disconnected from " + n.Ssid + "."); await Task.Delay(1000); } catch (Exception x) { Say(Text(x)); }
                await RefreshNow(); return;
            }
            if (n.Profile != "") { await Connect(a, n, null); return; }
            if (!Wlan.CanAdd(n)) { N.Run("ms-settings:network-wifi"); Say("This network needs a work or school sign-in, so Windows settings has been opened."); return; }
            if (!n.Secure) { await Connect(a, n, ""); return; }
            Pop.Dismiss();
            Dlg.Ask("Join " + n.Ssid, "Password for " + n.Ssid, null, true, "Connect", async delegate(string pw) { App.Bar.Open("wifi", false); await Connect(a, n, pw); });
        }

        static async Task Connect(Adapter a, NearNet n, string password)
        {
            string prof = n.Profile; bool added = false;
            Busy = true; Say("Connecting to " + n.Ssid + "…");
            try
            {
                if (password != null) { Wlan.Add(a.Id, Wlan.BuildProfile(n, password)); prof = n.Ssid; added = true; }
                Wlan.Connect(a.Id, prof);
                bool ok = await Extra.JoinWait(a.Id, n.Ssid);
                if (!ok && added) try { Wlan.Delete(a.Id, prof); } catch (WlanError) { }
                Say(ok ? "Connected to " + n.Ssid + "." : added ? "Couldn't connect. Check the password and try again." : "Couldn't connect to " + n.Ssid + ". It may be out of range or its password may have changed.");
            }
            catch (Exception x) { Say(Text(x)); }
            finally { Busy = false; }
            await RefreshNow();
        }

        /// <summary>Connects an idle adapter to the network the other one uses, or to a saved one in range.</summary>
        public static async Task<bool> JoinMain(Adapter a)
        {
            Adapter m = All.FirstOrDefault(x => x.Id != a.Id && x.Up);
            try
            {
                List<string> l = Wlan.Profiles(a.Id); HashSet<string> near = new HashSet<string>(Wlan.Networks(a.Id).Select(n => n.Profile));
                string p = m != null && l.Contains(m.C.Profile) ? m.C.Profile : m == null ? l.FirstOrDefault(near.Contains) : null;
                if (p == null) { Say("Choose a network for " + a.Short + " on the Networks tab."); return false; }
                Say("Connecting " + a.Short + " to " + p + "…");
                Wlan.Connect(a.Id, p);
                for (int i = 0; i < 20; i++)
                {
                    await Task.Delay(1000); await RefreshNow();
                    Adapter now = All.FirstOrDefault(x => x.Id == a.Id);
                    if (now != null && now.Up && now.Ip != null) { Say(a.Short + " connected."); return true; }
                }
            }
            catch (Exception x) { Say(Text(x)); return false; }
            Say(a.Short + " couldn't connect."); return false;
        }

        public static async Task Saved(Adapter a, string name, string act)
        {
            string b = Convert.ToBase64String(Encoding.UTF8.GetBytes(name));
            if (act == "pw") { await Admin("Reading the password.", "Password closed.", "pw", a.Id.ToString(), b); return; }
            string done = act == "forget" ? name + " forgotten." : act == "top" ? name + " is now first." : name + (act == "autoon" ? " will join automatically." : " will no longer join automatically.");
            bool denied = false;
            try
            {
                if (act == "forget") Wlan.Delete(a.Id, name); else if (act == "top") Wlan.ToTop(a.Id, name); else Wlan.SetAuto(a.Id, name, act == "autoon");
                Say(done);
            }
            catch (WlanError x) { if (x.Code == 5) denied = true; else Say(Text(x)); }
            if (denied) await Admin("Changing the saved network.", done, act, a.Id.ToString(), b);
        }

        // ── Using both adapters at once (WiFi Toolkit's local sharing proxy)

        static Combine eng; static Mutex hold; static DateTime moved, healed;
        public static string ShareInfo = "Off. Everything uses the main adapter.";

        static void Engine() { if (eng != null) return; eng = new Combine(); eng.Start(); Sync(); }

        static void Sync()
        {
            if (eng == null) return;
            foreach (Adapter a in All)
            {
                Lane l = eng.Lanes.FirstOrDefault(x => x.Id == a.Id);
                if (l == null) { l = new Lane { Id = a.Id, Name = a.Short }; eng.Add(l); }
                bool up = a.Up && a.Ip != null;
                if (!up || (l.Ip != null && !l.Ip.Equals(a.Ip))) l.Drop();
                l.Ip = a.Ip; l.Up = up; l.Weight = Math.Max(10, a.C.Freq >= 4900 ? a.C.Rx / 3000.0 : a.C.Rx / 2000.0);
                if (up && a.Ms < 0) { l.BadUntil = DateTime.UtcNow.AddSeconds(8); if (++l.BadPings == 3) l.Drop(); } else l.BadPings = 0;
            }
            foreach (Lane l in eng.Lanes) if (All.All(x => x.Id != l.Id)) { l.Up = false; l.Drop(); }
            ShareInfo = !Sharing || hold == null ? "Off. Everything uses the main adapter."
                : string.Join("\n", eng.Lanes.Where(x => x.Up).Select(x => x.Name + ": " + x.Active + (x.Active == 1 ? " connection, " : " connections, ") + (x.Bytes / 1e6).ToString("0") + " MB" + (x.Ok ? "" : ", resting"))) +
                  (eng.Lanes.Count(x => x.Up) < 2 ? "\nOnly one adapter is connected, so nothing is being combined." : "");
            if (!Sharing) return;
            if (All.Any(x => !x.Up) && (DateTime.Now - moved).TotalSeconds > 12) Heal(false);
            Spread();
        }

        /// <summary>Keeps the adapters on different bands, so they don't take turns on one channel.</summary>
        static async void Spread()
        {
            if ((DateTime.Now - moved).TotalSeconds < 300) return;
            Adapter m = All.FirstOrDefault(x => x.Main), o = All.FirstOrDefault(x => !x.Main && x.Up);
            if (m == null || o == null || !m.Up || m.C.Ssid != o.C.Ssid || m.Band != o.Band) return;
            moved = DateTime.Now;
            try
            {
                string b = await Task.Run(() => { Wlan.Scan(o.Id); Thread.Sleep(4000); return Wlan.OtherBand(o.Id, o.C.Ssid, m.C.Freq); });
                if (b != null && Sharing) Wlan.Connect(o.Id, o.C.Profile, b);
            }
            catch (WlanError x) { App.Log(x); }
        }

        /// <summary>Puts a dropped or moved backup adapter back on the main adapter's network.</summary>
        static void Heal(bool force)
        {
            if (!force && (DateTime.Now - healed).TotalSeconds < 20) return;
            Adapter m = All.FirstOrDefault(x => x.Up && x.Main) ?? All.FirstOrDefault(x => x.Up);
            if (m == null) return;
            foreach (Adapter o in All.Where(x => x != m && (!x.Up || (force && x.C.Freq < 4900 && m.C.Freq >= 4900))))
                try { if (Wlan.Current(o.Id).State == 4 || force) { healed = DateTime.Now; Wlan.Connect(o.Id, m.C.Profile); } } catch (WlanError x) { App.Log(x); }
        }

        static async Task Settle(int max) { for (int i = 0; i < max; i++) { await Task.Delay(1000); await RefreshNow(); if (Both && i > 7) return; } }
        public static bool Both { get { return All.Count(x => x.Up && x.Ip != null) > 1; } }

        public static async Task Share(bool on) { try { await Turn(on); } finally { Tries++; Raise(); } }

        static async Task Turn(bool on)
        {
            if (!on) { ShareOff(false); Say("Sharing is off."); return; }
            if (Busy || Sharing) return;
            Mutex other;
            if (Mutex.TryOpenExisting("WiFiToolkitCombining", out other)) { other.Dispose(); Say("WiFi Toolkit is already sharing. Turn it off there first."); return; }
            if (Combine.OtherProxy) { Say("Windows already uses a proxy, perhaps from a VPN or work. Sharing would replace it, so it wasn't turned on."); return; }
            Busy = true;
            try
            {
                Adapter idle = All.FirstOrDefault(x => !x.Up); if (idle != null) await JoinMain(idle);
                if (!Both) { Say("Both adapters need to be connected first."); return; }
                Engine(); Sharing = true; hold = new Mutex(false, "WiFiToolkitCombining"); poll.Start();
                moved = DateTime.MinValue; Sync(); Say("Putting the adapters on separate bands…"); await Settle(16);
                if (!Sharing) return;
                Say("Checking that websites load…");
                if (!await Task.Run(() => eng.Works())) { ShareOff(false); Say("Websites didn't load through both adapters, so sharing wasn't turned on. Nothing changed."); return; }
                if (!Sharing) return;
                eng.SystemOn(); Sync(); Monitor();
                Say("Sharing is on." + (All.Where(x => x.Up).Select(x => x.Band).Distinct().Count() < 2 ? " Both adapters are on the same band, so expect little speed gain." : ""));
            }
            catch (Exception x) { ShareOff(false); Say(Text(x)); }
            finally { Busy = false; }
        }

        static bool monitoring;
        static async void Monitor()
        {
            if (monitoring) return; monitoring = true; int bad = 0;
            while (Sharing)
            {
                await Task.Delay(12000);
                if (!Sharing) break;
                bad = await Task.Run(() => eng.Works()) ? 0 : bad + 1;
                if (bad >= 2 && Sharing) { ShareOff(false); Say("Websites stopped loading through the shared connection, so sharing was turned off."); }
            }
            monitoring = false;
        }

        public static void ShareOff(bool closing)
        {
            bool was = Sharing; Sharing = false;
            if (was) Combine.SystemOff();
            if (hold != null) { hold.Dispose(); hold = null; }
            if (eng != null) { if (closing) eng.Stop(); else { foreach (Lane l in eng.Lanes) l.Drop(); Sync(); } }
            if (was) Heal(true);
            if (!open) poll.Stop();
        }

        public static string CompareText = "";
        public static async Task Compare()
        {
            if (Busy) return;
            bool temp = !Sharing; Action<string> t = delegate(string s) { CompareText = s; Raise(); };
            Adapter m = All.FirstOrDefault(x => x.Main);
            if (!Both || m == null || !m.Up) { t("Both adapters need to be connected first."); return; }
            Busy = true;
            try
            {
                Engine();
                if (temp) { Sharing = true; moved = DateTime.MinValue; t("Putting the adapters on separate bands…"); Sync(); await Settle(14); }
                double one = 0, two = 0; Lane ml = eng.Lanes.First(x => x.Id == m.Id);
                for (int i = 0; i < 2; i++)
                {
                    t("Round " + (i + 1) + " of 2: main adapter alone"); one += await Task.Run(() => Splitter.Measure(new List<Lane> { ml }, 6, v => { })) / 2;
                    t("Round " + (i + 1) + " of 2: both together"); two += await Task.Run(() => Splitter.Measure(eng.Lanes.Where(x => x.Up).ToList(), 6, v => { })) / 2;
                }
                double g = one > 0 ? (two / one - 1) * 100 : 0;
                t(one < 1 || two < 1 ? "The test servers didn't respond well enough to compare. Try again later."
                    : "Main alone " + one.ToString("0") + " Mbps, both " + two.ToString("0") + " Mbps. " + (g > 10 ? g.ToString("0") + "% faster together." : g < -10 ? (-g).ToString("0") + "% slower together, so leave sharing off." : "No real difference."));
            }
            catch (Exception x) { t(Text(x)); }
            finally { if (temp) { Sharing = false; Heal(true); if (!open) poll.Stop(); } Busy = false; Raise(); }
        }

        static Splitter dl;
        public static string DlText = ""; public static bool Downloading { get { return dl != null; } }
        public static void CancelDownload() { if (dl != null) dl.Cancel = true; }
        public static async void Download(string url)
        {
            if (dl != null) return;
            Splitter d = dl = new Splitter(); Stopwatch w = Stopwatch.StartNew();
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            DlText = "Starting…"; Raise();
            try
            {
                Engine(); Task job = Task.Run(() => d.Run(url, dir, eng.Lanes));
                while (await Task.WhenAny(job, Task.Delay(1000)) != job)
                    if (d.Total > 0) { DlText = (d.Done / 1e6).ToString("0") + " of " + (d.Total / 1e6).ToString("0") + " MB, " + (d.Done * 8 / 1e6 / w.Elapsed.TotalSeconds).ToString("0") + " Mbps"; Raise(); }
                await job;
                DlText = "Saved " + Path.GetFileName(d.File_) + " to Downloads, average " + (d.Done * 8 / 1e6 / w.Elapsed.TotalSeconds).ToString("0") + " Mbps. " + d.Note;
            }
            catch (OperationCanceledException) { DlText = "Download cancelled."; }
            catch (Exception x) { DlText = "Download failed: " + x.Message; }
            finally { dl = null; Raise(); }
        }

        // ── Speed test

        public static string TestState = ""; public static double Down, Up; public static int Delay = -1; public static bool Testing;
        static string HistFile { get { return Path.Combine(Data.Dir, "speed history.csv"); } }

        public static async Task Test(Adapter a)
        {
            if (Busy || a == null) return;
            if (a.Ip == null && !await JoinMain(a)) { TestState = a.Short + " isn't connected."; Raise(); return; }
            a = All.FirstOrDefault(x => x.Id == a.Id) ?? a;
            Busy = Testing = true; Down = Up = 0; Delay = -1; TestState = "Starting…"; Raise();
            IPAddress ip = a.Ip; string name = a.Short;
            try
            {
                Speed r = await Task.Run(() => Speed.Run(ip, (k, v) => App.Post(delegate
                {
                    if (!Testing) return;
                    TestState = k == "down" ? "Testing download…" : k == "up" ? "Testing upload…" : "Testing delay…";
                    if (k == "down") Down = v; else if (k == "up") Up = v;
                    Raise();
                })));
                Testing = false; Delay = r.Ping; Down = r.Down; Up = r.Up;
                if (r.Error != null) TestState = name + " test failed: " + r.Error;
                else
                {
                    TestState = name + (r.Up < 0 ? " finished. The upload server is busy, so only download was measured." : " finished. Speeds are in Mbps.");
                    CultureInfo ci = CultureInfo.InvariantCulture;
                    if (!File.Exists(HistFile)) File.WriteAllText(HistFile, "When,Adapter,Download Mbps,Upload Mbps,Delay ms\r\n");
                    File.AppendAllText(HistFile, string.Join(",", DateTime.Now.ToString("d MMM HH:mm", ci), name.Replace(",", " "), r.Down.ToString("0", ci), r.Up < 0 ? "–" : r.Up.ToString("0", ci), r.Ping < 0 ? "–" : r.Ping.ToString(ci)) + "\r\n");
                }
            }
            catch (Exception x) { TestState = Text(x); }
            finally { Busy = Testing = false; Raise(); }
        }

        public static List<string[]> History()
        {
            // The first time, carry over the results WiFi Toolkit already collected.
            string old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"WiFi Toolkit\data\speed history.csv");
            try
            {
                if (!File.Exists(HistFile) && File.Exists(old)) File.Copy(old, HistFile);
                if (!File.Exists(HistFile)) return new List<string[]>();
                return File.ReadAllLines(HistFile).Skip(1).Reverse().Select(l => l.Split(',')).Where(x => x.Length == 5).Take(6).ToList();
            }
            catch (Exception e) { App.Log(e); return new List<string[]>(); }
        }

        // ── Health check: (0 good, 1 improve, 2 problem), title, advice

        public static List<Tuple<int, string, string>> Checks = new List<Tuple<int, string, string>>(); public static bool Checking;
        public static async Task Check()
        {
            if (Checking) return;
            Checking = true; Raise(); await RefreshNow();
            var L = new List<Tuple<int, string, string>>(); Action<int, string, string> add = (s, t, ad) => L.Add(Tuple.Create(s, t, ad));
            try
            {
                foreach (Adapter a in All)
                {
                    if (!a.Up || a.Ip == null) { add(a.Main ? 2 : 1, a.Short + " isn't connected", a.Main ? "Join a network on the Networks tab." : "You have no backup if the main adapter drops."); continue; }
                    int q = a.C.Quality; IPAddress ip = a.Ip, gw = a.Gw;
                    add(q >= 60 ? 0 : q >= 35 ? 1 : 2, a.Short + " signal is " + q + "%", q >= 60 ? "Strong enough." : "Move it closer to the router or away from metal and walls.");
                    add(a.C.Freq >= 4900 ? 0 : 1, a.Short + " is on " + a.Band, a.C.Freq >= 4900 ? "The faster band." : "Choose 5 GHz under Options if you're near the router.");
                    if (gw != null)
                    {
                        List<int> r = await Task.Run(() => { var x = new List<int>(); for (int i = 0; i < 15; i++) { x.Add(Wlan.Ping(ip, gw, 800)); Thread.Sleep(60); } return x; });
                        List<int> ok = r.Where(x => x >= 0).ToList(); int lost = r.Count - ok.Count; double av = ok.Count > 0 ? ok.Average() : 0;
                        add(ok.Count == 0 || lost > 3 ? 2 : lost > 0 || av > 25 ? 1 : 0, a.Short + " to router: " + (ok.Count == 0 ? "no reply" : av.ToString("0") + " ms, " + lost + " of 15 lost"),
                            ok.Count == 0 ? "Restart the router if this continues." : lost > 0 || av > 25 ? "Interference or a weak signal. Try the other band." : "Steady.");
                    }
                    int net = await Task.Run(() => Wlan.Ping(ip, IPAddress.Parse("1.1.1.1"), 1500));
                    add(net < 0 ? 2 : 0, a.Short + " to internet: " + (net < 0 ? "no reply" : net + " ms"), net < 0 ? "If the router replies but this doesn't, the fault is likely with your internet provider." : "Reachable.");
                }
                string[] pr = { "103.102.166.224", "151.101.0.223", "9.9.9.9", "208.67.222.222", "8.8.8.8", "1.1.1.1" };
                List<Adapter> live = All.Where(x => x.Up && x.Ip != null).ToList(); var reach = new Dictionary<string, HashSet<string>>();
                if (live.Count > 1)
                {
                    foreach (Adapter a in live) { IPAddress ip = a.Ip; reach[a.Short] = await Task.Run(() => new HashSet<string>(pr.AsParallel().WithDegreeOfParallelism(6).Where(d => Enumerable.Range(0, 3).Any(z => Wlan.Ping(ip, IPAddress.Parse(d), 900) >= 0)).ToList())); }
                    foreach (Adapter a in live)
                    {
                        int lost = live.Where(o => o != a).SelectMany(o => reach[o.Short]).Distinct().Count(d => !reach[a.Short].Contains(d));
                        add(lost > 0 ? 2 : 0, lost > 0 ? a.Short + " can't reach some sites that the other can" : a.Short + " reaches all test sites", lost > 0 ? "Restart it on the Adapters tab. If it keeps coming back, restart your router." : "No sites are being blocked.");
                    }
                }
                Stopwatch sw = Stopwatch.StartNew();
                bool dn = await Task.Run(() => { try { return Dns.GetHostAddresses("www.microsoft.com").Length > 0; } catch (SocketException) { return false; } });
                add(dn ? 0 : 2, dn ? "Website lookups work (" + sw.ElapsedMilliseconds + " ms)" : "Website lookups are failing", dn ? "DNS is answering." : "Try a different DNS under Options, or Repair connection.");
            }
            catch (Exception x) { add(2, "The check stopped early", Text(x)); }
            Checks = L; Checking = false; Raise();
        }

        // ── Options, read through PowerShell only when their tab is opened

        public static List<Dictionary<string, object>> Prefs; public static bool Awake, Keep, SyncOn; static bool reading;
        public static async void ReadPrefs()
        {
            if (reading) return; reading = true;
            try { bool a = false, k = false, s = false; var l = await Task.Run(() => Extra.ReadPrefs(out a, out k, out s)); Prefs = l; Awake = a; Keep = k; SyncOn = s; }
            catch (Exception x) { Say("Couldn't read the settings: " + x.Message); }
            finally { reading = false; }
            Raise();
        }
        public static async void Option(string doing, string done, params string[] a) { await Admin(doing, done, a); ReadPrefs(); }
    }

    static partial class Panels
    {
        static int wifiTab; static Guid pickedAdapter; static bool savedList;

        public static FrameworkElement WifiPanel()
        {
            StackPanel p = Panel(W + 24), body = new StackPanel();
            ContentControl sw = new ContentControl(); sw.Focusable = false; bool? shown = null;
            Action radio = delegate { bool on = Radios.WifiOn; if (Radios.Settled && shown != on) { shown = on; sw.Content = new Switch("Wi-Fi", on, delegate(bool v) { shown = v; Radios.SetWifi(v); }); } };
            Radios.Ensure(); radio();
            p.Children.Add(Top("Wi-Fi", sw));
            TextBlock say = Wrap("", T.Fg2); Action fill = null;
            p.Children.Add(Tabs(new[] { "Networks", "Adapters", "Speed", "Options" }, () => wifiTab, delegate(int i) { wifiTab = i; if (i == 3 && Wifi.Prefs == null) Wifi.ReadPrefs(); fill(); }));
            p.Children.Add(U.Scroll(body, Room(420))); p.Children.Add(say);

            // Networks are listed separately from the 4-second refresh, so rows don't jump under the pointer.
            StackPanel nets = new StackPanel(); List<NearNet> near = null; string info = "Scanning…"; bool closed = false; string was = null;
            Func<Adapter> sel = () => Wifi.All.FirstOrDefault(x => x.Id == pickedAdapter) ?? Wifi.All.FirstOrDefault();
            Action list = null, scan = null;
            list = delegate { nets.Children.Clear(); NetRows(nets, sel(), near, info, scan, list); };
            scan = async delegate
            {
                Adapter a = sel(); if (a == null || closed) return;
                try
                {
                    near = await Task.Run(() => Wlan.Networks(a.Id)); info = "Scanning…"; if (!closed) list();
                    await Task.Run(() => { Wlan.Scan(a.Id); Thread.Sleep(4000); });
                    near = await Task.Run(() => Wlan.Networks(a.Id)); info = near.Count == 1 ? "1 network" : near.Count + " networks";
                }
                catch (Exception x) { info = Wifi.Text(x); }
                if (!closed) list();
            };
            int drawn = -1;
            fill = delegate
            {
                radio(); say.Text = Wifi.Error ?? Wifi.Status; say.Visibility = say.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                if (wifiTab == 0)
                {
                    if (drawn != 0) { was = null; body.Children.Clear(); body.Children.Add(nets); }
                    string now = string.Join("|", Wifi.All.Select(x => x.Id + x.C.Ssid + x.C.State)) + savedList + Wifi.Looked;
                    if (now != was) { bool first = was == null || near == null; was = now; if (first) scan(); else { Adapter a = sel(); if (a != null) RefreshNets(a, delegate(List<NearNet> n) { near = n; if (!closed) list(); }); } }
                    if (drawn != 0) list();
                }
                else
                {
                    // Redraw only when something shown has changed: the refresh runs every 4 seconds.
                    string key = wifiTab == 1 ? string.Join("|", Wifi.All.Select(x => x.Id + x.C.Ssid + x.C.State + x.C.Quality + x.C.Rx + x.Ip + x.Ms + x.Main)) + Wifi.Looked + Wifi.ShareInfo + Wifi.CompareText + Wifi.DlText + Wifi.Sharing + Wifi.Tries
                        : wifiTab == 2 ? Wifi.All.Count + Wifi.TestState + Wifi.Testing + Wifi.Down + Wifi.Up : Wifi.Checking + "" + Wifi.Checks.GetHashCode() + (Wifi.Prefs == null ? 0 : Wifi.Prefs.GetHashCode());
                    if (drawn == wifiTab && key == was) return;
                    was = key; body.Children.Clear(); if (wifiTab == 1) AdapterCards(body); else if (wifiTab == 2) SpeedTab(body); else OptionsTab(body); }
                drawn = wifiTab;
            };
            fill();
            Wifi.Changed += fill; Radios.Changed += fill; Wifi.Watch(true);
            if (wifiTab == 3) Wifi.ReadPrefs();
            Pop.OnClose(delegate { closed = true; Wifi.Changed -= fill; Radios.Changed -= fill; Wifi.Watch(false); });
            return p;
        }

        static async void RefreshNets(Adapter a, Action<List<NearNet>> done)
        {
            try { done(await Task.Run(() => Wlan.Networks(a.Id))); } catch (WlanError x) { App.Log(x); }
        }

        static void NetRows(StackPanel to, Adapter a, List<NearNet> near, string info, Action scan, Action redraw)
        {
            if (Wifi.All.Count > 1)
                to.Children.Add(Choice(Wifi.All.Select(x => x.Short).ToArray(), Math.Max(0, Wifi.All.IndexOf(a)), 2, delegate(int i) { pickedAdapter = Wifi.All[i].Id; scan(); }));
            Btn re = new Btn("\uE72C", 12, 26, T.Fg, scan); re.Label = "Scan again";
            Btn sv = new Btn(U.Text(savedList ? "Show nearby" : "Show saved", 12, T.Fg), 6, delegate { savedList = !savedList; redraw(); }); sv.Padding = new Thickness(8, 4, 8, 4); sv.Label = "Switch between nearby and saved networks";
            to.Children.Add(U.Split(U.Text(savedList ? "Saved networks" : info, 12, T.Fg2).M(4, 0, 0, 0), null, U.Row(sv, re)).M(0, 2, 4, 2));
            if (a == null) { to.Children.Add(Wrap(Wifi.Looked ? "No Wi-Fi adapter found. Check that Wi-Fi is on." : "Looking for adapters…", T.Fg2)); return; }
            if (savedList) { SavedRows(to, a, redraw); return; }
            if (near == null) return;
            foreach (NearNet n in near)
            {
                NearNet net = n;
                string sec = !n.Secure ? "Open, no password" : n.Auth == 9 ? "WPA3" : n.Auth == 7 ? "WPA2" : n.Auth == 4 ? "WPA" : "Work or school sign-in";
                string bands = string.Join(" and ", n.Freq.Select(Wlan.Band).Distinct().OrderBy(x => x));
                string sub = (n.Connected ? "Connected  ·  " : n.Profile != "" ? "Saved  ·  " : "") + sec + (bands.Length > 0 ? "  ·  " + bands : "");
                string g = n.Quality >= 75 ? "\uE701" : n.Quality >= 50 ? "\uE874" : n.Quality >= 25 ? "\uE873" : "\uE872";
                Border dot = Dot(g, n.Connected);
                TextBlock right = U.Text(n.Quality + "%", 12, T.Fg2);
                Btn b = new Btn(U.Split(dot, U.Col(U.Text(n.Ssid, 13, T.Fg, n.Connected), U.Text(sub, 11, T.Fg2)).M(10, 0, 6, 0), right), 8, async delegate { await Wifi.Join(a, net); });
                b.Padding = new Thickness(5, 5, 8, 5); b.Margin = new Thickness(0, 0, 4, 0); b.Label = (n.Connected ? "Disconnect from " : "Connect to ") + n.Ssid;
                b.MouseEnter += delegate { right.Text = net.Connected ? "Disconnect" : "Connect"; }; b.MouseLeave += delegate { right.Text = net.Quality + "%"; };
                to.Children.Add(b);
            }
        }

        static async void SavedRows(StackPanel to, Adapter a, Action redraw)
        {
            StackPanel s = new StackPanel(); to.Children.Add(s);
            List<Tuple<string, bool>> l;
            try { l = await Task.Run(() => Wlan.Profiles(a.Id).Select(n => { bool au = false; try { au = Wlan.IsAuto(a.Id, n); } catch (WlanError) { } return Tuple.Create(n, au); }).ToList()); }
            catch (Exception x) { s.Children.Add(Wrap(Wifi.Text(x), T.Orange)); return; }
            if (l.Count == 0) s.Children.Add(Wrap("No saved networks on this adapter.", T.Fg2));
            foreach (Tuple<string, bool> t in l)
            {
                string n = t.Item1;
                Btn top = Mini("\uE74A", "Join " + n + " first", async delegate { await Wifi.Saved(a, n, "top"); redraw(); });
                Btn key = Mini("\uE8D7", "Show password of " + n, async delegate { await Wifi.Saved(a, n, "pw"); });
                Btn del = null; bool armed = false;
                del = Mini("\uE74D", "Forget " + n, async delegate
                {
                    if (!armed) { armed = true; del.SetNormal(T.Red); ((TextBlock)del.Child).Foreground = T.White; Wifi.Say("Click the bin again to forget " + n + ". You'll need its password to join again."); return; }
                    await Wifi.Saved(a, n, "forget"); redraw();
                });
                Switch au = new Switch("Join " + n + " automatically", t.Item2, async delegate(bool v) { await Wifi.Saved(a, n, v ? "autoon" : "autooff"); redraw(); });
                s.Children.Add(U.Split(null, U.Text(n, 13, T.Fg).M(4, 0, 6, 0), U.Row(top, key, del, au.M(6, 0, 0, 0))).M(0, 3, 6, 3));
            }
        }

        static void AdapterCards(StackPanel to)
        {
            foreach (Adapter x in Wifi.All)
            {
                Adapter a = x; string id = a.Id.ToString();
                string line = a.Up ? a.C.Ssid + (a.Ip != null ? "  ·  " + a.Ip : "") : "Not connected";
                UniformGrid g = new UniformGrid(); g.Columns = 4; g.Margin = new Thickness(0, 8, 0, 8);
                g.Children.Add(Stat("Signal", a.Up ? a.C.Quality + "%" : "–")); g.Children.Add(Stat("Band", a.Up ? a.Band : "–"));
                g.Children.Add(Stat("Link", a.Up ? a.C.Rx / 1000 + " Mbps" : "–")); g.Children.Add(Stat("Delay", !a.Up || a.Ms == -2 ? "–" : a.Ms < 0 ? "No reply" : a.Ms + " ms"));
                UniformGrid c = new UniformGrid(); c.Columns = 3; c.Margin = new Thickness(-3, 0, -3, 0);
                Btn main = Chip(a.Main ? "Main" : "Make main", async delegate { await Wifi.Admin("Changing the main adapter.", a.Short + " is now the main adapter.", "main", id); });
                if (a.Main) { main.Opacity = 0.5; main.IsHitTestVisible = false; }
                c.Children.Add(main.M(3, 0, 3, 0));
                c.Children.Add(Chip("Restart", async delegate { await Wifi.Admin("Restarting " + a.Short + ".", a.Short + " restarted.", "restart", id); }).M(3, 0, 3, 0));
                c.Children.Add(Chip(a.Up ? "Disconnect" : "Connect", async delegate
                {
                    if (!a.Up) { await Wifi.JoinMain(a); return; }
                    try { Wlan.Disconnect(a.Id); Wifi.Say(a.Short + " disconnected."); } catch (WlanError e) { Wifi.Say(Wifi.Text(e)); }
                    await Task.Delay(800); Wifi.Refresh();
                }).M(3, 0, 3, 0));
                to.Children.Add(U.Card(U.Col(U.Split(U.Text(a.Short, 13, T.Fg, true), null, U.Text(a.Main ? "Main" : "Backup", 12, T.Fg2)), U.Text(line, 12, T.Fg2), g, c), 11).M(0, 0, 4, 8));
            }
            if (Wifi.All.Count == 0) { to.Children.Add(Wrap(Wifi.Looked ? "No Wi-Fi adapter found." : "Looking for adapters…", T.Fg2)); return; }

            StackPanel s = new StackPanel();
            s.Children.Add(U.Split(null, U.Text("Use both adapters at once", 13, T.Fg, true), new Switch("Use both adapters at once", Wifi.Sharing, async delegate(bool v) { await Wifi.Share(v); })));
            s.Children.Add(Wrap(Wifi.All.Count < 2 && !Wifi.Sharing ? "Needs a second Wi-Fi adapter. Only one is plugged in now." : Wifi.ShareInfo, T.Fg2));
            if (Wifi.CompareText.Length > 0) s.Children.Add(Wrap(Wifi.CompareText, T.Fg2));
            s.Children.Add(Pair(Chip("Compare speeds", async delegate { await Wifi.Compare(); }),
                Wifi.Downloading ? Chip("Cancel download", Wifi.CancelDownload) : Chip("Download a link…", delegate
                {
                    Pop.Dismiss();
                    Dlg.Ask("Download through every adapter", "Paste the full link to a file. It is saved to Downloads.", "", false, "Download", delegate(string u) { Wifi.Download(u); App.Bar.Open("wifi", false); });
                })));
            if (Wifi.DlText.Length > 0) s.Children.Add(Wrap(Wifi.DlText, T.Fg2));
            to.Children.Add(U.Card(s, 11).M(0, 0, 4, 0));
        }

        static void SpeedTab(StackPanel to)
        {
            UniformGrid g = new UniformGrid(); g.Columns = 3; g.Margin = new Thickness(0, 6, 0, 10);
            string[] n = { "Download", "Upload", "Delay" };
            string[] v = { Wifi.Down > 0 ? Wifi.Down.ToString("0") : "–", Wifi.Up > 0 ? Wifi.Up.ToString("0") : "–", Wifi.Delay >= 0 ? Wifi.Delay + " ms" : "–" };
            for (int i = 0; i < 3; i++) { TextBlock a = U.Text(v[i], 26, T.Fg), b = U.Text(n[i], 11.5, T.Fg2); a.HorizontalAlignment = b.HorizontalAlignment = HorizontalAlignment.Center; g.Children.Add(U.Col(a, b)); }
            StackPanel c = U.Col(g); if (Wifi.TestState.Length > 0) c.Children.Add(Wrap(Wifi.TestState, T.Fg2));
            UniformGrid run = new UniformGrid(); run.Columns = Math.Max(1, Math.Min(2, Wifi.All.Count)); run.Margin = new Thickness(-3, 4, -3, 0);
            foreach (Adapter x in Wifi.All)
            {
                Adapter a = x; Btn b = Chip(Wifi.Testing ? "Testing…" : Wifi.All.Count > 1 ? "Test " + a.Short : "Test speed", async delegate { await Wifi.Test(a); });
                if (Wifi.Testing) { b.Opacity = 0.5; b.IsHitTestVisible = false; }
                run.Children.Add(b.M(3, 0, 3, 0));
            }
            c.Children.Add(run); to.Children.Add(U.Card(c, 11).M(0, 0, 4, 4));
            List<string[]> h = Wifi.History();
            if (h.Count > 0) to.Children.Add(Sub("Earlier results"));
            foreach (string[] r in h)
                to.Children.Add(U.Split(U.Text(r[0], 12, T.Fg2).M(4, 0, 10, 0), U.Text(r[1], 12, T.Fg), U.Text(r[2] + " down  ·  " + r[3] + " up  ·  " + r[4] + " ms", 12, T.Fg2)).M(0, 3, 8, 3));
            to.Children.Add(Wrap("Each test uses up to about 100 MB or more of data on a fast connection.", T.Fg3));
        }

        static void OptionsTab(StackPanel to)
        {
            StackPanel c = new StackPanel();
            foreach (Tuple<int, string, string> k in Wifi.Checks) c.Children.Add(Finding(k.Item1, k.Item2, k.Item3));
            c.Children.Add(Pair(Chip(Wifi.Checking ? "Checking…" : "Check connection", async delegate { await Wifi.Check(); }),
                Confirm("Repair connection", delegate { Wifi.Option("Repairing. You'll be offline for a few seconds.", "Repair finished.", "fix"); })));
            c.Children.Add(Pair(Chip("Router page", delegate
            {
                Adapter a = Wifi.All.FirstOrDefault(x => x.Gw != null); if (a == null) { Wifi.Say("No router found."); return; }
                Pop.Dismiss(); N.Run("http://" + a.Gw);
            }), Chip("Windows settings", delegate { Pop.Dismiss(); N.Run("ms-settings:network-status"); })));
            to.Children.Add(U.Card(c, 11).M(0, 0, 4, 8));
            if (Wifi.Prefs == null) { to.Children.Add(Wrap("Reading your adapter settings…", T.Fg2)); return; }
            foreach (Dictionary<string, object> a in Wifi.Prefs)
            {
                string id = new Guid((string)a["id"]).ToString(), desc = (string)a["desc"], dns = (string)a["dns"], band = (string)a["band"], nm = new Adapter { Desc = desc }.Short; bool on = (bool)a["on"];
                StackPanel s = U.Col(U.Split(null, U.Text(nm, 13, T.Fg, true), Confirmed(nm, on, id)));
                if (band != "")
                {
                    string[] bk = { "auto", "5", "2" };
                    s.Children.Add(U.Text("Band", 12, T.Fg2).M(0, 8, 0, 4));
                    s.Children.Add(Choice(new[] { "Automatic", "5 GHz", "2.4 GHz" }, Array.IndexOf(bk, band), 3, delegate(int i) { Wifi.Option("Changing the band.", "Band changed.", "band", id, bk[i]); }));
                }
                string[] dk = { "auto", "cloudflare", "google", "quad9" };
                int cur = dns == "" ? 0 : dns.StartsWith("1.1.1.1") ? 1 : dns.StartsWith("8.8.8.8") ? 2 : dns.StartsWith("9.9.9.9") ? 3 : -1;
                s.Children.Add(U.Text("DNS (address lookup)", 12, T.Fg2).M(0, 8, 0, 4));
                s.Children.Add(Choice(new[] { "Automatic", "Cloudflare", "Google", "Quad9" }, cur, 4, delegate(int i) { Wifi.Option("Changing DNS.", "DNS changed.", "dns", id, dk[i]); }));
                to.Children.Add(U.Card(s, 11).M(0, 0, 4, 8));
            }
            string z = Guid.Empty.ToString();
            to.Children.Add(U.Card(U.Col(
                Opt("Keep USB adapters awake", "Stops power saving from dropping them when plugged in", Wifi.Awake, delegate(bool v) { Wifi.Option("Changing USB power saving.", "USB power setting changed.", "usb", z, v ? "awake" : "sleep"); }),
                Opt("Keep backup connected", "Otherwise Windows drops the second connection", Wifi.Keep, delegate(bool v) { Wifi.Option("Changing backup behaviour.", "Backup setting changed.", "backup", z, v ? "on" : "off"); }),
                Opt("Sync networks with your account", "Turn off if the connection pauses every few seconds", Wifi.SyncOn, delegate(bool v) { Wifi.Option("Changing Wi-Fi sync.", "Wi-Fi sync changed.", "sync", z, v ? "on" : "off"); })), 11).M(0, 0, 4, 0));
        }

        static FrameworkElement Confirmed(string nm, bool on, string id)
        {
            if (!on) { Btn t = Chip("Turn on", delegate { Wifi.Option("Turning on.", nm + " is on.", "power", id, "on"); }); t.Height = 26; t.Padding = new Thickness(10, 0, 10, 0); return t; }
            Btn b = Confirm("Turn off", delegate { Wifi.Option("Turning off.", nm + " is off.", "power", id, "off"); }); b.Height = 26; b.Padding = new Thickness(10, 0, 10, 0);
            return b;
        }
    }
}
