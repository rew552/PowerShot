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
        internal string RelativePath { get; set; }
        public string DisplayName { get { return RelativePath ?? Name; } }
        public bool IsDirectory { get; set; }
        public DateTime LastModified { get; set; }
        private DateTime CreatedUtc { get; set; }
        private long Size { get; set; }
        private NativeMethods.FileIdentity? _identity;
        internal NativeMethods.FileIdInfo? FileId
        {
            get { return _identity.HasValue ? _identity.Value.Id : (NativeMethods.FileIdInfo?)null; }
        }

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

        // Only selections and the context menu target need an ID. Never retain a file handle.
        internal void CaptureIdentity()
        {
            _identity = NativeMethods.ReadFileIdentity(FullPath);
        }

        // The list can recapture a row's identity. Keep the preview tied to the original selection.
        internal ExplorerItem Snapshot()
        {
            return (ExplorerItem)MemberwiseClone();
        }

        public bool Matches(ExplorerItem other)
        {
            return _identity.HasValue && _identity.Equals(other._identity) &&
                FullPath == other.FullPath && IsDirectory == other.IsDirectory &&
                LastModified == other.LastModified && CreatedUtc == other.CreatedUtc && Size == other.Size;
        }

        public bool IsCurrent()
        {
            FileSystemInfo info = IsDirectory ? (FileSystemInfo)new DirectoryInfo(FullPath) : new FileInfo(FullPath);
            if (!info.Exists) return false;
            var current = FromFileSystemInfo(info);
            current.CaptureIdentity();
            return Matches(current);
        }

        internal bool CanReuseName(ExplorerItem listed)
        {
            if (IsDirectory || listed.IsDirectory || FullPath != listed.FullPath) return false;
            // Check the file itself in case a replacement has not reached the watcher yet.
            if (_identity.HasValue) return IsCurrent();
            // Without file IDs, never transfer a menu action to a newly loaded row.
            return ReferenceEquals(this, listed) && File.Exists(FullPath);
        }
    }
}
