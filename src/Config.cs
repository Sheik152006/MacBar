using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using Microsoft.Win32;

namespace MacBar
{
    /// <summary>Settings. Every public static field is persisted to MacBar.ini by name.</summary>
    static class Cfg
    {
        // General
        public static string Theme = "Auto";          // Auto | Light | Dark
        public static string Accent = "#0A84FF";
        public static int BarHeight = 30;
        public static bool ReplaceTaskbar = true;      // hide the Windows taskbar while MacBar runs
        // Menu bar items
        public static bool AppMenus = true;
        public static bool ShowCpu = false;
        public static bool ShowMemory = false;
        public static bool ShowNetSpeed = false;
        public static bool ShowBattery = true;
        public static bool BatteryPercent = true;
        public static bool ShowWifi = true;
        public static bool ShowVolume = true;
        public static bool ShowSearch = true;
        public static bool ShowTray = true;
        // Dock
        public static bool Dock = true;
        public static int DockSize = 40;
        public static bool DockMagnify = true;
        public static string DockHide = "Covered";     // Covered (when a window needs the space) | Always | Never
        public static bool DockDownloads = true;
        public static bool DockBin = true;
        public static string DockApps = "";           // kept apps, id|name|target|arguments separated by tabs
        // Display tuning
        public static bool DisplayOn = false;         // MacBar runs the picture modes itself
        public static string DisplayFolder = "";
        public static bool ShowPrivacy = true;       // camera, microphone and location marks
        // Clock
        public static bool Clock24 = false;
        public static bool ClockSeconds = false;
        public static bool ClockDate = true;
        // Dynamic Island
        public static bool Island = true;
        public static bool IslandHover = true;
        public static bool IslandHideIdle = false;
        public static bool IslandVolume = true;
        public static bool IslandTrack = true;
        public static bool IslandBattery = true;
        public static bool IslandPrivacy = true;
        public static bool Visualizer = true;
        // Music
        public static string MusicFolder = "";
        // Performance
        public static string LowPower = "Auto";       // Auto (on battery) | On | Off
        public static bool Animations = true;

        public static event Action Changed;

        static string path;

        public static string FilePath
        {
            get
            {
                if (path != null) return path;
                string local = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "MacBar.ini");
                try { using (new FileStream(local, FileMode.OpenOrCreate, FileAccess.ReadWrite)) { } path = local; }
                catch
                {
                    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MacBar");
                    Directory.CreateDirectory(dir);
                    path = Path.Combine(dir, "MacBar.ini");
                }
                return path;
            }
        }

        static FieldInfo[] Fields { get { return typeof(Cfg).GetFields(BindingFlags.Public | BindingFlags.Static); } }

        public static void Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int i = line.IndexOf('=');
                    if (i < 1) continue;
                    FieldInfo f = typeof(Cfg).GetField(line.Substring(0, i).Trim(), BindingFlags.Public | BindingFlags.Static);
                    if (f == null) continue;
                    try { f.SetValue(null, Convert.ChangeType(line.Substring(i + 1).Trim(), f.FieldType, CultureInfo.InvariantCulture)); }
                    catch (Exception) { }   // a hand-edited bad value keeps its default
                }
                BarHeight = Math.Max(24, Math.Min(44, BarHeight)); DockSize = Math.Max(28, Math.Min(64, DockSize));
            }
            catch (Exception e) { App.Log(e); }
        }

        /// <summary>Persist without rebuilding the bar.</summary>
        public static void Save()
        {
            try
            {
                StringBuilder s = new StringBuilder();
                foreach (FieldInfo f in Fields)
                    s.AppendLine(f.Name + "=" + Convert.ToString(f.GetValue(null), CultureInfo.InvariantCulture));
                // Written beside the old file and then swapped, so a power cut never leaves half a file.
                string temp = FilePath + ".tmp"; File.WriteAllText(temp, s.ToString());
                try { File.Replace(temp, FilePath, null); }
                catch (IOException) { File.Copy(temp, FilePath, true); File.Delete(temp); }
            }
            catch (Exception e) { App.Log(e); }
        }

        /// <summary>Persist and apply immediately.</summary>
        public static void Commit() { Save(); if (Changed != null) Changed(); }

        public static bool LowPowerNow
        {
            get { return LowPower == "On" || (LowPower == "Auto" && Battery.Present && !Battery.Plugged); }
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

        /// <summary>Task Manager and Windows Settings switch a start-up app off here and leave its Run entry in place.</summary>
        static bool SwitchedOff
        {
            get { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(ApprovedKey)) { byte[] b = k == null ? null : k.GetValue("MacBar") as byte[]; return b != null && b.Length > 0 && (b[0] & 1) == 1; } }
        }

        public static bool LaunchAtLogin
        {
            get { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("MacBar") != null && !SwitchedOff; }
            set
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                    if (value) k.SetValue("MacBar", "\"" + Assembly.GetExecutingAssembly().Location + "\"");
                    else k.DeleteValue("MacBar", false);
                if (value && SwitchedOff) using (RegistryKey k = Registry.CurrentUser.OpenSubKey(ApprovedKey, true)) k.DeleteValue("MacBar", false);
            }
        }

        const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

        static int Pers(string name, int def)
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Personalize))
            {
                object v = k == null ? null : k.GetValue(name);
                return v is int ? (int)v : def;
            }
        }

        public static bool WindowsDark
        {
            get { return Pers("AppsUseLightTheme", 1) == 0; }
            set
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Personalize))
                {
                    k.SetValue("AppsUseLightTheme", value ? 0 : 1, RegistryValueKind.DWord);
                    k.SetValue("SystemUsesLightTheme", value ? 0 : 1, RegistryValueKind.DWord);
                }
                // Broadcasting can block on slow windows, so keep it off the UI thread.
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    IntPtr r;
                    N.SendMessageTimeout(new IntPtr(0xffff), 0x1A, IntPtr.Zero, "ImmersiveColorSet", 2, 200, out r);
                });
            }
        }
    }
}
