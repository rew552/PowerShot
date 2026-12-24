using System.IO;
using PowerShot.Models;
using PowerShot.Utils;
using Xunit;

namespace PowerShot.Tests
{
    public class RecycleBinTests
    {
        [Fact]
        public void NewlyPopulatedFolderIsCurrentUntilItsContentsChange()
        {
            var root = Directory.CreateTempSubdirectory("PowerShot_");
            try
            {
                var folder = root.CreateSubdirectory("手順");
                folder.LastWriteTimeUtc = DateTime.UtcNow.AddDays(-1);
                var listed = root.EnumerateDirectories().Single();
                File.WriteAllText(Path.Combine(folder.FullName, "first.png"), "first");
                var item = ExplorerItem.FromFileSystemInfo(listed);
                item.CaptureIdentity();
                Assert.True(item.IsCurrent());
                folder.LastWriteTimeUtc = DateTime.UtcNow.AddDays(-2);
                Assert.False(item.IsCurrent());
            }
            finally { root.Delete(true); }
        }

        [Fact]
        public void ReplacingAFileWithAFolderDuringConfirmationInvalidatesTheSelection()
        {
            var root = Directory.CreateTempSubdirectory("PowerShot_");
            try
            {
                string path = Path.Combine(root.FullName, "項目");
                File.WriteAllText(path, "original");
                var file = ExplorerItem.FromFileSystemInfo(new FileInfo(path));
                file.CaptureIdentity();
                Assert.True(file.IsCurrent());
                File.Move(path, path + ".old");
                Assert.False(file.IsCurrent());
                var folder = ExplorerItem.FromFileSystemInfo(Directory.CreateDirectory(path));
                folder.CaptureIdentity();
                Assert.False(file.IsCurrent());
                Assert.True(folder.IsCurrent());
            }
            finally { root.Delete(true); }
        }

        [Theory]
        [InlineData(0u)]
        [InlineData(0x40u)]
        public void RejectsPermanentDeletionBeforeItRuns(uint flags)
        {
            var guard = new RecycleGuard();
            Assert.True(guard.PreDeleteItem(flags, IntPtr.Zero) < 0);
            Assert.True(guard.Refused);
            Assert.Equal(0, guard.RecycledCount);
        }

        [Fact]
        public void OnlyCountsItemsTheShellConfirmsAreInTheRecycleBin()
        {
            var guard = new RecycleGuard();
            const uint recycle = 0x80;
            Assert.Equal(0, guard.PreDeleteItem(recycle, IntPtr.Zero));
            Assert.False(guard.Refused);
            Assert.Equal(0, guard.PostDeleteItem(recycle, IntPtr.Zero, 0, new IntPtr(1)));
            Assert.Equal(1, guard.RecycledCount);
            Assert.True(guard.PostDeleteItem(recycle, IntPtr.Zero, -1, IntPtr.Zero) < 0);
            Assert.True(guard.PostDeleteItem(recycle, IntPtr.Zero, 0, IntPtr.Zero) < 0);
            Assert.Equal(1, guard.RecycledCount);
        }
    }
}
