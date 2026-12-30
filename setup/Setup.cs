using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

[assembly: AssemblyTitle("MacBar Setup")]
[assembly: AssemblyProduct("MacBar")]
[assembly: AssemblyVersion("1.0.1.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace MacBar.Setup
{
    /// <summary>
    /// Installs MacBar for the current user, without administrator rights. A copy of this program stays in the folder as
    /// Uninstall.exe.
    ///   MacBar-Setup.exe [/silent] [/nologin] [/nostart] [/dir "folder"]
    ///   Uninstall.exe    [/silent] [/purge]          /purge also deletes the settings
    /// </summary>
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            bool remove = Has(args, "/uninstall") || Path.GetFileName(Work.Self).StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase);
            int d = Array.FindIndex(args, a => a.Equals("/dir", StringComparison.OrdinalIgnoreCase));
            if (d >= 0 && d + 1 < args.Length) Work.Dir = Path.GetFullPath(args[d + 1]).TrimEnd('\\');
            else if (remove) Work.Dir = Path.GetDirectoryName(Work.Self);

            // Its own folder must be free to be deleted, and its own file can go only after it has ended.
            if (remove) Environment.CurrentDirectory = Environment.SystemDirectory;
            try { return Run(args, remove); } finally { Work.DeleteSelf(); }
        }

        static int Run(string[] args, bool remove)
        {
            if (!Has(args, "/silent")) { new Application().Run(new SetupWindow(remove)); return SetupWindow.Result; }
            try
            {
                if (remove) Work.Uninstall(Has(args, "/purge"));
                else { Work.Install(Work.LoginNow && !Has(args, "/nologin")); if (!Has(args, "/nostart")) Work.Start(); }
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
        }

        static bool Has(string[] a, string s) { return a.Any(x => x.Equals(s, StringComparison.OrdinalIgnoreCase)); }
    }

    static class Work
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\MacBar", ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        // Only files that MacBar or this program made. Anything else in the folder is left alone.
        static readonly string[] Program_ = { "MacBar.exe", "MacBar.exe.config", "MacBar.profile", "MacBar.log", "Uninstall.exe" };

        public static readonly string Self = Assembly.GetExecutingAssembly().Location;
        public static string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\MacBar");
        public static string Exe { get { return Path.Combine(Dir, "MacBar.exe"); } }
        static string Shortcut { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "MacBar.lnk"); } }
        public static bool Installed { get { return File.Exists(Exe); } }

        /// <summary>Why MacBar can't run here, or null.</summary>
        public static string Unsupported()
        {
            if (!Environment.Is64BitOperatingSystem) return "MacBar needs 64-bit Windows 11.";
            int build; int.TryParse(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber", "0") as string, out build);
            return build < 22000 ? "MacBar needs Windows 11." : null;
        }

        public static void Install(bool login)
        {
            string no = Unsupported();
            if (no != null) throw new InvalidOperationException(no);
            Directory.CreateDirectory(Dir);
            Quit(false);   // two copies can't run together, so a copy in another folder closes too
            Extract("MacBar.exe"); Extract("MacBar.exe.config");
            string un = Path.Combine(Dir, "Uninstall.exe");
            if (!Same(un, Self)) File.Copy(Self, un, true);
            MakeShortcut();

            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", "MacBar");
                k.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
                k.SetValue("Publisher", "Sheik152006");
                k.SetValue("URLInfoAbout", "https://github.com/Sheik152006/MacBar");
                k.SetValue("DisplayIcon", Exe);
                k.SetValue("InstallLocation", Dir);
                k.SetValue("UninstallString", "\"" + un + "\"");
                k.SetValue("QuietUninstallString", "\"" + un + "\" /silent");
                k.SetValue("EstimatedSize", (int)((new FileInfo(Exe).Length + new FileInfo(un).Length) / 1024), RegistryValueKind.DWord);
                k.SetValue("NoModify", 1, RegistryValueKind.DWord); k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                if (login) k.SetValue("MacBar", "\"" + Exe + "\"");
                else if (RunsOurs(k)) k.DeleteValue("MacBar", false);
            if (login && SwitchedOff) using (RegistryKey k = Registry.CurrentUser.OpenSubKey(ApprovedKey, true)) k.DeleteValue("MacBar", false);
        }

        /// <summary>Task Manager and Windows Settings switch a start-up app off here and leave its Run entry in place.</summary>
        static bool SwitchedOff
        {
            get { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(ApprovedKey)) { byte[] b = k == null ? null : k.GetValue("MacBar") as byte[]; return b != null && b.Length > 0 && (b[0] & 1) == 1; } }
        }

        /// <summary>What "open at sign-in" should start as: on for a new install, unchanged for an update.</summary>
        public static bool LoginNow
        {
            get { if (!Installed) return true; using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && RunsOurs(k) && !SwitchedOff; }
        }

        public static void Start() { using (Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = true, WorkingDirectory = Dir })) { } }

        public static void Uninstall(bool purge)
        {
            if (!Installed) throw new InvalidOperationException("MacBar isn't in " + Dir + ".");
            Quit(true);
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey)) if (RunsOurs(k)) k.DeleteValue("MacBar", false);
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(UninstallKey))
                if (k != null && Same(k.GetValue("InstallLocation") as string, Dir)) Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
            if (Same(ShortcutTarget(), Exe)) File.Delete(Shortcut);

            selfToo = Same(Path.GetDirectoryName(Self), Dir);
            foreach (string f in Program_) if (!Same(Path.Combine(Dir, f), Self)) Delete(Path.Combine(Dir, f));
            if (purge)
            {
                Delete(Path.Combine(Dir, "MacBar.ini")); Delete(Path.Combine(Dir, "MacBar.ini.tmp"));
                string data = Path.Combine(Dir, "data"), icons = Path.Combine(data, "icons");
                foreach (string f in new[] { "settings.json", "settings.json.bad", "settings.json.tmp", "restore.json", "speed history.csv", "taskbar.state" }) Delete(Path.Combine(data, f));
                if (Directory.Exists(icons)) foreach (string f in Directory.GetFiles(icons, "*.png")) Delete(f);
                foreach (string d in new[] { icons, data }) if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
            }
            if (Directory.Exists(Dir) && !Directory.EnumerateFileSystemEntries(Dir).Any()) Directory.Delete(Dir);
        }

        static bool selfToo;

        /// <summary>
        /// A running program can't delete itself. A hidden command does it a moment later, and removes the folder if it is empty.
        /// The paths travel as variables, so no character in them is read as part of the command.
        /// </summary>
        public static void DeleteSelf()
        {
            if (!selfToo) return;
            ProcessStartInfo p = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                "/d /c for /l %i in (1,1,20) do (del /f /q \"%MB_SELF%\" 2>nul & if exist \"%MB_SELF%\" (ping -n 2 127.0.0.1 >nul) else (rmdir \"%MB_DIR%\" 2>nul & exit))");
            p.UseShellExecute = false; p.CreateNoWindow = true; p.WorkingDirectory = Environment.SystemDirectory;
            p.EnvironmentVariables["MB_SELF"] = Self; p.EnvironmentVariables["MB_DIR"] = Dir;
            using (Process.Start(p)) { }
        }

        // ── Pieces

        /// <summary>Asks MacBar to quit, so it puts back the taskbar and screen colours itself, and waits until it is gone.</summary>
        static void Quit(bool onlyOurs)
        {
            List<string> at = Running();
            if (onlyOurs) at = at.Where(p => Same(p, Exe)).ToList();
            if (at.Count == 0) return;
            using (Process.Start(new ProcessStartInfo(at[0], "--quit") { UseShellExecute = false })) { }
            for (int i = 0; i < 100; i++)
            {
                Thread.Sleep(150);
                if (!Running().Any(p => !onlyOurs || Same(p, Exe))) return;
            }
            throw new InvalidOperationException("MacBar didn't close. Quit it from the logo at the top left, then try again.");
        }

        static List<string> Running()
        {
            List<string> l = new List<string>(); int here;
            using (Process me = Process.GetCurrentProcess()) here = me.SessionId;
            foreach (Process p in Process.GetProcessesByName("MacBar"))
                using (p)
                    try { if (p.SessionId == here) l.Add(p.MainModule.FileName); }
                    catch (System.ComponentModel.Win32Exception) { } catch (InvalidOperationException) { }   // ended meanwhile
            return l;
        }

        static void Extract(string name)
        {
            string to = Path.Combine(Dir, name);
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (s == null) throw new InvalidOperationException("Open MacBar-Setup.exe to install. This copy only uninstalls.");
                for (int i = 0; ; i++)   // a virus scanner may hold the old file for a moment
                    try { using (FileStream f = File.Create(to)) { s.Position = 0; s.CopyTo(f); } return; }
                    catch (IOException) { if (i == 20) throw; Thread.Sleep(150); }
            }
        }

        static void Delete(string f)
        {
            for (int i = 0; File.Exists(f); i++)
                try { File.Delete(f); }
                catch (IOException) { if (i == 20) throw; Thread.Sleep(150); }
                catch (UnauthorizedAccessException) { if (i == 20) throw; Thread.Sleep(150); }
        }

        static bool RunsOurs(RegistryKey k)
        {
            string v = k.GetValue("MacBar") as string;
            return v != null && Same(v.Trim('"'), Exe);
        }

        static bool Same(string a, string b)
        {
            return a != null && b != null && a.Length > 0 && string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        static void MakeShortcut()
        {
            dynamic l = Shell().CreateShortcut(Shortcut);
            l.TargetPath = Exe; l.WorkingDirectory = Dir; l.Description = "Mac-style menu bar, Dock and Control Center"; l.Save();
        }

        static string ShortcutTarget() { return File.Exists(Shortcut) ? (string)Shell().CreateShortcut(Shortcut).TargetPath : null; }
        static dynamic Shell() { return Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")); }
    }

    class SetupWindow : Window
    {
        public static int Result = 2;   // 0 done, 1 failed, 2 cancelled
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int size);

        readonly bool remove, dark; bool busy;
        readonly StackPanel body = new StackPanel();
        readonly Brush fg, dim;

        public SetupWindow(bool uninstall)
        {
            remove = uninstall;
            dark = (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) as int? ?? 1) == 0;
            fg = dark ? Brushes.White : Brushes.Black; dim = new SolidColorBrush(dark ? Color.FromRgb(160, 160, 165) : Color.FromRgb(100, 100, 105));
            Title = remove ? "Uninstall MacBar" : "MacBar Setup"; Width = 440; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; UseLayoutRounding = true;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); FontSize = 14;
            Background = new SolidColorBrush(dark ? Color.FromRgb(30, 30, 32) : Color.FromRgb(246, 246, 248));
            body.Margin = new Thickness(28, 24, 28, 24); Content = body;
            SourceInitialized += delegate { int on = dark ? 1 : 0; DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(this).Handle, 20, ref on, 4); };
            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e) { e.Cancel = busy; };   // never stop halfway
            Ask();
        }

        void Ask()
        {
            string no = remove ? (Work.Installed ? null : "MacBar isn't in this folder.") : Work.Unsupported();
            if (no != null) { Show(Title, no, null); return; }
            CheckBox box = new CheckBox(); box.Foreground = fg; box.Margin = new Thickness(0, 0, 0, 22); box.VerticalContentAlignment = VerticalAlignment.Center;
            box.Content = remove ? "Also delete my settings" : "Open MacBar when I sign in"; box.IsChecked = !remove && Work.LoginNow;
            string go = remove ? "Uninstall" : Work.Installed ? "Update" : "Install";
            Show(remove ? "Uninstall MacBar?" : Work.Installed ? "Update MacBar" : "Install MacBar",
                remove ? "The Windows taskbar comes back." : "A Mac-style menu bar, Dock and Control Center. It hides the Windows taskbar while it runs; you can change that in Settings.",
                box, Button(go, true, delegate { Run(box.IsChecked == true); }), Button("Cancel", false, Close));
        }

        async void Run(bool ticked)
        {
            Show(remove ? "Uninstalling…" : "Installing…", "This takes a few seconds.", null);
            string error = null; busy = true;
            try { await Task.Run(delegate { if (remove) Work.Uninstall(ticked); else { Work.Install(ticked); Work.Start(); } }); }
            catch (Exception e) { error = e.Message; }
            busy = false; Result = error == null ? 0 : 1;
            if (error != null) Show(remove ? "Couldn't uninstall MacBar" : "Couldn't install MacBar", error, null, Button("Try Again", true, Ask), Button("Close", false, Close));
            else if (remove) Show("MacBar is uninstalled", ticked ? "Your settings were deleted too." : "Your settings were kept in " + Work.Dir + ".", null, Button("Done", true, Close));
            else Show("MacBar is running", "Its settings are under the logo at the top left.", null, Button("Done", true, Close));
        }

        void Show(string title, string text, UIElement extra, params Button[] buttons)
        {
            body.Children.Clear();
            TextBlock t = new TextBlock(); t.Text = title; t.FontSize = 20; t.FontWeight = FontWeights.SemiBold; t.Foreground = fg; body.Children.Add(t);
            TextBlock s = new TextBlock(); s.Text = text; s.Foreground = dim; s.TextWrapping = TextWrapping.Wrap; s.Margin = new Thickness(0, 6, 0, 20); body.Children.Add(s);
            if (extra != null) body.Children.Add(extra);
            StackPanel row = new StackPanel(); row.Orientation = Orientation.Horizontal; row.HorizontalAlignment = HorizontalAlignment.Right;
            foreach (Button b in buttons.Reverse()) row.Children.Add(b);
            body.Children.Add(row);
        }

        Button Button(string text, bool main, Action a)
        {
            Button b = new Button(); b.Content = text; b.MinWidth = 96; b.Height = 32; b.Margin = new Thickness(10, 0, 0, 0); b.Padding = new Thickness(14, 0, 14, 0);
            b.IsDefault = main; b.IsCancel = !main; b.Click += delegate { a(); };
            return b;
        }
    }
}
