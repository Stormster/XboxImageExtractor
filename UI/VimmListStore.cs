using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using XboxImageExtractor.Core;

namespace XboxImageExtractor.UI
{
    // One saved game list per Vimm system, in %LOCALAPPDATA%\XboxImageExtractor\vimm-<system>.json
    internal sealed class SavedGameList
    {
        public string System { get; set; } = string.Empty;
        public DateTime SavedUtc { get; set; }
        public List<VimmGame> Games { get; set; } = new List<VimmGame>();
        public bool DiscsAll { get; set; }               // Vimm confirmed "Discs: All" when this list was loaded
        public string? Options { get; set; }             // the Vimm options (versions, extras) the list was loaded with; null in older files

        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsBundled { get; set; }              // the list that ships with the app, not a file the user saved

        public bool IsOld => DateTime.UtcNow - SavedUtc > TimeSpan.FromDays(30);
    }

    internal static class VimmListStore
    {
        private const long MaxFileBytes = 20L * 1024 * 1024;

        private static string PathFor(string slug) => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "XboxImageExtractor", $"vimm-{slug}.json");

        // The user's own saved file, unless the list that ships with the app is newer (by SavedUtc); then the bundled one.
        public static SavedGameList? Load(string slug)
        {
            if (!VimmScraper.SystemSlugs.Contains(slug)) return null;
            var user = LoadUserFile(slug);
            var bundled = LoadBundled(slug);
            if (user != null && (bundled == null || user.SavedUtc >= bundled.SavedUtc)) return user;
            return bundled;
        }

        private static SavedGameList? LoadUserFile(string slug)
        {
            try
            {
                var file = new FileInfo(PathFor(slug));
                if (!file.Exists || file.Length > MaxFileBytes) return null; // far bigger than any real list: ignore it
                return Validate(File.ReadAllText(file.FullName), slug);
            }
            catch (Exception) { return null; }
        }

        // The list embedded in the app (Data\vimm-<system>.json). Same checks and size cap as a saved file.
        private static SavedGameList? LoadBundled(string slug)
        {
            try
            {
                using var stream = typeof(VimmListStore).Assembly.GetManifestResourceStream($"Bundled.vimm-{slug}.json");
                if (stream == null || stream.Length > MaxFileBytes) return null;
                using var reader = new StreamReader(stream);
                var list = Validate(reader.ReadToEnd(), slug);
                if (list != null) list.IsBundled = true;
                return list;
            }
            catch (Exception) { return null; }
        }

        // Missing or damaged data: no list. The data is only ever our own, but ids still become URLs, so they are checked.
        private static SavedGameList? Validate(string json, string slug)
        {
            try
            {
                var list = JsonSerializer.Deserialize<SavedGameList>(json);
                if (list == null || list.System != slug || list.Games == null) return null;
                list.Games = list.Games
                    .Where(g => g != null && Regex.IsMatch(g.Id ?? "", @"\A[0-9]{1,9}\z") && !string.IsNullOrWhiteSpace(g.Title) && g.System == slug)
                    .ToList();
                foreach (var g in list.Games)
                {
                    g.Regions ??= new List<string>();
                    if (g.Disc < 1 || g.Disc > 99) g.Disc = 1; // missing (older files) or out of range: first disc
                }
                return list.Games.Count > 0 ? list : null;
            }
            catch (Exception) { return null; }
        }

        // Written to a .tmp file first and renamed, so a crash never leaves half a list. A save that fails is not fatal.
        public static bool Save(SavedGameList list)
        {
            if (!VimmScraper.SystemSlugs.Contains(list.System)) return false;
            string path = PathFor(list.System);
            string tmp = path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(tmp, JsonSerializer.Serialize(list));
                File.Move(tmp, path, overwrite: true);
                return true;
            }
            catch (Exception)
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { }
                return false;
            }
        }
    }
}
