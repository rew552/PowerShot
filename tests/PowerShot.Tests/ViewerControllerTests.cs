using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using Xunit;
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

        private string CreateViewerSource()
        {
            string src = Path.Combine(_testDir, "src");
            var views = Directory.CreateDirectory(Path.Combine(src, "Views"));
            File.WriteAllText(Path.Combine(views.FullName, "viewer_template.html"), "\"[[FOLDER_DATA]]\"");
            return src;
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
        public void LockedViewerPageRetainsItsContentsAndHiddenAttributeAndCanBeRetried()
        {
            string src = CreateViewerSource();
            string page = ViewerController.BuildPage(src, "Images");
            var previous = File.ReadAllBytes(page);
            File.WriteAllText(Path.Combine(_testDir, "Images", "new.png"), "");

            using (File.Open(page, FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.ThrowsAny<IOException>(() => ViewerController.BuildPage(src, "Images"));

            Assert.Equal(previous, File.ReadAllBytes(page));
            Assert.True(File.GetAttributes(page).HasFlag(FileAttributes.Hidden));
            Assert.Equal(page, Assert.Single(Directory.GetFiles(src)));
            Assert.Equal(page, ViewerController.BuildPage(src, "Images"));
            Assert.Contains("new.png", File.ReadAllText(page));
            Assert.True(File.GetAttributes(page).HasFlag(FileAttributes.Hidden));
        }

        [Fact]
        public void UnreadableRootKeepsTheLastViewerPageAndCanBeRetried()
        {
            string src = CreateViewerSource();
            var images = Directory.CreateDirectory(Path.Combine(_testDir, "Images"));
            var folder = new DirectoryInfo(Path.Combine(images.FullName, "Unavailable"));
            File.WriteAllText(Path.Combine(images.FullName, "before.png"), "");
            string page = ViewerController.BuildPage(src, "Images");
            byte[] previous = File.ReadAllBytes(page);

            // Deny listing only in this fixture. A failed scan must not look like an empty folder.
            var restricted = new DirectoryInfo(_testDir).GetAccessControl(AccessControlSections.Access);
            restricted.SetAccessRuleProtection(true, true);
            using var user = WindowsIdentity.GetCurrent();
            restricted.AddAccessRule(new FileSystemAccessRule(user.User, FileSystemRights.ListDirectory, AccessControlType.Deny));
            folder.Create(restricted);
            try
            {
                Assert.Throws<UnauthorizedAccessException>(() => folder.GetFiles());
                var failure = Record.Exception(() => ViewerController.BuildPage(src, folder.FullName));
                Assert.Equal(previous, File.ReadAllBytes(page));
                Assert.IsType<UnauthorizedAccessException>(failure);

                // The same failure below the root must still allow the other images to be viewed.
                Assert.Contains("before.png", File.ReadAllText(ViewerController.BuildPage(src, images.FullName)));
            }
            finally { folder.Delete(); }

            folder.Create();
            File.WriteAllText(Path.Combine(folder.FullName, "after.png"), "");
            Assert.Contains("after.png", File.ReadAllText(ViewerController.BuildPage(src, folder.FullName)));
        }

        [Fact]
        public void IncompleteTemplateLeavesTheLastViewerPageIntact()
        {
            string src = Path.Combine(_testDir, "src");
            var views = Directory.CreateDirectory(Path.Combine(src, "Views"));
            File.WriteAllText(Path.Combine(views.FullName, "viewer_template.html"), "<html>");
            var page = Path.Combine(src, ".powershot_viewer.html");
            File.WriteAllText(page, "previous");
            Assert.Throws<InvalidDataException>(() => ViewerController.BuildPage(src, "Images"));
            Assert.Equal("previous", File.ReadAllText(page));
            Assert.Equal(page, Assert.Single(Directory.GetFiles(src)));
        }

        [Theory]
        [InlineData("確認%20 #2.png")]
        [InlineData("手順 #1.png")]
        [InlineData("100%2F.png")]
        public void ImageAndFolderUrlsRoundTripWithHashAndLiteralPercentEscapes(string name)
        {
            var dir = Directory.CreateDirectory(Path.Combine(_testDir, "出力 #1"));
            var path = Path.Combine(dir.FullName, name);
            File.WriteAllText(path, "");

            var node = ViewerController.ScanDirectory(dir);
            Assert.Equal(dir.FullName, new Uri(node.Path).LocalPath);
            Assert.Equal(path, new Uri(Assert.Single(node.Files).Path).LocalPath);
        }

        [Fact]
        public void BuildPageUsesTheSelectedFolderAndRefreshesTheExistingViewer()
        {
            string src = Path.Combine(_testDir, "src");
            string views = Directory.CreateDirectory(Path.Combine(src, "Views")).FullName;
            File.WriteAllText(Path.Combine(views, "viewer_template.html"), "const data = \"[[FOLDER_DATA]]\";");
            var initial = Directory.CreateDirectory(Path.Combine(_testDir, "Screenshots"));
            File.WriteAllText(Path.Combine(initial.FullName, "first.png"), "");
            var next = Directory.CreateDirectory(Path.Combine(_testDir, "別の保存先 #1"));
            File.WriteAllText(Path.Combine(next.FullName, "second.jpg"), "");

            var path = ViewerController.BuildPage(src, @".\Screenshots");
            Assert.Equal(Path.Combine(src, ".powershot_viewer.html"), path);
            Assert.Contains("first.png", File.ReadAllText(path));
            Assert.DoesNotContain("[[FOLDER_DATA]]", File.ReadAllText(path));

            Assert.Equal(path, ViewerController.BuildPage(src, next.FullName));
            var page = File.ReadAllText(path);
            Assert.Contains("second.jpg", page);
            Assert.DoesNotContain("first.png", page);
            Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.Hidden));
        }

        [Fact]
        public void StandaloneViewerLeavesThePreviousPageAloneUntilSettingsCanBeRead()
        {
            string src = CreateViewerSource();
            string path = Path.Combine(src, "settings.json");
            string page = Path.Combine(src, ".powershot_viewer.html");
            File.WriteAllText(page, "previous page");
            File.WriteAllText(path, "{");
            Assert.Throws<SettingsLoadException>(() => ViewerController.BuildStandalonePage(_testDir));

            Assert.Null(SettingsManager.Save(path, AppSettings.Default().WithSaveOptions("MyProject", 96)));
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.Throws<SettingsLoadException>(() => ViewerController.BuildStandalonePage(_testDir));
            Assert.Equal("previous page", File.ReadAllText(page));
            Assert.False(Directory.Exists(Path.Combine(_testDir, "Screenshots")));

            var requested = Directory.CreateDirectory(Path.Combine(_testDir, "MyProject"));
            File.WriteAllText(Path.Combine(requested.FullName, "first.jpg"), "");
            Assert.Equal(page, ViewerController.BuildStandalonePage(_testDir, true));
            Assert.Contains("first.jpg", File.ReadAllText(page));
            Assert.False(Directory.Exists(Path.Combine(_testDir, "Screenshots")));
        }

        [Fact]
        public void StandaloneViewerOnFirstRunDoesNotCreateSettings()
        {
            string src = CreateViewerSource();
            var page = ViewerController.BuildStandalonePage(_testDir);
            Assert.Contains("Screenshots", File.ReadAllText(page));
            Assert.False(File.Exists(Path.Combine(src, "settings.json")));
        }

        [Fact]
        public void MissingTemplateDoesNotOpenAnOutOfDatePage()
        {
            string src = Directory.CreateDirectory(Path.Combine(_testDir, "src")).FullName;
            var previous = Path.Combine(src, ".powershot_viewer.html");
            File.WriteAllText(previous, "old");
            Assert.Throws<FileNotFoundException>(() => ViewerController.BuildPage(src, "Screenshots"));
            Assert.Equal("old", File.ReadAllText(previous));
        }

        [Fact]
        public void ScanDirectory_FiltersImageFiles()
        {
            File.WriteAllText(Path.Combine(_testDir, "test.png"), "");
            File.WriteAllText(Path.Combine(_testDir, "test.jpg"), "");
            File.WriteAllText(Path.Combine(_testDir, "test.txt"), "");
            File.WriteAllText(Path.Combine(_testDir, "test.exe"), "");

            var result = ViewerController.ScanDirectory(new DirectoryInfo(_testDir));

            Assert.Equal(2, result.Files.Count);
            Assert.Contains(result.Files, f => f.Name == "test.png");
            Assert.Contains(result.Files, f => f.Name == "test.jpg");
            Assert.DoesNotContain(result.Files, f => f.Name == "test.txt");
        }

        [Fact]
        public void ScanDirectory_RecursiveScanning()
        {
            string subDir = Path.Combine(_testDir, "Sub");
            Directory.CreateDirectory(subDir);
            File.WriteAllText(Path.Combine(subDir, "sub.png"), "");
            File.WriteAllText(Path.Combine(_testDir, "root.png"), "");

            var result = ViewerController.ScanDirectory(new DirectoryInfo(_testDir));

            Assert.Single(result.Files); // root.png
            Assert.Single(result.Children); // Sub folder
            Assert.Single(result.Children[0].Files); // sub.png
            Assert.Equal("Sub", result.Children[0].Name);
        }

        [Fact]
        public void ScanDirectory_FileMetadataSetCorrectly()
        {
            string filePath = Path.Combine(_testDir, "test.png");
            File.WriteAllText(filePath, "some data");

            var result = ViewerController.ScanDirectory(new DirectoryInfo(_testDir));
            var file = result.Files[0];

            Assert.Equal("test.png", file.Name);
            Assert.True(file.Size > 0);
            Assert.NotEmpty(file.Date);
            Assert.StartsWith("file:///", file.Path);
        }
    }
}
