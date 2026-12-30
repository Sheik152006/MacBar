using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MacBar
{
    /// <summary>Icons, names and identities from the Windows shell.</summary>
    static class Shell
    {
        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr bmp); }
        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IItem
        {
            void BindToHandler(IntPtr bc, ref Guid id, ref Guid riid, out IntPtr o);
            void GetParent(out IItem p);
            [PreserveSig] int GetDisplayName(uint form, out IntPtr name);
        }
        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IStore { [PreserveSig] int GetCount(out uint c); [PreserveSig] int GetAt(uint i, out PKEY k); [PreserveSig] int GetValue(ref PKEY k, [Out] PropVariant v); }
        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ILink
        {
            [PreserveSig] int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n, IntPtr fd, uint f);
            void GetIDList(out IntPtr p); void SetIDList(IntPtr p); void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n); void SetDescription(string s);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n); void SetWorkingDirectory(string s);
            [PreserveSig] int GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n);
        }
        [ComImport, Guid("0000010b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFile { void GetClassID(out Guid g); [PreserveSig] int IsDirty(); void Load([MarshalAs(UnmanagedType.LPWStr)] string f, int mode); }
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class LinkObject { }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int W, H; }
        [StructLayout(LayoutKind.Sequential)] struct PKEY { public Guid Id; public int Pid; }
        [StructLayout(LayoutKind.Sequential)] class PropVariant { public ushort Vt; public ushort A, B, C; public IntPtr P, Q; }
        [StructLayout(LayoutKind.Sequential)] struct BITMAPINFO { public int Size, W, H; public short Planes, Bits; public int Comp, Img, Xp, Yp, Used, Imp, C0; }
        [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int Type, W, H, Stride; public short Planes, Bits; public IntPtr Data; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string n, IntPtr bc, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object o);
        [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr h, ref Guid iid, out IStore s);
        [DllImport("ole32.dll")] static extern int PropVariantClear([In, Out] PropVariant v);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr p, ref int n, StringBuilder s);
        [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int n, out BITMAP b);
        [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bmp, int start, int lines, byte[] bits, ref BITMAPINFO bi, int use);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [StructLayout(LayoutKind.Sequential)] struct BININFO { public int Size; public long Bytes, Items; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string root, ref BININFO i);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr h, string root, int flags);

        static PKEY AppId { get { PKEY k = new PKEY(); k.Id = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"); k.Pid = 5; return k; } }

        static string ReadId(IStore s)
        {
            PropVariant v = new PropVariant(); PKEY k = AppId;
            try { return s.GetValue(ref k, v) == 0 && v.Vt == 31 ? Marshal.PtrToStringUni(v.P) ?? "" : ""; }
            finally { PropVariantClear(v); }
        }

        /// <summary>The identity the Windows taskbar groups by.</summary>
        public static string AppIdOf(IntPtr h)
        {
            Guid iid = typeof(IStore).GUID; IStore s;
            if (SHGetPropertyStoreForWindow(h, ref iid, out s) == 0 && s != null)
                try { string id = ReadId(s); if (id.Length > 0) return id; } finally { Marshal.ReleaseComObject(s); }
            uint pid; N.GetWindowThreadProcessId(h, out pid);
            IntPtr p = N.OpenProcess(0x1000, false, pid);
            if (p == IntPtr.Zero) return "";
            try { int n = 260; StringBuilder b = new StringBuilder(n); return GetApplicationUserModelId(p, ref n, b) == 0 ? b.ToString() : ""; }
            finally { N.CloseHandle(p); }
        }

        /// <summary>target, arguments, app identity of a shortcut.</summary>
        public static string[] ReadLink(string file)
        {
            object o = new LinkObject();
            try
            {
                ((IFile)o).Load(file, 0);
                StringBuilder t = new StringBuilder(1024), a = new StringBuilder(1024);
                ((ILink)o).GetPath(t, 1024, IntPtr.Zero, 0); ((ILink)o).GetArguments(a, 1024);
                return new[] { t.ToString(), a.ToString(), ReadId((IStore)o) };
            }
            finally { Marshal.ReleaseComObject(o); }
        }

        static object Item(string name, Type t) { Guid iid = t.GUID; object o; return SHCreateItemFromParsingName(name, IntPtr.Zero, ref iid, out o) == 0 ? o : null; }

        public static string NameOf(string parsing)
        {
            IItem i = Item(parsing, typeof(IItem)) as IItem; IntPtr p;
            if (i == null || i.GetDisplayName(0, out p) != 0) return null;
            string s = Marshal.PtrToStringUni(p); Marshal.FreeCoTaskMem(p); Marshal.ReleaseComObject(i);
            return s;
        }

        /// <summary>The full-quality icon with its alpha channel, or null. Safe to call from a background thread.</summary>
        public static BitmapSource IconOf(string parsing, int px)
        {
            IImageFactory f = Item(parsing, typeof(IImageFactory)) as IImageFactory; IntPtr bmp;
            if (f == null) return null;
            SIZE z = new SIZE(); z.W = z.H = px;
            int hr = f.GetImage(z, 4, out bmp); Marshal.ReleaseComObject(f);   // 4 = icon, never a thumbnail
            if (hr != 0 || bmp == IntPtr.Zero) return null;
            IntPtr dc = GetDC(IntPtr.Zero);
            try
            {
                BITMAP b; GetObject(bmp, Marshal.SizeOf(typeof(BITMAP)), out b);
                BITMAPINFO bi = new BITMAPINFO(); bi.Size = 40; bi.W = b.W; bi.H = -b.H; bi.Planes = 1; bi.Bits = 32;
                byte[] d = new byte[b.W * b.H * 4];
                if (GetDIBits(dc, bmp, 0, b.H, d, ref bi, 0) == 0) return null;
                BitmapSource s = BitmapSource.Create(b.W, b.H, 96, 96, PixelFormats.Pbgra32, null, d, b.W * 4); s.Freeze();
                return s;
            }
            finally { ReleaseDC(IntPtr.Zero, dc); DeleteObject(bmp); }
        }

        public static long BinCount() { BININFO i = new BININFO(); i.Size = Marshal.SizeOf(i); return SHQueryRecycleBin(null, ref i) == 0 ? i.Items : 0; }
        public static void EmptyBin() { SHEmptyRecycleBin(IntPtr.Zero, null, 1); }   // the user already confirmed in the menu
    }

    /// <summary>One Dock icon: a kept app, a running app, or one of the fixed items.</summary>
    class DockItem
    {
        public string Kind = "app", Id = "", Name = "", Target = "", Args = "";   // Kind: app, start, downloads, bin, sep
        public bool Kept, Active, Attention, ById;   // ById: opened and drawn by its app identity, because its program file alone would open something else (web apps)
        public DateTime Launched;
        public List<IntPtr> Wins = new List<IntPtr>();
        // view
        public Image Img; public FrameworkElement Face; public Border Dot; public Hit View; public double X, Scale = 1, Bounce, Width;
        public DateTime BounceFrom; public bool Bouncing;
        public bool Packaged { get { return Id.IndexOf('!') > 0; } }
        /// <summary>What the shell knows this app as, for its icon and name.</summary>
        public string Parsing { get { return Kind == "bin" ? "shell:RecycleBinFolder" : Kind == "downloads" ? "shell:Downloads" : Target.Length > 0 && !Packaged && !ById ? Target : "shell:AppsFolder\\" + Id; } }
    }

    /// <summary>Accessible, clickable area of one icon.</summary>
    class Hit : Btn
    {
        public readonly DockItem Item;
        // Not fully transparent: Windows sends clicks on fully transparent pixels to whatever is behind the Dock.
        static readonly Brush solid = T.B(1, 0, 0, 0);
        public Hit(DockItem i) : base(null, 0, null) { Item = i; Hover = solid; SetNormal(i.Kind == "sep" ? Brushes.Transparent : solid); Label = i.Name; RenderTransform = new MatrixTransform(); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { }   // the Dock handles clicks and drags itself
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { }
    }

    class DockWindow : Bare
    {
        const double Big = 1.55, Label_ = 34;
        const int WM_APPBAR = 0x8002;
        readonly Canvas root = new Canvas();
        readonly Border bar = new Border(), tip = new Border(), edge = new Border(), skirt = new Border();   // skirt: the gap under the Dock, so a click there still counts
        readonly TextBlock tipText = U.Text("", 12.5, T.Fg);
        readonly DispatcherTimer refresh = new DispatcherTimer(DispatcherPriority.Background), hide = new DispatcherTimer(), rise = new DispatcherTimer(), move = new DispatcherTimer(DispatcherPriority.Background);
        readonly Dictionary<string, BitmapSource> icons = new Dictionary<string, BitmapSource>();
        readonly Dictionary<IntPtr, string[]> known = new Dictionary<IntPtr, string[]>();   // window → app id, path
        List<DockItem> items = new List<DockItem>(), kept = new List<DockItem>();
        N.WinEventProc cloakProc; IntPtr cloakHook; int shellMsg; bool docked, away, built, loaded;
        double mag, slide, mouseX = -1; bool inside, ticking; DockItem hot;
        DockItem press, drag, clicked; Point pressAt; int pressTime, dragFrom, clickTime;
        TimeSpan last;

        public DockWindow()
        {
            AllowsTransparency = true;   // only for the round corners and the space icons grow into; the Dock itself is solid
            Title = "MacBar Dock"; Content = root; ShowInTaskbar = false;
            bar.SnapsToDevicePixels = true; tip.Child = tipText; tip.Visibility = Visibility.Collapsed; tip.IsHitTestVisible = false; tip.Padding = new Thickness(10, 4, 10, 5);
            edge.Background = T.B(1, 0, 0, 0); edge.Height = 1; edge.Visibility = Visibility.Collapsed; skirt.Background = edge.Background; skirt.Height = Gap;
            refresh.Interval = TimeSpan.FromMilliseconds(70); refresh.Tick += delegate { refresh.Stop(); Update(); };
            hide.Interval = TimeSpan.FromMilliseconds(450); hide.Tick += delegate { hide.Stop(); if (WantAway && !inside && drag == null && Pop.Id != "dock") { away = true; Wake(); } };
            // A short rest at the edge raises it, so sweeping past a scroll bar or button does not.
            rise.Interval = TimeSpan.FromMilliseconds(130); rise.Tick += delegate { Rise(); };
            move.Interval = TimeSpan.FromMilliseconds(90); move.Tick += delegate { move.Stop(); Settle(); };
            root.MouseMove += delegate(object s, MouseEventArgs e) { Move(e.GetPosition(root)); };
            root.MouseLeave += delegate { Leave(); };
            edge.MouseEnter += delegate { if (away) rise.Start(); }; edge.MouseLeave += delegate { rise.Stop(); };
            root.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { pressAt = e.GetPosition(root); press = At(pressAt); pressTime = Environment.TickCount; if (away) Rise(); if (press != null) root.CaptureMouse(); };
            root.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { Release(e.GetPosition(root)); };
            root.LostMouseCapture += delegate { bool had = drag != null; press = drag = null; if (had) { Refresh(); Wake(); } };
            root.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) { DockItem i = At(e.GetPosition(root)); if (i != null) ShowMenu(i); };
            root.MouseDown += delegate(object s, MouseButtonEventArgs e) { DockItem i = At(e.GetPosition(root)); if (e.ChangedButton == MouseButton.Middle && i != null && i.Kind == "app") Launch(i); };
            Pop.Changed += delegate { Settle(); };
        }

        void Rise()
        {
            rise.Stop(); if (!away) return;
            hide.Stop(); away = false; inside = true; mouseX = Mouse.GetPosition(root).X; if (Cfg.DockBin) RefreshBin(); Wake();
        }

        // ── Size and place

        double S { get { return Cfg.DockSize; } }
        double Slot { get { return S + 10; } }
        double BarH { get { return S + 18; } }
        const double Gap = 6;
        double Reserve { get { return BarH + Gap + 3; } }
        /// <summary>Height it covers right now, for panels that should stay clear of it.</summary>
        public double Space { get { return away ? 0 : Reserve; } }
        public double BarTop { get { return Top + Height - BarH - Gap; } }

        public void Apply()
        {
            if (!Cfg.Dock) { if (docked) Undock(); if (H != IntPtr.Zero) Hide(); return; }
            bar.Background = tip.Background = new SolidColorBrush(T.DockTint); bar.CornerRadius = new CornerRadius(BarH * 0.3); tip.CornerRadius = new CornerRadius(8);
            bar.BorderBrush = tip.BorderBrush = T.Dark ? T.B(255, 62, 62, 68) : T.B(255, 206, 206, 212); bar.BorderThickness = tip.BorderThickness = new Thickness(1); tipText.Foreground = T.Fg;
            Height = BarH + Gap + S * (Big - 1) + Label_; Top = N.ScreenH - Height;
            edge.Visibility = Cfg.DockHide == "Never" ? Visibility.Collapsed : Visibility.Visible; Canvas.SetTop(edge, Height - 1);
            if (WantAway) { away = true; slide = 1; }
            if (!loaded) { loaded = true; LoadKept(); }
            built = false;
            if (!IsVisible) Show();
            Redock(); Update();
        }

        public void Redock()
        {
            if (!Cfg.Dock || H == IntPtr.Zero) return;
            if (Cfg.DockHide != "Never")
            {
                // Floats over windows and takes no screen space. Only a Dock that never hides reserves its strip.
                Undock();
                Top = (Cfg.ReplaceTaskbar ? N.ScreenH : N.WorkBottom) - Height;
                N.SetWindowPos(H, N.TOPMOST, 0, 0, 0, 0, N.SWP_NOMOVE | N.SWP_NOSIZE | N.SWP_NOACTIVATE);
                return;
            }
            N.APPBARDATA d = Abd();
            N.SHAppBarMessage(0, ref d); docked = true;
            double s = Scale; int h = N.GetSystemMetrics(1);
            d.rc.L = 0; d.rc.R = N.GetSystemMetrics(0); d.rc.B = h; d.rc.T = h - (int)Math.Round(Reserve * s);
            N.SHAppBarMessage(2, ref d); bottom = d.rc.B; d.rc.T = d.rc.B - (int)Math.Round(Reserve * s); N.SHAppBarMessage(3, ref d);
            Top = bottom / s - Height;   // above the Windows taskbar when that is kept
            N.SetWindowPos(H, N.TOPMOST, 0, 0, 0, 0, N.SWP_NOMOVE | N.SWP_NOSIZE | N.SWP_NOACTIVATE);
        }

        N.APPBARDATA Abd() { N.APPBARDATA d = new N.APPBARDATA(); d.cbSize = Marshal.SizeOf(d); d.hWnd = H; d.uCallbackMessage = WM_APPBAR; d.uEdge = 3; return d; }

        int bottom;
        /// <summary>Another bar appeared or left. Moves only if this one's place really changed.</summary>
        void Moved()
        {
            if (!docked || Taskbar.Peeking) return;
            double s = Scale; int h = N.GetSystemMetrics(1);
            N.APPBARDATA d = Abd(); d.rc.R = N.GetSystemMetrics(0); d.rc.B = h; d.rc.T = h - (int)Math.Round(Reserve * s);
            N.SHAppBarMessage(2, ref d); if (d.rc.B != bottom) Redock();
        }

        // ── Making way for windows

        bool WantAway { get { return Cfg.DockHide == "Always" || Cfg.DockHide == "Covered" && covered; } }
        bool covered; List<IntPtr> open = new List<IntPtr>();
        N.WinEventProc moveProc; IntPtr moveHook, followed;

        /// <summary>Slides the Dock away when a window needs its place, and back when the place is free.</summary>
        void Settle()
        {
            covered = Cfg.DockHide == "Covered" && Covered();
            if (!WantAway) { hide.Stop(); if (away) { away = false; Wake(); } }
            else if (!away && !inside && !hide.IsEnabled) hide.Start();
        }

        bool Covered()
        {
            double s = Scale, w = items.Sum(i => i.Width) + 14, x = Left + (Width - w) / 2;
            int l = (int)(x * s), r = (int)((x + w) * s), t = (int)(BarTop * s);
            foreach (IntPtr h in open)
            {
                N.RECT b;
                if (!N.IsWindowVisible(h) || N.IsIconic(h) || N.DwmGetWindowAttribute(h, 9, out b, 16) != 0) continue;
                if (b.L < r && b.R > l && b.B > t + 2 && b.T < (Top + Height) * s) return true;
            }
            return false;
        }

        /// <summary>Hears moves and resizes of the front window only, so other apps cause no work here.</summary>
        void Follow(IntPtr h)
        {
            if (h == followed) return;
            followed = h; if (moveHook != IntPtr.Zero) { N.UnhookWinEvent(moveHook); moveHook = IntPtr.Zero; }
            if (h == IntPtr.Zero || Cfg.DockHide != "Covered") { followed = IntPtr.Zero; return; }
            uint pid, tid = N.GetWindowThreadProcessId(h, out pid);
            if (moveProc == null) moveProc = delegate(IntPtr k, uint ev, IntPtr w, int obj, int child, uint th, uint t) { if (obj == 0 && w == followed && !move.IsEnabled) move.Start(); };
            moveHook = N.SetWinEventHook(0x800B, 0x800B, IntPtr.Zero, moveProc, pid, tid, 0);
        }

        public void Undock() { if (!docked) return; docked = false; N.APPBARDATA d = Abd(); N.SHAppBarMessage(1, ref d); }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            // The same low-traffic messages the Windows taskbar uses, so nothing is polled.
            shellMsg = N.RegisterWindowMessage("SHELLHOOK"); N.RegisterShellHookWindow(H);
            cloakProc = delegate(IntPtr k, uint ev, IntPtr h, int obj, int child, uint th, uint t) { if (obj == 0) Refresh(); };
            cloakHook = N.SetWinEventHook(0x8017, 0x8018, IntPtr.Zero, cloakProc, 0, 0, 2);   // Store apps hide by cloaking
        }

        protected override IntPtr Wnd(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == shellMsg && msg != 0)
            {
                int code = w.ToInt32();
                if (code == 0x8006) { foreach (DockItem i in items) if (i.Wins.Contains(l) && !i.Active) { i.Attention = true; Bounce(i); Marks(i); } }
                else if (code == 2) { known.Remove(l); Refresh(); }
                else if (code == 6) { if (!open.Contains(l)) Refresh(); }   // got its title only after it opened
                else if (code == 1 || code == 4 || code == 0x8004 || code == 13) { known.Remove(l); Refresh(); }   // an app may name itself only after its window opens
            }
            else if (msg == WM_APPBAR && w.ToInt32() == 1) Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Moved));
            else if (msg == 0x7E || msg == 0x2E0) Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Apply));
            return base.Wnd(h, msg, w, l, ref handled);
        }

        // ── What is in the Dock

        void LoadKept()
        {
            kept.Clear();
            if (Cfg.DockApps.Length > 0)
            {
                foreach (string e in Cfg.DockApps.Split('|'))
                {
                    string[] f = e.Split('<'); if (f.Length < 4) continue;
                    DockItem i = new DockItem(); i.Id = f[0]; i.Name = f[1]; i.Target = f[2]; i.Args = f[3].Replace('\u0001', '|').Replace('\u0002', '<'); i.ById = f.Length > 4 && f[4] == "id"; i.Kept = true; kept.Add(i);
                }
                return;
            }
            // First run: start with what is pinned to the Windows taskbar.
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
            if (Directory.Exists(dir))
                foreach (string f in Directory.GetFiles(dir, "*.lnk"))
                    try
                    {
                        string[] l = Shell.ReadLink(f); DockItem i = new DockItem(); i.Name = Path.GetFileNameWithoutExtension(f); i.Target = l[0]; i.Args = l[1]; i.Id = l[2]; i.Kept = true;
                        if (i.Name == "File Explorer" || i.Id == "Microsoft.Windows.Explorer") { i.Name = "File Explorer"; i.Id = "Microsoft.Windows.Explorer"; i.Target = Explorer; i.Args = ""; kept.Insert(0, i); }
                        else if (i.Target.Length > 0 || i.Id.Length > 0) kept.Add(i);
                    }
                    catch (Exception e) { App.Log(e); }   // a damaged shortcut: leave it out
            if (!kept.Any(i => i.Id == "Microsoft.Windows.Explorer")) { DockItem i = new DockItem(); i.Name = "File Explorer"; i.Id = "Microsoft.Windows.Explorer"; i.Target = Explorer; i.Kept = true; kept.Insert(0, i); }
            SaveKept();
        }
        static string Explorer { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"); } }
        /// <summary>"-" means the user removed every app, as opposed to a first run.</summary>
        void SaveKept() { Cfg.DockApps = kept.Count == 0 ? "-" : string.Join("|", kept.Select(i => i.Id + "<" + i.Name + "<" + i.Target + "<" + i.Args.Replace('|', '\u0001').Replace('<', '\u0002') + (i.ById ? "<id" : ""))); Cfg.Save(); }

        static bool IsAppWindow(IntPtr h)
        {
            if (!N.IsWindowVisible(h)) return false;
            int ex = N.GetWindowLong(h, -20); bool app = (ex & 0x40000) != 0;
            if (!app && ((ex & 0x80) != 0 || (ex & 0x8000000) != 0 || N.GetWindow(h, 4) != IntPtr.Zero)) return false;
            int cloaked; if (N.DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return false;
            if (N.TitleOf(h).Length == 0) return false;
            string c = N.ClassOf(h);
            return c != "Progman" && c != "WorkerW" && c != "Windows.UI.Core.CoreWindow";
        }

        public void Refresh() { if (Cfg.Dock && !refresh.IsEnabled) refresh.Start(); }

        void Update()
        {
            if (!Cfg.Dock || drag != null) return;
            List<IntPtr> wins = new List<IntPtr>();
            N.EnumWindows(delegate(IntPtr h, IntPtr l) { if (IsAppWindow(h)) wins.Add(h); return true; }, IntPtr.Zero);   // front to back
            IntPtr fg = N.RootOf(N.GetForegroundWindow());   // with one of its dialogs in front, an app counts as in front
            List<DockItem> running = items.Where(i => i.Kind == "app" && !i.Kept).ToList();
            foreach (DockItem i in kept.Concat(running)) { i.Wins.Clear(); i.Active = false; }
            foreach (IntPtr h in wins)
            {
                string[] k;
                if (!known.TryGetValue(h, out k)) known[h] = k = new[] { Shell.AppIdOf(h), N.PathOf(h) };
                string id = k[0], path = k[1];
                DockItem o = kept.Concat(running).FirstOrDefault(i => id.Length > 0 && string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase))
                    ?? kept.Concat(running).FirstOrDefault(i => path.Length > 0 && string.Equals(i.Target, path, StringComparison.OrdinalIgnoreCase) && (id.Length == 0 || i.Id.Length == 0));
                if (o == null) { o = new DockItem(); o.Id = id; o.Target = path; o.Name = NameFor(o, h); running.Add(o); }
                o.Wins.Add(h); if (h == fg) { o.Active = true; o.Attention = false; }
            }
            running.RemoveAll(i => i.Wins.Count == 0);
            foreach (IntPtr dead in known.Keys.Where(h => !N.IsWindow(h)).ToList()) known.Remove(dead);

            List<DockItem> next = new List<DockItem>();
            next.Add(Fixed("start", "Start"));
            next.AddRange(kept); next.AddRange(running);
            if (Cfg.DockDownloads || Cfg.DockBin) next.Add(Fixed("sep", ""));
            if (Cfg.DockDownloads) next.Add(Fixed("downloads", "Downloads"));
            if (Cfg.DockBin) next.Add(Fixed("bin", "Recycle Bin"));
            bool same = built && next.SequenceEqual(items);
            items = next;
            if (!same) Build();
            foreach (DockItem i in items) { if (i.Bouncing && i.Wins.Count > 0 && !i.Attention) i.Bouncing = false; Marks(i); }
            open = wins; Follow(fg); Settle();
        }

        DockItem Fixed(string kind, string name)
        {
            DockItem i = items.FirstOrDefault(x => x.Kind == kind);
            if (i == null) { i = new DockItem(); i.Kind = kind; i.Name = name; }
            return i;
        }

        static string NameFor(DockItem i, IntPtr h)
        {
            string n = i.Id.Length > 0 ? Shell.NameOf("shell:AppsFolder\\" + i.Id) : null;
            i.ById = !string.IsNullOrEmpty(n) && !i.Packaged;
            if (string.IsNullOrEmpty(n) && i.Target.Length > 0)
                try { n = FileVersionInfo.GetVersionInfo(i.Target).FileDescription; } catch (FileNotFoundException) { }
            if (string.IsNullOrWhiteSpace(n)) n = i.Target.Length > 0 ? Path.GetFileNameWithoutExtension(i.Target) : N.TitleOf(h);
            return n.Replace('|', ' ').Replace('<', ' ').Trim();
        }

        // ── Drawing. Positions change through render transforms, so a hover frame does no layout.

        void Build()
        {
            built = true;
            root.Children.Clear(); root.Children.Add(bar); root.Children.Add(skirt);
            foreach (DockItem i in items)
            {
                i.Width = i.Kind == "sep" ? 13 : Slot;
                if (i.View == null) Create(i);
                i.Img = i.Face as Image;
                if (i.Img != null) { i.Img.Width = i.Img.Height = S; Load(i); } else if (i.Kind == "start") i.Face.Width = i.Face.Height = S; else if (i.Kind == "sep") { i.Face.Height = S * 0.8; ((Border)i.Face).Background = T.Line; }
                i.View.Width = i.Width; i.View.Height = BarH; i.View.Label = i.Name;
                if (i.Face != null) root.Children.Add(i.Face); if (i.Dot != null) root.Children.Add(i.Dot);
                root.Children.Add(i.View);
            }
            root.Children.Add(tip); root.Children.Add(edge);
            // No wider than the grown Dock and its labels need: every hover frame redraws this window.
            double screen = N.ScreenW, need = Math.Min(screen, Math.Ceiling(items.Sum(i => i.Width) + 14 + S * (Big - 1) * 5 + 120));
            Width = need; Left = Math.Round((screen - need) / 2);
            edge.Width = need;
            Place();
        }

        void Create(DockItem i)
        {
            if (i.Kind == "sep") { Border b = new Border(); b.Width = 1; i.Face = b; }
            else if (i.Kind == "start") i.Face = new StartIcon();
            else
            {
                Image m = new Image(); m.Stretch = Stretch.Uniform; RenderOptions.SetBitmapScalingMode(m, BitmapScalingMode.Linear); i.Face = m;
            }
            i.Face.RenderTransform = new MatrixTransform();
            if (i.Kind == "app") { i.Dot = new Border(); i.Dot.Height = 4; i.Dot.CornerRadius = new CornerRadius(2); i.Dot.IsHitTestVisible = false; i.Dot.RenderTransform = new TranslateTransform(); }
            i.View = new Hit(i); DockItem me = i; if (i.Kind == "sep") AutomationProperties.SetName(i.View, "Separator"); i.View.Click += delegate { Activate(me); };   // reached by screen readers
        }

        /// <summary>The shell can take seconds to hand over an icon after sign-in, so finished ones are kept for a week.</summary>
        static BitmapSource Fetch(string key, string exe, string id, int px, string file, bool bin)
        {
            try
            {
                if (!bin && File.Exists(file) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(file)).TotalDays < 7)
                    using (FileStream f = File.OpenRead(file)) { BitmapFrame c = BitmapFrame.Create(f, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad); c.Freeze(); return c; }
            }
            catch (Exception) { }   // damaged or just being written: ask the shell
            BitmapSource b = Shell.IconOf(key, px) ?? (exe.Length > 0 ? Shell.IconOf(exe, px) : null) ?? Shell.IconOf("shell:AppsFolder\\" + id, px);
            if (b == null || bin) return b;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                PngBitmapEncoder p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(b));
                string part = file + "." + Guid.NewGuid().ToString("N"); using (FileStream f = File.Create(part)) p.Save(f);
                try { File.Delete(file); File.Move(part, file); } catch (IOException) { File.Delete(part); }   // another request for the same icon was quicker
            }
            catch (Exception e) { App.Log(e); }   // no room or no access: works without the cache
            return b;
        }
        /// <summary>Changes when an app is updated, so its new icon is picked up.</summary>
        static string Stamp(string exe) { return exe.Length > 0 && File.Exists(exe) ? File.GetLastWriteTimeUtc(exe).Ticks.ToString() : ""; }
        static uint Hash(string s) { uint h = 2166136261; foreach (char c in s.ToLowerInvariant()) h = unchecked((h ^ c) * 16777619); return h; }

        int IconPx { get { return (int)Math.Round(S * Big * Scale); } }

        async void Load(DockItem i)
        {
            string key = i.Parsing; BitmapSource b; int px = IconPx;
            if (i.Kind != "bin" && icons.TryGetValue(key + px, out b)) { i.Img.Source = b; return; }
            Image img = i.Img; string exe = i.Target;
            string id = i.Id, file = Path.Combine(Data.Dir, "icons", string.Format("{0:x8}-{1}.png", Hash(key + id + Stamp(exe)), px)); bool bin = i.Kind == "bin";
            b = await Task.Run(delegate { return Fetch(key, exe, id, px, file, bin); });
            if (b == null) return;
            icons[key + px] = b; if (px == IconPx) img.Source = b;
        }

        void Marks(DockItem i)
        {
            if (i.Dot == null) return;
            i.Dot.Visibility = i.Wins.Count > 0 ? Visibility.Visible : Visibility.Hidden;
            i.Dot.Background = i.Attention ? T.Orange : i.Active ? T.Accent : T.Fg2; i.Dot.Width = i.Active ? 12 : 4;
            ((TranslateTransform)i.Dot.RenderTransform).X = i.X - i.Dot.Width / 2;
        }

        /// <summary>Lays icons out around the pointer: each keeps its place on the bar while its neighbours make room.</summary>
        void Place()
        {
            double total = items.Sum(i => i.Width), x0 = (Width - total) / 2, reach = Slot * 2.4;
            double x = x0, sum = 0, anchorOld = 0, anchorNew = 0; bool found = mag <= 0;
            foreach (DockItem i in items)
            {
                double mid = x + i.Width / 2, d = Math.Abs(mouseX - mid);
                i.Scale = i.Kind == "sep" || mag <= 0 || d >= reach ? 1 : 1 + (Big - 1) * mag * Math.Pow(Math.Cos(d / reach * Math.PI / 2), 2);
                double w = i.Width + (i.Scale - 1) * S;
                if (!found && mouseX <= x + i.Width) { double f = Math.Max(0, (mouseX - x) / i.Width); anchorOld = mouseX; anchorNew = sum + f * w; found = true; }
                x += i.Width; sum += w;
            }
            if (!found) { anchorOld = x0 + total; anchorNew = sum; }
            double left = mag <= 0 ? x0 : anchorOld - anchorNew, off = slide * (BarH + Gap + 4), floor = Height - Gap - BarH + off, foot = Height - Gap - 12 + off;
            bar.Width = skirt.Width = sum + 14; bar.Height = BarH; Canvas.SetLeft(bar, Math.Round(left - 7)); Canvas.SetTop(bar, floor); Canvas.SetLeft(skirt, Math.Round(left - 7)); Canvas.SetTop(skirt, floor + BarH);
            foreach (DockItem i in items)
            {
                double w = i.Width + (i.Scale - 1) * S; i.X = left + w / 2; left += w;
                if (i == drag) i.X = mouseX;
                if (i.Kind == "sep") { Canvas.SetLeft(i.Face, Math.Round(i.X)); Canvas.SetTop(i.Face, floor + (BarH - S * 0.8) / 2); }
                else { double s = i.Scale, up = i.Bounce + (i.Attention ? off * Math.Min(1, i.Bounce / (S * 0.4)) : 0);   // an app asking for attention peeks out of a hidden Dock
                    ((MatrixTransform)i.Face.RenderTransform).Matrix = new Matrix(s, 0, 0, s, i.X - S * s / 2, foot - S * s - up); }
                if (i.Dot != null) ((TranslateTransform)i.Dot.RenderTransform).X = i.X - i.Dot.Width / 2;
                if (i.Dot != null) ((TranslateTransform)i.Dot.RenderTransform).Y = foot + 4;
                // The clickable area is the whole icon as drawn, also the part that has grown out of the bar.
                double head = i.Kind == "sep" ? floor : Math.Min(floor, foot - S * i.Scale);
                ((MatrixTransform)i.View.RenderTransform).Matrix = new Matrix(w / i.Width, 0, 0, (floor + BarH - head) / BarH, i.X - w / 2, head);
            }
            bool show = hot != null && hot.Kind != "sep" && inside && drag == null && Pop.Id != "dock" && slide < 0.05;
            tip.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show)
            {
                if (tipText.Text != hot.Name) { tipText.Text = hot.Name; tip.Measure(new Size(400, 60)); }
                Canvas.SetLeft(tip, Math.Round(Math.Max(4, Math.Min(Width - tip.DesiredSize.Width - 4, hot.X - tip.DesiredSize.Width / 2)))); Canvas.SetTop(tip, Math.Round(foot - S * hot.Scale - 8 - Math.Max(28, tip.DesiredSize.Height)));
            }
        }

        // ── Animation runs only while something moves, then unhooks itself

        void Wake()
        {
            if (ticking) return;
            ticking = true; last = TimeSpan.Zero; CompositionTarget.Rendering += Frame;
        }

        void Frame(object s, EventArgs e)
        {
            TimeSpan t = ((RenderingEventArgs)e).RenderingTime;
            if (last != TimeSpan.Zero && (t - last).TotalMilliseconds < 14) return;   // at most 60 a second, whatever the screen does
            double dt = last == TimeSpan.Zero ? 0.016 : Math.Min(0.05, (t - last).TotalSeconds); last = t;
            bool grow = inside && drag == null && Cfg.DockMagnify && Pop.Id != "dock";
            bool more = Ease(ref mag, grow ? 1 : 0, dt, 16) | Ease(ref slide, away ? 1 : 0, dt, 14);
            foreach (DockItem i in items)
            {
                if (!i.Bouncing) { if (i.Bounce != 0) { i.Bounce = Math.Max(0, i.Bounce - 200 * dt); more = true; } continue; }
                double b = (DateTime.UtcNow - i.BounceFrom).TotalSeconds;
                if (b > (i.Attention ? 2.1 : 6)) i.Bouncing = false; else i.Bounce = Math.Abs(Math.Sin(b * Math.PI / 0.7)) * S * 0.4;
                more = true;
            }
            Place();
            if (!more) { CompositionTarget.Rendering -= Frame; ticking = false; }
        }

        static bool Ease(ref double v, double to, double dt, double speed)
        {
            if (v == to) return false;
            if (!Cfg.Animations) { v = to; return false; }
            v += (to - v) * (1 - Math.Exp(-speed * dt)); if (Math.Abs(to - v) < 0.004) v = to;
            return true;
        }

        void Bounce(DockItem i) { if (!Cfg.Animations) return; i.BounceFrom = DateTime.UtcNow; i.Bouncing = true; Wake(); }

        // ── Pointer

        DockItem At(double x)
        {
            foreach (DockItem i in items) { double w = i.Width + (i.Scale - 1) * S; if (x >= i.X - w / 2 && x < i.X + w / 2) return i.Kind == "sep" ? null : i; }
            return null;
        }

        /// <summary>The icon under a point, as drawn. Nothing while the Dock is out of sight.</summary>
        DockItem At(Point p)
        {
            if (away && slide > 0.5) return null;
            DockItem i = At(p.X); if (i == null) return null;
            return p.Y >= Math.Min(Height - Gap - BarH, Height - Gap - 12 - S * i.Scale) ? i : null;
        }

        void Move(Point p)
        {
            if (slide > 0.5 && away) return;
            hide.Stop(); mouseX = p.X;
            if (!inside) { inside = true; if (Cfg.DockBin) RefreshBin(); }
            if (press != null && press.Kind == "app" && drag == null && Math.Abs(p.X - pressAt.X) > 8) { drag = press; dragFrom = items.IndexOf(drag); Panel.SetZIndex(drag.Face, 5); Pop.Dismiss(); }
            if (drag != null) Reorder(p.X);
            hot = At(p.X); Wake();
        }

        void Leave() { if (drag != null) return; inside = false; hot = null; Wake(); Settle(); }

        void Reorder(double x)
        {
            int from = items.IndexOf(drag); double at = (Width - items.Sum(i => i.Width)) / 2; int to = 0;
            while (to < items.Count - 1 && x > at + items[to].Width) { at += items[to].Width; to++; }
            int lastApp = items.FindLastIndex(i => i.Kind == "app"); to = Math.Max(1, Math.Min(lastApp, to));
            if (to == from) return;
            items.RemoveAt(from); items.Insert(to, drag);
        }

        void Release(Point p)
        {
            DockItem i = press, d = drag; press = drag = null; root.ReleaseMouseCapture();
            if (d != null)
            {
                Panel.SetZIndex(d.Face, 0);
                // A quick click with a slightly moving hand is still a click.
                if (items.IndexOf(d) == dragFrom && Environment.TickCount - pressTime < 350 && Math.Abs(p.X - pressAt.X) < Slot * 0.6) { Update(); Wake(); Activate(d); return; }
                int at = items.IndexOf(d); bool before = items.Skip(at + 1).Any(x => x.Kept);   // dropped among the kept apps: keep it
                if (before) d.Kept = true;
                kept = items.Where(x => x.Kind == "app" && x.Kept).ToList(); SaveKept(); Update(); Wake();
                return;
            }
            if (i == null || At(p) != i) { Pop.Dismiss(); return; }
            Activate(i);
        }

        // ── Actions

        void Activate(DockItem i)
        {
            Pop.Dismiss();
            // The second half of a double-click must not hide the window the first one just opened.
            int now = Environment.TickCount; if (i == clicked && now - clickTime < N.DoubleClick) return;
            clicked = i; clickTime = now;
            if (i.Kind == "start") { N.StartMenu(); return; }
            Update();   // decide from what is on screen now, not from the last message
            if (i.Kind == "downloads") { Folder("shell:Downloads"); return; }
            if (i.Kind == "bin") { Folder("shell:RecycleBinFolder"); return; }
            if (i.Wins.Count == 0 || N.ShiftDown) { Launch(i); return; }
            if (!i.Active) { IntPtr h = i.Wins.FirstOrDefault(w => !N.IsIconic(w)); N.Front(h != IntPtr.Zero ? h : i.Wins[0]); return; }
            if (i.Wins.Count == 1) { N.ShowWindowAsync(i.Wins[0], 6); return; }
            ShowMenu(i);   // several windows and already in front: let the user choose
        }

        /// <summary>Goes to the window that already shows this folder, instead of opening one more each time.</summary>
        void Folder(string what)
        {
            string n = Shell.NameOf(what); IntPtr w = string.IsNullOrEmpty(n) ? IntPtr.Zero : open.FirstOrDefault(h => N.ClassOf(h) == "CabinetWClass" && (N.TitleOf(h) + " - ").StartsWith(n + " - "));
            if (w == IntPtr.Zero || N.ShiftDown) N.Run(what); else if (N.GetForegroundWindow() == w) N.ShowWindowAsync(w, 6); else N.Front(w);
        }

        void Launch(DockItem i)
        {
            if (i.Wins.Count == 0)
            {
                if ((DateTime.UtcNow - i.Launched).TotalSeconds < 3) return;   // still opening
                i.Launched = DateTime.UtcNow; Bounce(i);
            }
            string app = i.Id.Length > 0 ? "shell:AppsFolder\\" + i.Id : null;
            Action failed = delegate { i.Launched = DateTime.MinValue; i.Bouncing = false; App.IslandWin.Hud("open", "\uE7BA", T.Orange, "Can't open " + i.Name, -1, 3000); };
            if (i.Id == "Microsoft.Windows.Explorer") N.Run(Explorer);
            else if (i.Target.Length > 0 && !i.Packaged && !i.ById) N.Run(i.Target, i.Args, app == null ? failed : delegate { N.Run(app, "", failed); });   // an update may have moved the program
            else N.Run(app, "", failed);
        }

        void ShowMenu(DockItem i)
        {
            List<MI> m = new List<MI>();
            if (i.Kind == "start") { m.Add(new MI("All Apps", delegate { N.Run("shell:AppsFolder"); })); m.Add(new MI("Search", "Win S", delegate { N.Keys(0x5B, 'S'); })); m.Add(new MI("Task View", "Win Tab", delegate { N.Keys(0x5B, 9); })); m.Add(new MI("System Menu", "Win X", delegate { N.Keys(0x5B, 'X'); })); }
            else if (i.Kind == "downloads") m.Add(new MI("Open Downloads", delegate { Activate(i); }));
            else if (i.Kind == "bin")
            {
                long n = Shell.BinCount();
                m.Add(new MI("Open", delegate { Activate(i); })); m.Add(new MI("Empty Recycle Bin (" + n + (n == 1 ? " item)" : " items)"), delegate { Task.Run(delegate { Shell.EmptyBin(); App.Post(RefreshBin); }); }).Ask().Disabled(n == 0));
            }
            else
            {
                foreach (IntPtr w in i.Wins.Take(12)) { IntPtr h = w; string t = N.TitleOf(h); m.Add(new MI(t.Length > 46 ? t.Substring(0, 45) + "…" : t, delegate { N.Front(h); }).Checked(h == N.GetForegroundWindow())); }
                if (i.Wins.Count > 0) m.Add(MI.Line);
                m.Add(new MI(i.Wins.Count > 0 ? "New Window" : "Open", delegate { Launch(i); }));
                m.Add(new MI("Keep in Dock", delegate { Keep(i, !i.Kept); }).Checked(i.Kept));
                if (i.Target.Length > 0 && !i.Packaged) m.Add(new MI("Show in File Explorer", delegate { N.Run("explorer.exe", "/select,\"" + i.Target + "\""); }));
                if (i.Wins.Count > 0)
                {
                    m.Add(MI.Line); m.Add(new MI("Hide", delegate { foreach (IntPtr h in i.Wins.ToList()) N.ShowWindowAsync(h, 6); }));
                    m.Add(new MI(i.Wins.Count > 1 ? "Quit (" + i.Wins.Count + " windows)" : "Quit", delegate { foreach (IntPtr h in i.Wins.ToList()) N.PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero); }));
                }
            }
            m.Add(MI.Line); m.Add(new MI("Dock Settings…", delegate { SettingsWindow.Open("Dock"); }));
            Pop.Open("dock", i.View, false, delegate { return Menu.Build(m); });
            Wake();
        }

        void Keep(DockItem i, bool on) { i.Kept = on; if (on) kept.Add(i); else kept.Remove(i); SaveKept(); Update(); }

        void RefreshBin() { DockItem b = items.FirstOrDefault(i => i.Kind == "bin"); if (b != null && b.Img != null) Load(b); }
    }

    /// <summary>The launcher: a grid of coloured tiles on a rounded square, drawn as vectors so it stays sharp when it grows.</summary>
    class StartIcon : FrameworkElement
    {
        static readonly Brush back = T.B(255, 58, 60, 70);
        static readonly Brush[] tiles = { T.B(255, 255, 95, 87), T.B(255, 255, 159, 10), T.B(255, 255, 214, 10), T.B(255, 48, 209, 88), T.B(255, 100, 210, 255), T.B(255, 10, 132, 255), T.B(255, 94, 92, 230), T.B(255, 191, 90, 242), T.B(255, 255, 55, 95) };
        protected override void OnRender(DrawingContext d)
        {
            double s = ActualWidth, p = s * 0.06, a = s - 2 * p, c = a * 0.2, g = a * 0.075, o = p + (a - 3 * c - 2 * g) / 2;
            d.DrawRoundedRectangle(back, null, new Rect(p, p, a, a), a * 0.24, a * 0.24);
            for (int i = 0; i < 9; i++) d.DrawRoundedRectangle(tiles[i], null, new Rect(o + i % 3 * (c + g), o + i / 3 * (c + g), c, c), c * 0.28, c * 0.28);
        }
    }
}
