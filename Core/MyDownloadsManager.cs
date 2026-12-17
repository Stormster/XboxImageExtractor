using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SharpCompress.Archives;
using SharpCompress.Common;

namespace XboxImageExtractor.Core
{
    public class DownloadedGameInfo
    {
        public string FileName { get; set; } = string.Empty;
        public string FullPath { get; set; } = string.Empty;
        public string FileSize { get; set; } = string.Empty;
        public DateTime DateModified { get; set; }
    }

    // The archive is fine but holds no .iso (for example a DLC package)
    public class NoIsoInArchiveException : Exception
    {
        public NoIsoInArchiveException() : base("No .iso file found inside this archive.") { }
    }

    public static class MyDownloadsManager
    {
        private static string GetExtractFolder() => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "_xbox_extracted");

        private static string GetTrackerPath()
        {
            string downloadsFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            return Path.Combine(downloadsFolder, "XboxExtractor_Downloads.txt");
        }

        public static void RegisterDownload(string fullPath)
        {
            try
            {
                var tracker = GetTrackerPath();
                if (File.Exists(tracker) && File.ReadAllLines(tracker).Any(l => string.Equals(l.Trim(), fullPath, StringComparison.OrdinalIgnoreCase)))
                    return; // already in the list
                File.AppendAllText(tracker, fullPath + Environment.NewLine);
            }
            catch { }
        }

        // Takes a file off the list only. The file itself is never touched.
        public static void UnregisterDownload(string fullPath)
        {
            var tracker = GetTrackerPath();
            if (!File.Exists(tracker)) return;
            string tmp = tracker + ".tmp";
            try
            {
                var keep = File.ReadAllLines(tracker).Where(l => !string.Equals(l.Trim(), fullPath, StringComparison.OrdinalIgnoreCase));
                File.WriteAllLines(tmp, keep);
                File.Move(tmp, tracker, overwrite: true);
            }
            catch
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                throw;
            }
        }

        // Where Unpack and open put this archive's ISO, or null if the archive has no ISO or can't be read.
        // Always a direct child of Downloads\_xbox_extracted.
        public static string? GetUnpackedIsoPath(string archivePath)
        {
            try
            {
                using (var archiveStream = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var archive = ArchiveFactory.OpenArchive(archiveStream))
                {
                    var isoEntry = archive.Entries.FirstOrDefault(e =>
                        !e.IsDirectory && e.Key?.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) == true);
                    if (isoEntry == null) return null;
                    string folder = GetExtractFolder();
                    string path = GetIsoOutputPath(folder, isoEntry.Key, archivePath);
                    string? parent = Path.GetDirectoryName(Path.GetFullPath(path));
                    if (parent == null || !string.Equals(Path.TrimEndingDirectorySeparator(parent), Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), StringComparison.OrdinalIgnoreCase)
                        || !path.EndsWith(".iso", StringComparison.OrdinalIgnoreCase))
                        return null;
                    return path;
                }
            }
            catch { return null; }
        }

        // Deletes only the .iso that Unpack and open made for this archive. Throws IOException if it is in use.
        public static bool DeleteUnpackedIso(string archivePath)
        {
            string? iso = GetUnpackedIsoPath(archivePath);
            if (iso == null || !File.Exists(iso)) return false;
            File.Delete(iso);
            return true;
        }

        public static List<DownloadedGameInfo> GetDownloadedGames()
        {
            var tracker = GetTrackerPath();
            if (!File.Exists(tracker)) return new List<DownloadedGameInfo>();

            var result = new List<DownloadedGameInfo>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in File.ReadAllLines(tracker))
            {
                var path = line.Trim();
                if (string.IsNullOrEmpty(path) || !File.Exists(path) || !seen.Add(path)) continue;
                var fi = new FileInfo(path);
                result.Add(new DownloadedGameInfo
                {
                    FileName = fi.Name,
                    FullPath = fi.FullName,
                    FileSize = FormatBytes(fi.Length),
                    DateModified = fi.LastWriteTime
                });
            }
            return result;
        }

        private static string FormatBytes(long bytes)
        {
            string[] sizes = { "B", "KB", "MB", "GB", "TB" };
            double len = bytes;
            int order = 0;
            while (len >= 1024 && order < sizes.Length - 1) { order++; len /= 1024; }
            return $"{len:0.##} {sizes[order]}";
        }

        public static async Task ExtractAndLoadArchiveAsync(
            string archivePath,
            IProgress<int> progress,
            Action<string, bool> onIsoReady,
            CancellationToken ct = default)
        {
            await Task.Run(() =>
            {
                using (var archiveStream = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var archive = ArchiveFactory.OpenArchive(archiveStream))
                {
                    var isoEntry = archive.Entries.FirstOrDefault(e =>
                        !e.IsDirectory && e.Key?.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) == true);

                    if (isoEntry == null)
                        throw new NoIsoInArchiveException();

                    string extractFolder = GetExtractFolder();
                    Directory.CreateDirectory(extractFolder);

                    string destinationPath = GetIsoOutputPath(extractFolder, isoEntry.Key, archivePath);

                    if (!File.Exists(destinationPath) || new FileInfo(destinationPath).Length != isoEntry.Size)
                    {
                        // Copy to a temp name and rename only after a complete copy
                        string tempPath = destinationPath + ".tmp";
                        try
                        {
                            long totalRead = 0;
                            long totalSize = isoEntry.Size;

                            using (var entryStream = isoEntry.OpenEntryStream())
                            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                            {
                                byte[] buffer = new byte[81920];
                                int read;
                                int lastTick = Environment.TickCount;

                                while ((read = entryStream.Read(buffer, 0, buffer.Length)) > 0)
                                {
                                    ct.ThrowIfCancellationRequested(); // the catch below deletes the .tmp
                                    fs.Write(buffer, 0, read);
                                    totalRead += read;

                                    if (Environment.TickCount - lastTick > 200)
                                    {
                                        int pct = totalSize > 0 ? (int)((double)totalRead / totalSize * 100) : 0;
                                        progress.Report(pct);
                                        lastTick = Environment.TickCount;
                                    }
                                }
                            }

                            if (totalSize > 0 && totalRead != totalSize)
                                throw new IOException($"ISO extraction incomplete: wrote {totalRead} of {totalSize} bytes.");

                            File.Move(tempPath, destinationPath, overwrite: true);
                        }
                        catch
                        {
                            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                            throw;
                        }
                    }

                    progress.Report(100);
                    ct.ThrowIfCancellationRequested();

                    bool isClassic = DetermineIfClassic(destinationPath);
                    onIsoReady?.Invoke(destinationPath, isClassic);
                }
            }, ct);
        }

        // One unpacked ISO per archive: the name is the archive's file name stem plus a short code from its
        // full path, so two archives that hold an ISO with the same inner name never share a file (and
        // "Delete unpacked copy" on one cannot remove the other's). The inner entry name is not used for the
        // file name, so nothing from inside the archive (e.g. "a.iso:b.iso", an NTFS alternate data stream)
        // reaches the path; SafePath keeps the result a direct child of extractFolder.
        internal static string GetIsoOutputPath(string extractFolder, string? entryKey, string? archivePath = null)
        {
            if (!string.IsNullOrEmpty(archivePath))
            {
                string stem = SafePath.SanitizeFileName(Path.GetFileNameWithoutExtension(archivePath));
                if (stem.Length > 60) stem = stem.Substring(0, 60).TrimEnd('.', ' ');
                if (stem.Length == 0) stem = "extracted";
                string code = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                    System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(archivePath).ToUpperInvariant())), 0, 4);
                if (SafePath.TryCombine(extractFolder, $"{stem} [{code}].iso", out string archivePathIso))
                    return archivePathIso;
            }

            string name = SafePath.SanitizeFileName(Path.GetFileName(entryKey));
            if (SafePath.TryCombine(extractFolder, name, out string path))
                return path;
            return Path.Combine(extractFolder, "extracted.iso");
        }

        private static bool DetermineIfClassic(string isoPath)
        {
            try
            {
                using (var fs = new FileStream(isoPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    byte[] buf = new byte[20];
                    fs.Seek(0x10000, SeekOrigin.Begin);
                    fs.Read(buf, 0, 20);
                    return System.Text.Encoding.ASCII.GetString(buf) == "MICROSOFT*XBOX*MEDIA";
                }
            }
            catch { return false; }
        }
    }
}
