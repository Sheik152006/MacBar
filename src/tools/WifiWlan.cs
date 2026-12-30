using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Text; using System.Xml; using System.Net; using System.Linq;
namespace WifiKit {
public class WlanError : Exception { public uint Code; public WlanError(uint c) : base(new System.ComponentModel.Win32Exception((int)c).Message) { Code = c; } }
public class NearNet { public string Ssid, Profile; public uint Auth, Cipher; public bool Secure, Connected; public int Quality; public List<int> Freq = new List<int>(); }
public class Conn { public int State; public string Profile = "", Ssid = "", Bssid = ""; public int Quality, Rx, Tx, Channel, Rssi, Freq; }
public static class Wlan {
 [DllImport("wlanapi")] static extern uint WlanOpenHandle(uint v, IntPtr r, out uint n, out IntPtr h);
 [DllImport("wlanapi")] static extern uint WlanEnumInterfaces(IntPtr h, IntPtr r, out IntPtr l);
 [DllImport("wlanapi")] static extern void WlanFreeMemory(IntPtr p);
 [DllImport("wlanapi")] static extern uint WlanScan(IntPtr h, ref Guid g, IntPtr s, IntPtr ie, IntPtr r);
 [DllImport("wlanapi")] static extern uint WlanGetAvailableNetworkList(IntPtr h, ref Guid g, uint f, IntPtr r, out IntPtr l);
 [DllImport("wlanapi")] static extern uint WlanGetNetworkBssList(IntPtr h, ref Guid g, IntPtr s, int t, bool sec, IntPtr r, out IntPtr l);
 [DllImport("wlanapi")] static extern uint WlanQueryInterface(IntPtr h, ref Guid g, int op, IntPtr r, out int size, out IntPtr d, IntPtr t);
 [DllImport("wlanapi")] static extern uint WlanGetProfileList(IntPtr h, ref Guid g, IntPtr r, out IntPtr l);
 [DllImport("wlanapi", CharSet = CharSet.Unicode)] static extern uint WlanGetProfile(IntPtr h, ref Guid g, string n, IntPtr r, out IntPtr xml, ref uint flags, out uint access);
 [DllImport("wlanapi", CharSet = CharSet.Unicode)] static extern uint WlanSetProfile(IntPtr h, ref Guid g, uint f, string xml, string sec, bool over, IntPtr r, out uint reason);
 [DllImport("wlanapi", CharSet = CharSet.Unicode)] static extern uint WlanDeleteProfile(IntPtr h, ref Guid g, string n, IntPtr r);
 [DllImport("wlanapi", CharSet = CharSet.Unicode)] static extern uint WlanSetProfilePosition(IntPtr h, ref Guid g, string n, uint pos, IntPtr r);
 [DllImport("wlanapi")] static extern uint WlanDisconnect(IntPtr h, ref Guid g, IntPtr r);
 [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct CP { public int mode; [MarshalAs(UnmanagedType.LPWStr)] public string profile; public IntPtr ssid, bssids; public int type; public uint flags; }
 [DllImport("wlanapi", CharSet = CharSet.Unicode)] static extern uint WlanConnect(IntPtr h, ref Guid g, ref CP p, IntPtr r);
 [DllImport("iphlpapi")] static extern IntPtr IcmpCreateFile();
 [DllImport("iphlpapi")] static extern bool IcmpCloseHandle(IntPtr h);
 [DllImport("iphlpapi")] static extern uint IcmpSendEcho2Ex(IntPtr h, IntPtr ev, IntPtr apc, IntPtr ctx, uint src, uint dst, byte[] d, ushort n, IntPtr opt, IntPtr rep, uint size, uint to);
 static readonly IntPtr Z = IntPtr.Zero; static IntPtr open; static readonly object gate = new object();
 // Opened on first use, and again after the Wi-Fi service was stopped or restarted.
 static IntPtr H { get { lock (gate) { if (open == Z) { uint n; IntPtr h; uint c = WlanOpenHandle(2, Z, out n, out h); if (c != 0) throw new WlanError(c); open = h; } return open; } } }
 static void Ck(uint c) { if (c == 0) return; if (c == 6 || c == 1062 || c == 1722 || c == 1726) lock (gate) open = Z; throw new WlanError(c); }
 public static bool IsKey(string s) { return s.Length >= 8 && s.Length <= 63 || s.Length == 64 && s.All(Uri.IsHexDigit); }
 static string Ssid(IntPtr p, int o) { int n = Math.Min(32, Marshal.ReadInt32(p, o)); var b = new byte[Math.Max(0, n)]; Marshal.Copy(p + o + 4, b, 0, b.Length); return Encoding.UTF8.GetString(b); }
 public static Dictionary<Guid, string> Interfaces() { IntPtr l; Ck(WlanEnumInterfaces(H, Z, out l)); try { var r = new Dictionary<Guid, string>(); int n = Marshal.ReadInt32(l); for (int i = 0; i < n; i++) { var p = l + 8 + i * 532; r[(Guid)Marshal.PtrToStructure(p, typeof(Guid))] = Marshal.PtrToStringUni(p + 16); } return r; } finally { WlanFreeMemory(l); } }
 public static void Scan(Guid g) { Ck(WlanScan(H, ref g, Z, Z, Z)); }
 class Bss { public string S, Id; public int F, R; }
 static List<Bss> BssList(Guid g) { var r = new List<Bss>(); IntPtr l; if (WlanGetNetworkBssList(H, ref g, Z, 3, false, Z, out l) != 0) return r; try { int n = Marshal.ReadInt32(l, 4); for (int i = 0; i < n; i++) { var p = l + 8 + i * 360; r.Add(new Bss { S = Ssid(p, 0), Id = Mac(p + 40), R = Marshal.ReadInt32(p, 56), F = Marshal.ReadInt32(p, 92) / 1000 }); } } finally { WlanFreeMemory(l); } return r; }
 static string Mac(IntPtr p) { var b = new byte[6]; Marshal.Copy(p, b, 0, 6); return BitConverter.ToString(b); }
 public static string Band(int f) { return f >= 5925 ? "6 GHz" : f >= 4900 ? "5 GHz" : f > 0 ? "2.4 GHz" : "–"; }
 public static List<NearNet> Networks(Guid g) { IntPtr l; Ck(WlanGetAvailableNetworkList(H, ref g, 0, Z, out l)); var d = new Dictionary<string, NearNet>(); try { int n = Marshal.ReadInt32(l); for (int i = 0; i < n; i++) { var p = l + 8 + i * 628; string s = Ssid(p, 512); if (s.Trim('\0', ' ') == "") continue; int fl = Marshal.ReadInt32(p, 620); NearNet x; if (!d.TryGetValue(s, out x)) d[s] = x = new NearNet { Ssid = s, Profile = "" }; string pr = Marshal.PtrToStringUni(p); if (pr != "") x.Profile = pr; if ((fl & 1) != 0) x.Connected = true; int q = Marshal.ReadInt32(p, 604); if (q >= x.Quality) { x.Quality = q; x.Secure = Marshal.ReadInt32(p, 608) != 0; x.Auth = (uint)Marshal.ReadInt32(p, 612); x.Cipher = (uint)Marshal.ReadInt32(p, 616); } } } finally { WlanFreeMemory(l); }
  foreach (var b in BssList(g)) { NearNet x; if (d.TryGetValue(b.S, out x)) x.Freq.Add(b.F); } return d.Values.OrderByDescending(x => x.Connected).ThenByDescending(x => x.Quality).ToList(); }
 static int QInt(Guid g, int op) { int s; IntPtr d; if (WlanQueryInterface(H, ref g, op, Z, out s, out d, Z) != 0) return 0; int v = Marshal.ReadInt32(d); WlanFreeMemory(d); return v; }
 public static Conn Current(Guid g) { var c = new Conn(); c.State = QInt(g, 6); if (c.State != 1) return c; int s; IntPtr p; uint e = WlanQueryInterface(H, ref g, 7, Z, out s, out p, Z); if (e == 5) throw new WlanError(5); if (e != 0) { c.State = 4; return c; } try { c.Profile = Marshal.PtrToStringUni(p + 8); c.Ssid = Ssid(p, 520); c.Bssid = Mac(p + 560); c.Quality = Marshal.ReadInt32(p, 576); c.Rx = Marshal.ReadInt32(p, 580); c.Tx = Marshal.ReadInt32(p, 584); } finally { WlanFreeMemory(p); } c.Channel = QInt(g, 8); c.Rssi = QInt(g, 0x10000102); var b = BssList(g).FirstOrDefault(x => x.Id == c.Bssid); c.Freq = b != null ? b.F : c.Channel > 14 ? 5000 : 2400; return c; }
 public static List<string> Profiles(Guid g) { IntPtr l; Ck(WlanGetProfileList(H, ref g, Z, out l)); var r = new List<string>(); try { int n = Marshal.ReadInt32(l); for (int i = 0; i < n; i++) r.Add(Marshal.PtrToStringUni(l + 8 + i * 516)); } finally { WlanFreeMemory(l); } return r; }
 public static string Profile(Guid g, string n, bool key, out uint flags) { flags = key ? 4u : 0u; uint a; IntPtr x; Ck(WlanGetProfile(H, ref g, n, Z, out x, ref flags, out a)); string s = Marshal.PtrToStringUni(x); WlanFreeMemory(x); return s; }
 public static bool IsAuto(Guid g, string n) { uint f; return Tag(Profile(g, n, false, out f), "connectionMode") == "auto"; }
 public static string Tag(string xml, string t) { var d = new XmlDocument { XmlResolver = null }; d.LoadXml(xml); var e = d.GetElementsByTagName(t); return e.Count > 0 ? e[0].InnerText : null; }
 public static void SetAuto(Guid g, string n, bool on) { uint f, why; var d = new XmlDocument { XmlResolver = null }; d.LoadXml(Profile(g, n, false, out f)); d.GetElementsByTagName("connectionMode")[0].InnerText = on ? "auto" : "manual"; Ck(WlanSetProfile(H, ref g, f & 3, d.OuterXml, null, true, Z, out why)); }
 public static void Delete(Guid g, string n) { Ck(WlanDeleteProfile(H, ref g, n, Z)); }
 public static void ToTop(Guid g, string n) { Ck(WlanSetProfilePosition(H, ref g, n, 0, Z)); }
 public static void Disconnect(Guid g) { Ck(WlanDisconnect(H, ref g, Z)); }
 public static void Connect(Guid g, string profile) { var p = new CP { mode = 0, profile = profile, type = 1 }; Ck(WlanConnect(H, ref g, ref p, Z)); }
 public static string OtherBand(Guid g, string ssid, int freq) { var b = BssList(g).Where(x => x.S == ssid && Band(x.F) != Band(freq)).OrderByDescending(x => x.R).FirstOrDefault(); return b == null ? null : b.Id; }
 public static void Connect(Guid g, string profile, string bssid) { IntPtr m = Marshal.AllocHGlobal(20); try { Marshal.Copy(new byte[] { 0x80, 1, 20, 0, 1, 0, 0, 0, 1, 0, 0, 0 }.Concat(bssid.Split('-').Select(x => Convert.ToByte(x, 16))).Concat(new byte[2]).ToArray(), 0, m, 20); var p = new CP { mode = 0, profile = profile, type = 1, bssids = m }; Ck(WlanConnect(H, ref g, ref p, Z)); } finally { Marshal.FreeHGlobal(m); } }
 public static bool CanAdd(NearNet n) { return !n.Secure || n.Auth == 4 || n.Auth == 7 || n.Auth == 9; }
 public static string BuildProfile(NearNet n, string pw) { Func<string, string> E = System.Security.SecurityElement.Escape; string auth = !n.Secure ? (n.Auth == 10 ? "OWE" : "open") : n.Auth == 9 ? "WPA3SAE" : n.Auth == 4 ? "WPAPSK" : "WPA2PSK"; string enc = !n.Secure ? (n.Auth == 10 ? "AES" : "none") : n.Cipher == 2 ? "TKIP" : "AES";
  string hex = BitConverter.ToString(Encoding.UTF8.GetBytes(n.Ssid)).Replace("-", ""); string key = !n.Secure ? "" : "<sharedKey><keyType>" + (pw.Length == 64 ? "networkKey" : "passPhrase") + "</keyType><protected>false</protected><keyMaterial>" + E(pw) + "</keyMaterial></sharedKey>";
  return "<?xml version=\"1.0\"?><WLANProfile xmlns=\"http://www.microsoft.com/networking/WLAN/profile/v1\"><name>" + E(n.Ssid) + "</name><SSIDConfig><SSID><hex>" + hex + "</hex><name>" + E(n.Ssid) + "</name></SSID></SSIDConfig><connectionType>ESS</connectionType><connectionMode>" + (n.Secure ? "auto" : "manual") + "</connectionMode><MSM><security><authEncryption><authentication>" + auth + "</authentication><encryption>" + enc + "</encryption><useOneX>false</useOneX></authEncryption>" + key + "</security></MSM></WLANProfile>"; }
 public static void Add(Guid g, string xml) { uint why; uint c = WlanSetProfile(H, ref g, 0, xml, null, false, Z, out why); if (c == 5) c = WlanSetProfile(H, ref g, 2, xml, null, false, Z, out why); Ck(c); }
 public static int Ping(IPAddress src, IPAddress dst, int ms) { IntPtr h = IcmpCreateFile(), b = Marshal.AllocHGlobal(256); try { uint n = IcmpSendEcho2Ex(h, Z, Z, Z, BitConverter.ToUInt32(src.GetAddressBytes(), 0), BitConverter.ToUInt32(dst.GetAddressBytes(), 0), new byte[32], 32, Z, b, 256, (uint)ms); return n == 0 || Marshal.ReadInt32(b, 4) != 0 ? -1 : Marshal.ReadInt32(b, 8); } finally { Marshal.FreeHGlobal(b); IcmpCloseHandle(h); } }
}
}
