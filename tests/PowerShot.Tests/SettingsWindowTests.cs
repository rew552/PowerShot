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

        private void WithDialog(Action<Window, SettingsWindowController> test, SettingsLoadException failure = null)
        {
            WpfTest.Run(() =>
            {
                var window = XamlLoader.LoadWindow(AppContext.BaseDirectory, "SettingsWindow");
                var controller = new SettingsWindowController(window, _settings, _path, 3, failure);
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
        public void FirstImageAfterRetryUsesTheConfiguredFolderAndPreservesQualityOnCropAutosave()
        {
            string src = Path.GetDirectoryName(_path);
            var views = Directory.CreateDirectory(Path.Combine(src, "Views"));
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Views", "SettingsWindow.xaml"),
                Path.Combine(views.FullName, "SettingsWindow.xaml"));
            Assert.Null(SettingsManager.Save(_path, _settings.WithSaveOptions("MyProject", 96)));

            WpfTest.Run(() =>
            {
                using var held = File.Open(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                int prompts = 0;
                var loaded = App.Program.LoadStartupSettings(_path, dialog =>
                {
                    Assert.Equal(1, ++prompts);
                    Assert.False(Directory.Exists(Path.Combine(_project.FullName, "Screenshots")));
                    held.Dispose();
                    ((Button)dialog.FindName("RetryButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                });
                Assert.Equal(1, prompts);
                Assert.Equal(96, loaded.JpegQuality);
                SettingsManager.PrepareSaveFolder(src, loaded.SaveFolder);
                using var image = new System.Drawing.Bitmap(90, 65);
                var window = XamlLoader.LoadWindow(AppContext.BaseDirectory, "MainWindow");
                var editor = new MainWindowController(window, image, src, loaded, new SessionState { LastFormat = "jpg" });
                try
                {
                    ((CheckBox)window.FindName("CropEnableCheckBox")).IsChecked = true;
                    ((Button)window.FindName("SaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.True(editor.Saved);
                }
                finally { if (!editor.Saved) window.Close(); }
            });

            var imagePath = Assert.Single(Directory.GetFiles(_project.FullName, "*.jpg", SearchOption.AllDirectories));
            Assert.Equal(Path.Combine(_project.FullName, "MyProject"), Path.GetDirectoryName(imagePath));
            Assert.False(Directory.Exists(Path.Combine(_project.FullName, "Screenshots")));
            var saved = SettingsManager.Load(_path);
            Assert.True(saved.CropEnabled);
            Assert.Equal("MyProject", saved.SaveFolder);
            Assert.Equal(96, saved.JpegQuality);
        }

        [Fact]
        public void ReadFailureOnlyOffersRetryOrCancelEvenAfterUnlock()
        {
            var before = File.ReadAllBytes(_path);
            SettingsLoadException failure;
            using (File.Open(_path, FileMode.Open, FileAccess.Read, FileShare.None))
                failure = Assert.Throws<SettingsLoadException>(() => SettingsManager.Load(_path));

            WithDialog((window, controller) =>
            {
                Assert.Contains("settings.json", ((TextBlock)window.FindName("RecoveryNotice")).Text);
                Assert.Equal(Visibility.Collapsed, ((Button)window.FindName("OkButton")).Visibility);
                Submit(window, "誤保存");
                Assert.False(controller.SettingsChanged);
                Assert.False(Directory.Exists(Path.Combine(_project.FullName, "誤保存")));
                ((Button)window.FindName("RetryButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(controller.RetryRequested);
            }, failure);
            Assert.Equal(before, File.ReadAllBytes(_path));
        }

        [Fact]
        public void RecoveryRequiresAChosenFolderAndPreservesTheExactFileAndPriorBackup()
        {
            byte[] original = { 0xef, 0xbb, 0xbf, 0x7b, 0x22, 0x41, 0x22, 0x3a };
            File.WriteAllBytes(_path, original);
            string previous = Path.ChangeExtension(_path, ".bak");
            File.WriteAllText(previous, "previous");
            var failure = Assert.Throws<SettingsLoadException>(() => SettingsManager.Load(_path));

            WithDialog((window, controller) =>
            {
                Assert.Equal("", ((TextBox)window.FindName("SaveFolderTextBox")).Text);
                Assert.False(((Button)window.FindName("OkButton")).IsDefault);
                Assert.True(((Button)window.FindName("RetryButton")).IsDefault);
                Submit(window, "");
                Assert.False(controller.SettingsChanged);
                Assert.Equal(original, File.ReadAllBytes(_path));
                Assert.Null(controller.BackupPath);

                Submit(window, "選び直した保存先");
                Assert.True(controller.SettingsChanged);
                Assert.Equal(original, File.ReadAllBytes(controller.BackupPath));
                Assert.Equal("previous", File.ReadAllText(previous));
                Assert.Equal("選び直した保存先", SettingsManager.Load(_path).SaveFolder);
                Assert.Equal(92, SettingsManager.Load(_path).JpegQuality);
            }, failure);
        }

        [Fact]
        public void CancelRecoveryDoesNotChangeTheFileOrCreateAFolder()
        {
            File.WriteAllText(_path, "{");
            var failure = Assert.Throws<SettingsLoadException>(() => SettingsManager.Load(_path));
            WithDialog((window, controller) =>
            {
                ((Button)window.FindName("CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(controller.SettingsChanged);
                Assert.False(controller.RetryRequested);
            }, failure);
            Assert.Equal("{", File.ReadAllText(_path));
            Assert.Single(_project.EnumerateFileSystemInfos());
            Assert.Single(Directory.EnumerateFiles(Path.GetDirectoryName(_path)));
        }

        [Fact]
        public void RecoveryDoesNotReplaceAnExternallyRepairedFile()
        {
            const string repaired = "{\"SaveFolder\":\"MyProject\",\"JpegQuality\":96}";
            File.WriteAllText(_path, repaired.Replace('}', '!'));
            var failure = Assert.Throws<SettingsLoadException>(() => SettingsManager.Load(_path));
            WithDialog((window, controller) =>
            {
                File.WriteAllText(_path, repaired);
                Submit(window, "別の保存先");
                Assert.False(controller.SettingsChanged);
                Assert.Contains("再読み込み", ((TextBlock)window.FindName("SettingsError")).Text);
                Assert.Null(controller.BackupPath);
                Assert.Single(Directory.EnumerateFiles(Path.GetDirectoryName(_path)));
                var saved = SettingsManager.Load(_path);
                Assert.Equal("MyProject", saved.SaveFolder);
                Assert.Equal(96, saved.JpegQuality);
            }, failure);
        }

        [Fact]
        public void FailedReplacementLeavesRecoveryOpenAndKeepsTheOriginal()
        {
            File.WriteAllText(_path, "{");
            var failure = Assert.Throws<SettingsLoadException>(() => SettingsManager.Load(_path));
            WithDialog((window, controller) =>
            {
                using (File.Open(_path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    Submit(window, "選び直した保存先");
                Assert.False(controller.SettingsChanged);
                Assert.Null(controller.BackupPath);
                Assert.Equal("{", File.ReadAllText(_path));
                Assert.Equal(Visibility.Visible, ((TextBlock)window.FindName("SettingsError")).Visibility);
                Assert.Single(Directory.EnumerateFiles(Path.GetDirectoryName(_path)));

                Submit(window, "選び直した保存先");
                Assert.True(controller.SettingsChanged);
                Assert.Equal("{", File.ReadAllText(controller.BackupPath));
            }, failure);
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

        private DirectoryInfo CreateReadOnlyFolder()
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
            return folder;
        }

        [Fact]
        public void FailedFirstRunDoesNotReturnDefaultsOrLeaveTemporaryFiles()
        {
            var folder = CreateReadOnlyFolder();
            string path = Path.Combine(folder.FullName, "settings.json");
            var failure = Assert.Throws<SettingsLoadException>(() => SettingsManager.Load(path));
            Assert.True(failure.CreatingFile);
            Assert.Null(failure.InvalidContents);
            Assert.Empty(folder.EnumerateFileSystemInfos());
        }

        [Fact]
        public void ExistingFolderThatDeniesFileCreationDoesNotReplaceTheSaveFolder()
        {
            var folder = CreateReadOnlyFolder();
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
