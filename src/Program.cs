using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("FragTunes")]
[assembly: AssemblyProduct("FragTunes")]
[assembly: AssemblyDescription("Now playing overlay for CS2")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace FragTunes
{
    class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            // 30 fps is plenty here and leaves the GPU to the game.
            Timeline.DesiredFrameRateProperty.OverrideMetadata(typeof(Timeline), new FrameworkPropertyMetadata(30));

            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FragTunes");
            string settingsPath = Value(args, "--settings") ?? Path.Combine(folder, "settings.json");
            Log.Path = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath)), "fragtunes.log");

            string renderTo = Value(args, "--render");
            if (renderTo != null) { Screenshots.Render(renderTo); return 0; }

            string id = Value(args, "--instance") ?? "FragTunes";
            bool first;
            using (var openSettings = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\" + id + ".OpenSettings", out first))
            {
                // Starting the app again just brings up the settings of the running copy.
                if (!first) { openSettings.Set(); return 0; }
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.DispatcherUnhandledException += (s, e) => { Log.Write("Unexpected error", e.Exception); e.Handled = true; };
                using (new Controller(app, settingsPath, openSettings, args)) app.Run();
            }
            return 0;
        }

        public static string Value(string[] args, string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
    }

    /// <summary>Ties the pieces together: polls the song, decides visibility, owns the tray icon.</summary>
    class Controller : IDisposable
    {
        readonly Application app;
        readonly Settings settings;
        readonly MediaReader media = new MediaReader();
        readonly GameWatcher game = new GameWatcher();
        readonly OverlayWindow overlay = new OverlayWindow();
        readonly Track demo = Track.Demo();
        readonly DispatcherTimer timer, saveTimer;
        readonly Forms.NotifyIcon tray;
        readonly RegisteredWaitHandle waiter;
        readonly bool useDemo;
        readonly double exitAfter;
        readonly DateTime started = DateTime.UtcNow;

        SettingsWindow window;
        Track track;
        DateTime songSince = DateTime.UtcNow;
        int tick;
        bool reading, enabled = true;

        public Controller(Application app, string settingsPath, EventWaitHandle openSettings, string[] args)
        {
            this.app = app;
            bool firstRun = !File.Exists(settingsPath);
            settings = Settings.Load(settingsPath);
            useDemo = args.Contains("--demo");
            double.TryParse(Program.Value(args, "--exit-after"), out exitAfter);
            overlay.View.Apply(settings);

            saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            saveTimer.Tick += delegate { saveTimer.Stop(); settings.Save(settingsPath); };
            settings.PropertyChanged += delegate
            {
                overlay.View.Apply(settings);
                saveTimer.Stop();
                saveTimer.Start();
            };

            using (var icon = Resource.Open("icon.ico"))
                tray = new Forms.NotifyIcon { Icon = new System.Drawing.Icon(icon, Forms.SystemInformation.SmallIconSize), Text = "FragTunes", Visible = true };
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Settings", null, delegate { OpenSettings(); });
            var toggle = new Forms.ToolStripMenuItem("Show overlay") { Checked = true, CheckOnClick = true };
            toggle.CheckedChanged += delegate { enabled = toggle.Checked; };
            menu.Items.Add(toggle);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Exit", null, delegate { app.Shutdown(); });
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { OpenSettings(); };

            waiter = ThreadPool.RegisterWaitForSingleObject(openSettings,
                delegate { app.Dispatcher.BeginInvoke(new Action(OpenSettings)); }, null, -1, false);

            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            timer.Tick += delegate { Tick(); };
            timer.Start();
            app.Exit += delegate { if (saveTimer.IsEnabled) settings.Save(settingsPath); };

            if (firstRun) settings.Save(settingsPath);
            if ((firstRun || !args.Contains("--quiet")) && !args.Contains("--no-window"))
                app.Dispatcher.BeginInvoke(new Action(OpenSettings));
        }

        void OpenSettings()
        {
            if (window == null)
            {
                window = new SettingsWindow(settings);
                window.Closed += delegate { window = null; };
                window.Preview.Show(track ?? demo);
                window.Show();
                window.Preview.Enter();
            }
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
        }

        void Tick()
        {
            if (exitAfter > 0 && (DateTime.UtcNow - started).TotalSeconds > exitAfter) { app.Shutdown(); return; }
            if (tick++ % 4 == 0 && !reading) ReadSong();

            Native.Rect area;
            bool inGame = game.IsActive(out area);
            if (!inGame)
            {
                var screen = Forms.Screen.PrimaryScreen.Bounds;
                area = new Native.Rect { Left = screen.Left, Top = screen.Top, Right = screen.Right, Bottom = screen.Bottom };
            }

            // While the settings are open the overlay is always up, so changes can be seen in place.
            bool editing = window != null && window.WindowState != WindowState.Minimized;
            var song = track ?? (editing ? demo : null);
            bool visible = enabled && song != null;
            if (visible && !editing)
                visible = (inGame || !settings.OnlyInGame)
                    && (song.Playing || !settings.HideWhenPaused)
                    && (settings.ShowSeconds < 1 || (DateTime.UtcNow - songSince).TotalSeconds < settings.ShowSeconds);

            if (visible)
            {
                overlay.View.Show(song);
                overlay.SetShown(true);
                overlay.Place(settings, area);
            }
            else overlay.SetShown(false);
            if (editing) window.Preview.Show(song);
        }

        async void ReadSong()
        {
            reading = true;
            try
            {
                var next = useDemo ? demo : await media.Read(settings.IgnoreBrowsers);
                if (next != null && (track == null || track.Key != next.Key)) songSince = DateTime.UtcNow;
                track = next;
            }
            catch (Exception e) { Log.Write("Could not read the current song", e); }
            finally { reading = false; }
        }

        public void Dispose()
        {
            timer.Stop();
            waiter.Unregister(null);
            tray.Visible = false;
            tray.Dispose();
        }
    }

    /// <summary>"--render folder" draws the README images from the real UI, without touching the desktop.</summary>
    static class Screenshots
    {
        public static void Render(string folder)
        {
            Directory.CreateDirectory(folder);
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Startup += async delegate
            {
                try
                {
                    foreach (var style in new[] { "Cover", "Vinyl", "Minimal", "Ticker" })
                    {
                        var view = new OverlayView { Opacity = 1, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                        view.Apply(new Settings { Style = style });
                        var stage = new Border { Width = 460, Height = 150, Child = view, Background = (Brush)Resource.LoadXaml("Stage.xaml") };
                        view.Show(Track.Demo());
                        Layout(stage);
                        view.UpdateProgress();
                        Layout(stage);
                        Save(stage, 460, 150, Path.Combine(folder, "style-" + style.ToLowerInvariant() + ".png"));
                    }

                    var window = new SettingsWindow(new Settings())
                    {
                        ShowActivated = false, ShowInTaskbar = false, Left = -12000, Top = 0, Height = 740,
                        WindowStartupLocation = WindowStartupLocation.Manual
                    };
                    window.Preview.Show(Track.Demo());
                    window.Show();
                    window.Preview.Enter();
                    await Task.Delay(1200);
                    var ui = (FrameworkElement)window.Content;
                    Save(ui, ui.ActualWidth, ui.ActualHeight, Path.Combine(folder, "settings.png"));
                    var scroll = (ScrollViewer)ui.FindName("Scroll");
                    scroll.ScrollToEnd();
                    await Task.Delay(300);
                    Save(ui, ui.ActualWidth, ui.ActualHeight, Path.Combine(folder, "settings-2.png"));
                }
                catch (Exception e) { File.WriteAllText(Path.Combine(folder, "error.txt"), e.ToString()); }
                app.Shutdown();
            };
            app.Run();
        }

        static void Layout(FrameworkElement e)
        {
            e.Measure(new Size(e.Width, e.Height));
            e.Arrange(new Rect(0, 0, e.Width, e.Height));
            e.UpdateLayout();
        }

        static void Save(Visual visual, double w, double h, string path)
        {
            var bitmap = new RenderTargetBitmap((int)(w * 2), (int)(h * 2), 192, 192, PixelFormats.Pbgra32);
            var background = new DrawingVisual();
            using (var dc = background.RenderOpen())
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x12, 0x14, 0x18)), null, new Rect(0, 0, w, h));
            bitmap.Render(background);
            bitmap.Render(visual);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(path)) png.Save(file);
        }
    }
}
