using System;
using System.Globalization;
using System.IO;
using System.Numerics;

namespace PowerShot.Utils
{
    internal static class SequenceManager
    {
        // The input width is a minimum. Existing names may already have more digits.
        public static BigInteger GetNextSequence(string directoryPath, string prefix, string optionName)
        {
            if (string.IsNullOrWhiteSpace(prefix) || !Directory.Exists(directoryPath))
                return BigInteger.One;

            string start = prefix + (string.IsNullOrWhiteSpace(optionName) ? "" : "_" + optionName) + "_";
            var maximum = BigInteger.Zero;
            try
            {
                // Include directories because they can occupy an image's destination too.
                foreach (string path in Directory.EnumerateFileSystemEntries(directoryPath))
                {
                    string name = Path.GetFileName(path);
                    if (!name.StartsWith(start, StringComparison.OrdinalIgnoreCase)) continue;
                    string extension = Path.GetExtension(name);
                    if (!extension.Equals(".png", StringComparison.OrdinalIgnoreCase) &&
                        !extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase)) continue;

                    int length = name.Length - start.Length - extension.Length;
                    BigInteger sequence;
                    if (length > 0 && BigInteger.TryParse(name.Substring(start.Length, length),
                        NumberStyles.None, CultureInfo.InvariantCulture, out sequence))
                        maximum = BigInteger.Max(maximum, sequence);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("  [Error] 次の連番の取得に失敗しました: " + ex.Message);
            }
            return maximum + 1;
        }
    }
}
