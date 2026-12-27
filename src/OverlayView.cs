using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace FragTunes
{
    /// <summary>
    /// Draws the overlay. Each look is a XAML file in ui/styles; this class fills in whichever of
    /// the well-known element names (Title, Cover, Fill, Ring, Bars...) that file contains.
    /// </summary>
    public class OverlayView : Border
    {
        public static readonly Color DefaultAccent = Color.FromRgb(0xF0, 0xA6, 0x3C);
        static readonly IEasingFunction Out = Freeze(new QuinticEase { EasingMode = EasingMode.EaseOut });
        static readonly IEasingFunction In = Freeze(new CubicEase { EasingMode = EasingMode.EaseIn });
        static readonly IEasingFunction InOut = Freeze(new SineEase { EasingMode = EasingMode.EaseInOut });

        /// <summary>Playback position from 0 to 1.</summary>
        static readonly DependencyProperty ProgressProperty = DependencyProperty.Register("Progress", typeof(double),
            typeof(OverlayView), new PropertyMetadata(0.0, (o, e) => ((OverlayView)o).DrawProgress()));

        readonly TranslateTransform slide = new TranslateTransform();
        readonly ScaleTransform zoom = new ScaleTransform(1, 1);
        readonly DispatcherTimer frames = new DispatcherTimer(DispatcherPriority.Render);
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly RotateTransform spin = new RotateTransform();

        FrameworkElement root;
        string loadedStyle, marqueeKey, progressKey;
        Brush scrimBrush;
        SolidColorBrush accent = new SolidColorBrush(DefaultAccent);
        ScaleTransform[] bars = new ScaleTransform[0];
        Settings settings;
        Track track;
        Artwork shownArt;
        DateTime holdArtUntil;
        bool running;
        int swap, settle;
        double lastSpin, lastBars, spinSpeed, cacheScale;
        double[] levels = new double[0];
        bool hasDisc, spinTurn;
        double coverWidth;
        Thickness textMargin;
        int quiet;
        GlassPane glass;
        Rectangle streak;
        int streaks;

        public OverlayView()
        {
            RenderTransformOrigin = new Point(0.5, 0.5);
            RenderTransform = new TransformGroup { Children = { zoom, slide } };
            Opacity = 0;
            frames.Tick += delegate { Frame(); };
        }

        static IEasingFunction Freeze(EasingFunctionBase ease) { ease.Freeze(); return ease; }

        bool Animated { get { return running && settings.Animations; } }

        T Part<T>(string name) where T : class { return root.FindName(name) as T; }

        void Toggle(string name, bool visible)
        {
            var e = Part<UIElement>(name);
            if (e != null) e.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        T Smooth<T>(T animation) where T : Timeline
        {
            Timeline.SetDesiredFrameRate(animation, settings.Motion == "Smooth" ? 60 : 30);
            return animation;
        }

        DoubleAnimation To(double value, int ms, IEasingFunction ease, int delay = 0)
        {
            return Smooth(new DoubleAnimation(value, TimeSpan.FromMilliseconds(ms))
            { EasingFunction = ease, BeginTime = TimeSpan.FromMilliseconds(delay) });
        }

        // ---- settings ----

        public void Apply(Settings s)
        {
            settings = s;
            bool newStyle = loadedStyle != s.Style;
            if (newStyle) LoadStyle(s.Style);

            TextElement.SetFontFamily(root, new FontFamily(s.Font + ", Segoe UI"));
            Toggle("CoverBox", s.ShowCover);
            Toggle("Track", s.ShowProgress);
            Toggle("RingBox", s.ShowProgress);
            Toggle("Bars", s.ShowBars);

            var host = Part<UIElement>("BgHost");
            bool panel = host != null && s.Background != "None", glassy = panel && s.Background == "Glass";
            if (host != null)
            {
                host.Visibility = panel ? Visibility.Visible : Visibility.Collapsed;
                host.Opacity = s.BackgroundStrength;
                glass.Visibility = glassy ? Visibility.Visible : Visibility.Collapsed;
                Part<Shape>("Scrim").Visibility = glassy ? Visibility.Collapsed : Visibility.Visible;
                Part<Shape>("Backdrop").Opacity = glassy ? 0.3 : 1;
                Part<Shape>("Scrim").Fill = s.Background == "Artwork" ? scrimBrush : new SolidColorBrush(Color.FromRgb(0x0E, 0x10, 0x14));
            }
            Toggle("Shadow", panel);
            Toggle("Edge", panel && !glassy);
            bool shaded = panel && !glassy;
            // Shadows go on each text separately. One on the whole group would be redrawn with every bar movement.
            foreach (var name in new[] { "CoverBox", "TitleBox", "Artist", "TimeBox", "TotalBox" })
            {
                var part = Part<UIElement>(name);
                if (part != null && (name != "CoverBox" || host == null) && (part.Effect == null) != shaded)
                    part.Effect = shaded ? null : new DropShadowEffect { BlurRadius = 7, ShadowDepth = 1, Opacity = 0.95, Color = Colors.Black };
            }

            frames.Interval = TimeSpan.FromMilliseconds(s.Motion == "Smooth" ? 15 : s.Motion == "Light" ? 80 : hasDisc && s.ShowBars ? 20 : 30);
            UpdateCorners();
            if (track == null) return;
            if (newStyle) { FillText(); progressKey = null; }
            ApplyArt(shownArt, false);
            UpdateTime();
            SyncProgress();
            UpdateMarquee();
            UpdateMotion();
            if (newStyle && Animated) Enter();
        }

        void LoadStyle(string style)
        {
            try { root = (FrameworkElement)Resource.LoadXaml("style." + style + ".xaml"); }
            catch (ArgumentException) { root = (FrameworkElement)Resource.LoadXaml("style.Cover.xaml"); }
            loadedStyle = style;
            marqueeKey = null;
            Child = root;
            root.Resources["Accent"] = accent = new SolidColorBrush(accent.Color);
            if (cacheScale > 0) CacheLayers(cacheScale);

            var host = Part<Panel>("BgHost");
            glass = new GlassPane { Visibility = Visibility.Collapsed };
            if (host != null) host.Children.Add(glass);
            var front = Part<Panel>("ClipHost");
            streak = front == null ? null : new Rectangle
            {
                Width = 90, HorizontalAlignment = HorizontalAlignment.Left, Fill = StreakBrush, Visibility = Visibility.Collapsed, IsHitTestVisible = false
            };
            if (streak != null) front.Children.Add(streak);

            var scrim = Part<Shape>("Scrim");
            scrimBrush = scrim != null ? scrim.Fill : null;
            var inner = Part<FrameworkElement>("CoverBox");
            coverWidth = inner.Width;
            textMargin = Part<FrameworkElement>("TextHost").Margin;
            var clip = Part<FrameworkElement>("ClipHost");
            if (clip != null) clip.SizeChanged += delegate { UpdateCorners(); };
            var box = Part<FrameworkElement>("TitleBox");
            box.SizeChanged += delegate { UpdateMarquee(); };
            var fill = Part<FrameworkElement>("Fill");
            if (fill != null)
            {
                fill.RenderTransform = new TranslateTransform();
                Part<FrameworkElement>("Track").SizeChanged += delegate { DrawProgress(); };
            }
            var disc = Part<UIElement>("Disc");
            hasDisc = disc != null;
            if (hasDisc) disc.RenderTransform = spin;

            var panel = Part<Panel>("Bars");
            bars = new ScaleTransform[panel.Children.Count];
            bool wide = bars.Length > 8;
            for (int i = 0; i < bars.Length; i++)
            {
                panel.Children[i].RenderTransformOrigin = new Point(0.5, wide ? 0.5 : 1);
                panel.Children[i].RenderTransform = bars[i] = new ScaleTransform(1, wide ? 0.3 + 0.55 * Math.Abs(Math.Sin(i * 0.9) * Math.Sin(i * 0.37 + 1)) : 0.4 + 0.5 * Math.Abs(Math.Sin(i * 1.9 + 0.6)));
            }
        }

        /// <summary>
        /// Keeps still layers as ready-made pictures at their exact size on screen, so moving parts
        /// can be drawn over them without repainting what is underneath.
        /// </summary>
        public void CacheLayers(double pixelsPerUnit)
        {
            cacheScale = pixelsPerUnit;
            foreach (var name in new[] { "BgHost", "Record", "Gloss" })
            {
                var layer = Part<UIElement>(name);
                if (layer == null) continue;
                var cache = layer.CacheMode as BitmapCache;
                if (cache == null || cache.RenderAtScale != pixelsPerUnit)
                    layer.CacheMode = new BitmapCache(pixelsPerUnit) { SnapsToDevicePixels = true };
            }
        }

        /// <summary>Rounds the panel, and everything inside along with it, so nothing pokes into a round corner.</summary>
        void UpdateCorners()
        {
            var clip = Part<FrameworkElement>("ClipHost");
            if (clip == null) RoundCover(Math.Min(16, settings.Corners * 0.4));
            if (clip == null || clip.ActualWidth <= 0) return;
            double r = Math.Min(settings.Corners, clip.ActualHeight / 2);
            clip.Clip = new RectangleGeometry(new Rect(0, 0, clip.ActualWidth, clip.ActualHeight), r, r);
            glass.Radius = r;
            // Glass is see-through, so its shadow must only show around it.
            var shadow = Part<UIElement>("Shadow");
            if (shadow != null)
            {
                var around = settings.Background != "Glass" ? null : Geometry.Combine(new RectangleGeometry(new Rect(-60, -60, clip.ActualWidth + 120, clip.ActualHeight + 120)),
                    clip.Clip, GeometryCombineMode.Exclude, null);
                if (around != null) around.Freeze();
                shadow.Clip = around;
            }
            foreach (var name in new[] { "Edge", "Shadow" })
            {
                var shape = Part<Rectangle>(name);
                if (shape != null) { shape.RadiusX = r; shape.RadiusY = r; }
            }

            var text = Part<FrameworkElement>("TextHost");
            if (loadedStyle == "Cover" || loadedStyle == "Poster")
            {
                // The art sits 12 units inside the panel, so this keeps both curves parallel.
                RoundCover(Math.Max(Math.Min(9, r * 0.56), r - 12));
                double room = Math.Max(0, r - 16) * 0.35;
                bool alone = loadedStyle == "Poster" || !settings.ShowCover;
                text.Margin = new Thickness(textMargin.Left + (alone ? room : 0), textMargin.Top, textMargin.Right + room, textMargin.Bottom);
            }
            else if (loadedStyle == "Wave" || loadedStyle == "Ticker")
            {
                // The art fills the whole side of the panel. The rounder that gets, the more it becomes a tile of its own.
                bool slim = loadedStyle == "Ticker";
                double start = slim ? 8 : 18, full = slim ? 18 : 40, tile = Math.Max(0, Math.Min(1, (r - start) / (full - start)));
                double inset = tile * (slim ? 4 : 10);
                var box = Part<FrameworkElement>("CoverBox");
                box.Margin = new Thickness(inset);
                box.Width = coverWidth - 2 * inset;
                RoundCover(tile * (r - inset));
                // The line along the bottom ends where the corners begin.
                Part<FrameworkElement>("Track").Margin = new Thickness(r, 0, r, 0);
            }
        }

        void RoundCover(double radius)
        {
            foreach (var part in Part<Panel>("CoverBox").Children)
            {
                var shape = part as Rectangle;
                if (shape != null) { shape.RadiusX = radius; shape.RadiusY = radius; }
            }
        }

        // ---- song ----

        /// <summary>Shows a track. Between songs the panel stays put while text and art change.</summary>
        public void Show(Track next)
        {
            bool first = track == null;
            bool newSong = first || track.Key != next.Key;
            bool playChanged = first || track.Playing != next.Playing;
            track = next;

            if (newSong && !first && Animated) SwapText();
            else if (newSong) { swap++; FillText(); }

            // Art tends to arrive after the title. Keep the old cover until then instead of blinking.
            if (newSong && !first && next.Art == null) holdArtUntil = DateTime.UtcNow.AddSeconds(1.5);
            if (first || next.Art != shownArt && (next.Art != null || DateTime.UtcNow > holdArtUntil))
                ApplyArt(next.Art, !first && Animated);

            UpdateTime();
            SyncProgress();
            if (playChanged) UpdateMotion();
            if (newSong && !first) Streak();
        }

        static readonly Brush StreakBrush = MakeStreak();

        static Brush MakeStreak()
        {
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
            foreach (var stop in new[] { new[] { 0, 0.0 }, new[] { 0x26, 0.35 }, new[] { 0x78, 0.62 }, new[] { 0x1C, 0.72 }, new[] { 0, 1.0 } })
                brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)stop[0], 255, 255, 255), stop[1]));
            brush.Freeze();
            return brush;
        }

        /// <summary>A streak of light crosses the panel once when a new song starts.</summary>
        void Streak()
        {
            if (!running || streak == null || !settings.Shine || settings.Motion == "Light" || settings.Background == "None") return;
            int mine = ++streaks;
            var light = streak;
            double height = Math.Max(1, light.Parent is FrameworkElement ? ((FrameworkElement)light.Parent).ActualHeight : 100);
            var move = new TranslateTransform();
            light.RenderTransform = new TransformGroup { Children = { new SkewTransform(-20, 0), move } };
            light.Visibility = Visibility.Visible;
            var run = To(((FrameworkElement)light.Parent).ActualWidth + height * 0.4 + 10, 900, InOut, 120);
            run.From = -100;
            run.Completed += delegate { if (mine == streaks) light.Visibility = Visibility.Collapsed; };
            move.X = -100;
            move.BeginAnimation(TranslateTransform.XProperty, run);
        }

        void SwapText()
        {
            int mine = ++swap;
            string[] names = { "TitleBox", "Artist" };
            var transform = new TranslateTransform[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                var e = Part<UIElement>(names[i]);
                if (e == null) continue;
                transform[i] = new TranslateTransform();
                e.RenderTransform = transform[i];
                transform[i].BeginAnimation(TranslateTransform.YProperty, To(-7, 150, In));
                var fade = To(0, 150, In);
                if (i == 0) fade.Completed += delegate
                {
                    if (mine != swap) return;
                    FillText();
                    UpdateMarquee();
                    for (int j = 0; j < names.Length; j++)
                    {
                        var part = Part<UIElement>(names[j]);
                        if (part == null || transform[j] == null) continue;
                        var rise = To(0, 480, Out, j * 55);
                        rise.From = 11;
                        transform[j].BeginAnimation(TranslateTransform.YProperty, rise);
                        part.BeginAnimation(OpacityProperty, To(1, 340, Out, j * 55));
                    }
                };
                e.BeginAnimation(OpacityProperty, fade);
            }
        }

        void FillText()
        {
            foreach (var name in new[] { "TitleBox", "Artist" })
            {
                var e = Part<UIElement>(name);
                if (e != null) { e.BeginAnimation(OpacityProperty, null); e.RenderTransform = null; }
            }
            var title = Part<TextBlock>("Title");
            var artist = Part<TextBlock>("Artist");
            title.Text = artist == null && track.Artist != "" ? track.Title + "  \u2022  " + track.Artist : track.Title;
            if (artist != null)
            {
                artist.Text = track.Artist;
                artist.Visibility = track.Artist == "" ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        void ApplyArt(Artwork art, bool crossfade)
        {
            shownArt = art;
            var color = settings.CustomAccent() ?? (art != null ? art.Accent : DefaultAccent);
            if (Animated) accent.BeginAnimation(SolidColorBrush.ColorProperty,
                Smooth(new ColorAnimation(color, TimeSpan.FromMilliseconds(600)) { EasingFunction = InOut }));
            else { accent.BeginAnimation(SolidColorBrush.ColorProperty, null); accent.Color = color; }

            glass.Tint = color;
            SetImage("Cover", art == null ? null : hasDisc ? art.Label : art.Cover, crossfade);
            SetImage("Backdrop", (settings.Background == "Artwork" || settings.Background == "Glass") && art != null ? art.Backdrop : null, crossfade);
            Toggle("NoCover", art == null);
        }

        void SetImage(string part, ImageSource image, bool crossfade)
        {
            var shape = Part<Shape>(part);
            if (shape == null) return;
            var old = shape.Fill as ImageBrush;
            if ((old == null ? null : old.ImageSource) == image) return;
            var host = shape.Parent as Panel;
            if (crossfade && old != null && host != null)
            {
                // Leave the old picture on top of the new one and fade it away.
                var ghost = (Shape)Activator.CreateInstance(shape.GetType());
                ghost.Fill = old;
                ghost.Opacity = shape.Opacity;
                ghost.Margin = shape.Margin;
                var from = shape as Rectangle;
                if (from != null) { ((Rectangle)ghost).RadiusX = from.RadiusX; ((Rectangle)ghost).RadiusY = from.RadiusY; }
                host.Children.Insert(host.Children.IndexOf(shape) + 1, ghost);
                var fade = To(0, 650, InOut);
                fade.Completed += delegate { host.Children.Remove(ghost); };
                ghost.BeginAnimation(OpacityProperty, fade);
            }
            if (image == null) { shape.Fill = null; return; }
            var brush = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            brush.Freeze();
            shape.Fill = brush;
        }

        // ---- progress ----

        void SyncProgress()
        {
            double length = track.Length.TotalSeconds;
            double target = length > 1 ? Math.Min(1, track.CurrentPosition().TotalSeconds / length) : 0;
            double shown = (double)GetValue(ProgressProperty);
            string key = track.Key + track.Playing + length;
            bool jumped = key != progressKey || Math.Abs(shown - target) * length > 1.5;
            bool first = progressKey == null;
            progressKey = key;

            if (jumped && !first && Animated)
            {
                // A new song or a seek: ease over to the new place.
                int mine = ++settle;
                var move = To(target, 550, Out);
                move.Completed += delegate
                {
                    if (mine != settle) return;
                    settle = 0;
                    SetProgress(target);
                };
                BeginAnimation(ProgressProperty, move);
            }
            // Normal playback creeps along by less than a pixel at a time, so only redraw when it would show.
            else if (settle == 0 || first)
            {
                var bar = Part<FrameworkElement>("Track");
                double pixels = bar != null ? bar.ActualWidth : 290;
                if (jumped || Math.Abs(shown - target) * pixels >= 0.4) SetProgress(target);
            }
        }

        void SetProgress(double value)
        {
            BeginAnimation(ProgressProperty, null);
            SetValue(ProgressProperty, value);
        }

        void DrawProgress()
        {
            if (root == null) return;
            double ratio = (double)GetValue(ProgressProperty);
            var bar = Part<FrameworkElement>("Track");
            var fill = Part<FrameworkElement>("Fill");
            if (fill != null && bar.ActualWidth > 0)
            {
                if (bar.Clip == null || bar.Clip.Bounds.Width != bar.ActualWidth)
                {
                    double r = bar.ActualHeight >= 4 ? bar.ActualHeight / 2 : 0;
                    bar.Clip = new RectangleGeometry(new Rect(0, 0, bar.ActualWidth, bar.ActualHeight), r, r);
                }
                ((TranslateTransform)fill.RenderTransform).X = (ratio - 1) * bar.ActualWidth;
            }
            var ring = Part<Path>("Ring");
            if (ring != null) ring.Data = Arc(ring.Width / 2, ring.Width / 2 - ring.StrokeThickness / 2, ratio);
        }

        void UpdateTime()
        {
            bool show = settings.ShowTime && track.Length.TotalSeconds > 1;
            Toggle("TimeBox", show);
            Toggle("TotalBox", show);
            string now = Format(track.CurrentPosition()), total = Format(track.Length);
            // Styles either have one "1:23 / 3:34" text or separate ones at both ends of the bar.
            SetText("Time", now + " / " + total);
            SetText("Elapsed", now);
            SetText("Total", total);
        }

        void SetText(string name, string text)
        {
            var block = Part<TextBlock>(name);
            if (block != null && block.Text != text) block.Text = text;
        }

        static string Format(TimeSpan t)
        {
            return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        }

        static Geometry Arc(double center, double radius, double ratio)
        {
            if (ratio <= 0.001) return Geometry.Empty;
            double angle = Math.Min(ratio, 0.9999) * 2 * Math.PI;
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(new Point(center, center - radius), false, false);
                g.ArcTo(new Point(center + radius * Math.Sin(angle), center - radius * Math.Cos(angle)),
                    new Size(radius, radius), 0, ratio > 0.5, SweepDirection.Clockwise, true, false);
            }
            geometry.Freeze();
            return geometry;
        }

        // ---- motion ----

        public void Enter()
        {
            running = true;
            if (!settings.Animations)
            {
                BeginAnimation(OpacityProperty, null);
                Opacity = 1;
            }
            else
            {
                BeginAnimation(OpacityProperty, To(1, 320, Out));
                var x = To(0, 620, Out);
                x.From = settings.Position.EndsWith("Right") ? 34 : settings.Position.EndsWith("Left") ? -34 : 0;
                slide.BeginAnimation(TranslateTransform.XProperty, x);
                var grow = To(1, 620, Out);
                grow.From = 0.95;
                zoom.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
                zoom.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            }
            if (track == null) return;
            SyncProgress();
            UpdateMarquee();
            UpdateMotion();
        }

        public void Leave(Action done)
        {
            running = false;
            Action finish = delegate
            {
                if (running) return;
                settle = 0;
                progressKey = null;
                UpdateMotion();
                UpdateMarquee();
                done();
            };
            if (!settings.Animations) { BeginAnimation(OpacityProperty, null); Opacity = 0; finish(); return; }
            var fade = To(0, 240, In);
            fade.Completed += delegate { finish(); };
            BeginAnimation(OpacityProperty, fade);
            slide.BeginAnimation(TranslateTransform.XProperty,
                To(settings.Position.EndsWith("Right") ? 18 : settings.Position.EndsWith("Left") ? -18 : 0, 240, In));
        }

        /// <summary>Frames only run while something moves, so a hidden or paused overlay costs nothing.</summary>
        void UpdateMotion()
        {
            // "Animations" is about transitions. The bars and the record have their own switches.
            bool needed = running && track != null && (settings.ShowBars || Spins);
            if (needed && !frames.IsEnabled) { lastSpin = lastBars = clock.Elapsed.TotalSeconds; quiet = 0; frames.Start(); }
            else if (!needed) frames.Stop();
        }

        bool Spins { get { return hasDisc && settings.Motion != "Light"; } }

        void Frame()
        {
            // The record and the bars sit at opposite ends. Moving both in one frame would repaint
            // everything in between, so they take turns.
            bool both = Spins && settings.ShowBars;
            spinTurn = !spinTurn;
            double now = clock.Elapsed.TotalSeconds;
            bool busy = track.Playing;
            if (Spins && (!both || spinTurn)) { busy |= Spin(Math.Min(0.1, now - lastSpin)); lastSpin = now; }
            if (settings.ShowBars && (!both || !spinTurn)) { busy |= MoveBars(now, Math.Min(0.1, now - lastBars)); lastBars = now; }
            quiet = busy ? 0 : quiet + 1;
            if (quiet > 2) frames.Stop();
        }

        /// <summary>The record spins up and slows down like a real turntable.</summary>
        bool Spin(double dt)
        {
            spinSpeed += ((track.Playing ? 44 : 0) - spinSpeed) * (1 - Math.Exp(-dt * 2.6));
            if (spinSpeed < 0.4) return false;
            spin.Angle = (spin.Angle + spinSpeed * dt) % 360;
            return true;
        }

        /// <summary>A few bars go from bass to treble. Many bars form a wave with the bass in the middle.</summary>
        bool MoveBars(double now, double dt)
        {
            if (levels.Length != bars.Length) levels = new double[bars.Length];
            bool moved = Music.Move(levels, bars.Length > 8, track.Playing, now, dt);
            for (int i = 0; i < bars.Length; i++)
            {
                double target = 0.1 + 0.9 * levels[i];
                if (Math.Abs(target - bars[i].ScaleY) > 0.01) bars[i].ScaleY = target;
            }
            return moved;
        }

        /// <summary>Long titles fade out at the edge and scroll back and forth.</summary>
        void UpdateMarquee()
        {
            var title = Part<TextBlock>("Title");
            var box = Part<FrameworkElement>("TitleBox");
            if (box.ActualWidth <= 0) return;
            title.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double extra = title.DesiredSize.Width - box.ActualWidth;
            string key = title.Text + "|" + extra + "|" + Animated + settings.Motion;
            if (key == marqueeKey) return;
            marqueeKey = key;

            var shift = new TranslateTransform();
            title.RenderTransform = shift;
            if (extra <= 1) { box.OpacityMask = null; return; }
            box.OpacityMask = new LinearGradientBrush(Colors.Black, Colors.Transparent,
                new Point(box.ActualWidth - 22, 0), new Point(box.ActualWidth, 0)) { MappingMode = BrushMappingMode.Absolute };
            if (!Animated || settings.Motion == "Light") return;

            extra += 22;
            double travel = Math.Max(1.2, extra / 34), t = 2.5;
            var move = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
            move.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t))));
            move.KeyFrames.Add(new EasingDoubleKeyFrame(-extra, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t += travel)), InOut));
            move.KeyFrames.Add(new LinearDoubleKeyFrame(-extra, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t += 2))));
            move.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t += travel)), InOut));
            shift.BeginAnimation(TranslateTransform.XProperty, Smooth(move));
        }
    }
}
