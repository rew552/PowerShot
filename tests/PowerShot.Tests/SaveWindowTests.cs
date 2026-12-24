using System.Drawing;
using System.IO;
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
    public class SaveWindowTests : IDisposable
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

        private void WithEditor(Action<Window, MainWindowController> check)
        {
            WpfTest.Run(() =>
            {
                using var capture = new Bitmap(480, 240);
                using (var graphics = Graphics.FromImage(capture)) graphics.Clear(Color.White);
                var window = XamlLoader.LoadWindow(AppContext.BaseDirectory, "MainWindow");
                var editor = new MainWindowController(window, capture, _root.FullName, _settings, _session, CapturedAt);
                try { check(window, editor); }
                finally { if (!editor.Saved) window.Close(); }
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

                var frame = new DispatcherFrame();
                var timeout = DateTime.UtcNow.AddSeconds(3);
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
                timer.Tick += (_, _) =>
                {
                    if (preview.Source != original || DateTime.UtcNow >= timeout) frame.Continue = false;
                };
                timer.Start();
                try { Dispatcher.PushFrame(frame); }
                finally { timer.Stop(); }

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
