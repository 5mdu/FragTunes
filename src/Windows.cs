using System;
using System.Collections.Generic;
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

        [StructLayout(LayoutKind.Sequential)]
        public struct Pt { public int X, Y; }

        [DllImport("user32.dll")] public static extern bool GetCursorPos(out Pt point);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr window, int index, int value);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("kernel32.dll")] static extern bool SetProcessInformation(IntPtr process, int kind, ref PowerThrottling info, int size);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();

        [StructLayout(LayoutKind.Sequential)]
        struct PowerThrottling { public uint Version, ControlMask, StateMask; }

        /// <summary>
        /// Efficiency mode for FragTunes itself: Windows prefers slower cores for it and leaves the fast
        /// ones to the game. Older versions of Windows ignore this.
        /// </summary>
        public static void SetEfficiencyMode(bool on)
        {
            var info = new PowerThrottling { Version = 1, ControlMask = 1, StateMask = on ? 1u : 0u };
            SetProcessInformation(GetCurrentProcess(), 4, ref info, Marshal.SizeOf(info));
        }

        [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr window, int id);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    }

    /// <summary>
    /// Finds out whether a game is the active window. It only asks Windows for the window's process
    /// name, size and style; the game itself is never opened, read or modified.
    /// </summary>
    class GameWatcher
    {
        // Apps that are often fullscreen but are not games.
        static readonly HashSet<string> NotGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "explorer", "searchhost", "searchapp", "startmenuexperiencehost", "shellexperiencehost", "lockapp", "logonui",
            "applicationframehost", "textinputhost", "snippingtool", "screenclippinghost", "photos", "taskmgr",
            "chrome", "msedge", "firefox", "brave", "opera", "opera_gx", "vivaldi", "arc", "librewolf", "zen",
            "vlc", "mpv", "mpc-hc64", "mpc-be64", "potplayermini64", "wmplayer", "netflix", "plex", "spotify", "tidal", "applemusic",
            "discord", "slack", "teams", "ms-teams", "zoom", "obs64", "steam", "steamwebhelper", "epicgameslauncher", "battle.net",
            "riotclientux", "code", "cursor", "devenv", "rider64", "idea64", "windowsterminal", "powerpnt", "winword", "excel",
            "acrobat", "claude", "crosshairx", "nvidia overlay", "nvidia app", "vmware", "virtualboxvm", "mstsc", "fragtunes"
        };

        readonly HashSet<string> known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        DateTime knownRead;
        IntPtr lastWindow;
        string lastName = "";

        public bool IsActive(Settings settings, out Native.Rect area)
        {
            area = new Native.Rect();
            var window = Native.GetForegroundWindow();
            if (window == IntPtr.Zero) return false;
            if (window != lastWindow) { lastWindow = window; lastName = NameOf(window); }
            if (lastName == "" || !Native.GetWindowRect(window, out area) || area.Bottom - area.Top < 300) return false;

            if (lastName.Equals("cs2", StringComparison.OrdinalIgnoreCase)) return true;
            if (settings.ShowIn == "CS2") return false;
            foreach (var extra in settings.ExtraGames.Split(','))
            {
                string name = extra.Trim();
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
                if (name.Equals(lastName, StringComparison.OrdinalIgnoreCase)) return true;
            }
            if (NotGames.Contains(lastName)) return false;
            return KnownToWindows(lastName) || IsFullscreen(window, area);
        }

        static string NameOf(IntPtr window)
        {
            uint pid;
            Native.GetWindowThreadProcessId(window, out pid);
            try
            {
                using (var process = Process.GetProcessById((int)pid)) return process.ProcessName;
            }
            catch (ArgumentException) { return ""; }
            catch (InvalidOperationException) { return ""; }
        }

        /// <summary>Windows keeps its own list of games it has recognized, for the Game Bar.</summary>
        bool KnownToWindows(string name)
        {
            if (DateTime.UtcNow - knownRead > TimeSpan.FromMinutes(1))
            {
                knownRead = DateTime.UtcNow;
                known.Clear();
                try
                {
                    using (var children = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children"))
                        foreach (var id in children == null ? new string[0] : children.GetSubKeyNames())
                            using (var entry = children.OpenSubKey(id))
                            {
                                var path = entry == null ? null : entry.GetValue("MatchedExeFullPath") as string;
                                if (!string.IsNullOrEmpty(path)) known.Add(Path.GetFileNameWithoutExtension(path));
                            }
                }
                catch (Exception e) { Log.Write("Could not read the Windows game list", e); }
            }
            return known.Contains(name);
        }

        static bool IsFullscreen(IntPtr window, Native.Rect r)
        {
            const int Caption = 0xC00000;
            if ((Native.GetWindowLong(window, -16) & Caption) == Caption) return false;
            var screen = System.Windows.Forms.Screen.FromHandle(window).Bounds;
            return r.Left <= screen.Left && r.Top <= screen.Top && r.Right >= screen.Right && r.Bottom >= screen.Bottom;
        }
    }

    /// <summary>A see-through window above everything else that clicks pass through.</summary>
    class FloatingWindow : Window
    {
        const int ClickThrough = 0x20;
        protected IntPtr Handle;

        public FloatingWindow(string title)
        {
            Title = title;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            Left = Top = -10000;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            Handle = new WindowInteropHelper(this).Handle;
            // A see-through window drawn by the GPU has to be copied back to memory every frame, which makes
            // the game wait. Drawing this small area on the CPU keeps the GPU entirely free.
            HwndSource.FromHwnd(Handle).CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
            // LAYERED | TOOLWINDOW (not in alt-tab) | NOACTIVATE
            Native.SetWindowLong(Handle, -20, Native.GetWindowLong(Handle, -20) | 0x80000 | 0x80 | 0x8000000 | ClickThrough);
        }

        protected void SetClickThrough(bool on)
        {
            if (Handle == IntPtr.Zero) return;
            int style = Native.GetWindowLong(Handle, -20);
            Native.SetWindowLong(Handle, -20, on ? style | ClickThrough : style & ~ClickThrough);
        }

        protected void MoveTo(Point p)
        {
            // TOPMOST; NOSIZE | NOACTIVATE
            Native.SetWindowPos(Handle, new IntPtr(-1), (int)Math.Round(p.X), (int)Math.Round(p.Y), 0, 0, 0x11);
        }

        protected double Dpi { get { return PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice.M11; } }
    }

    /// <summary>The now playing panel. While the settings are open it can be dragged around.</summary>
    class OverlayWindow : FloatingWindow
    {
        const double Pad = 24; // room for the shadow and the slide-in

        public readonly OverlayView View = new OverlayView();
        readonly ScaleTransform zoom = new ScaleTransform(1, 1);
        readonly System.Windows.Shapes.Rectangle frame;
        bool shown, snap, gliding, movable, dragging;
        Native.Pt grabbed;
        Point at, goal, grabbedAt;
        Size size, lastContent;
        Native.Rect lastArea;
        DateTime raised;
        TimeSpan lastFrame;
        Settings settings;

        public OverlayWindow() : base("FragTunes Overlay")
        {
            // Nearly invisible fill, so gaps between the parts can be grabbed too.
            frame = new System.Windows.Shapes.Rectangle
            {
                Fill = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)), Stroke = Brushes.White, StrokeThickness = 1.5, RadiusX = 12, RadiusY = 12,
                StrokeDashArray = new DoubleCollection { 4, 3 }, Margin = new Thickness(-8), Visibility = Visibility.Collapsed
            };
            Content = new Border { Padding = new Thickness(Pad), LayoutTransform = zoom, Child = new Grid { Children = { frame, View } } };
            MouseLeftButtonDown += delegate
            {
                if (!movable || settings == null) return;
                Native.GetCursorPos(out grabbed);
                grabbedAt = at;
                dragging = CaptureMouse();
            };
            MouseMove += delegate { if (dragging) Drag(); };
            MouseLeftButtonUp += delegate { ReleaseMouseCapture(); };
            LostMouseCapture += delegate { dragging = false; };
        }

        public void SetMovable(bool on)
        {
            if (on == movable || Handle == IntPtr.Zero) return;
            movable = on;
            if (!on) ReleaseMouseCapture();
            SetClickThrough(!on);
            Cursor = on ? System.Windows.Input.Cursors.SizeAll : null;
            frame.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }

        void Drag()
        {
            Native.Pt cursor;
            Native.GetCursorPos(out cursor);
            double pad = PadPixels(lastArea), unit = (lastArea.Bottom - lastArea.Top) / 1080.0;
            double freeX = lastArea.Right - lastArea.Left - size.Width + 2 * pad, freeY = lastArea.Bottom - lastArea.Top - size.Height + 2 * pad;
            double x = grabbedAt.X + cursor.X - grabbed.X + pad - lastArea.Left, y = grabbedAt.Y + cursor.Y - grabbed.Y + pad - lastArea.Top;
            settings.CustomX = Snap(x, freeX, unit) / Math.Max(1, freeX);
            settings.CustomY = Snap(y, freeY, unit) / Math.Max(1, freeY);
            settings.Position = "Custom";
        }

        /// <summary>Sticks gently to the middle and to a neat distance from the edges.</summary>
        static double Snap(double value, double free, double unit)
        {
            foreach (var line in new[] { 24 * unit, free / 2, free - 24 * unit })
                if (Math.Abs(value - line) < 9 * unit) return line;
            return Math.Max(0, Math.Min(free, value));
        }

        double PadPixels(Native.Rect area) { return Pad * settings.Scale * (area.Bottom - area.Top) / 1080.0; }

        public void SetShown(bool show)
        {
            if (show == shown) return;
            shown = show;
            if (show) { snap = true; Show(); View.Enter(); }
            else View.Leave(Hide);
        }

        public void Place(Settings s, Native.Rect area, bool changed = false)
        {
            settings = s;
            if (!shown) return;
            // Nothing to do on most ticks. Now and then, make sure no other window has covered the overlay.
            var content = new Size(ActualWidth, ActualHeight);
            if (!snap && !changed && area.Equals(lastArea) && content == lastContent && DateTime.UtcNow - raised < TimeSpan.FromSeconds(3)) return;
            // Sizes are designed for 1080p and grow with the game's resolution.
            double unit = (area.Bottom - area.Top) / 1080.0;
            double dpi = Dpi;
            double target = s.Scale * unit / dpi;
            if (Math.Abs(zoom.ScaleX - target) > 0.001) zoom.ScaleX = zoom.ScaleY = target;
            View.CacheLayers(target * dpi);
            UpdateLayout();
            if (Opacity != s.Opacity) Opacity = s.Opacity;

            Native.Rect mine;
            Native.GetWindowRect(Handle, out mine);
            double w = mine.Right - mine.Left, h = mine.Bottom - mine.Top;
            double pad = PadPixels(area), dx = s.OffsetX * unit - pad, dy = s.OffsetY * unit - pad;

            double x = s.Position.EndsWith("Left") ? area.Left + dx
                : s.Position.EndsWith("Right") ? area.Right - w - dx
                : (area.Left + area.Right - w) / 2;
            double y = s.Position.StartsWith("Top") ? area.Top + dy
                : s.Position.StartsWith("Bottom") ? area.Bottom - h - dy
                : (area.Top + area.Bottom - h) / 2;

            if (s.Position == "Custom")
            {
                x = area.Left - pad + s.CustomX * (area.Right - area.Left - w + 2 * pad);
                y = area.Top - pad + s.CustomY * (area.Bottom - area.Top - h + 2 * pad);
            }

            goal = new Point(x, y);
            // Glide when only the position changed; jump when the size did, so the anchored corner stays still.
            if (snap || dragging || !s.Animations || w != size.Width || h != size.Height) { at = goal; StopGlide(); }
            else if ((goal - at).Length > 0.5) StartGlide();
            snap = false;
            size = new Size(w, h);
            lastArea = area;
            lastContent = new Size(ActualWidth, ActualHeight);
            raised = DateTime.UtcNow;
            MoveTo(at);
        }

        void StartGlide()
        {
            if (gliding) return;
            gliding = true;
            lastFrame = TimeSpan.Zero;
            CompositionTarget.Rendering += Glide;
        }

        void StopGlide()
        {
            if (!gliding) return;
            gliding = false;
            CompositionTarget.Rendering -= Glide;
        }

        void Glide(object sender, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime;
            if (now == lastFrame) return;
            double dt = lastFrame == TimeSpan.Zero ? 1 / 60.0 : Math.Min(0.05, (now - lastFrame).TotalSeconds);
            lastFrame = now;
            at += (goal - at) * (1 - Math.Exp(-dt * 13));
            if ((goal - at).Length < 0.5) { at = goal; StopGlide(); }
            MoveTo(at);
        }
    }

    /// <summary>
    /// Optional shortcuts that also work in a game. Windows delivers them, so no keyboard hook is needed
    /// and no other key is ever seen.
    /// </summary>
    class Hotkeys : IDisposable
    {
        const int Message = 0x312, F9 = 0x78;
        const uint AltControlNoRepeat = 0x4003;
        /// <summary>The shortcuts another app already uses, or null.</summary>
        public static string Taken;
        /// <summary>0 to 3: show or hide, previous, play or pause, next.</summary>
        public event Action<int> Pressed;
        HwndSource window;

        public void Set(bool on)
        {
            if (on == (window != null)) return;
            Taken = null;
            if (!on) { Dispose(); return; }
            window = new HwndSource(new HwndSourceParameters("FragTunes shortcuts") { WindowStyle = 0, ParentWindow = new IntPtr(-3) });
            window.AddHook(OnMessage);
            for (int i = 0; i < 4; i++)
                if (!Native.RegisterHotKey(window.Handle, i, AltControlNoRepeat, (uint)(F9 + i))) Taken = (Taken == null ? "F" : Taken + ", F") + (9 + i);
        }

        IntPtr OnMessage(IntPtr handle, int message, IntPtr id, IntPtr keys, ref bool handled)
        {
            if (message == Message && Pressed != null) { handled = true; Pressed(id.ToInt32()); }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            if (window == null) return;
            for (int i = 0; i < 4; i++) Native.UnregisterHotKey(window.Handle, i);
            window.Dispose();
            window = null;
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
