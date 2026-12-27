using System.Drawing.Imaging;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PowerShot.App;
using PowerShot.Controllers;
using PowerShot.Models;
using PowerShot.Utils;
using Xunit;
using Color = System.Drawing.Color;

namespace PowerShot.Tests
{
    public partial class SaveWindowTests
    {
        [Fact]
        public void ViewerControlsInTheSharedWindowDoNotChangeCaptureDefaults()
        {
            WithEditor((window, _) =>
            {
                Assert.True(window.Topmost);
                Assert.Equal(WindowState.Normal, window.WindowState);
                Assert.Equal(Visibility.Collapsed, Assert.IsType<Grid>(window.FindName("ViewerFilter")).Visibility);
                Assert.Equal(Visibility.Collapsed, Assert.IsType<StackPanel>(window.FindName("ViewerZoom")).Visibility);
                Assert.True(((Button)window.FindName("SaveButton")).IsDefault);
                Assert.Equal(SelectionMode.Extended, ((ListView)window.FindName("ExplorerListView")).SelectionMode);
            });
        }

        private void WithViewer(Action<ViewerController, Window, ListView> check, Func<bool> confirm = null,
            Action<IDataObject> write = null)
        {
            WpfTest.Run(() =>
            {
                bool cleanup = false;
                var viewer = new ViewerController(AppContext.BaseDirectory, _settings,
                    () => cleanup || confirm == null || confirm(), write ?? (_ => throw new Exception("Unexpected write")));
                Window window = viewer.Window;
                try { check(viewer, window, (ListView)window.FindName("ExplorerListView")); }
                finally
                {
                    cleanup = true;
                    window.Close();
                    Assert.Null(viewer.Editor.Destination.Watcher);
                }
            });
        }

        [Fact]
        public void ViewerOpensMaximizedAndResetsTheSharedEditorWhenSwitching()
        {
            var first = Output("01 #1 %20.png");
            var second = Output("02.jpeg");
            CreateImageFile(first, ImageFormat.Png);
            using (var image = new System.Drawing.Bitmap(97, 63)) image.Save(second, ImageFormat.Jpeg);
            _settings.OverlayEnabled = _settings.CropEnabled = true;
            _settings.OverlayText = "通常撮影";
            int prompts = 0;
            WithViewer((viewer, window, list) =>
            {
                Assert.Equal(WindowState.Maximized, window.WindowState);
                Assert.False(window.Topmost);
                Assert.Equal(WindowStyle.SingleBorderWindow, window.WindowStyle);
                Assert.Equal(SelectionMode.Single, list.SelectionMode);
                WaitFor(() => viewer.CurrentPath == first);
                Assert.Equal(2, list.Items.Count);
                Assert.Equal(160, Preview(window).PixelWidth);
                Assert.Equal("01 #1 %20_編集_001.png", viewer.Editor.Destination.Names.GetFileName());
                Assert.False(viewer.Editor.HasUnsavedEdits);
                AssertCrop(window, 0, 0, 160, 100);
                ((CheckBox)window.FindName("CropEnableCheckBox")).IsChecked = true;
                ((TextBox)window.FindName("CropWidthTextBox")).Text = "50";
                ((CheckBox)window.FindName("OverlayEnableCheckBox")).IsChecked = true;
                ((TextBox)window.FindName("OverlayTextBox")).Text = "1枚目だけ";
                SelectTool(window, "RedactTool");
                Draw(viewer.Editor, 1, 1, 48, 40);
                Assert.True(viewer.Editor.HasUnsavedEdits);

                list.SelectedIndex = 1;
                Assert.Equal(1, prompts);
                Assert.Equal(0, list.SelectedIndex);
                Assert.Equal(first, viewer.CurrentPath);
                Assert.Equal(Color.Black.ToArgb(), At(Preview(window), 20, 20).ToArgb());
                Assert.Single(viewer.Editor.Annotations.Items);
                list.SelectedIndex = 1;
                WaitFor(() => viewer.CurrentPath == second);
                Assert.Equal(2, prompts);
                Assert.Same(window, viewer.Window);
                Assert.Equal(97, Preview(window).PixelWidth);
                AssertCrop(window, 0, 0, 97, 63);
                Assert.False(((CheckBox)window.FindName("CropEnableCheckBox")).IsChecked);
                Assert.False(((CheckBox)window.FindName("OverlayEnableCheckBox")).IsChecked);
                Assert.Empty(((TextBox)window.FindName("OverlayTextBox")).Text);
                Assert.Empty(viewer.Editor.Annotations.Items);
                Assert.False(((Button)window.FindName("UndoAnnotationButton")).IsEnabled);
                Assert.Equal("02_編集_001.jpg", viewer.Editor.Destination.Names.GetFileName());
                Assert.False(viewer.Editor.HasUnsavedEdits);
                Assert.True(_settings.CropEnabled && _settings.OverlayEnabled);
                Assert.Equal("通常撮影", _settings.OverlayText);
            }, () => ++prompts == 2);
        }

        [Fact]
        public void ViewerCopyAndSaveRespectImageCoordinatesAndKeepTheOriginalAndEdits()
        {
            string source = Output("操作.png");
            var original = CreateImageFile(source, ImageFormat.Png);
            byte[] copied = null;
            WithViewer((viewer, window, list) =>
            {
                WaitFor(() => viewer.CurrentPath == source);
                var content = (FrameworkElement)window.Content;
                var size = new Size(1280, 720);
                content.Measure(size);
                content.Arrange(new Rect(size));
                content.UpdateLayout();
                var host = (Canvas)window.FindName("PreviewHost");
                var view = (Viewbox)window.FindName("PreviewViewbox");
                viewer.Viewport.ZoomAt(new Point(host.ActualWidth / 2, host.ActualHeight / 2), 2);
                viewer.Viewport.PanBy(new Vector(25, -7));
                content.UpdateLayout();
                Assert.Equal(host.ActualWidth * 2, view.Width, 2);
                Assert.True(Canvas.GetLeft(view) < 0);
                ((CheckBox)window.FindName("CropEnableCheckBox")).IsChecked = true;
                ((TextBox)window.FindName("CropWidthTextBox")).Text = "100";
                SelectTool(window, "RedactTool");
                Draw(viewer.Editor, 5, 4, 35, 30);
                Copy(window);
                Assert.NotNull(copied);
                Assert.True(viewer.Editor.HasUnsavedEdits);
                Save(window);
                Assert.False(viewer.Editor.HasUnsavedEdits);
                Assert.Equal(source, viewer.CurrentPath);
                Assert.NotNull(viewer.Editor.Destination.Watcher);
                Assert.Single(viewer.Editor.Annotations.Items);
                Assert.Equal(original, File.ReadAllBytes(source));
                var result = PreviewLauncher.LoadImage(Output("操作_編集_001.png"));
                Assert.Equal(100, result.PixelWidth);
                Assert.Equal(copied, Pixels(result));
                Assert.Equal(Color.Black.ToArgb(), At(result, 10, 10).ToArgb());
                WaitFor(() => list.Items.Count == 2);
                Assert.Equal(source, ((ExplorerItem)list.SelectedItem).FullPath);
                Assert.Equal("操作_編集_002.png", viewer.Editor.Destination.Names.GetFileName());
                viewer.Editor.Annotations.Undo();
                Assert.True(viewer.Editor.HasUnsavedEdits);
                viewer.Editor.Annotations.Redo();
                Assert.False(viewer.Editor.HasUnsavedEdits);
            }, write: data =>
            {
                using var watcher = new ClipboardWatcher(_root.FullName, _settings, _session, () => 17);
                Assert.Null(watcher.ReadNewImage(17, () => data));
                copied = Pixels((System.Windows.Media.Imaging.BitmapSource)data.GetData(DataFormats.Bitmap));
            });
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ViewerSaveWaitsForTheOriginalFolderAndKeepsTheEdit(bool replaceFolder)
        {
            string folder = Directory.CreateDirectory(Output("作業中")).FullName;
            string renamed = Output("完了");
            string source = Path.Combine(folder, "資料.png");
            var bytes = CreateImageFile(source, ImageFormat.Png);
            WithViewer((viewer, window, list) =>
            {
                ((CheckBox)window.FindName("IncludeSubfolders")).IsChecked = true;
                WaitFor(() => viewer.CurrentPath == source);
                SelectTool(window, "RedactTool");
                Draw(viewer.Editor, 5, 4, 35, 30);
                string name = viewer.Editor.Destination.Names.GetFileName();
                Directory.Move(folder, renamed);
                if (replaceFolder) Directory.CreateDirectory(folder);
                RefreshList(window);
                WaitFor(() => ((TextBlock)window.FindName("ViewerCount")).Text == "1 枚");

                Save(window);
                Assert.Equal(replaceFolder, Directory.Exists(folder));
                Assert.False(File.Exists(Path.Combine(folder, name)));
                Assert.False(File.Exists(Path.Combine(renamed, name)));
                Assert.True(viewer.Editor.HasUnsavedEdits);
                Assert.Equal(name, viewer.Editor.Destination.Names.GetFileName());
                Assert.Contains("保存先", ((TextBlock)window.FindName("NameConflictMessage")).Text);
                viewer.Editor.Annotations.Undo();
                Assert.Empty(viewer.Editor.Annotations.Items);
                viewer.Editor.Annotations.Redo();

                if (replaceFolder) Directory.Move(folder, Output("別のフォルダ"));
                Directory.Move(renamed, folder);
                Save(window);
                Assert.False(viewer.Editor.HasUnsavedEdits);
                Assert.Equal(bytes, File.ReadAllBytes(source));
                Assert.Equal(Color.Black.ToArgb(), At(PreviewLauncher.LoadImage(Path.Combine(folder, name)), 10, 10).ToArgb());
            });
        }

        [Fact]
        public void ViewerNestedNamesStayDistinctAndSearchDoesNotChangeTheSaveFolder()
        {
            string file = "Shot #1 %20.png";
            string a = Path.Combine(Directory.CreateDirectory(Output(@"A\共通")).FullName, file);
            string b = Path.Combine(Directory.CreateDirectory(Output(@"B\共通")).FullName, file);
            CreateImageFile(a, ImageFormat.Png);
            CreateImageFile(b, ImageFormat.Png);
            File.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddDays(-1));
            WithViewer((viewer, window, list) =>
            {
                WaitFor(() => list.Items.Count == 2);
                Assert.Null(Preview(window));
                Assert.False(((Button)window.FindName("SaveButton")).IsEnabled);
                var search = (TextBox)window.FindName("ViewerSearch");
                var recursive = (CheckBox)window.FindName("IncludeSubfolders");
                var sort = (ComboBox)window.FindName("ViewerSort");
                search.Text = "shOt #1 %20";
                recursive.IsChecked = true;
                WaitFor(() => viewer.CurrentPath == a);
                Assert.Equal(4, list.Items.Count);
                Assert.Equal(@"A\共通\" + file, ((ExplorerItem)list.SelectedItem).DisplayName);
                sort.SelectedIndex = 2;
                var images = list.Items.Cast<ExplorerItem>().Where(row => !row.IsDirectory).ToList();
                Assert.Equal(new[] { b, a }, images.Select(row => row.FullPath));
                list.SelectedItem = images.First();
                WaitFor(() => viewer.CurrentPath == b);
                Save(window);
                string copy = "Shot #1 %20_編集_001.png";
                Assert.True(File.Exists(Output(@"B\共通\" + copy)));
                Assert.False(File.Exists(Output(copy)));
                Assert.False(File.Exists(Output(@"A\共通\" + copy)));
                WaitFor(() => list.Items.Count == 5);
                Assert.Equal(b, viewer.CurrentPath);
                Assert.Equal("shOt #1 %20", search.Text);
                viewer.Editor.Destination.NavigateToDirectory(Output("A"));
                WaitFor(() => viewer.CurrentPath == a);
                Assert.DoesNotContain(list.Items.Cast<ExplorerItem>(), row => row.FullPath == b);
                Assert.Equal(2, sort.SelectedIndex);
                recursive.IsChecked = false;
                WaitFor(() => list.Items.Count == 1);
                Assert.Null(viewer.CurrentPath);
                Assert.Null(Preview(window));
                Assert.False(((Button)window.FindName("CopyButton")).IsEnabled);
                Assert.False(((Button)window.FindName("SaveButton")).IsEnabled);
            });
        }

        [Fact]
        public void ViewerNumbersUseTheWholeSourceFolderEvenDuringFilteredRecursiveSearch()
        {
            var sub = Directory.CreateDirectory(Output("下位")).FullName;
            var source = Path.Combine(sub, "画面.png");
            CreateImageFile(source, ImageFormat.Png);
            File.WriteAllText(Path.Combine(sub, "画面_編集_015.jpeg"), "");
            Directory.CreateDirectory(Path.Combine(sub, "画面_編集_016.png"));
            File.WriteAllText(Output("画面_編集_090.png"), "");
            WithViewer((viewer, window, list) =>
            {
                ((TextBox)window.FindName("ViewerSearch")).Text = "画面.png";
                ((CheckBox)window.FindName("IncludeSubfolders")).IsChecked = true;
                WaitFor(() => viewer.CurrentPath == source);
                var names = viewer.Editor.Destination.Names;
                Assert.Equal("画面_編集_017.png", names.GetFileName());
                Save(window);
                Assert.True(File.Exists(Path.Combine(sub, "画面_編集_017.png")));
                Assert.Equal("画面_編集_018.png", names.GetFileName());
                File.WriteAllText(Path.Combine(sub, names.GetFileName()), "other");
                Save(window);
                Assert.Equal("画面_編集_019.png", names.GetFileName());
                Assert.Equal("other", File.ReadAllText(Path.Combine(sub, "画面_編集_018.png")));
            });
        }

        [Fact]
        public void ViewerReportsPartialResultsAndClearsTheWarningOnRecovery()
        {
            var hidden = new DirectoryInfo(Output("unavailable"));
            var rules = _root.GetAccessControl(AccessControlSections.Access);
            using var user = WindowsIdentity.GetCurrent();
            rules.AddAccessRule(new FileSystemAccessRule(user.User, FileSystemRights.ListDirectory, AccessControlType.Deny));
            hidden.Create(rules);
            try
            {
                CreateImageFile(Output("shown.png"), ImageFormat.Png);
                WithViewer((viewer, window, list) =>
                {
                    var count = (TextBlock)window.FindName("ViewerCount");
                    ((CheckBox)window.FindName("IncludeSubfolders")).IsChecked = true;
                    WaitFor(() => count.Text == "1 枚・一部未読" && viewer.CurrentPath == Output("shown.png"));
                    Assert.Contains("F5", count.ToolTip.ToString());
                    ((TextBox)window.FindName("ViewerSearch")).Text = "no-match";
                    Assert.Equal("0 枚・一部未読", count.Text);
                    Assert.Contains("読み込めた範囲", ((TextBlock)window.FindName("ViewerMessage")).Text);
                    hidden.Delete();
                    RefreshList(window);
                    WaitFor(() => count.Text == "0 枚");
                    Assert.Null(count.ToolTip);
                });
            }
            finally { if (Directory.Exists(hidden.FullName)) hidden.Delete(); }
        }

        [Fact]
        public void ViewerFilterDoesNotTurnAFailedScanIntoAnEmptyResult()
        {
            WithViewer((viewer, window, list) =>
            {
                var count = (TextBlock)window.FindName("ViewerCount");
                WaitFor(() => count.Text == "0 枚");
                var moved = Path.Combine(_root.FullName, "変更後");
                Directory.Move(_settings.SaveFolder, moved);
                RefreshList(window);
                WaitFor(() => count.Text == "読込エラー");
                ((TextBox)window.FindName("ViewerSearch")).Text = "sample";
                Assert.Equal("読込エラー", count.Text);
                Assert.Contains("F5", count.ToolTip.ToString());
                Directory.Move(moved, _settings.SaveFolder);
                RefreshList(window);
                WaitFor(() => count.Text == "0 枚");
                Assert.Null(count.ToolTip);
            });
        }

        [Fact]
        public void ViewerInvalidOrReadOnlyFileCannotSaveThePreviousImage()
        {
            CreateImageFile(Output("1.png"), ImageFormat.Png);
            File.WriteAllText(Output("2.png"), "damaged");
            CreateImageFile(Output("3.bmp"), ImageFormat.Bmp);
            CreateImageFile(Output("4.gif"), ImageFormat.Gif);
            WithViewer((viewer, window, list) =>
            {
                WaitFor(() => viewer.CurrentPath == Output("1.png"));
                list.SelectedIndex = 1;
                WaitFor(() => ((TextBlock)window.FindName("ViewerMessage")).Text.Contains("開けません"));
                Assert.Null(Preview(window));
                Assert.Null(viewer.CurrentPath);
                var save = (Button)window.FindName("SaveButton");
                Assert.False(save.IsEnabled);
                foreach (int index in new[] { 2, 3 })
                {
                    list.SelectedIndex = index;
                    WaitFor(() => viewer.CurrentPath == ((ExplorerItem)list.SelectedItem).FullPath);
                    Assert.NotNull(Preview(window));
                    Assert.False(save.IsEnabled);
                    Assert.False(((FrameworkElement)window.FindName("AnnotationToolbar")).IsEnabled);
                }
                list.SelectedIndex = 0;
                WaitFor(() => viewer.CurrentPath == Output("1.png"));
                Assert.True(save.IsEnabled);
                Assert.Equal(4, Directory.GetFiles(_settings.SaveFolder).Length);
            });
        }

        [Fact]
        public void ViewerRapidSelectionsAndUnrelatedChangesDoNotReplaceAnEdit()
        {
            var a = Output("01.png");
            var b = Output("02.png");
            CreateImageFile(a, ImageFormat.Png);
            CreateImageFile(b, ImageFormat.Png);
            int prompts = 0;
            WithViewer((viewer, window, list) =>
            {
                WaitFor(() => viewer.CurrentPath == a);
                for (int i = 0; i < 20; i++) list.SelectedIndex = i % 2;
                WaitFor(() => viewer.CurrentPath == b);
                SelectTool(window, "RedactTool");
                Draw(viewer.Editor, 4, 6, 50, 51);
                ((TextBox)window.FindName("PrefixTextBox")).Text = "手入力";
                ((TextBox)window.FindName("SequenceTextBox")).Text = "143";
                CreateImageFile(Output("00.png"), ImageFormat.Png);
                WaitFor(() => list.Items.Count == 3);
                Assert.Equal(0, prompts);
                Assert.Equal(b, viewer.CurrentPath);
                Assert.Equal(b, ((ExplorerItem)list.SelectedItem).FullPath);
                Assert.Equal("手入力_143.png", viewer.Editor.Destination.Names.GetFileName());
                Assert.Single(viewer.Editor.Annotations.Items);
                Assert.Equal(Color.Black.ToArgb(), At(Preview(window), 20, 20).ToArgb());
                window.Close();
                Assert.Equal(1, prompts);
                Assert.NotNull(viewer.Editor.Destination.Watcher);
                Assert.Single(viewer.Editor.Annotations.Items);
                Assert.False(((Button)window.FindName("DeleteButton")).IsEnabled);
            }, () => { prompts++; return false; });
        }

        [Theory]
        [InlineData(720, 600)]
        [InlineData(1280, 720)]
        [InlineData(1920, 1080)]
        public void ViewerReservesSpaceForFileNamesAndDates(int width, int height)
        {
            var source = Output("手順の確認_001.png");
            CreateImageFile(source, ImageFormat.Png);
            WithViewer((viewer, window, list) =>
            {
                WaitFor(() => viewer.CurrentPath == source);
                var content = (FrameworkElement)window.Content;
                var size = new Size(width, height);
                content.Measure(size);
                content.Arrange(new Rect(size));
                content.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
                content.UpdateLayout();

                var columns = ((GridView)list.View).Columns;
                Assert.True(columns[0].ActualWidth >= 120, $"Name column only {columns[0].ActualWidth} DIP");
                Assert.True(columns[1].ActualWidth >= 110, $"Date column only {columns[1].ActualWidth} DIP");
                Assert.True(columns[0].ActualWidth + columns[1].ActualWidth <= list.ActualWidth);
                Assert.True(list.ActualHeight > 70);
                Assert.True(((TextBox)window.FindName("ViewerSearch")).ActualWidth >= 120);
            });
        }

        [Fact]
        public void ViewerCancellingFolderNavigationKeepsTheSelectedImageAndPendingText()
        {
            string source = Output("見本.png");
            CreateImageFile(source, ImageFormat.Png);
            string other = Directory.CreateDirectory(Output("other")).FullName;
            int prompts = 0;
            WithViewer((viewer, window, list) =>
            {
                WaitFor(() => viewer.CurrentPath == source);
                ((CheckBox)window.FindName("OverlayEnableCheckBox")).IsChecked = true;
                ((TextBox)window.FindName("OverlayTextBox")).Text = "未保存";
                list.SelectedIndex = 0; // The row under the double click is a folder.
                viewer.Editor.Destination.NavigateToDirectory(other);
                Assert.Equal(1, prompts);
                Assert.Equal(_settings.SaveFolder, viewer.Editor.Destination.CurrentDirectory);
                Assert.Equal(source, viewer.CurrentPath);
                Assert.Equal(source, Assert.IsType<ExplorerItem>(list.SelectedItem).FullPath);
                Assert.Equal("未保存", ((TextBox)window.FindName("OverlayTextBox")).Text);
                viewer.Editor.Destination.NavigateToDirectory(other);
                WaitFor(() => viewer.Editor.Destination.CurrentDirectory == other && list.Items.Count == 0);
                Assert.Null(Preview(window));
                Assert.Null(viewer.CurrentPath);
                Assert.False(((Button)window.FindName("SaveButton")).IsEnabled);
            }, () => ++prompts > 1);
        }

        [Fact]
        public void ViewerExplicitRefreshRetriesTheCurrentlySelectedBrokenFile()
        {
            string source = Output("broken.png");
            File.WriteAllText(source, "incomplete");
            WithViewer((viewer, window, list) =>
            {
                WaitFor(() => ((TextBlock)window.FindName("ViewerMessage")).Text.Contains("開けません"));
                Assert.Null(viewer.CurrentPath);
                CreateImageFile(source, ImageFormat.Png);
                RefreshList(window);
                WaitFor(() => viewer.CurrentPath == source);
                Assert.Equal(source, ((ExplorerItem)list.SelectedItem).FullPath);
                Assert.True(((Button)window.FindName("SaveButton")).IsEnabled);
            });
        }

        [Fact]
        public void ViewerKeyNavigationWrapsWithinTheSearchAndDoesNotInterceptTextInput()
        {
            for (int i = 0; i < 3; i++) CreateImageFile(Output(i + ".png"), ImageFormat.Png);
            CreateImageFile(Output("skip.jpg"), ImageFormat.Jpeg);
            WithViewer((viewer, window, list) =>
            {
                WaitFor(() => viewer.CurrentPath == Output("0.png"));
                var search = (TextBox)window.FindName("ViewerSearch");
                search.Text = ".PNG";
                using var source = new System.Windows.Interop.HwndSource(
                    new System.Windows.Interop.HwndSourceParameters("PowerShot.ViewerTest") { WindowStyle = 0 });
                bool Press(System.Windows.Input.Key key, object target)
                {
                    var args = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, source, 1, key)
                    {
                        RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent,
                        Source = target
                    };
                    window.RaiseEvent(args);
                    return args.Handled;
                }
                Assert.True(Press(System.Windows.Input.Key.Up, list));
                WaitFor(() => viewer.CurrentPath == Output("2.png"));
                Assert.True(Press(System.Windows.Input.Key.Down, list));
                WaitFor(() => viewer.CurrentPath == Output("0.png"));
                Assert.True(Press(System.Windows.Input.Key.Left, list));
                WaitFor(() => viewer.CurrentPath == Output("2.png"));
                Assert.True(Press(System.Windows.Input.Key.Right, list));
                WaitFor(() => viewer.CurrentPath == Output("0.png"));
                Assert.False(Press(System.Windows.Input.Key.Left, search));
                Assert.False(Press(System.Windows.Input.Key.Right, window.FindName("ViewerSort")));
                Assert.False(Press(System.Windows.Input.Key.Down, window.FindName("PrefixTextBox")));
                Assert.True(Press(System.Windows.Input.Key.Enter, search));
                Assert.Equal(4, Directory.GetFiles(_settings.SaveFolder).Length);
                Assert.Equal(3, list.Items.Count);
            });
        }

        [Fact]
        public void ViewerLocksTheSourceDuringLoadAndEditingAndNeverRecyclesItsEditedParent()
        {
            string sub = Directory.CreateDirectory(Output("sub")).FullName;
            string original = Path.Combine(sub, "a.png");
            CreateImageFile(original, ImageFormat.Png);
            CreateImageFile(Output("b.png"), ImageFormat.Png);
            WithViewer((viewer, window, list) =>
            {
                WaitFor(() => viewer.CurrentPath == Output("b.png"));
                var trash = (Button)window.FindName("DeleteButton");
                Assert.True(trash.IsEnabled); // Only a clean, positively identified preview is eligible.
                ((CheckBox)window.FindName("IncludeSubfolders")).IsChecked = true;
                WaitFor(() => list.Items.Count == 3);
                list.SelectedItem = list.Items.Cast<ExplorerItem>().Single(x => x.FullPath == original);
                Assert.False(trash.IsEnabled);
                WaitFor(() => viewer.CurrentPath == original);
                Assert.True(trash.IsEnabled);
                SelectTool(window, "RedactTool");
                Draw(viewer.Editor, 3, 3, 25, 25);
                Assert.False(trash.IsEnabled);
                Assert.Contains("未保存", ((TextBlock)window.FindName("EditSource")).Text);
                Save(window);
                Assert.False(trash.IsEnabled);
                WaitFor(() => list.Items.Count == 4);
                list.SelectedItem = list.Items.Cast<ExplorerItem>().Single(x => x.IsDirectory);
                Assert.False(trash.IsEnabled);
                Assert.True(File.Exists(original));
            });
        }

        [Fact]
        public void ViewerRestoresSelectionAfterSearchWithoutForgettingUncommittedChanges()
        {
            CreateImageFile(Output("a.png"), ImageFormat.Png);
            CreateImageFile(Output("b.png"), ImageFormat.Png);
            WithViewer((viewer, window, list) =>
            {
                WaitFor(() => viewer.CurrentPath == Output("a.png"));
                SelectTool(window, "NumberTool");
                Draw(viewer.Editor, 40, 40, 40, 40);
                var search = (TextBox)window.FindName("ViewerSearch");
                search.Text = "b.png";
                Assert.Null(list.SelectedItem);
                Assert.Equal(Output("a.png"), viewer.CurrentPath);
                list.SelectedIndex = 0;
                Assert.Null(list.SelectedItem);
                search.Clear();
                Assert.Equal(Output("a.png"), ((ExplorerItem)list.SelectedItem).FullPath);
                Assert.Single(viewer.Editor.Annotations.Items);
                Assert.True(viewer.Editor.HasUnsavedEdits);
            }, () => false);
        }

        [Fact]
        public void ViewerLoadsTheCurrentFolderOnlyAfterRapidScopeAndFolderChanges()
        {
            string bulk = Directory.CreateDirectory(Output("bulk")).FullName;
            string nested = Directory.CreateDirectory(Path.Combine(bulk, "nested")).FullName;
            string empty = Directory.CreateDirectory(Output("empty")).FullName;
            string first = Path.Combine(nested, "img000.png");
            CreateImageFile(first, ImageFormat.Png);
            for (int i = 1; i < 811; i++) File.Copy(first, Path.Combine(nested, $"img{i:000}.png"));
            WithViewer((viewer, window, list) =>
            {
                var recursive = (CheckBox)window.FindName("IncludeSubfolders");
                var count = (TextBlock)window.FindName("ViewerCount");
                var search = (TextBox)window.FindName("ViewerSearch");
                recursive.IsChecked = true;
                WaitFor(() => list.Items.Count == 813 && viewer.CurrentPath == first);
                search.Text = "img810";
                WaitFor(() => list.Items.Count == 3 && viewer.CurrentPath == Path.Combine(nested, "img810.png"));
                search.Clear();
                viewer.Editor.Destination.NavigateToDirectory(bulk);
                recursive.IsChecked = false;
                recursive.IsChecked = true;
                viewer.Editor.Destination.NavigateToDirectory(empty);
                WaitFor(() => count.Text == "0 枚");
                Assert.Empty(list.Items);
                Assert.Equal(empty, viewer.Editor.Destination.CurrentDirectory);
                Assert.Null(viewer.CurrentPath);
                Assert.Null(Preview(window));
                Assert.True(recursive.IsChecked);
            });
        }

        [Fact]
        public void ViewerAndNormalCaptureKeepSeparateImagesNamesAndHistory()
        {
            var source = Output("viewer.png");
            CreateImageFile(source, ImageFormat.Png);
            _session.LastPrefix = "通常";
            _session.LastSequenceDigits = 4;
            WithViewer((viewer, window, list) =>
            {
                WaitFor(() => viewer.CurrentPath == source);
                SelectTool(window, "RedactTool");
                Draw(viewer.Editor, 5, 5, 40, 40);
                ((TextBox)window.FindName("PrefixTextBox")).Text = "別名";
                Window capture = null;
                using var watcher = CaptureWatcher(() => 123, (w, bitmap, at) =>
                {
                    capture = w;
                    var editor = new MainWindowController(w, bitmap, _root.FullName, _settings, _session, at,
                        _ => throw new Exception("Unexpected copy"));
                    Assert.Empty(editor.Annotations.Items);
                    Assert.Equal("通常_0001.png", editor.Destination.Names.GetFileName());
                });
                watcher.CaptureActiveMonitor(MonitorImage);
                Assert.True(watcher.IsEditing);
                Assert.Equal(Color.CornflowerBlue.ToArgb(), At(Preview(capture), 15, 15).ToArgb());
                Save(capture);
                Assert.False(watcher.IsEditing);
                WaitFor(() => list.Items.Count == 2);
                Assert.Equal("通常", _session.LastPrefix);
                Assert.Equal(4, _session.LastSequenceDigits);
                Assert.Equal(source, viewer.CurrentPath);
                Assert.Equal("別名_001.png", viewer.Editor.Destination.Names.GetFileName());
                Assert.Equal(Color.Black.ToArgb(), At(Preview(window), 15, 15).ToArgb());
            });
        }

        private static ScrollViewer FindScrollViewer(DependencyObject element)
        {
            if (element is ScrollViewer viewer) return viewer;
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(element); i++)
            {
                var result = FindScrollViewer(System.Windows.Media.VisualTreeHelper.GetChild(element, i));
                if (result != null) return result;
            }
            return null;
        }

        [Fact]
        public void ViewerSaveAndRefreshKeepTheVisiblePartOfALongList()
        {
            string first = Output("000.png");
            CreateImageFile(first, ImageFormat.Png);
            for (int i = 1; i < 100; i++) File.Copy(first, Output($"{i:000}.png"));
            WithViewer((viewer, window, list) =>
            {
                WaitFor(() => viewer.CurrentPath == first);
                var content = (FrameworkElement)window.Content;
                var size = new Size(1280, 720);
                void Layout()
                {
                    content.Measure(size);
                    content.Arrange(new Rect(size));
                    content.UpdateLayout();
                    Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
                    content.UpdateLayout();
                }
                Layout();
                var scroll = FindScrollViewer(list);
                Assert.NotNull(scroll);
                list.SelectedIndex = 80;
                WaitFor(() => viewer.CurrentPath == Output("080.png"));
                scroll.ScrollToVerticalOffset(75);
                Layout();
                Layout();
                double offset = scroll.VerticalOffset;
                Assert.True(offset > 0, $"Offset {offset}, height {scroll.ScrollableHeight}");
                Save(window);
                WaitFor(() => list.Items.Count == 101);
                Layout();
                Assert.Equal(80, list.SelectedIndex);
                Assert.Equal(offset, scroll.VerticalOffset);
            });
        }

        [Fact]
        public void ViewerNarrowingSearchScopeAsksBeforeLeavingANestedEdit()
        {
            var folder = Directory.CreateDirectory(Output("child"));
            string file = Path.Combine(folder.FullName, "a.png");
            CreateImageFile(file, ImageFormat.Png);
            int prompts = 0;
            WithViewer((viewer, window, list) =>
            {
                var recursive = (CheckBox)window.FindName("IncludeSubfolders");
                recursive.IsChecked = true;
                WaitFor(() => viewer.CurrentPath == file);
                SelectTool(window, "RedactTool");
                Draw(viewer.Editor, 5, 5, 35, 35);
                recursive.IsChecked = false;
                Assert.Equal(1, prompts);
                Assert.True(recursive.IsChecked);
                Assert.True(viewer.Editor.Destination.Watcher.IncludeSubdirectories);
                Assert.Equal(file, ((ExplorerItem)list.SelectedItem).FullPath);
                Assert.Equal(Color.Black.ToArgb(), At(Preview(window), 20, 20).ToArgb());

                recursive.IsChecked = false;
                Assert.Equal(2, prompts);
                Assert.False(recursive.IsChecked);
                Assert.False(viewer.Editor.Destination.Watcher.IncludeSubdirectories);
                // No stale child row may be activated while the new scan is in progress.
                Assert.True(Assert.Single(list.Items.Cast<ExplorerItem>()).IsDirectory);
                Assert.Null(viewer.CurrentPath);
                Assert.Null(Preview(window));
                Assert.False(((Button)window.FindName("SaveButton")).IsEnabled);
            }, () => ++prompts > 1);
        }

        private void ReplacePreviewWithSameMetadata(string path)
        {
            var replacement = Path.Combine(_root.FullName, "new.tmp");
            using (var bitmap = new System.Drawing.Bitmap(160, 100, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = System.Drawing.Graphics.FromImage(bitmap)) g.Clear(Color.Gold);
                bitmap.Save(replacement, ImageFormat.Bmp);
            }
            var before = new FileInfo(path);
            DateTime created = before.CreationTimeUtc, modified = before.LastWriteTimeUtc;
            Assert.Equal(before.Length, new FileInfo(replacement).Length);
            File.SetLastWriteTimeUtc(replacement, modified);
            File.Replace(replacement, path, null);
            Assert.Equal(created, File.GetCreationTimeUtc(path));
            Assert.Equal(modified, File.GetLastWriteTimeUtc(path));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ViewerReplacementCannotInheritTheOldPreviewOrItsTrashAction(bool refresh)
        {
            string file = Output("preview.bmp");
            CreateImageFile(file, ImageFormat.Bmp);
            Directory.CreateDirectory(Output("dir"));
            WithViewer((viewer, window, list) =>
            {
                WaitFor(() => viewer.CurrentPath == file);
                var trash = (Button)window.FindName("DeleteButton");
                var row = (ExplorerItem)list.SelectedItem;
                Assert.True(trash.IsEnabled);
                Assert.Equal(Color.CornflowerBlue.ToArgb(), At(Preview(window), 8, 8).ToArgb());
                ReplacePreviewWithSameMetadata(file);
                Assert.False(row.IsCurrent());
                if (refresh)
                {
                    RefreshList(window);
                    WaitFor(() => !ReferenceEquals(row, list.Items[1]));
                    Assert.Null(list.SelectedItem);
                    Assert.Null(viewer.CurrentPath);
                    Assert.False(trash.IsEnabled);
                }
                else list.SelectedIndex = 0;
                list.SelectedIndex = 1;
                Assert.False(trash.IsEnabled);
                WaitFor(() => viewer.CurrentPath == file);
                Assert.Equal(Color.Gold.ToArgb(), At(Preview(window), 8, 8).ToArgb());
                Assert.True(trash.IsEnabled);
            });
        }

        [Theory]
        [InlineData("other", 1)]   // Only a different image matches.
        [InlineData("absent", 0)]  // No matches, even after saving.
        [InlineData("_編集_", 1)]  // Only the newly saved copy matches.
        public void ViewerSaveKeepsTheEditorWhenSearchHidesTheSource(string query, int matches)
        {
            string path = Output("source.png");
            byte[] original = CreateImageFile(path, ImageFormat.Png);
            CreateImageFile(Output("other.png"), ImageFormat.Png);
            Color copied = Color.Transparent;
            WithViewer((viewer, window, list) =>
            {
                WaitFor(() => viewer.CurrentPath == Output("other.png"));
                list.SelectedIndex = 1;
                WaitFor(() => viewer.CurrentPath == path);
                SelectTool(window, "RedactTool");
                Draw(viewer.Editor, 4, 4, 40, 40);
                var search = (TextBox)window.FindName("ViewerSearch");
                var count = (TextBlock)window.FindName("ViewerCount");
                search.Text = query;
                Assert.Null(list.SelectedItem);
                Assert.True(viewer.Editor.HasUnsavedEdits);

                Save(window);
                WaitFor(() => count.Text == matches + " 枚");
                Assert.Equal(path, viewer.CurrentPath);
                Assert.Null(list.SelectedItem);
                Assert.Equal(query, search.Text);
                Assert.False(viewer.Editor.HasUnsavedEdits);
                Assert.Equal(original, File.ReadAllBytes(path));
                Assert.True(File.Exists(Output("source_編集_001.png")));
                Assert.Equal("source_編集_002.png", viewer.Editor.Destination.Names.GetFileName());

                // A later watcher event must not select another match, either.
                CreateImageFile(Output(query + "-new.png"), ImageFormat.Png);
                WaitFor(() => list.Items.Count == matches + 1);
                Assert.Null(list.SelectedItem);
                Assert.Equal(path, viewer.CurrentPath);
                search.Clear();
                Assert.Equal(path, ((ExplorerItem)list.SelectedItem).FullPath);
                Assert.False(((Button)window.FindName("DeleteButton")).IsEnabled);
                Copy(window);
                Assert.Equal(Color.Black.ToArgb(), copied.ToArgb());
                viewer.Editor.Annotations.Undo();
                Assert.Equal(Color.CornflowerBlue.ToArgb(), At(Preview(window), 20, 20).ToArgb());
                Assert.True(viewer.Editor.HasUnsavedEdits);
                viewer.Editor.Annotations.Redo();
                Assert.False(viewer.Editor.HasUnsavedEdits);
                Assert.Equal(Color.Black.ToArgb(), At(Preview(window), 20, 20).ToArgb());
            }, write: data => copied = At((System.Windows.Media.Imaging.BitmapSource)data.GetData(DataFormats.Bitmap), 20, 20));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ViewerClearingSearchNeverTransfersAnEditToAReplacement(bool refreshBeforeClearing)
        {
            string path = Output("a.png");
            CreateImageFile(path, ImageFormat.Png);
            CreateImageFile(Output("b.png"), ImageFormat.Png);
            WithViewer((viewer, window, list) =>
            {
                WaitFor(() => viewer.CurrentPath == path);
                SelectTool(window, "RedactTool");
                Draw(viewer.Editor, 4, 4, 40, 40);
                var search = (TextBox)window.FindName("ViewerSearch");
                var count = (TextBlock)window.FindName("ViewerCount");
                search.Text = "b.png";
                Save(window);
                WaitFor(() => count.Text == "1 枚");

                string replacement = Path.Combine(_root.FullName, "another.png");
                File.Copy(path, replacement);
                File.Replace(replacement, path, null);
                if (refreshBeforeClearing)
                {
                    RefreshList(window);
                    WaitFor(() => count.Text == "1 枚");
                }
                search.Clear();
                Assert.Null(list.SelectedItem);
                Assert.False(((Button)window.FindName("DeleteButton")).IsEnabled);
                Assert.Single(viewer.Editor.Annotations.Items);
                Assert.Equal(Color.Black.ToArgb(), At(Preview(window), 20, 20).ToArgb());

                // Only an explicit selection may open the new file at the old path.
                list.SelectedItem = list.Items.Cast<ExplorerItem>().Single(row => row.FullPath == path);
                WaitFor(() => viewer.CurrentPath == path && !viewer.Editor.Annotations.Items.Any());
                Assert.Equal(Color.CornflowerBlue.ToArgb(), At(Preview(window), 20, 20).ToArgb());
            });
        }
    }
}
