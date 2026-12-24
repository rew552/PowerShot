using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Xml;

namespace PowerShot.Models
{
    public sealed class SettingsLoadException : IOException
    {
        // Only a completely read file can be backed up and replaced from the recovery dialog.
        internal byte[] InvalidContents { get; private set; }
        internal bool CreatingFile { get; private set; }

        internal SettingsLoadException(string path, Exception cause, byte[] contents, bool creatingFile)
            : base((creatingFile ? "初期設定を保存できません。" : "設定を読み込めません。") + "\n" + path +
                "\n\n" + (contents == null ? Describe(cause) : "設定ファイルの形式が正しくありません。"), cause)
        {
            InvalidContents = contents;
            CreatingFile = creatingFile;
        }

        internal static string Describe(Exception cause)
        {
            if (cause is UnauthorizedAccessException)
                return "ファイルとフォルダへのアクセス権を確認してください。";
            if (cause is FileNotFoundException || cause is DirectoryNotFoundException)
                return "ファイルが見つかりません。元の場所に戻してから再試行してください。";
            int code = cause.HResult & 0xffff;
            if (cause is IOException && (code == 32 || code == 33)) // Sharing or lock violation
                return "ほかのアプリがファイルを使用しています。ファイルを閉じてから再試行してください。";
            return cause.Message;
        }
    }

    internal enum MissingSettings { Create, UseDefaults, ReportError }

    public static class SettingsManager
    {
        public static AppSettings Load(string path)
        {
            return Load(path, MissingSettings.Create);
        }

        internal static AppSettings Load(string path, MissingSettings onMissing)
        {
            for (int attempt = 0; ; attempt++)
            {
                byte[] contents = null;
                bool creatingFile = false;
                try
                {
                    try
                    {
                        contents = File.ReadAllBytes(path);
                    }
                    catch (FileNotFoundException)
                    {
                        // File.Exists also returns false on access errors. Only a missing file is a first run.
                        if (onMissing == MissingSettings.ReportError) throw;
                        var defaults = AppSettings.Default();
                        if (onMissing == MissingSettings.Create)
                        {
                            creatingFile = true;
                            Write(path, defaults, true, null);
                        }
                        return defaults;
                    }

                    return Deserialize(contents);
                }
                catch (Exception ex)
                {
                    bool invalid = ex is InvalidDataException || ex is XmlException || ex is DecoderFallbackException ||
                        ex is SerializationException || ex is FormatException;
                    if (attempt >= 2 || !(ex is IOException || ex is UnauthorizedAccessException || invalid))
                        throw new SettingsLoadException(path, ex, invalid ? contents : null, creatingFile);

                    // A settings editor may be replacing the file. Don't mistake a gap for a first run.
                    if (!creatingFile) onMissing = MissingSettings.ReportError;
                    Thread.Sleep(75);
                }
            }
        }

        private static string Decode(byte[] contents)
        {
            // StreamReader's BOM detection can silently replace broken bytes in the destination path.
            // Preserve support for UTF-8 and UTF-16, with or without a byte order mark.
            Encoding encoding = new UTF8Encoding(false, true);
            if (contents.Length >= 2)
            {
                if (contents[0] == 0 || (contents[0] == 0xfe && contents[1] == 0xff))
                    encoding = new UnicodeEncoding(true, false, true);
                else if (contents[1] == 0 || (contents[0] == 0xff && contents[1] == 0xfe))
                    encoding = new UnicodeEncoding(false, false, true);
            }
            return encoding.GetString(contents).TrimStart('\ufeff').Trim();
        }

        private static AppSettings Deserialize(byte[] contents)
        {
            string json = Decode(contents);
            if (!IsSingleObject(json)) throw new InvalidDataException();

            // The serializer alone converts numbers to paths and empty arrays to the default folder.
            var document = new XmlDocument { PreserveWhitespace = true };
            using (var reader = JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(json), XmlDictionaryReaderQuotas.Max))
                document.Load(reader);

            // Accept older, sparse settings, but never treat an unrelated JSON object as a first run.
            bool recognized = false;
            foreach (XmlElement member in document.DocumentElement.ChildNodes)
            {
                if (!recognized)
                {
                    var property = typeof(AppSettings).GetProperty(member.Name);
                    recognized = property != null && property.IsDefined(typeof(DataMemberAttribute), false);
                }
                if (string.Equals(member.Name, "SaveFolder", StringComparison.OrdinalIgnoreCase) &&
                    (member.Name != "SaveFolder" || member.GetAttribute("type") != "string"))
                    throw new InvalidDataException();
            }
            if (!recognized) throw new InvalidDataException();

            using (var reader = new XmlNodeReader(document.DocumentElement))
            {
                var serializer = new DataContractJsonSerializer(typeof(AppSettings));
                var settings = (AppSettings)serializer.ReadObject(reader);
                if (settings.JpegQuality <= 0 || settings.JpegQuality > 100) settings.JpegQuality = 80;
                if (string.IsNullOrEmpty(settings.SaveFolder)) settings.SaveFolder = @".\Screenshots";
                return settings;
            }
        }

        // DataContractJsonSerializer accepts truncated objects, trailing commas and multiple roots.
        private static bool IsSingleObject(string json)
        {
            if (json.Length == 0 || json[0] != '{') return false;
            int depth = 0;
            bool quoted = false;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (quoted && c == '\\') i++;
                else if (c == '"') quoted = !quoted;
                else if (!quoted && (c == '{' || c == '[')) depth++;
                else if (!quoted && (c == '}' || c == ']'))
                {
                    int previous = i - 1;
                    while (char.IsWhiteSpace(json[previous])) previous--;
                    if (json[previous] == ',') return false;
                    if (--depth == 0) return c == '}' && i == json.Length - 1;
                }
            }
            return false;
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
            try
            {
                Write(path, settings, false, null);
                return null;
            }
            catch (Exception ex)
            {
                Console.WriteLine("  [Warn] 設定の保存に失敗しました: " + ex.Message);
                return ex.Message;
            }
        }

        internal static string Recover(string path, AppSettings settings, byte[] invalidContents)
        {
            if (invalidContents == null) throw new ArgumentNullException("invalidContents");
            return Write(path, settings, false, invalidContents);
        }

        private static bool Matches(Stream current, byte[] expected)
        {
            if (current.Length != expected.Length) return false;
            foreach (byte b in expected)
                if (current.ReadByte() != b) return false;
            return true;
        }

        private static string Write(string path, AppSettings settings, bool createNew, byte[] invalidContents)
        {
            string temporary = null;
            try
            {
                string directory = Path.GetDirectoryName(path);
                string candidate = Path.Combine(directory, Path.GetRandomFileName());
                using (var fs = new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    temporary = candidate;
                    var serializer = new DataContractJsonSerializer(typeof(AppSettings));
                    serializer.WriteObject(fs, settings);
                }

                string backup = null;
                if (invalidContents != null)
                {
                    backup = Path.ChangeExtension(path, ".bak");
                    while (File.Exists(backup) || Directory.Exists(backup))
                        backup = Path.Combine(directory, Path.ChangeExtension(Path.GetRandomFileName(), ".bak"));

                    // Deny in-place edits during the check, but allow File.Replace to move the original to the backup.
                    using (var current = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                    {
                        if (!Matches(current, invalidContents))
                            throw new IOException("設定ファイルが変更されました。再読み込みしてください。");
                        File.Replace(temporary, path, backup);
                    }
                }
                else if (createNew || !File.Exists(path)) File.Move(temporary, path);
                else File.Replace(temporary, path, null);
                temporary = null;
                return backup;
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
