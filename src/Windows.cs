using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;

namespace FragTunes
{
    static class Resource
    {
        public static Stream Open(string name)
        {
            var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
            if (stream == null) throw new ArgumentException("Missing resource " + name);
            return stream;
        }

        public static object LoadXaml(string name)
        {
            using (var stream = Open(name)) return XamlReader.Load(stream);
        }
    }

    static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct Rect { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr window, int index, int value);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    }

    /// <summary>
    /// Finds out whether CS2 is the active window. It only asks Windows for the window's process
    /// name; the game process is never opened, read or modified.
    /// </summary>
    class GameWatcher
    {
        IntPtr lastWindow;
        bool lastResult;

        public bool IsActive(out Native.Rect area)
        {
            area = new Native.Rect();
            var window = Native.GetForegroundWindow();
            if (window == IntPtr.Zero) return false;
            if (window != lastWindow)
            {
                lastWindow = window;
                lastResult = false;
                uint pid;
                Native.GetWindowThreadProcessId(window, out pid);
                try
                {
                    using (var process = Process.GetProcessById((int)pid))
                        lastResult = process.ProcessName.Equals("cs2", StringComparison.OrdinalIgnoreCase);
                }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
            }
            return lastResult && Native.GetWindowRect(window, out area) && area.Bottom - area.Top > 200;
        }
    }

    /// <summary>The click-through window that floats over the game.</summary>
    class OverlayWindow : Window
    {
        const double Pad = 12; // room for text shadows

        public readonly OverlayView View = new OverlayView();
        readonly ScaleTransform zoom = new ScaleTransform(1, 1);
        IntPtr handle;
        bool shown;

        public OverlayWindow()
        {
            Title = "FragTunes Overlay";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            IsHitTestVisible = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            Left = Top = -10000;
            Content = new Border { Padding = new Thickness(Pad), LayoutTransform = zoom, Child = View };
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            handle = new WindowInteropHelper(this).Handle;
            // LAYERED | TRANSPARENT (click-through) | TOOLWINDOW (not in alt-tab) | NOACTIVATE
            Native.SetWindowLong(handle, -20, Native.GetWindowLong(handle, -20) | 0x80000 | 0x20 | 0x80 | 0x8000000);
        }

        public void SetShown(bool show)
        {
            if (show == shown) return;
            shown = show;
            if (show) { Show(); View.Enter(); }
            else View.Leave(Hide);
        }

        public void Place(Settings s, Native.Rect area)
        {
            if (!shown) return;
            // Sizes are designed for 1080p and grow with the game's resolution.
            double unit = (area.Bottom - area.Top) / 1080.0;
            double dpi = PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice.M11;
            double target = s.Scale * unit / dpi;
            if (Math.Abs(zoom.ScaleX - target) > 0.001)
            {
                zoom.ScaleX = zoom.ScaleY = target;
                UpdateLayout();
            }
            Opacity = s.Opacity;

            Native.Rect mine;
            Native.GetWindowRect(handle, out mine);
            double w = mine.Right - mine.Left, h = mine.Bottom - mine.Top;
            double pad = Pad * s.Scale * unit, dx = s.OffsetX * unit - pad, dy = s.OffsetY * unit - pad;

            double x = s.Position.EndsWith("Left") ? area.Left + dx
                : s.Position.EndsWith("Right") ? area.Right - w - dx
                : (area.Left + area.Right - w) / 2;
            double y = s.Position.StartsWith("Top") ? area.Top + dy
                : s.Position.StartsWith("Bottom") ? area.Bottom - h - dy
                : (area.Top + area.Bottom - h) / 2;
            // TOPMOST; NOSIZE | NOACTIVATE
            Native.SetWindowPos(handle, new IntPtr(-1), (int)Math.Round(x), (int)Math.Round(y), 0, 0, 0x11);
        }
    }

    /// <summary>Hosts ui/SettingsWindow.xaml. Controls bind straight to <see cref="Settings"/>.</summary>
    class SettingsWindow : Window
    {
        public readonly OverlayView Preview = new OverlayView();

        public SettingsWindow(Settings settings)
        {
            Title = "FragTunes";
            Width = 980;
            Height = 700;
            MinWidth = 860;
            MinHeight = 520;
            Background = new SolidColorBrush(Color.FromRgb(0x12, 0x14, 0x18));
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Icon = System.Windows.Media.Imaging.BitmapFrame.Create(Resource.Open("icon.ico"),
                System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);

            var ui = (FrameworkElement)Resource.LoadXaml("SettingsWindow.xaml");
            Content = ui;
            var fonts = (ComboBox)ui.FindName("Fonts");
            fonts.ItemsSource = System.Windows.Media.Fonts.SystemFontFamilies.Select(f => f.Source).OrderBy(n => n).ToList();
            ((Border)ui.FindName("PreviewHost")).Child = Preview;

            var startup = (CheckBox)ui.FindName("Startup");
            startup.IsChecked = StartWithWindows.Enabled;
            startup.Click += delegate { StartWithWindows.Enabled = startup.IsChecked == true; };
            ((Button)ui.FindName("Reset")).Click += delegate { settings.CopyFrom(new Settings()); };
            DataContext = settings;

            Preview.Apply(settings);
            settings.PropertyChanged += OnSettingChanged;
            Closed += delegate { settings.PropertyChanged -= OnSettingChanged; };
        }

        void OnSettingChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            Preview.Apply((Settings)sender);
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            int dark = 1;
            Native.DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref dark, 4);
        }
    }

    static class StartWithWindows
    {
        const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static bool Enabled
        {
            get
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(KeyPath))
                    return key != null && key.GetValue("FragTunes") != null;
            }
            set
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(KeyPath))
                {
                    if (value) key.SetValue("FragTunes", "\"" + Assembly.GetExecutingAssembly().Location + "\" --quiet");
                    else key.DeleteValue("FragTunes", false);
                }
            }
        }
    }
}
