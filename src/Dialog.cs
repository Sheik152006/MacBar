using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace MacBar
{
    /// <summary>Small windows that take the keyboard, for the few things panels cannot do without typing.</summary>
    public static class Dlg
    {
        static Window Make(string title, FrameworkElement body)
        {
            Window w = new Window();
            w.Title = title; w.SizeToContent = SizeToContent.WidthAndHeight; w.ResizeMode = ResizeMode.NoResize; w.Topmost = true; w.ShowInTaskbar = false;
            w.WindowStartupLocation = WindowStartupLocation.CenterScreen; w.Background = T.Solid; w.FontFamily = T.Font; w.UseLayoutRounding = true;
            body.Margin = new Thickness(20, 16, 20, 18); body.Width = 340; w.Content = body;
            w.SourceInitialized += delegate { int d = T.Dark ? 1 : 0; N.DwmSetWindowAttribute(new WindowInteropHelper(w).Handle, 20, ref d, 4); };
            w.PreviewKeyDown += delegate(object s, System.Windows.Input.KeyEventArgs e) { if (e.Key == System.Windows.Input.Key.Escape) w.Close(); };
            return w;
        }

        static Btn Button(string text, bool main, Action a)
        {
            Btn b = new Btn(U.Text(text, 13, main ? T.White : T.Fg), 7, a);
            b.Padding = new Thickness(16, 6, 16, 6); b.Margin = new Thickness(8, 0, 0, 0); b.Focusable = true; b.Label = text;
            if (main) b.Hover = T.Accent; b.SetNormal(main ? T.Accent : T.Track);
            return b;
        }

        static TextBlock Note(string s) { TextBlock t = U.Text(s, 12.5, T.Fg2); t.TextWrapping = TextWrapping.Wrap; return t; }

        /// <summary>Asks for one line of text. Nothing typed here is stored or logged.</summary>
        public static void Ask(string title, string note, string value, bool secret, string ok, Action<string> done)
        {
            Control box; Func<string> read;
            if (secret) { PasswordBox p = new PasswordBox(); p.CaretBrush = T.Fg; box = p; read = delegate { return p.Password; }; }
            else { TextBox t = new TextBox(); t.Text = value ?? ""; t.CaretBrush = T.Fg; t.SelectAll(); box = t; read = delegate { return t.Text; }; }
            box.FontSize = 14; box.Padding = new Thickness(7, 6, 7, 6); box.Margin = new Thickness(0, 12, 0, 16); box.Background = T.Track; box.Foreground = T.Fg; box.BorderBrush = T.Fg3;
            AutomationProperties.SetName(box, title);
            StackPanel body = new StackPanel(); Window w = Make(title, body);
            TextBlock wrong = Note("Wi-Fi passwords have 8 to 63 characters."); wrong.Foreground = T.Red; wrong.Margin = new Thickness(0, -8, 0, 14); wrong.Visibility = Visibility.Collapsed;
            Action go = delegate { string v = read(); if (secret && !WifiKit.Wlan.IsKey(v)) { wrong.Visibility = Visibility.Visible; box.Focus(); return; } w.Close(); done(v); };
            box.KeyDown += delegate(object s, System.Windows.Input.KeyEventArgs e) { if (e.Key == System.Windows.Input.Key.Enter) go(); };
            StackPanel row = U.Row(Button("Cancel", false, w.Close), Button(ok, true, go)); row.HorizontalAlignment = HorizontalAlignment.Right;
            body.Children.Add(Note(note)); body.Children.Add(box); body.Children.Add(wrong); body.Children.Add(row);
            w.Show(); w.Activate(); box.Focus();
        }

        /// <summary>Runs in the elevated helper, which is the only process that ever sees the saved password.</summary>
        public static void ShowPassword(string net, string problem, string key)
        {
            new Application(); Cfg.Load(); T.Load();
            StackPanel body = new StackPanel(); Window w = Make("Wi-Fi password", body);
            body.Children.Add(Note(problem ?? "Saved password for " + net));
            if (key != null)
            {
                TextBox t = new TextBox(); t.Text = key; t.IsReadOnly = true; t.FontFamily = new FontFamily("Consolas"); t.FontSize = 18; t.TextWrapping = TextWrapping.Wrap;
                t.Padding = new Thickness(8); t.Margin = new Thickness(0, 12, 0, 0); t.Background = T.Track; t.Foreground = T.Fg; t.BorderBrush = T.Fg3;
                body.Children.Add(t);
            }
            Btn ok = Button("Close", true, w.Close); ok.HorizontalAlignment = HorizontalAlignment.Right; ok.Margin = new Thickness(0, 16, 0, 0);
            body.Children.Add(ok);
            w.ShowDialog();
        }
    }
}
