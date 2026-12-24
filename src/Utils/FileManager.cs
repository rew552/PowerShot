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
            return SaveImage(bitmap, directory, fileName, format, jpgQuality, out nameConflict);
        }

        public static string SaveImage(Bitmap bitmap, string directory, string fileName, string format,
            long jpgQuality, out bool nameConflict)
        {
            nameConflict = false;
            string tempPath = null;
            try
            {
                string error = ValidateName(fileName);
                if (error != null) return error;

                Directory.CreateDirectory(directory);
                if (NameExists(directory, fileName))
                {
                    nameConflict = true;
                    return "同名のファイルまたはフォルダがあります。";
                }

                // Windows PowerShell 5.1 can reject a longer temporary path even if the final path fits.
                string tempName = "~" + Path.GetRandomFileName().Replace(".", "");
                if (tempName.Length > fileName.Length) tempName = tempName.Substring(0, fileName.Length);
                string candidate = Path.Combine(directory, tempName);
                using (var stream = new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    // Only clean up a file we actually created.
                    tempPath = candidate;
                    EncodeImage(bitmap, stream, format, jpgQuality);
                }

                try
                {
                    // Same directory, no replacement even if another writer won the race.
                    File.Move(tempPath, Path.Combine(directory, fileName));
                    tempPath = null;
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
            finally
            {
                if (tempPath != null)
                {
                    try { File.Delete(tempPath); }
                    catch (Exception ex) { Console.WriteLine("  [Warn] 一時ファイルの削除に失敗しました: " + ex.Message); }
                }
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
