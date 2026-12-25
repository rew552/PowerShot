using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PowerShot.Models;
using PowerShot.Utils;


namespace PowerShot.Controllers
{
    public class MainWindowController
    {
        private readonly Window _window;
        private readonly Bitmap _capturedBitmap;
        private readonly string _scriptDir;
        private readonly string _settingsPath;
        private readonly AppSettings _settings;
        private readonly SessionState _session;
        private readonly SavedImageSource _source;

        private string _rootBoundary;
        private string _currentDirectory;

        private CropController _cropController;
        internal AnnotationController Annotations { get; private set; }
        private OverlayController _overlayController;
        private FileNameComposer _fileNameComposer;
        private DispatcherTimer _previewRedrawTimer;

        // Window chrome
        private Grid _titleBarGrid;
        private Button _closeToolButton;
        private Button _settingsToolButton;

        // Preview surface
        private System.Windows.Controls.Image _previewImage;
        private bool _plainPreviewShown;

        // Explorer
        private ListView _explorerListView;
        private FileSystemWatcher _folderWatcher;
        private readonly DispatcherTimer _folderTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        private bool _restoringSelection;
        private Button _backButton;
        private TextBlock _pathDisplay;
        private Button _newFolderButton;
        private Button _deleteButton;
        private Border _newFolderPanel;
        private TextBox _newFolderNameTextBox;
        private Button _createFolderButton;
        private Button _cancelFolderButton;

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
            SessionState session, DateTime? capturedAt, Action<IDataObject> writeClipboard, SavedImageSource source)
        {
            _window = window;
            _capturedBitmap = capturedBitmap;
            _scriptDir = scriptDir;
            _settingsPath = Path.Combine(scriptDir, "settings.json");
            _source = source;
            // File edits have their own crop, overlay and naming state. Only the save options carry over.
            _settings = source == null ? settings :
                AppSettings.Default().WithSaveOptions(settings.SaveFolder, settings.JpegQuality);
            _session = source == null ? session : new SessionState
            {
                LastDirectory = Path.GetDirectoryName(source.FullPath),
                LastFormat = string.Equals(Path.GetExtension(source.FullPath), ".png", StringComparison.OrdinalIgnoreCase)
                    ? "png" : "jpg"
            };
            _writeClipboard = writeClipboard ?? (data => Clipboard.SetDataObject(data, true));
            Saved = false;

            string rootPath = SettingsManager.ResolveSaveFolder(scriptDir, settings.SaveFolder);
            _rootBoundary = NormalizePath(rootPath);
            _currentDirectory = ResolveInitialDirectory(rootPath);

            FindControls();
            if (_source != null) ShowFileEditMode();
            BindEvents();
            Initialize(capturedAt ?? DateTime.Now);
        }

        private string ResolveInitialDirectory(string rootPath)
        {
            if (!string.IsNullOrEmpty(_session.LastDirectory) && Directory.Exists(_session.LastDirectory))
            {
                string normLast = NormalizePath(_session.LastDirectory) + Path.DirectorySeparatorChar;
                string normRoot = _rootBoundary + Path.DirectorySeparatorChar;
                if (normLast.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase))
                    return _session.LastDirectory;
            }
            return rootPath;
        }

        private void FindControls()
        {
            _previewImage = (System.Windows.Controls.Image)_window.FindName("PreviewImage");
            _titleBarGrid = (Grid)_window.FindName("TitleBarGrid");
            _closeToolButton = (Button)_window.FindName("CloseToolButton");
            _settingsToolButton = (Button)_window.FindName("SettingsToolButton");

            _explorerListView = (ListView)_window.FindName("ExplorerListView");
            _backButton = (Button)_window.FindName("BackButton");
            _pathDisplay = (TextBlock)_window.FindName("PathDisplay");
            _newFolderButton = (Button)_window.FindName("NewFolderButton");
            _deleteButton = (Button)_window.FindName("DeleteButton");
            _newFolderPanel = (Border)_window.FindName("NewFolderPanel");
            _newFolderNameTextBox = (TextBox)_window.FindName("NewFolderNameTextBox");
            _createFolderButton = (Button)_window.FindName("CreateFolderButton");
            _cancelFolderButton = (Button)_window.FindName("CancelFolderButton");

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
            if (_settingsToolButton != null && _source == null)
                _settingsToolButton.Click += SettingsToolButton_Click;

            _backButton.Click += BackButton_Click;
            ((Button)_window.FindName("RefreshButton")).Click += (s, e) => ReloadDirectory();
            _folderTimer.Tick += (s, e) => RefreshExplorer();
            _window.Closed += (s, e) =>
            {
                StopWatchingDirectory();
                _copyFeedback.Stop();
            };
            _explorerListView.MouseDoubleClick += ExplorerListView_MouseDoubleClick;
            _explorerListView.KeyDown += ExplorerListView_KeyDown;
            _explorerListView.SelectionChanged += ExplorerListView_SelectionChanged;
            _explorerListView.PreviewMouseLeftButtonUp += ExplorerListView_PreviewMouseLeftButtonUp;
            // The watcher may replace the entire row while its menu is open.
            var fileNameMenu = (ContextMenu)_explorerListView.Resources["FileNameMenu"];
            ExplorerItem nameSource = null;
            fileNameMenu.Opened += (s, e) =>
            {
                var row = fileNameMenu.PlacementTarget as ListViewItem;
                nameSource = row == null ? null : row.Content as ExplorerItem;
                // Keep the original selection identity used for the recycle-bin check.
                if (nameSource != null && !row.IsSelected) nameSource.CaptureIdentity();
            };
            ((MenuItem)_window.FindName("ReuseFileNameMenuItem")).Click += (s, e) =>
            {
                if (nameSource != null && _explorerListView.Items.Cast<ExplorerItem>().Any(nameSource.CanReuseName))
                    _fileNameComposer.ApplyFromFileName(nameSource.Name, explicitRequest: true);
            };

            if (_newFolderButton != null) _newFolderButton.Click += NewFolderButton_Click;
            if (_createFolderButton != null) _createFolderButton.Click += CreateFolderButton_Click;
            if (_cancelFolderButton != null) _cancelFolderButton.Click += CancelFolderButton_Click;
            if (_newFolderNameTextBox != null) _newFolderNameTextBox.KeyDown += NewFolderNameTextBox_KeyDown;
            if (_deleteButton != null) _deleteButton.Click += DeleteButton_Click;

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

            _window.SizeChanged += (s, e) =>
            {
                GridView gv = _explorerListView.View as GridView;
                if (gv != null && gv.Columns.Count > 0)
                {
                    double available = _explorerListView.ActualWidth - gv.Columns[1].ActualWidth - 30; // 30 for scrollbar and margins
                    if (available > 0 && gv.Columns[0].ActualWidth > available)
                    {
                        gv.Columns[0].Width = available;
                    }
                }
            };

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
                () => { ClearCopyFeedback(); RedrawPreview(); });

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

            _fileNameComposer = new FileNameComposer(
                (TextBox)_window.FindName("PrefixTextBox"),
                (TextBox)_window.FindName("SequenceTextBox"),
                (ComboBox)_window.FindName("DigitsComboBox"),
                (ComboBox)_window.FindName("FormatComboBox"),
                (TextBlock)_window.FindName("FileNamePreview"),
                (TextBlock)_window.FindName("NameConflictMessage"),
                capturedAt, () => _currentDirectory);
            _fileNameComposer.Initialize(_session, _source == null ? null : _source.FullPath);

            if (_capturedBitmap != null) RedrawPreview();

            UpdatePathDisplay();
            WatchDirectory();
            RefreshExplorer();

            // Initial focus on prefix entry
            ((TextBox)_window.FindName("PrefixTextBox")).Focus();
        }

        // --- Navigation ---

        private void NavigateToDirectory(string path)
        {
            string normalizedTarget = NormalizePath(path) + Path.DirectorySeparatorChar;
            string normalizedRoot = _rootBoundary + Path.DirectorySeparatorChar;
            if (!normalizedTarget.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase)) return;
            if (!Directory.Exists(path)) return;
            SetCurrentDirectory(path);
        }

        private void SetCurrentDirectory(string path)
        {
            _currentDirectory = path;
            _session.LastDirectory = path;
            UpdatePathDisplay();
            WatchDirectory();
            RefreshExplorer();
            _fileNameComposer.RefreshIfAutomatic();
        }

        private void UpdatePathDisplay()
        {
            string rootName = Path.GetFileName(_rootBoundary);
            if (string.IsNullOrEmpty(rootName)) rootName = _rootBoundary + Path.DirectorySeparatorChar;
            string relative = NormalizePath(_currentDirectory).Substring(_rootBoundary.Length).TrimStart('\\', '/');
            _pathDisplay.Text = Path.Combine(rootName, relative);
            _pathDisplay.ToolTip = _currentDirectory;
            _backButton.IsEnabled = relative.Length > 0;
        }

        private void WatchDirectory()
        {
            StopWatchingDirectory();
            try
            {
                _folderWatcher = new FileSystemWatcher(_currentDirectory);
                _folderWatcher.Created += OnDirectoryChanged;
                _folderWatcher.Deleted += OnDirectoryChanged;
                _folderWatcher.Renamed += OnDirectoryChanged;
                _folderWatcher.Changed += OnDirectoryChanged;
                _folderWatcher.Error += OnDirectoryChanged;
                _folderWatcher.EnableRaisingEvents = true;
            }
            catch (Exception ex)
            {
                StopWatchingDirectory();
                Console.WriteLine("  [Warn] 一覧を自動更新できません: " + ex.Message);
            }
        }

        private void StopWatchingDirectory()
        {
            _folderTimer.Stop();
            var watcher = _folderWatcher;
            _folderWatcher = null;
            if (watcher != null) watcher.Dispose();
        }

        private void OnDirectoryChanged(object sender, EventArgs e)
        {
            _window.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (sender != _folderWatcher) return; // The window closed or moved to another folder.
                // An overflow loses events, but the watcher can still report later changes.
                var error = e as ErrorEventArgs;
                if (error != null && !(error.GetException() is InternalBufferOverflowException))
                    StopWatchingDirectory();
                _folderTimer.Stop();
                _folderTimer.Start();
            }));
        }

        // Only an explicit refresh may change the name the user is about to save.
        private void ReloadDirectory()
        {
            // A renamed folder keeps its original watcher even if the same path is recreated.
            WatchDirectory();
            if (RefreshExplorer()) _fileNameComposer.RefreshIfAutomatic();
        }

        private bool RefreshExplorer()
        {
            _folderTimer.Stop();
            var error = (TextBlock)_window.FindName("ExplorerError");
            var items = new List<ExplorerItem>();
            try
            {
                var dirInfo = new DirectoryInfo(_currentDirectory);

                items.AddRange(dirInfo.EnumerateDirectories()
                    .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(ExplorerItem.FromFileSystemInfo));

                items.AddRange(dirInfo.EnumerateFiles()
                    .OrderBy(f => f.Name)
                    .Select(ExplorerItem.FromFileSystemInfo));

                var selected = _explorerListView.SelectedItems.Cast<ExplorerItem>()
                    .ToDictionary(item => item.FullPath);
                _restoringSelection = true;
                try
                {
                    _explorerListView.ItemsSource = items;
                    foreach (var item in items)
                    {
                        ExplorerItem previous;
                        if (!selected.TryGetValue(item.FullPath, out previous)) continue;
                        item.CaptureIdentity();
                        if (item.Matches(previous)) _explorerListView.SelectedItems.Add(item);
                    }
                }
                finally { _restoringSelection = false; }
                error.Visibility = Visibility.Collapsed;

                // Auto-resize first column to content
                GridView gv = _explorerListView.View as GridView;
                if (gv != null && gv.Columns.Count > 0)
                {
                    gv.Columns[0].Width = 0;
                    gv.Columns[0].Width = double.NaN;
                    
                    // We dispatch the width check so it happens after layout has updated the ActualWidth
                    _explorerListView.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        double available = _explorerListView.ActualWidth - gv.Columns[1].ActualWidth - 30;
                        if (available > 0 && gv.Columns[0].ActualWidth > available)
                        {
                            gv.Columns[0].Width = available;
                        }
                    }), System.Windows.Threading.DispatcherPriority.Loaded);
                }
                return true;
            }
            catch (Exception ex)
            {
                if (ex is DirectoryNotFoundException) StopWatchingDirectory();
                _explorerListView.ItemsSource = null;
                error.Text = "一覧を読み込めません。\n保存先を確認して F5 で再試行してください。";
                error.ToolTip = ex.Message;
                error.Visibility = Visibility.Visible;
                return false;
            }
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            string parent = Path.GetDirectoryName(_currentDirectory);
            if (!string.IsNullOrEmpty(parent)) NavigateToDirectory(parent);
        }

        private void ExplorerListView_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            var dep = (DependencyObject)e.OriginalSource;
            while (dep != null && !(dep is ListViewItem))
                dep = VisualTreeHelper.GetParent(dep);

            ListViewItem lvi = dep as ListViewItem;
            if (lvi == null) return;

            ExplorerItem item = lvi.Content as ExplorerItem;
            if (item != null && !item.IsDirectory)
                _fileNameComposer.ApplyFromFileName(item.Name);
        }

        private void ExplorerListView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            var item = _explorerListView.SelectedItem as ExplorerItem;
            if (item == null) return;

            if (item.IsDirectory)
                NavigateToDirectory(item.FullPath);
            else
                PreviewLauncher.Show(_scriptDir, _window, item.FullPath);
        }

        private void ExplorerListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_restoringSelection)
                foreach (ExplorerItem added in e.AddedItems) added.CaptureIdentity();

            int count = _explorerListView.SelectedItems.Count;
            if (_deleteButton != null)
                _deleteButton.IsEnabled = count > 0 && !ContainsSource(_explorerListView.SelectedItems.Cast<ExplorerItem>());

            if (_restoringSelection || count != 1) return;
            var item = _explorerListView.SelectedItem as ExplorerItem;
            if (item == null || item.IsDirectory) return;

            _fileNameComposer.ApplyFromFileName(item.Name);
        }

        // --- Folder Management ---

        private void NewFolderButton_Click(object sender, RoutedEventArgs e)
        {
            if (_newFolderPanel == null) return;
            _newFolderPanel.Visibility = Visibility.Visible;
            _newFolderNameTextBox.Text = "新しいフォルダー";
            _newFolderNameTextBox.SelectAll();
            _newFolderNameTextBox.Focus();
        }

        private void CancelFolderButton_Click(object sender, RoutedEventArgs e)
        {
            if (_newFolderPanel != null) _newFolderPanel.Visibility = Visibility.Collapsed;
        }

        private void CreateFolderButton_Click(object sender, RoutedEventArgs e)
        {
            string folderName = _newFolderNameTextBox.Text.Trim();
            if (string.IsNullOrEmpty(folderName)) return;

            string error = FileManager.ValidateName(folderName);
            if (error != null)
            {
                MessageBox.Show(error, "PowerShot - 入力エラー", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                string newPath = Path.Combine(_currentDirectory, folderName);
                if (Directory.Exists(newPath))
                {
                    MessageBox.Show("同名のフォルダーが既に存在します。", "PowerShot", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    Directory.CreateDirectory(newPath);
                    RefreshExplorer();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("フォルダーの作成に失敗しました:\n" + ex.Message, "PowerShot", MessageBoxButton.OK, MessageBoxImage.Error);
            }

            _newFolderPanel.Visibility = Visibility.Collapsed;
        }

        private void NewFolderNameTextBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                CreateFolderButton_Click(null, null);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                CancelFolderButton_Click(null, null);
                e.Handled = true;
            }
        }

        private void ExplorerListView_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Delete || Keyboard.Modifiers != ModifierKeys.None ||
                !_explorerListView.IsKeyboardFocusWithin) return;

            e.Handled = true;
            if (!e.IsRepeat) DeleteButton_Click(sender, e);
        }

        private bool ContainsSource(IEnumerable<ExplorerItem> items)
        {
            return _source != null && items.Any(_source.Protects);
        }

        private void DeleteButton_Click(object sender, RoutedEventArgs e)
        {
            var selectedItems = _explorerListView.SelectedItems.Cast<ExplorerItem>().ToList();
            if (selectedItems.Count == 0 || ContainsSource(selectedItems)) return;

            const int displayLimit = 5;
            string msg = string.Format("選択した {0} 件をごみ箱に移動しますか？\n\n", selectedItems.Count) +
                string.Join("\n", selectedItems.Take(displayLimit).Select(item =>
                    (item.IsDirectory ? "[フォルダ] " : "") + item.Name));
            if (selectedItems.Count > displayLimit) msg += "\nほか " + (selectedItems.Count - displayLimit) + " 件";
            if (selectedItems.Any(item => item.IsDirectory)) msg += "\n\nフォルダ内の項目もすべて移動します。";

            var result = MessageBox.Show(_window, msg, "PowerShot - ごみ箱への移動",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (result != MessageBoxResult.Yes) return;

            try
            {
                if (selectedItems.Any(item => !item.IsCurrent()))
                    throw new IOException("選択時と同じ項目か確認できないため、移動を中止しました。一覧を確認してください。");

                RecycleBin.Move(selectedItems, new System.Windows.Interop.WindowInteropHelper(_window).Handle);
            }
            catch (Exception ex)
            {
                MessageBox.Show(_window, "ごみ箱への移動を完了できませんでした。\n" + ex.Message,
                    "PowerShot", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally { ReloadDirectory(); }
        }

        // --- Image output ---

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
                    data.SetImage(ConvertBitmapToImageSource(image));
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
                MessageBox.Show("保存する画像がありません。", "PowerShot",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string prefixError = FileManager.ValidateName(_fileNameComposer.GetPrefix());
            if (prefixError != null)
            {
                MessageBox.Show(prefixError, "PowerShot - 入力エラー",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string format = _fileNameComposer.GetFormat();
            string fileName = _fileNameComposer.GetFileName();

            if (_fileNameComposer.IsSourceName(fileName))
            {
                ShowNameConflict();
                return;
            }

            string error;
            bool nameConflict;
            try
            {
                using (Bitmap finalBmp = RenderEditedImage())
                {
                    error = FileManager.SaveImage(finalBmp, _currentDirectory, fileName, format,
                        _settings.JpegQuality, out nameConflict);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("保存用の画像を作成できませんでした。\n" + ex.Message,
                    "PowerShot - 保存エラー", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (nameConflict)
            {
                ShowNameConflict();
                return;
            }
            if (error != null)
            {
                MessageBox.Show(error, "PowerShot - 保存エラー", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            Saved = true;
            _fileNameComposer.WriteSessionState(_session);
            _session.LastDirectory = _currentDirectory;

            _window.Close();
        }

        private void ShowNameConflict()
        {
            ((TabControl)_window.FindName("EditorTabs")).SelectedIndex = 0;
            RefreshExplorer();
            _fileNameComposer.SuggestAfterConflict();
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

            var controller = new SettingsWindowController(settingsWindow, _settings, _settingsPath, _fileNameComposer.GetDigits());
            if (controller.ShowDialog()) ApplySavedSettings();
        }

        internal void ApplySavedSettings()
        {
            ShowSettingsWarning(null);
            string newRoot = SettingsManager.ResolveSaveFolder(_scriptDir, _settings.SaveFolder);
            string boundary = NormalizePath(newRoot);

            // A newly chosen parent folder is an explicit destination, too.
            if (!boundary.Equals(_rootBoundary, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(_currentDirectory))
            {
                _rootBoundary = boundary;
                SetCurrentDirectory(newRoot);
            }
        }

        // --- Crop / Overlay coordination ---

        private void OnCropEnabledToggled(bool enabled)
        {
            ClearCopyFeedback();
            if (enabled) Annotations.Deactivate();
            _settings.CropEnabled = enabled;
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
                if (!_plainPreviewShown) _previewImage.Source = ConvertBitmapToImageSource(_capturedBitmap);
                _plainPreviewShown = true;
                return;
            }

            using (Bitmap previewBmp = (Bitmap)_capturedBitmap.Clone())
            {
                ApplyEdits(previewBmp, true);
                _previewImage.Source = ConvertBitmapToImageSource(previewBmp);
                _plainPreviewShown = false;
            }
        }

        // Apply edits in memory immediately, but batch disk writes and bitmap rendering.
        private void SchedulePreview()
        {
            ClearCopyFeedback();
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

            OverlayRenderer.Apply(bmp, _settings, bounds);
            var origin = !isPreview && _settings.CropEnabled
                ? _cropController.Selection.Location : System.Drawing.Point.Empty;
            AnnotationRenderer.Apply(bmp, Annotations.Items, origin);
        }

        // --- Window-level events ---

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control &&
                !(e.OriginalSource is System.Windows.Controls.Primitives.TextBoxBase))
            {
                e.Handled = true;
                if (!e.IsRepeat) Annotations.Undo();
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
                ReloadDirectory();
                e.Handled = true;
            }
            else if ((e.Key == Key.S && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
                || (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None
                    && e.OriginalSource == _window.FindName("OverlayTextBox")))
            {
                SaveButton_Click(null, null);
                e.Handled = true;
            }
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (_previewRedrawTimer != null && _previewRedrawTimer.IsEnabled)
            {
                _previewRedrawTimer.Stop();
                SaveSettings();
            }
            _fileNameComposer.WriteSessionState(_session);
            _session.LastDirectory = _currentDirectory;
        }

        // --- Helpers ---

        private void SaveSettings()
        {
            if (_source == null) ShowSettingsWarning(SettingsManager.Save(_settingsPath, _settings));
        }

        private void ShowSettingsWarning(string error)
        {
            var warning = (TextBlock)_window.FindName("SettingsWarning");
            warning.ToolTip = error;
            warning.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
        }

        private static string NormalizePath(string path)
        {
            return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static BitmapSource ConvertBitmapToImageSource(Bitmap bitmap)
        {
            var bmpData = bitmap.LockBits(
                new Rectangle(0, 0, bitmap.Width, bitmap.Height),
                System.Drawing.Imaging.ImageLockMode.ReadOnly,
                System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                int stride = Math.Abs(bmpData.Stride);
                byte[] pixels = new byte[bitmap.Height * stride];
                Marshal.Copy(bmpData.Scan0, pixels, 0, pixels.Length);
                var source = BitmapSource.Create(
                    bitmap.Width, bitmap.Height,
                    96, 96,
                    PixelFormats.Bgra32,
                    null, pixels, stride);
                source.Freeze();
                return source;
            }
            finally
            {
                bitmap.UnlockBits(bmpData);
            }
        }
    }
}
