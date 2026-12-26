using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using PowerShot.Models;
using PowerShot.Utils;

namespace PowerShot.Controllers
{
    // Temporary WPF visuals only. The saved and copied images are drawn by AnnotationRenderer.
    internal sealed class AnnotationPreview
    {
        private readonly Canvas _canvas;
        private readonly Path _outline = new Path
        {
            Stroke = Brushes.DeepSkyBlue, StrokeDashArray = new DoubleCollection { 4, 2 }, IsHitTestVisible = false
        };
        private readonly Path _handles = new Path
        {
            Fill = Brushes.White, Stroke = Brushes.MidnightBlue, IsHitTestVisible = false
        };
        private double _handleExtent;
        private FrameworkElement _draft;
        private Annotation _selection;
        private double _unit = 1;
        public double HitMargin { get { return 6 * _unit; } }

        public AnnotationPreview(Canvas canvas, Viewbox view)
        {
            _canvas = canvas;
            view.SizeChanged += (s, e) => UpdateScale(view);
            canvas.Loaded += (s, e) => UpdateScale(view);
            canvas.SizeChanged += (s, e) => UpdateScale(view);
        }

        private void UpdateScale(Viewbox view)
        {
            if (view.ActualWidth <= 0) return;
            double scale = _canvas.TransformToAncestor(view).TransformBounds(new Rect(0, 0, 1, 1)).Width;
            if (scale <= 0) return;
            _unit = 1 / scale;
            Select(_selection);
        }

        // Only the painted handle (including its rim) takes precedence over other ink.
        // The larger grab margin must not steal direct hits on a nearby redaction.
        public AnnotationPart HitHandle(Point point)
        {
            if (_selection == null || _selection.Tool == AnnotationTool.Number) return AnnotationPart.None;
            if (_selection.Tool == AnnotationTool.Arrow)
            {
                if ((point - _selection.Start).Length <= _handleExtent) return AnnotationPart.Start;
                if ((point - _selection.End).Length <= _handleExtent) return AnnotationPart.End;
                return AnnotationPart.None;
            }

            var r = _selection.Bounds;
            bool left = Math.Abs(point.X - r.Left) <= _handleExtent;
            if (!left && Math.Abs(point.X - r.Right) > _handleExtent) return AnnotationPart.None;
            if (Math.Abs(point.Y - r.Top) <= _handleExtent)
                return left ? AnnotationPart.TopLeft : AnnotationPart.TopRight;
            if (Math.Abs(point.Y - r.Bottom) <= _handleExtent)
                return left ? AnnotationPart.BottomLeft : AnnotationPart.BottomRight;
            return AnnotationPart.None;
        }

        public void Select(Annotation item)
        {
            _selection = item;
            if (item == null)
            {
                _canvas.Children.Remove(_outline);
                _canvas.Children.Remove(_handles);
                return;
            }
            if (_outline.Parent == null)
            {
                _canvas.Children.Add(_outline);
                _canvas.Children.Add(_handles);
            }
            _outline.StrokeThickness = 1.5 * _unit;
            var handles = new GeometryGroup { FillRule = FillRule.Nonzero };
            var r = item.Bounds;
            var rect = new Rect(r.X, r.Y, r.Width, r.Height);
            // Keep the middle of a short arrow or tiny box available for moving.
            double span = item.Tool == AnnotationTool.Arrow
                ? (item.End - item.Start).Length : Math.Min(rect.Width, rect.Height);
            double half = Math.Min(4 * _unit, span / 3);
            _handles.StrokeThickness = Math.Min(_unit, half / 2);
            _handleExtent = half + _handles.StrokeThickness / 2;
            if (item.Tool == AnnotationTool.Arrow)
            {
                _outline.Data = new LineGeometry(item.Start, item.End);
                handles.Children.Add(new EllipseGeometry(item.Start, half, half));
                handles.Children.Add(new EllipseGeometry(item.End, half, half));
            }
            else if (item.Tool == AnnotationTool.Number)
            {
                rect.Inflate(2 * _unit, 2 * _unit);
                _outline.Data = new EllipseGeometry(rect);
            }
            else
            {
                _outline.Data = new RectangleGeometry(rect);
                foreach (var corner in new[] { rect.TopLeft, rect.TopRight, rect.BottomLeft, rect.BottomRight })
                    handles.Children.Add(new RectangleGeometry(new Rect(corner.X - half, corner.Y - half, 2 * half, 2 * half)));
            }
            _handles.Data = handles;
        }

        public void Clear()
        {
            _canvas.Children.Clear();
            _draft = null;
            _selection = null;
        }

        public void Draw(Annotation item, IReadOnlyList<Annotation> items)
        {
            if (item == null)
            {
                Clear();
                return;
            }
            if (_draft == null)
            {
                var red = AnnotationRenderer.Accent;
                var brush = new SolidColorBrush(Color.FromRgb(red.R, red.G, red.B));
                _draft = item.Tool == AnnotationTool.Number ? Badge(item, brush) :
                    new Path { Fill = item.Tool == AnnotationTool.Redact ? Brushes.Black : brush };
                _draft.IsHitTestVisible = false;
                _canvas.Children.Insert(0, _draft);

                // A moving arrow, frame or badge must stay behind existing black rectangles.
                if (item.Tool != AnnotationTool.Redact)
                {
                    var mask = new GeometryGroup { FillRule = FillRule.Nonzero };
                    foreach (var other in items)
                        if (other.Tool == AnnotationTool.Redact) mask.Children.Add(DraftGeometry(other));
                    if (mask.Children.Count != 0)
                        _canvas.Children.Insert(1, new Path { Data = mask, Fill = Brushes.Black, IsHitTestVisible = false });
                }
            }
            if (item.Tool == AnnotationTool.Number)
            {
                Canvas.SetLeft(_draft, item.Bounds.X);
                Canvas.SetTop(_draft, item.Bounds.Y);
            }
            else ((Path)_draft).Data = DraftGeometry(item);
        }

        private static FrameworkElement Badge(Annotation item, Brush brush)
        {
            double size = item.Bounds.Width;
            return new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(size / 2),
                Background = brush, BorderBrush = Brushes.White, BorderThickness = new Thickness(size / 22),
                Padding = new Thickness(size * 0.1),
                Child = new Viewbox { Child = new TextBlock
                {
                    Text = item.Number.ToString(), FontFamily = new FontFamily("Segoe UI"),
                    FontWeight = FontWeights.Bold, Foreground = Brushes.White
                } }
            };
        }

        private static Geometry DraftGeometry(Annotation item)
        {
            if (item.Tool == AnnotationTool.Arrow)
            {
                var arrow = new StreamGeometry();
                using (var context = arrow.Open())
                {
                    context.BeginFigure(new Point(item.Arrow[0].X, item.Arrow[0].Y), true, true);
                    for (int i = 1; i < item.Arrow.Length; i++)
                        context.LineTo(new Point(item.Arrow[i].X, item.Arrow[i].Y), true, false);
                }
                return arrow;
            }
            var r = item.Bounds;
            var shape = new GeometryGroup { FillRule = FillRule.EvenOdd };
            shape.Children.Add(new RectangleGeometry(new Rect(r.X, r.Y, r.Width, r.Height)));
            var inner = item.Interior;
            if (!inner.IsEmpty)
                shape.Children.Add(new RectangleGeometry(new Rect(inner.X, inner.Y, inner.Width, inner.Height)));
            return shape;
        }
    }
}
