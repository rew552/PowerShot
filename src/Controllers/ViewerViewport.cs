using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PowerShot.Controllers
{
    // Scale the whole Viewbox, so the image, crop handles and annotation hit testing stay aligned.
    internal sealed class ViewerViewport
    {
        private readonly Canvas _host;
        private readonly Viewbox _view;
        private readonly Image _image;
        private readonly Canvas _crop, _ink;
        private readonly FrameworkElement _controls;
        private readonly TextBlock _level;
        private readonly Button _in, _out, _fit;
        private Point _offset, _start;
        private MouseButton? _drag;
        private double _zoom = 1;

        internal ViewerViewport(Window window)
        {
            _host = (Canvas)window.FindName("PreviewHost");
            _view = (Viewbox)window.FindName("PreviewViewbox");
            _image = (Image)window.FindName("PreviewImage");
            _crop = (Canvas)window.FindName("CropCanvas");
            _ink = (Canvas)window.FindName("AnnotationCanvas");
            _controls = (FrameworkElement)window.FindName("ViewerZoom");
            _level = (TextBlock)window.FindName("ZoomLevel");
            _in = (Button)window.FindName("ZoomIn");
            _out = (Button)window.FindName("ZoomOut");
            _fit = (Button)window.FindName("FitImage");
            _controls.Visibility = Visibility.Visible;
            _in.Click += (s, e) => ZoomAt(Center, 1.25);
            _out.Click += (s, e) => ZoomAt(Center, 0.8);
            _fit.Click += (s, e) => Reset();
            _host.ClipToBounds = true;
            _host.Background = Brushes.Transparent;
            _host.SizeChanged += (s, e) => Reset();
            _host.PreviewMouseWheel += (s, e) =>
            {
                if (_image.Source == null || Mouse.Captured != null) return;
                ZoomAt(e.GetPosition(_host), e.Delta > 0 ? 1.25 : 0.8);
                e.Handled = true;
            };
            _host.PreviewMouseDown += BeginPan;
            _host.MouseMove += (s, e) =>
            {
                if (!_drag.HasValue) return;
                Point current = e.GetPosition(_host);
                PanBy(current - _start);
                _start = current;
                e.Handled = true;
            };
            _host.MouseUp += (s, e) =>
            {
                if (_drag != e.ChangedButton) return;
                _host.ReleaseMouseCapture();
                e.Handled = true;
            };
            _host.LostMouseCapture += (s, e) => _drag = null;
            Reset();
        }

        private Point Center { get { return new Point(_host.ActualWidth / 2, _host.ActualHeight / 2); } }

        internal void Reset()
        {
            if (_host.IsMouseCaptured) _host.ReleaseMouseCapture();
            _zoom = 1;
            _offset = new Point();
            Apply();
        }

        internal void ZoomAt(Point anchor, double factor)
        {
            if (_image.Source == null) return;
            double next = Math.Max(1, Math.Min(16, _zoom * factor));
            _offset = anchor - (anchor - _offset) * (next / _zoom);
            _zoom = next;
            Apply();
        }

        private void BeginPan(object sender, MouseButtonEventArgs e)
        {
            if (_zoom <= 1 || Mouse.Captured != null) return;
            // Leave the primary button to the active drawing tool.
            if (e.ChangedButton != MouseButton.Middle &&
                (e.ChangedButton != MouseButton.Left || _crop.IsVisible || _ink.IsVisible)) return;
            _start = e.GetPosition(_host);
            if (_host.CaptureMouse()) _drag = e.ChangedButton;
            e.Handled = true;
        }

        internal void PanBy(Vector delta)
        {
            _offset += delta;
            Apply();
        }

        private void Apply()
        {
            double width = _host.ActualWidth, height = _host.ActualHeight;
            var source = _image.Source;
            if (source != null)
            {
                double scale = Math.Min(width / source.Width, height / source.Height) * _zoom;
                _offset.X = Clamp(_offset.X, width, source.Width * scale);
                _offset.Y = Clamp(_offset.Y, height, source.Height * scale);
            }
            _view.Width = width * _zoom;
            _view.Height = height * _zoom;
            Canvas.SetLeft(_view, _offset.X);
            Canvas.SetTop(_view, _offset.Y);
            _controls.IsEnabled = source != null;
            _out.IsEnabled = _fit.IsEnabled = _zoom > 1;
            _in.IsEnabled = _zoom < 16;
            _level.Text = _zoom.ToString("0.##") + "×";
            _host.Cursor = _zoom > 1 ? Cursors.Hand : Cursors.Arrow;
        }

        // Keep the scaled image centred on any axis where it still fits.
        private double Clamp(double value, double viewport, double image)
        {
            double center = viewport * (1 - _zoom) / 2;
            double travel = Math.Max(0, image - viewport) / 2;
            return Math.Min(center + travel, Math.Max(center - travel, value));
        }
    }
}
