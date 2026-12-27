using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using PowerShot.Models;
using PowerShot.Utils;

namespace PowerShot.Controllers
{
    public class MainWindowController
    {
        private readonly Window _window;
        private Bitmap _capturedBitmap;
        private readonly ViewerController _viewer;
        private readonly string _scriptDir;
        private readonly string _settingsPath;
        private AppSettings _settings;
        private readonly SessionState _session;
        private readonly SavedImageSource _source;

        internal SaveDestinationController Destination { get; private set; }

        private CropController _cropController;
        internal AnnotationController Annotations { get; private set; }
        private OverlayController _overlayController;
        private OverlayRenderer _overlayRenderer = new OverlayRenderer();
        private DispatcherTimer _previewRedrawTimer;

        // Window chrome
        private Grid _titleBarGrid;
        private Button _closeToolButton;
        private Button _settingsToolButton;

        // Preview surface
        private System.Windows.Controls.Image _previewImage;
        private bool _plainPreviewShown;

        // Output
        private Button _saveButton;
        private Button _copyButton;
        private object _copyLabel;
        private readonly Action<IDataObject> _writeClipboard;
        private readonly DispatcherTimer _copyFeedback = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };

        public bool Saved { get; private set; }

        public MainWindowController(Window window, Bitmap capturedBitmap, string scriptDir, AppSettings settings,
            SessionState session, DateTime? capturedAt = null, Action<IDataObject> writeClipboard = null)
            : this(window, capturedBitmap, scriptDir, settings, session, capturedAt, writeClipboard, null)
        {
        }

        internal MainWindowController(Window window, Bitmap capturedBitmap, string scriptDir, AppSettings settings,
            SessionState session, DateTime? capturedAt, Action<IDataObject> writeClipboard, SavedImageSource source,
            ViewerController viewer = null)
        {
            _viewer = viewer;
            _window = window;
            _capturedBitmap = capturedBitmap;
            _scriptDir = scriptDir;
            _settingsPath = Path.Combine(scriptDir, "settings.json");
            _source = source;
            // File edits have their own crop, overlay and naming state. Only the save options carry over.
            _settings = source == null && viewer == null ? settings :
                AppSettings.Default().WithSaveOptions(settings.SaveFolder, settings.JpegQuality);
            _session = source == null ? session : new SessionState
            {
                LastDirectory = Path.GetDirectoryName(source.FullPath),
                LastFormat = string.Equals(Path.GetExtension(source.FullPath), ".png", StringComparison.OrdinalIgnoreCase)
                    ? "png" : "jpg"
            };
            _writeClipboard = writeClipboard ?? (data => Clipboard.SetDataObject(data, true));
            Saved = false;

            FindControls();
            if (_source != null) ShowFileEditMode();
            BindEvents();
            Initialize(capturedAt ?? DateTime.Now);
        }

        private void FindControls()
        {
            _previewImage = (System.Windows.Controls.Image)_window.FindName("PreviewImage");
            _titleBarGrid = (Grid)_window.FindName("TitleBarGrid");
            _closeToolButton = (Button)_window.FindName("CloseToolButton");
            _settingsToolButton = (Button)_window.FindName("SettingsToolButton");

            _saveButton = (Button)_window.FindName("SaveButton");
            _copyButton = (Button)_window.FindName("CopyButton");
        }

        private void ShowFileEditMode()
        {
            string name = Path.GetFileName(_source.FullPath);
            _window.Title = "PowerShot - " + name;
            var source = (TextBlock)_window.FindName("EditSource");
            source.Text = "再編集　" + name;
            source.ToolTip = _source.FullPath;
            source.Visibility = Visibility.Visible;
            _saveButton.Content = "別名で保存 (Enter)";
            _saveButton.ToolTip = "元画像を残して、表示中の名前で保存します";
            _settingsToolButton.Visibility = Visibility.Collapsed;
        }

        private void BindEvents()
        {
            if (_titleBarGrid != null)
                _titleBarGrid.MouseDown += (s, e) => { if (e.ChangedButton == MouseButton.Left) _window.DragMove(); };
            if (_closeToolButton != null)
                _closeToolButton.Click += (s, e) => _window.Close();
            if (_settingsToolButton != null && _source == null && _viewer == null)
                _settingsToolButton.Click += SettingsToolButton_Click;

            _window.Closed += (s, e) =>
            {
                _copyFeedback.Stop();
                if (_previewRedrawTimer != null) _previewRedrawTimer.Stop();
            };

            _saveButton.Click += SaveButton_Click;
            _copyButton.IsEnabled = _capturedBitmap != null;
            _copyButton.Click += (s, e) => CopyEditedImage();
            _copyLabel = _copyButton.Content;
            _copyFeedback.Tick += (s, e) => ClearCopyFeedback();

            _window.PreviewKeyDown += Window_PreviewKeyDown;
            _window.KeyDown += Window_KeyDown;
            _window.Closing += Window_Closing;
        }

        private void Initialize(DateTime capturedAt)
        {
            double maxWidth = SystemParameters.WorkArea.Width * 0.9;
            double maxHeight = SystemParameters.WorkArea.Height * 0.9;
            _window.Width = Math.Min(1100.0, maxWidth);
            _window.Height = Math.Min(650.0, maxHeight);

            _cropController = new CropController(
                (Canvas)_window.FindName("CropCanvas"),
                (System.Windows.Shapes.Rectangle)_window.FindName("CropSelectionRect"),
                (TextBox)_window.FindName("CropXTextBox"),
                (TextBox)_window.FindName("CropYTextBox"),
                (TextBox)_window.FindName("CropWidthTextBox"),
                (TextBox)_window.FindName("CropHeightTextBox"),
                _capturedBitmap, _settings, SchedulePreview);
            _cropController.Initialize();
            Annotations = new AnnotationController(_window,
                _capturedBitmap == null ? System.Drawing.Size.Empty : _capturedBitmap.Size,
                changed => { if (changed) EditChanged(); RedrawPreview(); });

            CheckBox cropEnableBox = (CheckBox)_window.FindName("CropEnableCheckBox");
            Button resetCropButton = (Button)_window.FindName("ResetCropButton");
            if (cropEnableBox != null)
            {
                cropEnableBox.IsChecked = _settings.CropEnabled;
                cropEnableBox.Checked += (s, e) => OnCropEnabledToggled(true);
                cropEnableBox.Unchecked += (s, e) => OnCropEnabledToggled(false);
            }
            _cropController.SetActive(_settings.CropEnabled);
            if (resetCropButton != null) resetCropButton.Click += (s, e) =>
            {
                Annotations.Deactivate();
                _cropController.Reset();
            };

            _overlayController = new OverlayController(
                (CheckBox)_window.FindName("OverlayEnableCheckBox"),
                (CheckBox)_window.FindName("EmbedSysInfoCheckBox"),
                (ComboBox)_window.FindName("SysInfoPositionComboBox"),
                (TextBox)_window.FindName("OverlayTextBox"),
                (ComboBox)_window.FindName("OverlayTextPositionComboBox"),
                (Button)_window.FindName("UpdatePreviewButton"),
                _settings,
                SchedulePreview,
                SaveSettingsAndRedraw);
            _overlayController.Initialize();

            Destination = new SaveDestinationController(_window, _scriptDir, _settings.SaveFolder,
                _session, _source, capturedAt, _viewer);
            if (_viewer != null) return;
            if (_capturedBitmap != null) RedrawPreview();

            // Initial focus on prefix entry
            ((TextBox)_window.FindName("PrefixTextBox")).Focus();
        }

        // Viewer images have their own settings and history. Keep the window, directory and
        // event subscriptions alive across selections; only the image data changes.
        private Annotation[] _savedAnnotations;
        private Rectangle _savedCrop;
        private AppSettings _savedOverlay;

        internal void SetViewerImage(Bitmap bitmap, SavedImageSource source)
        {
            if (_previewRedrawTimer != null) _previewRedrawTimer.Stop();
            ClearCopyFeedback();
            Annotations.ResetImage(bitmap == null ? System.Drawing.Size.Empty : bitmap.Size);
            _settings = AppSettings.Default().WithSaveOptions(_settings.SaveFolder, _settings.JpegQuality);
            _cropController.ResetImage(bitmap, _settings);
            _cropController.SetActive(false);
            ((CheckBox)_window.FindName("CropEnableCheckBox")).IsChecked = false;
            _overlayController.ResetImage(_settings);
            _overlayRenderer = new OverlayRenderer();

            _capturedBitmap = bitmap;
            _plainPreviewShown = false;
            _previewImage.Source = null;
            bool editable = bitmap != null;
            _copyButton.IsEnabled = _saveButton.IsEnabled = editable;
            ((FrameworkElement)_window.FindName("SaveFields")).IsEnabled = editable;
            var tabs = (TabControl)_window.FindName("EditorTabs");
            tabs.SelectedIndex = 0;
            for (int i = 1; i < tabs.Items.Count; i++) ((TabItem)tabs.Items[i]).IsEnabled = editable;
            Destination.SetViewerSource(source);
            MarkSaved();
            if (editable) RedrawPreview();
        }

        private Rectangle CurrentCrop { get { return _settings.CropEnabled ? _cropController.Selection : Rectangle.Empty; } }

        private void MarkSaved()
        {
            _savedAnnotations = Annotations.Items.ToArray();
            _savedCrop = CurrentCrop;
            _savedOverlay = _settings.WithSaveOptions(_settings.SaveFolder, _settings.JpegQuality);
        }

        internal bool HasUnsavedEdits
        {
            get
            {
                if (_viewer == null || _capturedBitmap == null) return false;
                _overlayController.SyncSettings();
                return !_savedAnnotations.SequenceEqual(Annotations.Items) || CurrentCrop != _savedCrop ||
                    _settings.OverlayEnabled != _savedOverlay.OverlayEnabled || (_settings.OverlayEnabled &&
                    (_settings.OverlayText != _savedOverlay.OverlayText ||
                     _settings.OverlayTextPosition != _savedOverlay.OverlayTextPosition ||
                     _settings.EmbedSysInfo != _savedOverlay.EmbedSysInfo ||
                     _settings.SysInfoPosition != _savedOverlay.SysInfoPosition));
            }
        }

        // --- Image output ---

        private void EditChanged()
        {
            ClearCopyFeedback();
            if (_viewer != null) _viewer.EditsChanged();
        }

        // A successful copy describes the old pixels once the user edits the image again.
        private void ClearCopyFeedback()
        {
            if (!_copyFeedback.IsEnabled) return;
            _copyFeedback.Stop();
            _copyButton.Content = _copyLabel;
        }

        private void CopyEditedImage()
        {
            if (_capturedBitmap == null) return;

            _copyFeedback.Stop();
            try
            {
                using (Bitmap image = RenderEditedImage())
                using (var png = new MemoryStream())
                {
                    // Offer lossless PNG (including alpha) and a standard bitmap for older paste targets.
                    image.Save(png, System.Drawing.Imaging.ImageFormat.Png);
                    png.Position = 0;
                    var data = new DataObject();
                    data.SetData("PNG", png, false);
                    data.SetImage(BitmapInterop.ToSource(image));
                    if (_viewer != null) data.SetData(ViewerController.ClipboardFormat, "1");
                    _writeClipboard(data);
                }
                _copyButton.Content = "コピーしました";
            }
            catch (Exception ex)
            {
                _copyButton.Content = "コピー失敗・再試行";
                Console.WriteLine("  [Warn] 編集結果をコピーできませんでした: " + ex.Message);
            }
            _copyFeedback.Start();
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (_capturedBitmap == null)
            {
                if (_viewer != null) return;
                MessageBox.Show("保存する画像がありません。", "PowerShot",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string prefixError = FileManager.ValidateName(Destination.Names.GetPrefix());
            if (prefixError != null)
            {
                MessageBox.Show(prefixError, "PowerShot - 入力エラー",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string fileName = Destination.Names.GetFileName();
            if (!TrySaveImage(fileName)) return;

            if (_viewer != null)
            {
                MarkSaved();
                _viewer.ImageSaved(fileName);
                return;
            }
            Saved = true;
            _window.Close();
        }

        private bool TrySaveImage(string fileName)
        {
            if (Destination.Names.IsSourceName(fileName))
            {
                ShowNameConflict();
                return false;
            }

            string error;
            bool nameConflict;
            try
            {
                var folder = Destination.OutputFolder;
                using (var handle = folder.OpenForSave())
                {
                    if (handle == null)
                    {
                        ((TabControl)_window.FindName("EditorTabs")).SelectedIndex = 0;
                        Destination.Names.ShowWarning(_viewer == null
                            ? "保存先を確認できません。フォルダを確認して F5 で更新してください。"
                            : "保存先を確認できません。元のフォルダを元の場所に戻すか、編集結果をコピーしてください。");
                        return false;
                    }
                    using (Bitmap finalBmp = RenderEditedImage())
                        error = FileManager.SaveImage(finalBmp, folder.FullPath, fileName, Destination.Names.GetFormat(),
                            _settings.JpegQuality, out nameConflict, createDirectory: false);
                }
            }
            catch (Exception ex)
            {
                error = "保存用の画像を作成できませんでした。\n" + ex.Message;
                nameConflict = false;
            }

            if (nameConflict)
            {
                ShowNameConflict();
                return false;
            }
            if (error == null) return true;
            MessageBox.Show(error, "PowerShot - 保存エラー", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        private void ShowNameConflict()
        {
            ((TabControl)_window.FindName("EditorTabs")).SelectedIndex = 0;
            Destination.RefreshExplorer();
            Destination.Names.SuggestAfterConflict();
            if (_previewRedrawTimer != null && _previewRedrawTimer.IsEnabled)
                SaveSettingsAndRedraw();
            _saveButton.Focus();
        }

        private Bitmap RenderEditedImage()
        {
            // Use the latest edit even when the delayed preview has not been drawn yet.
            if (_settings.CropEnabled) _cropController.Commit();
            Annotations.Commit();
            _overlayController.SyncSettings();
            Bitmap image = _settings.CropEnabled
                ? _capturedBitmap.Clone(_cropController.Selection, _capturedBitmap.PixelFormat)
                : (Bitmap)_capturedBitmap.Clone();
            try
            {
                ApplyEdits(image, false);
                return image;
            }
            catch
            {
                image.Dispose();
                throw;
            }
        }

        // --- Settings dialog ---

        private void SettingsToolButton_Click(object sender, RoutedEventArgs e)
        {
            Window settingsWindow = XamlLoader.LoadWindow(_scriptDir, "SettingsWindow");
            if (settingsWindow == null)
            {
                MessageBox.Show("SettingsWindow.xaml が見つかりません。", "PowerShot", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            settingsWindow.Owner = _window;

            var controller = new SettingsWindowController(settingsWindow, _settings, _settingsPath);
            if (controller.ShowDialog()) ApplySavedSettings();
        }

        internal void ApplySavedSettings()
        {
            ShowSettingsWarning(null);
            Destination.ApplySaveFolder(_settings.SaveFolder);
        }

        // --- Crop / Overlay coordination ---

        private void OnCropEnabledToggled(bool enabled)
        {
            if (enabled) Annotations.Deactivate();
            _settings.CropEnabled = enabled;
            EditChanged();
            _cropController.SetActive(enabled);
            SaveSettingsAndRedraw();
        }

        private void SaveSettingsAndRedraw()
        {
            if (_previewRedrawTimer != null) _previewRedrawTimer.Stop();
            SaveSettings();
            RedrawPreview();
        }

        // --- Preview rendering ---

        private void RedrawPreview()
        {
            if (_capturedBitmap == null) return;

            // Crop guides and the current drag are separate WPF elements.
            if (!_settings.OverlayEnabled && Annotations.Items.Count == 0)
            {
                if (!_plainPreviewShown) _previewImage.Source = BitmapInterop.ToSource(_capturedBitmap);
                _plainPreviewShown = true;
                return;
            }

            using (Bitmap previewBmp = (Bitmap)_capturedBitmap.Clone())
            {
                ApplyEdits(previewBmp, true);
                _previewImage.Source = BitmapInterop.ToSource(previewBmp);
                _plainPreviewShown = false;
            }
        }

        // Apply edits in memory immediately, but batch disk writes and bitmap rendering.
        private void SchedulePreview()
        {
            EditChanged();
            if (_previewRedrawTimer == null)
            {
                _previewRedrawTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
                _previewRedrawTimer.Tick += (s, e) =>
                {
                    // A previous edit may still be pending when a cancellable drag starts.
                    if (!_cropController.IsDragging) SaveSettingsAndRedraw();
                };
            }
            _previewRedrawTimer.Stop();
            _previewRedrawTimer.Start();
        }

        private void ApplyEdits(Bitmap bmp, bool isPreview)
        {
            Rectangle bounds = (isPreview && _settings.CropEnabled)
                ? _cropController.Selection
                : new Rectangle(0, 0, bmp.Width, bmp.Height);

            _overlayRenderer.Apply(bmp, _settings, bounds);
            var origin = !isPreview && _settings.CropEnabled
                ? _cropController.Selection.Location : System.Drawing.Point.Empty;
            AnnotationRenderer.Apply(bmp, Annotations.Items, origin, isPreview ? Annotations.MovingItem : null);
        }

        // --- Window-level events ---

        private static bool IsSaveShortcut(Key key)
        {
            return key == Key.S && (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Accepting a suggested name or closing after cancelling a drag needs a new key press.
            if ((e.IsRepeat && (e.Key == Key.Escape || e.Key == Key.Enter || IsSaveShortcut(e.Key))) ||
                (_viewer != null && _viewer.HandleKey(e)) ||
                Annotations.TryHistoryShortcut(e.Key, Keyboard.Modifiers, e.OriginalSource, e.IsRepeat))
            {
                e.Handled = true;
                return;
            }
            if (e.Key != Key.C || Keyboard.Modifiers != (ModifierKeys.Control | ModifierKeys.Shift)) return;
            e.Handled = true;
            if (!e.IsRepeat) CopyEditedImage();
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                if (!Annotations.CancelDrag() && !Annotations.Deactivate() && !_cropController.CancelDrag())
                    _window.Close();
                e.Handled = true;
            }
            else if (e.Key == Key.F5 && Keyboard.Modifiers == ModifierKeys.None)
            {
                Destination.ReloadDirectory();
                e.Handled = true;
            }
            else if (IsSaveShortcut(e.Key)
                || (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None
                    && e.OriginalSource == _window.FindName("OverlayTextBox")))
            {
                SaveButton_Click(null, null);
                e.Handled = true;
            }
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (_viewer != null) return; // The viewer can still cancel the close; keep pending edits live.
            if (_previewRedrawTimer != null && _previewRedrawTimer.IsEnabled)
            {
                _previewRedrawTimer.Stop();
                SaveSettings();
            }
            if (Destination != null)
            {
                Destination.Names.WriteSessionState(_session);
                _session.LastDirectory = Destination.CurrentDirectory;
            }
        }

        // --- Helpers ---

        private void SaveSettings()
        {
            if (_source == null && _viewer == null) ShowSettingsWarning(SettingsManager.Save(_settingsPath, _settings));
        }

        private void ShowSettingsWarning(string error)
        {
            var warning = (TextBlock)_window.FindName("SettingsWarning");
            warning.ToolTip = error;
            warning.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
