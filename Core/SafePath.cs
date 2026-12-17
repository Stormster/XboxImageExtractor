using System;
using System.IO;
using System.Linq;

namespace XboxImageExtractor.Core
{
    // Joins a folder and an untrusted file name (from an ISO, an archive or a server)
    // so the result is always a direct child of that folder.
    public static class SafePath
    {
        private static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars();

        private static readonly string[] ReservedNames =
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        // True if name is a single, plain file or folder name.
        public static bool IsSafeName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            if (name == "." || name == "..") return false;
            // Covers '\', '/', ':' (alternate streams, drive roots) and control chars
            if (name.IndexOfAny(InvalidNameChars) >= 0) return false;
            if (name.IndexOf(Path.DirectorySeparatorChar) >= 0 || name.IndexOf(Path.AltDirectorySeparatorChar) >= 0 || name.IndexOf(':') >= 0) return false;
            // Windows drops trailing dots and spaces, so "foo." would land on "foo" and "..." on the folder itself
            if (name.EndsWith(".") || name.EndsWith(" ")) return false;

            string stem = name.Split('.')[0].TrimEnd();
            if (ReservedNames.Contains(stem, StringComparer.OrdinalIgnoreCase)) return false;

            return true;
        }

        // Returns false (and fullPath = "") if name is unsafe or would resolve outside root.
        public static bool TryCombine(string root, string? name, out string fullPath)
        {
            fullPath = string.Empty;
            if (string.IsNullOrEmpty(root) || !IsSafeName(name)) return false;

            string rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            string rootWithSep = Path.EndsInDirectorySeparator(rootFull) ? rootFull : rootFull + Path.DirectorySeparatorChar;

            string candidate = Path.GetFullPath(Path.Combine(rootFull, name!));
            if (!candidate.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase)) return false;
            // Must be exactly root + name, with nothing normalised away
            if (!string.Equals(candidate, rootWithSep + name, StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.Equals(Path.GetFileName(candidate), name, StringComparison.Ordinal)) return false;

            fullPath = candidate;
            return true;
        }

        // Strips characters Windows does not allow in a file name; returns "" if nothing usable is left.
        public static string SanitizeFileName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return string.Empty;

            string cleaned = new string(name.Where(c => !InvalidNameChars.Contains(c)).ToArray());
            cleaned = cleaned.Trim().TrimEnd('.', ' ');

            if (cleaned == "." || cleaned == ".." || cleaned.Length == 0) return string.Empty;
            return cleaned;
        }
    }
}
