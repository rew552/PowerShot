using System;
using System.IO;
using System.Runtime.Serialization.Json;
using Xunit;
using PowerShot.Models;

namespace PowerShot.Tests
{
    public class SettingsManagerTests : IDisposable
    {
        private readonly string _testFilePath;

        public SettingsManagerTests()
        {
            _testFilePath = Path.GetTempFileName();
            File.Delete(_testFilePath);
        }

        public void Dispose()
        {
            if (File.Exists(_testFilePath))
                File.Delete(_testFilePath);
        }

        [Fact]
        public void Load_MissingFile_CreatesDefaultAndReturns()
        {
            var settings = SettingsManager.Load(_testFilePath);

            Assert.NotNull(settings);
            Assert.Equal(80, settings.JpegQuality);
            Assert.Equal(@".\Screenshots", settings.SaveFolder);
            Assert.True(File.Exists(_testFilePath));
        }

        [Fact]
        public void Load_ValidFile_LoadsSettings()
        {
            var settings = AppSettings.Default();
            settings.JpegQuality = 90;
            settings.SaveFolder = "CustomFolder";

            using (var fs = new FileStream(_testFilePath, FileMode.Create, FileAccess.Write))
            {
                new DataContractJsonSerializer(typeof(AppSettings)).WriteObject(fs, settings);
            }

            var loaded = SettingsManager.Load(_testFilePath);

            Assert.Equal(90, loaded.JpegQuality);
            Assert.Equal("CustomFolder", loaded.SaveFolder);
        }

        [Theory]
        [InlineData("")]
        [InlineData("invalid json")]
        [InlineData("null")]
        [InlineData("[]")]
        [InlineData("{}")]
        [InlineData("{\"settings\":{\"SaveFolder\":\"MyProject\"}}")]
        [InlineData("{\"SaveFolder\":{}}")]
        [InlineData("{\"SaveFolder\":[]}")]
        [InlineData("{\"SaveFolder\":42}")]
        [InlineData("{\"SaveFolder\":false}")]
        [InlineData("{\"saveFolder\":\"MyProject\"}")]
        [InlineData("{\"SaveFolder\":\"MyProject\",}")]
        [InlineData("{\"SaveFolder\":\"MyProject\",\"Extra\":[1,2,]}")]
        [InlineData("{\"SaveFolder\":\"MyProject\",\"Extra\":{\"field\":1}")]
        [InlineData("{\"SaveFolder\":\"MyProject\",")]
        [InlineData("{\"SaveFolder\":\"MyProject\"} {}")]
        [InlineData("{\"SaveFolder\":\"MyProject\",\"JpegQuality\":\"abc\"}")]
        public void InvalidSettingsNeverBecomeWritableDefaults(string json)
        {
            File.WriteAllText(_testFilePath, json);

            var error = Assert.Throws<SettingsLoadException>(() => SettingsManager.Load(_testFilePath));

            Assert.Contains(Path.GetFileName(_testFilePath), error.Message);
            Assert.Equal(File.ReadAllBytes(_testFilePath), error.InvalidContents);
            Assert.Equal(json, File.ReadAllText(_testFilePath));
        }

        [Fact]
        public void InvalidUtf8AfterABomCannotChangeTheFolderNameToReplacementCharacters()
        {
            var bytes = System.Text.Encoding.UTF8.GetPreamble()
                .Concat(System.Text.Encoding.UTF8.GetBytes("{\"SaveFolder\":\"MyProject\"}")).ToArray();
            bytes[Array.IndexOf(bytes, (byte)'M')] = 0xff;
            File.WriteAllBytes(_testFilePath, bytes);

            var failure = Assert.Throws<SettingsLoadException>(() => SettingsManager.Load(_testFilePath));
            Assert.Equal(bytes, failure.InvalidContents);
            Assert.Equal(bytes, File.ReadAllBytes(_testFilePath));
        }

        [Fact]
        public void LockedSettingsCanBeRetriedWithoutLosingTheOriginalFolderOrQuality()
        {
            const string json = "{\"SaveFolder\":\"MyProject\",\"JpegQuality\":96}";
            File.WriteAllText(_testFilePath, json);
            using (File.Open(_testFilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var error = Assert.Throws<SettingsLoadException>(() => SettingsManager.Load(_testFilePath));
                Assert.Contains(Path.GetFileName(_testFilePath), error.Message);
                Assert.Null(error.InvalidContents);
            }

            var loaded = SettingsManager.Load(_testFilePath);
            Assert.Equal("MyProject", loaded.SaveFolder);
            Assert.Equal(96, loaded.JpegQuality);
            Assert.Equal(json, File.ReadAllText(_testFilePath));
        }

        [Fact]
        public void MissingParentIsNotTreatedAsAnEmptySettingsDirectory()
        {
            string missingParent = Path.Combine(_testFilePath, "settings.json");
            Assert.ThrowsAny<IOException>(() => SettingsManager.Load(missingParent));
            Assert.False(File.Exists(missingParent));
        }

        [Fact]
        public void OlderSettingsLoadWithoutRewritingMissingFields()
        {
            const string json = "{\"SaveFolder\":\"資料 1\",\"LegacyOption\":true}\r\n";
            File.WriteAllText(_testFilePath, json);
            var loaded = SettingsManager.Load(_testFilePath);
            Assert.Equal("資料 1", loaded.SaveFolder);
            Assert.Equal(80, loaded.JpegQuality);
            Assert.Equal(json, File.ReadAllText(_testFilePath));
        }

        [Fact]
        public void LegacyFileWithOnlyQualityKeepsItsDefaultFolder()
        {
            const string json = "{\"JpegQuality\":96}";
            File.WriteAllText(_testFilePath, json);
            var loaded = SettingsManager.Load(_testFilePath);
            Assert.Equal(@".\Screenshots", loaded.SaveFolder);
            Assert.Equal(96, loaded.JpegQuality);
            Assert.Equal(json, File.ReadAllText(_testFilePath));
        }

        [Fact]
        public void OlderFilesPreserveUnicodeEscapesAndIgnoreOtherNestedSettings()
        {
            const string json = "{\"SaveFolder\":\"資料 {1}\",\"OverlayText\":\"\\\"}\\\\\\\"\","
                + "\"Other\":{\"SaveFolder\":[]},\"JpegQuality\":96}";
            foreach (var encoding in new System.Text.Encoding[] {
                System.Text.Encoding.UTF8, System.Text.Encoding.Unicode, System.Text.Encoding.BigEndianUnicode })
            {
                File.WriteAllText(_testFilePath, json, encoding);
                var loaded = SettingsManager.Load(_testFilePath);
                Assert.Equal("資料 {1}", loaded.SaveFolder);
                Assert.Equal("\"}\\\"", loaded.OverlayText);
                Assert.Equal(96, loaded.JpegQuality);
            }
        }

        [Fact]
        public void MissingFileAfterReadFailureIsNotTreatedAsAFirstRun()
        {
            Assert.Throws<SettingsLoadException>(() =>
                SettingsManager.Load(_testFilePath, MissingSettings.ReportError));
            Assert.False(File.Exists(_testFilePath));
        }

        [Theory]
        [InlineData(0, 80)]
        [InlineData(-10, 80)]
        [InlineData(101, 80)]
        [InlineData(150, 80)]
        [InlineData(50, 50)]
        [InlineData(100, 100)]
        public void Load_JpegQualityBounds_CorrectsInvalidValues(int savedQuality, int expectedQuality)
        {
            var settings = AppSettings.Default();
            settings.JpegQuality = savedQuality;

            using (var fs = new FileStream(_testFilePath, FileMode.Create, FileAccess.Write))
            {
                new DataContractJsonSerializer(typeof(AppSettings)).WriteObject(fs, settings);
            }

            var loaded = SettingsManager.Load(_testFilePath);

            Assert.Equal(expectedQuality, loaded.JpegQuality);
        }

        [Fact]
        public void Load_EmptySaveFolder_SetsToDefault()
        {
            var settings = AppSettings.Default();
            settings.SaveFolder = "";

            using (var fs = new FileStream(_testFilePath, FileMode.Create, FileAccess.Write))
            {
                new DataContractJsonSerializer(typeof(AppSettings)).WriteObject(fs, settings);
            }

            var loaded = SettingsManager.Load(_testFilePath);

            Assert.Equal(@".\Screenshots", loaded.SaveFolder);
        }
    }
}
