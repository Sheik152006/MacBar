using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace MacBar
{
    /// <summary>A paired pair of headphones or speaker. One device can have several endpoints: music, calls, microphone.</summary>
    class BtDevice { public Guid Id; public string Name = "", Output; public bool Connected, Playing; }

    static partial class Audio
    {
        [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ITopology { void GetConnectorCount(out int n); void GetConnector(int i, out IConnector c); }
        [ComImport, Guid("9c2c4058-23f5-41de-877a-df3af236a09e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IConnector
        {
            void _0(); void _1(); void _2(); void _3(); void _4(); void _5(); void _6();
            [PreserveSig] int GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }
        [ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IKsControl { [PreserveSig] int KsProperty(ref KSPROPERTY p, int size, IntPtr data, int room, out int got); }
        [StructLayout(LayoutKind.Sequential)] struct KSPROPERTY { public Guid Set; public int Id, Flags; }

        static PKEY Key(string g, int pid) { PKEY k = new PKEY(); k.Id = new Guid(g); k.Pid = pid; return k; }
        static readonly PKEY FullName = Key("a45c254e-df1c-4efd-8020-67d146a850e0", 14), Bus = Key("a45c254e-df1c-4efd-8020-67d146a850e0", 24),
            ShortName = Key("026e516e-b814-414b-83cd-856d6fef4822", 2), Container = Key("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c", 2);

        static object Read(IStore s, PKEY k)
        {
            PROPVAR v; s.GetValue(ref k, out v);
            try { return v.Vt == 31 ? Marshal.PtrToStringUni(v.P) : v.Vt == 72 ? Marshal.PtrToStructure(v.P, typeof(Guid)) : null; }
            finally { PropVariantClear(ref v); }
        }

        static readonly object doingLock = new object();
        static readonly Dictionary<Guid, string> doing = new Dictionary<Guid, string>();   // device → what is happening, shown in its row
        public static string Doing(Guid id) { lock (doingLock) { string s; return doing.TryGetValue(id, out s) ? s : null; } }
        static void Doing(Guid id, string s) { lock (doingLock) if (s == null) doing.Remove(id); else doing[id] = s; Outs(); }

        /// <summary>Every paired Bluetooth audio device, connected or not.</summary>
        public static List<BtDevice> BtDevices()
        {
            List<BtDevice> r = new List<BtDevice>();
            try
            {
                string def = DefaultId(en);
                foreach (Tuple<IDevice, Guid, int, string, string> e in BtEndpoints(en))
                {
                    BtDevice d = r.FirstOrDefault(x => x.Id == e.Item2);
                    if (d == null) { d = new BtDevice(); d.Id = e.Item2; d.Name = e.Item4; r.Add(d); }
                    if (e.Item3 == 1) d.Connected = true;
                    if (e.Item5.StartsWith("{0.0.0.") && (d.Output == null || e.Item3 == 1)) { d.Output = e.Item5; d.Playing = e.Item5 == def; }
                }
            }
            catch (Exception x) { App.Log(x); }
            return r.OrderByDescending(d => d.Connected).ThenBy(d => d.Name).ToList();
        }

        static string DefaultId(IEnumerator e) { IDevice d; string id = ""; if (e.GetDefaultAudioEndpoint(0, 1, out d) == 0 && d != null) d.GetId(out id); return id; }

        /// <summary>endpoint, device, state (1 connected, 8 not), name, id</summary>
        static List<Tuple<IDevice, Guid, int, string, string>> BtEndpoints(IEnumerator from)
        {
            List<Tuple<IDevice, Guid, int, string, string>> r = new List<Tuple<IDevice, Guid, int, string, string>>();
            ICollection c; from.EnumAudioEndpoints(2, 1 | 8, out c); int n; c.GetCount(out n);
            for (int i = 0; i < n; i++)
                try
                {
                    IDevice d; c.Item(i, out d); IStore s; d.OpenPropertyStore(0, out s);
                    if (!((Read(s, Bus) as string) ?? "").StartsWith("BTH")) continue;
                    object g = Read(s, Container); if (!(g is Guid)) continue;
                    int st; d.GetState(out st); string id; d.GetId(out id);
                    r.Add(Tuple.Create(d, (Guid)g, st, (Read(s, ShortName) ?? Read(s, FullName) ?? "Bluetooth audio") as string, id));
                }
                catch (COMException) { }   // removed while it was being read
            return r;
        }

        /// <summary>Connects or disconnects one device and, once connected, sends the sound to it.</summary>
        public static async void BtConnect(BtDevice d, bool on)
        {
            Guid id = d.Id; string old = Doing(id); if (old != null && old.EndsWith("…")) return;   // already on it
            Doing(id, on ? "Connecting…" : "Disconnecting…");
            string end = null;
            try
            {
                if (on && !Radios.BluetoothOn) { if (!await Radios.SetBluetooth(true)) { Fail(id, "Bluetooth is off"); return; } await Task.Delay(1500); }
                end = await Task.Run(() => Reach(id, on));
            }
            catch (Exception e) { App.Log(e); }
            if (end == null) Fail(id, on ? "Couldn't connect. Is it on and nearby?" : "Couldn't disconnect");
            else { if (on && end.Length > 0) SetOutput(end); Doing(id, null); }
        }
        static async void Fail(Guid id, string why) { Doing(id, why); await Task.Delay(6000); if (Doing(id) == why) Doing(id, null); }

        /// <summary>The id of the output once the change has happened, "" when there is none, null when it did not happen.</summary>
        static string Reach(Guid id, bool on)
        {
            // Its own objects: this runs on a pool thread for up to 15 seconds.
            IEnumerator e = (IEnumerator)new MMDeviceEnumerator();
            for (int t = 0; t < 30; t++)
            {
                List<Tuple<IDevice, Guid, int, string, string>> all = BtEndpoints(e).Where(x => x.Item2 == id).ToList();
                bool up = all.Any(x => x.Item3 == 1); string o = all.Where(x => x.Item3 == 1 && x.Item5.StartsWith("{0.0.0.")).Select(x => x.Item5).FirstOrDefault();
                if (!on && !up) return ""; if (on && o != null) return o;
                if (t % 10 == 0) foreach (var x in all) Ask(e, x.Item1, on);   // asked again: a device that just woke up can miss the first call
                Thread.Sleep(500);
            }
            return null;
        }

        /// <summary>The request Windows' own Sound page sends to the Bluetooth audio driver.</summary>
        static void Ask(IEnumerator e, IDevice d, bool on)
        {
            try
            {
                object o; Guid g = typeof(ITopology).GUID; d.Activate(ref g, 23, IntPtr.Zero, out o);
                IConnector c; ((ITopology)o).GetConnector(0, out c); string to; if (c.GetDeviceIdConnectedTo(out to) != 0) return;
                IDevice driver; e.GetDevice(to, out driver); g = typeof(IKsControl).GUID; driver.Activate(ref g, 23, IntPtr.Zero, out o);
                KSPROPERTY p = new KSPROPERTY(); p.Set = new Guid("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D"); p.Id = on ? 0 : 1; p.Flags = 1;   // one-shot reconnect, disconnect
                int got; ((IKsControl)o).KsProperty(ref p, 24, IntPtr.Zero, 0, out got);
            }
            catch (COMException) { }   // left meanwhile; the caller sees the state
        }
    }

    static partial class Panels
    {
        const string Head_ = "\uE7F6", Speaker = "\uE7F5";

        /// <summary>One device or output: a round mark, its name, what it is doing, and what a click does.</summary>
        static Btn OutRow(string glyph, string name, string sub, bool on, string act, Action click, UIElement end)
        {
            TextBlock s = U.Text(sub ?? "", 11, T.Fg2); if (sub == null) s.Visibility = Visibility.Collapsed;
            Border dot = Dot(glyph, on);
            Btn b = new Btn(U.Split(dot, U.Col(U.Text(name, 13, T.Fg, on), s).M(9, 0, 4, 0), end), 8, click);
            ((FrameworkElement)((StackPanel)((Grid)b.Child).Children[1])).VerticalAlignment = VerticalAlignment.Center;
            b.MinHeight = 38; b.Padding = new Thickness(4, 3, 4, 3); b.Label = act + name;
            return b;
        }

        static string BtState(BtDevice d) { return Audio.Doing(d.Id) ?? (d.Playing ? "Connected, playing sound" : d.Connected ? "Connected" : "Not connected"); }
        static void BtUse(BtDevice d) { if (!d.Connected) Audio.BtConnect(d, true); else if (d.Output != null) Audio.SetOutput(d.Output); }

        public static FrameworkElement BluetoothPanel()
        {
            StackPanel p = Panel(300), list = new StackPanel();
            ContentControl sw = new ContentControl(); sw.Focusable = false; int shown = -1;
            p.Children.Add(Top("Bluetooth", sw)); p.Children.Add(list);
            Action fill = delegate
            {
                int now = !Radios.HasBluetooth ? 0 : Radios.BluetoothOn ? 2 : 1;
                if (Radios.Settled && now != shown) { shown = now; sw.Content = now == 0 ? null : new Switch("Bluetooth", now == 2, delegate(bool v) { shown = v ? 2 : 1; Radios.SetBluetooth(v); }); }
                list.Children.Clear();
                List<BtDevice> all = Audio.BtDevices();
                if (Radios.Looked && !Radios.HasBluetooth) { list.Children.Add(Wrap("This PC has no Bluetooth, or it is switched off in Device Manager.", T.Fg2)); return; }
                if (all.Count == 0) { list.Children.Add(Wrap("No Bluetooth headphones or speakers are paired.", T.Fg2)); return; }
                list.Children.Add(Sub("Headphones and speakers"));
                foreach (BtDevice x in all)
                {
                    BtDevice d = x; Btn off = null;
                    if (d.Connected) { off = Chip("Disconnect", delegate { Audio.BtConnect(d, false); }); off.Height = 26; off.Padding = new Thickness(9, 0, 9, 0); off.VerticalAlignment = VerticalAlignment.Center; off.Label = "Disconnect " + d.Name; }
                    list.Children.Add(OutRow(Head_, d.Name, BtState(d), d.Connected, d.Connected ? "Play sound on " : "Connect ", delegate { BtUse(d); }, off));
                }
            };
            fill(); Audio.OutputsChanged += fill; Radios.Changed += fill; Radios.Ensure();
            Pop.OnClose(delegate { Audio.OutputsChanged -= fill; Radios.Changed -= fill; });
            p.Children.Add(U.Line());
            p.Children.Add(Link("Add or Manage Devices…", "ms-settings:bluetooth"));
            return p;
        }
    }
}
