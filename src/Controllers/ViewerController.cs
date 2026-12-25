using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Runtime.Serialization.Json;
using PowerShot.Models;
using PowerShot.Utils;

namespace PowerShot.Controllers
{
    public static class ViewerController
    {
        private const string FolderDataMarker = "\"[[FOLDER_DATA]]\"";
        private static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif" };

        internal static bool SupportsPreview(string path)
        {
            return Array.IndexOf(ImageExtensions, Path.GetExtension(path).ToLowerInvariant()) >= 0;
        }

        public static void Run(string projectDir, bool requireExisting = false)
        {
            OpenPage(BuildStandalonePage(projectDir, requireExisting));
        }

        internal static string BuildStandalonePage(string projectDir, bool requireExisting = false)
        {
            string srcDir = Path.Combine(projectDir, "src");
            var settings = SettingsManager.Load(Path.Combine(srcDir, "settings.json"),
                requireExisting ? MissingSettings.ReportError : MissingSettings.UseDefaults);
            return BuildPage(srcDir, settings.SaveFolder);
        }

        // Shared by the standalone launcher and the tray. The tray scans on a worker thread.
        internal static string BuildPage(string srcDir, string saveFolder)
        {
            string templatePath = Path.Combine(srcDir, "Views", "viewer_template.html");
            if (!File.Exists(templatePath))
                throw new FileNotFoundException("viewer_template.html が見つかりません。", templatePath);

            string template = File.ReadAllText(templatePath);
            if (!template.Contains(FolderDataMarker))
                throw new InvalidDataException("viewer_template.html に画像一覧の挿入位置が見つかりません。");

            string folder = SettingsManager.ResolveSaveFolder(srcDir, saveFolder);
            var root = ScanDirectory(Directory.CreateDirectory(folder));
            string html = template.Replace(FolderDataMarker, Serialize(root));
            string path = Path.Combine(srcDir, ".powershot_viewer.html");
            StagedFile.Write(path, stream =>
            {
                using (var writer = new StreamWriter(stream, Encoding.UTF8)) writer.Write(html);
            }, temporary =>
            {
                File.SetAttributes(temporary, FileAttributes.Hidden);
                StagedFile.ReplaceOrCreate(temporary, path);
            });
            return path;
        }

        private static string Serialize(FolderNode root)
        {
            using (var stream = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(FolderNode)).WriteObject(stream, root);
                return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
            }
        }

        internal static void OpenPage(string path)
        {
            using (Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })) { }
        }

        private static string FileUrl(string path)
        {
            // Escape literal percent sequences and fragments before parsing a Unicode file URI.
            string escaped = path.Replace('\\', '/').Replace("%", "%25").Replace("#", "%23");
            string prefix = escaped.StartsWith("//", StringComparison.Ordinal) ? "file:" : "file:///";
            return new Uri(prefix + escaped).AbsoluteUri;
        }

        internal static FolderNode ScanDirectory(DirectoryInfo dir)
        {
            FolderNode node = new FolderNode
            {
                Name = dir.Name,
                Path = FileUrl(dir.FullName)
            };

            // A failed root scan must not replace the last page with an empty one.
            // Finish enumerating each parent before descending into its children.
            foreach (var childDir in dir.GetDirectories())
            {
                try { node.Children.Add(ScanDirectory(childDir)); }
                catch (Exception ex)
                {
                    // Keep accessible siblings when one child disappears or denies access.
                    if (!(ex is IOException) && !(ex is UnauthorizedAccessException)) throw;
                    Console.WriteLine("  [Warn] サブフォルダを読み込めません: " + ex.Message);
                }
            }

            foreach (var file in dir.EnumerateFiles())
            {
                if (!SupportsPreview(file.Name)) continue;
                node.Files.Add(new FileItem
                {
                    Name = file.Name,
                    Path = FileUrl(file.FullName),
                    Date = file.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    Size = file.Length
                });
            }
            return node;
        }
    }
}

