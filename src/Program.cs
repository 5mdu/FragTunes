using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("FragTunes")]
[assembly: AssemblyProduct("FragTunes")]
[assembly: AssemblyDescription("Now playing overlay and crosshair for games")]
[assembly: AssemblyVersion("1.1.1.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace FragTunes
{
    class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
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
                app.Resources = (ResourceDictionary)Resource.LoadXaml("Controls.xaml");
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
        readonly AudioLevel audio = new AudioLevel();
        readonly OverlayWindow overlay = new OverlayWindow();
        readonly Track demo = Track.Demo();
        readonly DispatcherTimer timer, saveTimer;
        readonly Forms.NotifyIcon tray;
        readonly RegisteredWaitHandle waiter;
        readonly bool useDemo;
        readonly double exitAfter;
        readonly DateTime started = DateTime.UtcNow;

        readonly CrosshairWindow crosshair = new CrosshairWindow();
        readonly Hotkeys hotkeys = new Hotkeys();
        SettingsWindow window;
        WelcomeWindow welcome;
        TrayMenu menu;
        DateTime menuClosed;
        Native.Rect area;
        Track track;
        DateTime songSince = DateTime.UtcNow;
        int tick;
        bool reading, snappy = true, crosshairChanged, applyQueued, wasInGame;
        readonly string settingsPath;

        public Controller(Application app, string settingsPath, EventWaitHandle openSettings, string[] args)
        {
            this.app = app;
            this.settingsPath = settingsPath;
            bool firstRun = !File.Exists(settingsPath);
            settings = Settings.Load(settingsPath);
            useDemo = args.Contains("--demo");
            double.TryParse(Program.Value(args, "--exit-after"), out exitAfter);
            Music.Loudness = audio.Read;
            Music.Bands = new Spectrum(audio).Read;
            overlay.View.Apply(settings);

            saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            saveTimer.Tick += delegate { SaveNow(); };
            settings.PropertyChanged += (s, e) =>
            {
                saveTimer.Stop();
                saveTimer.Start();
                if (e.PropertyName == "Shortcuts") { hotkeys.Set(settings.Shortcuts); return; }
                if (e.PropertyName.StartsWith("Crosshair")) { crosshairChanged = true; return; }
                if (e.PropertyName == "Theme" || applyQueued) return;
                // One click or drag can change several things. Draw the result once, with the next frame.
                applyQueued = true;
                app.Dispatcher.BeginInvoke(new Action(delegate
                {
                    applyQueued = false;
                    overlay.View.Apply(settings);
                    overlay.Place(settings, area, true);
                }), DispatcherPriority.Render);
            };

            hotkeys.Pressed += OnHotkey;
            hotkeys.Set(settings.Shortcuts);

            using (var icon = Resource.Open("icon.ico"))
                tray = new Forms.NotifyIcon { Icon = new System.Drawing.Icon(icon, Forms.SystemInformation.SmallIconSize), Text = "FragTunes", Visible = true };
            tray.MouseUp += (s, e) => { if (e.Button == Forms.MouseButtons.Right) OpenMenu(); };
            tray.DoubleClick += delegate { OpenSettings(); };

            waiter = ThreadPool.RegisterWaitForSingleObject(openSettings,
                delegate { app.Dispatcher.BeginInvoke(new Action(Greet)); }, null, -1, false);

            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            timer.Tick += delegate { Tick(); };
            timer.Start();
            app.Exit += delegate { SaveNow(); };
            app.SessionEnding += delegate { SaveNow(); };

            if (firstRun) settings.Save(settingsPath);
            if ((firstRun || !args.Contains("--quiet")) && !args.Contains("--no-window"))
                app.Dispatcher.BeginInvoke(new Action(Greet));
        }

        void OnHotkey(int key)
        {
            if (key == 0) settings.OverlayOn = !settings.OverlayOn;
            else SendCommand(key == 1 ? MediaReader.Command.Previous : key == 2 ? MediaReader.Command.PlayPause : MediaReader.Command.Next);
        }

        /// <summary>Changes are saved shortly after the last one, or right away when something closes.</summary>
        void SaveNow()
        {
            if (!saveTimer.IsEnabled) return;
            saveTimer.Stop();
            settings.Save(settingsPath);
        }

        /// <summary>Welcome animation, then the settings. Skipped when a game is in front.</summary>
        void Greet()
        {
            Native.Rect ignored;
            if (window != null || welcome != null || game.IsActive(settings, out ignored)) { OpenSettings(); return; }
            welcome = new WelcomeWindow(settings, track != null ? track.Art : demo.Art, settings.Welcomed);
            settings.Welcomed = true;
            welcome.Closed += delegate { welcome = null; };
            welcome.Play(OpenSettings);
        }

        /// <summary>In game, Windows should always pick the game over this app when both want the CPU.</summary>
        void SetSnappy(bool on)
        {
            snappy = on;
            using (var me = System.Diagnostics.Process.GetCurrentProcess())
                me.PriorityClass = on ? System.Diagnostics.ProcessPriorityClass.Normal : System.Diagnostics.ProcessPriorityClass.BelowNormal;
            Native.SetEfficiencyMode(!on);
        }

        void OpenMenu()
        {
            // The same click that closes an open menu should not open it again.
            if (menu != null || (DateTime.UtcNow - menuClosed).TotalMilliseconds < 200) return;
            menu = new TrayMenu(settings);
            menu.ShowTrack(track);
            menu.CommandSent += SendCommand;
            menu.SettingsRequested += OpenSettings;
            menu.ExitRequested += () => app.Shutdown();
            menu.Closed += delegate { menu = null; menuClosed = DateTime.UtcNow; };
            menu.Open(Forms.Cursor.Position);
        }

        async void SendCommand(MediaReader.Command command)
        {
            try { await media.Send(command); }
            catch (Exception e) { Log.Write("The player did not accept the command", e); }
        }

        void OpenSettings()
        {
            if (window == null)
            {
                window = new SettingsWindow(settings);
                window.CommandSent += SendCommand;
                window.Closed += delegate { window = null; songSince = DateTime.UtcNow; SaveNow(); };
                window.ShowTrack(track ?? demo);
                window.Show();
            }
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
        }

        void Tick()
        {
            if (exitAfter > 0 && (DateTime.UtcNow - started).TotalSeconds > exitAfter) { app.Shutdown(); return; }
            // Look for song changes every second, or less often while nothing is on screen.
            bool idle = !overlay.IsVisible && window == null && menu == null;
            if (tick++ % (idle ? 8 : 4) == 0 && !reading) ReadSong();

            bool inGame = game.IsActive(settings, out area);
            if (!inGame)
            {
                var screen = Forms.Screen.PrimaryScreen.Bounds;
                area = new Native.Rect { Left = screen.Left, Top = screen.Top, Right = screen.Right, Bottom = screen.Bottom };
            }

            if (demo.CurrentPosition() >= demo.Length) { demo.Position = TimeSpan.Zero; demo.Stamp = DateTime.UtcNow; }

            // In pop-up mode, also show what is playing when a game comes to the front.
            if (inGame && !wasInGame) songSince = DateTime.UtcNow;
            wasInGame = inGame;
            LiveBars.Paused = inGame;

            // While the settings are open or the overlay is unlocked it is always up, so changes can be seen in place.
            bool open = window != null && window.WindowState != WindowState.Minimized;
            bool editing = (open || settings.CanDrag) && !inGame;
            var song = track ?? (editing ? demo : null);
            // Snappy while the settings are open, out of the way the rest of the time.
            if (editing != snappy) SetSnappy(editing);
            bool visible = settings.OverlayOn && song != null;
            if (visible && !editing)
                visible = (inGame || settings.ShowIn == "Everywhere")
                    && (song.Playing || !settings.HideWhenPaused)
                    && (settings.ShowWhen == "Always" || (DateTime.UtcNow - songSince).TotalSeconds < settings.ShowSeconds);
            if (visible)
            {
                overlay.View.Show(song);
                overlay.SetShown(true);
                overlay.Place(settings, area);
            }
            else overlay.SetShown(false);
            // Only grabbable outside of games, so it can never swallow a click while playing.
            overlay.SetMovable(settings.CanDrag && visible && !inGame);
            crosshair.Update(settings, settings.CrosshairOn && inGame, area, crosshairChanged);
            crosshairChanged = false;
            if (open) window.ShowTrack(track ?? demo);
        }

        async void ReadSong()
        {
            reading = true;
            try
            {
                var next = useDemo ? demo : await media.Read(settings.IgnoreBrowsers);
                if (next != null && (track == null || track.Key != next.Key)) songSince = DateTime.UtcNow;
                track = next;
                audio.Follow(next != null ? next.AppId : null);
                if (menu != null) menu.ShowTrack(track);
            }
            catch (Exception e) { Log.Write("Could not read the current song", e); }
            finally { reading = false; }
        }

        public void Dispose()
        {
            timer.Stop();
            waiter.Unregister(null);
            hotkeys.Dispose();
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
            app.Resources = (ResourceDictionary)Resource.LoadXaml("Controls.xaml");
            app.Startup += async delegate
            {
                try
                {
                    foreach (var name in new[] { "Cover", "Wave", "Vinyl", "Minimal", "Ticker", "Poster", "Cover-glass", "Wave-glass", "Vinyl-glass" })
                    {
                        string style = name.Split('-')[0];
                        var view = new OverlayView { Opacity = 1, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                        view.Apply(name == style ? new Settings { Style = style } : new Settings { Style = style, Background = "Glass", Corners = 32 });
                        var stage = new Border { Width = 460, Height = style == "Poster" ? 300 : 150, Child = view, Background = (Brush)Resource.LoadXaml("Stage.xaml") };
                        view.Show(Track.Demo());
                        Layout(stage);
                        Save(stage, 460, stage.Height, Path.Combine(folder, "style-" + name.ToLowerInvariant() + ".png"));
                    }

                    var window = new SettingsWindow(new Settings())
                    {
                        ShowActivated = false, ShowInTaskbar = false, Left = -12000, Top = 0,
                        WindowStartupLocation = WindowStartupLocation.Manual
                    };
                    window.ShowTrack(Track.Demo());
                    window.Show();
                    var ui = (FrameworkElement)window.Content;
                    var tabs = (ListBox)ui.FindName("Tabs");
                    foreach (var name in new[] { "settings", "settings-color", "settings-position", "settings-crosshair", "settings-behavior" })
                    {
                        await Task.Delay(1000);
                        Save(ui, ui.ActualWidth, ui.ActualHeight, Path.Combine(folder, name + ".png"));
                        tabs.SelectedIndex++;
                    }

                    var hello = new WelcomeWindow(new Settings(), Artwork.Demo(), false) { ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -12000, Top = 0 };
                    hello.Play(delegate { });
                    await Task.Delay(1300);
                    ui = (FrameworkElement)hello.Content;
                    Save(ui, ui.ActualWidth + 60, ui.ActualHeight + 60, Path.Combine(folder, "welcome.png"));

                    var menu = new TrayMenu(new Settings()) { ShowActivated = false, Left = -12000, Top = 0 };
                    menu.ShowTrack(Track.Demo());
                    menu.Show();
                    await Task.Delay(700);
                    ui = (FrameworkElement)menu.Content;
                    Save(ui, ui.ActualWidth + 36, ui.ActualHeight + 36, Path.Combine(folder, "tray-menu.png"));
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
