using System;
using System.Collections.Generic;
using System.IO;
using System.Drawing;
using System.Windows.Media.Imaging;
using PowerShot.Utils;

namespace PowerShot.Models
{
    // A rename changes the path and change time but not the volume and file ID.
    internal sealed class SavedImageSource
    {
        private readonly HashSet<NativeMethods.FileIdInfo> _ids = new HashSet<NativeMethods.FileIdInfo>();

        internal string FullPath { get; private set; }
        internal SaveFolder Folder { get; private set; }

        internal SavedImageSource(FileStream stream, string saveFolder)
        {
            FullPath = stream.Name;
            Folder = new SaveFolder(Path.GetDirectoryName(FullPath));
            var id = NativeMethods.ReadFileId(stream.SafeFileHandle);
            if (id.HasValue) _ids.Add(id.Value);

            // Only ancestors below the save root can be selected in the editor.
            string root = saveFolder.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            string folder = Folder.FullPath;
            while (folder != null && folder.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                var identity = NativeMethods.ReadFileIdentity(folder);
                if (identity.HasValue) _ids.Add(identity.Value.Id);
                folder = Path.GetDirectoryName(folder);
            }
        }

        internal static Bitmap Load(string path, string folder, out SavedImageSource source)
        {
            if (!FileNamingLogic.CanEdit(path))
                throw new NotSupportedException("PNG または JPEG の画像を選んでください。");

            // Decode only the requested format and copy its pixels into an editable 32-bit bitmap.
            // Indexed PNGs cannot be drawn on directly. Never keep the input stream in the editor.
            using (var stream = File.OpenRead(path))
            {
                source = new SavedImageSource(stream, folder);
                try
                {
                    const BitmapCreateOptions options = BitmapCreateOptions.PreservePixelFormat;
                    BitmapDecoder decoder;
                    if (Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
                        decoder = new PngBitmapDecoder(stream, options, BitmapCacheOption.OnLoad);
                    else
                        decoder = new JpegBitmapDecoder(stream, options, BitmapCacheOption.OnLoad);
                    return BitmapInterop.ToBitmap(decoder.Frames[0]);
                }
                catch (Exception ex)
                {
                    if (!(ex is FileFormatException || ex is NotSupportedException ||
                        ex is System.Runtime.InteropServices.COMException)) throw;
                    throw new InvalidDataException("PNG・JPEG の形式と拡張子が合っているか、ファイルが破損していないか確認してください。", ex);
                }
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
