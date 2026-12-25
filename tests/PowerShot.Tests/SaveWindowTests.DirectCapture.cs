using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using PowerShot.App;
using PowerShot.Controllers;
using PowerShot.Models;
using Xunit;

namespace PowerShot.Tests
{
    public partial class SaveWindowTests
    {
        private ClipboardWatcher EditorWatcher(Func<uint> sequence, Action<Window, Bitmap, DateTime, SavedImageSource> open)
        {
            var views = _root.CreateSubdirectory("Views");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Views", "MainWindow.xaml"),
                Path.Combine(views.FullName, "MainWindow.xaml"));
            return new ClipboardWatcher(_root.FullName, _settings, _session, sequence, open);
        }

        private ClipboardWatcher CaptureWatcher(Func<uint> sequence, Action<Window, Bitmap, DateTime> open)
        {
            return EditorWatcher(sequence, (window, image, at, source) =>
            {
                Assert.Null(source);
                open(window, image, at);
            });
        }

        private static Bitmap MonitorImage()
        {
            var image = new Bitmap(160, 100, PixelFormat.Format32bppRgb);
            using var graphics = Graphics.FromImage(image);
            graphics.Clear(Color.CornflowerBlue);
            return image;
        }

        [Theory]
        [InlineData("png")]
        [InlineData("jpg")]
        [InlineData(null)]
        public void DirectCaptureKeepsTheOriginalUntilSaveOrCancelWithoutCopying(string format)
        {
            bool save = format != null;
            _session.LastFormat = format ?? "png";
            _session.LastPrefix = "手順";
            WpfTest.Run(() =>
            {
                var clipboard = new DataObject();
                clipboard.SetText("コピー済みの文章");
                int writes = 0;
                Window window = null;
                MainWindowController editor = null;
                using var image = MonitorImage();
                using var watcher = CaptureWatcher(() => 12, (w, bitmap, at) =>
                {
                    window = w;
                    Assert.Same(image, bitmap);
                    editor = new MainWindowController(w, bitmap, _root.FullName, _settings, _session, at,
                        data => { writes++; clipboard = (DataObject)data; });
                });

                watcher.CaptureActiveMonitor(() => image);
                try
                {
                    Assert.True(watcher.IsEditing);
                    Assert.Equal(Color.CornflowerBlue.ToArgb(), At(Preview(window), 2, 2).ToArgb());
                    SelectTool(window, "RedactTool");
                    Draw(editor, 12, 15, 65, 60);
                    Assert.Equal(Color.CornflowerBlue.ToArgb(), image.GetPixel(20, 20).ToArgb());
                    if (save) Save(window);
                    else window.Close();

                    Assert.False(watcher.IsEditing);
                    Assert.Equal(save, editor.Saved);
                    Assert.Throws<ArgumentException>(() => image.Width);
                    Assert.Equal(0, writes);
                    Assert.Equal("コピー済みの文章", clipboard.GetText());
                    var files = Directory.GetFiles(_settings.SaveFolder);
                    if (save)
                    {
                        Assert.Equal(Output("手順_001." + format), Assert.Single(files));
                        using var saved = new Bitmap(files[0]);
                        Assert.Equal(new System.Drawing.Size(160, 100), saved.Size);
                        Assert.Equal(Color.Black.ToArgb(), saved.GetPixel(32, 32).ToArgb());
                        var outside = saved.GetPixel(100, 80);
                        Assert.Equal(255, outside.A);
                        int tolerance = format == "jpg" ? 3 : 0;
                        Assert.InRange(Math.Abs(outside.R - Color.CornflowerBlue.R), 0, tolerance);
                        Assert.InRange(Math.Abs(outside.G - Color.CornflowerBlue.G), 0, tolerance);
                        Assert.InRange(Math.Abs(outside.B - Color.CornflowerBlue.B), 0, tolerance);
                    }
                    else Assert.Empty(files);
                }
                finally { if (watcher.IsEditing) window?.Close(); }
            });
        }

        [Fact]
        public void DirectCaptureIgnoresHotkeysWhilePausedOrEditing()
        {
            WpfTest.Run(() =>
            {
                Window active = null;
                int captures = 0;
                using var watcher = CaptureWatcher(() => 30, (w, image, at) => active = w);
                Bitmap Capture() { captures++; return MonitorImage(); }
                watcher.SetPaused(true);
                watcher.CaptureActiveMonitor(Capture);
                Assert.Equal(0, captures);
                watcher.SetPaused(false);
                watcher.CaptureActiveMonitor(Capture);
                try
                {
                    Assert.True(watcher.IsEditing);
                    watcher.CaptureActiveMonitor(Capture);
                    watcher.SetPaused(true);
                    watcher.SetPaused(false);
                    watcher.CaptureActiveMonitor(Capture);
                    Assert.Equal(1, captures);
                }
                finally { active?.Close(); }
                watcher.CaptureActiveMonitor(Capture);
                active?.Close();
                Assert.Equal(2, captures);
                Assert.False(watcher.IsEditing);
            });
        }

        [Fact]
        public void DirectCaptureReleasesTheImageEvenWhenTheWindowCannotBeLoaded()
        {
            WpfTest.Run(() =>
            {
                using var watcher = new ClipboardWatcher(_root.FullName, _settings, _session, () => 0);
                using var image = MonitorImage();
                Assert.Throws<FileNotFoundException>(() => watcher.CaptureActiveMonitor(() => image));
                Assert.False(watcher.IsEditing);
                Assert.Throws<ArgumentException>(() => image.Width);
                Assert.Empty(Directory.GetFiles(_settings.SaveFolder));
            });
        }

        [Fact]
        public void DirectCaptureReleasesTheBitmapAndCanRetryAfterDisplayFailure()
        {
            WpfTest.Run(() =>
            {
                int opened = 0;
                using var watcher = CaptureWatcher(() => 15, (w, image, at) =>
                {
                    if (++opened == 1) throw new InvalidOperationException("Display failed");
                    w.Close();
                });
                Assert.Throws<IOException>(() => watcher.CaptureActiveMonitor(() => throw new IOException()));
                Assert.False(watcher.IsEditing);
                Assert.Equal(0, opened);
                using var first = MonitorImage();
                Assert.Throws<InvalidOperationException>(() => watcher.CaptureActiveMonitor(() => first));
                Assert.False(watcher.IsEditing);
                Assert.Throws<ArgumentException>(() => first.Width);
                watcher.CaptureActiveMonitor(MonitorImage);
                Assert.Equal(2, opened);
                Assert.False(watcher.IsEditing);
            });
        }

        [Fact]
        public void DirectCaptureOnlyCopiesEditedPixelsOnRequestAndSkipsTheQueuedNotification()
        {
            WpfTest.Run(() =>
            {
                uint sequence = 14;
                Window window = null;
                MainWindowController editor = null;
                BitmapSource bitmap = null, png = null;
                int writes = 0;
                using var watcher = CaptureWatcher(() => sequence, (w, image, at) =>
                {
                    window = w;
                    editor = new MainWindowController(w, image, _root.FullName, _settings, _session, at, data =>
                    {
                        writes++;
                        sequence++;
                        bitmap = (BitmapSource)data.GetData(DataFormats.Bitmap);
                        png = BitmapFrame.Create((Stream)data.GetData("PNG", false),
                            BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    });
                });

                watcher.CaptureActiveMonitor(MonitorImage);
                try
                {
                    SelectTool(window, "RedactTool");
                    Draw(editor, 10, 10, 60, 60);
                    Assert.Equal(0, writes);
                    Copy(window);
                    Assert.Equal(1, writes);
                    Assert.Equal(Color.Black.ToArgb(), At(bitmap, 20, 20).ToArgb());
                    Assert.Equal(Color.CornflowerBlue.ToArgb(), At(bitmap, 80, 80).ToArgb());
                    Assert.Equal(Pixels(bitmap), Pixels(png));
                    Assert.True(watcher.IsEditing);
                    Assert.Null(watcher.ReadNewImage(sequence, () => throw new Exception("Read while editing")));
                }
                finally { window?.Close(); }

                Assert.Equal(1, writes);
                Assert.Empty(Directory.GetFiles(_settings.SaveFolder));
                Assert.Null(watcher.ReadNewImage(sequence, () => throw new Exception("Reopened our copy")));
                var next = new DataObject();
                next.SetImage(bitmap);
                Assert.NotNull(watcher.ReadNewImage(++sequence, () => next));
            });
        }
    }
}
