using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Runtime.Serialization.Json;
using PowerShot.Models;


namespace PowerShot.Controllers
{
    public static class ViewerController
    {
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

            string folder = SettingsManager.ResolveSaveFolder(srcDir, saveFolder);
            FolderNode rootNode = ScanDirectory(Directory.CreateDirectory(folder));
            string json;
            using (var ms = new MemoryStream())
            {
                var serializer = new DataContractJsonSerializer(typeof(FolderNode));
                serializer.WriteObject(ms, rootNode);
                json = Encoding.UTF8.GetString(ms.ToArray());
            }

            string html = File.ReadAllText(templatePath).Replace("\"[[FOLDER_DATA]]\"", json);
            string outPath = Path.Combine(srcDir, ".powershot_viewer.html");
            if (File.Exists(outPath))
            {
                File.SetAttributes(outPath, FileAttributes.Normal);
                File.Delete(outPath);
            }

            File.WriteAllText(outPath, html, Encoding.UTF8);
            File.SetAttributes(outPath, FileAttributes.Hidden);
            return outPath;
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

        private static FolderNode ScanDirectory(DirectoryInfo dir)
        {
            FolderNode node = new FolderNode
            {
                Name = dir.Name,
                Path = FileUrl(dir.FullName)
            };
            
            try
            {
                foreach (var childDir in dir.GetDirectories())
                {
                    node.Children.Add(ScanDirectory(childDir));
                }
                
                foreach (var file in dir.GetFiles("*.*"))
                {
                    string ext = file.Extension.ToLower();
                    if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".gif")
                    {
                        node.Files.Add(new FileItem
                        {
                            Name = file.Name,
                            Path = FileUrl(file.FullName),
                            Date = file.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss"),
                            Size = file.Length
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("  [Error] ディレクトリの走査中にエラーが発生しました: " + ex.Message);
            }
            
            return node;
        }
    }
}

