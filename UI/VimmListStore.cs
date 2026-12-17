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

        public bool IsOld => DateTime.UtcNow - SavedUtc > TimeSpan.FromDays(14);
    }

    internal static class VimmListStore
    {
        private const long MaxFileBytes = 20L * 1024 * 1024;

        private static string PathFor(string slug) => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "XboxImageExtractor", $"vimm-{slug}.json");

        // Missing or damaged file: no saved list. The file is only ever our own, but ids still become URLs, so they are checked.
        public static SavedGameList? Load(string slug)
        {
            if (!VimmScraper.SystemSlugs.Contains(slug)) return null;
            try
            {
                var file = new FileInfo(PathFor(slug));
                if (!file.Exists || file.Length > MaxFileBytes) return null; // far bigger than any real list: ignore it
                var list = JsonSerializer.Deserialize<SavedGameList>(File.ReadAllText(file.FullName));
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
