using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace MacBar
{
    class AudioDevice { public string Id, Name; public bool Default, Head; public BtDevice Bt; }

    /// <summary>System volume through Core Audio. Fully event driven: nothing polls.</summary>
    static partial class Audio
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }
        [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] class PolicyConfigClient { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEnumerator
        {
            void EnumAudioEndpoints(int flow, int mask, out ICollection c);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice d);
            void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice d);
            void RegisterEndpointNotificationCallback(INotify n);
            void UnregisterEndpointNotificationCallback(INotify n);
        }
        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICollection { void GetCount(out int n); void Item(int i, out IDevice d); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevice
        {
            void Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
            void OpenPropertyStore(int access, out IStore s);
            void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            void GetState(out int s);
        }
        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IStore { void GetCount(out int n); void GetAt(int i, out PKEY k); void GetValue(ref PKEY k, out PROPVAR v); }
        [StructLayout(LayoutKind.Sequential, Pack = 4)] public struct PKEY { public Guid Id; public int Pid; }
        [StructLayout(LayoutKind.Explicit, Size = 24)] struct PROPVAR { [FieldOffset(0)] public short Vt; [FieldOffset(8)] public IntPtr P; }
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVAR v);

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IVolume
        {
            void RegisterControlChangeNotify(IVolumeCallback c);
            void UnregisterControlChangeNotify(IVolumeCallback c);
            void GetChannelCount(out int n);
            void SetMasterVolumeLevel(float db, ref Guid ctx);
            void SetMasterVolumeLevelScalar(float v, ref Guid ctx);
            void GetMasterVolumeLevel(out float db);
            void GetMasterVolumeLevelScalar(out float v);
            void SetChannelVolumeLevel(int c, float v, ref Guid ctx);
            void SetChannelVolumeLevelScalar(int c, float v, ref Guid ctx);
            void GetChannelVolumeLevel(int c, out float v);
            void GetChannelVolumeLevelScalar(int c, out float v);
            void SetMute([MarshalAs(UnmanagedType.Bool)] bool m, ref Guid ctx);
            void GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
        }
        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMeter { [PreserveSig] int GetPeakValue(out float p); }

        [Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown), ComVisible(true)]
        public interface IVolumeCallback { [PreserveSig] int OnNotify(IntPtr data); }
        [Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown), ComVisible(true)]
        public interface INotify
        {
            [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, int s);
            [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PKEY k);
        }
        [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicyConfig
        {
            void _0(); void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9();
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        }

        class Sink : IVolumeCallback, INotify
        {
            public int OnNotify(IntPtr p)
            {
                Guid ctx = (Guid)Marshal.PtrToStructure(p, typeof(Guid));
                bool mute = Marshal.ReadInt32(p, 16) != 0;
                float v = (float)Marshal.PtrToStructure(p + 20, typeof(float));
                if (ctx == Self) return 0;   // our own change, already shown
                App.Post(delegate
                {
                    if (mute == Muted && Math.Abs(v - Volume) < 0.004) return;   // announced again, nothing new
                    // Bluetooth devices answer up to a second later, step by step, with their own nearest level. That is an echo, not somebody turning the volume.
                    if (blue && Environment.TickCount - setAt < 1500) { echo.Stop(); echo.Start(); return; }
                    Volume = v; Muted = mute;
                    Raise(true);
                });
                return 0;
            }
            public int OnDeviceStateChanged(string id, int s) { MicChanged(); Outs(); App.Post(delegate { if (vol == null) { tries = 0; Attach(); Raise(false); } }); return 0; }
            public int OnDeviceAdded(string id) { MicChanged(); Outs(); return 0; }
            public int OnDeviceRemoved(string id) { MicChanged(); Outs(); return 0; }
            public int OnDefaultDeviceChanged(int flow, int role, string id)
            {
                if (flow == 0 && role == 1) { App.Post(delegate { tries = 0; Attach(); Raise(false); }); Outs(); }
                return 0;
            }
            public int OnPropertyValueChanged(string id, PKEY k) { return 0; }
        }

        static Guid Self = Guid.NewGuid();
        static readonly Sink sink = new Sink();
        static IEnumerator en;
        static IVolume vol;
        static IMeter meter;
        static bool blue;   // the output in use is a Bluetooth device
        static readonly System.Windows.Threading.DispatcherTimer echo = Echo();
        /// <summary>Once a Bluetooth device has stopped answering, shows the level it settled on.</summary>
        static System.Windows.Threading.DispatcherTimer Echo()
        {
            var t = new System.Windows.Threading.DispatcherTimer(); t.Interval = TimeSpan.FromMilliseconds(500);
            t.Tick += delegate { t.Stop(); if (vol == null) return; try { ReadVolume(); Raise(false); } catch (COMException) { Lost(); } };
            return t;
        }
        static void ReadVolume() { float v; vol.GetMasterVolumeLevelScalar(out v); bool m; vol.GetMute(out m); Volume = v; Muted = m; }
        static int setAt, tries; static System.Windows.Threading.DispatcherTimer again;

        public static double Volume;
        public static bool Muted;
        public static bool Available { get { return vol != null; } }
        /// <summary>Argument is true when the change came from outside MacBar (keyboard keys, other apps).</summary>
        public static event Action<bool> Changed;

        /// <summary>An output was plugged in, removed or chosen.</summary>
        public static event Action OutputsChanged;
        static int outs;
        /// <summary>One device coming or going is announced many times over; the panels are redrawn once.</summary>
        static void Outs() { if (System.Threading.Interlocked.Exchange(ref outs, 1) == 0) System.Threading.Tasks.Task.Delay(60).ContinueWith(delegate { outs = 0; App.Post(delegate { if (OutputsChanged != null) OutputsChanged(); }); }); }

        static void Raise(bool external) { if (Changed != null) Changed(external); }

        public static void Init()
        {
            try
            {
                en = (IEnumerator)new MMDeviceEnumerator();
                en.RegisterEndpointNotificationCallback(sink);
                Attach();
            }
            catch (Exception e) { App.Log(e); }
        }

        static void Attach()
        {
            try
            {
                if (vol != null) { try { vol.UnregisterControlChangeNotify(sink); } catch (COMException) { } }
                vol = null; meter = null;
                IDevice d;
                if (en.GetDefaultAudioEndpoint(0, 1, out d) != 0 || d == null) return;
                object o; Guid g = typeof(IVolume).GUID;
                d.Activate(ref g, 23, IntPtr.Zero, out o); vol = (IVolume)o;
                g = typeof(IMeter).GUID;
                d.Activate(ref g, 23, IntPtr.Zero, out o); meter = (IMeter)o;
                vol.RegisterControlChangeNotify(sink);
                ReadVolume(); IStore s; d.OpenPropertyStore(0, out s); blue = ((Read(s, Bus) as string) ?? "").StartsWith("BTH");
            }
            catch (Exception e)
            {
                // Bluetooth headphones are announced a moment before they can be used.
                vol = null; meter = null; if (++tries > 8) { App.Log(e); return; }
                if (again == null) { again = new System.Windows.Threading.DispatcherTimer(); again.Tick += delegate { again.Stop(); if (vol == null) { Attach(); Raise(false); } }; }
                again.Interval = TimeSpan.FromMilliseconds(250 * tries); again.Start();
            }
        }

        /// <summary>The device went away without a word: find the one in use now.</summary>
        static void Lost() { App.Post(delegate { tries = 0; Attach(); Raise(false); }); }

        public static void Set(double v)
        {
            if (vol == null) return;
            v = Math.Max(0, Math.Min(1, v));
            try
            {
                setAt = Environment.TickCount;
                vol.SetMasterVolumeLevelScalar((float)v, ref Self); Volume = v;   // known at once, so quick turns of the wheel add up
                if (Muted && v > 0) { vol.SetMute(false, ref Self); Muted = false; }
                Raise(false);
            }
            catch (COMException) { Lost(); }
        }

        public static void ToggleMute()
        {
            if (vol == null) return;
            try { setAt = Environment.TickCount; vol.SetMute(!Muted, ref Self); Muted = !Muted; Raise(false); } catch (COMException) { Lost(); }
        }

        public static double Peak()
        {
            float p;
            return meter != null && meter.GetPeakValue(out p) == 0 ? p : 0;
        }

        public static string Glyph
        {
            get
            {
                if (Muted || Volume <= 0.001) return "\uE74F";
                return Volume < 0.34 ? "\uE993" : Volume < 0.67 ? "\uE994" : "\uE995";
            }
        }

        /// <summary>Every output that can play now, then paired Bluetooth devices that are not connected.</summary>
        public static List<AudioDevice> Outputs()
        {
            List<AudioDevice> r = new List<AudioDevice>(); List<BtDevice> bt = BtDevices();
            try
            {
                string def = DefaultId(en);
                ICollection c; en.EnumAudioEndpoints(0, 1, out c);
                int n; c.GetCount(out n);
                for (int i = 0; i < n; i++)
                {
                    IDevice d; c.Item(i, out d); IStore s; d.OpenPropertyStore(0, out s);
                    AudioDevice a = new AudioDevice(); d.GetId(out a.Id);
                    a.Name = (Read(s, FullName) as string) ?? "Audio device"; a.Default = a.Id == def;
                    object g = Read(s, Container); if (g is Guid) a.Bt = bt.FirstOrDefault(b => b.Id == (Guid)g && b.Output == a.Id);
                    a.Head = a.Bt != null || a.Name.StartsWith("Head", StringComparison.OrdinalIgnoreCase);
                    if (a.Bt != null) a.Name = a.Bt.Name;
                    r.Add(a);
                }
            }
            catch (Exception e) { App.Log(e); }
            foreach (BtDevice b in bt.Where(b => !b.Connected && b.Output != null)) { AudioDevice a = new AudioDevice(); a.Id = b.Output; a.Name = b.Name; a.Head = true; a.Bt = b; r.Add(a); }
            return r;
        }

        public static void SetOutput(string id)
        {
            System.Threading.Tasks.Task.Run(delegate
            {
                try
                {
                    IPolicyConfig p = (IPolicyConfig)new PolicyConfigClient();
                    for (int role = 0; role < 3; role++) p.SetDefaultEndpoint(id, role);
                }
                catch (Exception e) { App.Log(e); }
            });
        }
    }
}
