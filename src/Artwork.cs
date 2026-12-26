using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FragTunes
{
    /// <summary>Album art plus the blurred backdrop and accent color derived from it.</summary>
    public class Artwork
    {
        const int Small = 48;

        public BitmapSource Cover { get; private set; }
        /// <summary>For the spinning record, where scaling the full cover every frame would be wasteful.</summary>
        public BitmapSource Label { get; private set; }
        public BitmapSource Backdrop { get; private set; }
        public Color Accent { get; private set; }

        public static Artwork FromBytes(byte[] bytes)
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelHeight = 256;
            image.StreamSource = new MemoryStream(bytes);
            image.EndInit();
            image.Freeze();
            return FromImage(image);
        }

        static Artwork FromImage(BitmapSource image)
        {
            var scaled = new TransformedBitmap(image,
                new ScaleTransform((double)Small / image.PixelWidth, (double)Small / image.PixelHeight));
            var bgra = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
            int w = bgra.PixelWidth, h = bgra.PixelHeight;
            var pixels = new byte[w * h * 4];
            bgra.CopyPixels(pixels, w * 4, 0);

            var accent = PickAccent(pixels);
            // Blurring a tiny copy once is far cheaper than a live blur effect over a game.
            for (int i = 0; i < 3; i++)
            {
                pixels = BoxBlur(pixels, w, h, 4, true);
                pixels = BoxBlur(pixels, w, h, 4, false);
            }
            var backdrop = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
            backdrop.Freeze();
            double labelScale = 128.0 / Math.Max(image.PixelWidth, image.PixelHeight);
            var label = new CachedBitmap(new FormatConvertedBitmap(new TransformedBitmap(image, new ScaleTransform(labelScale, labelScale)),
                PixelFormats.Pbgra32, null, 0), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            label.Freeze();
            return new Artwork { Cover = image, Label = label, Backdrop = backdrop, Accent = accent };
        }

        static byte[] BoxBlur(byte[] src, int w, int h, int radius, bool horizontal)
        {
            var dst = new byte[src.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    for (int c = 0; c < 4; c++)
                    {
                        int sum = 0;
                        for (int d = -radius; d <= radius; d++)
                        {
                            int sx = horizontal ? Math.Max(0, Math.Min(w - 1, x + d)) : x;
                            int sy = horizontal ? y : Math.Max(0, Math.Min(h - 1, y + d));
                            sum += src[(sy * w + sx) * 4 + c];
                        }
                        dst[(y * w + x) * 4 + c] = (byte)(sum / (radius * 2 + 1));
                    }
            return dst;
        }

        /// <summary>Finds the most prominent vivid hue, then lifts it so it reads on a dark panel.</summary>
        static Color PickAccent(byte[] bgra)
        {
            const int Buckets = 24;
            var weight = new double[Buckets];
            var satSum = new double[Buckets];
            var hueSum = new double[Buckets];
            for (int i = 0; i < bgra.Length; i += 4)
            {
                double hue, sat, val;
                ToHsv(bgra[i + 2], bgra[i + 1], bgra[i], out hue, out sat, out val);
                double score = sat * sat * val;
                int b = (int)(hue / 360 * Buckets) % Buckets;
                weight[b] += score;
                satSum[b] += sat * score;
                hueSum[b] += hue * score;
            }
            int best = 0;
            for (int i = 1; i < Buckets; i++) if (weight[i] > weight[best]) best = i;
            // Black and white covers get a neutral accent instead of a made-up color.
            if (weight[best] < bgra.Length / 4 * 0.004) return Color.FromRgb(0xF2, 0xF2, 0xF0);
            double s = Math.Max(0.4, Math.Min(0.72, satSum[best] / weight[best]));
            return FromHsv(hueSum[best] / weight[best], s, 0.98);
        }

        static void ToHsv(byte r8, byte g8, byte b8, out double h, out double s, out double v)
        {
            double r = r8 / 255.0, g = g8 / 255.0, b = b8 / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            v = max;
            s = max <= 0 ? 0 : d / max;
            if (d <= 0) h = 0;
            else if (max == r) h = 60 * ((g - b) / d);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
            if (h < 0) h += 360;
        }

        static Color FromHsv(double h, double s, double v)
        {
            Func<double, byte> channel = n =>
            {
                double k = (n + h / 60) % 6;
                return (byte)Math.Round(255 * (v - v * s * Math.Max(0, Math.Min(k, Math.Min(4 - k, 1)))));
            };
            return Color.FromRgb(channel(5), channel(3), channel(1));
        }

        /// <summary>An original cover for previews, so no real album art ships with the app.</summary>
        public static Artwork Demo()
        {
            const double S = 256;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x1B, 0x15, 0x3A), Color.FromRgb(0xE2, 0x4E, 0x5B), 90), null, new Rect(0, 0, S, S));
                dc.DrawEllipse(new LinearGradientBrush(Color.FromRgb(0xFF, 0xD3, 0x7A), Color.FromRgb(0xFF, 0x7A, 0x59), 90), null, new Point(150, 128), 62, 62);
                for (int i = 0; i < 5; i++)
                    dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xC9, 0x46, 0x5C)), null, new Rect(80, 138 + i * 12, 140, 2 + i));
                var hills = Geometry.Parse("M0,190 L50,160 92,182 140,150 190,186 226,168 256,180 256,256 0,256Z");
                dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0x2A, 0x14, 0x36)), null, hills);
                var front = Geometry.Parse("M0,222 L70,196 130,222 186,204 256,226 256,256 0,256Z");
                dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0x12, 0x0B, 0x20)), null, front);
            }
            var bitmap = new RenderTargetBitmap((int)S, (int)S, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return FromImage(bitmap);
        }
    }
}
