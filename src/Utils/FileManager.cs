using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace PowerShot.Utils
{
    internal static class FileManager
    {
        public static string ValidateName(string name)
        {
            return FileNamingLogic.ValidateName(name);
        }

        public static bool NameExists(string directory, string fileName)
        {
            string path = Path.Combine(directory, fileName);
            return File.Exists(path) || Directory.Exists(path);
        }

        /// <summary>
        /// Saves a Bitmap to the specified directory with the given filename.
        /// Returns null on success, or an error message on failure.
        /// </summary>
        public static string SaveImage(Bitmap bitmap, string directory, string fileName, string format, long jpgQuality)
        {
            bool nameConflict;
            return SaveImage(bitmap, directory, fileName, format, jpgQuality, out nameConflict, createDirectory: true);
        }

        public static string SaveImage(Bitmap bitmap, string directory, string fileName, string format,
            long jpgQuality, out bool nameConflict, bool createDirectory)
        {
            nameConflict = false;
            try
            {
                string error = ValidateName(fileName);
                if (error != null) return error;

                if (createDirectory) Directory.CreateDirectory(directory);
                if (NameExists(directory, fileName))
                {
                    nameConflict = true;
                    return "同名のファイルまたはフォルダがあります。";
                }

                string path = Path.Combine(directory, fileName);
                try
                {
                    // Never replace another writer's image, even after the initial name check.
                    StagedFile.Write(path, stream => EncodeImage(bitmap, stream, format, jpgQuality),
                        temporary => File.Move(temporary, path));
                    return null;
                }
                catch (IOException)
                {
                    nameConflict = NameExists(directory, fileName);
                    throw;
                }
            }
            catch (Exception ex)
            {
                return string.Format("ファイルの保存に失敗しました:\n{0}", ex.Message);
            }
        }

        private static void EncodeImage(Bitmap bitmap, Stream stream, string format, long jpgQuality)
        {
            if (!format.Equals("jpg", StringComparison.OrdinalIgnoreCase))
            {
                bitmap.Save(stream, ImageFormat.Png);
                return;
            }

            var encoder = GetEncoder(ImageFormat.Jpeg);
            if (encoder == null)
            {
                bitmap.Save(stream, ImageFormat.Jpeg);
                return;
            }
            using (var parameters = new EncoderParameters(1))
            {
                parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, jpgQuality);
                bitmap.Save(stream, encoder, parameters);
            }
        }

        private static ImageCodecInfo[] _codecs;

        private static ImageCodecInfo GetEncoder(ImageFormat format)
        {
            if (_codecs == null)
                _codecs = ImageCodecInfo.GetImageEncoders();

            foreach (var codec in _codecs)
            {
                if (codec.FormatID == format.Guid)
                    return codec;
            }
            return null;
        }
    }
}
