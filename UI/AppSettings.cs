using System;
using System.IO;
using System.Text.Json;

namespace XboxImageExtractor.UI
{
    // Window position and last-used folders, kept in %LOCALAPPDATA%\XboxImageExtractor\settings.json
    internal sealed class AppSettings
    {
        public int Left { get; set; }
        public int Top { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public bool Maximized { get; set; }
        public string? LastOpenFolder { get; set; }
        public string? LastExtractFolder { get; set; }
        public System.Collections.Generic.List<string> RecentFiles { get; set; } = new(); // Home page: last opened ISOs, newest first
        public Core.VimmFilterOptions VimmOptions { get; set; } = new Core.VimmFilterOptions(); // Get Games: which games Vimm's full list includes

        private static string FilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "XboxImageExtractor", "settings.json");

        // A missing or corrupt file just gives the defaults
        public static AppSettings Load()
        {
            try
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
                if (loaded != null) { loaded.VimmOptions ??= new Core.VimmFilterOptions(); loaded.RecentFiles ??= new(); return loaded; }
            }
            catch (Exception) { }
            return new AppSettings();
        }

        // Settings are a convenience: failing to save must never get in the way
        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception) { }
        }
    }
}
