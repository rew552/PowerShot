using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PowerShot.App;
using PowerShot.Models;
using Xunit;

namespace PowerShot.Tests
{
    public class ClipboardWatcherTests : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("PowerShot_");
        public void Dispose() => _root.Delete(true);

        private ClipboardWatcher CreateWatcher()
        {
            return new ClipboardWatcher(Path.Combine(_root.FullName, "src"), AppSettings.Default(), new SessionState());
        }

        // Use WPF data objects without reading or replacing the user's clipboard.
        private static DataObject Image(int size = 32)
        {
            var data = new DataObject();
            data.SetImage(BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32,
                null, new byte[size * size * 4], size * 4));
            return data;
        }

        [Fact]
        public void DuplicateNotificationSkipsReadButCopyingIdenticalPixelsAgainIsAllowed()
        {
            WpfTest.Run(() =>
            {
                using var watcher = CreateWatcher();
                var data = Image();
                Assert.NotNull(watcher.ReadNewImage(41, () => data));
                Assert.Null(watcher.ReadNewImage(41, () => throw new InvalidOperationException("Unexpected read")));
                Assert.NotNull(watcher.ReadNewImage(42, () => data));
            });
        }

        [Fact]
        public void UnavailableSequenceNumberDoesNotBlockAllFutureCopies()
        {
            WpfTest.Run(() =>
            {
                using var watcher = CreateWatcher();
                Assert.NotNull(watcher.ReadNewImage(0, () => Image()));
                Assert.NotNull(watcher.ReadNewImage(0, () => Image()));
            });
        }

        [Fact]
        public void FiltersTextExcelCellsAndTinyImagesWithoutDiscardingTheNextScreenshot()
        {
            WpfTest.Run(() =>
            {
                using var watcher = CreateWatcher();
                var text = new DataObject();
                text.SetText("clipboard text");
                var cells = Image();
                cells.SetData("XML Spreadsheet", "cells");
                Assert.Null(watcher.ReadNewImage(1, () => text));
                Assert.Null(watcher.ReadNewImage(2, () => cells));
                Assert.Null(watcher.ReadNewImage(3, () => Image(19)));
                Assert.NotNull(watcher.ReadNewImage(4, () => Image(20)));
                Assert.Equal("clipboard text", text.GetText());
                Assert.True(cells.ContainsImage());
            });
        }
    }
}
