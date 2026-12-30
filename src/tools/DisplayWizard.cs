using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DisplayTuner
{
    /// <summary>By-eye calibration: measures the panel's real gamma per channel, its black threshold and its white.</summary>
    public class Wizard : Window
    {
        readonly Driver driver;
        readonly Action<PanelProfile> preview;
        public PanelProfile Result;
        int step;
        readonly TextBlock title = new TextBlock { FontSize = 26, FontWeight = FontWeights.SemiBold };
        readonly TextBlock help = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(0xB8, 0xB8, 0xB8)), FontSize = 15, Margin = new Thickness(0, 6, 0, 0), MinHeight = 64 };
        readonly Border stage = new Border { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        readonly StackPanel sliders = new StackPanel { Width = 560, HorizontalAlignment = HorizontalAlignment.Center };
        readonly Button back, next, cancel;

        static readonly string[] Titles = { "Find your black level", "Match the red patch", "Match the green patch", "Match the blue patch", "Set your white", "Your screen is measured" };
        static readonly string[] Helps = {
            "Sit straight in front of the screen and dim the room if you can. Raise the slider until the second bar from the left is only just visible. If you can already see it, leave the slider at zero.",
            "Lean back or half close your eyes so the thin lines blur together. Move the slider until the square in the middle disappears into the lines around it.",
            "The same again for green. Small movements matter here.",
            "And blue. This one is naturally harder to see, so take the point midway between too dark and too light.",
            "Hold a plain sheet of white paper beside the screen in daylight if you have it. Adjust until the grey looks neutral, with no colour of its own. Leaving both at zero trusts the panel's factory data.",
            "Every mode now uses these measurements. You can run this again at any time." };

        public Wizard(Driver d, PanelProfile current, FrameworkElement styles, Action<PanelProfile> onPreview)
        {
            driver = d; preview = onPreview; Result = current.Clone();
            Resources.MergedDictionaries.Add(styles.Resources);
            Title = "Calibrate by eye"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; WindowState = WindowState.Maximized; Topmost = true; ShowInTaskbar = false;
            Background = new SolidColorBrush(Color.FromRgb(0x1B, 0x1B, 0x1B)); Foreground = new SolidColorBrush(Color.FromRgb(0xE6, 0xE6, 0xE6));
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); FontSize = 14; UseLayoutRounding = true;

            back = new Button { Content = "Back", MinWidth = 90 };
            next = new Button { MinWidth = 120, Margin = new Thickness(8, 0, 0, 0), IsDefault = true };
            next.SetResourceReference(StyleProperty, "Primary");
            cancel = new Button { Content = "Cancel", MinWidth = 90, IsCancel = true };
            back.Click += (s, e) => Go(step - 1);
            next.Click += (s, e) => { if (step == 5) { Result.Calibrated = true; DialogResult = true; } else Go(step + 1); };

            var bar = new DockPanel { Margin = new Thickness(0, 24, 0, 0) };
            DockPanel.SetDock(cancel, Dock.Left);
            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            right.Children.Add(back); right.Children.Add(next);
            bar.Children.Add(cancel); bar.Children.Add(right);
            var root = new Grid { Margin = new Thickness(48, 36, 48, 36), MaxWidth = 980 };
            foreach (var gl in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
                root.RowDefinitions.Add(new RowDefinition { Height = gl });
            var head = new StackPanel(); head.Children.Add(title); head.Children.Add(help);
            UIElement[] rows = { head, stage, sliders, bar };
            for (int i = 0; i < 4; i++) { Grid.SetRow(rows[i], i); root.Children.Add(rows[i]); }
            Content = root;
            Loaded += (s, e) => Go(0);
        }

        void Go(int n)
        {
            step = Math.Max(0, Math.Min(5, n));
            title.Text = Titles[step]; help.Text = Helps[step];
            back.Visibility = step == 0 ? Visibility.Hidden : Visibility.Visible;
            next.Content = step == 5 ? "Save calibration" : "Next";
            sliders.Children.Clear(); stage.Child = null;
            // Gamma is measured on the raw panel; black and white are judged with the profile applied.
            driver.SetBypass(step >= 1 && step <= 3 ? Bypass.Identity : Bypass.ProfileOnly);
            preview(Result);
            if (step == 0)
            {
                stage.Child = BlackBars();
                Add("Lift", 0, 16, 0.25, Result.Lift, v => { Result.Lift = v; preview(Result); }, v => v.ToString("0.0"));
            }
            else if (step <= 3)
            {
                int ch = step - 1;
                var patch = new Border();
                stage.Child = Lines(ch, patch);
                Action<double> paint = g => patch.Background = new SolidColorBrush(Level(ch, Math.Pow(0.5, 1 / g)));
                paint(Result.Native[ch]);
                Add("Brightness of the square", 1.6, 2.9, 0.01, Result.Native[ch], v => { Result.Native[ch] = v; paint(v); }, v => "gamma " + v.ToString("0.00"));
            }
            else if (step == 4)
            {
                stage.Child = Greys();
                Add("Cooler or warmer", -50, 50, 1, Result.TrimWarm, v => { Result.TrimWarm = v; preview(Result); }, Signed);
                Add("Greener or pinker", -50, 50, 1, Result.TrimTint, v => { Result.TrimTint = v; preview(Result); }, Signed);
            }
            else
            {
                stage.Child = new TextBlock
                {
                    FontSize = 17, LineHeight = 30,
                    Text = string.Format("Red gamma {0:0.00}\nGreen gamma {1:0.00}\nBlue gamma {2:0.00}\nBlack lift {3:0.0}\nWhite trim {4}, {5}",
                        Result.Native[0], Result.Native[1], Result.Native[2], Result.Lift, Signed(Result.TrimWarm), Signed(Result.TrimTint))
                };
            }
        }
        static string Signed(double v) { return v.ToString("+0;-0;0"); }

        void Add(string label, double min, double max, double tick, double val, Action<double> set, Func<double, string> show)
        {
            var row = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            var num = new TextBlock { Text = show(val) };
            DockPanel.SetDock(num, Dock.Right);
            row.Children.Add(num); row.Children.Add(new TextBlock { Text = label });
            var s = new Slider { Minimum = min, Maximum = max, SmallChange = tick, LargeChange = tick * 5, TickFrequency = tick, IsSnapToTickEnabled = true, Value = val, Margin = new Thickness(0, 6, 0, 0) };
            AutomationProperties.SetName(s, label);
            s.ValueChanged += (o, e) => { num.Text = show(e.NewValue); set(e.NewValue); };
            sliders.Children.Add(row); sliders.Children.Add(s);
            if (sliders.Children.Count == 2) s.Loaded += (o, e) => s.Focus();
        }

        static Color Level(int ch, double v)
        {
            byte b = (byte)Math.Round(v * 255);
            return Color.FromRgb(ch == 0 ? b : (byte)0, ch == 1 ? b : (byte)0, ch == 2 ? b : (byte)0);
        }

        UIElement Lines(int ch, Border patch)
        {
            var src = PresentationSource.FromVisual(this);
            double scale = src == null ? 1 : src.CompositionTarget.TransformToDevice.M11;
            int n = (int)(330 * scale) / 2 * 2, full = 255 << (16 - 8 * ch);
            var px = new int[n * n];
            for (int y = 0; y < n; y += 2) for (int x = 0; x < n; x++) px[y * n + x] = full;
            var bmp = BitmapSource.Create(n, n, 96, 96, PixelFormats.Bgr32, null, px, n * 4);
            var img = new Image { Source = bmp, Width = n / scale, Height = n / scale, Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor);
            patch.Width = patch.Height = 130;
            var g = new Grid { Width = n / scale, Height = n / scale, SnapsToDevicePixels = true };
            g.Children.Add(img); g.Children.Add(patch);
            return g;
        }

        static UIElement BlackBars()
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Black, Width = 760, Height = 320 };
            foreach (int v in new[] { 1, 3, 5, 8, 12, 18, 26 })
                p.Children.Add(new Border { Width = 78, Margin = new Thickness(15, 50, 15, 50), Background = new SolidColorBrush(Color.FromRgb((byte)v, (byte)v, (byte)v)) });
            return p;
        }
        static UIElement Greys()
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (int v in new[] { 60, 110, 160, 210, 255 })
                p.Children.Add(new Border { Width = 150, Height = 300, Background = new SolidColorBrush(Color.FromRgb((byte)v, (byte)v, (byte)v)) });
            return p;
        }
    }
}
