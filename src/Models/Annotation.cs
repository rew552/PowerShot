using System;
using System.Drawing;
using WpfPoint = System.Windows.Point;

namespace PowerShot.Models
{
    internal enum AnnotationTool { Redact, Frame, Arrow, Number, Select }
    internal enum AnnotationPart { None, Move, Interior, TopLeft, TopRight, BottomLeft, BottomRight, Start, End }

    // Each edit creates new geometry in source pixels, independent of zoom and crop.
    internal sealed class Annotation
    {
        public AnnotationTool Tool { get; private set; }
        public Rectangle Bounds { get; private set; }
        public Rectangle Interior { get; private set; }
        public PointF[] Arrow { get; private set; }
        public WpfPoint Start { get; private set; }
        public WpfPoint End { get; private set; }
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
                    Start = start, End = end,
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

        public AnnotationPart HitTest(WpfPoint p, double margin)
        {
            if (Tool == AnnotationTool.Arrow)
            {
                var axis = End - Start;
                double length = axis.Length;
                double handle = Math.Min(margin, length / 3);
                if ((p - Start).Length <= handle) return AnnotationPart.Start;
                if ((p - End).Length <= handle) return AnnotationPart.End;
                axis.Normalize();
                var offset = p - Start;
                double along = System.Windows.Vector.Multiply(axis, offset);
                double across = Math.Abs(System.Windows.Vector.CrossProduct(axis, offset));
                // The head is wider than the shaft. Include the visible wings in the move target.
                double shaft = (new WpfPoint(Arrow[0].X, Arrow[0].Y) - Start).Length;
                double head = (new WpfPoint(Arrow[1].X, Arrow[1].Y) - Start) * axis;
                double width = along >= head ? (length - along) * 0.6 : shaft;
                return along >= -margin && along <= length + margin && across <= Math.Max(0, width) + margin
                    ? AnnotationPart.Move : AnnotationPart.None;
            }

            var r = Bounds;
            if (Tool == AnnotationTool.Number)
            {
                double radius = r.Width / 2.0;
                var center = new WpfPoint(r.X + radius, r.Y + radius);
                return (p - center).Length <= radius + margin ? AnnotationPart.Move : AnnotationPart.None;
            }
            if (p.X < r.Left - margin || p.X > r.Right + margin ||
                p.Y < r.Top - margin || p.Y > r.Bottom + margin) return AnnotationPart.None;

            // Leave a move target at the centre even for very small rectangles.
            double dx = Math.Min(margin, r.Width / 4.0);
            double dy = Math.Min(margin, r.Height / 4.0);
            if (p.Y <= r.Top + dy)
            {
                if (p.X <= r.Left + dx) return AnnotationPart.TopLeft;
                if (p.X >= r.Right - dx) return AnnotationPart.TopRight;
            }
            if (p.Y >= r.Bottom - dy)
            {
                if (p.X <= r.Left + dx) return AnnotationPart.BottomLeft;
                if (p.X >= r.Right - dx) return AnnotationPart.BottomRight;
            }
            if (!Interior.IsEmpty && p.X > Interior.Left + margin && p.X < Interior.Right - margin &&
                p.Y > Interior.Top + margin && p.Y < Interior.Bottom - margin) return AnnotationPart.Interior;
            return AnnotationPart.Move;
        }

        // Use the original geometry and the entire drag delta so the pointer never snaps to an edge.
        public Annotation Adjust(AnnotationPart part, System.Windows.Vector delta, Size image)
        {
            if (Tool == AnnotationTool.Arrow)
            {
                if (part == AnnotationPart.Move)
                {
                    delta.X = Math.Max(-Math.Min(Start.X, End.X), Math.Min(image.Width - Math.Max(Start.X, End.X), delta.X));
                    delta.Y = Math.Max(-Math.Min(Start.Y, End.Y), Math.Min(image.Height - Math.Max(Start.Y, End.Y), delta.Y));
                }
                var start = part == AnnotationPart.End ? Start : Clamp(Start + delta, image);
                var end = part == AnnotationPart.Start ? End : Clamp(End + delta, image);
                if (start == Start && end == End) return this;
                return Create(Tool, start, end, image, 0) ?? this;
            }

            var r = Bounds;
            if (part == AnnotationPart.Move || part == AnnotationPart.Interior)
            {
                int dx = Math.Max(-r.Left, Math.Min(image.Width - r.Right, (int)Math.Round(delta.X)));
                int dy = Math.Max(-r.Top, Math.Min(image.Height - r.Bottom, (int)Math.Round(delta.Y)));
                if (dx == 0 && dy == 0) return this;
                r.Offset(dx, dy);
                if (Tool == AnnotationTool.Number) return new Annotation(Tool) { Bounds = r, Number = Number };
            }
            else
            {
                bool left = part == AnnotationPart.TopLeft || part == AnnotationPart.BottomLeft;
                bool top = part == AnnotationPart.TopLeft || part == AnnotationPart.TopRight;
                // Keep the opposite corner fixed. Round outwards, as when drawing a new redaction.
                r = Rectangle.FromLTRB(
                    left ? Math.Max(0, Math.Min(r.Right - 1, r.Left + (int)Math.Floor(delta.X))) : r.Left,
                    top ? Math.Max(0, Math.Min(r.Bottom - 1, r.Top + (int)Math.Floor(delta.Y))) : r.Top,
                    left ? r.Right : Math.Min(image.Width, Math.Max(r.Left + 1, r.Right + (int)Math.Ceiling(delta.X))),
                    top ? r.Bottom : Math.Min(image.Height, Math.Max(r.Top + 1, r.Bottom + (int)Math.Ceiling(delta.Y))));
                if (r == Bounds) return this;
            }
            return Create(Tool, new WpfPoint(r.Left, r.Top), new WpfPoint(r.Right, r.Bottom), image, 0);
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
