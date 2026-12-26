using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using PowerShot.Models;

namespace PowerShot.Controllers
{
    // Only file metadata crosses the directory scan. Images are opened one at a time on selection.
    internal static class ViewerFiles
    {
        internal static bool CanEdit(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".png" || ext == ".jpg" || ext == ".jpeg";
        }

        internal static bool SupportsPreview(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return CanEdit(path) || ext == ".gif" || ext == ".bmp";
        }

        internal static List<ExplorerItem> Scan(string directory, bool recursive, CancellationToken token)
        {
            var root = new DirectoryInfo(directory);
            string prefix = root.FullName.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            var entries = new List<ExplorerItem>();
            var pending = new Stack<DirectoryInfo>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                var folder = pending.Pop();
                try
                {
                    foreach (var info in folder.EnumerateFileSystemInfos())
                    {
                        token.ThrowIfCancellationRequested();
                        var child = info as DirectoryInfo;
                        if (child != null)
                        {
                            // Do not follow junctions back to an ancestor or outside the search root.
                            if ((child.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                            if (recursive) pending.Push(child);
                            if (folder == root) entries.Add(ExplorerItem.FromFileSystemInfo(child));
                        }
                        else if (SupportsPreview(info.Name))
                        {
                            var item = ExplorerItem.FromFileSystemInfo(info);
                            if (folder != root) item.RelativePath = item.FullPath.Substring(prefix.Length);
                            entries.Add(item);
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (folder == root || !(ex is IOException || ex is UnauthorizedAccessException)) throw;
                    Console.WriteLine("  [Warn] サブフォルダを読み込めません: " + ex.Message);
                }
            }
            return entries;
        }

        internal static List<ExplorerItem> Filter(IEnumerable<ExplorerItem> entries, string text, int sort)
        {
            var names = StringComparer.OrdinalIgnoreCase;
            var folders = entries.Where(item => item.IsDirectory).OrderBy(item => item.Name, names);
            var images = entries.Where(item => !item.IsDirectory &&
                item.Name.IndexOf(text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0);
            IOrderedEnumerable<ExplorerItem> ordered;
            switch (sort)
            {
                case 1: ordered = images.OrderByDescending(item => item.Name, names); break;
                case 2: ordered = images.OrderByDescending(item => item.LastModified); break;
                case 3: ordered = images.OrderBy(item => item.LastModified); break;
                default: ordered = images.OrderBy(item => item.Name, names); break;
            }
            return folders.Concat(ordered.ThenBy(item => item.DisplayName, names)).ToList();
        }
    }
}
