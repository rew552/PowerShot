using System;
using System.Collections.Generic;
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
    // Own the current directory and the list that supplies names to the save form.
    internal sealed class SaveDestinationController
    {
        private readonly Window _window;
        private readonly string _scriptDir;
        private SavedImageSource _source;
        private SaveFolder _folder;
        private readonly ViewerController _viewer;
        private string _rootBoundary;
        private readonly ListView _explorerListView;
        private readonly DispatcherTimer _folderTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        private bool _restoringSelection;
        private readonly Button _backButton;
        private readonly TextBlock _pathDisplay;
        private readonly Button _newFolderButton;
        private readonly Button _deleteButton;
        private readonly Border _newFolderPanel;
        private readonly TextBox _newFolderNameTextBox;
        private readonly Button _createFolderButton;
        private readonly Button _cancelFolderButton;

        internal FileNameComposer Names { get; private set; }
        internal string CurrentDirectory { get { return _folder.FullPath; } }
        internal SaveFolder OutputFolder
        {
            get { return _viewer != null && _source != null ? _source.Folder : _folder; }
        }
        internal FileSystemWatcher Watcher { get; private set; }

        internal SaveDestinationController(Window window, string scriptDir, string saveFolder,
            SessionState session, SavedImageSource source, DateTime capturedAt, ViewerController viewer = null)
        {
            _viewer = viewer;
            _window = window;
            _scriptDir = scriptDir;
            _source = source;
            string root = SettingsManager.ResolveSaveFolder(scriptDir, saveFolder);
            _rootBoundary = NormalizePath(root);
            string directory = CanNavigateTo(session.LastDirectory) ? session.LastDirectory : root;
            _folder = source != null && source.Folder.FullPath == directory ? source.Folder : new SaveFolder(directory);

            _explorerListView = (ListView)_window.FindName("ExplorerListView");
            _backButton = (Button)_window.FindName("BackButton");
            _pathDisplay = (TextBlock)_window.FindName("PathDisplay");
            _newFolderButton = (Button)_window.FindName("NewFolderButton");
            _deleteButton = (Button)_window.FindName("DeleteButton");
            _newFolderPanel = (Border)_window.FindName("NewFolderPanel");
            _newFolderNameTextBox = (TextBox)_window.FindName("NewFolderNameTextBox");
            _createFolderButton = (Button)_window.FindName("CreateFolderButton");
            _cancelFolderButton = (Button)_window.FindName("CancelFolderButton");
            Names = new FileNameComposer(window, capturedAt, () => OutputFolder.FullPath);
            BindEvents();
            UpdatePathDisplay();
            WatchDirectory();
            if (_viewer == null) RefreshExplorer();
            Names.Initialize(session, source == null ? null : source.FullPath);
        }

        internal void SetViewerSource(SavedImageSource source)
        {
            _source = source;
            Names.Sequences = source == null ? null : _viewer.Files.SequencesFor(source.Folder.FullPath);
            var file = source == null ? null : source.FullPath;
            Names.Initialize(new SessionState
            {
                LastFormat = file == null || Path.GetExtension(file).Equals(".png", StringComparison.OrdinalIgnoreCase)
                    ? "png" : "jpg"
            }, file, DateTime.Now);
            UpdateDeleteButton();
        }

        private void BindEvents()
        {
            _backButton.Click += BackButton_Click;
            ((Button)_window.FindName("RefreshButton")).Click += (s, e) => ReloadDirectory();
            _folderTimer.Tick += (s, e) => RefreshExplorer();
            _window.Closed += (s, e) => StopWatchingDirectory();
            _explorerListView.SizeChanged += (s, e) => FitNameColumn();
            _explorerListView.MouseDoubleClick += ExplorerListView_MouseDoubleClick;
            _explorerListView.KeyDown += ExplorerListView_KeyDown;
            _explorerListView.SelectionChanged += ExplorerListView_SelectionChanged;
            if (_viewer == null)
                _explorerListView.PreviewMouseLeftButtonUp += ExplorerListView_PreviewMouseLeftButtonUp;
            BindNameMenu();

            if (_newFolderButton != null) _newFolderButton.Click += NewFolderButton_Click;
            if (_createFolderButton != null) _createFolderButton.Click += CreateFolderButton_Click;
            if (_cancelFolderButton != null) _cancelFolderButton.Click += CancelFolderButton_Click;
            if (_newFolderNameTextBox != null) _newFolderNameTextBox.KeyDown += NewFolderNameTextBox_KeyDown;
            if (_deleteButton != null) _deleteButton.Click += DeleteButton_Click;
        }

        private void BindNameMenu()
        {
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
                    Names.ApplyFromFileName(nameSource.Name, explicitRequest: true);
            };
        }

        internal void ApplySaveFolder(string saveFolder)
        {
            string root = SettingsManager.ResolveSaveFolder(_scriptDir, saveFolder);
            string boundary = NormalizePath(root);
            // A newly chosen parent folder is an explicit destination, too.
            if (boundary.Equals(_rootBoundary, StringComparison.OrdinalIgnoreCase) && Directory.Exists(CurrentDirectory))
                return;
            _rootBoundary = boundary;
            SetCurrentDirectory(root);
        }

        private static string NormalizePath(string path)
        {
            return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private bool CanNavigateTo(string path)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return false;
            string target = NormalizePath(path) + Path.DirectorySeparatorChar;
            return target.StartsWith(_rootBoundary + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        internal void NavigateToDirectory(string path)
        {
            if (CanNavigateTo(path)) SetCurrentDirectory(path);
        }

        private void SetCurrentDirectory(string path)
        {
            if (_viewer != null && !_viewer.LeaveFolder()) return;
            _folder = new SaveFolder(path);
            UpdatePathDisplay();
            WatchDirectory();
            RefreshExplorer();
            if (_viewer == null) Names.RefreshIfAutomatic();
        }

        private void UpdatePathDisplay()
        {
            string rootName = Path.GetFileName(_rootBoundary);
            if (string.IsNullOrEmpty(rootName)) rootName = _rootBoundary + Path.DirectorySeparatorChar;
            string relative = NormalizePath(CurrentDirectory).Substring(_rootBoundary.Length).TrimStart('\\', '/');
            _pathDisplay.Text = Path.Combine(rootName, relative);
            _pathDisplay.ToolTip = CurrentDirectory;
            _backButton.IsEnabled = relative.Length > 0;
        }

        private void WatchDirectory()
        {
            StopWatchingDirectory();
            try
            {
                Watcher = new FileSystemWatcher(CurrentDirectory);
                if (_viewer != null) Watcher.IncludeSubdirectories = _viewer.IncludeSubfolders;
                Watcher.Created += OnDirectoryChanged;
                Watcher.Deleted += OnDirectoryChanged;
                Watcher.Renamed += OnDirectoryChanged;
                Watcher.Changed += OnDirectoryChanged;
                Watcher.Error += OnDirectoryChanged;
                Watcher.EnableRaisingEvents = true;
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
            var watcher = Watcher;
            Watcher = null;
            if (watcher != null) watcher.Dispose();
        }

        private void OnDirectoryChanged(object sender, EventArgs e)
        {
            _window.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (sender != Watcher) return; // The window closed or moved to another folder.
                // An overflow loses events, but the watcher can still report later changes.
                var error = e as ErrorEventArgs;
                if (error != null && !(error.GetException() is InternalBufferOverflowException))
                    StopWatchingDirectory();
                _folderTimer.Stop();
                _folderTimer.Start();
            }));
        }

        // Only an explicit refresh may change the name the user is about to save.
        internal void ReloadDirectory()
        {
            // Only an explicit refresh in the capture editor accepts a new destination at this path.
            if (_viewer == null) _folder = new SaveFolder(CurrentDirectory);
            ReloadContents();
        }

        private void ReloadContents()
        {
            // A renamed folder keeps its original watcher even if the same path is recreated.
            WatchDirectory();
            if (RefreshExplorer()) Names.RefreshIfAutomatic();
        }

        internal bool RefreshExplorer()
        {
            _folderTimer.Stop();
            if (_viewer != null)
            {
                _viewer.Refresh();
                return false;
            }
            var error = (TextBlock)_window.FindName("ExplorerError");
            try
            {
                var sequences = new SequenceManager(CurrentDirectory);
                var items = new DirectoryInfo(CurrentDirectory).EnumerateFileSystemInfos()
                    .Select(ExplorerItem.FromFileSystemInfo)
                    .OrderByDescending(item => item.IsDirectory)
                    .ThenBy(item => item.Name, FileNamingLogic.NameOrder).ToList();
                foreach (var item in items) sequences.Include(item.Name);
                Names.Sequences = sequences;
                SetItems(items);
                error.Visibility = Visibility.Collapsed;
                return true;
            }
            catch (Exception ex)
            {
                if (ex is DirectoryNotFoundException) StopWatchingDirectory();
                Names.Sequences = null;
                _explorerListView.ItemsSource = null;
                error.Text = "一覧を読み込めません。\n保存先を確認して F5 で再試行してください。";
                error.ToolTip = ex.Message;
                error.Visibility = Visibility.Visible;
                return false;
            }
        }

        internal void SetItems(List<ExplorerItem> items, ExplorerItem preview = null)
        {
            var selected = _explorerListView.SelectedItems.Cast<ExplorerItem>()
                .ToDictionary(item => item.FullPath);
            // Search can temporarily hide the preview row. Restore only the same file,
            // using the normal identity check without triggering a new image load.
            if (preview != null && selected.Count == 0) selected.Add(preview.FullPath, preview);
            _restoringSelection = true;
            try
            {
                _explorerListView.ItemsSource = items;
                foreach (var item in items)
                {
                    ExplorerItem previous;
                    if (!selected.TryGetValue(item.FullPath, out previous)) continue;
                    // Filtering can reuse the same row. Never overwrite its original identity.
                    if (item != previous)
                    {
                        item.CaptureIdentity();
                        if (!item.Matches(previous)) continue;
                    }
                    if (_viewer != null) _explorerListView.SelectedItem = item;
                    else _explorerListView.SelectedItems.Add(item);
                }
            }
            finally { _restoringSelection = false; }
            var view = _explorerListView.View as GridView;
            if (view != null && view.Columns.Count > 0)
            {
                if (_viewer == null)
                {
                    view.Columns[0].Width = 0;
                    view.Columns[0].Width = double.NaN;
                }
                _window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(FitNameColumn));
            }
        }

        private void FitNameColumn()
        {
            var view = _explorerListView.View as GridView;
            if (view == null || view.Columns.Count < 2) return;
            // Virtualized rows may not be measured when the column headers are sized.
            if (_viewer != null)
            {
                const double dateWidth = 122;
                view.Columns[1].Width = dateWidth;
                view.Columns[0].Width = Math.Max(120, _explorerListView.ActualWidth - dateWidth - 23);
                return;
            }
            double available = _explorerListView.ActualWidth - view.Columns[1].ActualWidth - 30;
            if (available > 0 && view.Columns[0].ActualWidth > available)
                view.Columns[0].Width = available;
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            string parent = Path.GetDirectoryName(CurrentDirectory);
            if (!string.IsNullOrEmpty(parent)) NavigateToDirectory(parent);
        }

        private ExplorerItem RowAt(MouseButtonEventArgs e)
        {
            var element = e.OriginalSource as DependencyObject;
            if (element == null) return null;
            var row = ItemsControl.ContainerFromElement(_explorerListView, element) as ListViewItem;
            return row == null ? null : row.Content as ExplorerItem;
        }

        private void ExplorerListView_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            var item = RowAt(e);
            if (item != null && !item.IsDirectory)
                Names.ApplyFromFileName(item.Name);
        }

        private void ExplorerListView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            var item = RowAt(e);
            if (item == null) return;

            if (item.IsDirectory)
                NavigateToDirectory(item.FullPath);
            else if (_viewer == null)
                PreviewLauncher.Show(_scriptDir, _window, item.FullPath);
        }

        private void ExplorerListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_restoringSelection)
                foreach (ExplorerItem added in e.AddedItems) added.CaptureIdentity();

            int count = _explorerListView.SelectedItems.Count;
            UpdateDeleteButton();

            if (_restoringSelection || count != 1) return;
            var item = _explorerListView.SelectedItem as ExplorerItem;
            if (item == null || item.IsDirectory) return;

            if (_viewer != null) _viewer.SelectImage(item);
            else Names.ApplyFromFileName(item.Name);
        }

        internal void UpdateDeleteButton()
        {
            if (_deleteButton != null)
                _deleteButton.IsEnabled = _explorerListView.SelectedItems.Count > 0 &&
                    !ContainsProtectedItem(_explorerListView.SelectedItems.Cast<ExplorerItem>());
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
                string newPath = Path.Combine(CurrentDirectory, folderName);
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

        private bool ContainsProtectedItem(IEnumerable<ExplorerItem> items)
        {
            return items.Any(item => _viewer != null && !item.IsDirectory
                ? !_viewer.CanRecyclePreview(item)
                : _source != null && _source.Protects(item));
        }

        private void DeleteButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                RecycleSelected(
                    msg => MessageBox.Show(_window, msg, "PowerShot - ごみ箱への移動",
                        MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes,
                    items => RecycleBin.Move(items, new System.Windows.Interop.WindowInteropHelper(_window).Handle));
            }
            catch (Exception ex)
            {
                MessageBox.Show(_window, "ごみ箱への移動を完了できませんでした。\n" + ex.Message,
                    "PowerShot", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        internal void RecycleSelected(Func<string, bool> confirm, Action<IList<ExplorerItem>> move)
        {
            var selectedItems = _explorerListView.SelectedItems.Cast<ExplorerItem>().ToList();
            if (selectedItems.Count == 0 || ContainsProtectedItem(selectedItems)) return;

            const int displayLimit = 5;
            string msg = string.Format("選択した {0} 件をごみ箱に移動しますか？\n\n", selectedItems.Count) +
                string.Join("\n", selectedItems.Take(displayLimit).Select(item =>
                    (item.IsDirectory ? "[フォルダ] " : "") + item.DisplayName));
            if (selectedItems.Count > displayLimit) msg += "\nほか " + (selectedItems.Count - displayLimit) + " 件";
            if (selectedItems.Any(item => item.IsDirectory)) msg += "\n\nフォルダ内の項目もすべて移動します。";

            if (!confirm(msg)) return;

            try
            {
                if (ContainsProtectedItem(selectedItems) || selectedItems.Any(item => !item.IsCurrent()))
                    throw new IOException("選択時と同じ項目か確認できないため、移動を中止しました。一覧を確認してください。");

                move(selectedItems);
            }
            finally { ReloadContents(); }
        }
    }
}
