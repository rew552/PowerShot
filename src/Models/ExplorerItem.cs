using System;
using System.IO;
using System.Windows.Media;
using PowerShot.Utils;

namespace PowerShot.Models
{
    public class ExplorerItem
    {
        private ImageSource _icon;
        public ImageSource Icon
        {
            get
            {
                if (_icon == null) _icon = IconHelper.GetIcon(FullPath, IsDirectory);
                return _icon;
            }
        }
        public string Name { get; set; }
        public string FullPath { get; set; }
        public bool IsDirectory { get; set; }
        public DateTime LastModified { get; set; }
        private DateTime CreatedUtc { get; set; }
        private long Size { get; set; }

        public static ExplorerItem FromFileSystemInfo(FileSystemInfo info)
        {
            var file = info as FileInfo;
            // Directory enumeration can still report the creation timestamp after a child was added.
            if (info is DirectoryInfo) info.Refresh();
            return new ExplorerItem
            {
                Name = info.Name,
                FullPath = info.FullName,
                IsDirectory = info is DirectoryInfo,
                LastModified = info.LastWriteTime,
                CreatedUtc = info.CreationTimeUtc,
                Size = file == null ? 0 : file.Length
            };
        }

        public bool Matches(ExplorerItem other)
        {
            return FullPath == other.FullPath && IsDirectory == other.IsDirectory &&
                LastModified == other.LastModified && CreatedUtc == other.CreatedUtc && Size == other.Size;
        }

        public bool IsCurrent()
        {
            FileSystemInfo info = IsDirectory ? (FileSystemInfo)new DirectoryInfo(FullPath) : new FileInfo(FullPath);
            return info.Exists && Matches(FromFileSystemInfo(info));
        }
    }
}
