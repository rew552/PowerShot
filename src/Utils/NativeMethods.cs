using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PowerShot.Utils
{
    internal static class NativeMethods
    {
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool AddClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll")]
        public static extern uint GetClipboardSequenceNumber();

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        // Windows 10 1607+ (build 14393). DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        public static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new IntPtr(-4);

        [DllImport("user32.dll")]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        public const int WM_CLIPBOARDUPDATE = 0x031D;
        public const int WM_HOTKEY = 0x0312;
        public const uint MOD_SHIFT = 0x0004;
        public const uint VK_SNAPSHOT = 0x2C;

        // SHGetFileInfo for system icons
        [DllImport("shell32.dll", CharSet = CharSet.Auto)]
        public static extern IntPtr SHGetFileInfo(
            string pszPath, uint dwFileAttributes,
            ref SHFILEINFO psfi, uint cbSizeFileInfo, uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        public struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        public const uint SHGFI_ICON = 0x100;
        public const uint SHGFI_SMALLICON = 0x1;
        public const uint SHGFI_USEFILEATTRIBUTES = 0x10;
        public const uint FILE_ATTRIBUTE_NORMAL = 0x80;
        public const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;

        // FILE_ID_INFO identifies the entry itself even if another file inherits its timestamps.
        [StructLayout(LayoutKind.Sequential)]
        internal struct FileIdInfo
        {
            public ulong VolumeSerialNumber;
            public ulong IdLow;
            public ulong IdHigh;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FileBasicInfo
        {
            public long CreationTime;
            public long LastAccessTime;
            public long LastWriteTime;
            public long ChangeTime;
            public uint FileAttributes;
        }

        internal struct FileIdentity
        {
            public FileIdInfo Id;
            public long ChangeTime;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string name, uint access, FileShare share,
            IntPtr security, FileMode mode, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int infoClass,
            out FileIdInfo info, uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int infoClass,
            out FileBasicInfo info, uint size);

        internal static FileIdInfo? ReadFileId(SafeFileHandle handle)
        {
            const int fileIdInfo = 18;
            FileIdInfo id;
            if (handle.IsInvalid || !GetFileInformationByHandleEx(handle, fileIdInfo, out id,
                (uint)Marshal.SizeOf(typeof(FileIdInfo))) || (id.IdLow == 0 && id.IdHigh == 0))
                return null;
            return id;
        }

        private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;

        private static FileBasicInfo? ReadBasicInfo(SafeFileHandle handle)
        {
            const int fileBasicInfo = 0;
            FileBasicInfo info;
            if (handle.IsInvalid || !GetFileInformationByHandleEx(handle, fileBasicInfo, out info,
                (uint)Marshal.SizeOf(typeof(FileBasicInfo)))) return null;
            return info;
        }

        internal static long? ReadCreationTime(SafeFileHandle handle)
        {
            var basic = ReadBasicInfo(handle);
            if (!basic.HasValue || basic.Value.CreationTime <= 0) return null;
            return basic.Value.CreationTime;
        }

        // Follow the actual save target. Permit renames during editing, but not while writing.
        internal static SafeFileHandle OpenDirectory(string path, bool saving)
        {
            // Creating a file need not grant permission to list its siblings. A metadata-only
            // handle would not prevent a rename even with FileShare.Delete excluded.
            const uint FILE_ADD_FILE = 2;
            var share = saving ? FileShare.ReadWrite : FileShare.ReadWrite | FileShare.Delete;
            return CreateFile(path, saving ? FILE_ADD_FILE : 0, share, IntPtr.Zero,
                FileMode.Open, FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
        }

        internal static FileIdentity? ReadFileIdentity(string path)
        {
            const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
            // Request metadata only. Open directories and links without following the last link.
            using (var handle = CreateFile(path, 0, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero,
                FileMode.Open, FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero))
            {
                var id = ReadFileId(handle);
                if (!id.HasValue) return null;

                // Copying over a file can keep its ID, creation time and last write time.
                var basic = ReadBasicInfo(handle);
                if (!basic.HasValue) return null;
                return new FileIdentity { Id = id.Value, ChangeTime = basic.Value.ChangeTime };
            }
        }
    }
}
