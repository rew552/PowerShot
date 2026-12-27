using System;
using System.Collections.Generic;
using System.IO;

namespace PowerShot.Utils
{
    public static class FileNamingLogic
    {
        internal const string TimestampFormat = "yyyyMMdd_HHmmss";
        internal static readonly IComparer<string> NameOrder = Comparer<string>.Create(CompareNames);

        internal static bool CanEdit(string path)
        {
            string ext = Path.GetExtension(path);
            return string.Equals(ext, ".png", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ext, ".jpg", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ext, ".jpeg", StringComparison.OrdinalIgnoreCase);
        }

        // Compare digit runs by magnitude, without a fixed width or an integer overflow.
        private static int CompareNames(string a, string b)
        {
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (IsDigit(a[i]) && IsDigit(b[j]))
                {
                    while (i < a.Length && a[i] == '0') i++;
                    while (j < b.Length && b[j] == '0') j++;
                    int startA = i, startB = j;
                    while (i < a.Length && IsDigit(a[i])) i++;
                    while (j < b.Length && IsDigit(b[j])) j++;
                    int length = i - startA;
                    int order = length.CompareTo(j - startB);
                    if (order != 0) return order;
                    order = string.CompareOrdinal(a, startA, b, startB, length);
                    if (order != 0) return order;
                }
                else
                {
                    int order = char.ToUpperInvariant(a[i++]).CompareTo(char.ToUpperInvariant(b[j++]));
                    if (order != 0) return order;
                }
            }
            int remaining = (a.Length - i).CompareTo(b.Length - j);
            return remaining != 0 ? remaining : StringComparer.OrdinalIgnoreCase.Compare(a, b);
        }

        private static bool IsDigit(char c) { return c >= '0' && c <= '9'; }

        public static readonly char[] ForbiddenChars = new char[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' };

        public static string ValidateName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;

            int index = name.IndexOfAny(ForbiddenChars);
            if (index >= 0)
            {
                return string.Format("ファイル名に使用できない文字が含まれています: '{0}'\n禁則文字: \\ / : * ? \" < > |", name[index]);
            }

            index = name.IndexOfAny(Path.GetInvalidFileNameChars());
            if (index >= 0)
            {
                return string.Format("ファイル名に使用できない文字が含まれています: (Code: {0})", (int)name[index]);
            }

            return null;
        }

        public static string GenerateFileName(string prefix, string optionName, string seqStr, string format)
        {
            return GenerateFileName(prefix, optionName, seqStr, format, DateTime.Now);
        }

        public static string GenerateFileName(string prefix, string optionName, string seqStr, string format, DateTime timestamp)
        {
            string ext = format.ToLowerInvariant();

            if (string.IsNullOrWhiteSpace(prefix) && string.IsNullOrWhiteSpace(optionName))
            {
                return string.Format("SS_{0}.{1}", timestamp.ToString(TimestampFormat), ext);
            }

            string baseName = prefix;
            if (!string.IsNullOrWhiteSpace(optionName))
            {
                baseName += "_" + optionName;
            }
            baseName += "_" + seqStr;
            return baseName + "." + ext;
        }
    }
}
