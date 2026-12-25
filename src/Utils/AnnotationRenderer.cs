using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using PowerShot.Models;

namespace PowerShot.Utils
{
    internal static class AnnotationRenderer
    {
        public static readonly Color Accent = Color.FromArgb(223, 36, 54);

        public static void Apply(Bitmap target, IReadOnlyList<Annotation> items, Point origin, Annotation moving = null)
        {
            if (items.Count == 0) return;
            using (Graphics g = Graphics.FromImage(target))
            using (var red = new SolidBrush(Accent))
            {
                g.TranslateTransform(-origin.X, -origin.Y);
                foreach (Annotation item in items)
                {
                    if (item == moving) continue;
                    switch (item.Tool)
                    {
                        case AnnotationTool.Frame:
                            g.SmoothingMode = SmoothingMode.None;
                            using (var frame = new GraphicsPath(FillMode.Alternate))
                            {
                                frame.AddRectangle(item.Bounds);
                                if (!item.Interior.IsEmpty) frame.AddRectangle(item.Interior);
                                g.FillPath(red, frame);
                            }
                            break;
                        case AnnotationTool.Arrow:
                            g.SmoothingMode = SmoothingMode.AntiAlias;
                            g.FillPolygon(red, item.Arrow);
                            break;
                        case AnnotationTool.Number:
                            g.SmoothingMode = SmoothingMode.AntiAlias;
                            DrawNumber(g, red, item);
                            break;
                    }
                }

                // Replace all selected pixels, including alpha, after text and every other mark.
                g.SmoothingMode = SmoothingMode.None;
                g.CompositingMode = CompositingMode.SourceCopy;
                foreach (Annotation item in items)
                    if (item != moving && item.Tool == AnnotationTool.Redact) g.FillRectangle(Brushes.Black, item.Bounds);
            }
        }

        private static void DrawNumber(Graphics g, Brush red, Annotation item)
        {
            Rectangle r = item.Bounds;
            float diameter = r.Width;
            float rim = diameter / 22;
            g.FillEllipse(Brushes.White, r);
            g.FillEllipse(red, r.X + rim, r.Y + rim, diameter - 2 * rim, diameter - 2 * rim);

            // Centre the visible glyphs and fit multi-digit labels inside the same badge.
            using (var family = new FontFamily("Segoe UI"))
            using (var glyphs = new GraphicsPath())
            using (var format = StringFormat.GenericTypographic)
            {
                glyphs.AddString(item.Number.ToString(), family, (int)FontStyle.Bold, 32, PointF.Empty, format);
                RectangleF bounds = glyphs.GetBounds();
                float scale = Math.Min(diameter * 0.68f / bounds.Width, diameter * 0.53f / bounds.Height);
                float x = r.X + diameter / 2 - scale * (bounds.X + bounds.Width / 2);
                float y = r.Y + diameter / 2 - scale * (bounds.Y + bounds.Height / 2);
                using (var transform = new Matrix(scale, 0, 0, scale, x, y))
                    glyphs.Transform(transform);
                g.FillPath(Brushes.White, glyphs);
            }
        }
    }
}
