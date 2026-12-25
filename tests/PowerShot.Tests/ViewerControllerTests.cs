using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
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

        private FolderNode InvokeScanDirectory(DirectoryInfo dir)
        {
            var type = typeof(ViewerController);
            var method = type.GetMethod("ScanDirectory", BindingFlags.Static | BindingFlags.NonPublic);
            return (FolderNode)method.Invoke(null, new object[] { dir });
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

            var node = InvokeScanDirectory(dir);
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
            string src = Path.Combine(_testDir, "src");
            var views = Directory.CreateDirectory(Path.Combine(src, "Views"));
            File.WriteAllText(Path.Combine(views.FullName, "viewer_template.html"), "\"[[FOLDER_DATA]]\"");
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
            string src = Path.Combine(_testDir, "src");
            var views = Directory.CreateDirectory(Path.Combine(src, "Views"));
            File.WriteAllText(Path.Combine(views.FullName, "viewer_template.html"), "\"[[FOLDER_DATA]]\"");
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

            var result = InvokeScanDirectory(new DirectoryInfo(_testDir));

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

            var result = InvokeScanDirectory(new DirectoryInfo(_testDir));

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
            
            var result = InvokeScanDirectory(new DirectoryInfo(_testDir));
            var file = result.Files[0];

            Assert.Equal("test.png", file.Name);
            Assert.True(file.Size > 0);
            Assert.NotEmpty(file.Date);
            Assert.StartsWith("file:///", file.Path);
        }
    }
}
