using System;
using System.Windows;
using System.Windows.Media;

namespace FragTunes
{
    /// <summary>
    /// A sheet of liquid glass: see-through in the middle, with light bending along the edges. It is painted
    /// once and kept as a picture. The game behind it is not blurred, because that would cost fps.
    /// </summary>
    class GlassPane : FrameworkElement
    {
        Color tint = OverlayView.DefaultAccent;
        double radius;

        public GlassPane() { IsHitTestVisible = false; }

        public Color Tint { set { if (tint != value) { tint = value; InvalidateVisual(); } } }
        public double Radius { set { if (radius != value) { radius = value; InvalidateVisual(); } } }

        static Color Mix(Color a, Color b, double part, double alpha)
        {
            return Color.FromArgb((byte)(255 * alpha), (byte)(a.R + (b.R - a.R) * part), (byte)(a.G + (b.G - a.G) * part), (byte)(a.B + (b.B - a.B) * part));
        }

        static Color White(double alpha) { return Color.FromArgb((byte)(255 * alpha), 255, 255, 255); }

        /// <summary>A gradient from evenly spaced colors.</summary>
        static Brush Line(Point from, Point to, params Color[] colors)
        {
            var brush = new LinearGradientBrush { StartPoint = from, EndPoint = to };
            for (int i = 0; i < colors.Length; i++) brush.GradientStops.Add(new GradientStop(colors[i], i / (double)(colors.Length - 1)));
            brush.Freeze();
            return brush;
        }

        /// <summary>A soft spot of light, placed and sized relative to the pane.</summary>
        static Brush Spot(Color color, double x, double y, double wide, double high)
        {
            var none = Color.FromArgb(0, color.R, color.G, color.B);
            var brush = new RadialGradientBrush { Center = new Point(x, y), GradientOrigin = new Point(x, y), RadiusX = wide, RadiusY = high };
            brush.GradientStops.Add(new GradientStop(color, 0));
            brush.GradientStops.Add(new GradientStop(none, 1));
            brush.Freeze();
            return brush;
        }

        static void Rim(DrawingContext dc, Rect box, double r, double inset, double width, Brush brush)
        {
            if (box.Width <= 2 * inset || box.Height <= 2 * inset) return;
            var pen = new Pen(brush, width);
            pen.Freeze();
            box.Inflate(-inset, -inset);
            r = Math.Max(0, r - inset);
            dc.DrawRoundedRectangle(null, pen, box, r, r);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 8 || h < 8) return;
            var box = new Rect(0, 0, w, h);
            double r = Math.Min(radius, Math.Min(w, h) / 2);
            Point top = new Point(0, 0), bottom = new Point(0, 1), corner = new Point(1, 1);
            var dark = Color.FromRgb(0x0A, 0x0D, 0x14);
            var light = Mix(tint, Colors.White, 0.45, 1);

            // The body: a little of the song's color, dark enough to read white text on a bright map.
            dc.DrawRoundedRectangle(Line(top, bottom, Mix(dark, tint, 0.28, 0.38), Mix(dark, tint, 0.1, 0.58)), null, box, r, r);
            // Light that went through the glass and gathers at the bottom, and a glint where it came in.
            dc.DrawRoundedRectangle(Spot(Color.FromArgb(0x6E, light.R, light.G, light.B), 0.74, 1.1, 0.42, 0.62), null, box, r, r);
            dc.DrawRoundedRectangle(Spot(White(0.34), 0.14, -0.12, 0.3, 0.62), null, box, r, r);

            // The curved reflection along the top.
            double drop = Math.Min(h * 0.3, 26);
            var sheet = new RectangleGeometry(new Rect(3, 3, w - 6, h - 6), Math.Max(0, r - 3), Math.Max(0, r - 3));
            var below = new EllipseGeometry(new Rect(-w * 0.2, drop, w * 1.4, h * 3));
            var shine = Geometry.Combine(sheet, below, GeometryCombineMode.Exclude, null);
            shine.Freeze();
            dc.DrawGeometry(Line(top, bottom, White(0.24), White(0.09), White(0)), null, shine);

            // The thick edge bends light: bright at two corners, split into a cold and a warm line, fading inwards.
            for (int i = 0; i < 6; i++)
            {
                double fade = (1 - i / 6.0) * (1 - i / 6.0);
                Rim(dc, box, r, 1.6 + i * 1.3, 1.4, Line(top, corner, White(0.2 * fade), White(0.03 * fade), White(0.14 * fade)));
            }
            Rim(dc, box, r, 2.4, 1, Line(top, corner, Color.FromArgb(0x70, 0x78, 0xDC, 0xFF), Color.FromArgb(0, 0x78, 0xDC, 0xFF), Color.FromArgb(0x50, 0x78, 0xDC, 0xFF)));
            Rim(dc, box, r, 3.6, 1, Line(top, corner, Color.FromArgb(0x48, 0xFF, 0x8C, 0xC8), Color.FromArgb(0, 0xFF, 0x8C, 0xC8), Color.FromArgb(0x5A, 0xFF, 0xA0, 0x78)));
            Rim(dc, box, r, 0.7, 1.4, Line(top, corner, White(0.9), White(0.22), White(0.16), White(0.72)));
        }
    }
}
