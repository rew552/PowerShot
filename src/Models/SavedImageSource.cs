using System;
using System.Collections.Generic;
using System.IO;
using PowerShot.Utils;

namespace PowerShot.Models
{
    // A rename changes the path and change time but not the volume and file ID.
    internal sealed class SavedImageSource
    {
        private readonly HashSet<NativeMethods.FileIdInfo> _ids = new HashSet<NativeMethods.FileIdInfo>();

        internal string FullPath { get; private set; }

        internal SavedImageSource(FileStream stream, string saveFolder)
        {
            FullPath = stream.Name;
            var id = NativeMethods.ReadFileId(stream.SafeFileHandle);
            if (id.HasValue) _ids.Add(id.Value);

            // Only ancestors below the save root can be selected in the editor.
            string root = saveFolder.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            string folder = Path.GetDirectoryName(FullPath);
            while (folder != null && folder.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                var identity = NativeMethods.ReadFileIdentity(folder);
                if (identity.HasValue) _ids.Add(identity.Value.Id);
                folder = Path.GetDirectoryName(folder);
            }
        }

        internal bool Protects(ExplorerItem item)
        {
            var id = item.FileId;
            return (id.HasValue && _ids.Contains(id.Value)) ||
                string.Equals(item.FullPath, FullPath, StringComparison.OrdinalIgnoreCase) ||
                (item.IsDirectory && FullPath.StartsWith(item.FullPath + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase));
        }
    }
}
