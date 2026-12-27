using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;

namespace FragTunes
{
    /// <summary>One set of colors for the app's own windows.</summary>
    class Theme
    {
        public readonly string Name;
        public readonly Color Base, Glow, Tint;

        Theme(string name, string back, string glow, string tint)
        {
            Name = name;
            Base = (Color)ColorConverter.ConvertFromString(back);
            Glow = (Color)ColorConverter.ConvertFromString(glow);
            Tint = (Color)ColorConverter.ConvertFromString(tint);
        }

        public static readonly Theme[] All =
        {
            new Theme("Midnight", "#0D111C", "#1D2C52", "#7FB2FF"), new Theme("Graphite", "#121315", "#2C2E33", "#E8E9EB"),
            new Theme("Forest", "#0C1411", "#17402F", "#63DBA0"), new Theme("Crimson", "#170D10", "#4F1724", "#FF7384"),
            new Theme("Violet", "#120E1D", "#38246B", "#B9A0FF"), new Theme("Ocean", "#09151A", "#0F4452", "#55D8E6"),
            new Theme("Sunset", "#190F12", "#59283A", "#FF9E6B"),
            new Theme("Gold", "#16120A", "#4C3B12", "#FFD166"), new Theme("Glass", "#10151F", "#3A4F6E", "#A9DCFF")
        };

        /// <summary>Null for "Album", which takes its colors from the current song.</summary>
        public static Theme Of(Settings s) { return s.Theme == "Album" ? null : All.FirstOrDefault(t => t.Name == s.Theme) ?? All[0]; }

        /// <summary>For the glass theme: thin enough to see the blurred desktop, dark enough to read on.</summary>
        public static readonly Brush Clear = MakeClear();

        static Brush MakeClear()
        {
            var brush = new LinearGradientBrush { EndPoint = new Point(1, 1) };
            foreach (var stop in new[] { "#6A2C3C54", "#8C111722", "#9A0D1119", "#78263448" })
                brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(stop), brush.GradientStops.Count / 3.0));
            brush.Freeze();
            return brush;
        }

        public Brush Backdrop
        {
            get
            {
                var brush = new RadialGradientBrush(Glow, Base) { GradientOrigin = new Point(0.75, 0), Center = new Point(0.75, 0), RadiusX = 0.95, RadiusY = 1.1 };
                brush.Freeze();
                return brush;
            }
        }
    }

    /// <summary>Colors a window with the chosen theme, or with the current song if the theme is "Album".</summary>
    class Painter
    {
        readonly FrameworkElement root;
        readonly SolidColorBrush tint = new SolidColorBrush(OverlayView.DefaultAccent);
        readonly Shape picture, hero;
        readonly Panel host;
        readonly UIElement veil;
        readonly double artOpacity;
        object shown;
        Artwork shownArt;
        bool seeThrough;
        /// <summary>The desktop shows through the glass theme. Only where Windows can blur it.</summary>
        public bool SeeThrough { set { if (seeThrough != value) { seeThrough = value; shown = null; } } }
        Color color;

        public Painter(FrameworkElement root)
        {
            this.root = root;
            root.Resources["Tint"] = tint;
            picture = (Shape)root.FindName("AmbientArt");
            host = (Panel)root.FindName("Ambient");
            hero = (Shape)root.FindName("HeroArt");
            veil = host.Children[host.Children.Count - 1];
            artOpacity = picture.Opacity;
        }

        public void Update(Settings settings, Artwork art)
        {
            var theme = Theme.Of(settings);
            // The song keeps its own colors behind it, whatever the theme.
            if (hero != null && shownArt != art)
            {
                shownArt = art;
                hero.Fill = art == null ? null : new ImageBrush(art.Backdrop) { Stretch = Stretch.UniformToFill };
            }
            var next = theme != null ? theme.Tint : art != null ? art.Accent : OverlayView.DefaultAccent;
            // A very dark album color would make the controls vanish.
            if (0.3 * next.R + 0.59 * next.G + 0.11 * next.B < 90) next = OverlayView.DefaultAccent;
            if (next != color)
            {
                color = next;
                tint.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(next, TimeSpan.FromMilliseconds(500)));
            }
            object source = theme != null ? (object)theme : art;
            if (source == shown) return;
            shown = source;
            if (hero != null) hero.Opacity = seeThrough ? 0.32 : 0.6;
            if (picture.Fill != null && !seeThrough)
            {
                var ghost = new Rectangle { Fill = picture.Fill, Opacity = picture.Opacity };
                host.Children.Insert(1, ghost);
                var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(800));
                fade.Completed += delegate { host.Children.Remove(ghost); };
                ghost.BeginAnimation(UIElement.OpacityProperty, fade);
            }
            picture.Opacity = theme != null ? 1 : artOpacity;
            veil.Opacity = theme != null ? 0 : 1;
            picture.Fill = theme != null ? (seeThrough ? Theme.Clear : theme.Backdrop) : art == null ? null : new ImageBrush(art.Backdrop) { Stretch = Stretch.UniformToFill };
        }
    }

    /// <summary>A row of bars with the bass in the middle and the highs at both ends.</summary>
    class LiveBars : FrameworkElement
    {
        /// <summary>Set while a game is in front, so an open window behind it costs nothing.</summary>
        public static bool Paused;
        const double Wide = 4, Pitch = 8;
        public bool Playing;

        readonly DispatcherTimer frames = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) }; // Windows ticks every 15.6 ms, so 16 would wait for two
        readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        double[] levels = new double[0];
        double last;

        public LiveBars()
        {
            IsHitTestVisible = false;
            frames.Tick += delegate { Step(); };
            IsVisibleChanged += delegate { if (IsVisible) frames.Start(); else frames.Stop(); };
            Unloaded += delegate { frames.Stop(); };
        }

        void Step()
        {
            var window = Window.GetWindow(this);
            if (Paused || window == null || window.WindowState == WindowState.Minimized) return;
            double now = clock.Elapsed.TotalSeconds;
            int count = 2 * (int)(ActualWidth / 2 / Pitch) + 1;
            if (levels.Length != count) levels = new double[count];
            // Once everything has settled there is nothing left to draw.
            if (Music.Move(levels, true, Playing, now, Math.Min(0.1, now - last))) InvalidateVisual();
            last = now;
        }

        protected override void OnRender(DrawingContext dc)
        {
            var tint = TryFindResource("Tint") as SolidColorBrush;
            if (tint == null) return;
            // A copy that never changes. Redrawing this often with the shared brush, while a new theme or song
            // recolors it, crashes inside WPF's own renderer.
            var brush = new SolidColorBrush(tint.Color);
            brush.Freeze();
            int half = levels.Length / 2;
            for (int i = 0; i < levels.Length; i++)
            {
                double height = Math.Max(Wide, ActualHeight * levels[i]);
                dc.DrawRoundedRectangle(brush, null, new Rect(ActualWidth / 2 + (i - half) * Pitch - Wide / 2, (ActualHeight - height) / 2, Wide, height), Wide / 2, Wide / 2);
            }
        }
    }

    /// <summary>Hosts ui/SettingsWindow.xaml. Controls bind straight to <see cref="Settings"/>.</summary>
    class SettingsWindow : Window
    {
        static readonly string[] Styles = { "Cover", "Wave", "Vinyl", "Minimal", "Ticker", "Poster" };

        public event Action<MediaReader.Command> CommandSent;
        readonly Settings settings;
        readonly FrameworkElement ui;
        readonly Painter painter;
        readonly Random random = new Random();
        Settings beforeSurprise;
        IntPtr handle;
        bool seeThrough;
        readonly Dictionary<string, OverlayView> thumbs = new Dictionary<string, OverlayView>();
        readonly TranslateTransform markAt = new TranslateTransform();
        readonly LiveBars live = new LiveBars();
        readonly ListBox tabs;
        readonly CrosshairView crosshair = new CrosshairView();
        Track track;
        Button pickedPro;
        readonly List<KeyValuePair<CrosshairView, Settings>> proViews = new List<KeyValuePair<CrosshairView, Settings>>();
        // Turns screen pixels into the units of this window, so a crosshair here is as big as in a game.
        readonly double pixels = SystemParameters.PrimaryScreenWidth / Native.GetSystemMetrics(0);
        bool shownStretched;
        readonly DispatcherTimer thumbsTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
        // What the small previews of the styles do not show, so changing it leaves them alone.
        static readonly HashSet<string> NotInThumbs = new HashSet<string> { "Welcomed", "Style", "Scale", "Opacity", "Position", "OffsetX", "OffsetY", "CustomX", "CustomY",
            "CanDrag", "OverlayOn", "ShowIn", "ShowWhen", "ShowSeconds", "ExtraGames", "HideWhenPaused", "IgnoreBrowsers", "Motion", "Animations", "Shine" };

        public SettingsWindow(Settings settings)
        {
            this.settings = settings;
            Title = "FragTunes";
            Width = 1040;
            Height = Math.Min(700, SystemParameters.WorkArea.Height - 16);
            ResizeMode = ResizeMode.CanMinimize;
            Background = new SolidColorBrush(Color.FromRgb(0x14, 0x15, 0x18));
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            SetFrame(new Thickness(0, 0, 0, 1));
            Icon = BitmapFrame.Create(Resource.Open("icon.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);

            ui = (FrameworkElement)Resource.LoadXaml("SettingsWindow.xaml");
            Content = ui;
            painter = new Painter(ui);

            foreach (var name in new[] { "Minimize", "CloseWindow" }) WindowChrome.SetIsHitTestVisibleInChrome(Find<Button>(name), true);
            Find<Button>("Minimize").Click += delegate { WindowState = WindowState.Minimized; };
            Find<Button>("CloseWindow").Click += delegate { Close(); };
            Find<Button>("Reset").Click += delegate { settings.CopyFrom(new Settings { Welcomed = true }); };
            Find<ComboBox>("Fonts").ItemsSource = Fonts.SystemFontFamilies.Select(f => f.Source).OrderBy(n => n).ToList();
            Find<Button>("Surprise").Click += delegate { Surprise(); };
            Find<Button>("GoBack").Click += delegate { CopyLook(beforeSurprise, settings); beforeSurprise = null; Find<Button>("GoBack").Visibility = Visibility.Collapsed; };
            ShowShortcuts();
            var startup = Find<CheckBox>("Startup");
            startup.IsChecked = StartWithWindows.Enabled;
            startup.Click += delegate { StartWithWindows.Enabled = startup.IsChecked == true; };

            Find<TextBlock>("Version").Text = "Version " + typeof(SettingsWindow).Assembly.GetName().Version.ToString(3);
            var extra = Find<TextBox>("ExtraGames");
            extra.Text = settings.ExtraGames == "none" ? "" : settings.ExtraGames;
            extra.TextChanged += delegate { settings.ExtraGames = extra.Text; };
            SetUpCrosshairPage();

            Find<Border>("Live").Child = live;
            var tile = Find<Border>("CrosshairTile");
            Find<Canvas>("RealSize").Children.Add(crosshair);
            crosshair.LayoutTransform = new ScaleTransform(pixels, pixels);
            crosshair.ScreenHeight = Native.GetSystemMetrics(1);
            tile.SizeChanged += delegate
            {
                Canvas.SetLeft(crosshair, Math.Round(tile.ActualWidth / 2) - Math.Round(80 * pixels));
                Canvas.SetTop(crosshair, Math.Round(tile.ActualHeight / 2) - Math.Round(80 * pixels));
            };
            Find<Button>("Previous").Click += delegate { CommandSent(MediaReader.Command.Previous); };
            Find<Button>("PlayPause").Click += delegate { CommandSent(MediaReader.Command.PlayPause); };
            Find<Button>("Next").Click += delegate { CommandSent(MediaReader.Command.Next); };
            Action saved = ShowSaved;
            settings.Saved += saved;
            Closed += delegate { settings.Saved -= saved; };

            foreach (var style in Styles)
            {
                var view = new OverlayView { Opacity = 1 };
                thumbs[style] = view;
                Find<Border>("Thumb" + style).Child = new Viewbox { Child = view, Stretch = Stretch.Uniform };
            }

            tabs = Find<ListBox>("Tabs");
            Find<Border>("NavMark").RenderTransform = markAt;
            tabs.SelectionChanged += delegate { ShowPage(true); };
            Loaded += delegate { ShowPage(false); };

            DataContext = settings;
            thumbsTimer.Tick += delegate { thumbsTimer.Stop(); RefreshThumbs(); };
            settings.PropertyChanged += OnSettingChanged;
            Closed += delegate { settings.PropertyChanged -= OnSettingChanged; thumbsTimer.Stop(); };
        }

        T Find<T>(string name) where T : class { return (T)ui.FindName(name); }

        public void ShowTrack(Track next)
        {
            bool newSong = track == null || track.Art != next.Art || track.Key != next.Key;
            track = next;
            live.Playing = next.Playing;
            Find<Button>("PlayPause").Content = next.Playing ? "\uE769" : "\uE768";
            if (!newSong) return;
            Find<TextBlock>("SongTitle").Text = next.Title;
            Find<TextBlock>("SongArtist").Text = next.Artist;
            var cover = Find<Shape>("SongCover");
            cover.Fill = next.Art != null ? new ImageBrush(next.Art.Cover) { Stretch = Stretch.UniformToFill } : null;
            if (settings.Animations && IsLoaded)
            {
                Rise(Find<FrameworkElement>("SongText"), 0);
                cover.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(450)));
            }
            painter.Update(settings, next.Art);
            RefreshThumbs();
        }

        void SetFrame(Thickness glass)
        {
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 38, ResizeBorderThickness = new Thickness(0), GlassFrameThickness = glass, UseAeroCaptionButtons = false });
        }

        /// <summary>
        /// The glass theme lets the desktop show through, blurred by Windows. Where Windows cannot do that
        /// (before Windows 11 22H2) the theme is an ordinary one with an icy color.
        /// </summary>
        void UpdateGlass()
        {
            if (handle == IntPtr.Zero) return;
            bool wanted = settings.Theme == "Glass";
            if (wanted == seeThrough) return;
            const int Backdrop = 38, SystemMenu = 0x80000;
            int kind = wanted ? 3 : 1;
            bool works = Native.DwmSetWindowAttribute(handle, Backdrop, ref kind, 4) == 0;
            if (wanted && !works) return;
            seeThrough = wanted;
            // Without this, Windows paints its own title bar buttons underneath ours.
            int style = Native.GetWindowLong(handle, -16);
            Native.SetWindowLong(handle, -16, wanted ? style & ~SystemMenu : style | SystemMenu);
            SetFrame(wanted ? new Thickness(-1) : new Thickness(0, 0, 0, 1));
            HwndSource.FromHwnd(handle).CompositionTarget.BackgroundColor = wanted ? Colors.Transparent : Colors.Black;
            var solid = new SolidColorBrush(Color.FromRgb(0x12, 0x13, 0x17));
            Background = wanted ? Brushes.Transparent : solid;
            ((Panel)ui).Background = wanted ? Brushes.Transparent : solid;
            painter.SeeThrough = wanted;
        }

        static readonly string[] Look = { "Style", "Background", "Accent", "Corners" };

        static void CopyLook(Settings from, Settings to)
        {
            foreach (var name in Look) { var p = typeof(Settings).GetProperty(name); p.SetValue(to, p.GetValue(from, null), null); }
        }

        /// <summary>A random look for the overlay. The one from before can be brought back.</summary>
        void Surprise()
        {
            if (beforeSurprise == null) { beforeSurprise = new Settings(); CopyLook(settings, beforeSurprise); }
            Find<Button>("GoBack").Visibility = Visibility.Visible;
            var others = Styles.Where(s => s != settings.Style).ToArray();
            settings.Style = others[random.Next(others.Length)];
            settings.Background = new[] { "Artwork", "Glass", "Glass", "Dark" }[random.Next(4)];
            settings.Accent = random.Next(2) == 0 ? "auto" : new[] { "#5CFF7A", "#4DF3FF", "#FFE45C", "#F0A63C", "#FF5F6D", "#FF8AF0", "#A78BFA", "#FFFFFF" }[random.Next(8)];
            settings.Corners = new[] { 0, 10, 16, 24, 32, 40 }[random.Next(6)];
        }

        void ShowShortcuts()
        {
            Find<TextBlock>("ShortcutHint").Text = "Hold Ctrl + Alt and press F9 to show or hide the overlay, F10 for previous, F11 to pause, F12 for next."
                + (settings.Shortcuts && Hotkeys.Taken != null ? " Another app already uses " + Hotkeys.Taken + "." : "");
        }

        /// <summary>A short "Saved" next to the version, so it is clear that nothing else has to be pressed.</summary>
        void ShowSaved()
        {
            var fade = new DoubleAnimationUsingKeyFrames();
            foreach (var key in new[] { new[] { 1, 0.12 }, new[] { 1, 1.6 }, new[] { 0, 2.2 } })
                fade.KeyFrames.Add(new LinearDoubleKeyFrame(key[0], KeyTime.FromTimeSpan(TimeSpan.FromSeconds(key[1]))));
            Find<UIElement>("SavedNote").BeginAnimation(OpacityProperty, fade);
        }

        void OnSettingChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName.StartsWith("Crosshair")) { UpdateCrosshair(); return; }
            if (e.PropertyName == "Shortcuts") { ShowShortcuts(); return; }
            if (e.PropertyName == "Theme") { UpdateGlass(); if (track != null) painter.Update(settings, track.Art); return; }
            if (NotInThumbs.Contains(e.PropertyName)) return;
            // Dragging a slider fires a lot, so redraw the thumbnails once things are quiet.
            thumbsTimer.Stop();
            thumbsTimer.Start();
        }

        // ---- crosshair page ----

        void SetUpCrosshairPage()
        {
            var presets = Find<WrapPanel>("Presets");
            foreach (var pro in ProCrosshair.All)
            {
                var look = new Settings();
                pro.Use(look);
                var view = new CrosshairView { LayoutTransform = new ScaleTransform(pixels, pixels), IsHitTestVisible = false };
                view.ScreenHeight = Native.GetSystemMetrics(1);
                view.Apply(look);
                proViews.Add(new KeyValuePair<CrosshairView, Settings>(view, look));
                Canvas.SetLeft(view, 40 - Math.Round(80 * pixels));
                Canvas.SetTop(view, 29 - Math.Round(80 * pixels));
                var mine = pro;
                var button = new Button { Width = 84, Height = 82, Padding = new Thickness(2), Margin = new Thickness(0, 0, 6, 6), Tag = pro.Name,
                    Content = new StackPanel { Children = {
                        new Border { Width = 80, Height = 58, CornerRadius = new CornerRadius(6), Background = (Brush)ui.FindResource("Wall"), Child = new Canvas { ClipToBounds = true, Children = { view } } },
                        new TextBlock { Text = pro.Name, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 1, 0, 0) } } } };
                System.Windows.Automation.AutomationProperties.SetName(button, pro.Name + " crosshair");
                button.Click += delegate { mine.Use(settings); };
                presets.Children.Add(button);
            }
            var find = Find<TextBox>("FindPro");
            var hint = Find<TextBlock>("FindHint");
            hint.Text = "Find one of " + ProCrosshair.All.Length + " players";
            find.TextChanged += delegate
            {
                hint.Visibility = find.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                foreach (Button button in presets.Children)
                    button.Visibility = ((string)button.Tag).IndexOf(find.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0 ? Visibility.Visible : Visibility.Collapsed;
            };
            Find<Button>("PickImage").Click += delegate
            {
                if (settings.CrosshairImage != "none") { settings.CrosshairImage = "none"; return; }
                var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Choose a crosshair picture", Filter = "Pictures|*.png;*.gif;*.bmp;*.jpg;*.jpeg" };
                if (dialog.ShowDialog(this) == true) settings.CrosshairImage = dialog.FileName;
            };
            Find<Button>("CopyCs2").Click += delegate
            {
                var button = Find<Button>("CopyCs2");
                var pro = ProCrosshair.Picked(settings);
                try { Clipboard.SetText(pro != null ? pro.Code : CrosshairView.ForCs2(settings)); button.Content = "Copied"; }
                catch (System.Runtime.InteropServices.COMException) { button.Content = "Clipboard is busy"; }
                var back = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
                back.Tick += delegate { back.Stop(); UpdateCrosshair(); };
                back.Start();
            };
        }

        void UpdateCrosshair()
        {
            crosshair.Apply(settings);
            if (shownStretched != settings.CrosshairStretched)
            {
                shownStretched = settings.CrosshairStretched;
                foreach (var pair in proViews) { pair.Value.CrosshairStretched = shownStretched; pair.Key.Apply(pair.Value); }
            }
            var pro = ProCrosshair.Picked(settings);
            var picked = pro == null ? null : Find<WrapPanel>("Presets").Children.Cast<Button>().First(b => (string)b.Tag == pro.Name);
            if (picked != pickedPro)
            {
                if (pickedPro != null) pickedPro.SetResourceReference(BorderBrushProperty, "Nothing");
                if (picked != null) picked.SetResourceReference(BorderBrushProperty, "Tint");
                pickedPro = picked;
            }
            var copy = Find<Button>("CopyCs2");
            copy.IsEnabled = CrosshairView.ForCs2(settings) != null;
            copy.Content = pro != null ? "Copy " + pro.Name + "'s code" : "Copy for CS2";
            Find<TextBlock>("CopyHint").Text = pro != null
                ? "In CS2, open the crosshair settings, choose Share or Import and paste the code. The game then draws it itself, at no fps cost."
                : "Your own design is copied as commands for the CS2 console. That works for crosses, T shapes and dots. Pick a pro above to get a CS2 code instead.";
            Find<Button>("PickImage").Content = settings.CrosshairImage == "none" ? "Use a picture" : "Remove picture";
        }

        void RefreshThumbs()
        {
            if (track == null) return;
            foreach (var pair in thumbs)
            {
                var look = new Settings();
                look.CopyFrom(settings);
                look.Style = pair.Key;
                look.Animations = false;
                pair.Value.Apply(look);
                pair.Value.Show(track);
            }
        }

        static void Slide(IAnimatable target, DependencyProperty property, double to, int ms, double? from = null)
        {
            target.BeginAnimation(property, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms))
            { From = from, EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut } });
        }

        /// <summary>Fades something in while it moves up into place.</summary>
        static void Rise(FrameworkElement part, int delay)
        {
            var move = new TranslateTransform(0, 16);
            part.RenderTransform = move;
            part.Opacity = 0;
            var begin = TimeSpan.FromMilliseconds(delay);
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(480))
            { BeginTime = begin, EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut } });
            part.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { BeginTime = begin });
        }

        void ShowPage(bool animate)
        {
            var tab = tabs.SelectedItem as ListBoxItem;
            if (tab == null || tab.ActualWidth <= 0) return;
            animate &= settings.Animations;
            Slide(markAt, TranslateTransform.YProperty, tab.TranslatePoint(new Point(), tabs).Y, animate ? 340 : 0);
            UpdateCrosshair();
            foreach (ListBoxItem item in tabs.Items)
            {
                var page = Find<FrameworkElement>((string)item.Tag);
                page.Visibility = item == tab ? Visibility.Visible : Visibility.Collapsed;
                if (item != tab || !animate) continue;
                // The parts of a page arrive one after another.
                int delay = 0;
                foreach (FrameworkElement part in ((Panel)page).Children) { Rise(part, delay); delay += 45; }
            }
            Find<ScrollViewer>("Scroll").ScrollToTop();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            handle = new WindowInteropHelper(this).Handle;
            int dark = 1, round = 2;
            Native.DwmSetWindowAttribute(handle, 20, ref dark, 4);
            Native.DwmSetWindowAttribute(handle, 33, ref round, 4);
            UpdateGlass();
            if (track != null) painter.Update(settings, track.Art);
        }
    }

    /// <summary>Greets the user by their Windows name, then hands over to the settings.</summary>
    class WelcomeWindow : Window
    {
        readonly FrameworkElement ui;
        readonly DispatcherTimer frames = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
        readonly System.Diagnostics.Stopwatch clock = new System.Diagnostics.Stopwatch();
        readonly List<ScaleTransform> bars = new List<ScaleTransform>();
        Action done;

        public WelcomeWindow(Settings settings, Artwork art, bool back)
        {
            Title = "FragTunes welcome";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ui = (FrameworkElement)Resource.LoadXaml("Welcome.xaml");
            Content = ui;
            new Painter(ui).Update(settings, art);
            var body = (FrameworkElement)ui.FindName("Body");
            body.SizeChanged += delegate { body.Clip = new RectangleGeometry(new Rect(body.RenderSize), 22, 22); };
            ((TextBlock)ui.FindName("Greeting")).Text = back ? "Welcome back" : "Welcome";
            ((TextBlock)ui.FindName("UserName")).Text = Environment.UserName;
            foreach (UIElement bar in ((Panel)ui.FindName("Wave")).Children)
            {
                var scale = new ScaleTransform(1, 0);
                bar.RenderTransformOrigin = new Point(0.5, 0.5);
                bar.RenderTransform = scale;
                bars.Add(scale);
            }
            frames.Tick += delegate { Frame(); };
            MouseLeftButtonDown += delegate { Finish(); };
            Closed += delegate { frames.Stop(); Finish(); };
        }

        public void Play(Action then)
        {
            done = then;
            Show();
            var grow = new ScaleTransform(0.92, 0.92);
            ui.RenderTransformOrigin = new Point(0.5, 0.5);
            ui.RenderTransform = grow;
            Animate(ui, OpacityProperty, 0, 1, 260, 0);
            Animate(grow, ScaleTransform.ScaleXProperty, 0.92, 1, 700, 0);
            Animate(grow, ScaleTransform.ScaleYProperty, 0.92, 1, 700, 0);
            int delay = 420;
            foreach (var name in new[] { "Greeting", "UserName" })
            {
                var text = (FrameworkElement)ui.FindName(name);
                var rise = new TranslateTransform(0, 18);
                text.RenderTransform = rise;
                Animate(text, OpacityProperty, 0, 1, 500, delay);
                Animate(rise, TranslateTransform.YProperty, 18, 0, 700, delay);
                delay += 160;
            }
            clock.Start();
            frames.Start();
        }

        static void Animate(IAnimatable target, DependencyProperty property, double from, double to, int ms, int delay)
        {
            target.BeginAnimation(property, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms))
            { BeginTime = TimeSpan.FromMilliseconds(delay), EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut } });
        }

        /// <summary>A wave opens from the middle, rolls for a moment and settles.</summary>
        void Frame()
        {
            double t = clock.Elapsed.TotalSeconds, middle = (bars.Count - 1) / 2.0;
            for (int i = 0; i < bars.Count; i++)
            {
                double away = Math.Abs(i - middle) / middle;
                double open = Math.Max(0, Math.Min(1, (t - away * 0.45) / 0.4));
                double calm = Math.Max(0.12, 1 - Math.Max(0, t - 1.5) * 1.1);
                double roll = 0.5 + 0.5 * Math.Sin(t * 8.5 - away * 7) * Math.Cos(t * 3 + i * 0.7);
                bars[i].ScaleY = open * (0.07 + (1 - 0.72 * away) * roll * calm * 0.93);
            }
            if (t > 2.4) Finish();
        }

        void Finish()
        {
            if (done == null) return;
            var next = done;
            done = null;
            next();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(280));
            fade.Completed += delegate { Close(); };
            ui.BeginAnimation(OpacityProperty, fade);
        }
    }

    /// <summary>The tray menu: what is playing, playback buttons and quick switches.</summary>
    class TrayMenu : Window
    {
        readonly FrameworkElement ui;
        readonly Painter painter;
        readonly Settings settings;
        readonly LiveBars live = new LiveBars();
        bool closing;

        public event Action<MediaReader.Command> CommandSent;
        public event Action SettingsRequested, ExitRequested;

        public TrayMenu(Settings settings)
        {
            this.settings = settings;
            Title = "FragTunes menu";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            ui = (FrameworkElement)Resource.LoadXaml("TrayMenu.xaml");
            Content = ui;
            DataContext = settings;
            painter = new Painter(ui);
            var body = Find<FrameworkElement>("Body");
            body.SizeChanged += delegate { body.Clip = new RectangleGeometry(new Rect(body.RenderSize), 16, 16); };

            Find<Border>("Live").Child = live;
            settings.PropertyChanged += OnSettingChanged;
            Closed += delegate { settings.PropertyChanged -= OnSettingChanged; };
            Find<Button>("Previous").Click += delegate { CommandSent(MediaReader.Command.Previous); };
            Find<Button>("PlayPause").Click += delegate { CommandSent(MediaReader.Command.PlayPause); };
            Find<Button>("Next").Click += delegate { CommandSent(MediaReader.Command.Next); };
            Find<Button>("OpenSettings").Click += delegate { Dismiss(); SettingsRequested(); };
            Find<Button>("Exit").Click += delegate { Dismiss(); ExitRequested(); };
            Deactivated += delegate { Dismiss(); };
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) Dismiss(); };
            ShowTrack(null);
        }

        T Find<T>(string name) where T : class { return (T)ui.FindName(name); }

        void OnSettingChanged(object sender, PropertyChangedEventArgs e)
        {
            // Unlocking is followed by dragging, so get out of the way.
            if (e.PropertyName == "CanDrag" && settings.CanDrag) Dismiss();
        }

        public void ShowTrack(Track track)
        {
            live.Playing = track != null && track.Playing;
            Find<TextBlock>("Title").Text = track != null ? track.Title : "Nothing playing";
            Find<TextBlock>("Artist").Text = track != null ? track.Artist : "Start a song to see it here";
            Find<StackPanel>("Controls").Visibility = track != null ? Visibility.Visible : Visibility.Collapsed;
            Find<Button>("PlayPause").Content = track != null && track.Playing ? "\uE769" : "\uE768";
            var art = track != null ? track.Art : null;
            Find<Shape>("Cover").Fill = art != null ? new ImageBrush(art.Cover) { Stretch = Stretch.UniformToFill } : null;
            painter.Update(settings, art);
        }

        /// <summary>Opens next to the cursor, kept inside the work area of that screen.</summary>
        public void Open(System.Drawing.Point cursor)
        {
            Left = Top = -10000;
            Show();
            var toDip = PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice;
            var work = System.Windows.Forms.Screen.FromPoint(cursor).WorkingArea;
            var min = toDip.Transform(new Point(work.Left, work.Top));
            var max = toDip.Transform(new Point(work.Right, work.Bottom));
            var at = toDip.Transform(new Point(cursor.X, cursor.Y));
            const double Shadow = 18, Gap = 8;
            Left = Math.Max(min.X + Gap - Shadow, Math.Min(at.X - ActualWidth / 2, max.X - ActualWidth + Shadow - Gap));
            Top = Math.Max(min.Y + Gap - Shadow, Math.Min(at.Y - ActualHeight + Shadow, max.Y - ActualHeight + Shadow - Gap));
            Activate();
            if (!settings.Animations) return;
            var rise = new TranslateTransform();
            ui.RenderTransform = rise;
            var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
            rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
            ui.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        }

        void Dismiss()
        {
            if (closing) return;
            closing = true;
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(settings.Animations ? 110 : 0));
            fade.Completed += delegate { Close(); };
            ui.BeginAnimation(OpacityProperty, fade);
        }
    }
}
