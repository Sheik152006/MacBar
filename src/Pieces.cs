using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace MacBar
{
    /// <summary>Parts shared by the tool panels, and their tiles in Control Center.</summary>
    static partial class Panels
    {
        /// <summary>"wifi:2" and "tuneup:1" open a panel on a given tab, for shortcuts.</summary>
        public static string Tab(string id)
        {
            int k = id.IndexOf(':'), n;
            if (k < 0 || id.StartsWith("menu") || !int.TryParse(id.Substring(k + 1), out n)) return id;
            string p = id.Substring(0, k); n = Math.Max(0, n);
            if (p == "wifi") wifiTab = Math.Min(3, n); else if (p == "tuneup") tuneTab = Math.Min(4, n); else if (p == "display") tuneOpen = n > 0;
            return p;
        }

        /// <summary>The tallest a scrolling area may be on this screen.</summary>
        static double Room(double want) { return Math.Min(want, SystemParameters.PrimaryScreenHeight - Cfg.BarHeight - (App.DockWin != null && App.DockWin.IsVisible ? App.DockWin.Space : 0) - 150); }

        static FrameworkElement Top(string title, UIElement right)
        {
            Btn back = new Btn("\uE76B", 11, 26, T.Fg, delegate { App.Bar.Open("control", false); }); back.Label = "Back to Control Center";
            return U.Split(back, U.Text(title, 14, T.Fg, true).M(4, 0, 0, 0), right).M(-4, -2, 4, 8);
        }

        static FrameworkElement Tabs(string[] names, Func<int> cur, Action<int> go)
        {
            Border c = new Border(); c.Background = T.Track; c.CornerRadius = new CornerRadius(8); c.Padding = new Thickness(2); c.Margin = new Thickness(0, 0, 4, 10);
            UniformGrid g = new UniformGrid(); g.Rows = 1; c.Child = g; Btn[] all = new Btn[names.Length];
            Action paint = delegate
            {
                for (int i = 0; i < all.Length; i++) { bool on = i == cur(); all[i].Hover = on ? T.Accent : T.TileHover; all[i].SetNormal(on ? T.Accent : Brushes.Transparent); ((TextBlock)all[i].Child).Foreground = on ? T.White : T.Fg; }
            };
            for (int i = 0; i < names.Length; i++)
            {
                int n = i; TextBlock t = U.Text(names[i], 12, T.Fg); t.HorizontalAlignment = HorizontalAlignment.Center;
                all[i] = new Btn(t, 6, delegate { go(n); paint(); }); all[i].Height = 26; all[i].Label = names[i]; g.Children.Add(all[i]);
            }
            paint();
            return c;
        }

        static FrameworkElement Choice(string[] names, int cur, int columns, Action<int> pick)
        {
            UniformGrid g = new UniformGrid(); g.Columns = columns; g.Margin = new Thickness(-2, 0, 2, 2);
            for (int i = 0; i < names.Length; i++)
            {
                int n = i; Btn b = Chip(names[i], delegate { if (n != cur) pick(n); }); b.Height = 28; b.Margin = new Thickness(2); ((TextBlock)b.Child).FontSize = 12;
                if (i == cur) { b.Hover = T.Accent; b.SetNormal(T.Accent); ((TextBlock)b.Child).Foreground = T.White; }
                g.Children.Add(b);
            }
            return g;
        }

        static TextBlock Wrap(string s, Brush b) { TextBlock t = U.Text(s, 12, b).M(4, 4, 8, 6); t.TextWrapping = TextWrapping.Wrap; t.TextTrimming = TextTrimming.None; return t; }

        static FrameworkElement Pair(FrameworkElement a, FrameworkElement b)
        {
            UniformGrid g = new UniformGrid(); g.Columns = 2; g.Margin = new Thickness(-3, 5, 1, 1);
            g.Children.Add(a.M(3, 0, 3, 0)); g.Children.Add(b.M(3, 0, 3, 0));
            return g;
        }

        /// <summary>A button that asks for a second click before doing something that can't easily be undone.</summary>
        static Btn Confirm(string s, Action a, string ask = "Click again")
        {
            Btn b = null; bool armed = false;
            b = Chip(s, delegate
            {
                if (!armed) { armed = true; ((TextBlock)b.Child).Text = ask; ((TextBlock)b.Child).Foreground = T.White; b.Hover = T.Red; b.SetNormal(T.Red); return; }
                a();
            });
            return b;
        }

        static Btn Mini(string glyph, string label, Action a) { Btn b = new Btn(glyph, 11, 26, T.Fg2, a); b.Tip = label; return b; }

        static Border Dot(string glyph, bool on)
        {
            Border d = new Border(); d.Width = d.Height = 28; d.CornerRadius = new CornerRadius(14); d.Background = on ? T.Accent : T.Track; d.Child = U.Icon(glyph, 13, on ? T.White : T.Fg); d.VerticalAlignment = VerticalAlignment.Center;
            return d;
        }

        static FrameworkElement Stat(string name, string value) { return U.Col(U.Text(value, 13, T.Fg, true), U.Text(name, 11, T.Fg2)); }

        static FrameworkElement Finding(int level, string title, string detail)
        {
            TextBlock i = U.Icon(level == 0 ? "\uE73E" : "\uE7BA", 13, level == 0 ? T.Green : level == 1 ? T.Orange : T.Red); i.VerticalAlignment = VerticalAlignment.Top; i.Margin = new Thickness(4, 3, 0, 0);
            TextBlock d = U.Text(detail, 11.5, T.Fg2), t = U.Text(title, 12.5, T.Fg); d.TextWrapping = t.TextWrapping = TextWrapping.Wrap;
            return U.Split(i, U.Col(t, d).M(10, 0, 8, 0), null).M(0, 4, 0, 4);
        }

        static FrameworkElement Opt(string title, string sub, bool on, Action<bool> set)
        {
            TextBlock s = U.Text(sub, 11, T.Fg2); s.TextWrapping = TextWrapping.Wrap;
            return U.Split(null, U.Col(U.Text(title, 12.5, T.Fg), s).M(0, 0, 10, 0), new Switch(title, on, set)).M(0, 4, 0, 4);
        }

        /// <summary>Control Center's row of tools. The live text is read once, when the panel opens.</summary>
        static FrameworkElement Tools()
        {
            UniformGrid g = new UniformGrid(); g.Rows = 1; g.Margin = new Thickness(-4, 8, -4, 0);
            Screen.Load();
            g.Children.Add(Tool("\uE7F4", "Display", Screen.On ? Screen.Cur.Name : "Tuning off", "display"));
            g.Children.Add(Tool("\uEC05", "Wi-Fi tools", Wifi.Sharing ? "Sharing on" : "Speed, repair", "wifi"));
            N.MEMSTAT m = Stats.Memory();
            g.Children.Add(Tool("\uE9D9", "PC Tune-Up", m.Load + "% memory", "tuneup"));
            return g;
        }

        static FrameworkElement Tool(string glyph, string name, string sub, string id)
        {
            TextBlock i = U.Icon(glyph, 17, T.Accent), n = U.Text(name, 12, T.Fg, true), s = U.Text(sub, 11, T.Fg2);
            n.HorizontalAlignment = s.HorizontalAlignment = HorizontalAlignment.Center;
            Btn b = new Btn(U.Col(i, n.M(0, 5, 0, 0), s), 12, delegate { App.Bar.Open(id, false); });
            b.SetNormal(T.Tile); b.Padding = new Thickness(4, 9, 4, 8); b.Margin = new Thickness(4, 0, 4, 0); b.Label = name + ", " + sub;
            return b;
        }
    }
}
