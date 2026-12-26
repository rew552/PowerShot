using System;
using Bitmap = System.Drawing.Bitmap;
using Rectangle = System.Drawing.Rectangle;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WpfShapeRect = System.Windows.Shapes.Rectangle;
using WpfPoint = System.Windows.Point;
using PowerShot.Models;


namespace PowerShot.Controllers
{
    internal class CropController
    {
        private const int MinSize = 10;
        private const double GrabMargin = 12; // WPF device-independent pixels

        [Flags]
        internal enum DragMode
        {
            None = 0, DrawNew = 1, Move = 2,
            ResizeLeft = 4, ResizeRight = 8, ResizeTop = 16, ResizeBottom = 32,
            ResizeTopLeft = ResizeTop | ResizeLeft, ResizeTopRight = ResizeTop | ResizeRight,
            ResizeBottomLeft = ResizeBottom | ResizeLeft, ResizeBottomRight = ResizeBottom | ResizeRight
        }

        private readonly Canvas _canvas;
        private readonly WpfShapeRect _selectionRect;
        private readonly TextBox _xBox, _yBox, _wBox, _hBox;
        private Rectangle _image;
        private readonly RectangleGeometry _imageBounds = new RectangleGeometry();
        private AppSettings _settings;
        private readonly Action _onChanged;
        private readonly RectangleGeometry _cutout = new RectangleGeometry();
        private readonly WpfShapeRect[] _handles = new WpfShapeRect[8];

        private DragMode _dragMode;
        private WpfPoint _dragStart;
        private Rectangle _dragStartRect;
        private double _pixelsPerDip = 1;
        private bool _suppressTextChange;

        private bool CanResizeWidth { get { return _image.Width > MinSize; } }
        private bool CanResizeHeight { get { return _image.Height > MinSize; } }

        // Only an explicit edit changes the preference used for future captures.
        public Rectangle Selection { get; private set; }
        public bool IsDragging { get { return _dragMode != DragMode.None; } }

        public CropController(Canvas canvas, WpfShapeRect selectionRect,
            TextBox xBox, TextBox yBox, TextBox wBox, TextBox hBox,
            Bitmap bitmap, AppSettings settings, Action onChanged)
        {
            _canvas = canvas;
            _selectionRect = selectionRect;
            _xBox = xBox; _yBox = yBox; _wBox = wBox; _hBox = hBox;
            if (bitmap != null) _image = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
            _settings = settings;
            _onChanged = onChanged;
        }

        public void Initialize()
        {
            _canvas.MouseLeftButtonDown += OnMouseDown;
            _canvas.MouseMove += OnMouseMove;
            _canvas.MouseLeftButtonUp += OnMouseUp;
            _canvas.LostMouseCapture += (s, e) => CancelDrag();
            _canvas.MouseLeave += (s, e) => { if (!IsDragging) _canvas.Cursor = Cursors.Arrow; };

            foreach (TextBox box in new[] { _xBox, _yBox, _wBox, _hBox })
            {
                box.TextChanged += OnTextChanged;
                box.LostKeyboardFocus += (s, e) => SyncFields(null);
            }

            CreateGuides();
            LoadBounds();
        }

        internal void ResetImage(Bitmap bitmap, AppSettings settings)
        {
            CancelDrag();
            _image = bitmap == null ? Rectangle.Empty : new Rectangle(0, 0, bitmap.Width, bitmap.Height);
            _settings = settings;
            LoadBounds();
        }

        private void LoadBounds()
        {
            _canvas.Width = _image.Width;
            _canvas.Height = _image.Height;
            _imageBounds.Rect = new Rect(0, 0, _image.Width, _image.Height);
            int x = _settings.CropX, y = _settings.CropY;
            int w = _settings.CropWidth, h = _settings.CropHeight;
            bool overlaps = w > 0 && h > 0 && x < _image.Width && y < _image.Height
                && (long)x + w > 0 && (long)y + h > 0;
            Display(overlaps ? ClampRect(x, y, w, h, _image.Width, _image.Height) : _image, null);
        }

        public void SetActive(bool active)
        {
            if (!active) CancelDrag();
            _canvas.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        }

        public void Reset()
        {
            if (_image.IsEmpty) return;
            CancelDrag();
            Display(_image, null);
            RememberSelection();
        }

        private void RememberSelection()
        {
            // Zero dimensions mean the entire image, including after a size change.
            _settings.CropX = Selection.X;
            _settings.CropY = Selection.Y;
            _settings.CropWidth = Selection == _image ? 0 : Selection.Width;
            _settings.CropHeight = Selection == _image ? 0 : Selection.Height;
            _onChanged();
        }

        private void Display(Rectangle bounds, TextBox editing)
        {
            Selection = bounds;
            Canvas.SetLeft(_selectionRect, bounds.X);
            Canvas.SetTop(_selectionRect, bounds.Y);
            _selectionRect.Width = bounds.Width;
            _selectionRect.Height = bounds.Height;
            _selectionRect.Visibility = Visibility.Visible;
            _cutout.Rect = new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
            PositionHandles();
            SyncFields(editing);
        }

        private void SyncFields(TextBox editing)
        {
            _suppressTextChange = true;
            try
            {
                if (editing != _xBox) _xBox.Text = Selection.X.ToString();
                if (editing != _yBox) _yBox.Text = Selection.Y.ToString();
                if (editing != _wBox) _wBox.Text = Selection.Width.ToString();
                if (editing != _hBox) _hBox.Text = Selection.Height.ToString();
            }
            finally { _suppressTextChange = false; }
        }

        private void OnTextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressTextChange || _image.IsEmpty) return;

            int x, y, w, h;
            if (!int.TryParse(_xBox.Text, out x) || !int.TryParse(_yBox.Text, out y) ||
                !int.TryParse(_wBox.Text, out w) || !int.TryParse(_hBox.Text, out h)) return;

            // Leave the caret and partial input alone until focus moves or the user saves.
            TextBox box = (TextBox)sender;
            Rectangle bounds = ClampRect(x, y, w, h, _image.Width, _image.Height);
            bool changed = bounds != Selection;
            Display(bounds, box.IsKeyboardFocused ? box : null);
            if (changed) RememberSelection();
        }

        private void CreateGuides()
        {
            // Darken only the discarded pixels. All guides live on the preview canvas.
            var shade = new GeometryGroup { FillRule = FillRule.EvenOdd };
            shade.Children.Add(_imageBounds);
            shade.Children.Add(_cutout);
            _canvas.Children.Insert(0, new System.Windows.Shapes.Path
            {
                Data = shade, Fill = Brushes.Black, Opacity = 0.48, IsHitTestVisible = false
            });
            for (int i = 0; i < _handles.Length; i++)
            {
                _handles[i] = new WpfShapeRect
                {
                    Fill = Brushes.White, Stroke = Brushes.MidnightBlue,
                    IsHitTestVisible = false
                };
                _canvas.Children.Add(_handles[i]);
            }

            // The canvas retains its original pixel dimensions inside the Viewbox.
            DependencyObject parent = VisualTreeHelper.GetParent(_canvas);
            while (parent != null && !(parent is Viewbox))
                parent = VisualTreeHelper.GetParent(parent);
            var view = parent as Viewbox;
            if (view != null)
            {
                view.SizeChanged += (s, e) => UpdateScale(view);
                _canvas.Loaded += (s, e) => UpdateScale(view);
                _canvas.SizeChanged += (s, e) => UpdateScale(view);
                UpdateScale(view);
            }
        }

        private void UpdateScale(Viewbox view)
        {
            double scale = _canvas.TransformToAncestor(view).TransformBounds(new Rect(0, 0, 1, 1)).Width;
            if (scale <= 0 || view.ActualWidth == 0) return;
            _pixelsPerDip = 1 / scale;
            PositionHandles();
        }

        private void PositionHandles()
        {
            double unit = _pixelsPerDip;
            double side = 8 * unit;
            _selectionRect.StrokeThickness = Math.Min(1.5 * unit, Math.Min(Selection.Width, Selection.Height) / 2.0);
            int i = 0;
            for (int row = 0; row <= 2; row++)
            for (int col = 0; col <= 2; col++)
            {
                if (row == 1 && col == 1) continue;
                WpfShapeRect handle = _handles[i++];
                bool fits = HandleFits(col, CanResizeWidth, Selection.Width / side)
                    && HandleFits(row, CanResizeHeight, Selection.Height / side);
                handle.Visibility = fits ? Visibility.Visible : Visibility.Collapsed;
                if (!fits) continue;
                handle.Width = handle.Height = side;
                handle.StrokeThickness = unit;
                Canvas.SetLeft(handle, Selection.X + (col * Selection.Width - side) / 2);
                Canvas.SetTop(handle, Selection.Y + (row * Selection.Height - side) / 2);
            }
        }

        private static bool HandleFits(int index, bool canResize, double space)
        {
            if (!canResize) return index == 1 && space >= 1;
            return space >= (index == 1 ? 3 : 1.5);
        }

        internal DragMode HitTest(WpfPoint p)
        {
            Rectangle r = Selection;
            double margin = GrabMargin * _pixelsPerDip;
            // Keep a move target at the centre, even on a tiny selection.
            double insideX = Math.Min(margin, r.Width / 4.0);
            double insideY = Math.Min(margin, r.Height / 4.0);
            if (p.X < r.Left - margin || p.X > r.Right + margin ||
                p.Y < r.Top - margin || p.Y > r.Bottom + margin) return DragMode.DrawNew;

            DragMode edges = DragMode.None;
            if (CanResizeWidth)
            {
                if (p.X <= r.Left + insideX) edges |= DragMode.ResizeLeft;
                if (p.X >= r.Right - insideX) edges |= DragMode.ResizeRight;
            }
            if (CanResizeHeight)
            {
                if (p.Y <= r.Top + insideY) edges |= DragMode.ResizeTop;
                if (p.Y >= r.Bottom - insideY) edges |= DragMode.ResizeBottom;
            }
            if (edges != DragMode.None) return edges;
            return r == _image ? DragMode.DrawNew : DragMode.Move;
        }

        private void SetCursor(DragMode mode)
        {
            switch (mode)
            {
                case DragMode.ResizeTopLeft:
                case DragMode.ResizeBottomRight:
                    _canvas.Cursor = Cursors.SizeNWSE; break;
                case DragMode.ResizeTopRight:
                case DragMode.ResizeBottomLeft:
                    _canvas.Cursor = Cursors.SizeNESW; break;
                case DragMode.ResizeTop:
                case DragMode.ResizeBottom:
                    _canvas.Cursor = Cursors.SizeNS; break;
                case DragMode.ResizeLeft:
                case DragMode.ResizeRight:
                    _canvas.Cursor = Cursors.SizeWE; break;
                case DragMode.Move:
                    _canvas.Cursor = Cursors.SizeAll; break;
                default:
                    _canvas.Cursor = Cursors.Cross; break;
            }
        }

        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (!_settings.CropEnabled || !_canvas.CaptureMouse()) return;
            _canvas.Focus();
            BeginDrag(e.GetPosition(_canvas));
            e.Handled = true;
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (!_settings.CropEnabled) return;
            WpfPoint p = e.GetPosition(_canvas);
            if (!IsDragging) SetCursor(HitTest(p));
            else DragTo(p);
        }

        private void OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!IsDragging) return;
            WpfPoint p = e.GetPosition(_canvas);
            DragTo(p);
            Commit();
            SetCursor(HitTest(p));
            e.Handled = true;
        }

        internal void BeginDrag(WpfPoint p)
        {
            _dragStart = p;
            _dragStartRect = Selection;
            _dragMode = HitTest(p);
            SetCursor(_dragMode);
        }

        internal void DragTo(WpfPoint p)
        {
            if (!IsDragging) return;
            Rectangle next = ComputeDragRect(p);
            if (next != Selection) Display(next, null);
        }

        public void Commit()
        {
            bool changed = IsDragging && Selection != _dragStartRect;
            _dragMode = DragMode.None;
            if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();
            SyncFields(null);
            if (changed) RememberSelection();
        }

        public bool CancelDrag()
        {
            if (!IsDragging) return false;
            _dragMode = DragMode.None;
            if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();
            Display(_dragStartRect, null);
            return true;
        }

        private Rectangle ComputeDragRect(WpfPoint p)
        {
            Rectangle r = _dragStartRect;
            int width = _image.Width, height = _image.Height;
            int dx = (int)Math.Round(p.X - _dragStart.X);
            int dy = (int)Math.Round(p.Y - _dragStart.Y);

            if (_dragMode == DragMode.DrawNew)
            {
                if (dx == 0 && dy == 0) return r;
                int x = Clamp((int)Math.Round(_dragStart.X), 0, width);
                int y = Clamp((int)Math.Round(_dragStart.Y), 0, height);
                int endX = Clamp((int)Math.Round(p.X), 0, width);
                int endY = Clamp((int)Math.Round(p.Y), 0, height);
                int w = Math.Max(Math.Abs(endX - x), Math.Min(MinSize, width));
                int h = Math.Max(Math.Abs(endY - y), Math.Min(MinSize, height));
                return new Rectangle(Clamp(endX < x ? x - w : x, 0, width - w),
                    Clamp(endY < y ? y - h : y, 0, height - h), w, h);
            }
            if (_dragMode == DragMode.Move)
            {
                r.X = Clamp(r.X + dx, 0, width - r.Width);
                r.Y = Clamp(r.Y + dy, 0, height - r.Height);
                return r;
            }

            // Clamp the moving edge before constructing the rectangle. The opposite edge stays fixed.
            int left = r.Left, top = r.Top, right = r.Right, bottom = r.Bottom;
            if ((_dragMode & DragMode.ResizeLeft) != 0)
                left = Clamp(left + dx, 0, right - Math.Min(MinSize, width));
            if ((_dragMode & DragMode.ResizeRight) != 0)
                right = Clamp(right + dx, left + Math.Min(MinSize, width), width);
            if ((_dragMode & DragMode.ResizeTop) != 0)
                top = Clamp(top + dy, 0, bottom - Math.Min(MinSize, height));
            if ((_dragMode & DragMode.ResizeBottom) != 0)
                bottom = Clamp(bottom + dy, top + Math.Min(MinSize, height), height);
            return Rectangle.FromLTRB(left, top, right, bottom);
        }

        private static int Clamp(int value, int min, int max)
        {
            return Math.Max(min, Math.Min(value, max));
        }

        public static Rectangle ClampRect(int x, int y, int w, int h, int srcW, int srcH)
        {
            if (srcW <= 0 || srcH <= 0) return Rectangle.Empty;
            int minWidth = Math.Min(MinSize, srcW);
            int minHeight = Math.Min(MinSize, srcH);
            x = Clamp(x, 0, srcW - minWidth);
            y = Clamp(y, 0, srcH - minHeight);
            return new Rectangle(x, y, Clamp(w, minWidth, srcW - x), Clamp(h, minHeight, srcH - y));
        }
    }
}
