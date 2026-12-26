using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FragTunes
{
    /// <summary>Draws a crosshair from the settings, or a picture the user picked.</summary>
    public class CrosshairView : FrameworkElement
    {
        const double Box = 160;
        Settings settings;
        string imagePath;
        BitmapSource image;
        double screenHeight = 1080;

        public CrosshairView()
        {
            Width = Height = Box;
            RenderOptions.SetEdgeMode(this, EdgeMode.Unspecified);
        }

        /// <summary>Height of the picture the crosshair sits on, in pixels.</summary>
        public double ScreenHeight
        {
            get { return screenHeight; }
            set { if (value > 0 && value != screenHeight) { screenHeight = value; InvalidateVisual(); } }
        }

        /// <summary>The size on screen, in whole pixels, across (X) and up and down (Y).</summary>
        struct Lines
        {
            public double LengthX, LengthY, ThickX, ThickY, GapX, GapY;
        }

        /// <summary>
        /// CS2 fits a crosshair to the height of the screen and draws whole pixels, so nothing is ever blurry.
        /// The gap counts from the middle of the screen there, and from the edge of the lines here.
        /// </summary>
        static Lines Measure(Settings s, double screenHeight)
        {
            double y = s.CrosshairHeight > 0 ? screenHeight / s.CrosshairHeight : 1, x = s.CrosshairStretched ? y * s.CrosshairStretch : y;
            double middle = s.CrosshairGap + Math.Ceiling(s.CrosshairThickness / 2);
            var r = new Lines { LengthX = Whole(s.CrosshairLength * x), LengthY = Whole(s.CrosshairLength * y), ThickX = Whole(s.CrosshairThickness * x), ThickY = Whole(s.CrosshairThickness * y) };
            r.GapX = Math.Round(middle * x, MidpointRounding.AwayFromZero) - Math.Ceiling(r.ThickX / 2);
            r.GapY = Math.Round(middle * y, MidpointRounding.AwayFromZero) - Math.Ceiling(r.ThickY / 2);
            return r;
        }

        static double Whole(double size) { return Math.Max(1, Math.Round(size, MidpointRounding.AwayFromZero)); }

        public void Apply(Settings s)
        {
            settings = s;
            Opacity = s.CrosshairOpacity;
            if (imagePath != s.CrosshairImage)
            {
                imagePath = s.CrosshairImage;
                image = null;
                if (imagePath != "none") LoadImage();
            }
            InvalidateVisual();
        }

        void LoadImage()
        {
            try
            {
                var loaded = new BitmapImage();
                loaded.BeginInit();
                loaded.CacheOption = BitmapCacheOption.OnLoad;
                loaded.UriSource = new Uri(imagePath);
                loaded.EndInit();
                loaded.Freeze();
                image = loaded;
            }
            catch (Exception e) { Log.Write("Could not open the crosshair picture", e); }
        }

        static Color ColorOf(Settings s)
        {
            try { return (Color)ColorConverter.ConvertFromString(s.CrosshairColor); }
            catch (FormatException) { return Colors.Lime; }
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (settings == null) return;
            const double C = Box / 2;
            if (image != null)
            {
                double scale = Math.Min(1, (Box - 4) / Math.Max(image.PixelWidth, image.PixelHeight));
                double w = Math.Round(image.PixelWidth * scale), h = Math.Round(image.PixelHeight * scale);
                dc.DrawImage(image, new Rect(Math.Round(C - w / 2), Math.Round(C - h / 2), w, h));
                return;
            }

            var color = new SolidColorBrush(ColorOf(settings));
            color.Freeze();
            if (settings.CrosshairOutline)
            {
                // One black pixel around the shape, or only above and to the left of it.
                dc.PushOpacity(settings.CrosshairOutlineOpacity);
                Draw(dc, Brushes.Black, 1);
                dc.Pop();
            }
            Draw(dc, color, 0);
        }

        void Draw(DrawingContext dc, Brush brush, double grow)
        {
            const double C = Box / 2;
            var size = Measure(settings, screenHeight);
            double len = size.LengthY, thick = size.ThickY, gap = size.GapY;
            string shape = settings.CrosshairShape;
            double half = thick / 2;
            Action<double, double, double, double> bar = (x, y, w, h) =>
                dc.DrawRectangle(brush, null, new Rect(x - grow, y - grow, w + (settings.CrosshairHalfOutline ? 1 : 2) * grow, h + (settings.CrosshairHalfOutline ? 1 : 2) * grow));
            var pen = new Pen(brush, thick + 2 * grow) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat, LineJoin = PenLineJoin.Miter };
            Action<string> path = data => dc.DrawGeometry(null, pen, Geometry.Parse(data));
            Func<double, string> n = v => v.ToString("0.###", CultureInfo.InvariantCulture);

            if (shape == "Cross" || shape == "T")
            {
                double right = C + Math.Ceiling(size.ThickX / 2), left = right - size.ThickX, bottom = C + Math.Ceiling(size.ThickY / 2), top = bottom - size.ThickY;
                bar(right + size.GapX, top, size.LengthX, size.ThickY);
                bar(left - size.GapX - size.LengthX, top, size.LengthX, size.ThickY);
                bar(left, bottom + size.GapY, size.ThickX, size.LengthY);
                if (shape == "Cross") bar(left, top - size.GapY - size.LengthY, size.ThickX, size.LengthY);
                if (settings.CrosshairDot) bar(left, top, size.ThickX, size.ThickY);
                return;
            }
            else if (shape == "X")
            {
                double a = (gap + 1) * 0.7071, b = a + len * 0.7071 + grow * 0.7071;
                a = Math.Max(0, a - grow * 0.7071);
                foreach (int sx in new[] { -1, 1 })
                    foreach (int sy in new[] { -1, 1 })
                        dc.DrawLine(pen, new Point(C + sx * a, C + sy * a), new Point(C + sx * b, C + sy * b));
            }
            else if (shape == "Circle") dc.DrawEllipse(null, pen, new Point(C, C), len + half, len + half);
            else if (shape == "Diamond")
                path("M" + n(C) + "," + n(C - len) + " L" + n(C + len) + "," + n(C) + " " + n(C) + "," + n(C + len) + " " + n(C - len) + "," + n(C) + "Z");
            else if (shape == "Chevron")
                path("M" + n(C - len) + "," + n(C + len + gap) + " L" + n(C) + "," + n(C + gap) + " " + n(C + len) + "," + n(C + len + gap));
            else if (shape == "Brackets")
            {
                double e = gap + len, k = Math.Max(2, len * 0.45);
                foreach (int s in new[] { -1, 1 })
                    path("M" + n(C + s * (e - k)) + "," + n(C - len) + " H" + n(C + s * e) + " V" + n(C + len) + " H" + n(C + s * (e - k)));
            }

            if (shape == "Dot" || settings.CrosshairDot)
            {
                double r = shape == "Dot" ? len / 2 : Math.Max(1, thick / 2 + 0.5);
                dc.DrawEllipse(brush, null, new Point(C, C), r + grow, r + grow);
            }
        }

        /// <summary>
        /// The closest match with CS2's own crosshair settings, for pasting into its console.
        /// CS2 can only draw crosses, T shapes and dots.
        /// </summary>
        public static string ForCs2(Settings s)
        {
            if (s.CrosshairImage != "none" || s.CrosshairShape != "Cross" && s.CrosshairShape != "T" && s.CrosshairShape != "Dot") return null;
            bool dotOnly = s.CrosshairShape == "Dot";
            var c = ColorOf(s);
            Func<double, string> n = v => v.ToString("0.##", CultureInfo.InvariantCulture);
            return string.Join("; ", new[]
            {
                "cl_crosshairstyle " + (dotOnly ? 6 : 4),
                "cl_crosshair_length " + n(s.CrosshairLength),
                "cl_crosshair_thickness " + n(dotOnly ? s.CrosshairLength : s.CrosshairThickness),
                "cl_crosshair_gap " + n(s.CrosshairGap + Math.Ceiling(s.CrosshairThickness / 2)),
                "cl_crosshair_screen_height " + n(s.CrosshairHeight > 0 ? s.CrosshairHeight : Native.GetSystemMetrics(1)),
                "cl_crosshairdot " + (dotOnly || s.CrosshairDot ? 1 : 0),
                "cl_crosshair_t " + (s.CrosshairShape == "T" ? 1 : 0),
                "cl_crosshair_drawoutline " + (!s.CrosshairOutline ? 0 : s.CrosshairHalfOutline ? 2 : 1),
                "cl_crosshairoutline_a " + (int)Math.Round(255 * s.CrosshairOutlineOpacity),
                "cl_crosshaircolor_r " + c.R, "cl_crosshaircolor_g " + c.G, "cl_crosshaircolor_b " + c.B,
                "cl_crosshaircolor_a " + (int)Math.Round(255 * s.CrosshairOpacity)
            });
        }
    }

    /// <summary>
    /// Crosshair settings used by professional players, as listed on prosettings.net on 26 December 2026.
    /// Length, thickness and gap are CS2's own numbers, made for a screen of the given height.
    /// Stretch is how much wider the player's screen shows them. The code imports the original into CS2.
    /// </summary>
    class ProCrosshair
    {
        public readonly string Name, Color, Code;
        readonly int length, thickness, gap, height, outline;
        readonly bool dot;
        readonly double stretch, opacity, outlineOpacity;

        ProCrosshair(string name, int length, int thickness, int gap, string color, int height, double stretch, string code,
            double opacity = 1, bool dot = false, int outline = 0, double outlineOpacity = 1)
        {
            Name = name; Color = color; Code = code;
            // CS2 counts the gap from the middle of the screen, this app from the edge of the lines.
            this.length = length; this.thickness = thickness; this.gap = gap - (thickness + 1) / 2;
            this.height = height; this.stretch = stretch; this.opacity = opacity;
            this.dot = dot; this.outline = outline; this.outlineOpacity = outlineOpacity;
        }

        // Outline: 1 is all around, 2 only above and to the left.
        public static readonly ProCrosshair[] All =
        {
            new ProCrosshair("jL", 3, 1, 2, "#00FF87", 960, 1.3333, "CSrSUSeb4VSYxmNKG64hKYC2nXKyi8mreHXdMYwcyiL5TV"),
            new ProCrosshair("donk", 2, 2, 1, "#FFFF00", 960, 1.3333, "CSGNEeqn4GjWExbuYBxJPx5DsYYqONGV7S3jWGvCB6zeGG"),
            new ProCrosshair("m0NESY", 2, 1, 1, "#00FFFF", 960, 1.3333, "CSAEKdatyxyWi78fN5TjTKEMyJ3P59VHNqrVAW7yuKT4PF"),
            new ProCrosshair("ZywOo", 2, 2, 2, "#DAEA7B", 768, 1.3333, "CS2Rt4R9q329wNbsO5xJAcn9kNyNmtMAYwd9f3xsmsM8NN", opacity: 0.863),
            new ProCrosshair("s1mple", 2, 2, 1, "#00FFFF", 960, 1.3333, "CStd7kL4NHNKO3VZkL8XbqadmXZpquWuDZFP62PuXb8pqj"),
            new ProCrosshair("NiKo", 2, 3, 2, "#00FF91", 960, 1.3333, "CSwXddhGqBrC2XxYXWX3zbDnCz8e3MnDOyhaN7XKRe3Wab"),
            new ProCrosshair("ropz", 4, 1, 2, "#00FF00", 1080, 1, "CSUxjvBKxbaTKG5sfdufqzDvzeAiaTuveQmT6XFOvWmvAc"),
            new ProCrosshair("XANTARES", 5, 1, 5, "#32FA32", 768, 1.3333, "CSbTEaGDR5GhNAifhXfx8dnavVdRCvsLSCeTDvSS8ndJQE"),
            new ProCrosshair("kyousuke", 2, 2, 1, "#B0D4FF", 960, 1.3333, "CSkQa6Us6vXOiEEdBnUqVqBFYxQ9nphqEsdyiLbroGCySZ"),
            new ProCrosshair("device", 2, 2, 1, "#00FFFF", 960, 1, "CSb7uHXB989YebCcoiuafDiUKZntFPoXCVySN5sMcwOAYF"),
            new ProCrosshair("Twistzz", 2, 2, 1, "#00FFFF", 900, 1.3333, "CSFscmuTV5hDEztsry8cLXjfXSBRvkpYSpTFAnYxUrz4Qh"),
            new ProCrosshair("frozen", 2, 2, 1, "#00FF00", 960, 1.3333, "CSaAsoy9DT4B5riyhSW3nbE7EfjF5ib5psc4LDd7byXdxJ", outline: 2, outlineOpacity: 0.588),
            new ProCrosshair("b1t", 2, 2, 1, "#00FF00", 960, 1.3333, "CSqvLJtn4UrvzStpGJP9PjwVCYhsA44tkbwDWbeiLZKGhF"),
            new ProCrosshair("broky", 4, 2, 2, "#FFFF00", 960, 1.3333, "CSGO-vBPqC-DXDO5-LxjkU-WBSvZ-9mUCP", opacity: 0.784),
            new ProCrosshair("flameZ", 3, 1, 2, "#00E5FF", 960, 1.3333, "CSCTWJSVydL9ecJ292AFNuNd7tj4qfJTDzV34iQqryCjhj", dot: true),
            new ProCrosshair("molodoy", 2, 2, 2, "#00E5FF", 960, 1.3333, "CSh6cDwObZ4jahyG8EJtLvFxpLssOsqXkt4KnrpqoGCySZ"),
            new ProCrosshair("sh1ro", 2, 2, 1, "#00FF00", 864, 1.3333, "CSBxKrcaLUVjhUmOKLuKNiNL9ZnKVo475iaKFOGKEDDO3Z"),
            new ProCrosshair("apEX", 3, 2, 2, "#FFDF00", 960, 1.3333, "CSssh7Eq7kTu7WGZrLuXeiHKnYBeYVafwmHrO5YROAh3HB"),
            new ProCrosshair("mezii", 2, 2, 1, "#00F6FF", 960, 1.3333, "CS3RTbhMkh3ozdNePPpfcsApbWLnyrVy8993x8q5FK6DHE"),
            new ProCrosshair("karrigan", 4, 1, 1, "#00FF00", 960, 1.3333, "CSeCp9XMQKXwce9Qh7kx6qMFeihKGPL5Qi6saXsfxtqpzA", outline: 2),
            new ProCrosshair("rain", 2, 2, 1, "#00FF00", 1024, 1.1378, "CSnBAzYp5uNERqbePBrROJnWAHTV5Lop7nj4yGRzEYpX5R"),
            new ProCrosshair("Magisk", 4, 1, 3, "#62C552", 1080, 1.3333, "CSyVxJWORPyVp7szj4FauKTAcijds2MpoO5YemRQK5aODT"),
            new ProCrosshair("huNter", 2, 2, 2, "#00FFFF", 960, 1.4222, "CS2FiEE2R8adYwabVpOWsYLQUnGORd6o2A7PZbeiLZKGhF"),
            new ProCrosshair("zont1x", 3, 1, 2, "#FFFFFF", 768, 1.3333, "CSjUSNNAY5RBt2uVjLwEDEBz9ZBtWnA8Of6HWRuZpSjtxH"),
            new ProCrosshair("chopper", 4, 3, 3, "#05FF02", 1024, 1, "CSmKsZAKwa3vtbM7sMKkF7u7JLcmUc2SaT7XGjvpZRxEhF"),
            new ProCrosshair("magixx", 2, 2, 1, "#00FFFF", 1080, 1, "CS7OUHLFkK5XZqANxWHXh4tKymopbbFjjPwO2veyqEOPLX"),
            new ProCrosshair("Jame", 2, 1, 0, "#FAFAFA", 960, 1.3333, "CShRKw4iuRavYQumGNHdDN7dsnFhRoENMYG6L4bkXrwZCW", dot: true, outline: 1),
            new ProCrosshair("FalleN", 3, 2, 0, "#7BFF6A", 960, 1.3333, "CSTzoOeGZ9NB77HpY8rkXe9ASWE3MfQrxaSJRtAVuOn3EN", opacity: 0.667),
            new ProCrosshair("EliGE", 3, 2, 0, "#FF0000", 1080, 1, "CSCB5iAWxudyYWuvJQcdj2sf6OXesJSQ9MFzthpzpN2Nym", outline: 1),
            new ProCrosshair("NAF", 2, 2, 1, "#00FF91", 960, 1.3333, "CSThwkEFs63W3UmOzk7raBHcXq8kx9NN25qGS3kH5yY7tW"),
            new ProCrosshair("blameF", 3, 1, 1, "#00FF00", 960, 1.3333, "CSfsPBuzDvrsDEPPcfkrui2iRRQsA44tkbwDWbeiLZKGhF"),
            new ProCrosshair("torzsi", 2, 2, 1, "#00FF00", 960, 1.3333, "CSM9yeif5somwBWXz5xPknj5SjSSH6vKEODqo6d4eWmv9A"),
            new ProCrosshair("xertioN", 2, 2, 1, "#CCFF00", 1080, 1, "CSyDhevm3i5QSoSziNEe9qPSRWfuSJNHijwO7XwhfhuKUU"),
            new ProCrosshair("Brollan", 2, 2, 1, "#00FFFF", 960, 1.3333, "CSb7uHXB989YebCcoiuafDiUKZntFPoXCVySN5sMcwOAYF"),
            new ProCrosshair("siuhy", 3, 1, 1, "#00FFFF", 1080, 1, "CSxNamNvNf6tEfJchwOidtyr3NLKVvYy8tVBUpfvtmafVP"),
            new ProCrosshair("Spinx", 2, 2, 1, "#00FF00", 960, 1.3333, "CSqvLJtn4UrvzStpGJP9PjwVCYhsA44tkbwDWbeiLZKGhF"),
            new ProCrosshair("Jimpphat", 2, 2, 1, "#00FF39", 960, 1, "CSyPyLOSGxNCKGoH6EyOL4dYAtZsPLBdQtMycWzFfSjdrf"),
            new ProCrosshair("IceBerg", 14, 2, 5, "#00FF0E", 960, 1, "CS75qFiBw2t7i9X8sHV4AnWVoxOzhXp3VGf2va9dYVdMbY", outline: 2),
            new ProCrosshair("iM", 4, 1, 3, "#25FF00", 960, 1.3333, "CSMtHicLQD56yYJJcoQVZMkHKJzBEFPOGqk2ZEvtnRhjyE", opacity: 0.824),
            new ProCrosshair("Aleksib", 2, 2, 1, "#32FA32", 1080, 1.3333, "CSDcomrJBKpqwRGP3676xoNKTGhHdCOaZ6xY5v5wUQHzyD"),
            new ProCrosshair("Wicadia", 4, 1, 2, "#00FF00", 960, 1.3333, "CSOrscXLqUUwGpNt8p2NpxC2CoNqWXcRQwB8vhESkpATyF"),
            new ProCrosshair("woxic", 6, 1, 4, "#FF3281", 960, 1.3333, "CSNKVaehG52BbGmbdDH9a36Xqa82mW7JrVQAGdNWfQZASc"),
            new ProCrosshair("HooXi", 3, 2, 1, "#00FFFF", 1050, 1.1111, "CSCJfUrh9c5zzsVtitRhzWx6PGHpJuOzkMT9mEUnJ4XsbW"),
            new ProCrosshair("YEKINDAR", 2, 2, 1, "#00FF00", 1050, 1.1111, "CS8HQyFqkQbOCTdaOQ9c2Adkh6hK3JN6UoKwiEUnJ4XsbW"),
            new ProCrosshair("KSCERATO", 4, 1, 2, "#00FF39", 960, 1.3333, "CSOAprQvZsK5zjXAaEp5AV89v46yhxWzYZYwtumE8WnO6O"),
            new ProCrosshair("yuurih", 2, 2, 1, "#00FFFF", 960, 1.3333, "CSb7uHXB989YebCcoiuafDiUKZntFPoXCVySN5sMcwOAYF"),
            new ProCrosshair("Ax1Le", 5, 1, 3, "#00FFC0", 960, 1, "CSahuKeJUFyOX2SPGB9cKJpVL5qGydZHG4G42CJcb4rcnQ"),
            new ProCrosshair("TeSeS", 2, 2, 1, "#00FFFF", 1080, 1.3333, "CS7OUHLFkK5XZqANxWHXh4tKymopbbFjjPwO2veyqEOPLX"),
            new ProCrosshair("kyxsan", 2, 2, 1, "#B0D4FF", 960, 1.3333, "CSkQa6Us6vXOiEEdBnUqVqBFYxQ9nphqEsdyiLbroGCySZ"),
            new ProCrosshair("NertZ", 2, 2, 1, "#00FF00", 1080, 1.3333, "CSw3CaWmBcxS4tZpp7HSRmxQzQUkEyLP26WZeSfdVHvisb"),
            new ProCrosshair("stavn", 2, 2, 1, "#00FFFF", 960, 1, "CSWPGeYajpojH3bbuBd4qQzymN44JiquDNSTUZNxVvGZ2c"),
            new ProCrosshair("jabbi", 2, 2, 1, "#FFFFFF", 960, 1.3333, "CSEdromTGM7ij4BWeDiWRhvP5pGSYTZoO3TFLyE2uKT4PF"),
            new ProCrosshair("Staehr", 2, 2, 1, "#FFFFFF", 960, 1.3333, "CSEdromTGM7ij4BWeDiWRhvP5pGSYTZoO3TFLyE2uKT4PF"),
            new ProCrosshair("nqz", 2, 2, 1, "#00FFE5", 960, 1.3333, "CSdGxSqoRFGzp4T5ESrXeqYNfUVFQf7hSJY8rTcXqyCjhj"),
            new ProCrosshair("hallzerk", 4, 1, 2, "#00FF00", 960, 1.3333, "CSOrscXLqUUwGpNt8p2NpxC2CoNqWXcRQwB8vhESkpATyF"),
            new ProCrosshair("Grim", 16, 3, 5, "#3FF300", 1080, 1, "CSVzcrzGM3Tu6EOmDUinMpr62JVtxZXzrrVVWyoT68GJJA"),
            new ProCrosshair("910", 2, 2, 1, "#FFFFFF", 960, 1.3333, "CSEdromTGM7ij4BWeDiWRhvP5pGSYTZoO3TFLyE2uKT4PF"),
            new ProCrosshair("bLitz", 2, 2, 1, "#FFFFFF", 1024, 1, "CSBteVSVHmb2ARuMo6AqPGmQ3X35SmKjjDH6nczHpJyLnR"),
            new ProCrosshair("Senzu", 2, 2, 1, "#00FFFF", 960, 1.3333, "CS9KRbBZJMyfHNknJ997LP8Ds65MmrMa5PUwdULJsj6GpK"),
            new ProCrosshair("mzinho", 4, 1, 2, "#FCFF00", 1024, 1.3333, "CSbbVsjeG4tTm3hvPpDzdtGoVqMre4kCP8WUCDhoOAbbjb"),
            new ProCrosshair("ewjerkz", 3, 1, 2, "#00FFCB", 960, 1.3333, "CSJV8Ep64zTnpbhNiNaBTLFYGPq6hwFn6eGvj2fL4A6rQC"),
            new ProCrosshair("Stewie2K", 4, 2, 2, "#32FAF8", 960, 1, "CSx678thTaOOAkFX3ox8yxYZCT6BGEG8kQ6bf4ZZFOPD7L"),
            new ProCrosshair("shox", 3, 3, 2, "#C9FF00", 960, 1, "CSbmEYkotXTtxNPNsfVpC4q4moJQ7x7KSySTEsafNGBWWM"),
            new ProCrosshair("GeT_RiGhT", 7, 3, 0, "#2CFF00", 1050, 1.1111, "CS9RamXrH3TsdoyNbW4dNUdfG3t6LrRCMx6rqjSFm4YLYk", opacity: 0.761, dot: true)
        };

        /// <summary>Distance from the middle to the tip of a line, in CS2's own pixels.</summary>
        public double Reach { get { return length + gap + Math.Ceiling(thickness / 2.0); } }
        public int Height { get { return height; } }

        public void Use(Settings s)
        {
            s.CrosshairImage = "none";
            s.CrosshairShape = "Cross";
            s.CrosshairLength = length;
            s.CrosshairThickness = thickness;
            s.CrosshairGap = gap;
            s.CrosshairHeight = height;
            s.CrosshairStretch = stretch;
            s.CrosshairDot = dot;
            s.CrosshairOutline = outline > 0;
            s.CrosshairHalfOutline = outline == 2;
            s.CrosshairOutlineOpacity = outlineOpacity;
            s.CrosshairOpacity = opacity;
            s.CrosshairColor = Color;
            s.CrosshairPro = Name;
        }

        bool SameLines(Settings s)
        {
            return Name == s.CrosshairPro && s.CrosshairImage == "none" && s.CrosshairShape == "Cross" && s.CrosshairLength == length
                && s.CrosshairThickness == thickness && s.CrosshairGap == gap && s.CrosshairDot == dot && s.CrosshairOutline == outline > 0
                && Math.Abs(s.CrosshairOpacity - opacity) < 0.001 && s.CrosshairColor == Color;
        }

        /// <summary>The picked pro, as long as nothing was changed since.</summary>
        public static ProCrosshair Picked(Settings s)
        {
            foreach (var p in All)
                if (p.SameLines(s) && s.CrosshairHeight == p.height && Math.Abs(s.CrosshairStretch - p.stretch) < 0.001) return p;
            return null;
        }

        /// <summary>Before 1.6, picks were saved without the screen they were made for.</summary>
        public static void Upgrade(Settings s)
        {
            foreach (var p in All) if (p.SameLines(s)) { p.Use(s); return; }
        }
    }

    /// <summary>Holds the crosshair in the exact middle of the game.</summary>
    class CrosshairWindow : FloatingWindow
    {
        readonly CrosshairView view = new CrosshairView();
        readonly ScaleTransform toPixels = new ScaleTransform(1, 1);
        Native.Rect lastArea;
        DateTime raised;

        public CrosshairWindow() : base("FragTunes Crosshair")
        {
            view.LayoutTransform = toPixels;
            view.IsHitTestVisible = false;
            Content = view;
        }

        public void Update(Settings settings, bool show, Native.Rect area, bool changed)
        {
            if (!show) { if (IsVisible) Hide(); return; }
            if (changed || !IsVisible) view.Apply(settings);
            view.ScreenHeight = area.Bottom - area.Top;
            bool appeared = !IsVisible;
            if (appeared) Show();
            if (!appeared && area.Equals(lastArea) && DateTime.UtcNow - raised < TimeSpan.FromSeconds(3)) return;
            toPixels.ScaleX = toPixels.ScaleY = 1 / Dpi;
            UpdateLayout();
            Native.Rect mine;
            Native.GetWindowRect(Handle, out mine);
            lastArea = area;
            raised = DateTime.UtcNow;
            MoveTo(new Point((area.Left + area.Right) / 2 - (mine.Right - mine.Left) / 2, (area.Top + area.Bottom) / 2 - (mine.Bottom - mine.Top) / 2));
        }
    }
}
