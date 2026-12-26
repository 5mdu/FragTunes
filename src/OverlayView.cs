using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace FragTunes
{
    /// <summary>
    /// Draws the overlay. Each look is a XAML file in ui/styles; this class fills in whichever of
    /// the well-known element names (Title, Cover, Fill, Ring, Bars...) that file contains.
    /// </summary>
    public class OverlayView : Border
    {
        static readonly Color DefaultAccent = Color.FromRgb(0xF0, 0xA6, 0x3C);

        readonly TranslateTransform slide = new TranslateTransform();
        FrameworkElement root;
        string loadedStyle;
        Brush scrimBrush;
        Settings settings;
        Track track;
        bool running;

        public OverlayView()
        {
            RenderTransform = slide;
            Opacity = 0;
        }

        T Part<T>(string name) where T : class { return root.FindName(name) as T; }

        void Toggle(string name, bool visible)
        {
            var e = Part<UIElement>(name);
            if (e != null) e.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        public void Apply(Settings s)
        {
            settings = s;
            if (loadedStyle != s.Style)
            {
                try { root = (FrameworkElement)Resource.LoadXaml("style." + s.Style + ".xaml"); }
                catch (ArgumentException) { root = (FrameworkElement)Resource.LoadXaml("style.Cover.xaml"); }
                loadedStyle = s.Style;
                Child = root;
                var scrim = Part<Shape>("Scrim");
                scrimBrush = scrim != null ? scrim.Fill : null;
                var clip = Part<FrameworkElement>("ClipHost");
                if (clip != null) clip.SizeChanged += delegate { UpdateClip(); };
                var box = Part<FrameworkElement>("TitleBox");
                if (box != null) box.SizeChanged += delegate { UpdateMarquee(); };
                var bar = Part<FrameworkElement>("Track");
                if (bar != null) bar.SizeChanged += delegate { UpdateProgress(); };
            }

            System.Windows.Documents.TextElement.SetFontFamily(root, new FontFamily(s.Font + ", Segoe UI"));
            Toggle("CoverBox", s.ShowCover);
            Toggle("Track", s.ShowProgress);
            Toggle("RingBox", s.ShowProgress);
            Toggle("Bars", s.ShowBars);

            var host = Part<UIElement>("BgHost");
            if (host != null)
            {
                host.Visibility = s.Background == "None" ? Visibility.Collapsed : Visibility.Visible;
                host.Opacity = s.BackgroundStrength;
                Part<Shape>("Scrim").Fill = s.Background == "Artwork" ? scrimBrush : new SolidColorBrush(Color.FromRgb(0x0E, 0x10, 0x14));
            }
            var text = Part<UIElement>("TextHost");
            if (text != null)
                text.Effect = host == null || s.Background == "None"
                    ? new DropShadowEffect { BlurRadius = 6, ShadowDepth = 1, Opacity = 0.9, Color = Colors.Black }
                    : null;

            UpdateClip();
            if (track != null) Fill();
            UpdateMotion();
        }

        void UpdateClip()
        {
            var clip = Part<FrameworkElement>("ClipHost");
            if (clip == null || settings == null || clip.ActualWidth <= 0) return;
            double r = Math.Min(settings.Corners, clip.ActualHeight / 2);
            clip.Clip = new RectangleGeometry(new Rect(0, 0, clip.ActualWidth, clip.ActualHeight), r, r);
        }

        /// <summary>Shows a track. A different song slides out and back in.</summary>
        public void Show(Track next)
        {
            bool newSong = track == null || track.Key != next.Key;
            bool newArt = track == null || track.Art != next.Art;
            bool playChanged = track == null || track.Playing != next.Playing;
            bool animate = newSong && track != null && running && settings.Animations;
            track = next;
            if (animate)
            {
                var fadeOut = new DoubleAnimation(0, TimeSpan.FromMilliseconds(160));
                fadeOut.Completed += delegate { Fill(); if (running) Enter(); };
                BeginAnimation(OpacityProperty, fadeOut);
            }
            else if (newSong || newArt) Fill();
            if (playChanged) UpdateMotion();
            UpdateProgress();
        }

        void Fill()
        {
            var title = Part<TextBlock>("Title");
            var artist = Part<TextBlock>("Artist");
            if (artist == null && track.Artist != "") title.Text = track.Title + "  \u2022  " + track.Artist;
            else title.Text = track.Title;
            if (artist != null)
            {
                artist.Text = track.Artist;
                artist.Visibility = track.Artist == "" ? Visibility.Collapsed : Visibility.Visible;
            }

            var art = track.Art;
            var accent = settings.CustomAccent() ?? (art != null ? art.Accent : DefaultAccent);
            var accentBrush = new SolidColorBrush(accent);
            accentBrush.Freeze();
            root.Resources["Accent"] = accentBrush;

            SetImage("Cover", art != null ? art.Cover : null);
            SetImage("Backdrop", settings.Background == "Artwork" && art != null ? art.Backdrop : null);
            Toggle("NoCover", art == null);
            UpdateMarquee();
            UpdateProgress();
        }

        void SetImage(string part, ImageSource image)
        {
            var shape = Part<Shape>(part);
            if (shape == null) return;
            shape.Fill = image == null ? null : new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        }

        public void UpdateProgress()
        {
            if (track == null || root == null) return;
            bool known = track.Length.TotalSeconds > 1;
            var now = track.CurrentPosition();
            double ratio = known ? now.TotalSeconds / track.Length.TotalSeconds : 0;

            var bar = Part<FrameworkElement>("Track");
            var fill = Part<FrameworkElement>("Fill");
            if (bar != null && fill != null) fill.Width = bar.ActualWidth * ratio;

            var ring = Part<Path>("Ring");
            if (ring != null) ring.Data = Arc(ring.Width / 2, ring.Width / 2 - ring.StrokeThickness / 2, ratio);

            Toggle("TimeBox", known && settings.ShowTime);
            var time = Part<TextBlock>("Time");
            if (time != null) time.Text = Format(now) + " / " + Format(track.Length);
        }

        static string Format(TimeSpan t)
        {
            return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        }

        static Geometry Arc(double center, double radius, double ratio)
        {
            if (ratio <= 0.001) return Geometry.Empty;
            double angle = Math.Min(ratio, 0.9999) * 2 * Math.PI;
            var figure = new PathFigure { StartPoint = new Point(center, center - radius) };
            figure.Segments.Add(new ArcSegment(
                new Point(center + radius * Math.Sin(angle), center - radius * Math.Cos(angle)),
                new Size(radius, radius), 0, ratio > 0.5, SweepDirection.Clockwise, true));
            var geometry = new PathGeometry();
            geometry.Figures.Add(figure);
            geometry.Freeze();
            return geometry;
        }

        // ---- motion ----

        public void Enter()
        {
            running = true;
            UpdateMotion();
            if (!settings.Animations)
            {
                BeginAnimation(OpacityProperty, null);
                Opacity = 1;
                return;
            }
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(260)));
            double from = settings.Position.EndsWith("Right") ? 24 : -24;
            slide.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(380)) { EasingFunction = ease });
        }

        public void Leave(Action done)
        {
            running = false;
            if (!settings.Animations) { BeginAnimation(OpacityProperty, null); Opacity = 0; UpdateMotion(); done(); return; }
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(200));
            fade.Completed += delegate { if (!running) { UpdateMotion(); done(); } };
            BeginAnimation(OpacityProperty, fade);
        }

        /// <summary>Loops only run while something is on screen, so a hidden overlay costs nothing.</summary>
        void UpdateMotion()
        {
            if (root == null || settings == null) return;
            bool moving = running && settings.Animations && track != null && track.Playing;

            var disc = Part<UIElement>("Disc");
            if (disc != null)
            {
                var rotate = disc.RenderTransform as RotateTransform;
                if (rotate == null || rotate.IsFrozen) disc.RenderTransform = rotate = new RotateTransform();
                rotate.BeginAnimation(RotateTransform.AngleProperty, moving
                    ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(9)) { RepeatBehavior = RepeatBehavior.Forever } : null);
            }

            var bars = Part<Panel>("Bars");
            if (bars != null)
            {
                double[] rest = { 0.45, 0.9, 0.6, 0.3 };
                int[] speed = { 420, 560, 370, 490 };
                for (int i = 0; i < bars.Children.Count; i++)
                {
                    var scale = new ScaleTransform(1, track != null && track.Playing ? rest[i % 4] : 0.18);
                    bars.Children[i].RenderTransformOrigin = new Point(0.5, 1);
                    bars.Children[i].RenderTransform = scale;
                    if (moving && settings.ShowBars)
                        scale.BeginAnimation(ScaleTransform.ScaleYProperty,
                            new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(speed[i % 4]))
                            {
                                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                                BeginTime = TimeSpan.FromMilliseconds(-150 * i),
                                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                            });
                }
            }
            UpdateMarquee();
        }

        /// <summary>Long titles fade out at the edge and scroll back and forth.</summary>
        void UpdateMarquee()
        {
            var title = Part<TextBlock>("Title");
            var box = Part<FrameworkElement>("TitleBox");
            if (title == null || box == null || box.ActualWidth <= 0) return;
            title.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double extra = title.DesiredSize.Width - box.ActualWidth;
            var shift = new TranslateTransform();
            title.RenderTransform = shift;
            if (extra <= 1) { box.OpacityMask = null; return; }

            box.OpacityMask = new LinearGradientBrush(Colors.Black, Colors.Transparent,
                new Point(box.ActualWidth - 22, 0), new Point(box.ActualWidth, 0)) { MappingMode = BrushMappingMode.Absolute };
            if (!running || !settings.Animations) return;
            extra += 22;
            double travel = extra / 32;
            var move = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
            double t = 2.5;
            move.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t))));
            move.KeyFrames.Add(new LinearDoubleKeyFrame(-extra, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t += travel))));
            move.KeyFrames.Add(new LinearDoubleKeyFrame(-extra, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t += 2))));
            move.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t += 0.5))));
            shift.BeginAnimation(TranslateTransform.XProperty, move);
        }
    }
}
