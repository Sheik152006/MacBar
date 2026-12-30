using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Devices.Radios;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Networking.Connectivity;
using Windows.Storage.Streams;

namespace MacBar
{
    /// <summary>Lets the in-box C# compiler await WinRT operations without the Windows SDK installed.</summary>
    static class WinRt
    {
        public static TaskAwaiter<T> GetAwaiter<T>(this IAsyncOperation<T> op)
        {
            TaskCompletionSource<T> t = new TaskCompletionSource<T>();
            op.Completed = delegate(IAsyncOperation<T> o, AsyncStatus s)
            {
                if (s == AsyncStatus.Completed) t.TrySetResult(o.GetResults());
                else if (s == AsyncStatus.Error) t.TrySetException(o.ErrorCode);
                else t.TrySetCanceled();
            };
            return t.Task.GetAwaiter();
        }
    }

    // ───────────────────────────────────────────────────────────── Now playing

    /// <summary>Whatever Windows is playing (Spotify, browsers, our own Library…). Event driven.</summary>
    static class NowPlaying
    {
        static GlobalSystemMediaTransportControlsSessionManager mgr;
        static GlobalSystemMediaTransportControlsSession cur;
        static DispatcherTimer debounce;
        static int version;
        static string artKey = "";
        static TimeSpan pos; static double rate = 1;
        static DateTimeOffset posAt;

        public static string Title = "", Artist = "", AppId = "";
        public static BitmapSource Art;
        public static bool Playing, CanSeek, CanShuffle, CanRepeat, Shuffle, CanNext, CanPrev;
        public static int Repeat;   // 0 none, 1 track, 2 list
        public static TimeSpan Duration;
        public static bool Active { get { return cur != null && Title.Length > 0; } }
        public static event Action Changed;
        public static event Action TrackChanged;

        public static TimeSpan Position
        {
            get
            {
                TimeSpan p = pos;
                if (Playing && posAt.Year > 2000) p += TimeSpan.FromTicks((long)((DateTimeOffset.Now - posAt).Ticks * rate));
                return p < TimeSpan.Zero ? TimeSpan.Zero : p > Duration ? Duration : p;
            }
        }

        public static string Subtitle { get { return Artist.Length > 0 ? Artist : AppName; } }

        public static string AppName
        {
            get
            {
                string s = AppId ?? "";
                string l = s.ToLowerInvariant();
                string[,] known = { { "spotify", "Spotify" }, { "msedge", "Edge" }, { "chrome", "Chrome" }, { "firefox", "Firefox" }, { "308046b0af4a39cb", "Firefox" },
                    { "brave", "Brave" }, { "opera", "Opera" }, { "zunemusic", "Media Player" }, { "applemusic", "Apple Music" }, { "vlc", "VLC" }, { "macbar", "My Music" } };
                for (int i = 0; i < known.GetLength(0); i++) if (l.Contains(known[i, 0])) return known[i, 1];
                int bang = s.IndexOf('!'); if (bang > 0) s = s.Substring(0, bang);
                int us = s.IndexOf('_'); if (us > 0) s = s.Substring(0, us);
                if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
                int dot = s.LastIndexOf('.'); if (dot > 0) s = s.Substring(dot + 1);
                return s;
            }
        }

        public static async void Init()
        {
            // Players fire bursts of property events per track; one refresh per burst is enough.
            debounce = new DispatcherTimer(DispatcherPriority.Background);
            debounce.Interval = TimeSpan.FromMilliseconds(120);
            debounce.Tick += delegate { debounce.Stop(); Refresh(); };
            for (int tries = 0; tries < 6; tries++)   // the Windows media service can be briefly unavailable at sign-in
            {
                try
                {
                    mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                    mgr.CurrentSessionChanged += delegate { App.Post(Attach); };
                    Attach(); return;
                }
                catch (Exception e) { if (tries == 5) App.Log(e); }
                await Task.Delay(3000);
            }
        }

        static void OnProps(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e) { Queue(); }
        static void OnPlay(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e) { Queue(); }
        static void OnTime(GlobalSystemMediaTransportControlsSession s, TimelinePropertiesChangedEventArgs e)
        {
            // Browsers send these constantly while playing. Only the clock moved, so skip the full refresh.
            App.Post(delegate
            {
                if (s != cur) return;
                try { TimeSpan had = Duration; ReadTimeline(s); if (had != Duration) Queue(); } catch (Exception) { }   // session closing
            });
        }
        static void ReadTimeline(GlobalSystemMediaTransportControlsSession s)
        {
            var t = s.GetTimelineProperties();
            pos = t.Position; posAt = t.LastUpdatedTime; Duration = t.EndTime - t.StartTime;
        }
        static int queued;
        static void Queue()
        {
            if (Interlocked.Exchange(ref queued, 1) == 1) return;
            App.Post(delegate { queued = 0; if (!debounce.IsEnabled) debounce.Start(); });
        }

        static void Attach()
        {
            try
            {
                if (cur != null)
                {
                    cur.MediaPropertiesChanged -= OnProps;
                    cur.PlaybackInfoChanged -= OnPlay;
                    cur.TimelinePropertiesChanged -= OnTime;
                }
            }
            catch (Exception) { }   // the old session's app may already be gone
            try
            {
                cur = mgr.GetCurrentSession();
                if (cur != null)
                {
                    cur.MediaPropertiesChanged += OnProps;
                    cur.PlaybackInfoChanged += OnPlay;
                    cur.TimelinePropertiesChanged += OnTime;
                }
            }
            catch (Exception e) { App.Log(e); cur = null; }
            Refresh();
        }

        static async void Refresh()
        {
            int v = ++version;
            GlobalSystemMediaTransportControlsSession s = cur;
            if (s == null)
            {
                Title = Artist = AppId = artKey = ""; Art = null; Playing = false; Duration = TimeSpan.Zero;
                if (Changed != null) Changed();
                return;
            }
            try
            {
                var info = s.GetPlaybackInfo();
                Playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                var c = info.Controls;
                CanSeek = c.IsPlaybackPositionEnabled; CanShuffle = c.IsShuffleEnabled; CanRepeat = c.IsRepeatEnabled;
                CanNext = c.IsNextEnabled; CanPrev = c.IsPreviousEnabled;
                Shuffle = info.IsShuffleActive == true;
                rate = info.PlaybackRate ?? 1; if (!(rate > 0 && rate < 20)) rate = 1;
                Repeat = info.AutoRepeatMode == null ? 0 : (int)info.AutoRepeatMode.Value;
                ReadTimeline(s);
                AppId = s.SourceAppUserModelId;

                var p = await s.TryGetMediaPropertiesAsync();
                if (v != version || p == null) return;
                string title = p.Title ?? "", artist = p.Artist ?? "", key = title + "|" + artist;
                bool track = key != artKey && title.Length > 0;
                Title = title; Artist = artist;
                if (track || (Art == null && p.Thumbnail != null))
                {
                    BitmapSource art = p.Thumbnail == null ? null : await LoadArt(p.Thumbnail);
                    if (v != version) return;
                    Art = art;
                }
                bool first = artKey.Length == 0;
                artKey = key;
                if (Changed != null) Changed();
                if (track && !first && TrackChanged != null) TrackChanged();
            }
            catch (Exception e)
            {
                if (v != version) return;
                if (e.HResult != unchecked((int)0x80070015)) App.Log(e);   // "not ready": the player is starting or closing and reports again itself
                if (Changed != null) Changed();   // play or pause is known even without a title
            }
        }

        public static async Task<BitmapSource> LoadArt(IRandomAccessStreamReference r)
        {
            try
            {
                using (var st = await r.OpenReadAsync())
                {
                    if (st.Size == 0 || st.Size > 20000000) return null;
                    byte[] b = new byte[st.Size];
                    using (DataReader d = new DataReader(st.GetInputStreamAt(0)))
                    {
                        await d.LoadAsync((uint)b.Length);
                        d.ReadBytes(b);
                    }
                    // Decode small and off the UI thread: covers can be 3000 px wide, we draw at most 72.
                    return await Task.Run(delegate
                    {
                        BitmapImage i = new BitmapImage();
                        i.BeginInit();
                        i.DecodePixelHeight = 160;
                        i.CacheOption = BitmapCacheOption.OnLoad;
                        i.StreamSource = new MemoryStream(b);
                        i.EndInit();
                        i.StreamSource = null;
                        i.Freeze();
                        return (BitmapSource)i;
                    });
                }
            }
            catch (Exception) { return null; }   // missing or unreadable cover: the note placeholder is shown
        }

        static async void Do(Func<GlobalSystemMediaTransportControlsSession, IAsyncOperation<bool>> f)
        {
            if (cur == null) return;
            try { await f(cur); } catch (Exception e) { App.Log(e); }
        }
        public static void Toggle() { Do(delegate(GlobalSystemMediaTransportControlsSession s) { return s.TryTogglePlayPauseAsync(); }); }
        public static void Next() { Do(delegate(GlobalSystemMediaTransportControlsSession s) { return s.TrySkipNextAsync(); }); }
        public static void Prev() { Do(delegate(GlobalSystemMediaTransportControlsSession s) { return s.TrySkipPreviousAsync(); }); }
        public static void SetShuffle(bool on) { Do(delegate(GlobalSystemMediaTransportControlsSession s) { return s.TryChangeShuffleActiveAsync(on); }); }
        public static void CycleRepeat()
        {
            Windows.Media.MediaPlaybackAutoRepeatMode m = Repeat == 0 ? Windows.Media.MediaPlaybackAutoRepeatMode.List
                : Repeat == 2 ? Windows.Media.MediaPlaybackAutoRepeatMode.Track : Windows.Media.MediaPlaybackAutoRepeatMode.None;
            Do(delegate(GlobalSystemMediaTransportControlsSession s) { return s.TryChangeAutoRepeatModeAsync(m); });
        }
        public static void Seek(double fraction)
        {
            TimeSpan p = TimeSpan.FromTicks((long)(Duration.Ticks * fraction));
            pos = p; posAt = DateTimeOffset.Now;
            Do(delegate(GlobalSystemMediaTransportControlsSession s) { return s.TryChangePlaybackPositionAsync(p.Ticks); });
        }
    }

    // ───────────────────────────────────────────────────────────── Local music

    /// <summary>Plays a folder of audio files. It publishes to Windows' media session, so NowPlaying picks it up like any other app.</summary>
    static class Library
    {
        static Windows.Media.Playback.MediaPlayer player;
        static int index = -1, loading, failed;
        public static List<string> Files = new List<string>();
        public static string LoadedFolder;
        public static event Action Changed;

        public static string Folder
        {
            get { return Cfg.MusicFolder.Length > 0 ? Cfg.MusicFolder : Environment.GetFolderPath(Environment.SpecialFolder.MyMusic); }
        }

        public static async void Scan()
        {
            string dir = Folder;
            List<string> found = await Task.Run(delegate
            {
                List<string> r = new List<string>();
                string[] ext = { ".mp3", ".m4a", ".flac", ".wav", ".wma", ".aac", ".ogg", ".opus" };
                Stack<string> todo = new Stack<string>(); todo.Push(dir);
                while (todo.Count > 0 && r.Count < 5000)
                {
                    string d = todo.Pop();
                    try
                    {
                        foreach (string f in Directory.EnumerateFiles(d))
                            if (Array.IndexOf(ext, Path.GetExtension(f).ToLowerInvariant()) >= 0) r.Add(f);
                        foreach (string s in Directory.EnumerateDirectories(d)) todo.Push(s);
                    }
                    catch (Exception) { }   // unreadable subfolder: skip it
                }
                r.Sort(StringComparer.CurrentCultureIgnoreCase);
                return r;
            });
            string playing = index >= 0 && index < Files.Count ? Files[index] : null;
            Files = found; LoadedFolder = dir;
            index = playing == null ? -1 : Files.IndexOf(playing);
            if (Changed != null) Changed();
        }

        /// <summary>Plays the folder from the top, scanning it first if needed.</summary>
        public static void PlayAll()
        {
            if (LoadedFolder == Folder) { Play(0); return; }
            Action once = null;
            once = delegate { Changed -= once; Play(0); };
            Changed += once; Scan();
        }

        public static void Play(int i) { failed = 0; Start(i); }

        /// <summary>A damaged or missing file is skipped, but a folder full of them is not tried for ever.</summary>
        static void Skip() { if (++failed < Math.Min(Files.Count, 20)) Start(index + 1); }

        static async void Start(int i)
        {
            if (Files.Count == 0) return;
            i = (i % Files.Count + Files.Count) % Files.Count;
            index = i;
            int v = ++loading;
            try
            {
                var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(Files[i]);
                var item = new Windows.Media.Playback.MediaPlaybackItem(Windows.Media.Core.MediaSource.CreateFromStorageFile(file));
                var tags = await file.Properties.GetMusicPropertiesAsync();
                var d = item.GetDisplayProperties();
                d.Type = Windows.Media.MediaPlaybackType.Music;
                d.MusicProperties.Title = string.IsNullOrEmpty(tags.Title) ? Path.GetFileNameWithoutExtension(Files[i]) : tags.Title;
                d.MusicProperties.Artist = tags.Artist ?? "";
                var thumb = await file.GetThumbnailAsync(Windows.Storage.FileProperties.ThumbnailMode.MusicView, 256);
                if (thumb != null && thumb.Type == Windows.Storage.FileProperties.ThumbnailType.Image)
                    d.Thumbnail = RandomAccessStreamReference.CreateFromStream(thumb);
                item.ApplyDisplayProperties(d);
                if (v != loading) return;   // a newer click won
                if (player == null)
                {
                    player = new Windows.Media.Playback.MediaPlayer();
                    player.AudioCategory = Windows.Media.Playback.MediaPlayerAudioCategory.Media;
                    player.CommandManager.NextBehavior.EnablingRule = Windows.Media.Playback.MediaCommandEnablingRule.Always;
                    player.CommandManager.PreviousBehavior.EnablingRule = Windows.Media.Playback.MediaCommandEnablingRule.Always;
                    player.CommandManager.NextReceived += delegate { App.Post(delegate { Play(index + 1); }); };
                    player.CommandManager.PreviousReceived += delegate { App.Post(delegate { Play(index - 1); }); };
                    player.MediaEnded += delegate { App.Post(delegate { Start(index + 1); }); };
                    player.MediaOpened += delegate { App.Post(delegate { failed = 0; }); };
                    player.MediaFailed += delegate { App.Post(Skip); };
                }
                player.Source = item;
                player.Play();
            }
            catch (Exception e) { App.Log(e); if (v == loading) Skip(); }
        }

        public static void Dispose() { if (player != null) { player.Dispose(); player = null; } }
    }

    // ───────────────────────────────────────────────────────────── Network

    static class Net
    {
        public static int Kind;          // 0 offline, 1 Wi-Fi, 2 wired
        public static int Bars;
        public static string Name = "";
        public static event Action Changed;
        static NetworkInterface nic;
        static long lastRx, lastTx; static DateTime lastAt;

        public static void Init()
        {
            NetworkInformation.NetworkStatusChanged += delegate { Refresh(); };
            Refresh();
        }

        public static void Refresh()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                int kind = 0, bars = 0; string name = "";
                try
                {
                    ConnectionProfile p = NetworkInformation.GetInternetConnectionProfile();
                    if (p != null)
                    {
                        kind = p.IsWlanConnectionProfile ? 1 : 2;
                        name = p.ProfileName ?? "";
                        byte? b = p.GetSignalBars();
                        bars = b == null ? 0 : b.Value;
                    }
                }
                catch (Exception e) { App.Log(e); }
                App.Post(delegate
                {
                    if (kind == Kind && bars == Bars && name == Name) return;
                    Kind = kind; Bars = bars; Name = name; nic = null;
                    if (Changed != null) Changed();
                });
            });
        }

        public static string Glyph
        {
            get
            {
                if (Kind == 0) return "\uF384";
                if (Kind == 2) return "\uE839";
                return Bars >= 4 ? "\uE701" : Bars == 3 ? "\uE874" : Bars == 2 ? "\uE873" : "\uE872";
            }
        }

        /// <summary>Bytes per second down/up on the active adapter. The adapter is looked up once per network change.</summary>
        public static bool Speed(out double down, out double up)
        {
            down = up = 0;
            try
            {
                if (nic == null)
                {
                    nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(delegate(NetworkInterface n)
                    {
                        return n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                            && n.GetIPProperties().GatewayAddresses.Count > 0;
                    });
                    lastAt = DateTime.MinValue;
                }
                if (nic == null) return false;
                var s = nic.GetIPStatistics();
                DateTime now = DateTime.UtcNow;
                double sec = (now - lastAt).TotalSeconds;
                bool ok = lastAt != DateTime.MinValue && sec > 0;
                if (ok) { down = Math.Max(0, (s.BytesReceived - lastRx) / sec); up = Math.Max(0, (s.BytesSent - lastTx) / sec); }
                lastRx = s.BytesReceived; lastTx = s.BytesSent; lastAt = now;
                return ok;
            }
            catch (Exception) { nic = null; return false; }   // adapter vanished; looked up again next tick
        }
    }

    // ───────────────────────────────────────────────────────────── Radios

    static class Radios
    {
        static List<Radio> wifi = new List<Radio>(), bt = new List<Radio>();
        static bool reading; static DateTime readAt; static int changing;
        public static event Action Changed;
        public static bool Looked;
        public static bool HasWifi { get { return wifi.Count > 0; } }
        public static bool HasBluetooth { get { return bt.Count > 0; } }
        public static bool WifiOn { get { return wifi.Any(On); } }
        public static bool BluetoothOn { get { return bt.Any(On); } }
        /// <summary>False while a radio is being switched, when the old state must not be drawn over the click.</summary>
        public static bool Settled { get { return changing == 0; } }
        static bool On(Radio r) { try { return r.State == RadioState.On; } catch (Exception) { return false; } }   // its driver was replaced; the next look finds the new one
        static void Raise() { if (Changed != null) Changed(); }
        static void OnState(Radio r, object o) { App.Post(delegate { if (Settled) Raise(); }); }

        /// <summary>Looked up when a panel opens, because adapters and drivers come and go, then kept current by events.</summary>
        public static async void Ensure()
        {
            if (reading || (DateTime.UtcNow - readAt).TotalSeconds < 5) return;
            reading = true;
            try { await Load(); } catch (Exception e) { App.Log(e); }
            finally { reading = false; Looked = true; }
            Raise();
        }

        static async Task Load()
        {
            // On a pool thread: from the UI thread, Windows' radio service sometimes answers "call pending" and changes nothing.
            List<Radio> all = await Task.Run(async delegate { await Radio.RequestAccessAsync(); List<Radio> l = new List<Radio>(); foreach (Radio r in await Radio.GetRadiosAsync()) l.Add(r); return l; });
            foreach (Radio r in wifi.Concat(bt)) try { r.StateChanged -= OnState; } catch (Exception) { }   // a radio that is gone
            wifi = all.Where(r => r.Kind == RadioKind.WiFi).ToList(); bt = all.Where(r => r.Kind == RadioKind.Bluetooth).ToList();
            foreach (Radio r in wifi.Concat(bt)) r.StateChanged += OnState;
            readAt = DateTime.UtcNow;
        }

        public static Task<bool> SetWifi(bool on) { return Set(false, on); }
        public static Task<bool> SetBluetooth(bool on) { return Set(true, on); }

        /// <summary>Switches a radio, checks that it really changed, and asks again if it did not.</summary>
        static async Task<bool> Set(bool blue, bool on)
        {
            if (changing > 0) { Raise(); return false; }
            changing++; Exception last = null; bool done = false;
            try
            {
                for (int i = 0; i < 3 && !done; i++)
                {
                    try
                    {
                        if (i > 0) await Load();
                        List<Radio> l = blue ? bt : wifi; if (l.Count == 0) { await Load(); l = blue ? bt : wifi; }
                        await Task.Run(async delegate { foreach (Radio r in l) if (On(r) != on) await r.SetStateAsync(on ? RadioState.On : RadioState.Off); });
                        for (int k = 0; k < 12 && !(done = l.Count > 0 && l.All(r => On(r) == on)); k++) await Task.Delay(150);
                    }
                    catch (Exception e) { last = e; }
                    if (!done) await Task.Delay(300);
                }
            }
            finally { changing--; }
            if (!done && last != null) App.Log(last);
            Raise(); return done;
        }
    }

    // ───────────────────────────────────────────────────────────── Power, brightness, stats, timer

    static class Battery
    {
        public static bool Present, Plugged;
        public static int Percent = 100, SecondsLeft = -1;
        public static event Action Changed;
        public static event Action<string> Alert;   // "plugged", "unplugged", "low"
        static bool init; static int warned = 101;

        public static void Refresh()
        {
            N.POWER p;
            if (!N.GetSystemPowerStatus(out p)) return;
            bool present = (p.Flag & 128) == 0 && p.Percent <= 100, plugged = p.AC == 1;
            int pct = p.Percent <= 100 ? p.Percent : 100;
            bool acChanged = init && present && plugged != Plugged;
            bool diff = !init || present != Present || plugged != Plugged || pct != Percent;
            Present = present; Plugged = plugged; Percent = pct; SecondsLeft = p.Life; init = true;
            if (diff && Changed != null) Changed();
            if (plugged) warned = 101;
            if (acChanged && Alert != null) Alert(plugged ? "plugged" : "unplugged");
            else if (present && !plugged && pct <= 20 && pct <= warned - 10) { warned = pct; if (Alert != null) Alert("low"); }
        }
    }

    static class Brightness
    {
        static int want = -1, busy;

        public static Task<int> Get()
        {
            return Task.Run(delegate
            {
                try
                {
                    using (var s = new ManagementObjectSearcher("root\\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness"))
                    using (var c = s.Get())
                        foreach (ManagementObject m in c) using (m) return (int)(byte)m["CurrentBrightness"];
                }
                catch (Exception) { }   // desktop monitors have no WMI brightness; the slider is hidden
                return -1;
            });
        }

        /// <summary>WMI takes tens of ms per call, so a drag only ever sends the newest value.</summary>
        public static void Set(int pct)
        {
            Interlocked.Exchange(ref want, pct);
            if (Interlocked.Exchange(ref busy, 1) == 1) return;
            Task.Run(delegate
            {
                try
                {
                    using (var s = new ManagementObjectSearcher("root\\wmi", "SELECT * FROM WmiMonitorBrightnessMethods"))
                    using (var c = s.Get())
                        foreach (ManagementObject m in c)
                            using (m)
                            {
                                int v;
                                while ((v = Interlocked.Exchange(ref want, -1)) >= 0) m.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)v });
                            }
                }
                catch (Exception e) { App.Log(e); }
                finally
                {
                    Interlocked.Exchange(ref busy, 0);
                    int late = Interlocked.Exchange(ref want, -1);
                    if (late >= 0) Set(late);
                }
            });
        }
    }

    static class Stats
    {
        static long idle0, total0;
        public static int Cpu()
        {
            long i, k, u; N.GetSystemTimes(out i, out k, out u);
            long total = k + u, dt = total - total0, di = i - idle0;
            bool first = total0 == 0;
            idle0 = i; total0 = total;
            return first || dt <= 0 ? 0 : (int)Math.Round(100.0 * (dt - di) / dt);
        }
        public static N.MEMSTAT Memory()
        {
            N.MEMSTAT m = new N.MEMSTAT(); m.Len = 64;
            N.GlobalMemoryStatusEx(ref m);
            return m;
        }
        public static string Rate(double b)
        {
            return b >= 1048576 ? (b / 1048576).ToString("0.0") + " MB/s" : (b / 1024).ToString("0") + " KB/s";
        }
    }

    static class KeepAwake
    {
        public static bool On;
        public static event Action Changed;
        public static void Set(bool on)
        {
            On = on;
            N.SetThreadExecutionState(on ? 0x80000003u : 0x80000000u);   // continuous | system | display
            if (Changed != null) Changed();
        }
    }

    static class Countdown
    {
        static DispatcherTimer t;
        static DateTime end;
        public static bool Running { get { return t != null && t.IsEnabled; } }
        public static event Action Changed;
        public static event Action Done;
        public static TimeSpan Left { get { TimeSpan l = end - DateTime.UtcNow; return l < TimeSpan.Zero ? TimeSpan.Zero : l; } }
        public static string Text
        {
            get
            {
                int s = (int)Math.Ceiling(Left.TotalSeconds);
                return s >= 3600 ? (s / 3600) + ":" + (s / 60 % 60).ToString("00") + ":" + (s % 60).ToString("00") : (s / 60) + ":" + (s % 60).ToString("00");
            }
        }
        public static void Start(int minutes)
        {
            end = DateTime.UtcNow.AddMinutes(minutes);
            if (t == null)
            {
                t = new DispatcherTimer(); t.Interval = TimeSpan.FromSeconds(1);
                t.Tick += delegate
                {
                    if (Left == TimeSpan.Zero) { t.Stop(); if (Done != null) Done(); }
                    if (Changed != null) Changed();
                };
            }
            t.Start();
            if (Changed != null) Changed();
        }
        public static void Stop() { if (t != null) t.Stop(); if (Changed != null) Changed(); }
    }
}
