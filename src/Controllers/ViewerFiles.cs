using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using PowerShot.Models;
using PowerShot.Utils;

namespace PowerShot.Controllers
{
    // Only file metadata crosses the directory scan. Images are opened one at a time on selection.
    internal sealed class ViewerFiles
    {
        internal List<ExplorerItem> Entries { get; private set; }
        private int _sortedBy = -1;
        internal int SkippedFolders { get; private set; }
        private readonly Dictionary<string, SequenceManager> _sequences =
            new Dictionary<string, SequenceManager>(StringComparer.OrdinalIgnoreCase);

        internal ViewerFiles()
        {
            Entries = new List<ExplorerItem>();
        }

        internal SequenceManager SequencesFor(string folder)
        {
            SequenceManager numbers;
            return _sequences.TryGetValue(folder, out numbers) ? numbers : null;
        }

        internal static bool SupportsPreview(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return FileNamingLogic.CanEdit(path) || ext == ".gif" || ext == ".bmp";
        }

        internal static ViewerFiles Scan(string directory, bool recursive, CancellationToken token, int sort = 0)
        {
            var root = new DirectoryInfo(directory);
            string prefix = root.FullName.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            var result = new ViewerFiles();
            var pending = new Stack<DirectoryInfo>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                var folder = pending.Pop();
                try
                {
                    var numbers = new SequenceManager(folder.FullName);
                    foreach (var info in folder.EnumerateFileSystemInfos())
                    {
                        token.ThrowIfCancellationRequested();
                        numbers.Include(info.Name);
                        var child = info as DirectoryInfo;
                        if (child != null)
                        {
                            // Do not follow junctions back to an ancestor or outside the search root.
                            if ((child.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                            if (recursive) pending.Push(child);
                            if (folder == root) result.Entries.Add(ExplorerItem.FromFileSystemInfo(child));
                        }
                        else if (SupportsPreview(info.Name))
                        {
                            var item = ExplorerItem.FromFileSystemInfo(info);
                            if (folder != root) item.RelativePath = item.FullPath.Substring(prefix.Length);
                            result.Entries.Add(item);
                        }
                    }
                    result._sequences[folder.FullName] = numbers;
                }
                catch (Exception ex)
                {
                    if (folder == root || !(ex is IOException || ex is UnauthorizedAccessException)) throw;
                    result.SkippedFolders++;
                    Console.WriteLine("  [Warn] サブフォルダを読み込めません: " + ex.Message);
                }
            }
            token.ThrowIfCancellationRequested();
            result.Sort(sort);
            return result;
        }

        internal List<ExplorerItem> Filter(string text, int sort)
        {
            if (_sortedBy != sort) Sort(sort);
            text = text.Trim();
            return Entries.Where(item => item.IsDirectory ||
                item.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        }

        // Sorting is independent of the search text. Do it once per scan or order change.
        private void Sort(int sort)
        {
            var names = FileNamingLogic.NameOrder;
            var folders = Entries.Where(item => item.IsDirectory).OrderBy(item => item.Name, names);
            var images = Entries.Where(item => !item.IsDirectory);
            IOrderedEnumerable<ExplorerItem> ordered;
            switch (sort)
            {
                case 1: ordered = images.OrderByDescending(item => item.Name, names); break;
                case 2: ordered = images.OrderByDescending(item => item.LastModified); break;
                case 3: ordered = images.OrderBy(item => item.LastModified); break;
                default: ordered = images.OrderBy(item => item.Name, names); break;
            }
            Entries = folders.Concat(ordered.ThenBy(item => item.DisplayName, names)).ToList();
            _sortedBy = sort;
        }
    }
}
