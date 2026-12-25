using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using PowerShot.Utils;
using Wpf = System.Windows;

namespace PowerShot.App
{
    internal sealed class TrayIcon : IDisposable
    {
        private const string ViewerLabel = "ビューアを開く(&V)";
        private readonly ClipboardWatcher _watcher;
        private readonly Func<string> _buildPage;
        private readonly Action<string> _openPage;
        private readonly Icon _active = CreateIcon(false);
        private readonly Icon _paused = CreateIcon(true);
        private readonly ContextMenuStrip _menu = new ContextMenuStrip { ShowImageMargin = false };
        private readonly ToolStripMenuItem _viewer = new ToolStripMenuItem(ViewerLabel) { Name = "OpenViewer" };
        private readonly ToolStripMenuItem _monitor = new ToolStripMenuItem { Name = "ToggleMonitoring" };
        private bool _disposed;

        internal NotifyIcon Notification { get; private set; }

        public TrayIcon(ClipboardWatcher watcher, Func<string> buildPage, Action<string> openPage, Action exit,
            Func<string, string> chooseImage = null)
        {
            _watcher = watcher;
            _buildPage = buildPage;
            _openPage = openPage;

            var edit = new ToolStripMenuItem("画像を開いて編集(&O)") { Name = "OpenImage" };
            _menu.Opening += (s, e) => edit.Enabled = !_watcher.IsEditing;
            edit.Click += (s, e) =>
            {
                try { _watcher.OpenSavedImage(chooseImage ?? ChooseImage); }
                catch (Exception ex) { ShowError("画像を開けませんでした。", ex); }
            };
            _viewer.Click += (s, e) => OpenViewer();
            _monitor.Click += (s, e) => ToggleMonitoring();
            var quit = new ToolStripMenuItem("PowerShot を終了(&X)") { Name = "Exit" };
            quit.Click += (s, e) => exit();
            _menu.Items.AddRange(new ToolStripItem[] { edit, _viewer, _monitor, new ToolStripSeparator(), quit });

            Notification = new NotifyIcon { ContextMenuStrip = _menu };
            Notification.MouseDoubleClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) OpenViewer();
            };
            UpdateStatus();
        }

        private static string ChooseImage(string folder)
        {
            using (var dialog = new OpenFileDialog
            {
                Title = "画像を開いて編集",
                InitialDirectory = folder,
                Filter = "PNG・JPEG 画像 (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg",
                CheckFileExists = true,
                Multiselect = false,
                RestoreDirectory = true
            })
            {
                return dialog.ShowDialog() == DialogResult.OK ? dialog.FileName : null;
            }
        }

        private void ToggleMonitoring()
        {
            try
            {
                _watcher.SetPaused(!_watcher.IsPaused);
                UpdateStatus();
            }
            catch (Exception ex)
            {
                ShowError("監視状態を変更できませんでした。", ex);
            }
        }

        private void UpdateStatus()
        {
            bool paused = _watcher.IsPaused;
            Notification.Icon = paused ? _paused : _active;
            Notification.Text = (paused ? "PowerShot（監視を一時停止中）" : "PowerShot（監視中）")
                + "\nダブルクリックでビューアを開く";
            _monitor.Text = paused ? "監視を再開(&P)" : "監視を一時停止(&P)";
        }

        private async void OpenViewer()
        {
            if (_disposed || !_viewer.Enabled) return;
            _viewer.Enabled = false;
            _viewer.Text = "ビューアを準備中…";
            try
            {
                string path = await Task.Run(_buildPage);
                if (!_disposed) _openPage(path);
            }
            catch (Exception ex)
            {
                if (!_disposed) ShowError("ビューアを開けませんでした。", ex);
            }
            finally
            {
                if (!_disposed)
                {
                    _viewer.Text = ViewerLabel;
                    _viewer.Enabled = true;
                }
            }
        }

        internal static Wpf.MessageBoxResult ShowMessage(string text, Wpf.MessageBoxButton buttons,
            Wpf.MessageBoxImage image, Wpf.MessageBoxResult defaultResult)
        {
            // The focused tray window is invisible. Keep prompts above the editor or its settings dialog.
            var owner = Wpf.Application.Current.Windows.OfType<Wpf.Window>().LastOrDefault(window =>
                window.IsVisible && window.Topmost && window.WindowState != Wpf.WindowState.Minimized);
            return owner == null
                ? Wpf.MessageBox.Show(text, "PowerShot", buttons, image, defaultResult)
                : Wpf.MessageBox.Show(owner, text, "PowerShot", buttons, image, defaultResult);
        }

        private static void ShowError(string message, Exception ex)
        {
            ShowMessage(message + "\n" + ex.Message, Wpf.MessageBoxButton.OK, Wpf.MessageBoxImage.Error,
                Wpf.MessageBoxResult.OK);
        }

        private static Icon CreateIcon(bool paused)
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            using (var tile = new GraphicsPath())
            using (var background = new SolidBrush(paused ? Color.FromArgb(255, 188, 64) : Color.FromArgb(0, 116, 205)))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                tile.AddArc(0, 0, 12, 12, 180, 90);
                tile.AddArc(20, 0, 12, 12, 270, 90);
                tile.AddArc(20, 20, 12, 12, 0, 90);
                tile.AddArc(0, 20, 12, 12, 90, 90);
                tile.CloseFigure();
                g.FillPath(background, tile);
                if (paused)
                {
                    g.FillRectangle(Brushes.Black, 8, 7, 6, 18);
                    g.FillRectangle(Brushes.Black, 18, 7, 6, 18);
                }
                else
                {
                    using (var pen = new Pen(Color.White, 3))
                    {
                        g.TranslateTransform(16, 16);
                        for (int i = 0; i < 4; i++)
                        {
                            g.DrawLines(pen, new[] { new Point(-3, -10), new Point(-10, -10), new Point(-10, -3) });
                            g.RotateTransform(90);
                        }
                        g.FillEllipse(Brushes.White, -5, -5, 10, 10);
                    }
                }

                IntPtr handle = bmp.GetHicon();
                try
                {
                    using (var icon = Icon.FromHandle(handle)) return (Icon)icon.Clone();
                }
                finally { NativeMethods.DestroyIcon(handle); }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Notification.Visible = false;
            Notification.Dispose();
            _menu.Dispose();
            _active.Dispose();
            _paused.Dispose();
        }
    }
}
