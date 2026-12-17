using System;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace XboxImageExtractor.Core
{
    public class DownloadProgress
    {
        public string FileName { get; set; } = string.Empty;
        public long TotalBytes { get; set; }
        public long DownloadedBytes { get; set; }
        public int PercentComplete => TotalBytes > 0 ? (int)((double)DownloadedBytes / TotalBytes * 100) : 0;
        public bool IsComplete { get; set; }
        public bool HasError { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;
    }

    public static class GameDownloader
    {
        private static volatile bool _isPaused = false; // Set from the UI thread, polled by the download loop
        public static bool IsPaused { get => _isPaused; set => _isPaused = value; }
        private static readonly HttpClient _httpClient = new HttpClient();

        static GameDownloader()
        {
            _httpClient.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36");
            _httpClient.Timeout = TimeSpan.FromMinutes(60); // Large ISO downloads
        }

        public static async Task DownloadGameAsync(
            VimmGame game, 
            string destinationFolder, 
            IProgress<DownloadProgress> progress,
            CancellationToken ct = default)
        {
            var prog = new DownloadProgress { FileName = $"{game.Title}.7z" };
            string? partPath = null;

            try
            {
                // Step 1: Navigate to vault page to find the actual download link/mediaId
                progress.Report(prog);

                string vaultPageHtml = await _httpClient.GetStringAsync(game.Url, ct);

                // Find the mediaId and download URL from the vault page
                var dlInfo = ExtractDownloadInfo(vaultPageHtml);
                if (string.IsNullOrEmpty(dlInfo.MediaId) || string.IsNullOrEmpty(dlInfo.DownloadUrl))
                {
                    prog.HasError = true;
                    prog.ErrorMessage = "Could not find download form on vault page.";
                    progress.Report(prog);
                    return;
                }

                // Step 2: GET to Vimm's dynamic download endpoint
                string finalDownloadUrl = dlInfo.DownloadUrl.Contains("?") 
                    ? $"{dlInfo.DownloadUrl}&mediaId={dlInfo.MediaId}"
                    : $"{dlInfo.DownloadUrl}?mediaId={dlInfo.MediaId}";

                using (var request = new HttpRequestMessage(HttpMethod.Get, finalDownloadUrl))
                {
                    request.Headers.Referrer = new Uri(game.Url);

                    using (var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct))
                    {
                        if (!response.IsSuccessStatusCode)
                        {
                            if (response.StatusCode == System.Net.HttpStatusCode.BadRequest || response.StatusCode == System.Net.HttpStatusCode.Forbidden)
                                throw new Exception("Vimm's Lair rejected the download. You can only download ONE game at a time. Please wait for the current download to finish, or your IP limit is reached.");
                            
                            response.EnsureSuccessStatusCode();
                        }

                        long? totalBytes = response.Content.Headers.ContentLength;
                        prog.TotalBytes = totalBytes ?? 0;

                        // Server name is untrusted: only an archive name is used, and never over an existing file
                        string fileName = ChooseFileName(response.Content.Headers.ContentDisposition?.FileName, game.Title);

                        // Write to a .xie-part file and rename only once the whole file has arrived.
                        // partPath is set only once the part file is ours, so cleanup never deletes another file.
                        var fs = CreateFreePartFile(destinationFolder, fileName, out string destPath, out string newPartPath);
                        partPath = newPartPath;
                        prog.FileName = Path.GetFileName(destPath);

                        using (fs)
                        using (var contentStream = await response.Content.ReadAsStreamAsync(ct))
                        {
                            var buffer = new byte[65536]; // 64KB chunks
                            int bytesRead;
                            int lastReportTick = Environment.TickCount;

                            while ((bytesRead = await contentStream.ReadAsync(buffer, 0, buffer.Length, ct)) != 0)
                            {
                                while (IsPaused && !ct.IsCancellationRequested)
                                    await Task.Delay(200, ct);

                                await fs.WriteAsync(buffer, 0, bytesRead, ct);
                                prog.DownloadedBytes += bytesRead;

                                if (Environment.TickCount - lastReportTick > 100)
                                {
                                    progress.Report(prog);
                                    lastReportTick = Environment.TickCount;
                                }
                            }
                        }

                        if (totalBytes.HasValue && prog.DownloadedBytes != totalBytes.Value)
                            throw new IOException($"Download incomplete: received {prog.DownloadedBytes} of {totalBytes.Value} bytes.");

                        destPath = MoveToFreeName(newPartPath, destinationFolder, fileName, destPath);
                        partPath = null;
                        prog.FileName = Path.GetFileName(destPath);

                        // Register in tracker
                        MyDownloadsManager.RegisterDownload(destPath);

                        prog.IsComplete = true;
                        progress.Report(prog);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                DeletePartFile(partPath);
                prog.HasError = true;
                prog.ErrorMessage = "Download was cancelled.";
                progress.Report(prog);
            }
            catch (Exception ex)
            {
                DeletePartFile(partPath);
                prog.HasError = true;
                prog.ErrorMessage = ex.Message;
                progress.Report(prog);
            }
        }

        private static void DeletePartFile(string? partPath)
        {
            try
            {
                if (partPath != null && partPath.EndsWith(PartSuffix, StringComparison.OrdinalIgnoreCase) && File.Exists(partPath) && !IsLink(new FileInfo(partPath)))
                    File.Delete(partPath);
            }
            catch { } // ignore cleanup fails
        }

        // Our own partial-file suffix. Other programs (Firefox, JDownloader) use ".part", so only this one is ever cleaned up.
        internal const string PartSuffix = ".xie-part";

        private static readonly string[] ArchiveExtensions = { ".7z", ".zip", ".rar" };
        private const int MaxNameTries = 1000;

        // Uses the server's name only if it is a plain .7z/.zip/.rar name; otherwise the game title + ".7z".
        internal static string ChooseFileName(string? headerName, string? title)
        {
            if (headerName != null)
            {
                string fromServer = SafePath.SanitizeFileName(Path.GetFileName(headerName.Trim().Trim('"')));
                if (SafePath.IsSafeName(fromServer)
                    && Path.GetFileNameWithoutExtension(fromServer).Length > 0
                    && ArchiveExtensions.Contains(Path.GetExtension(fromServer), StringComparer.OrdinalIgnoreCase))
                    return fromServer;
            }

            string stem = SafePath.SanitizeFileName(title);
            string fromTitle = stem + ".7z";
            return stem.Length > 0 && SafePath.IsSafeName(fromTitle) ? fromTitle : "download.7z";
        }

        // "x.7z" for n = 0, then "x (1).7z", "x (2).7z", ...
        private static string NumberedName(string fileName, int n) =>
            n == 0 ? fileName : $"{Path.GetFileNameWithoutExtension(fileName)} ({n}){Path.GetExtension(fileName)}";

        // A symlink or junction must never be followed to delete what it points at
        private static bool IsLink(FileInfo info) =>
            (info.Attributes & FileAttributes.ReparsePoint) != 0 || info.LinkTarget != null;

        private static bool PathTaken(string path) => File.Exists(path) || Directory.Exists(path);

        // Creates "<name>.xie-part" for the first numbered name whose file and part file are both free.
        // CreateNew never truncates an existing file.
        internal static FileStream CreateFreePartFile(string folder, string fileName, out string destPath, out string partPath)
        {
            for (int n = 0; n < MaxNameTries; n++)
            {
                if (!SafePath.TryCombine(folder, NumberedName(fileName, n), out string candidate)) continue;
                string part = candidate + PartSuffix;
                if (n == 0) TryDeleteStalePart(part);
                if (PathTaken(candidate) || PathTaken(part)) continue;
                try
                {
                    var fs = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    destPath = candidate;
                    partPath = part;
                    return fs;
                }
                catch (IOException) when (PathTaken(part))
                {
                    // Someone created it just now: try the next number
                }
            }
            throw new IOException("Could not find a free file name in the download folder.");
        }

        // A part file left behind by a crash would push the next download to "name (1)".
        // Delete it only if it is older than an hour and nobody has it open.
        private static void TryDeleteStalePart(string part)
        {
            try
            {
                if (!part.EndsWith(PartSuffix, StringComparison.OrdinalIgnoreCase)) return;
                var info = new FileInfo(part);
                if (!info.Exists || IsLink(info) || DateTime.UtcNow - info.LastWriteTimeUtc < TimeSpan.FromHours(1)) return;
                // FileShare.None fails if another process has it open; DeleteOnClose removes it on dispose
                using (new FileStream(part, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose))
                {
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // In use or not ours to delete: keep the file and use the next number
            }
        }

        private static bool TryMove(string from, string to)
        {
            if (PathTaken(to)) return false;
            try
            {
                File.Move(from, to, overwrite: false);
                return true;
            }
            catch (IOException) when (PathTaken(to))
            {
                return false; // taken just now
            }
        }

        // Renames the finished part file. If its name was taken during the download, uses the next
        // free number instead of replacing that file.
        internal static string MoveToFreeName(string partPath, string folder, string fileName, string destPath)
        {
            if (TryMove(partPath, destPath)) return destPath;
            for (int n = 1; n < MaxNameTries; n++)
            {
                if (!SafePath.TryCombine(folder, NumberedName(fileName, n), out string target)) continue;
                // Skip names another download is still writing
                string otherPart = target + PartSuffix;
                if (PathTaken(otherPart) && !string.Equals(otherPart, partPath, StringComparison.OrdinalIgnoreCase)) continue;
                if (TryMove(partPath, target)) return target;
            }
            throw new IOException("Could not find a free file name for the finished download.");
        }

        private static (string MediaId, string DownloadUrl) ExtractDownloadInfo(string html)
        {
            string mediaId = null;
            string downloadUrl = null;

            // Find mediaId
            var inputRegex = new Regex(@"name=""mediaId""[^>]*value=""(\d+)""", RegexOptions.IgnoreCase);
            var match = inputRegex.Match(html);
            if (match.Success) 
                mediaId = match.Groups[1].Value;

            // Find form action
            var formActionRegex = new Regex(@"<form[^>]*action=""([^""]+)""[^>]*id=""dl_form""", RegexOptions.IgnoreCase);
            var actionMatch = formActionRegex.Match(html);
            if (actionMatch.Success)
            {
                downloadUrl = actionMatch.Groups[1].Value;
                if (downloadUrl.StartsWith("//"))
                    downloadUrl = "https:" + downloadUrl;
                else if (downloadUrl.StartsWith("/"))
                    downloadUrl = "https://vimm.net" + downloadUrl;
            }

            return (mediaId, downloadUrl);
        }
    }
}
