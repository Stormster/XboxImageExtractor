using System;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Threading.Tasks;
using System.Diagnostics;

namespace XboxImageExtractor.Core
{
    public static class SoftmodInstaller
    {
        private static readonly HttpClient _httpClient = new HttpClient();
        private const string ZipUrl = "https://github.com/dromex1/xboxsoftmod/releases/download/soft/SOFT.zip";

        public static async Task DownloadAndInstallAsync(string targetDriveLetter, IProgress<ExtractionProgress> progress)
        {
            string tempZipPath = Path.Combine(Path.GetTempPath(), $"SOFT_{Guid.NewGuid():N}.zip");
            
            try
            {
                var progData = new ExtractionProgress { CurrentFileName = "Downloading SOFT.zip..." };
                progress.Report(progData);
                
                using (var response = await _httpClient.GetAsync(ZipUrl, HttpCompletionOption.ResponseHeadersRead))
                {
                    response.EnsureSuccessStatusCode();
                    
                    long? totalBytes = response.Content.Headers.ContentLength;
                    
                    using (var contentStream = await response.Content.ReadAsStreamAsync())
                    using (var fs = new FileStream(tempZipPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        var buffer = new byte[8192];
                        long totalRead = 0;
                        int bytesRead;
                        int lastReportTick = Environment.TickCount;
                        
                        while ((bytesRead = await contentStream.ReadAsync(buffer, 0, buffer.Length)) != 0)
                        {
                            await fs.WriteAsync(buffer, 0, bytesRead);
                            totalRead += bytesRead;
                            
                            if (totalBytes.HasValue && Environment.TickCount - lastReportTick > 50)
                            {
                                progData.OverallTotalBytes = totalBytes.Value;
                                progData.OverallExtractedBytes = totalRead;
                                progress.Report(progData);
                                lastReportTick = Environment.TickCount;
                            }
                        }
                    }
                }

                progData.CurrentFileName = "Extracting RGH Softmod files to USB drive...";
                progData.OverallExtractedBytes = 0;
                progress.Report(progData);
                
                // Extract directly to Pendrive
                if (!targetDriveLetter.EndsWith("\\"))
                    targetDriveLetter += "\\";

                ZipFile.ExtractToDirectory(tempZipPath, targetDriveLetter, overwriteFiles: true);

                progData.CurrentFileName = "Success! Mod injection complete.";
                progress.Report(progData);
            }
            finally
            {
                try
                {
                    if (File.Exists(tempZipPath))
                        File.Delete(tempZipPath);
                }
                catch { } // ignore cleanup fails
            }
        }

        public static async Task<bool> FormatDriveToFat32Async(string driveLetter, IProgress<ExtractionProgress> progress)
        {
            return await Task.Run(() => 
            {
                try
                {
                    var progData = new ExtractionProgress { CurrentFileName = $"Formatting {driveLetter} to FAT32. This may take a few minutes..." };
                    progress.Report(progData);
                    
                    var formattedDrive = driveLetter.Replace("\\", "");

                    // Defence in depth: only ever format a removable drive that is not the Windows drive
                    if (!IsSafeFormatTarget(formattedDrive))
                        return false;

                    ProcessStartInfo psi = new ProcessStartInfo
                    {
                        // Full path, so a format.com next to the app or in the current folder is never run
                        FileName = Path.Combine(Environment.SystemDirectory, "format.com"),
                        Arguments = $"{formattedDrive} /FS:FAT32 /Q /V:XBOX_RGH /Y",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true
                    };
                    
                    using (Process? p = Process.Start(psi))
                    {
                        if (p == null) return false;
                        // Drain both pipes so a full buffer can't hang WaitForExit
                        var stdout = p.StandardOutput.ReadToEndAsync();
                        var stderr = p.StandardError.ReadToEndAsync();
                        p.WaitForExit();
                        Task.WaitAll(stdout, stderr);
                        return p.ExitCode == 0;
                    }
                }
                catch (Exception)
                {
                    return false;
                }
            });
        }

        // "E:" only: one ASCII letter and a colon, a removable drive, not the Windows drive.
        internal static bool IsSafeFormatTarget(string drive)
        {
            if (drive == null || drive.Length != 2 || drive[1] != ':') return false;
            char letter = drive[0];
            if (!((letter >= 'A' && letter <= 'Z') || (letter >= 'a' && letter <= 'z'))) return false;

            string root = drive + "\\";
            string? systemRoot = Path.GetPathRoot(Environment.SystemDirectory);
            if (systemRoot != null && string.Equals(root, systemRoot, StringComparison.OrdinalIgnoreCase)) return false;
            if (IsAppDrive(drive)) return false;

            var info = new DriveInfo(drive);
            return info.DriveType == DriveType.Removable;
        }

        // True if the app itself runs from this drive ("E:" or "E:\"): formatting it would erase the app.
        internal static bool IsAppDrive(string drive) =>
            IsAppDriveFor(drive, AppContext.BaseDirectory, Environment.ProcessPath);

        internal static bool IsAppDriveFor(string drive, string? baseDirectory, string? processPath)
        {
            if (string.IsNullOrEmpty(drive)) return false;
            string root = drive.EndsWith("\\") ? drive : drive + "\\";
            foreach (var path in new[] { baseDirectory, processPath })
            {
                if (string.IsNullOrEmpty(path)) continue;
                string? appRoot = Path.GetPathRoot(path);
                if (appRoot != null && string.Equals(appRoot, root, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }
}
