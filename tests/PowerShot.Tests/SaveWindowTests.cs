using System.Drawing;
using System.IO;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PowerShot.Controllers;
using PowerShot.Models;
using PowerShot.Utils;
using Xunit;

namespace PowerShot.Tests
{
    public partial class SaveWindowTests : IDisposable
    {
        private static readonly DateTime CapturedAt = new DateTime(2026, 12, 20, 10, 11, 12);
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("PowerShot_");
        private readonly AppSettings _settings = AppSettings.Default();
        private readonly SessionState _session = new SessionState { LastFormat = "png" };

        public SaveWindowTests()
        {
            _settings.SaveFolder = _root.CreateSubdirectory("保存 先").FullName;
        }

        public void Dispose() => _root.Delete(true);

        private string Output(string name) => Path.Combine(_settings.SaveFolder, name);

        private static void Save(Window window)
        {
            var button = (Button)window.FindName("SaveButton");
            Assert.True(button.IsDefault);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        private static void RefreshList(Window window)
        {
            var button = Assert.IsType<Button>(window.FindName("RefreshButton"));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        private static void WaitFor(Func<bool> ready)
        {
            var frame = new DispatcherFrame();
            var timeout = DateTime.UtcNow.AddSeconds(4);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
            timer.Tick += (_, _) =>
            {
                if (ready() || DateTime.UtcNow >= timeout) frame.Continue = false;
            };
            timer.Start();
            try { Dispatcher.PushFrame(frame); }
            finally { timer.Stop(); }
            Assert.True(ready());
        }

        private void WithEditor(Action<Window, MainWindowController> check, int width = 480, int height = 240,
            Action<Bitmap> prepare = null, Action<IDataObject> writeClipboard = null)
        {
            WpfTest.Run(() =>
            {
                using var capture = new Bitmap(width, height);
                using (var graphics = Graphics.FromImage(capture)) graphics.Clear(Color.White);
                prepare?.Invoke(capture);
                var window = XamlLoader.LoadWindow(AppContext.BaseDirectory, "MainWindow");
                var editor = new MainWindowController(window, capture, _root.FullName, _settings, _session,
                    CapturedAt, writeClipboard);
                try { check(window, editor); }
                finally { if (!editor.Saved) window.Close(); }
            });
        }

        [Fact]
        public void CopyAndSaveAreAvailableOnEveryEditorTabAtMinimumSize()
        {
            WithEditor((window, _) =>
            {
                var copy = Assert.IsType<Button>(window.FindName("CopyButton"));
                var save = Assert.IsType<Button>(window.FindName("SaveButton"));
                Assert.False(copy.IsDefault);
                Assert.True(save.IsDefault);
                Assert.Contains("Ctrl+Shift+C", copy.ToolTip.ToString());

                var tabs = (TabControl)window.FindName("EditorTabs");
                var content = (FrameworkElement)window.Content;
                var size = new System.Windows.Size(window.MinWidth, window.MinHeight);
                for (int index = 0; index < tabs.Items.Count; index++)
                {
                    tabs.SelectedIndex = index;
                    content.Measure(size);
                    content.Arrange(new Rect(size));
                    content.UpdateLayout();
                    Rect Bounds(Button button) => button.TransformToAncestor(content)
                        .TransformBounds(new Rect(button.RenderSize));
                    Rect copyArea = Bounds(copy);
                    Rect saveArea = Bounds(save);
                    Assert.True(copyArea.Width > 0 && copyArea.Height > 0 && saveArea.Width > 0 && saveArea.Height > 0);
                    Assert.True(new Rect(size).Contains(copyArea) && new Rect(size).Contains(saveArea));
                    Assert.False(copyArea.IntersectsWith(saveArea));
                    if (index == 1)
                    {
                        var preview = (Button)window.FindName("UpdatePreviewButton");
                        Assert.True(Bounds(preview).Bottom <= tabs.TransformToAncestor(content)
                            .TransformBounds(new Rect(tabs.RenderSize)).Bottom,
                            "The shared action row should leave the overlay preview button in view.");
                    }
                }
            });
        }

        private static void Copy(Window window)
        {
            var button = Assert.IsType<Button>(window.FindName("CopyButton"));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        private static byte[] Pixels(BitmapSource image)
        {
            var bgra = new FormatConvertedBitmap(image, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            int stride = bgra.PixelWidth * 4;
            var pixels = new byte[stride * bgra.PixelHeight];
            bgra.CopyPixels(pixels, stride, 0);
            return pixels;
        }

        [Fact]
        public void CopyIncludesPendingEditsWithoutSavingOrAdvancingTheSequence()
        {
            _settings.CropEnabled = true;
            _settings.OverlayEnabled = true;
            _settings.OverlayTextPosition = "BottomRight";
            _session.LastPrefix = "手順";
            int writes = 0;
            BitmapSource copied = null;
            BitmapSource png = null;
            WithEditor((window, editor) =>
            {
                bool closed = false;
                window.Closed += (_, _) => closed = true;
                var number = (TextBox)window.FindName("SequenceTextBox");
                number.Text = "017";
                ((TextBox)window.FindName("CropXTextBox")).Text = "40";
                ((TextBox)window.FindName("CropYTextBox")).Text = "35";
                ((TextBox)window.FindName("CropWidthTextBox")).Text = "210";
                ((TextBox)window.FindName("CropHeightTextBox")).Text = "120";
                ((TextBox)window.FindName("OverlayTextBox")).Text = "最新の文字";
                Copy(window);

                Assert.Equal(1, writes);
                Assert.False(closed);
                Assert.False(editor.Saved);
                Assert.Empty(Directory.GetFileSystemEntries(_settings.SaveFolder));
                Assert.Equal("017", number.Text);
                Assert.Equal("手順_017.png", ((TextBlock)window.FindName("FileNamePreview")).Text);
                AssertCrop(window, 40, 35, 210, 120);
                Assert.Equal(210, copied.PixelWidth);
                Assert.Equal(120, copied.PixelHeight);
                var pixels = Pixels(copied);
                Assert.Equal(new byte[] { 0, 0, 255, 255 }, pixels[..4]);
                Assert.True(pixels[4 * (110 * 210 + 200)] < 200);
                Assert.Equal(pixels, Pixels(png));

                Save(window);
                Assert.True(editor.Saved);
                Assert.Equal(1, writes);
                using var file = File.OpenRead(Output("手順_017.png"));
                var saved = BitmapFrame.Create(file);
                Assert.Equal(copied.PixelWidth, saved.PixelWidth);
                Assert.Equal(copied.PixelHeight, saved.PixelHeight);
                Assert.Equal(pixels, Pixels(saved));
            }, prepare: image => image.SetPixel(40, 35, Color.Red), writeClipboard: data =>
            {
                writes++;
                copied = (BitmapSource)data.GetData(DataFormats.Bitmap);
                var stream = (Stream)data.GetData("PNG", false);
                png = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            });
        }

        [Fact]
        public void CopyRemainsLosslessWithJpegSelectedAndDoesNotValidateAFileName()
        {
            _session.LastFormat = "jpg";
            _settings.JpegQuality = 1;
            BitmapSource copied = null;
            WithEditor((window, editor) =>
            {
                ((TextBox)window.FindName("PrefixTextBox")).Text = "bad|name";
                Copy(window);
                Assert.NotNull(copied);
                Assert.Equal(480, copied.PixelWidth);
                Assert.Equal(240, copied.PixelHeight);
                Assert.Equal(new byte[] { 231, 43, 17, 255 }, Pixels(copied)[..4]);
                Assert.False(editor.Saved);
                Assert.Empty(Directory.GetFiles(_settings.SaveFolder));
            }, prepare: image => image.SetPixel(0, 0, Color.FromArgb(17, 43, 231)),
                writeClipboard: data => copied = (BitmapSource)data.GetData(DataFormats.Bitmap));
        }

        [Fact]
        public void CopyAfterRemovingEditsStartsFromTheOriginalImage()
        {
            _settings.CropEnabled = true;
            _settings.OverlayEnabled = true;
            _settings.OverlayText = "最初の文字";
            _settings.CropWidth = 160;
            _settings.CropHeight = 90;
            BitmapSource copied = null;
            WithEditor((window, _) =>
            {
                Copy(window);
                Assert.Equal(160, copied.PixelWidth);
                Assert.True(Pixels(copied)[4 * (10 * 160 + 10)] < 200);

                ((TextBox)window.FindName("OverlayTextBox")).Clear();
                ((Button)window.FindName("ResetCropButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Copy(window);
                Assert.Equal(480, copied.PixelWidth);
                Assert.Equal(240, copied.PixelHeight);
                var pixels = Pixels(copied);
                Assert.True(pixels.Take(pixels.Length - 4).All(value => value == 255));
                Assert.Equal(new byte[] { 255, 0, 0, 255 }, pixels[^4..]);
                Assert.Empty(Directory.GetFiles(_settings.SaveFolder));
            }, prepare: image => image.SetPixel(479, 239, Color.Blue),
                writeClipboard: data => copied = (BitmapSource)data.GetData(DataFormats.Bitmap));
        }

        [Fact]
        public void CopyKeepsTransparencyInThePngForPasteTargetsThatSupportIt()
        {
            byte[] pixels = null;
            WithEditor((window, _) =>
            {
                Copy(window);
                Assert.NotNull(pixels);
                Assert.Equal(new byte[] { 231, 43, 17, 128 }, pixels[..4]);
            }, prepare: image => image.SetPixel(0, 0, Color.FromArgb(128, 17, 43, 231)),
                writeClipboard: data =>
                {
                    var stream = (Stream)data.GetData("PNG", false);
                    pixels = Pixels(BitmapFrame.Create(stream));
                });
        }

        [Fact]
        public void ClipboardFailureKeepsTheWindowEditableAndTheNextCopyUsesNewEdits()
        {
            _settings.CropEnabled = true;
            int attempts = 0;
            BitmapSource copied = null;
            WithEditor((window, editor) =>
            {
                var button = (Button)window.FindName("CopyButton");
                var initialLabel = button.Content;
                var width = (TextBox)window.FindName("CropWidthTextBox");
                width.Text = "120";
                Copy(window);
                Assert.Equal(1, attempts);
                Assert.Contains("失敗", button.Content.ToString());
                Assert.Equal("120", width.Text);
                Assert.True(button.IsEnabled);
                width.Text = "160";
                Copy(window);
                Assert.Equal(2, attempts);
                Assert.Equal(160, copied.PixelWidth);
                Assert.Equal("コピーしました", button.Content);
                WaitFor(() => Equals(button.Content, initialLabel));
                Assert.False(editor.Saved);
                Assert.Empty(Directory.GetFiles(_settings.SaveFolder));
            }, writeClipboard: data =>
            {
                if (++attempts == 1) throw new System.Runtime.InteropServices.COMException("Clipboard busy");
                copied = (BitmapSource)data.GetData(DataFormats.Bitmap);
            });
        }

        [Theory]
        [InlineData("png", "")]
        [InlineData("jpg", "確認")]
        public void Save_UsesCaptureTimeAndShowsAvailableSuffixBeforeSaving(string format, string prefix)
        {
            _session.LastFormat = format;
            _session.LastPrefix = prefix;
            _session.LastSequenceDigits = prefix == "" ? 3 : -1;
            string stem = (prefix == "" ? "SS" : prefix) + "_20261220_101112";
            File.WriteAllText(Output(stem + "." + format), "first");
            File.WriteAllText(Output(stem + "_02." + format), "second");

            WithEditor((window, editor) =>
            {
                var preview = (TextBlock)window.FindName("FileNamePreview");
                string expected = stem + "_03." + format;
                Assert.Equal(expected, preview.Text);
                Save(window);
                Assert.True(editor.Saved);
                using var saved = new Bitmap(Output(expected));
                Assert.Equal(480, saved.Width);
                Assert.Equal("first", File.ReadAllText(Output(stem + "." + format)));
                Assert.Equal("second", File.ReadAllText(Output(stem + "_02." + format)));
            });
        }

        [Fact]
        public void SavingImmediatelyAfterTypingIncludesNewTextWithoutManualPreview()
        {
            _settings.OverlayEnabled = true;
            _settings.OverlayTextPosition = "BottomRight";
            WithEditor((window, editor) =>
            {
                ((TextBox)window.FindName("OverlayTextBox")).Text = "撮影完了";
                Save(window);

                Assert.True(editor.Saved);
                using var saved = new Bitmap(Output("SS_20261220_101112.png"));
                Assert.True(saved.GetPixel(470, 230).R < 200);
                Assert.Equal(Color.White.ToArgb(), saved.GetPixel(10, 10).ToArgb());
                Assert.Equal("撮影完了", _settings.OverlayText);
            });
        }

        [Fact]
        public void CurrentDestinationIsVisibleAndIncludesTheFullFolderInTheTooltip()
        {
            WithEditor((window, editor) =>
            {
                var location = (TextBlock)window.FindName("PathDisplay");
                Assert.Equal("保存 先", location.Text);
                Assert.Equal(_settings.SaveFolder, location.ToolTip);
            });
        }

        [Theory]
        [InlineData(true, "手順_005.png")]
        [InlineData(false, "手順_001.png")]
        public void FirstSaveAfterChangingSettingsUsesTheNewFolderAndSequence(bool parent, string expected)
        {
            _session.LastPrefix = "手順";
            string previous = _settings.SaveFolder;
            string target = parent ? _root.FullName : Path.Combine(_root.FullName, "新しい保存先");
            string settingsPath = Path.Combine(_root.FullName, "settings.json");
            if (parent) File.WriteAllText(Path.Combine(target, "手順_004.png"), "existing");

            WithEditor((window, editor) =>
            {
                var dialog = XamlLoader.LoadWindow(AppContext.BaseDirectory, "SettingsWindow");
                var controller = new SettingsWindowController(dialog, _settings, settingsPath, 3);
                ((TextBox)dialog.FindName("SaveFolderTextBox")).Text = target;
                ((Button)dialog.FindName("OkButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(controller.SettingsChanged);
                editor.ApplySavedSettings();

                Assert.Equal(target, ((TextBlock)window.FindName("PathDisplay")).ToolTip);
                Assert.Equal(expected, ((TextBlock)window.FindName("FileNamePreview")).Text);
                Save(window);
                Assert.True(editor.Saved);
                Assert.Equal(target, SettingsManager.Load(settingsPath).SaveFolder);
                Assert.Equal(target, _session.LastDirectory);
                Assert.Empty(Directory.GetFiles(previous));
                using var saved = new Bitmap(Path.Combine(target, expected));
                Assert.Equal(480, saved.Width);
            });
        }

        [Fact]
        public void FailedPreferenceAutosaveIsVisibleUntilTheNextSuccessfulWrite()
        {
            var path = Path.Combine(_root.FullName, "settings.json");
            SettingsManager.Save(path, _settings);
            WithEditor((window, editor) =>
            {
                var crop = (CheckBox)window.FindName("CropEnableCheckBox");
                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    crop.IsChecked = true;

                var warning = Assert.IsType<TextBlock>(window.FindName("SettingsWarning"));
                Assert.Equal(Visibility.Visible, warning.Visibility);
                Assert.False(SettingsManager.Load(path).CropEnabled);
                crop.IsChecked = false;
                Assert.Equal(Visibility.Collapsed, warning.Visibility);
            });
        }

        [Theory]
        [InlineData(false, "記録_004.png")]
        [InlineData(true, "記録_007.png")]
        public void ExplicitRefreshRecalculatesOnlyAutomaticNumbers(bool manual, string expected)
        {
            _session.LastPrefix = "記録";
            WithEditor((window, editor) =>
            {
                var list = (ListView)window.FindName("ExplorerListView");
                var number = (TextBox)window.FindName("SequenceTextBox");
                var preview = (TextBlock)window.FindName("FileNamePreview");
                Assert.Equal("001", number.Text);
                if (manual) number.Text = "007";
                File.WriteAllText(Output("記録_003.png"), "other");
                RefreshList(window);
                Assert.Single(list.Items);
                Assert.Equal(expected, preview.Text);
                Save(window);
                Assert.True(editor.Saved);
                Assert.True(File.Exists(Output(expected)));
                Assert.Equal("other", File.ReadAllText(Output("記録_003.png")));
            });
        }

        [Fact]
        public void ExplicitRefreshRechecksTimestampCandidatesAgainstDirectoriesToo()
        {
            WithEditor((window, editor) =>
            {
                var preview = (TextBlock)window.FindName("FileNamePreview");
                Directory.CreateDirectory(Output(preview.Text));
                RefreshList(window);
                Assert.Equal("SS_20261220_101112_02.png", preview.Text);
            });
        }

        [Fact]
        public void ExternalChangesRefreshListWithoutSilentlyChangingThePreview()
        {
            _session.LastPrefix = "記録";
            WithEditor((window, editor) =>
            {
                var list = (ListView)window.FindName("ExplorerListView");
                var preview = (TextBlock)window.FindName("FileNamePreview");
                string first = preview.Text;
                File.WriteAllText(Output(first), "external");
                WaitFor(() => list.Items.Count == 1);
                Assert.Equal(first, preview.Text);
                Save(window);
                Assert.False(editor.Saved);
                Assert.Equal("external", File.ReadAllText(Output(first)));
                Assert.Equal("記録_002.png", preview.Text);

                File.Move(Output(first), Output("renamed.png"));
                WaitFor(() => list.Items.OfType<ExplorerItem>().Any(i => i.Name == "renamed.png"));
                File.Delete(Output("renamed.png"));
                WaitFor(() => list.Items.Count == 0);
                Assert.Equal("記録_002.png", preview.Text);
            });
        }

        [Fact]
        public void WatcherOverflowRescansTheFolderAndKeepsWatching()
        {
            _session.LastPrefix = "手順";
            WithEditor((window, editor) =>
            {
                var list = (ListView)window.FindName("ExplorerListView");
                var number = (TextBox)window.FindName("SequenceTextBox");
                number.Text = "017";

                // Simulate a lost event followed by the real watcher's overflow notification.
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var watcher = Assert.IsType<FileSystemWatcher>(editor.Destination.Watcher);
                watcher.EnableRaisingEvents = false;
                File.WriteAllText(Output("手順_018.png"), "missed");
                watcher.EnableRaisingEvents = true;
                typeof(FileSystemWatcher).GetMethod("OnError", flags).Invoke(watcher,
                    new object[] { new ErrorEventArgs(new InternalBufferOverflowException()) });
                WaitFor(() => list.Items.Count == 1);

                File.WriteAllText(Output("手順_019.png"), "after rescan");
                WaitFor(() => list.Items.Count == 2);
                Assert.Equal("017", number.Text);
                Assert.Equal("手順_017.png", ((TextBlock)window.FindName("FileNamePreview")).Text);
            });
        }

        [Fact]
        public void RefreshAndCloseReleaseTheOldFolderWatchers()
        {
            int disposed = 0;
            SaveDestinationController destination = null;
            WithEditor((window, editor) =>
            {
                destination = editor.Destination;
                var first = Assert.IsType<FileSystemWatcher>(destination.Watcher);
                first.Disposed += (_, _) => disposed++;

                RefreshList(window);
                Assert.Equal(1, disposed);
                var next = Assert.IsType<FileSystemWatcher>(destination.Watcher);
                Assert.NotSame(first, next);
                Assert.True(next.EnableRaisingEvents);
                next.Disposed += (_, _) => disposed++;
            });

            Assert.Equal(2, disposed);
            Assert.Null(destination.Watcher);
        }

        [Fact]
        public void SaveRequiresExplicitRefreshAfterDestinationReplacement()
        {
            WithEditor((window, editor) =>
            {
                ((TextBox)window.FindName("PrefixTextBox")).Text = "手入力";
                ((TextBox)window.FindName("SequenceTextBox")).Text = "042";
                Directory.Move(_settings.SaveFolder, Path.Combine(_root.FullName, "変更後"));
                Directory.CreateDirectory(_settings.SaveFolder);
                editor.Destination.RefreshExplorer(); // Automatic list updates cannot approve the new folder.
                Save(window);
                Assert.False(editor.Saved);
                Assert.Empty(Directory.GetFiles(_settings.SaveFolder));
                var warning = (TextBlock)window.FindName("NameConflictMessage");
                Assert.Equal(Visibility.Visible, warning.Visibility);
                Assert.Contains("F5", warning.Text);

                RefreshList(window);
                Assert.Equal(Visibility.Collapsed, warning.Visibility);
                Assert.Equal("手入力_042.png", editor.Destination.Names.GetFileName());
                Save(window);
                Assert.True(editor.Saved);
                Assert.True(File.Exists(Output("手入力_042.png")));
            });
        }

        [Fact]
        public void RecycleRefreshCannotApproveAReplacementWhileConfirming()
        {
            File.WriteAllText(Output("選択.txt"), "original");
            string moved = Path.Combine(_root.FullName, "移動後");
            WithEditor((window, editor) =>
            {
                var list = (ListView)window.FindName("ExplorerListView");
                list.SelectedIndex = 0;
                ((TextBox)window.FindName("PrefixTextBox")).Text = "作業";
                var error = Assert.Throws<IOException>(() => editor.Destination.RecycleSelected(message =>
                {
                    Assert.Contains("選択.txt", message);
                    Directory.Move(_settings.SaveFolder, moved);
                    Directory.CreateDirectory(_settings.SaveFolder);
                    return true;
                }, _ => Assert.Fail("The old selection must not reach the recycle bin.")));
                Assert.Contains("選択時と同じ項目", error.Message);
                Assert.Empty(list.Items);
                Assert.Equal("original", File.ReadAllText(Path.Combine(moved, "選択.txt")));

                Save(window);
                Assert.False(editor.Saved);
                Assert.Empty(Directory.GetFiles(_settings.SaveFolder));
                Assert.Contains("F5", ((TextBlock)window.FindName("NameConflictMessage")).Text);
                RefreshList(window);
                Save(window);
                Assert.True(editor.Saved);
                Assert.True(File.Exists(Output("作業_001.png")));
            });
        }

        [Fact]
        public void RecycleKeepsTheSelectionOnCancelAndRefreshesAfterAMove()
        {
            File.WriteAllText(Output("選択.txt"), "original");
            string moved = Path.Combine(_root.FullName, "移動済み.txt");
            WithEditor((window, editor) =>
            {
                var list = (ListView)window.FindName("ExplorerListView");
                list.SelectedIndex = 0;
                var selected = Assert.IsType<ExplorerItem>(list.SelectedItem);
                editor.Destination.RecycleSelected(_ => false, _ => Assert.Fail("Cancelled the move."));
                Assert.Same(selected, list.SelectedItem);

                editor.Destination.RecycleSelected(_ => true, items =>
                {
                    Assert.Same(selected, Assert.Single(items));
                    File.Move(selected.FullPath, moved);
                });
                Assert.Empty(list.Items);
                Assert.Equal("original", File.ReadAllText(moved));
                Save(window);
                Assert.True(editor.Saved);
            });
        }

        [Fact]
        public void SavingDoesNotRequirePermissionToListTheFolder()
        {
            var folder = new DirectoryInfo(Path.Combine(_root.FullName, "提出先"));
            var rules = _root.GetAccessControl(AccessControlSections.Access);
            using var user = WindowsIdentity.GetCurrent();
            rules.AddAccessRule(new FileSystemAccessRule(user.User, FileSystemRights.ListDirectory, AccessControlType.Deny));
            folder.Create(rules);
            _settings.SaveFolder = folder.FullName;
            _session.LastPrefix = "資料";
            string path = Output("資料_001.png");
            try
            {
                Assert.Throws<UnauthorizedAccessException>(() => folder.GetFiles());
                SettingsManager.PrepareSaveFolder(_root.FullName, folder.FullName);
                WithEditor((window, editor) =>
                {
                    Assert.Equal(Visibility.Visible, ((TextBlock)window.FindName("ExplorerError")).Visibility);
                    Save(window);
                    Assert.True(editor.Saved);
                    using var image = new Bitmap(path);
                    Assert.Equal(new System.Drawing.Size(480, 240), image.Size);
                });
            }
            finally
            {
                File.Delete(path);
                folder.Delete();
            }
        }

        [Fact]
        public void RefreshAfterFolderIsReplacedFollowsTheNewDirectory()
        {
            File.WriteAllText(Output("古い.png"), "old");
            WithEditor((window, editor) =>
            {
                var list = (ListView)window.FindName("ExplorerListView");
                var error = (TextBlock)window.FindName("ExplorerError");
                list.SelectedIndex = 0;
                Directory.Move(_settings.SaveFolder, Path.Combine(_root.FullName, "移動後"));
                RefreshList(window);
                Assert.Empty(list.Items);
                Assert.False(((Button)window.FindName("DeleteButton")).IsEnabled);
                Assert.Equal(Visibility.Visible, error.Visibility);

                Directory.CreateDirectory(_settings.SaveFolder);
                RefreshList(window);
                Assert.Equal(Visibility.Collapsed, error.Visibility);
                File.WriteAllText(Output("新しい.png"), "new");
                WaitFor(() => list.Items.Count == 1);
                Assert.Equal("新しい.png", ((ExplorerItem)list.Items[0]).Name);
                Assert.Empty(list.SelectedItems);
            });
        }

        [Fact]
        public void UnavailableFolderAtOpenShowsHowToRetry()
        {
            Directory.Move(_settings.SaveFolder, Path.Combine(_root.FullName, "移動後"));
            WithEditor((window, editor) =>
            {
                var error = (TextBlock)window.FindName("ExplorerError");
                Assert.Equal(Visibility.Visible, error.Visibility);
                Assert.Contains("F5", error.Text);
                Directory.CreateDirectory(_settings.SaveFolder);
                RefreshList(window);
                Assert.Equal(Visibility.Collapsed, error.Visibility);
            });
        }

        [Fact]
        public void RefreshKeepsUnchangedSelectionWithoutReapplyingTheSelectedName()
        {
            File.WriteAllText(Output("選択_002.jpg"), "sample");
            WithEditor((window, editor) =>
            {
                var list = (ListView)window.FindName("ExplorerListView");
                list.SelectedIndex = 0;
                ((TextBox)window.FindName("PrefixTextBox")).Text = "手入力";
                ((TextBox)window.FindName("SequenceTextBox")).Text = "017";
                File.WriteAllText(Output("追加.png"), "external");
                WaitFor(() => list.Items.Count == 2);
                RefreshList(window);
                Assert.Equal("選択_002.jpg", ((ExplorerItem)list.SelectedItem).Name);
                Assert.Equal("手入力_017.png", ((TextBlock)window.FindName("FileNamePreview")).Text);
                File.Delete(Output("選択_002.jpg"));
                RefreshList(window);
                Assert.Empty(list.SelectedItems);
                Assert.False(((Button)window.FindName("DeleteButton")).IsEnabled);
            });
        }

        [Fact]
        public void ReplacementAtTheSelectedPathIsNotSelectedForRemoval()
        {
            string path = Output("変更.png");
            File.WriteAllText(path, "original");
            DateTime timestamp = File.GetLastWriteTimeUtc(path);
            WithEditor((window, editor) =>
            {
                var list = (ListView)window.FindName("ExplorerListView");
                list.SelectedIndex = 0;
                var button = (Button)window.FindName("DeleteButton");
                Assert.True(button.IsEnabled);
                File.WriteAllText(path, "replacement with a different length");
                File.SetLastWriteTimeUtc(path, timestamp);
                RefreshList(window);
                Assert.Empty(list.SelectedItems);
                Assert.False(button.IsEnabled);
            });
        }

        private void ReplaceWithSameMetadata(string path, bool overwrite = false)
        {
            var before = new FileInfo(path);
            var created = before.CreationTimeUtc;
            var modified = before.LastWriteTimeUtc;
            var replacement = Path.Combine(_root.FullName, "置換.tmp");
            File.WriteAllText(replacement, "replaced");
            Assert.Equal(before.Length, new FileInfo(replacement).Length);
            File.SetLastWriteTimeUtc(replacement, modified);
            if (overwrite) File.Copy(replacement, path, true);
            else File.Replace(replacement, path, null);
            Assert.Equal(created, File.GetCreationTimeUtc(path));
            Assert.Equal(modified, File.GetLastWriteTimeUtc(path));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SameMetadataReplacementIsRejectedBeforeTheListRefreshes(bool overwrite)
        {
            string path = Output("対象.png");
            File.WriteAllText(path, "original");
            WithEditor((window, editor) =>
            {
                var list = (ListView)window.FindName("ExplorerListView");
                list.SelectedIndex = 0;
                var selected = (ExplorerItem)list.SelectedItem;
                Assert.True(selected.IsCurrent());
                ReplaceWithSameMetadata(path, overwrite);
                Assert.False(selected.IsCurrent());
                Assert.Equal("replaced", File.ReadAllText(path));
            });
        }

        [Fact]
        public void SameMetadataReplacementDoesNotInheritSelectionInAMultiSelection()
        {
            string path = Output("対象.png");
            File.WriteAllText(path, "original");
            File.WriteAllText(Output("残す.png"), "unchanged");
            WithEditor((window, editor) =>
            {
                var list = (ListView)window.FindName("ExplorerListView");
                list.SelectAll();
                Assert.Equal(2, list.SelectedItems.Count);
                ReplaceWithSameMetadata(path);
                RefreshList(window);
                var remaining = Assert.Single(list.SelectedItems.Cast<ExplorerItem>());
                Assert.Equal("残す.png", remaining.Name);
                Assert.True(remaining.IsCurrent());
            });
        }

        private static void AssertCrop(Window window, int x, int y, int width, int height)
        {
            var rect = (System.Windows.Shapes.Rectangle)window.FindName("CropSelectionRect");
            Assert.Equal(x, Canvas.GetLeft(rect));
            Assert.Equal(y, Canvas.GetTop(rect));
            Assert.Equal(width, rect.Width);
            Assert.Equal(height, rect.Height);
            Assert.Equal(x.ToString(), ((TextBox)window.FindName("CropXTextBox")).Text);
            Assert.Equal(y.ToString(), ((TextBox)window.FindName("CropYTextBox")).Text);
            Assert.Equal(width.ToString(), ((TextBox)window.FindName("CropWidthTextBox")).Text);
            Assert.Equal(height.ToString(), ((TextBox)window.FindName("CropHeightTextBox")).Text);
        }

        [Theory]
        [InlineData(480, 240, 0, 0, 0, 0, 0, 0, 480, 240)]
        [InlineData(480, 240, 3500, 1900, 300, 200, 0, 0, 480, 240)]
        [InlineData(480, 240, 350, 190, 300, 200, 350, 190, 130, 50)]
        [InlineData(8, 80, 0, 12, 72, 35, 0, 12, 8, 35)]
        [InlineData(80, 8, 12, 0, 35, 72, 12, 0, 35, 8)]
        public void RestoredCrop_MatchesFrameFieldsAndSavedPixels(int imageWidth, int imageHeight,
            int oldX, int oldY, int oldWidth, int oldHeight, int x, int y, int w, int h)
        {
            _settings.CropEnabled = true;
            _settings.CropX = oldX;
            _settings.CropY = oldY;
            _settings.CropWidth = oldWidth;
            _settings.CropHeight = oldHeight;
            WithEditor((window, editor) =>
            {
                AssertCrop(window, x, y, w, h);
                Save(window);
                Assert.True(editor.Saved);
                using var saved = new Bitmap(Output("SS_20261220_101112.png"));
                Assert.Equal(w, saved.Width);
                Assert.Equal(h, saved.Height);
                Assert.Equal(Color.Red.ToArgb(), saved.GetPixel(0, 0).ToArgb());
                Assert.Equal(Color.Blue.ToArgb(), saved.GetPixel(w - 1, 0).ToArgb());
                Assert.Equal(Color.Lime.ToArgb(), saved.GetPixel(0, h - 1).ToArgb());
                Assert.Equal(Color.Black.ToArgb(), saved.GetPixel(w - 1, h - 1).ToArgb());
            }, imageWidth, imageHeight, bitmap =>
            {
                bitmap.SetPixel(x, y, Color.Red);
                bitmap.SetPixel(x + w - 1, y, Color.Blue);
                bitmap.SetPixel(x, y + h - 1, Color.Lime);
                bitmap.SetPixel(x + w - 1, y + h - 1, Color.Black);
            });
        }

        [Fact]
        public void OpeningASmallerImageKeepsTheLastExplicitCropForTheNextLargeImage()
        {
            _settings.CropEnabled = true;
            WithEditor((window, _) =>
            {
                ((TextBox)window.FindName("CropXTextBox")).Text = "3500";
                ((TextBox)window.FindName("CropYTextBox")).Text = "1900";
                ((TextBox)window.FindName("CropWidthTextBox")).Text = "300";
                ((TextBox)window.FindName("CropHeightTextBox")).Text = "200";
                AssertCrop(window, 3500, 1900, 300, 200);
            }, 3840, 2160);
            WithEditor((window, _) => AssertCrop(window, 0, 0, 480, 240));
            WithEditor((window, _) => AssertCrop(window, 3500, 1900, 300, 200), 3840, 2160);
        }

        [Fact]
        public void ResetClearsTheOldCropAcrossImageSizes()
        {
            _settings.CropEnabled = true;
            _settings.CropWidth = 120;
            _settings.CropHeight = 150;
            WithEditor((window, _) =>
            {
                AssertCrop(window, 0, 0, 120, 150);
                ((Button)window.FindName("ResetCropButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                AssertCrop(window, 0, 0, 480, 240);
            });
            WithEditor((window, _) => AssertCrop(window, 0, 0, 800, 600), 800, 600);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ManualCrop_ClampsFieldsAndOnlyAppliesWhenEnabled(bool enabled)
        {
            WithEditor((window, editor) =>
            {
                var toggle = (CheckBox)window.FindName("CropEnableCheckBox");
                var canvas = (Canvas)window.FindName("CropCanvas");
                Assert.Equal(Visibility.Collapsed, canvas.Visibility);
                toggle.IsChecked = true;
                Assert.Equal(Visibility.Visible, canvas.Visibility);
                ((TextBox)window.FindName("CropXTextBox")).Text = "-8";
                ((TextBox)window.FindName("CropYTextBox")).Text = "250";
                ((TextBox)window.FindName("CropWidthTextBox")).Text = "120";
                ((TextBox)window.FindName("CropHeightTextBox")).Text = "999";
                AssertCrop(window, 0, 230, 120, 10);
                toggle.IsChecked = false;
                Assert.Equal(Visibility.Collapsed, canvas.Visibility);
                toggle.IsChecked = enabled;
                AssertCrop(window, 0, 230, 120, 10);
                if (enabled) ((TextBox)window.FindName("CropWidthTextBox")).Text = "99999999999999";
                Save(window);
                Assert.True(editor.Saved);
                AssertCrop(window, 0, 230, 120, 10);
                using var saved = new Bitmap(Output("SS_20261220_101112.png"));
                Assert.Equal(enabled ? 120 : 480, saved.Width);
                Assert.Equal(enabled ? 10 : 240, saved.Height);
            });
        }

        [Fact]
        public void CropCanvasStaysAlignedWithPreviewAndLeavesRoomForEditor()
        {
            _settings.CropEnabled = true;
            WithEditor((window, _) =>
            {
                var surface = (FrameworkElement)window.Content;
                var preview = (System.Windows.Controls.Image)window.FindName("PreviewImage");
                var canvas = (Canvas)window.FindName("CropCanvas");
                var frame = (System.Windows.Shapes.Rectangle)window.FindName("CropSelectionRect");
                var tabs = (TabControl)window.FindName("EditorTabs");
                tabs.SelectedIndex = 2;
                foreach (var size in new[] { new System.Windows.Size(1100, 650),
                    new System.Windows.Size(window.MinWidth, window.MinHeight) })
                {
                    surface.Measure(size);
                    surface.Arrange(new Rect(size));
                    surface.UpdateLayout();
                    Rect OnScreen(FrameworkElement control) => control.TransformToAncestor(surface)
                        .TransformBounds(new Rect(control.RenderSize));
                    Rect image = OnScreen(preview);
                    Rect tools = OnScreen(tabs);
                    Assert.True(image.Width > 0 && image.Right <= tools.Left);
                    Assert.Equal(image, OnScreen(canvas));
                    Assert.Equal(1.5, frame.StrokeThickness * image.Width / canvas.Width, 5);
                    Assert.True(tools.Right <= size.Width);
                }
            }, 1920, 1080);
        }

        [Fact]
        public void ChangingOnlyTheCropReusesThePlainPreview()
        {
            WithEditor((window, _) =>
            {
                var preview = (System.Windows.Controls.Image)window.FindName("PreviewImage");
                var original = preview.Source;
                Assert.NotNull(original);
                var toggle = (CheckBox)window.FindName("CropEnableCheckBox");
                toggle.IsChecked = true;
                Assert.Same(original, preview.Source);
                ((TextBox)window.FindName("CropWidthTextBox")).Text = "190";
                toggle.IsChecked = false;
                Assert.Same(original, preview.Source);
                var overlay = (CheckBox)window.FindName("OverlayEnableCheckBox");
                var redraw = (Button)window.FindName("UpdatePreviewButton");
                ((TextBox)window.FindName("OverlayTextBox")).Text = "test";
                overlay.IsChecked = true;
                redraw.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var captioned = preview.Source;
                Assert.NotSame(original, captioned);
                overlay.IsChecked = false;
                redraw.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.NotSame(captioned, preview.Source);
                var plain = preview.Source;
                toggle.IsChecked = true;
                Assert.Same(plain, preview.Source);
            });
        }

        [Fact]
        public void LongOverlayIsClippedToTheSameCropInPreviewAndOnDisk()
        {
            _settings.OverlayEnabled = true;
            _settings.OverlayText = "This caption is longer than the selected area";
            _settings.CropEnabled = true;
            _settings.CropX = 40;
            _settings.CropY = 50;
            _settings.CropWidth = 60;
            _settings.CropHeight = 20;
            WithEditor((window, editor) =>
            {
                var preview = (BitmapSource)((System.Windows.Controls.Image)window.FindName("PreviewImage")).Source;
                byte RedAt(int x, int y)
                {
                    var pixel = new byte[4];
                    preview.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
                    return pixel[2];
                }
                Assert.True(RedAt(50, 60) < 200);
                Assert.Equal(255, RedAt(100, 60));
                Assert.Equal(255, RedAt(50, 70));
                Save(window);
                Assert.True(editor.Saved);
                using var saved = new Bitmap(Output("SS_20261220_101112.png"));
                Assert.Equal(RedAt(50, 60), saved.GetPixel(10, 10).R);
                Assert.Equal(RedAt(99, 69), saved.GetPixel(59, 19).R);
            });
        }

        [Fact]
        public void SavingCroppedImageUsesTheNewTextRelativeToTheCrop()
        {
            _settings.CropEnabled = true;
            _settings.CropX = 150;
            _settings.CropY = 75;
            _settings.CropWidth = 190;
            _settings.CropHeight = 90;
            _settings.OverlayEnabled = true;
            WithEditor((window, editor) =>
            {
                ((TextBox)window.FindName("OverlayTextBox")).Text = "cropped";
                Save(window);

                Assert.True(editor.Saved);
                using var saved = new Bitmap(Output("SS_20261220_101112.png"));
                Assert.Equal(190, saved.Width);
                Assert.Equal(90, saved.Height);
                Assert.True(saved.GetPixel(10, 10).R < 200);
                Assert.Equal(Color.White.ToArgb(), saved.GetPixel(180, 80).ToArgb());
            });
        }

        [Fact]
        public void ClearingOverlayTextAndDisablingSystemInfoTakesEffectBeforeRedraw()
        {
            _settings.OverlayEnabled = true;
            _settings.OverlayText = "remove me";
            WithEditor((window, editor) =>
            {
                var system = (CheckBox)window.FindName("EmbedSysInfoCheckBox");
                system.IsChecked = true;
                system.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                system.IsChecked = false;
                system.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                ((TextBox)window.FindName("OverlayTextBox")).Clear();
                Save(window);

                Assert.True(editor.Saved);
                using var saved = new Bitmap(Output("SS_20261220_101112.png"));
                Assert.Equal(Color.White.ToArgb(), saved.GetPixel(10, 10).ToArgb());
                Assert.False(_settings.EmbedSysInfo);
                Assert.Equal("", _settings.OverlayText);
            });
        }

        [Fact]
        public void NameConflictShowsTheLatestOverlayEvenBeforeThePreviewTimerFires()
        {
            _settings.OverlayEnabled = true;
            _settings.OverlayText = "old text";
            WithEditor((window, editor) =>
            {
                var preview = (System.Windows.Controls.Image)window.FindName("PreviewImage");
                var original = preview.Source;
                File.WriteAllText(Output("SS_20261220_101112.png"), "do not replace");
                ((TextBox)window.FindName("OverlayTextBox")).Clear();
                Save(window);

                Assert.False(editor.Saved);
                Assert.NotSame(original, preview.Source);
                var pixel = new byte[4];
                ((BitmapSource)preview.Source).CopyPixels(new Int32Rect(10, 10, 1, 1), pixel, 4, 0);
                Assert.Equal(255, pixel[2]);
            });
        }

        [Fact]
        public void PreviewAutomaticallyRendersLatestTextAndPosition()
        {
            _settings.OverlayEnabled = true;
            WithEditor((window, editor) =>
            {
                var preview = (System.Windows.Controls.Image)window.FindName("PreviewImage");
                var original = preview.Source;
                var text = (TextBox)window.FindName("OverlayTextBox");
                text.Text = "initial";
                ((ComboBox)window.FindName("OverlayTextPositionComboBox")).SelectedIndex = 3;
                text.Text = "final";
                Assert.Same(original, preview.Source);

                WaitFor(() => preview.Source != original);
                Assert.NotSame(original, preview.Source);
                var pixel = new byte[4];
                ((BitmapSource)preview.Source).CopyPixels(new Int32Rect(470, 230, 1, 1), pixel, 4, 0);
                Assert.True(pixel[2] < 200);
                Assert.Equal("final", _settings.OverlayText);
                Assert.Equal("BottomRight", _settings.OverlayTextPosition);
            });
        }

        [Fact]
        public void ChangingFormatAndPrefixKeepsCaptureTimeAndRechecksTheDestination()
        {
            File.WriteAllText(Output("SS_20261220_101112.jpg"), "taken");
            WithEditor((window, editor) =>
            {
                var preview = (TextBlock)window.FindName("FileNamePreview");
                Assert.Equal("SS_20261220_101112.png", preview.Text);
                ((ComboBox)window.FindName("FormatComboBox")).SelectedIndex = 0;
                Assert.Equal("SS_20261220_101112_02.jpg", preview.Text);
                ((TextBox)window.FindName("PrefixTextBox")).Text = "修正";
                ((ComboBox)window.FindName("DigitsComboBox")).SelectedIndex = 6;
                Assert.Equal("修正_20261220_101112.jpg", preview.Text);
                Save(window);
                Assert.True(editor.Saved);
                Assert.True(File.Exists(Output(preview.Text)));
            });
        }

        [Theory]
        [InlineData("png")]
        [InlineData("jpg")]
        public void Save_FileAppearedAfterPreviewRequiresSecondSave(string format)
        {
            _session.LastFormat = format;
            WithEditor((window, editor) =>
            {
                var preview = (TextBlock)window.FindName("FileNamePreview");
                var message = (TextBlock)window.FindName("NameConflictMessage");
                string original = Output(preview.Text);
                File.WriteAllText(original, "from another program");
                ((TabControl)window.FindName("EditorTabs")).SelectedIndex = 1;
                Save(window);

                Assert.False(editor.Saved);
                Assert.Equal(0, ((TabControl)window.FindName("EditorTabs")).SelectedIndex);
                Assert.Equal(Visibility.Visible, message.Visibility);
                Assert.Equal("SS_20261220_101112_02." + format, preview.Text);
                Assert.False(File.Exists(Output(preview.Text)));

                Save(window);
                Assert.True(editor.Saved);
                Assert.True(File.Exists(Output(preview.Text)));
                Assert.Equal("from another program", File.ReadAllText(original));
            });
        }

        [Theory]
        [InlineData("png")]
        [InlineData("jpg")]
        public void ManuallyEnteredDuplicateNumberShowsNextFreeNumberAndAllowsEditing(string format)
        {
            _session.LastPrefix = "手順";
            _session.LastFormat = format;
            File.WriteAllText(Output("手順_007." + format), "original");
            Directory.CreateDirectory(Output("手順_008." + format));

            WithEditor((window, editor) =>
            {
                var sequence = (TextBox)window.FindName("SequenceTextBox");
                var preview = (TextBlock)window.FindName("FileNamePreview");
                var message = (TextBlock)window.FindName("NameConflictMessage");
                sequence.Text = "007";
                Assert.Equal("手順_007." + format, preview.Text);
                Save(window);

                Assert.False(editor.Saved);
                Assert.Equal("009", sequence.Text);
                Assert.Equal("手順_009." + format, preview.Text);
                Assert.Equal(Visibility.Visible, message.Visibility);
                Assert.False(File.Exists(Output(preview.Text)));

                sequence.Text = "012";
                Assert.Equal(Visibility.Collapsed, message.Visibility);
                Save(window);
                Assert.True(editor.Saved);
                Assert.True(File.Exists(Output("手順_012." + format)));
                Assert.Equal("original", File.ReadAllText(Output("手順_007." + format)));
            });
        }
    }
}
