using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace XboxImageExtractor.Core
{
    // One optical drive that can be picked as the burn target
    // A burner problem the user can act on; its message is plain English and is shown as is
    public class DiscBurnerException : Exception
    {
        public DiscBurnerException(string message) : base(message) { }
    }

    public record RecorderInfo(string Id, string DisplayName);

    public class DiscBurner
    {
        private const int SectorSize = 2048;

        // IMAPI_FORMAT2_DATA_MEDIA_STATE bits
        private const int StateOverwriteOnly = 0x1;
        private const int StateBlank = 0x2;
        private const int StateAppendable = 0x4;
        private const int StateUnsupportedMask = 0xFC00;

        // Lists the optical drives, e.g. "E:\ — HL-DT-ST DVDRAM GH24NSD1"
        public static IReadOnlyList<RecorderInfo> GetRecorders()
        {
            var result = new List<RecorderInfo>();
            Type discMasterType = Type.GetTypeFromProgID("IMAPI2.MsftDiscMaster2");
            if (discMasterType == null) return result;

            dynamic discMaster = null;
            try
            {
                discMaster = Activator.CreateInstance(discMasterType);
                foreach (string id in discMaster)
                {
                    dynamic recorder = null;
                    try
                    {
                        recorder = Activator.CreateInstance(Type.GetTypeFromProgID("IMAPI2.MsftDiscRecorder2"));
                        recorder.InitializeDiscRecorder(id);

                        string paths = "";
                        try
                        {
                            foreach (object p in recorder.VolumePathNames)
                                paths += (paths.Length > 0 ? ", " : "") + p;
                        }
                        catch { }

                        string name = ((string)recorder.VendorId).Trim() + " " + ((string)recorder.ProductId).Trim();
                        name = name.Trim();
                        string display = paths.Length > 0 && name.Length > 0 ? paths + " \u2014 " + name
                                       : paths.Length > 0 ? paths
                                       : name.Length > 0 ? name : id;
                        result.Add(new RecorderInfo(id, display));
                    }
                    catch
                    {
                        // A drive that cannot be queried is left out
                    }
                    finally
                    {
                        Release(recorder);
                    }
                }
            }
            catch
            {
                // IMAPI not usable: no drives to offer
            }
            finally
            {
                Release(discMaster);
            }
            return result;
        }

        // Total size in bytes of all files under a folder
        public static long GetFolderSize(string path)
        {
            long total = 0;
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            foreach (string file in Directory.EnumerateFiles(path, "*", options))
            {
                try { total += new FileInfo(file).Length; } catch { }
            }
            return total;
        }

        // recorderId null = first drive found
        public static async Task BurnFolderToDiscAsync(string sourceFolder, IProgress<string> statusReporter, string? recorderId = null)
        {
            await Task.Run(() =>
            {
                dynamic discMaster = null, recorder = null, fsi = null, resultImage = null, stream = null, format2Data = null;
                try
                {
                    statusReporter?.Report("Looking for a disc drive...");
                    Type discMasterType = Type.GetTypeFromProgID("IMAPI2.MsftDiscMaster2");
                    if (discMasterType == null) throw new DiscBurnerException("Disc burning (IMAPI2) is not available on this system.");

                    discMaster = Activator.CreateInstance(discMasterType);
                    if (discMaster.Count == 0)
                    {
                        throw new DiscBurnerException("No optical drive that can burn discs was found.");
                    }

                    string activeRecorderId = null;
                    foreach (string id in discMaster)
                    {
                        if (recorderId == null || id == recorderId)
                        {
                            activeRecorderId = id;
                            break;
                        }
                    }
                    if (activeRecorderId == null)
                        throw new DiscBurnerException("The selected disc drive was not found. It may have been disconnected.");

                    statusReporter?.Report("Initializing the disc drive...");
                    Type recorderType = Type.GetTypeFromProgID("IMAPI2.MsftDiscRecorder2");
                    recorder = Activator.CreateInstance(recorderType);
                    recorder.InitializeDiscRecorder(activeRecorderId);

                    Type formatType = Type.GetTypeFromProgID("IMAPI2.MsftDiscFormat2Data");
                    format2Data = Activator.CreateInstance(formatType);
                    format2Data.Recorder = recorder;
                    format2Data.ClientName = "XboxImageExtractor";

                    // Check the disc before building the image
                    statusReporter?.Report("Checking the disc...");
                    CheckMedia(format2Data, sourceFolder);

                    statusReporter?.Report("Building the UDF file system for the disc (this can take a moment)...");
                    Type fsiType = Type.GetTypeFromProgID("IMAPI2FS.MsftFileSystemImage");
                    fsi = Activator.CreateInstance(fsiType);

                    // UDF (4) | ISO9660 (1). UDF is the default for RGH consoles.
                    fsi.FileSystemsToCreate = 4 | 1;
                    fsi.VolumeName = "XBOX_RGH_GAME";
                    fsi.ChooseImageDefaults(recorder);

                    // Add source folder content to the image root
                    fsi.Root.AddTree(sourceFolder, false);

                    resultImage = fsi.CreateResultImage();
                    stream = resultImage.ImageStream;

                    statusReporter?.Report($"Burning {sourceFolder} to disc. Please wait...");

                    // Burning is synchronous with respect to the COM stream
                    format2Data.Write(stream);
                    statusReporter?.Report("Burn finished successfully. Ejecting the disc...");

                    try { recorder.EjectMedia(); } catch { }
                }
                finally
                {
                    Release(stream);
                    Release(resultImage);
                    Release(fsi);
                    Release(format2Data);
                    Release(recorder);
                    Release(discMaster);
                }
            });
        }

        // Throws DiscBurnerException if the disc is missing, not writable or too small
        private static void CheckMedia(dynamic format2Data, string sourceFolder)
        {
            if (!(bool)format2Data.IsRecorderSupported(format2Data.Recorder))
                throw new DiscBurnerException("This disc drive is not supported for burning data discs.");

            int state;
            bool mediaSupported;
            try
            {
                state = (int)format2Data.CurrentMediaStatus;
                mediaSupported = (bool)format2Data.IsCurrentMediaSupported(format2Data.Recorder);
            }
            catch (COMException)
            {
                state = 0;
                mediaSupported = false;
            }

            // An empty drive reports status 0 (or throws)
            if (state == 0 && !mediaSupported)
                throw new DiscBurnerException("No disc found in the drive. Insert a blank DVD and try again.");
            if (!mediaSupported)
                throw new DiscBurnerException("The disc in the drive is not supported for burning. Insert a blank DVD.");

            if ((state & StateUnsupportedMask) != 0)
                throw new DiscBurnerException("The disc in the drive cannot be written (unsupported, damaged or closed). Insert a blank DVD.");
            if ((state & (StateBlank | StateAppendable | StateOverwriteOnly)) == 0)
                throw new DiscBurnerException("The disc in the drive is not blank and cannot be appended to. Insert a blank DVD.");

            long freeBytes = (long)format2Data.FreeSectorsOnMedia * SectorSize;
            long needed = GetFolderSize(sourceFolder);
            if (needed > freeBytes)
            {
                throw new DiscBurnerException(
                    $"The folder does not fit on the disc: it needs {needed / (1024 * 1024)} MB but the disc has {freeBytes / (1024 * 1024)} MB free.");
            }
        }

        // Releases a COM object right away (no-op for null or non-COM values)
        private static void Release(object o)
        {
            if (o != null && Marshal.IsComObject(o))
            {
                try { Marshal.FinalReleaseComObject(o); } catch { }
            }
        }
    }
}
