using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using PowerShot.App;
using PowerShot.Controllers;
using PowerShot.Models;
using PowerShot.Utils;
using Xunit;

namespace PowerShot.Tests
{
    public partial class SaveWindowTests
    {
        private static byte[] CreateImageFile(string path, ImageFormat format)
        {
            using var image = new Bitmap(160, 100, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(image)) g.Clear(Color.CornflowerBlue);
            if (format.Equals(ImageFormat.Png)) image.SetPixel(140, 80, Color.FromArgb(100, 20, 60, 90));
            image.Save(path, format);
            return File.ReadAllBytes(path);
        }

        [Theory]
        [InlineData("png", "png")]
        [InlineData("JPG", "jpg")]
        [InlineData("jpeg", "jpg")]
        public void SavedImageTrayOpensAnUnlockedImageAndSavesAnEditedSibling(string ext, string outputExt)
        {
            string sub = Directory.CreateDirectory(Output("手順 #1")).FullName;
            string source = Path.Combine(sub, "説明.%20." + ext);
            byte[] original = CreateImageFile(source, ext == "png" ? ImageFormat.Png : ImageFormat.Jpeg);
            _session.LastPrefix = "通常";
            _session.LastSequenceDigits = 5;
            _session.LastFormat = outputExt == "jpg" ? "png" : "jpg";
            _settings.CropEnabled = _settings.OverlayEnabled = _settings.EmbedSysInfo = true;
            _settings.CropX = 50;
            _settings.CropWidth = _settings.CropHeight = 30;
            _settings.OverlayText = "前回の文字";
            string config = Path.Combine(_root.FullName, "settings.json");
            Assert.Null(SettingsManager.Save(config, _settings));
            var configBefore = File.ReadAllBytes(config);

            WpfTest.Run(() =>
            {
                Window window = null;
                Bitmap raw = null;
                MainWindowController editor = null;
                string input = null, initial = null;
                int picks = 0, writes = 0;
                using var watcher = EditorWatcher(() => 50, (w, image, at, file) =>
                {
                    window = w;
                    input = file.FullPath;
                    raw = image;
                    editor = new MainWindowController(w, image, _root.FullName, _settings, _session,
                        at, _ => writes++, file);
                });
                using var tray = new TrayIcon(watcher, () => null, _ => { }, () => { }, folder =>
                {
                    initial = folder;
                    picks++;
                    return source;
                });
                var menu = tray.Notification.ContextMenuStrip;
                menu.Items["ToggleMonitoring"].PerformClick();
                menu.Items["OpenImage"].PerformClick();
                try
                {
                    Assert.True(watcher.IsEditing && watcher.IsPaused);
                    Assert.Equal(source, input);
                    Assert.Equal(_settings.SaveFolder, initial);
                    Assert.Equal(source, ((TextBlock)window.FindName("EditSource")).ToolTip);
                    Assert.Contains(Path.GetFileName(source), window.Title);
                    Assert.Contains("別名", ((Button)window.FindName("SaveButton")).Content.ToString());
                    Assert.Equal(Visibility.Collapsed, ((Button)window.FindName("SettingsToolButton")).Visibility);
                    Assert.Equal(sub, ((TextBlock)window.FindName("PathDisplay")).ToolTip);
                    Assert.False(((CheckBox)window.FindName("CropEnableCheckBox")).IsChecked);
                    Assert.False(((CheckBox)window.FindName("OverlayEnableCheckBox")).IsChecked);
                    Assert.Equal("", ((TextBox)window.FindName("OverlayTextBox")).Text);
                    AssertCrop(window, 0, 0, 160, 100);
                    using (File.Open(source, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                    menu.Items["OpenImage"].PerformClick();
                    Assert.Equal(1, picks);
                    var preview = (TextBlock)window.FindName("FileNamePreview");
                    string name = "説明.%20_編集_001." + outputExt;
                    Assert.Equal(name, preview.Text);
                    ((ListView)window.FindName("ExplorerListView")).SelectedIndex = 0;
                    Assert.Equal(name, preview.Text);
                    Assert.False(((Button)window.FindName("DeleteButton")).IsEnabled);

                    SelectTool(window, "RedactTool");
                    Draw(editor, 12, 12, 70, 60);
                    Save(window);
                    Assert.True(editor.Saved);
                    Assert.False(watcher.IsEditing);
                    Assert.True(watcher.IsPaused);
                    Assert.Throws<ArgumentException>(() => raw.Width);
                    Assert.Equal(0, writes);
                    using var saved = new Bitmap(Path.Combine(sub, name));
                    Assert.Equal(new System.Drawing.Size(160, 100), saved.Size);
                    Assert.Equal(Color.Black.ToArgb(), saved.GetPixel(32, 32).ToArgb());
                    if (outputExt == "png")
                    {
                        Assert.Equal(Color.FromArgb(100, 20, 60, 90).ToArgb(), saved.GetPixel(140, 80).ToArgb());
                        Assert.Equal(Color.CornflowerBlue.ToArgb(), saved.GetPixel(2, 2).ToArgb());
                    }
                    else Assert.Equal(ImageFormat.Jpeg.Guid, saved.RawFormat.Guid);
                }
                finally { if (watcher.IsEditing) window?.Close(); }
            });
            Assert.Equal(original, File.ReadAllBytes(source));
            Assert.Equal(2, Directory.GetFiles(sub).Length);
            Assert.Equal(configBefore, File.ReadAllBytes(config));
            Assert.Equal("通常", _session.LastPrefix);
            Assert.Equal(5, _session.LastSequenceDigits);
            Assert.Equal(outputExt == "jpg" ? "png" : "jpg", _session.LastFormat);
            Assert.Equal("", _session.LastDirectory);
        }

        [Fact]
        public void SavedImageCopyUsesOnlyThisEditAndTheNextCaptureKeepsItsSettings()
        {
            string outside = _root.CreateSubdirectory("保存 先の外").FullName;
            string source = Path.Combine(outside, "説明.png");
            var original = CreateImageFile(source, ImageFormat.Png);
            _session.LastDirectory = Directory.CreateDirectory(Output("通常")).FullName;
            _session.LastPrefix = "通常";
            _session.LastSequenceDigits = 4;
            _settings.CropEnabled = _settings.OverlayEnabled = true;
            _settings.CropX = 5;
            _settings.CropWidth = _settings.CropHeight = 40;
            _settings.OverlayText = "通常の文字";
            File.WriteAllText(Output("説明_編集_003.png"), "existing");
            WpfTest.Run(() =>
            {
                uint sequence = 70;
                Window active = null;
                MainWindowController editor = null;
                BitmapSource copied = null;
                using var watcher = EditorWatcher(() => sequence, (w, image, at, path) =>
                {
                    active = w;
                    editor = new MainWindowController(w, image, _root.FullName, _settings, _session, at, data =>
                    {
                        copied = (BitmapSource)data.GetData(DataFormats.Bitmap);
                        sequence++;
                    }, path);
                });
                watcher.OpenSavedImage(_ => source);
                try
                {
                    Assert.Equal(_settings.SaveFolder, ((TextBlock)active.FindName("PathDisplay")).ToolTip);
                    var name = (TextBlock)active.FindName("FileNamePreview");
                    Assert.Equal("説明_編集_004.png", name.Text);
                    ((CheckBox)active.FindName("CropEnableCheckBox")).IsChecked = true;
                    ((TextBox)active.FindName("CropWidthTextBox")).Text = "120";
                    ((TextBox)active.FindName("CropHeightTextBox")).Text = "75";
                    ((TextBox)active.FindName("CropXTextBox")).Text = "10";
                    ((TextBox)active.FindName("CropYTextBox")).Text = "10";
                    ((TextBox)active.FindName("OverlayTextBox")).Text = "再編集だけの文字";
                    SelectTool(active, "ArrowTool");
                    Draw(editor, 25, 60, 110, 60);
                    Copy(active);
                    Assert.Equal(71u, sequence);
                    Assert.Equal(120, copied.PixelWidth);
                    Assert.Equal(75, copied.PixelHeight);
                    AssertRed(At(copied, 60, 50));
                    Assert.Equal("説明_編集_004.png", name.Text);
                    Assert.False(editor.Saved);
                    Assert.True(watcher.IsEditing);
                }
                finally { active.Close(); }

                Assert.Equal(original, File.ReadAllBytes(source));
                Assert.Single(Directory.GetFiles(outside));
                Assert.Equal("existing", File.ReadAllText(Assert.Single(Directory.GetFiles(_settings.SaveFolder))));
                Assert.False(File.Exists(Path.Combine(_root.FullName, "settings.json")));
                Assert.Null(watcher.ReadNewImage(sequence, () => throw new Exception("Reopened our copy")));
                watcher.CaptureActiveMonitor(MonitorImage);
                try
                {
                    Assert.Equal(Visibility.Collapsed, ((TextBlock)active.FindName("EditSource")).Visibility);
                    Assert.Equal(Visibility.Visible, ((Button)active.FindName("SettingsToolButton")).Visibility);
                    Assert.Equal(Output("通常"), ((TextBlock)active.FindName("PathDisplay")).ToolTip);
                    Assert.Equal("通常_0001.png", ((TextBlock)active.FindName("FileNamePreview")).Text);
                    Assert.True(((CheckBox)active.FindName("OverlayEnableCheckBox")).IsChecked);
                    Assert.Equal("通常の文字", ((TextBox)active.FindName("OverlayTextBox")).Text);
                    AssertCrop(active, 5, 0, 40, 40);
                }
                finally { active.Close(); }
            });
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SavedImageReservesTheSourcePathEvenAfterAnExternalRename(bool rename)
        {
            string source = Output("手順_001.png");
            var original = CreateImageFile(source, ImageFormat.Png);
            WpfTest.Run(() =>
            {
                Window active = null;
                MainWindowController editor = null;
                using var watcher = EditorWatcher(() => 11, (w, image, at, path) =>
                {
                    active = w;
                    editor = new MainWindowController(w, image, _root.FullName, _settings, _session, at,
                        null, path);
                });
                watcher.OpenSavedImage(_ => source);
                try
                {
                    if (rename) File.Move(source, Output("移動.png"));
                    ((TextBox)active.FindName("PrefixTextBox")).Text = "手順";
                    ((TextBox)active.FindName("SequenceTextBox")).Text = "001";
                    var preview = (TextBlock)active.FindName("FileNamePreview");
                    Assert.Equal("手順_001.png", preview.Text);
                    Save(active);
                    Assert.False(editor.Saved);
                    var warning = (TextBlock)active.FindName("NameConflictMessage");
                    Assert.Equal(Visibility.Visible, warning.Visibility);
                    Assert.Contains("元画像", warning.Text);
                    Assert.Equal("手順_002.png", preview.Text);
                    Assert.Equal(!rename, File.Exists(source));
                    File.WriteAllText(Output("手順_002.png"), "other app");
                    Save(active);
                    Assert.False(editor.Saved);
                    Assert.Equal("手順_003.png", preview.Text);
                    Assert.Contains("同名", warning.Text);
                    Save(active);
                    Assert.True(editor.Saved);
                }
                finally { if (watcher.IsEditing) active.Close(); }
            });
            Assert.Equal(original, File.ReadAllBytes(rename ? Output("移動.png") : source));
            Assert.Equal("other app", File.ReadAllText(Output("手順_002.png")));
            Assert.True(File.Exists(Output("手順_003.png")));
        }

        [Fact]
        public void SavedImageProtectsItsParentFolderInMixedSelections()
        {
            var dir = Directory.CreateDirectory(Output("原本")).FullName;
            var source = Path.Combine(dir, "説明.png");
            CreateImageFile(source, ImageFormat.Png);
            Directory.CreateDirectory(Output("原"));
            WpfTest.Run(() =>
            {
                Window active = null;
                using var watcher = EditorWatcher(() => 10, (w, image, at, path) =>
                {
                    active = w;
                    new MainWindowController(w, image, _root.FullName, _settings, _session, at, null, path);
                });
                watcher.OpenSavedImage(_ => source);
                try
                {
                    ((Button)active.FindName("BackButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var list = (ListView)active.FindName("ExplorerListView");
                    var delete = (Button)active.FindName("DeleteButton");
                    list.SelectedItem = list.Items.Cast<ExplorerItem>().Single(i => i.Name == "原");
                    Assert.True(delete.IsEnabled);
                    list.SelectAll();
                    Assert.Equal(2, list.SelectedItems.Count);
                    Assert.False(delete.IsEnabled);
                    Assert.Equal("説明_編集_001.png", ((TextBlock)active.FindName("FileNamePreview")).Text);
                }
                finally { active.Close(); }
            });
            Assert.True(File.Exists(source));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SavedImageProtectsRenamedFilesAndAncestors(bool beforeWindow)
        {
            var parent = Directory.CreateDirectory(Output("原本")).FullName;
            var child = Directory.CreateDirectory(Path.Combine(parent, "資料")).FullName;
            var original = Path.Combine(child, "説明.png");
            var renamed = Path.Combine(child, "変更後.png");
            var bytes = CreateImageFile(original, ImageFormat.Png);
            File.WriteAllText(Path.Combine(child, "別の項目.txt"), "other");
            WpfTest.Run(() =>
            {
                Window active = null;
                using var watcher = EditorWatcher(() => 20, (w, image, at, path) =>
                {
                    if (beforeWindow) File.Move(original, renamed);
                    active = w;
                    new MainWindowController(w, image, _root.FullName, _settings, _session, at, null, path);
                });
                watcher.OpenSavedImage(_ => original);
                try
                {
                    var list = (ListView)active.FindName("ExplorerListView");
                    var delete = (Button)active.FindName("DeleteButton");
                    void Select(string name)
                    {
                        WaitFor(() => list.Items.Cast<ExplorerItem>().Any(i => i.Name == name));
                        list.SelectedItem = list.Items.Cast<ExplorerItem>().Single(i => i.Name == name);
                    }
                    if (!beforeWindow) File.Move(original, renamed);
                    Select("変更後.png");
                    Assert.False(delete.IsEnabled);
                    RefreshList(active);
                    Assert.NotNull(list.SelectedItem);
                    Assert.False(delete.IsEnabled);
                    Select("別の項目.txt");
                    Assert.True(delete.IsEnabled);
                    list.SelectAll();
                    Assert.False(delete.IsEnabled);

                    var back = (Button)active.FindName("BackButton");
                    back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Directory.Move(child, Path.Combine(parent, "資料2"));
                    Select("資料2");
                    Assert.False(delete.IsEnabled);
                    back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Directory.Move(parent, Output("改名"));
                    Select("改名");
                    Assert.False(delete.IsEnabled);
                }
                finally { active.Close(); }
            });
            Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(Output("改名"), "資料2", "変更後.png")));
        }

        [Theory]
        [InlineData("SS_20261225_154220", "png", 3)]
        [InlineData("先頭の長い名前の確認用", "jpg", 3)]
        [InlineData("画像ABC😀名前を確認する", "png", 4)]
        public void SavedImageFitsTheSuggestedCopyIntoALegacyPath(string stem, string format, int digits)
        {
            string name = stem + "." + format;
            var dir = Directory.CreateDirectory(Output(new string('d', 259 - _settings.SaveFolder.Length - name.Length - 2))).FullName;
            string path = Path.Combine(dir, name);
            Assert.Equal(259, path.Length);
            var original = CreateImageFile(path, format == "jpg" ? ImageFormat.Jpeg : ImageFormat.Png);
            WpfTest.Run(() =>
            {
                Window active = null;
                MainWindowController editor = null;
                using var watcher = EditorWatcher(() => 5, (w, image, at, file) =>
                {
                    active = w;
                    editor = new MainWindowController(w, image, _root.FullName, _settings, _session, at, null, file);
                });
                watcher.OpenSavedImage(_ => path);
                try
                {
                    var preview = (TextBlock)active.FindName("FileNamePreview");
                    var prefix = (TextBox)active.FindName("PrefixTextBox");
                    ((ComboBox)active.FindName("DigitsComboBox")).SelectedIndex = digits - 1;
                    string first = Path.Combine(dir, preview.Text);
                    Assert.True(first.Length <= 259, first);
                    Assert.EndsWith("_編集", prefix.Text);
                    Assert.EndsWith("_" + 1.ToString("D" + digits) + "." + format, first);
                    Assert.StartsWith(prefix.Text[..^3], stem, StringComparison.Ordinal);
                    Assert.Equal(first, System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(first)));

                    File.WriteAllText(first, "other app");
                    Save(active);
                    Assert.False(editor.Saved);
                    string next = Path.Combine(dir, preview.Text);
                    Assert.True(next.Length <= 259);
                    Assert.EndsWith("_" + 2.ToString("D" + digits) + "." + format, next);
                    Save(active);
                    Assert.True(editor.Saved);
                    Assert.True(File.Exists(next));
                    Assert.Equal("other app", File.ReadAllText(first));
                }
                finally { if (watcher.IsEditing) active.Close(); }
            });
            Assert.Equal(original, File.ReadAllBytes(path));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SavedImageFitsAGrowingSequenceOrTimestampConflict(bool timestamp)
        {
            string name = new string('A', 28) + ".png";
            var dir = Directory.CreateDirectory(Output(new string('d', 259 - _settings.SaveFolder.Length - name.Length - 2))).FullName;
            string source = Path.Combine(dir, name);
            var bytes = CreateImageFile(source, ImageFormat.Png);
            WpfTest.Run(() =>
            {
                Window active = null;
                MainWindowController editor = null;
                using var watcher = EditorWatcher(() => 10, (w, image, at, file) =>
                {
                    active = w;
                    editor = new MainWindowController(w, image, _root.FullName, _settings, _session, at, null, file);
                });
                watcher.OpenSavedImage(_ => source);
                try
                {
                    var preview = (TextBlock)active.FindName("FileNamePreview");
                    var prefix = (TextBox)active.FindName("PrefixTextBox");
                    if (timestamp) ((ComboBox)active.FindName("DigitsComboBox")).SelectedIndex = 6;
                    Assert.Equal(259, Path.Combine(dir, preview.Text).Length);
                    string existing = Path.Combine(dir, timestamp ? preview.Text : prefix.Text + "_999.png");
                    File.WriteAllText(existing, "other");
                    RefreshList(active);
                    string next = Path.Combine(dir, preview.Text);
                    Assert.True(next.Length <= 259, next);
                    Assert.StartsWith(prefix.Text + "_", preview.Text, StringComparison.Ordinal);
                    Assert.EndsWith(timestamp ? "_02.png" : "_001.png", preview.Text);
                    Save(active);
                    Assert.True(editor.Saved);
                    Assert.True(File.Exists(next));
                    Assert.Equal("other", File.ReadAllText(existing));
                }
                finally { if (watcher.IsEditing) active.Close(); }
            });
            Assert.Equal(bytes, File.ReadAllBytes(source));
        }

        [Fact]
        public void SavedImageRefitsOnlyTheAutomaticPrefixWhenChangingFolders()
        {
            string dir = Directory.CreateDirectory(Output(new string('d', 247 - _settings.SaveFolder.Length - 1))).FullName;
            var source = Path.Combine(dir, "長い画面名01.png");
            var bytes = CreateImageFile(source, ImageFormat.Png);
            WpfTest.Run(() =>
            {
                Window active = null;
                MainWindowController editor = null;
                using var watcher = EditorWatcher(() => 10, (w, image, at, file) =>
                {
                    active = w;
                    editor = new MainWindowController(w, image, _root.FullName, _settings, _session, at, null, file);
                });
                watcher.OpenSavedImage(_ => source);
                try
                {
                    var preview = (TextBlock)active.FindName("FileNamePreview");
                    var prefix = (TextBox)active.FindName("PrefixTextBox");
                    Assert.Equal("編集_001.png", preview.Text);
                    var back = (Button)active.FindName("BackButton");
                    back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal("長い画面名01_編集_001.png", preview.Text);
                    prefix.Text = "自分で決めた名前";
                    var list = (ListView)active.FindName("ExplorerListView");
                var row = ExplorerRow(active, Path.GetFileName(dir));
                DoubleClick(list, row);
                Assert.Equal(dir, ((TextBlock)active.FindName("PathDisplay")).ToolTip);
                    RefreshList(active);
                    Assert.Equal("自分で決めた名前_001.png", preview.Text);
                }
                finally { active.Close(); }
            });
            Assert.Equal(bytes, File.ReadAllBytes(source));
        }

        [Fact]
        public void SavedImageDecodesAnIndexedPngBeforeDrawingAndDoesNotCacheItsPath()
        {
            string file = Output("配色.PNG");
            using (var indexed = new Bitmap(90, 60, PixelFormat.Format8bppIndexed))
            {
                var palette = indexed.Palette;
                palette.Entries[0] = Color.Gold;
                indexed.Palette = palette;
                indexed.Save(file, ImageFormat.Png);
            }
            WpfTest.Run(() =>
            {
                Window active = null;
                MainWindowController editor = null;
                using var watcher = EditorWatcher(() => 4, (w, image, at, path) =>
                {
                    active = w;
                    editor = new MainWindowController(w, image, _root.FullName, _settings, _session, at, null, path);
                });
                watcher.OpenSavedImage(_ => file);
                try
                {
                    CreateImageFile(file, ImageFormat.Png);
                    SelectTool(active, "RedactTool");
                    Draw(editor, 12, 12, 52, 48);
                    Save(active);
                    using var saved = new Bitmap(Output("配色_編集_001.png"));
                    Assert.Equal(Color.Black.ToArgb(), saved.GetPixel(20, 20).ToArgb());
                    Assert.Equal(Color.Gold.ToArgb(), saved.GetPixel(72, 40).ToArgb());
                }
                finally { if (watcher.IsEditing) active.Close(); }
                watcher.OpenSavedImage(_ => file);
                try { Assert.Equal(Color.CornflowerBlue.ToArgb(), At(Preview(active), 20, 20).ToArgb()); }
                finally { active.Close(); }
            });
        }

        [Fact]
        public void SavedImagePickerRejectsReentryAndRecoversFromCancelOrReadFailure()
        {
            string source = Output("試験.png");
            string other = Output("別形式.gif");
            File.WriteAllText(source, "not an image");
            CreateImageFile(other, ImageFormat.Gif);
            WpfTest.Run(() =>
            {
                uint sequence = 4;
                int opened = 0;
                Window active = null;
                using var watcher = EditorWatcher(() => sequence, (w, image, at, path) =>
                {
                    opened++;
                    active = w;
                });
                watcher.OpenSavedImage(_ =>
                {
                    Assert.True(watcher.IsEditing);
                    watcher.OpenSavedImage(_ => throw new Exception("Nested picker"));
                    watcher.CaptureActiveMonitor(() => throw new Exception("Capture while choosing"));
                    Assert.Null(watcher.ReadNewImage(++sequence, () => throw new Exception("Clipboard while choosing")));
                    return null;
                });
                Assert.False(watcher.IsEditing);
                Assert.Null(watcher.ReadNewImage(sequence, () => throw new Exception("Queued clipboard")));
                Assert.Throws<FileNotFoundException>(() => watcher.OpenSavedImage(_ => Output("missing.png")));
                Assert.Throws<NotSupportedException>(() => watcher.OpenSavedImage(_ => other));
                Assert.Throws<InvalidDataException>(() => watcher.OpenSavedImage(_ => source));
                File.Copy(other, source, true);
                Assert.Throws<InvalidDataException>(() => watcher.OpenSavedImage(_ => source));
                using (File.Open(source, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    Assert.Throws<IOException>(() => watcher.OpenSavedImage(_ => source));
                Assert.False(watcher.IsEditing);
                Assert.Equal(0, opened);

                CreateImageFile(source, ImageFormat.Png);
                watcher.OpenSavedImage(_ => source);
                try
                {
                    watcher.OpenSavedImage(_ => throw new Exception("Replace open file"));
                    watcher.CaptureActiveMonitor(() => throw new Exception("Replace by capture"));
                    Assert.Null(watcher.ReadNewImage(++sequence, () => throw new Exception("Replace by copy")));
                    Assert.Equal(1, opened);
                }
                finally { active?.Close(); }
                Assert.False(watcher.IsEditing);
                watcher.CaptureActiveMonitor(MonitorImage);
                try
                {
                    watcher.OpenSavedImage(_ => throw new Exception("Replace open capture"));
                    Assert.Equal(2, opened);
                }
                finally { active?.Close(); }
            });
        }
    }
}
