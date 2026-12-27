using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using Xunit;
using PowerShot.App;
using PowerShot.Controllers;
using PowerShot.Models;

namespace PowerShot.Tests
{
    public class ViewerControllerTests : IDisposable
    {
        private readonly string _testDir;

        public ViewerControllerTests()
        {
            _testDir = Path.Combine(Path.GetTempPath(), "PowerShot_ViewerTests_" + Guid.NewGuid().ToString());
            Directory.CreateDirectory(_testDir);
        }

        public void Dispose()
        {
            if (Directory.Exists(_testDir))
                Directory.Delete(_testDir, true);
        }

        [Theory]
        [InlineData("確認.png")]
        [InlineData("確認 #1 %20.png")]
        public void PreviewReadsTheCurrentImageEvenWhileTheFirstPreviewIsStillOpen(string name)
        {
            WpfTest.Run(() =>
            {
                var path = Path.Combine(_testDir, name);
                void WriteImage(System.Drawing.Color color)
                {
                    using var image = new System.Drawing.Bitmap(32, 24);
                    image.SetPixel(0, 0, color);
                    image.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                }
                byte[] FirstPixel(System.Windows.Media.Imaging.BitmapSource image)
                {
                    var pixel = new byte[4];
                    image.CopyPixels(new System.Windows.Int32Rect(0, 0, 1, 1), pixel, 4, 0);
                    return pixel;
                }

                WriteImage(System.Drawing.Color.Red);
                var first = PreviewLauncher.LoadImage(path);
                WriteImage(System.Drawing.Color.Blue);
                var second = PreviewLauncher.LoadImage(path);
                File.Delete(path);
                Assert.Equal(new byte[] { 0, 0, 255, 255 }, FirstPixel(first));
                Assert.Equal(new byte[] { 255, 0, 0, 255 }, FirstPixel(second));
            });
        }

        [Fact]
        public void StandaloneViewerResolvesTheRequestedFolderWithoutStartingOrSavingSettings()
        {
            string src = Directory.CreateDirectory(Path.Combine(_testDir, "src")).FullName;
            string path = Path.Combine(src, "settings.json");
            var settings = Program.LoadViewerSettings(src, false);
            Assert.Equal(@".\Screenshots", settings.SaveFolder);
            Assert.False(File.Exists(path));
            File.WriteAllText(path, "{");
            Assert.Throws<SettingsLoadException>(() => Program.LoadViewerSettings(src, false));
            File.Delete(path);
            Assert.Throws<SettingsLoadException>(() => Program.LoadViewerSettings(src, true));
            Assert.Null(SettingsManager.Save(path, AppSettings.Default().WithSaveOptions("MyProject", 96)));
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.Throws<SettingsLoadException>(() => Program.LoadViewerSettings(src, true));
            settings = Program.LoadViewerSettings(src, true);
            Assert.Equal(Path.Combine(_testDir, "MyProject"), SettingsManager.ResolveSaveFolder(src, settings.SaveFolder));
            Assert.Equal(96, settings.JpegQuality);
            Assert.False(Directory.Exists(Path.Combine(_testDir, "Screenshots")));
        }

        [Fact]
        public void UnreadableRootReportsFailureButAnUnreadableChildDoesNotHideItsSiblings()
        {
            var images = Directory.CreateDirectory(Path.Combine(_testDir, "Images"));
            var folder = new DirectoryInfo(Path.Combine(images.FullName, "Unavailable"));
            File.WriteAllText(Path.Combine(images.FullName, "before.png"), "");
            // Deny listing only in this fixture. A failed scan must not look like an empty folder.
            var restricted = new DirectoryInfo(_testDir).GetAccessControl(AccessControlSections.Access);
            restricted.SetAccessRuleProtection(true, true);
            using var user = WindowsIdentity.GetCurrent();
            restricted.AddAccessRule(new FileSystemAccessRule(user.User, FileSystemRights.ListDirectory, AccessControlType.Deny));
            folder.Create(restricted);
            try
            {
                Assert.Throws<UnauthorizedAccessException>(() => folder.GetFiles());
                Assert.Throws<UnauthorizedAccessException>(() => ViewerFiles.Scan(folder.FullName, true, default));
                var partial = ViewerFiles.Scan(images.FullName, true, default);
                Assert.Contains(partial.Entries, row => row.Name == "before.png");
                Assert.Equal(1, partial.SkippedFolders);
            }
            finally { folder.Delete(); }

            folder.Create();
            File.WriteAllText(Path.Combine(folder.FullName, "after.png"), "");
            var recovered = ViewerFiles.Scan(folder.FullName, true, default);
            Assert.Equal("after.png", Assert.Single(recovered.Entries).Name);
            Assert.Equal(0, recovered.SkippedFolders);
        }

        [Fact]
        public void NameSortPreservesSequenceOrderWhenItOutgrowsTheChosenWidth()
        {
            string[] names = { "手順_009.png", "手順_100.png", "手順_999.png", "手順_1000.png",
                "手順_123456789012345678901234567890.png" };
            foreach (var name in names.Reverse()) File.WriteAllText(Path.Combine(_testDir, name), "");
            var rows = ViewerFiles.Scan(_testDir, false, default);
            Assert.Equal(names, rows.Filter("", 0).Select(row => row.Name));
            Assert.Equal(names.Reverse(), rows.Filter("", 1).Select(row => row.Name));
        }

        [Fact]
        public void SearchKeepsPathsLiteralAndSortsAcrossTheChosenTreeOnly()
        {
            const string file = "Shot #1 %20.PNG";
            string FileIn(string name)
            {
                var sub = Directory.CreateDirectory(Path.Combine(_testDir, name, "共通"));
                string path = Path.Combine(sub.FullName, file);
                File.WriteAllText(path, "");
                return path;
            }
            string a = FileIn("A"), b = FileIn("B");
            File.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddDays(-1));
            foreach (string name in new[] { "here.jpg", "2.jpeg", "3.GIF", "4.bmp", "skip.txt", "skip.exe" })
                File.WriteAllText(Path.Combine(_testDir, name), "example");

            var local = ViewerFiles.Scan(_testDir, false, default);
            Assert.Equal(4, local.Entries.Count(row => !row.IsDirectory));
            Assert.DoesNotContain(local.Entries, row => row.Name.StartsWith("skip"));
            var all = ViewerFiles.Scan(_testDir, true, default);
            var matches = all.Filter("sHoT #1 %20", 2).Where(row => !row.IsDirectory).ToList();
            Assert.Equal(new[] { b, a }, matches.Select(item => item.FullPath));
            Assert.Equal(new[] { @"B\共通\" + file, @"A\共通\" + file }, matches.Select(item => item.DisplayName));
            Assert.Equal(a, all.Filter("shot", 3).First(row => !row.IsDirectory).FullPath);
            var onlyA = ViewerFiles.Scan(Path.Combine(_testDir, "A"), true, default);
            Assert.Equal(a, Assert.Single(onlyA.Entries.Where(row => !row.IsDirectory)).FullPath);
            Assert.Throws<OperationCanceledException>(() => ViewerFiles.Scan(_testDir, true, new CancellationToken(true)));
        }
    }
}
