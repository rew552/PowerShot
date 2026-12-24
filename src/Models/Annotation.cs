using System;
using System.Drawing;
using WpfPoint = System.Windows.Point;

namespace PowerShot.Models
{
    internal enum AnnotationTool { Redact, Frame, Arrow, Number }

    // One undo entry holds geometry in source pixels, independent of zoom and crop.
    internal sealed class Annotation
    {
        public AnnotationTool Tool { get; private set; }
        public Rectangle Bounds { get; private set; }
        public Rectangle Interior { get; private set; }
        public PointF[] Arrow { get; private set; }
        public int Number { get; private set; }

        private Annotation(AnnotationTool tool)
        {
            Tool = tool;
        }

        public static Annotation Create(AnnotationTool tool, WpfPoint start, WpfPoint end, Size image, int number)
        {
            int stroke = Math.Max(3, Math.Min(16, (int)Math.Round(Math.Max(image.Width, image.Height) / 340.0)));
            if (tool == AnnotationTool.Number)
            {
                int diameter = Math.Min(9 * stroke, Math.Min(image.Width, image.Height));
                int left = Math.Max(0, Math.Min(image.Width - diameter, (int)Math.Round(start.X) - diameter / 2));
                int top = Math.Max(0, Math.Min(image.Height - diameter, (int)Math.Round(start.Y) - diameter / 2));
                return new Annotation(tool) { Number = number, Bounds = new Rectangle(left, top, diameter, diameter) };
            }

            start = Clamp(start, image);
            end = Clamp(end, image);
            if (tool == AnnotationTool.Arrow)
            {
                var direction = end - start;
                double length = direction.Length;
                if (length < 1) return null;
                direction.Normalize();
                var normal = new System.Windows.Vector(-direction.Y, direction.X);
                double headLength = Math.Min(5 * stroke, length / 2);
                var neck = end - direction * headLength;
                var wing = normal * (headLength * 0.6);
                var shaft = normal * Math.Min(stroke * 0.75, headLength * 0.3);
                return new Annotation(tool)
                {
                    Arrow = new[] { Pixel(start + shaft), Pixel(neck + shaft), Pixel(neck + wing), Pixel(end),
                                    Pixel(neck - wing), Pixel(neck - shaft), Pixel(start - shaft) }
                };
            }

            if (start.X == end.X || start.Y == end.Y) return null;
            // Round outwards so even a fraction of a pixel selected for redaction is covered.
            var bounds = Rectangle.FromLTRB(
                (int)Math.Floor(Math.Min(start.X, end.X)), (int)Math.Floor(Math.Min(start.Y, end.Y)),
                (int)Math.Ceiling(Math.Max(start.X, end.X)), (int)Math.Ceiling(Math.Max(start.Y, end.Y)));
            var item = new Annotation(tool) { Bounds = bounds };
            if (tool == AnnotationTool.Frame)
            {
                // Even on a large monitor a small target should remain visible inside the frame.
                int shorterSide = Math.Min(bounds.Width, bounds.Height);
                int inset = Math.Min(stroke, Math.Max(1, shorterSide / 4));
                if (shorterSide > 2 * inset) item.Interior = Rectangle.Inflate(bounds, -inset, -inset);
            }
            return item;
        }

        private static WpfPoint Clamp(WpfPoint p, Size image)
        {
            return new WpfPoint(Math.Max(0, Math.Min(image.Width, p.X)), Math.Max(0, Math.Min(image.Height, p.Y)));
        }

        private static PointF Pixel(WpfPoint p)
        {
            return new PointF((float)p.X, (float)p.Y);
        }
    }
}
