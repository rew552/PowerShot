using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using PowerShot.Models;
using PowerShot.Utils;
using Bitmap = System.Drawing.Bitmap;

namespace PowerShot.Controllers
{
    // The viewer owns one open file at a time. A capture has its own window, session and lifetime.
    internal sealed class ViewerController
    {
        internal const string ClipboardFormat = "PowerShot.ViewerCopy";
        private readonly string _root;
        private readonly Func<bool> _confirmDiscard;
        private readonly ListView _list;
        private readonly TextBox _search;
        private readonly ComboBox _sort;
        private readonly CheckBox _recursive;
        private readonly TextBlock _count, _message, _source;
        private CancellationTokenSource _scan;
        private ExplorerItem _active;
        private Bitmap _bitmap;
        private bool _loading, _confirming, _closed, _editing, _refreshPending, _scanFailed;

        internal Window Window { get; private set; }
        internal ViewerFiles Files { get; private set; }
        internal MainWindowController Editor { get; private set; }
        internal ViewerViewport Viewport { get; private set; }
        internal bool IncludeSubfolders { get { return _recursive.IsChecked == true; } }
        internal string CurrentPath { get; private set; }

        internal ViewerController(string scriptDir, AppSettings settings, Func<bool> confirmDiscard = null,
            Action<IDataObject> writeClipboard = null)
        {
            _root = SettingsManager.ResolveSaveFolder(scriptDir, settings.SaveFolder);
            Files = new ViewerFiles();
            Directory.CreateDirectory(_root);
            Window = XamlLoader.LoadWindow(scriptDir, "MainWindow");
            if (Window == null) throw new FileNotFoundException("MainWindow.xaml が見つかりません。");
            _confirmDiscard = confirmDiscard ?? ConfirmDiscard;
            _list = (ListView)Window.FindName("ExplorerListView");
            _search = (TextBox)Window.FindName("ViewerSearch");
            _sort = (ComboBox)Window.FindName("ViewerSort");
            _recursive = (CheckBox)Window.FindName("IncludeSubfolders");
            _count = (TextBlock)Window.FindName("ViewerCount");
            _message = (TextBlock)Window.FindName("ViewerMessage");
            _source = (TextBlock)Window.FindName("EditSource");

            try
            {
                ConfigureWindow();
                Editor = new MainWindowController(Window, null, scriptDir, settings, new SessionState(),
                    null, writeClipboard, null, this);
                Viewport = new ViewerViewport(Window);
                ClearImage("画像を探しています…");
                _search.TextChanged += (s, e) => Filter();
                _sort.SelectionChanged += (s, e) => Filter();
                _recursive.Checked += (s, e) => Editor.Destination.ReloadDirectory();
                _recursive.Unchecked += (s, e) => ExcludeSubfolders();
                Window.Closing += (s, e) => { if (!CanLeaveImage()) e.Cancel = true; };
                Window.Closed += (s, e) =>
                {
                    _closed = true;
                    if (_scan != null) _scan.Cancel();
                    if (_bitmap != null) _bitmap.Dispose();
                };
                Refresh();
            }
            catch
            {
                Window.Close();
                throw;
            }
        }

        private void ConfigureWindow()
        {
            // Native chrome provides restore/minimize and respects the work area on maximization.
            Window.Topmost = false;
            Window.AllowsTransparency = false;
            Window.WindowStyle = WindowStyle.SingleBorderWindow;
            Window.WindowState = WindowState.Maximized;
            ((Button)Window.FindName("CloseToolButton")).Visibility = Visibility.Collapsed;
            ((Button)Window.FindName("SettingsToolButton")).Visibility = Visibility.Collapsed;
            ((FrameworkElement)Window.FindName("ViewerFilter")).Visibility = Visibility.Visible;
            ((TextBlock)Window.FindName("ExplorerTitle")).Text = "画像一覧";
            ((Button)Window.FindName("RefreshButton")).ToolTip = "画像一覧を更新 (F5)";
            ((TabItem)((TabControl)Window.FindName("EditorTabs")).Items[0]).Header = "画像・保存";
            _source.Visibility = Visibility.Visible;
            _list.SelectionMode = SelectionMode.Single;
            VirtualizingPanel.SetIsVirtualizing(_list, true);
            VirtualizingPanel.SetVirtualizationMode(_list, VirtualizationMode.Recycling);
            var save = (Button)Window.FindName("SaveButton");
            save.Content = "別名で保存 (Enter)";
            save.ToolTip = "選択した画像と同じフォルダに別名で保存します";
        }

        private void ExcludeSubfolders()
        {
            if (_active != null && _active.RelativePath != null)
            {
                if (!CanLeaveImage())
                {
                    _recursive.IsChecked = true;
                    return;
                }
                ClearImage("画像を探しています…");
            }
            // Remove out-of-scope rows immediately, before the new asynchronous scan.
            Files.Entries.RemoveAll(row => row.RelativePath != null);
            Filter();
            Editor.Destination.ReloadDirectory();
        }

        private bool ConfirmDiscard()
        {
            return MessageBox.Show(Window, "未保存の編集内容を破棄しますか？\n" + Path.GetFileName(CurrentPath),
                "PowerShot ビューア", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
                == MessageBoxResult.Yes;
        }

        private bool CanLeaveImage()
        {
            if (_confirming) return false;
            if (!Editor.HasUnsavedEdits) return true;
            _confirming = true;
            try
            {
                if (_confirmDiscard()) return true;
                // A click can select a different file or a directory before the prompt opens.
                var original = _list.Items.Cast<ExplorerItem>().FirstOrDefault(IsActive);
                _list.SelectedItem = original;
                if (original != null) _list.ScrollIntoView(original);
                return false;
            }
            finally
            {
                _confirming = false;
                if (_refreshPending) Refresh();
            }
        }

        private bool IsActive(ExplorerItem row)
        {
            return _active != null && row.Matches(_active);
        }

        internal bool CanRecyclePreview(ExplorerItem row)
        {
            return CurrentPath != null && !_editing && IsActive(row) && row.FileId.HasValue &&
                !Editor.HasUnsavedEdits;
        }

        internal void EditsChanged()
        {
            if (CurrentPath == null || _bitmap == null) return;
            bool dirty = Editor.HasUnsavedEdits;
            if (dirty && !_editing)
            {
                // Once edited, keep the input protected even after saving a copy or undoing.
                _editing = true;
                Editor.Destination.UpdateDeleteButton();
            }
            _source.Text = (dirty ? "未保存　" : "ビューア　") + _active.DisplayName;
        }

        internal bool LeaveFolder()
        {
            if (!CanLeaveImage()) return false;
            Files = new ViewerFiles();
            Editor.Destination.SetItems(Files.Entries);
            ClearImage("画像を探しています…");
            return true;
        }

        // An earlier folder may finish after a new one, or after the window has closed.
        internal void Refresh()
        {
            if (_closed) return;
            // A modal discard prompt pumps dispatcher events. Keep its selection stable.
            _refreshPending = _confirming;
            if (_refreshPending) return;
            if (_scan != null) _scan.Cancel();
            var request = _scan = new CancellationTokenSource();
            string folder = Editor.Destination.CurrentDirectory;
            bool recursive = IncludeSubfolders;
            int sort = _sort.SelectedIndex;
            var token = request.Token;
            _count.Text = "検索中…";
            _count.ToolTip = null;
            Window.Dispatcher.BeginInvoke(new Action(async () =>
            {
                try
                {
                    var files = await Task.Run(() => ViewerFiles.Scan(folder, recursive, token, sort), token);
                    if (token.IsCancellationRequested) return;
                    if (_confirming) { _refreshPending = true; return; }
                    _scanFailed = false;
                    Files = files;
                    var destination = Editor.Destination;
                    destination.Names.Sequences = files.SequencesFor(destination.OutputFolder.FullPath);
                    Filter(true);
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    if (token.IsCancellationRequested) return;
                    if (_confirming) { _refreshPending = true; return; }
                    _scanFailed = true;
                    Files = new ViewerFiles();
                    Editor.Destination.Names.Sequences = null;
                    Editor.Destination.SetItems(Files.Entries);
                    _count.Text = "読込エラー";
                    string message = "一覧を読み込めません。F5 で再試行してください。\n" + ex.Message;
                    _count.ToolTip = message;
                    if (!_editing && !Editor.HasUnsavedEdits)
                        ClearImage(message);
                }
                finally
                {
                    if (_scan == request) _scan = null;
                    request.Dispose();
                }
            }));
        }

        private void Filter(bool fromScan = false)
        {
            if (_closed || _confirming || _scanFailed) return;
            bool hadImages = fromScan && _list.Items.Cast<ExplorerItem>().Any(row => !row.IsDirectory);
            bool retry = _active == null && _list.SelectedItem is ExplorerItem;
            var items = Files.Filter(_search.Text, _sort.SelectedIndex);
            UpdateCount(items.Count(row => !row.IsDirectory));
            Editor.Destination.SetItems(items, _active);
            var selected = _list.SelectedItem as ExplorerItem;
            if (selected != null && !selected.IsDirectory)
            {
                // A file may be readable again after a lock is released, without any metadata change.
                if (_active == null) SelectImage(selected);
                return;
            }
            // Saving a copy clears the dirty flag. Keep the editor and its history until
            // the user selects another image, even if a search or a replacement hides this one.
            if (_editing || Editor.HasUnsavedEdits) return;
            if (selected != null && _active != null)
            {
                // A folder can be selected while a different row supplies the preview.
                var original = items.FirstOrDefault(row => row.FullPath == _active.FullPath);
                if (original != null)
                {
                    original.CaptureIdentity();
                    if (IsActive(original)) return;
                }
            }
            // A watcher refresh must not give a replacement (or a different first row)
            // the previous selection and its recycle action. Require a new selection.
            if (hadImages && !retry && items.Any(row => !row.IsDirectory))
            {
                ClearImage("画像が変更または移動されました。一覧から選び直してください。");
                return;
            }
            var first = items.FirstOrDefault(row => !row.IsDirectory);
            if (first != null) _list.SelectedItem = first;
            else if (Files.SkippedFolders > 0)
                ClearImage("読み込めた範囲に該当する画像はありません。F5 で再試行できます。");
            else ClearImage(string.IsNullOrWhiteSpace(_search.Text)
                ? "このフォルダに画像はありません" : "条件に一致する画像はありません");
        }

        private void UpdateCount(int count)
        {
            _count.Text = count + " 枚";
            _count.ToolTip = null;
            if (Files.SkippedFolders == 0) return;
            _count.Text += "・一部未読";
            _count.ToolTip = Files.SkippedFolders + " 件のサブフォルダを読み込めませんでした。F5 で再試行してください。";
        }

        internal void SelectImage(ExplorerItem item)
        {
            if (_closed || _confirming || IsActive(item)) return;
            if (!CanLeaveImage()) return;

            ClearImage("読み込み中…");
            _active = item.Snapshot();
            if (!_loading)
            {
                _loading = true;
                Window.Dispatcher.BeginInvoke(new Action(LoadSelectedImage));
            }
        }

        // Serial decoding bounds memory even if an arrow key is held down. A completed load
        // only belongs to the row that requested it, never to a later selection.
        private async void LoadSelectedImage()
        {
            try
            {
                while (!_closed && _active != null)
                {
                    var item = _active;
                    Bitmap loaded = null;
                    try
                    {
                        if (FileNamingLogic.CanEdit(item.Name))
                        {
                            SavedImageSource source = null;
                            loaded = await Task.Run(() => SavedImageSource.Load(item.FullPath, _root, out source));
                            if (_closed || _active != item) continue;
                            Editor.SetViewerImage(loaded, source);
                            _bitmap = loaded;
                            loaded = null;
                        }
                        else
                        {
                            var preview = await Task.Run(() => PreviewLauncher.LoadImage(item.FullPath));
                            if (_closed || _active != item) continue;
                            ((Image)Window.FindName("PreviewImage")).Source = preview;
                        }
                        CurrentPath = item.FullPath;
                        Window.Title = "PowerShot ビューア - " + item.DisplayName;
                        _source.Text = (_bitmap == null ? "閲覧のみ　" : "ビューア　") + item.DisplayName;
                        _source.ToolTip = item.FullPath;
                        _message.Visibility = Visibility.Collapsed;
                        Editor.Destination.UpdateDeleteButton();
                        Viewport.Reset();
                    }
                    catch (Exception ex)
                    {
                        if (_closed || _active != item) continue;
                        ClearImage("画像を開けませんでした。\n" + item.DisplayName + "\n" + ex.Message);
                    }
                    finally { if (loaded != null) loaded.Dispose(); }
                    break;
                }
            }
            finally { _loading = false; }
        }

        private void ClearImage(string message)
        {
            _active = null;
            _editing = false;
            CurrentPath = null;
            Editor.SetViewerImage(null, null);
            if (_bitmap != null) _bitmap.Dispose();
            _bitmap = null;
            Window.Title = "PowerShot ビューア";
            _source.Text = "ビューア";
            _source.ToolTip = null;
            _message.Text = message;
            _message.Visibility = Visibility.Visible;
            Viewport.Reset();
        }

        internal void ImageSaved(string name)
        {
            _editing = true;
            Editor.Destination.UpdateDeleteButton();
            _source.Text = "ビューア　" + _active.DisplayName + "　｜　保存しました　" + name;
            Editor.Destination.Names.AfterSave();
            Refresh();
        }

        internal bool HandleKey(KeyEventArgs e)
        {
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
            {
                ((TabControl)Window.FindName("EditorTabs")).SelectedIndex = 0;
                _search.Focus();
                _search.SelectAll();
                return true;
            }
            if (Keyboard.Modifiers != ModifierKeys.None) return false;
            if (e.OriginalSource == _search && e.Key == Key.Enter)
            {
                _list.Focus();
                return true;
            }
            if (e.OriginalSource == _search && e.Key == Key.Escape && _search.Text.Length > 0)
            {
                _search.Clear();
                return true;
            }
            if (e.OriginalSource is TextBoxBase || e.OriginalSource is ComboBox ||
                e.OriginalSource is TabItem || _sort.IsDropDownOpen || Mouse.Captured != null) return false;
            var row = _list.SelectedItem as ExplorerItem;
            if (e.Key == Key.Enter && row != null && row.IsDirectory && _list.IsKeyboardFocusWithin)
            {
                Editor.Destination.NavigateToDirectory(row.FullPath);
                return true;
            }
            bool vertical = e.Key == Key.Up || e.Key == Key.Down;
            if (!vertical && e.Key != Key.Left && e.Key != Key.Right) return false;
            int count = _list.Items.Count;
            // Keep folders reachable with the list's native Up/Down and Enter handling.
            if (vertical && _list.IsKeyboardFocusWithin && count > 0 && ((ExplorerItem)_list.Items[0]).IsDirectory)
                return false;
            int step = e.Key == Key.Down || e.Key == Key.Right ? 1 : -1;
            int index = _list.SelectedIndex;
            if (index < 0 && step < 0) index = 0;
            for (int i = 0; i < count; i++)
            {
                index = (index + count + step) % count;
                if (((ExplorerItem)_list.Items[index]).IsDirectory) continue;
                _list.SelectedIndex = index;
                if (_list.SelectedItem != null) _list.ScrollIntoView(_list.SelectedItem);
                break;
            }
            return true;
        }
    }
}

