using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;

namespace PowerShot.Utils
{
    // One snapshot per folder, populated from the unfiltered directory listing.
    internal sealed class SequenceManager
    {
        private readonly Dictionary<string, BigInteger> _maximum =
            new Dictionary<string, BigInteger>(StringComparer.OrdinalIgnoreCase);
        private readonly string _directory;
        private DateTime? _lastWrite;

        internal SequenceManager(string directory)
        {
            _directory = directory;
            // Take the stamp before enumeration. A change during the scan invalidates the snapshot.
            _lastWrite = LastWrite(directory);
        }

        private static DateTime? LastWrite(string directory)
        {
            try { return Directory.GetLastWriteTimeUtc(directory); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        internal bool IsCurrent(string directory)
        {
            return _lastWrite.HasValue && string.Equals(directory, _directory, StringComparison.OrdinalIgnoreCase)
                && LastWrite(directory) == _lastWrite;
        }

        internal void Include(string name)
        {
            int split = name.LastIndexOf('_');
            if (split <= 0 || !FileNamingLogic.CanEdit(name)) return;
            int length = name.LastIndexOf('.') - split - 1;
            BigInteger number;
            if (length <= 0 || !BigInteger.TryParse(name.Substring(split + 1, length),
                NumberStyles.None, CultureInfo.InvariantCulture, out number)) return;

            string prefix = name.Substring(0, split);
            BigInteger previous;
            if (!_maximum.TryGetValue(prefix, out previous) || previous < number)
                _maximum[prefix] = number;
        }

        internal BigInteger Next(string prefix)
        {
            BigInteger maximum;
            return !string.IsNullOrWhiteSpace(prefix) && _maximum.TryGetValue(prefix, out maximum)
                ? maximum + 1 : BigInteger.One;
        }

        public static BigInteger GetNextSequence(string directoryPath, string prefix, string optionName)
        {
            if (string.IsNullOrWhiteSpace(prefix) || !Directory.Exists(directoryPath))
                return BigInteger.One;
            return ReadDirectory(directoryPath).Next(prefix + (string.IsNullOrWhiteSpace(optionName) ? "" : "_" + optionName));
        }

        internal static SequenceManager ReadDirectory(string directoryPath)
        {
            var numbers = new SequenceManager(directoryPath);
            try
            {
                // Include directories because they can occupy an image's destination too.
                foreach (string path in Directory.EnumerateFileSystemEntries(directoryPath))
                    numbers.Include(Path.GetFileName(path));
            }
            catch (Exception ex)
            {
                numbers._lastWrite = null; // A partial read cannot be reused as a complete snapshot.
                Console.WriteLine("  [Error] 次の連番の取得に失敗しました: " + ex.Message);
            }
            return numbers;
        }
    }
}
