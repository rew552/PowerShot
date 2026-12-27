using Microsoft.Win32.SafeHandles;
using PowerShot.Utils;

namespace PowerShot.Models
{
    // A folder is chosen once. An automatic list refresh must not silently adopt its replacement.
    internal sealed class SaveFolder
    {
        internal string FullPath { get; private set; }
        private readonly NativeMethods.FileIdInfo? _id;
        private readonly long? _created;

        internal SaveFolder(string path)
        {
            FullPath = path;
            using (var handle = NativeMethods.OpenDirectory(path, false))
            {
                if (handle.IsInvalid) return;
                _id = NativeMethods.ReadFileId(handle);
                // Some network shares do not supply file IDs.
                if (!_id.HasValue) _created = NativeMethods.ReadCreationTime(handle);
            }
        }

        internal SafeFileHandle OpenForSave()
        {
            var handle = NativeMethods.OpenDirectory(FullPath, true);
            if (!handle.IsInvalid && (_id.HasValue
                ? _id.Equals(NativeMethods.ReadFileId(handle))
                : _created.HasValue && _created == NativeMethods.ReadCreationTime(handle)))
                return handle;
            handle.Dispose();
            return null;
        }
    }
}
