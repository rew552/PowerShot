using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using PowerShot.Models;
using PowerShot.Utils;
using ImageSize = System.Drawing.Size;

namespace PowerShot.Controllers
{
    internal sealed class AnnotationController
    {
        private readonly Canvas _canvas;
        private readonly Button _undo;
        private readonly TextBlock _nextLabel;
        private readonly ImageSize _image;
        private readonly Action _redraw;
        private readonly List<Annotation> _items = new List<Annotation>();
        private ToggleButton _selected;
        private AnnotationTool _tool;
        private int _nextNumber = 1;
        private Point _start;
        private Path _draft;
        private Annotation _pending;

        public IReadOnlyList<Annotation> Items { get { return _items; } }

        public AnnotationController(Window window, ImageSize image, Action redraw)
        {
            _image = image;
            _redraw = redraw;
            _canvas = (Canvas)window.FindName("AnnotationCanvas");
            _undo = (Button)window.FindName("UndoAnnotationButton");
            _nextLabel = (TextBlock)window.FindName("NextAnnotationNumber");
            if (image.IsEmpty)
            {
                ((DockPanel)window.FindName("AnnotationToolbar")).IsEnabled = false;
                return;
            }

            _canvas.Width = image.Width;
            _canvas.Height = image.Height;
            BindTool(window, "RedactTool", AnnotationTool.Redact);
            BindTool(window, "FrameTool", AnnotationTool.Frame);
            BindTool(window, "ArrowTool", AnnotationTool.Arrow);
            BindTool(window, "NumberTool", AnnotationTool.Number);
            _undo.Click += (s, e) => Undo();
            _canvas.MouseLeftButtonDown += (s, e) =>
            {
                _canvas.Focus();
                if (_tool != AnnotationTool.Number && !_canvas.CaptureMouse()) return;
                BeginDrag(e.GetPosition(_canvas));
                e.Handled = true;
            };
            _canvas.MouseMove += (s, e) =>
            {
                if (_draft != null) DragTo(e.GetPosition(_canvas));
            };
            _canvas.MouseLeftButtonUp += (s, e) =>
            {
                if (_draft == null) return;
                DragTo(e.GetPosition(_canvas));
                Commit();
                e.Handled = true;
            };
            _canvas.LostMouseCapture += (s, e) => CancelDrag();
        }

        private void BindTool(Window window, string name, AnnotationTool tool)
        {
            var button = (ToggleButton)window.FindName(name);
            button.Checked += (s, e) =>
            {
                Deactivate();
                _selected = button;
                _tool = tool;
                _canvas.Visibility = Visibility.Visible;
                _canvas.Focus();
            };
            button.Unchecked += (s, e) =>
            {
                CancelDrag();
                _selected = null;
                _canvas.Visibility = Visibility.Collapsed;
            };
        }

        public bool Deactivate()
        {
            if (_selected == null) return false;
            _selected.IsChecked = false;
            return true;
        }

        internal void BeginDrag(Point start)
        {
            if (_selected == null) return;
            if (_tool == AnnotationTool.Number)
            {
                Add(Annotation.Create(_tool, start, start, _image, _nextNumber));
                return;
            }
            _start = start;
            var red = AnnotationRenderer.Accent;
            _draft = new Path
            {
                Fill = _tool == AnnotationTool.Redact ? Brushes.Black : new SolidColorBrush(Color.FromRgb(red.R, red.G, red.B)),
                IsHitTestVisible = false
            };
            _canvas.Children.Add(_draft);
        }

        internal void DragTo(Point end)
        {
            if (_draft == null) return;
            _pending = Annotation.Create(_tool, _start, end, _image, 0);
            _draft.Data = _pending == null ? null : DraftGeometry(_pending);
        }

        // While dragging, update just one vector shape instead of cloning the image per mouse move.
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

        public bool CancelDrag()
        {
            if (_draft == null) return false;
            _canvas.Children.Remove(_draft);
            _draft = null;
            _pending = null;
            if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();
            return true;
        }

        public void Commit()
        {
            var item = _pending;
            CancelDrag();
            if (item != null) Add(item);
        }

        private void Add(Annotation item)
        {
            _items.Add(item);
            if (item.Tool == AnnotationTool.Number) _nextNumber++;
            UpdatePreview();
        }

        public void Undo()
        {
            if (CancelDrag() || _items.Count == 0) return;
            int last = _items.Count - 1;
            if (_items[last].Tool == AnnotationTool.Number) _nextNumber--;
            _items.RemoveAt(last);
            UpdatePreview();
        }

        private void UpdatePreview()
        {
            _nextLabel.Text = _nextNumber.ToString();
            _undo.IsEnabled = _items.Count > 0;
            _redraw();
        }
    }
}
