using System;
using System.Drawing;
using System.IO;
using Xunit;
using PowerShot.Models;
using PowerShot.Utils;

namespace PowerShot.Tests
{
    public class FileManagerTests : IDisposable
    {
        private readonly string _testDir;

        public FileManagerTests()
        {
            _testDir = Path.Combine(Path.GetTempPath(), "PowerShot_FileManagerTests_" + Guid.NewGuid().ToString());
        }

        public void Dispose()
        {
            if (Directory.Exists(_testDir))
                Directory.Delete(_testDir, true);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SaveFolderBlocksRenameOnlyWhileSaving(bool trailingSeparator)
        {
            string path = Directory.CreateDirectory(Path.Combine(_testDir, "save")).FullName;
            var folder = new SaveFolder(path + (trailingSeparator ? @"\" : ""));
            File.WriteAllText(Path.Combine(path, "other.txt"), "change");
            string moved = Path.Combine(_testDir, "moved");
            using (var handle = folder.OpenForSave())
            {
                Assert.NotNull(handle);
                var error = Record.Exception(() => Directory.Move(path, moved));
                Assert.True(error is IOException or UnauthorizedAccessException);
            }
            Directory.Move(path, moved);
            Assert.Null(folder.OpenForSave());
        }

        [Fact]
        public void SaveImage_CreatesDirectoryIfMissing()
        {
            using (var bmp = new Bitmap(10, 10))
            {
                string result = FileManager.SaveImage(bmp, _testDir, "test.png", "png", 80);
                
                Assert.Null(result); // success
                Assert.True(Directory.Exists(_testDir));
                Assert.True(File.Exists(Path.Combine(_testDir, "test.png")));
            }
        }

        [Fact]
        public void SaveImage_SavesAsJpgWithQuality()
        {
            using (var bmp = new Bitmap(100, 100))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Red);
                }

                string result = FileManager.SaveImage(bmp, _testDir, "test.jpg", "jpg", 10);
                Assert.Null(result);
                
                FileInfo fi = new FileInfo(Path.Combine(_testDir, "test.jpg"));
                long sizeLow = fi.Length;

                string result2 = FileManager.SaveImage(bmp, _testDir, "test_high.jpg", "jpg", 100);
                Assert.Null(result2);
                
                FileInfo fiHigh = new FileInfo(Path.Combine(_testDir, "test_high.jpg"));
                long sizeHigh = fiHigh.Length;

                // Quality 100 should generally be larger than quality 10
                Assert.True(sizeHigh > sizeLow);
            }
        }

        [Theory]
        [InlineData("png")]
        [InlineData("jpg")]
        public void SaveImage_SameNameKeepsTheOriginalBytesAndLeavesNoTemporaryFile(string format)
        {
            string name = "手順_001." + format;
            string path = Path.Combine(_testDir, name);
            using var image = new Bitmap(32, 32);
            using (var graphics = Graphics.FromImage(image)) graphics.Clear(Color.Red);
            Assert.Null(FileManager.SaveImage(image, _testDir, name, format, 80));
            byte[] original = File.ReadAllBytes(path);

            using (var graphics = Graphics.FromImage(image)) graphics.Clear(Color.Blue);
            string error = FileManager.SaveImage(image, _testDir, name, format, 80);

            Assert.Equal(original, File.ReadAllBytes(path));
            Assert.NotNull(error);
            Assert.Equal(path, Assert.Single(Directory.GetFiles(_testDir)));
        }

        [Theory]
        [InlineData("png")]
        [InlineData("jpg")]
        public void SaveImage_ConcurrentWritersCannotReplaceTheWinner(string format)
        {
            string name = "SS_20261220_101112." + format;
            string[] errors = new string[4];
            Parallel.For(0, errors.Length, index =>
            {
                using var image = new Bitmap(32 + index, 32);
                errors[index] = FileManager.SaveImage(image, _testDir, name, format, 80);
            });

            int winner = Assert.Single(Enumerable.Range(0, errors.Length), i => errors[i] == null);
            string file = Assert.Single(Directory.GetFiles(_testDir));
            Assert.Equal(name, Path.GetFileName(file));
            using var saved = new Bitmap(file);
            Assert.Equal(32 + winner, saved.Width);
        }

        [Fact]
        public void SaveImage_EncodingFailureLeavesDirectoryEmptyAndAllowsRetry()
        {
            using var broken = new Bitmap(32, 32);
            broken.Dispose();
            Assert.NotNull(FileManager.SaveImage(broken, _testDir, "retry.png", "png", 80));
            Assert.Empty(Directory.GetFileSystemEntries(_testDir));

            using var image = new Bitmap(64, 32);
            Assert.Null(FileManager.SaveImage(image, _testDir, "retry.png", "png", 80));
            using var saved = new Bitmap(Assert.Single(Directory.GetFiles(_testDir)));
            Assert.Equal(64, saved.Width);
        }

        [Fact]
        public void SaveImage_InvalidPath_ReturnsErrorMessage()
        {
            using (var bmp = new Bitmap(10, 10))
            {
                // Use an invalid path (e.g., a path that is actually a file)
                string filePath = Path.Combine(_testDir, "not_a_dir");
                Directory.CreateDirectory(_testDir);
                File.WriteAllText(filePath, "content");

                string result = FileManager.SaveImage(bmp, filePath, "test.png", "png", 80);
                
                Assert.NotNull(result);
                Assert.Contains("失敗しました", result);
            }
        }
    }
}
