using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PcTuneUp;

namespace MacBar
{
    /// <summary>PC Tune-Up's work, kept apart from the panel so a clean-up carries on when the panel closes.</summary>
    static class Tune
    {
        public static LoadSample Load; public static List<CleanItem> Items; public static List<StartupRow> Start; public static List<HealthRow> Health; public static List<AppRow> Apps;
        public static string Status = ""; public static bool Cleaning; public static volatile bool Measuring;
        public static event Action Changed;
        static LoadMonitor mon; static bool sampling;
        static readonly DispatcherTimer poll = new DispatcherTimer(DispatcherPriority.Background);

        static readonly DispatcherTimer held = new DispatcherTimer(DispatcherPriority.Background);

        static Tune()
        {
            poll.Interval = TimeSpan.FromSeconds(3); poll.Tick += delegate { Sample(); };
            held.Interval = TimeSpan.FromSeconds(6); held.Tick += delegate { Status = ""; Watch(true); };
        }

        /// <summary>Keeps the list still for a few seconds while a second click is awaited.</summary>
        public static void Hold(string ask) { poll.Stop(); held.Stop(); held.Start(); Say(ask); }

        static void Raise() { if (Changed != null) Changed(); }
        public static void Say(string s) { Status = s; Raise(); }

        /// <summary>Processes are sampled only while the Load tab is on screen.</summary>
        public static void Watch(bool on) { held.Stop(); if (on == poll.IsEnabled) return; if (on) { poll.Start(); Sample(); } else poll.Stop(); }

        static async void Sample()
        {
            if (sampling) return; sampling = true;
            try { if (mon == null) { mon = new LoadMonitor(); await Task.Run(() => mon.Read()); await Task.Delay(700); } LoadSample s = await Task.Run(() => mon.Read()); if (held.IsEnabled) return; Load = s; }
            catch (Exception e) { App.Log(e); }
            finally { sampling = false; }
            Raise();
        }

        static async void Fetch<X>(Func<X> read, Action<X> put)
        {
            try { put(await Task.Run(read)); } catch (Exception e) { App.Log(e); Status = e.Message; }
            Raise();
        }

        public static void Measure()
        {
            if (Measuring || Cleaning) return; Measuring = true;
            Fetch(delegate { try { List<CleanItem> l = Cleaner.Items(); foreach (CleanItem c in l) Cleaner.Measure(c); return l; } finally { Measuring = false; } },
                delegate(List<CleanItem> l)
                {
                    if (Cleaning) return;   // started meanwhile; it measures again when done
                    if (Items != null) foreach (CleanItem c in l) c.Tick = Items.Any(i => i.Id == c.Id && i.Tick);   // ticks changed while measuring count too
                    Items = l;
                });
        }

        public static void ReadStartup() { Fetch(Startup.List, delegate(List<StartupRow> l) { Start = l; }); }
        public static void ReadHealth() { Health = null; Fetch(PcTuneUp.Health.Check, delegate(List<HealthRow> l) { Health = l; }); }
        public static void ReadApps() { Fetch(PcTuneUp.Apps.List, delegate(List<AppRow> l) { Apps = l; }); }

        public static async void Clean()
        {
            if (Cleaning || Items == null) return;
            List<CleanItem> todo = Items.Where(i => i.Tick).ToList(); if (todo.Count == 0) { Say("Choose at least one item."); return; }
            Cleaning = true; long freed = 0; List<string> notes = new List<string>();
            foreach (CleanItem c in todo)
            {
                CleanItem i = c; Say("Cleaning " + i.Name + "…");
                try
                {
                    if (i.Admin && !Admin.IsAdmin)
                    {
                        long before = i.Bytes; bool ok = await Task.Run(() => Admin.Ask(i.Id));
                        if (!ok) { notes.Add(i.Name + " needs permission, so it was left alone"); continue; }
                        await Task.Run(() => Cleaner.Measure(i)); freed += Math.Max(0, before - i.Bytes);
                        continue;
                    }
                    CleanResult r = await Task.Run(() => Cleaner.Clean(i)); freed += r.Freed;
                    if (r.Message != null && r.Message.StartsWith("skipped")) notes.Add(i.Name + " " + r.Message);
                }
                catch (Exception e) { App.Log(e); notes.Add(i.Name + ": " + e.Message); }
            }
            Cleaning = false;
            Say("Freed " + Fmt.Size(freed) + "." + (notes.Count > 0 ? " " + string.Join(". ", notes) + "." : ""));
            Measure();
        }

        public static async void SetStartup(StartupRow r, bool on)
        {
            try
            {
                bool ok = true;
                if (r.NeedsAdmin && !Admin.IsAdmin) ok = await Task.Run(() => Admin.Ask("startup", r.Kind, r.Key, on ? "on" : "off")); else Startup.Set(r.Kind, r.Key, on);
                if (ok) r.On = on;
                Say(ok ? r.Name + (on ? " will open when you sign in." : " won't open at sign-in any more.") : "Nothing changed: permission was not given.");
            }
            catch (Exception e) { App.Log(e); Say(e.Message); }
            if (r.Kind != null) ReadStartup();
        }

        public static async void Do(string doing, Func<string> work)
        {
            Say(doing);
            try { Say(await Task.Run(work)); } catch (Exception e) { App.Log(e); Say(e.Message); }
            if (poll.IsEnabled) Sample();
        }
    }

    static partial class Panels
    {
        static int tuneTab;

        public static FrameworkElement TunePanel()
        {
            StackPanel p = Panel(W + 44), body = new StackPanel(); TextBlock say = Wrap("", T.Fg2); Action fill = null;
            p.Children.Add(Top("PC Tune-Up", null));
            Action<int> enter = delegate(int i)
            {
                tuneTab = i; Tune.Status = ""; Tune.Watch(i == 0);
                if (i == 1) Tune.Measure(); else if (i == 2) Tune.ReadStartup(); else if (i == 3) Tune.ReadHealth(); else if (i == 4 && Tune.Apps == null) Tune.ReadApps();
            };
            p.Children.Add(Tabs(new[] { "Load", "Clean", "Startup", "Health", "Apps" }, () => tuneTab, delegate(int i) { enter(i); fill(); }));
            ScrollViewer sc = U.Scroll(body, Room(430)); p.Children.Add(sc); p.Children.Add(say);
            object drawn = null;
            fill = delegate
            {
                say.Text = Tune.Status; say.Visibility = say.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                object now = tuneTab == 0 ? (object)Tune.Load : tuneTab == 1 ? (object)Tuple.Create(Tune.Items, Tune.Cleaning) : tuneTab == 2 ? (object)Tune.Start : tuneTab == 3 ? (object)Tune.Health : Tune.Apps;
                if (now != null && drawn != null && now.Equals(drawn)) return;   // only the status line changed
                drawn = now; body.Children.Clear();
                if (tuneTab == 0) LoadTab(body); else if (tuneTab == 1) CleanTab(body); else if (tuneTab == 2) StartupTab(body); else if (tuneTab == 3) HealthTab(body); else AppsTab(body);
            };
            enter(tuneTab); fill();
            Tune.Changed += fill; Pop.OnClose(delegate { Tune.Changed -= fill; Tune.Watch(false); });
            return p;
        }

        static void LoadTab(StackPanel to)
        {
            LoadSample s = Tune.Load;
            if (s == null) { to.Children.Add(Wrap("Measuring…", T.Fg2)); return; }
            double mem = 100.0 * (s.MemTotal - s.MemFree) / s.MemTotal;
            to.Children.Add(U.Card(U.Col(Meter("Processor", s.Cpu, s.Cpu.ToString("0") + "%"), Meter("Memory", mem, Fmt.Size((long)(s.MemTotal - s.MemFree)) + " of " + Fmt.Size((long)s.MemTotal)).M(0, 8, 0, 0)), 11).M(0, 0, 4, 6));
            foreach (ProcRow x in s.Rows.Take(9))
            {
                ProcRow r = x;
                TextBlock cpu = U.Text(r.CpuText, 12, r.Cpu >= 15 ? T.Orange : T.Fg), m = U.Text(r.MemText, 12, T.Fg2); cpu.Width = 36; m.Width = 58; cpu.TextAlignment = m.TextAlignment = TextAlignment.Right;
                FrameworkElement end;
                if (r.CanEnd)
                {
                    Btn b = null; bool armed = false;
                    b = Mini("\uE711", "Close " + r.Name, delegate
                    {
                        if (!armed) { armed = true; b.SetNormal(T.Red); ((TextBlock)b.Child).Foreground = T.White; Tune.Hold("Click the cross again to close " + r.Name + ". Unsaved work in it may be lost."); return; }
                        Tune.Watch(true); Tune.Do("Closing " + r.Name + "…", () => Fixes.EndProcesses(r));
                    });
                    end = b;
                }
                else { end = U.Icon("\uE72E", 10, T.Fg3); end.Width = 26; end.ToolTip = r.EndTip; }
                StackPanel t = U.Col(U.Text(r.Title, 12.5, T.Fg)); if (!string.IsNullOrEmpty(r.What) && r.What != r.Name) t.Children.Add(U.Text(r.What, 11, T.Fg2));
                t.VerticalAlignment = VerticalAlignment.Center;
                FrameworkElement row = U.Split(null, t.M(4, 0, 6, 0), U.Row(cpu, m, end.M(4, 0, 0, 0))).M(0, 2, 6, 2); row.MinHeight = 32; to.Children.Add(row);
            }
            to.Children.Add(Pair(Chip("Fix stuck thumbnails", delegate { Tune.Do("Working…", Fixes.ResetThumbnails); }), Confirm("Restart OneDrive", delegate { Tune.Do("Restarting OneDrive…", Fixes.RestartOneDrive); })));
        }

        static FrameworkElement Meter(string name, double pct, string text)
        {
            Slide s = new Slide(name, pct / 100); s.Thin = true; s.IsHitTestVisible = false; s.Height = 12; s.Fill = pct >= 85 ? T.Orange : T.Accent;
            return U.Col(U.Split(U.Text(name, 12.5, T.Fg, true), null, U.Text(text, 12, T.Fg2)), s);
        }

        static void CleanTab(StackPanel to)
        {
            if (Tune.Items == null) { to.Children.Add(Wrap("Measuring what can be cleaned…", T.Fg2)); return; }
            Border foot = new Border(); Action total = null;
            total = delegate
            {
                List<CleanItem> t = Tune.Items.Where(i => i.Tick).ToList(); bool bin = t.Any(i => i.Id == "bin" && i.Files > 0);
                string s = Tune.Cleaning ? "Cleaning…" : t.Count == 0 ? "Choose what to clean" : "Clean " + Fmt.Size(t.Sum(i => i.Bytes));
                // Only the Recycle Bin is not re-creatable, so only it needs a second click.
                Btn b = bin ? Confirm(s, Tune.Clean, "Empties the Recycle Bin for good. Click again") : Chip(s, Tune.Clean);
                bool off = Tune.Cleaning || t.Count == 0;
                if (!off) { b.SetNormal(T.Accent); b.Hover = T.Accent; ((TextBlock)b.Child).Foreground = T.White; } else { b.Opacity = 0.5; b.IsHitTestVisible = false; }
                foot.Child = b.M(0, 6, 4, 0);
            };
            foreach (CleanItem x in Tune.Items)
            {
                CleanItem i = x; TextBlock check = U.Icon("", 11, T.White);
                Border box = new Border(); box.Width = box.Height = 18; box.CornerRadius = new CornerRadius(5); box.Child = check; box.VerticalAlignment = VerticalAlignment.Center;
                Action paint = delegate { box.Background = i.Tick ? T.Accent : T.Track; check.Text = i.Tick ? "\uE73E" : ""; };
                paint();
                TextBlock note = U.Text(i.Note, 11, T.Fg2); note.TextWrapping = TextWrapping.Wrap;
                TextBlock size = U.Text(i.SizeText, 12.5, T.Fg); size.ToolTip = i.FilesText; size.VerticalAlignment = VerticalAlignment.Top;
                Btn b = null; Action name = delegate { b.Label = i.Name + ", " + i.SizeText + (i.Tick ? ", chosen" : ""); };
                b = new Btn(U.Split(box, U.Col(U.Text(i.Name, 12.5, T.Fg), note).M(10, 0, 8, 0), size), 8, delegate { i.Tick = !i.Tick; paint(); name(); total(); });
                b.Padding = new Thickness(6, 5, 6, 5); b.Margin = new Thickness(0, 0, 4, 0); name();
                to.Children.Add(b);
            }
            total(); to.Children.Add(foot);
        }

        static void StartupTab(StackPanel to)
        {
            if (Tune.Start == null) { to.Children.Add(Wrap("Reading what opens when you sign in…", T.Fg2)); return; }
            foreach (StartupRow x in Tune.Start)
            {
                StartupRow r = x; TextBlock note = U.Text(r.Note.Length > 0 ? r.Note : r.Command, 11, T.Fg2); note.ToolTip = r.Command;
                Switch s = new Switch(r.Name, r.On, delegate(bool v) { Tune.SetStartup(r, v); }); if (!r.CanChange) { s.Opacity = 0.4; s.IsHitTestVisible = false; }
                to.Children.Add(U.Split(null, U.Col(U.Text(r.Name, 12.5, T.Fg), note).M(4, 0, 10, 0), s).M(0, 4, 6, 4));
            }
        }

        static void HealthTab(StackPanel to)
        {
            if (Tune.Health == null) { to.Children.Add(Wrap("Checking drives and Windows…", T.Fg2)); return; }
            foreach (HealthRow r in Tune.Health) to.Children.Add(Finding(r.Level == "Good" ? 0 : r.Level == "Note" ? 1 : 2, r.Title, r.Detail));
            to.Children.Add(Chip("Check again", Tune.ReadHealth).M(0, 6, 4, 0));
        }

        static void AppsTab(StackPanel to)
        {
            if (Tune.Apps == null) { to.Children.Add(Wrap("Listing installed apps…", T.Fg2)); return; }
            to.Children.Add(Wrap("Largest first. Uninstall opens the app's own uninstaller.", T.Fg2));
            foreach (AppRow x in Tune.Apps.Take(40))
            {
                AppRow r = x; FrameworkElement del = null;
                if (r.CanUninstall)
                {
                    Btn b = Confirm("Uninstall", delegate
                    {
                        try { PcTuneUp.Apps.StartUninstall(r); Pop.Dismiss(); }
                        catch (System.ComponentModel.Win32Exception e) { Tune.Say(e.NativeErrorCode == 1223 ? "Nothing changed: permission was not given." : e.Message); }
                        catch (Exception e) { Tune.Say(e.Message); }
                        Tune.Apps = null;
                    });
                    b.Height = 26; b.Padding = new Thickness(9, 0, 9, 0); b.Label = "Uninstall " + r.Name; del = b;
                }
                to.Children.Add(U.Split(null, U.Col(U.Text(r.Name, 12.5, T.Fg), U.Text(r.SizeText + "  ·  last used " + (r.LastUsed.HasValue ? r.UsedText : "unknown"), 11, T.Fg2)).M(4, 0, 8, 0), del).M(0, 3, 6, 3));
            }
        }
    }
}
