using System;
using System.IO;

namespace PowerShot.Utils
{
    // Close a complete file before publishing it in the same directory.
    // A failed CreateNew must never give us ownership of an existing file.
    internal static class StagedFile
    {
        internal static void Write(string destination, Action<Stream> write, Action<string> publish,
            string temporaryName = null)
        {
            // Even a temporary path must fit the Windows PowerShell 5.1 path limit.
            if (temporaryName == null)
            {
                string random = "~" + Path.GetRandomFileName().Replace(".", "");
                temporaryName = random.Substring(0, Math.Min(random.Length, Path.GetFileName(destination).Length));
            }
            string temporary = Path.Combine(Path.GetDirectoryName(destination), temporaryName);
            bool owned = false;
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    owned = true;
                    write(stream);
                }
                publish(temporary);
                owned = false;
            }
            finally
            {
                if (owned)
                {
                    try { File.Delete(temporary); }
                    catch (Exception ex) { Console.WriteLine("  [Warn] 一時ファイルの削除に失敗しました: " + ex.Message); }
                }
            }
        }

        // For replaceable outputs only. Captures and recovery backups always use File.Move.
        internal static void ReplaceOrCreate(string temporary, string destination)
        {
            if (File.Exists(destination)) File.Replace(temporary, destination, null);
            else File.Move(temporary, destination);
        }
    }
}
