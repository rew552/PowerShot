using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using PowerShot.Controllers;
using PowerShot.Models;
using PowerShot.Utils;
using Xunit;

namespace PowerShot.Tests
{
    public class SettingsWindowTests : IDisposable
    {
        private readonly DirectoryInfo _project = Directory.CreateTempSubdirectory("PowerShot_Settings_");
        private readonly AppSettings _settings = AppSettings.Default();
        private readonly string _path;

        public SettingsWindowTests()
        {
            _path = Path.Combine(_project.CreateSubdirectory("src").FullName, "settings.json");
            _settings.OverlayText = "維持する文字";
            SettingsManager.Save(_path, _settings);
        }

        public void Dispose() => _project.Delete(true);

        private void WithDialog(Action<Window, SettingsWindowController> test)
        {
            WpfTest.Run(() =>
            {
                var window = XamlLoader.LoadWindow(AppContext.BaseDirectory, "SettingsWindow");
                var controller = new SettingsWindowController(window, _settings, _path, 3);
                try { test(window, controller); }
                finally { if (!controller.SettingsChanged) window.Close(); }
            });
        }

        private static void Submit(Window window, string folder)
        {
            ((TextBox)window.FindName("SaveFolderTextBox")).Text = folder;
            ((Slider)window.FindName("JpegQualitySlider")).Value = 92;
            ((Button)window.FindName("OkButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        [Fact]
        public void NewRelativeFolderIsReadyUnderProjectRootWhenDialogCloses()
        {
            WithDialog((window, controller) =>
            {
                Submit(window, @".\資料\確認 1");
                Assert.True(controller.SettingsChanged);
                Assert.True(Directory.Exists(Path.Combine(_project.FullName, "資料", "確認 1")));
                Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_project.FullName, "資料", "確認 1")));
                Assert.False(Directory.Exists(Path.Combine(_project.FullName, "src", "資料")));
                var saved = SettingsManager.Load(_path);
                Assert.Equal(@".\資料\確認 1", saved.SaveFolder);
                Assert.Equal(92, saved.JpegQuality);
                Assert.Equal("維持する文字", saved.OverlayText);
            });
        }

        [Theory]
        [InlineData("   ")]
        [InlineData("bad|folder")]
        [InlineData("occupied")]
        public void InvalidFolderKeepsPreviousSettingsAndAllowsCorrection(string folder)
        {
            File.WriteAllText(Path.Combine(_project.FullName, "occupied"), "keep");
            byte[] before = File.ReadAllBytes(_path);
            WithDialog((window, controller) =>
            {
                Submit(window, folder);
                Assert.False(controller.SettingsChanged);
                Assert.Equal(@".\Screenshots", _settings.SaveFolder);
                Assert.Equal(80, _settings.JpegQuality);
                Assert.Equal(before, File.ReadAllBytes(_path));
                var message = Assert.IsType<TextBlock>(window.FindName("SettingsError"));
                Assert.Equal(Visibility.Visible, message.Visibility);
                Assert.False(string.IsNullOrWhiteSpace(message.Text));

                Submit(window, "修正後");
                Assert.True(controller.SettingsChanged);
                Assert.Equal("修正後", SettingsManager.Load(_path).SaveFolder);
            });
        }

        [Fact]
        public void ExistingFolderThatDeniesFileCreationDoesNotReplaceTheSaveFolder()
        {
            var folder = new DirectoryInfo(Path.Combine(_project.FullName, "書き込み不可"));
            // Preserve the test runner's read and cleanup rights, including restricted Windows tokens.
            var access = _project.GetAccessControl(AccessControlSections.Access);
            access.SetAccessRuleProtection(true, true);
            using var user = WindowsIdentity.GetCurrent();
            access.AddAccessRule(new FileSystemAccessRule(user.User, FileSystemRights.CreateFiles, AccessControlType.Deny));
            folder.Create(access);
            Assert.Empty(folder.EnumerateFileSystemInfos());
            Assert.Throws<UnauthorizedAccessException>(() => File.WriteAllText(Path.Combine(folder.FullName, "check"), ""));
            var original = File.ReadAllBytes(_path);

            WithDialog((window, controller) =>
            {
                Submit(window, folder.FullName);
                Assert.False(controller.SettingsChanged);
                Assert.Equal(@".\Screenshots", _settings.SaveFolder);
                Assert.Equal(original, File.ReadAllBytes(_path));
                Assert.Equal(Visibility.Visible, ((TextBlock)window.FindName("SettingsError")).Visibility);

                Submit(window, "作成可能");
                Assert.True(controller.SettingsChanged);
                Assert.Equal("作成可能", SettingsManager.Load(_path).SaveFolder);
            });
        }

        [Fact]
        public void LockedSettingsFileDoesNotApplyChangesUntilRetrySucceeds()
        {
            string folder = _project.CreateSubdirectory("別の保存先").FullName;
            byte[] before = File.ReadAllBytes(_path);
            WithDialog((window, controller) =>
            {
                using (File.Open(_path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    Submit(window, folder);
                    Assert.False(controller.SettingsChanged);
                    Assert.Equal(@".\Screenshots", _settings.SaveFolder);
                    Assert.Equal(80, _settings.JpegQuality);
                    Assert.Equal(before, File.ReadAllBytes(_path));
                    Assert.Single(Directory.GetFiles(Path.GetDirectoryName(_path)));
                    Assert.Equal(Visibility.Visible, ((TextBlock)window.FindName("SettingsError")).Visibility);
                }

                Submit(window, folder);
                Assert.True(controller.SettingsChanged);
                Assert.Equal(folder, _settings.SaveFolder);
                Assert.Equal(92, SettingsManager.Load(_path).JpegQuality);
            });
        }
    }
}
