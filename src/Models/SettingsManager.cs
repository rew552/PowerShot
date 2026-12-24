using System;
using System.IO;
using System.Runtime.Serialization.Json;

namespace PowerShot.Models
{
    public static class SettingsManager
    {
        public static AppSettings Load(string path)
        {
            if (!File.Exists(path))
            {
                var def = AppSettings.Default();
                Save(path, def);
                return def;
            }
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read))
                {
                    var serializer = new DataContractJsonSerializer(typeof(AppSettings));
                    var settings = (AppSettings)serializer.ReadObject(fs);
                    if (settings.JpegQuality <= 0 || settings.JpegQuality > 100) settings.JpegQuality = 80;
                    if (string.IsNullOrEmpty(settings.SaveFolder)) settings.SaveFolder = @".\Screenshots";
                    return settings;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("  [Error] 設定の読み込みに失敗しました: " + ex.Message);
                return AppSettings.Default();
            }
        }

        // The portable app resolves relative folders beside powershot.bat, one level above src.
        public static string ResolveSaveFolder(string scriptDir, string folder)
        {
            if (string.IsNullOrWhiteSpace(folder))
                throw new ArgumentException("保存先フォルダを入力してください。");
            string projectRoot = Path.GetDirectoryName(Path.GetFullPath(scriptDir).TrimEnd('\\', '/'));
            return Path.GetFullPath(Path.Combine(projectRoot, folder));
        }

        public static void PrepareSaveFolder(string scriptDir, string folder)
        {
            string path = ResolveSaveFolder(scriptDir, folder);
            Directory.CreateDirectory(path);

            // An existing folder can be readable but not writable. Keep the probe short for PowerShell 5.1.
            string probe = Path.Combine(path, Path.GetFileNameWithoutExtension(Path.GetRandomFileName()));
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
        }

        // Return an error to the editor without truncating the last usable settings.
        public static string Save(string path, AppSettings settings)
        {
            string temporary = null;
            try
            {
                string candidate = Path.Combine(Path.GetDirectoryName(path), Path.GetRandomFileName());
                using (var fs = new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    temporary = candidate;
                    var serializer = new DataContractJsonSerializer(typeof(AppSettings));
                    serializer.WriteObject(fs, settings);
                }
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
                temporary = null;
                return null;
            }
            catch (Exception ex)
            {
                Console.WriteLine("  [Warn] 設定の保存に失敗しました: " + ex.Message);
                return ex.Message;
            }
            finally
            {
                if (temporary != null)
                {
                    try { File.Delete(temporary); }
                    catch (Exception ex) { Console.WriteLine("  [Warn] 設定の一時ファイルを削除できません: " + ex.Message); }
                }
            }
        }
    }
}
