// PC Tune-Up: everything that reads or changes the PC. No UI code here.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace PcTuneUp
{
    public static class Fmt
    {
        public static string Size(long b)
        {
            if (b >= 1L << 30) return (b / (double)(1L << 30)).ToString("0.0") + " GB";
            if (b >= 1L << 20) return (b / (double)(1L << 20)).ToString("0") + " MB";
            if (b > 0) return Math.Max(1, b >> 10) + " KB";
            return "0 KB";
        }
    }

    // ---------------------------------------------------------------- live load
    public class ProcRow
    {
        public string Name { get; set; }
        public string What { get; set; }
        public double Cpu { get; set; }
        public long Mem { get; set; }
        public int Count { get; set; }
        public bool CanEnd { get; set; }
        public List<int> Pids = new List<int>();
        public string CpuText { get { return Cpu.ToString("0") + "%"; } }
        public string MemText { get { return Fmt.Size(Mem); } }
        public string Title { get { return Count > 1 ? Name + "  ×" + Count : Name; } }
        public double Bar { get { return Math.Min(100, Cpu); } }
        public string EndTip { get { return CanEnd ? "Close this app" : "Part of Windows or its security, so it can't be ended here"; } }
    }

    public class LoadSample
    {
        public double Cpu;
        public ulong MemTotal, MemFree;
        public List<ProcRow> Rows = new List<ProcRow>();
    }

    public class LoadMonitor
    {
        [StructLayout(LayoutKind.Sequential)]
        class MemStatus
        {
            public uint Length = 64, Load;
            public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirt, AvailVirt, AvailExt;
        }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([In, Out] MemStatus m);
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        static readonly HashSet<string> Protected = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "Idle","System","Registry","Memory Compression","smss","csrss","wininit","winlogon","services","lsass","svchost",
            "dwm","explorer","fontdrvhost","sihost","ctfmon","MsMpEng","NisSrv","SecurityHealthService","SecurityHealthSystray",
            "audiodg","conhost","taskhostw","LogonUI","RuntimeBroker","StartMenuExperienceHost","ShellExperienceHost","dllhost" };

        readonly Dictionary<int, TimeSpan> last = new Dictionary<int, TimeSpan>();
        readonly HashSet<int> denied = new HashSet<int>();
        readonly Dictionary<string, string> descriptions = new Dictionary<string, string>();
        readonly int mySession = Process.GetCurrentProcess().SessionId;
        readonly int myPid = Process.GetCurrentProcess().Id;
        long lIdle, lKernel, lUser;
        DateTime lastAt = DateTime.MinValue;

        public LoadSample Read()
        {
            var s = new LoadSample();
            var m = new MemStatus();
            GlobalMemoryStatusEx(m);
            s.MemTotal = m.TotalPhys; s.MemFree = m.AvailPhys;

            long i, k, u;
            GetSystemTimes(out i, out k, out u);
            long total = (k - lKernel) + (u - lUser);
            if (lKernel != 0 && total > 0) s.Cpu = 100.0 * (total - (i - lIdle)) / total;
            lIdle = i; lKernel = k; lUser = u;

            var now = DateTime.UtcNow;
            double span = lastAt == DateTime.MinValue ? 0 : (now - lastAt).TotalMilliseconds * Environment.ProcessorCount;
            lastAt = now;

            var groups = new Dictionary<string, ProcRow>();
            var alive = new HashSet<int>();
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    int id = p.Id;
                    alive.Add(id);
                    if (id == 0) continue;
                    string name = p.ProcessName;
                    ProcRow row;
                    if (!groups.TryGetValue(name, out row))
                    {
                        row = new ProcRow { Name = name, CanEnd = true };
                        groups[name] = row;
                    }
                    row.Count++;
                    row.Mem += p.PrivateMemorySize64;
                    row.Pids.Add(id);
                    if (id == myPid || p.SessionId != mySession || Protected.Contains(name)) row.CanEnd = false;
                    if (denied.Contains(id)) continue;
                    TimeSpan t;
                    try { t = p.TotalProcessorTime; }
                    catch { denied.Add(id); continue; }
                    TimeSpan prev;
                    if (span > 0 && last.TryGetValue(id, out prev) && t >= prev)
                        row.Cpu += 100.0 * (t - prev).TotalMilliseconds / span;
                    last[id] = t;
                    if (!descriptions.ContainsKey(name)) descriptions[name] = Describe(p, name);
                }
                catch { }
                finally { p.Dispose(); }
            }
            foreach (var gone in last.Keys.Where(x => !alive.Contains(x)).ToList()) last.Remove(gone);
            denied.RemoveWhere(x => !alive.Contains(x));

            s.Rows = groups.Values.OrderByDescending(r => Math.Round(r.Cpu)).ThenByDescending(r => r.Mem).Take(12).ToList();
            foreach (var r in s.Rows)
            {
                string d;
                r.What = descriptions.TryGetValue(r.Name, out d) ? d : "";
            }
            return s;
        }

        static string Describe(Process p, string name)
        {
            if (name == "dllhost") return "Windows helper, often making photo and video thumbnails";
            if (name == "MsMpEng") return "Microsoft Defender antivirus";
            if (name.StartsWith("OneDrive.Sync")) return "OneDrive sync";
            try { return p.MainModule.FileVersionInfo.FileDescription ?? ""; }
            catch { return ""; }
        }
    }

    // ---------------------------------------------------------------- quick fixes
    public static class Fixes
    {
        const string ThumbnailHost = "AB8902B4-09CA-4BB6-B78D-A8F59079A8D5";

        public static string EndProcesses(ProcRow row)
        {
            int closed = 0; var failed = 0;
            foreach (int id in row.Pids)
            {
                try
                {
                    using (var p = Process.GetProcessById(id))
                    {
                        if (!string.Equals(p.ProcessName, row.Name, StringComparison.OrdinalIgnoreCase)) continue;
                        if (p.MainWindowHandle != IntPtr.Zero && p.CloseMainWindow() && p.WaitForExit(4000)) { closed++; continue; }
                        p.Kill(); p.WaitForExit(3000); closed++;
                    }
                }
                catch (ArgumentException) { closed++; }   // already gone
                catch { failed++; }
            }
            return failed == 0 ? row.Name + " was closed." : row.Name + ": " + failed + " part(s) could not be closed.";
        }

        public static string ResetThumbnails()
        {
            int n = 0;
            using (var q = new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='dllhost.exe'"))
                foreach (ManagementObject o in q.Get())
                {
                    var cmd = o["CommandLine"] as string;
                    if (cmd == null || cmd.IndexOf(ThumbnailHost, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    try { Process.GetProcessById(Convert.ToInt32(o["ProcessId"])).Kill(); n++; } catch { }
                }
            return n == 0 ? "The thumbnail helper isn't running, so there was nothing to stop."
                          : "Thumbnail helper stopped. Windows starts it again when a folder needs thumbnails; if it gets busy again, close photo folders and the OneDrive Photos window first.";
        }

        public static string OneDrivePath()
        {
            return new[] {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft OneDrive\OneDrive.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft OneDrive\OneDrive.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\OneDrive\OneDrive.exe")
            }.FirstOrDefault(File.Exists);
        }

        static Process[] OneDriveProcesses()
        {
            return Process.GetProcesses().Where(p => {
                try { return p.ProcessName.StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase); } catch { return false; }
            }).ToArray();
        }

        public static string RestartOneDrive()
        {
            var exe = OneDrivePath();
            if (exe == null) return "OneDrive isn't installed.";
            foreach (var p in OneDriveProcesses()) try { if (p.MainWindowHandle != IntPtr.Zero) p.CloseMainWindow(); } catch { }
            Process.Start(new ProcessStartInfo(exe, "/shutdown") { UseShellExecute = false });
            for (int i = 0; i < 20 && OneDriveProcesses().Length > 0; i++) Thread.Sleep(500);
            bool forced = false;
            foreach (var p in OneDriveProcesses()) try { p.Kill(); forced = true; } catch { }
            Thread.Sleep(1000);
            Process.Start(new ProcessStartInfo(exe, "/background") { UseShellExecute = false });
            return forced ? "OneDrive didn't close by itself, so it was stopped and started again. Your files are unchanged."
                          : "OneDrive was restarted. Your files are unchanged.";
        }
    }

    // ---------------------------------------------------------------- startup
    public class StartupRow
    {
        public string Name { get; set; }
        public string Command { get; set; }
        public bool On { get; set; }
        public string Kind;      // HKCU, HKLM, HKLM32, USERFOLDER, ALLFOLDER, TASK
        public string Key;
        public bool CanChange { get; set; }
        public string Note { get; set; }
        public bool NeedsAdmin { get { return Kind != "HKCU" && Kind != "USERFOLDER"; } }
        public string StateText { get { return On ? "On" : "Off"; } }
        public string ButtonText { get { return On ? "Turn off" : "Turn on"; } }
    }

    public static class Startup
    {
        const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

        static RegistryKey Hive(string kind)
        {
            bool user = kind == "HKCU" || kind == "USERFOLDER";
            return RegistryKey.OpenBaseKey(user ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, RegistryView.Registry64);
        }
        static string ApprovedKey(string kind)
        {
            if (kind == "HKLM32") return Approved + "Run32";
            return Approved + (kind.EndsWith("FOLDER") ? "StartupFolder" : "Run");
        }

        public static bool IsOn(string kind, string name)
        {
            using (var h = Hive(kind)) using (var k = h.OpenSubKey(ApprovedKey(kind)))
            {
                var b = k == null ? null : k.GetValue(name) as byte[];
                return b == null || b.Length == 0 || (b[0] & 1) == 0;
            }
        }

        // The same switch Task Manager writes, so it can be reversed in either place.
        public static void Set(string kind, string name, bool on)
        {
            if (kind == "TASK") { SetTask(name, on); return; }
            if (!new[] { "HKCU", "HKLM", "HKLM32", "USERFOLDER", "ALLFOLDER" }.Contains(kind)) throw new ArgumentException("Unknown startup type");
            var data = new byte[12];
            data[0] = (byte)(on ? 2 : 3);
            if (!on) BitConverter.GetBytes(DateTime.Now.ToFileTime()).CopyTo(data, 4);
            using (var h = Hive(kind)) using (var k = h.CreateSubKey(ApprovedKey(kind))) k.SetValue(name, data, RegistryValueKind.Binary);
        }

        static string NoteFor(string name, string cmd)
        {
            string s = (name + " " + cmd).ToLowerInvariant();
            if (s.Contains("securityhealth")) return "Windows Security. Keep on";
            if (s.Contains("rtkaud") || s.Contains("dolby")) return "Sound driver. Keep on";
            if (s.Contains("onedrive")) return "Files stop syncing until you open OneDrive";
            if (s.Contains("googledrive")) return "Drive files are unavailable until you open Google Drive";
            if (s.Contains("steam")) return "Safe to turn off. Open Steam when you want to play";
            if (s.Contains("sideload")) return "Sideloaded iPhone apps may stop refreshing by themselves";
            if (s.Contains("wsa")) return "Android apps start more slowly the first time";
            return "";
        }

        public static List<StartupRow> List()
        {
            var rows = new List<StartupRow>();
            foreach (var kind in new[] { "HKCU", "HKLM", "HKLM32" })
                using (var h = Hive(kind))
                using (var k = h.OpenSubKey(kind == "HKLM32" ? @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run" : Run))
                {
                    if (k == null) continue;
                    foreach (var n in k.GetValueNames().Where(x => x != ""))
                        rows.Add(new StartupRow { Kind = kind, Key = n, Name = n, Command = Convert.ToString(k.GetValue(n)), On = IsOn(kind, n) });
                }
            foreach (var f in new[] { Tuple.Create("USERFOLDER", Environment.SpecialFolder.Startup), Tuple.Create("ALLFOLDER", Environment.SpecialFolder.CommonStartup) })
            {
                var dir = Environment.GetFolderPath(f.Item2);
                if (!Directory.Exists(dir)) continue;
                foreach (var file in Directory.GetFiles(dir).Where(x => !x.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase)))
                    rows.Add(new StartupRow { Kind = f.Item1, Key = Path.GetFileName(file), Name = Path.GetFileNameWithoutExtension(file), Command = file, On = IsOn(f.Item1, Path.GetFileName(file)) });
            }
            try { rows.AddRange(Tasks()); } catch { }
            foreach (var r in rows)
            {
                r.Note = NoteFor(r.Name, r.Command);
                r.CanChange = !r.Note.EndsWith("Keep on");
                if (r.Kind == "TASK") r.Name = Regex.Replace(r.Name, @"[-\s]*S-1-5-[\d-]+$", "");
            }
            return rows.OrderByDescending(r => r.On).ThenBy(r => r.Name).ToList();
        }

        static dynamic Scheduler()
        {
            dynamic s = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            s.Connect();
            return s;
        }

        static IEnumerable<StartupRow> Tasks()
        {
            var found = new List<StartupRow>();
            dynamic svc = Scheduler();
            var folders = new Stack<object>();
            folders.Push(svc.GetFolder(@"\"));
            while (folders.Count > 0)
            {
                dynamic f = folders.Pop();
                foreach (dynamic sub in f.GetFolders(0))
                    if (!((string)sub.Path).StartsWith(@"\Microsoft", StringComparison.OrdinalIgnoreCase)) folders.Push(sub);
                foreach (dynamic t in f.GetTasks(1))
                {
                    try
                    {
                        string xml = t.Xml;
                        if (!xml.Contains("<LogonTrigger")) continue;
                        var m = Regex.Match(xml, "<Command>(.*?)</Command>");
                        found.Add(new StartupRow { Kind = "TASK", Key = (string)t.Path, Name = (string)t.Name, Command = m.Success ? System.Net.WebUtility.HtmlDecode(m.Groups[1].Value) : "", On = (bool)t.Enabled });
                    }
                    catch { }
                }
            }
            return found;
        }

        static void SetTask(string path, bool on)
        {
            if (path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Windows tasks are not changed");
            dynamic t = Scheduler().GetFolder(@"\").GetTask(path);
            t.Enabled = on;
        }
    }

    // ---------------------------------------------------------------- apps
    public class AppRow
    {
        public string Name { get; set; }
        public string Publisher { get; set; }
        public long Size { get; set; }
        public DateTime? LastUsed { get; set; }
        public string Uninstall, Location;
        public string SizeText { get { return Size > 0 ? Fmt.Size(Size) : "Unknown"; } }
        public string UsedText { get { return LastUsed.HasValue ? LastUsed.Value.ToString("d MMM yyyy") : "No record"; } }
        public bool CanUninstall { get { return !string.IsNullOrEmpty(Uninstall); } }
    }

    public static class Apps
    {
        public static List<AppRow> List()
        {
            var rows = new List<AppRow>();
            var places = new[] {
                Tuple.Create(RegistryHive.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
                Tuple.Create(RegistryHive.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
                Tuple.Create(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall") };
            foreach (var pl in places)
                using (var h = RegistryKey.OpenBaseKey(pl.Item1, RegistryView.Registry64))
                using (var root = h.OpenSubKey(pl.Item2))
                {
                    if (root == null) continue;
                    foreach (var id in root.GetSubKeyNames())
                        using (var k = root.OpenSubKey(id))
                        {
                            if (k == null) continue;
                            var name = k.GetValue("DisplayName") as string;
                            if (string.IsNullOrWhiteSpace(name) || k.GetValue("ParentKeyName") != null || Convert.ToString(k.GetValue("SystemComponent")) == "1") continue;
                            rows.Add(new AppRow {
                                Name = name.Trim(), Publisher = k.GetValue("Publisher") as string ?? "",
                                Size = Num(k.GetValue("EstimatedSize")) * 1024,
                                Uninstall = k.GetValue("UninstallString") as string,
                                Location = ((k.GetValue("InstallLocation") as string) ?? "").Trim('"', ' ').TrimEnd('\\') });
                        }
                }
            var used = Usage();
            foreach (var r in rows) r.LastUsed = LastUse(r, used);
            return rows.GroupBy(r => r.Name).Select(g => g.OrderByDescending(x => x.CanUninstall).First()).OrderByDescending(r => r.Size).ToList();
        }

        static long Num(object o) { try { return o == null ? 0 : Convert.ToInt64(o); } catch { return 0; } }

        static string Plain(string s)
        {
            s = Regex.Replace(s, @"\(.*?\)|\b(version|v)?\s*\d+(\.\d+)+\S*|\b64[- ]bit\b|^Microsoft\s", " ", RegexOptions.IgnoreCase);
            return Regex.Replace(s, @"[^\p{L}\p{N}]+", " ").Trim().ToLowerInvariant();
        }

        static DateTime? LastUse(AppRow r, List<KeyValuePair<string, DateTime>> used)
        {
            var dir = r.Location;
            if (string.IsNullOrEmpty(dir) && !string.IsNullOrEmpty(r.Uninstall))
            {
                string exe, args;
                if (Split(r.Uninstall, out exe, out args) && exe.Contains("\\")) dir = Path.GetDirectoryName(exe);
            }
            bool useDir = !string.IsNullOrEmpty(dir) && dir.Count(c => c == '\\') >= 2;
            var plain = Plain(r.Name);
            DateTime? best = null;
            foreach (var u in used)
            {
                bool hit = useDir && u.Key.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase) && u.Key.IndexOf("unins", dir.Length, StringComparison.OrdinalIgnoreCase) < 0;
                if (!hit && plain.Length > 2 && u.Key.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) hit = Plain(Path.GetFileNameWithoutExtension(u.Key)) == plain;
                if (hit && (best == null || u.Value > best)) best = u.Value;
            }
            return best;
        }

        // Windows' own record of what was opened from the Start menu, taskbar and Explorer.
        static List<KeyValuePair<string, DateTime>> Usage()
        {
            var folders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
                { "{6D809377-6AF0-444B-8957-A3773F02200E}", Environment.GetEnvironmentVariable("ProgramW6432") ?? @"C:\Program Files" },
                { "{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) } };
            var list = new List<KeyValuePair<string, DateTime>>();
            using (var ua = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist"))
            {
                if (ua == null) return list;
                foreach (var g in ua.GetSubKeyNames())
                    using (var c = ua.OpenSubKey(g + @"\Count"))
                    {
                        if (c == null) continue;
                        foreach (var n in c.GetValueNames())
                        {
                            var b = c.GetValue(n) as byte[];
                            if (b == null || b.Length < 68) continue;
                            long t = BitConverter.ToInt64(b, 60);
                            if (t <= 0) continue;
                            var s = new string(n.Select(ch => ch >= 'a' && ch <= 'z' ? (char)((ch - 'a' + 13) % 26 + 'a') : ch >= 'A' && ch <= 'Z' ? (char)((ch - 'A' + 13) % 26 + 'A') : ch).ToArray());
                            foreach (var f in folders) if (s.StartsWith(f.Key, StringComparison.OrdinalIgnoreCase)) s = f.Value + s.Substring(f.Key.Length);
                            try { list.Add(new KeyValuePair<string, DateTime>(s, DateTime.FromFileTime(t))); } catch { }
                        }
                    }
            }
            return list;
        }

        public static bool Split(string command, out string exe, out string args)
        {
            exe = args = "";
            command = Environment.ExpandEnvironmentVariables(command ?? "").Trim();
            if (command.StartsWith("\""))
            {
                int end = command.IndexOf('"', 1);
                if (end < 0) return false;
                exe = command.Substring(1, end - 1); args = command.Substring(end + 1).Trim();
            }
            else
            {
                var m = Regex.Match(command, @"^(.*?\.exe)(?:\s+(.*))?$", RegexOptions.IgnoreCase);
                if (!m.Success) return false;
                exe = m.Groups[1].Value; args = m.Groups[2].Value;
            }
            // "MsiExec /I" opens repair; /X is the uninstall form of the same command.
            if (Path.GetFileName(exe).Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase)) args = Regex.Replace(args, @"^/I(?=\s*\{)", "/X", RegexOptions.IgnoreCase);
            return exe.Length > 0;
        }

        public static void StartUninstall(AppRow r)
        {
            string exe, args;
            if (!Split(r.Uninstall, out exe, out args)) throw new InvalidOperationException("This app's uninstall command can't be read. Remove it from Windows Settings instead.");
            Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true });
        }
    }

    // ---------------------------------------------------------------- cleanup
    public class CleanItem
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Note { get; set; }
        public bool Tick { get; set; }
        public long Bytes { get; set; }
        public int Files { get; set; }
        public bool Admin;
        public string[] Dirs = new string[0];
        public string Pattern = "*";
        public int OlderThanHours;
        public string[] BlockedBy = new string[0];
        public string SizeText { get { return Id == "dns" ? "—" : Fmt.Size(Bytes); } }
        public string FilesText { get { return Id == "dns" ? "" : Files.ToString("N0") + (Id == "bin" ? " items" : " files"); } }
    }

    public class CleanResult { public long Freed; public int Removed, Skipped; public string Message; }

    public static class Cleaner
    {
        [StructLayout(LayoutKind.Sequential)]
        struct BinInfo { public int Size; public long Bytes; public long Items; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string root, ref BinInfo info);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr hwnd, string root, uint flags);
        [DllImport("dnsapi.dll")] static extern uint DnsFlushResolverCache();

        // Folder names under Temp that belong to programs keeping live work there.
        public static readonly string[] KeepInTemp = { "claude" };

        static string Local(string sub) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), sub); }
        static string Roaming(string sub) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), sub); }
        static string WinDir { get { return Environment.GetFolderPath(Environment.SpecialFolder.Windows); } }

        static string[] BrowserDirs(string userData)
        {
            var list = new List<string>();
            var root = Local(userData);
            if (Directory.Exists(root))
                foreach (var p in Directory.GetDirectories(root).Where(d => Path.GetFileName(d) == "Default" || Path.GetFileName(d).StartsWith("Profile ")))
                    foreach (var c in new[] { "Cache", "Code Cache", "GPUCache" }) list.Add(Path.Combine(p, c));
            return list.ToArray();
        }

        public static List<CleanItem> Items()
        {
            return new List<CleanItem> {
                new CleanItem { Id="temp", Name="Temporary files", Tick=true, OlderThanHours=24, Dirs=new[]{ Local("Temp") }, Note="Leftovers from apps, older than a day. Files in use are skipped" },
                new CleanItem { Id="wintemp", Name="Windows temporary files", Admin=true, OlderThanHours=24, Dirs=new[]{ Path.Combine(WinDir,"Temp") }, Note="Older than a day. Windows asks for permission" },
                new CleanItem { Id="chrome", Name="Chrome cache", Tick=true, Dirs=BrowserDirs(@"Google\Chrome\User Data"), BlockedBy=new[]{"chrome"}, Note="Keeps passwords, history and sign-ins. Close Chrome first" },
                new CleanItem { Id="edge", Name="Edge cache", Tick=true, Dirs=BrowserDirs(@"Microsoft\Edge\User Data"), BlockedBy=new[]{"msedge"}, Note="Keeps passwords, history and sign-ins. Close Edge first" },
                new CleanItem { Id="crash", Name="Crash reports", Tick=true, Dirs=new[]{ Local("CrashDumps"), Local(@"Microsoft\Windows\WER\ReportArchive"), Local(@"Microsoft\Windows\WER\ReportQueue") }, Note="Old error reports from apps that crashed" },
                new CleanItem { Id="shader", Name="Graphics cache", Dirs=new[]{ Local("D3DSCache") }, Note="Rebuilt when needed. Games may stutter briefly the first time" },
                new CleanItem { Id="thumbs", Name="Thumbnail cache", Dirs=new[]{ Local(@"Microsoft\Windows\Explorer") }, Pattern="thumbcache_*.db", Note="Try this if thumbnails look wrong. The PC works harder while it rebuilds them" },
                new CleanItem { Id="dev", Name="npm and pip downloads", Dirs=new[]{ Local(@"npm-cache\_cacache"), Local(@"pip\cache") }, BlockedBy=new[]{"npm","pip"}, Note="Downloaded again if Node.js or Python needs them" },
                new CleanItem { Id="code", Name="VS Code cache", Dirs=new[]{ Roaming(@"Code\Cache"), Roaming(@"Code\CachedData"), Roaming(@"Code\Code Cache"), Roaming(@"Code\GPUCache") }, BlockedBy=new[]{"Code"}, Note="Keeps settings and extensions. Close VS Code first" },
                new CleanItem { Id="dns", Name="Website address (DNS) cache", Note="Can fix sites that won't open. Doesn't free space" },
                new CleanItem { Id="bin", Name="Recycle Bin", Note="Permanently deletes everything in it, on every drive. Look inside first" }
            };
        }

        // Never follows links or junctions, so it can't wander out of the folder.
        public static IEnumerable<FileInfo> Walk(string dir, string pattern, bool isTempRoot)
        {
            DirectoryInfo d;
            FileInfo[] files; DirectoryInfo[] subs;
            try
            {
                d = new DirectoryInfo(dir);
                if (!d.Exists || (d.Attributes & FileAttributes.ReparsePoint) != 0) yield break;
                files = d.GetFiles(pattern);
                subs = pattern == "*" ? d.GetDirectories() : new DirectoryInfo[0];
            }
            catch { yield break; }
            foreach (var f in files) if ((f.Attributes & FileAttributes.ReparsePoint) == 0) yield return f;
            foreach (var s in subs)
            {
                if (isTempRoot && KeepInTemp.Contains(s.Name, StringComparer.OrdinalIgnoreCase)) continue;
                foreach (var f in Walk(s.FullName, pattern, false)) yield return f;
            }
        }

        static bool OldEnough(FileInfo f, int hours)
        {
            if (hours == 0) return true;
            var newest = f.LastWriteTime > f.CreationTime ? f.LastWriteTime : f.CreationTime;
            return newest < DateTime.Now.AddHours(-hours);
        }

        public static void Measure(CleanItem c)
        {
            c.Bytes = 0; c.Files = 0;
            if (c.Id == "dns") return;
            if (c.Id == "bin")
            {
                var b = new BinInfo { Size = Marshal.SizeOf(typeof(BinInfo)) };
                if (SHQueryRecycleBin(null, ref b) == 0) { c.Bytes = b.Bytes; c.Files = (int)b.Items; }
                return;
            }
            foreach (var d in c.Dirs) foreach (var f in Walk(d, c.Pattern, true))
                try { if (OldEnough(f, c.OlderThanHours)) { c.Bytes += f.Length; c.Files++; } } catch { }
        }

        public static string Blocker(CleanItem c)
        {
            foreach (var n in c.BlockedBy) { var p = Process.GetProcessesByName(n); if (p.Length > 0) return n; }
            return null;
        }

        public static CleanResult Clean(CleanItem c)
        {
            var r = new CleanResult();
            if (c.Id == "dns") { r.Message = DnsFlushResolverCache() != 0 ? "cleared" : "Windows refused"; return r; }
            if (c.Id == "bin")
            {
                Measure(c);
                if (c.Files == 0) { r.Message = "already empty"; return r; }
                long before = c.Bytes; int hr = SHEmptyRecycleBin(IntPtr.Zero, null, 1 | 2 | 4);
                Measure(c);
                r.Freed = before - c.Bytes; r.Message = hr == 0 ? "emptied" : "Windows couldn't empty it"; return r;
            }
            var b = Blocker(c);
            if (b != null) { r.Message = "skipped, because " + b + " is open"; return r; }
            foreach (var d in c.Dirs)
            {
                foreach (var f in Walk(d, c.Pattern, true).ToList())
                {
                    try
                    {
                        if (!OldEnough(f, c.OlderThanHours)) continue;
                        long len = f.Length;
                        if ((f.Attributes & FileAttributes.ReadOnly) != 0) f.Attributes = FileAttributes.Normal;
                        f.Delete(); r.Freed += len; r.Removed++;
                    }
                    catch { r.Skipped++; }
                }
                if (c.Pattern == "*") RemoveEmpty(d, true, c.OlderThanHours);
            }
            return r;
        }

        static void RemoveEmpty(string dir, bool root, int hours)
        {
            try
            {
                var d = new DirectoryInfo(dir);
                if (!d.Exists || (d.Attributes & FileAttributes.ReparsePoint) != 0) return;
                foreach (var s in d.GetDirectories())
                    if (!(root && KeepInTemp.Contains(s.Name, StringComparer.OrdinalIgnoreCase))) RemoveEmpty(s.FullName, false, hours);
                if (!root && !d.EnumerateFileSystemInfos().Any() && (hours == 0 || d.CreationTime < DateTime.Now.AddHours(-hours))) d.Delete(false);
            }
            catch { }
        }
    }

    // ---------------------------------------------------------------- health
    public class HealthRow
    {
        public string Title { get; set; }
        public string Detail { get; set; }
        public string Level { get; set; }   // Good, Note, Warning
    }

    public static class Health
    {
        public static bool RestartPending()
        {
            using (var h = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                foreach (var p in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending", @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired" })
                    using (var k = h.OpenSubKey(p)) if (k != null) return true;
            return false;
        }

        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();

        public static List<HealthRow> Check()
        {
            var rows = new List<HealthRow>();
            bool pending = RestartPending();
            var up = TimeSpan.FromMilliseconds(GetTickCount64());
            rows.Add(new HealthRow { Title = pending ? "Restart needed" : "No restart needed", Level = pending ? "Warning" : "Good",
                Detail = (pending ? "Windows is waiting to finish an update. " : "") + "Running for " + (up.TotalDays >= 1 ? (int)up.TotalDays + " days " : "") + up.Hours + " hours." });

            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady || (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) || d.VolumeLabel.StartsWith("Google Drive")) continue;
                    double pct = 100.0 * d.AvailableFreeSpace / d.TotalSize;
                    rows.Add(new HealthRow { Title = "Drive " + d.Name.TrimEnd('\\'), Level = pct < 10 ? "Warning" : "Good",
                        Detail = Fmt.Size(d.AvailableFreeSpace) + " free of " + Fmt.Size(d.TotalSize) + (pct < 10 ? ". Windows slows down when a drive is nearly full." : ".") });
                }
                catch { }
            }
            try
            {
                using (var q = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage", "SELECT FriendlyName, HealthStatus FROM MSFT_PhysicalDisk"))
                    foreach (ManagementObject o in q.Get())
                    {
                        int h = Convert.ToInt32(o["HealthStatus"]);
                        rows.Add(new HealthRow { Title = Convert.ToString(o["FriendlyName"]).Trim(), Level = h == 0 ? "Good" : "Warning",
                            Detail = h == 0 ? "Windows reports this disk as healthy." : "Windows reports a problem with this disk. Copy important files off it." });
                    }
            }
            catch (Exception e) { rows.Add(new HealthRow { Title = "Disk health", Level = "Note", Detail = "Couldn't be read: " + e.Message }); }
            rows.AddRange(DiskErrors());
            return rows;
        }

        static IEnumerable<HealthRow> DiskErrors()
        {
            var rows = new List<HealthRow>();
            try
            {
                long ms = (long)TimeSpan.FromDays(30).TotalMilliseconds;
                var q = new EventLogQuery("System", PathType.LogName, "*[System[Provider[@Name='disk'] and (Level=1 or Level=2 or Level=3) and TimeCreated[timediff(@SystemTime) <= " + ms + "]]]") { ReverseDirection = true };
                var hits = new Dictionary<string, Tuple<int, DateTime>>();
                using (var r = new EventLogReader(q))
                {
                    EventRecord e;
                    for (int i = 0; i < 1000 && (e = r.ReadEvent()) != null; i++)
                        using (e)
                        {
                            string text = "";
                            try { text = e.FormatDescription() ?? ""; } catch { }
                            var m = Regex.Match(text, @"Harddisk(\d+)|Disk (\d+)");
                            string n = m.Success ? (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) : "?";
                            var when = e.TimeCreated ?? DateTime.MinValue;
                            Tuple<int, DateTime> old;
                            hits[n] = hits.TryGetValue(n, out old) ? Tuple.Create(old.Item1 + 1, old.Item2) : Tuple.Create(1, when);
                        }
                }
                foreach (var h in hits)
                    rows.Add(new HealthRow { Title = "Errors on disk " + h.Key, Level = "Warning",
                        Detail = h.Value.Item1 + " in the last 30 days, latest " + h.Value.Item2.ToString("d MMM, HH:mm") + ". " + (h.Key == "0" ? "This is normally the disk inside the PC. Back up important files." : "This is normally a USB drive or card. Copy important files off it and try another cable or port.") });
                if (hits.Count == 0) rows.Add(new HealthRow { Title = "No disk errors", Level = "Good", Detail = "Windows logged none in the last 30 days." });
            }
            catch (Exception e) { rows.Add(new HealthRow { Title = "Disk errors", Level = "Note", Detail = "Couldn't be read: " + e.Message }); }
            return rows;
        }
    }

    // ---------------------------------------------------------------- admin helper
    public static class Admin
    {
        public static bool IsAdmin { get { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); } }
        static string Enc(string s) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(s)); }

        // Runs one named action in a second, elevated copy of this app. Returns false if the user says No.
        public static bool Ask(params string[] parts)
        {
            try
            {
                var psi = new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, "--admin " + string.Join(" ", parts.Select(Enc))) { UseShellExecute = true, Verb = "runas" };
                using (var p = Process.Start(psi)) { p.WaitForExit(); if (p.ExitCode != 0) throw new InvalidOperationException("Windows couldn't make that change."); }
                return true;
            }
            catch (System.ComponentModel.Win32Exception e) { if (e.NativeErrorCode == 1223) return false; throw; }
        }

        public static int Handle(string[] encoded)
        {
            try
            {
                var a = encoded.Select(x => Encoding.UTF8.GetString(Convert.FromBase64String(x))).ToArray();
                if (a.Length == 4 && a[0] == "startup" && (a[3] == "on" || a[3] == "off")) { Startup.Set(a[1], a[2], a[3] == "on"); return 0; }
                if (a.Length == 1 && a[0] == "wintemp") { Cleaner.Clean(Cleaner.Items().First(c => c.Id == "wintemp")); return 0; }
                return 2;
            }
            catch { return 1; }
        }
    }
}
