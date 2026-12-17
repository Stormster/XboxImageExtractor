using System;
using System.Runtime.InteropServices;

namespace XboxImageExtractor.Core
{
    // Reads a volume's serial number, which changes when the drive is formatted.
    public static class DriveId
    {
        [DllImport("kernel32.dll", EntryPoint = "GetVolumeInformationW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetVolumeInformation(
            string rootPathName,
            char[]? volumeNameBuffer,
            int volumeNameSize,
            out uint volumeSerialNumber,
            out uint maximumComponentLength,
            out uint fileSystemFlags,
            char[]? fileSystemNameBuffer,
            int fileSystemNameSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetThreadErrorMode(uint newMode, out uint oldMode);

        private const uint SEM_FAILCRITICALERRORS = 0x0001;

        // "E:", "E:\" -> serial of that volume, or null if it can't be read (no media, not formatted).
        public static uint? TryGetVolumeSerial(string drive)
        {
            if (string.IsNullOrEmpty(drive)) return null;
            string root = drive.EndsWith("\\") ? drive : drive + "\\";

            // No "insert a disk" system dialog for an empty drive
            bool modeSet = SetThreadErrorMode(SEM_FAILCRITICALERRORS, out uint oldMode);
            try
            {
                if (GetVolumeInformation(root, null, 0, out uint serial, out _, out _, null, 0))
                    return serial;
                return null;
            }
            finally
            {
                if (modeSet) SetThreadErrorMode(oldMode, out _);
            }
        }
    }
}
