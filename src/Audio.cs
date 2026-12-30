using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace MacBar
{
    class AudioDevice { public string Id, Name; public bool Default; }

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
                App.Post(delegate
                {
                    Volume = v; Muted = mute;
                    Raise(ctx != Self);
                });
                return 0;
            }
            public int OnDeviceStateChanged(string id, int s) { MicChanged(); Outs(); return 0; }
            public int OnDeviceAdded(string id) { MicChanged(); Outs(); return 0; }
            public int OnDeviceRemoved(string id) { MicChanged(); Outs(); return 0; }
            public int OnDefaultDeviceChanged(int flow, int role, string id)
            {
                if (flow == 0 && role == 1) { App.Post(delegate { Attach(); Raise(false); }); Outs(); }
                return 0;
            }
            public int OnPropertyValueChanged(string id, PKEY k) { return 0; }
        }

        static Guid Self = Guid.NewGuid();
        static readonly Sink sink = new Sink();
        static IEnumerator en;
        static IVolume vol;
        static IMeter meter;

        public static double Volume;
        public static bool Muted;
        public static bool Available { get { return vol != null; } }
        /// <summary>Argument is true when the change came from outside MacBar (keyboard keys, other apps).</summary>
        public static event Action<bool> Changed;

        /// <summary>An output was plugged in, removed or chosen.</summary>
        public static event Action OutputsChanged;
        static void Outs() { App.Post(delegate { if (OutputsChanged != null) OutputsChanged(); }); }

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
                float v; vol.GetMasterVolumeLevelScalar(out v); Volume = v;
                bool m; vol.GetMute(out m); Muted = m;
            }
            catch (Exception e) { App.Log(e); }
        }

        public static void Set(double v)
        {
            if (vol == null) return;
            v = Math.Max(0, Math.Min(1, v));
            try
            {
                vol.SetMasterVolumeLevelScalar((float)v, ref Self);
                if (Muted && v > 0) vol.SetMute(false, ref Self);
            }
            catch (COMException) { }   // device unplugged mid-drag; the notification re-attaches
        }

        public static void ToggleMute()
        {
            if (vol == null) return;
            try { vol.SetMute(!Muted, ref Self); } catch (COMException) { }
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

        public static List<AudioDevice> Outputs()
        {
            List<AudioDevice> r = new List<AudioDevice>();
            try
            {
                IDevice def; string defId = "";
                if (en.GetDefaultAudioEndpoint(0, 1, out def) == 0 && def != null) def.GetId(out defId);
                ICollection c; en.EnumAudioEndpoints(0, 1, out c);
                int n; c.GetCount(out n);
                PKEY key = new PKEY(); key.Id = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"); key.Pid = 14;
                for (int i = 0; i < n; i++)
                {
                    IDevice d; c.Item(i, out d);
                    AudioDevice a = new AudioDevice();
                    d.GetId(out a.Id);
                    IStore s; d.OpenPropertyStore(0, out s);
                    PROPVAR v; s.GetValue(ref key, out v);
                    a.Name = v.Vt == 31 ? Marshal.PtrToStringUni(v.P) : "Audio device";
                    PropVariantClear(ref v);
                    a.Default = a.Id == defId;
                    r.Add(a);
                }
            }
            catch (Exception e) { App.Log(e); }
            return r;
        }

        public static void SetOutput(string id)
        {
            try
            {
                IPolicyConfig p = (IPolicyConfig)new PolicyConfigClient();
                for (int role = 0; role < 3; role++) p.SetDefaultEndpoint(id, role);
            }
            catch (Exception e) { App.Log(e); }
        }
    }
}
