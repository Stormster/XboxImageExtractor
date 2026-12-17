// Rebuilds the three ready-made game lists (Data\vimm-<system>.json) from Vimm's Lair.
// Same requests as the app's Browse full list: default options, every section, one request at a time with the app's own
// pacing, and a wait whenever Vimm answers 429. If anything fails, nothing is written for that system.
using System.Text.Json;
using XboxImageExtractor.Core;

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: BuildGameLists <output folder>");
    return 2;
}
string outDir = Path.GetFullPath(args[0]);
Directory.CreateDirectory(outDir);

var options = new VimmFilterOptions(); // the app's defaults (newest versions, translations), every disc
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (s, e) => { e.Cancel = true; cts.Cancel(); };

try
{
    foreach (string slug in VimmScraper.SystemSlugs)
    {
        var games = new List<VimmGame>();
        bool discsAll = true;
        foreach (string section in VimmScraper.Sections)
        {
            int retries = 0;
            var result = await VimmScraper.FetchSectionAsync(slug, section, section == VimmScraper.Sections[0], options, cts.Token,
                n => Console.WriteLine($"{slug} {section} page {n}"),
                async ex =>
                {
                    if (++retries > 10) return false;
                    Console.WriteLine($"  Vimm asked us to slow down; waiting {(int)ex.RetryAfter.TotalSeconds + 1} s");
                    await Task.Delay(ex.RetryAfter + TimeSpan.FromSeconds(1), cts.Token);
                    return true;
                });
            games.AddRange(result.Games);
            // Xbox 360 (Digital) pages have no "Discs:" bar, so only the disc systems must confirm it
            if ((slug == "Xbox360" || slug == "Xbox") && !result.DiscsAll) discsAll = false;
        }

        var list = new
        {
            System = slug,
            SavedUtc = DateTime.UtcNow,
            Games = games.GroupBy(g => (g.Id, g.Disc)).Select(g => g.First()).ToList(),
            DiscsAll = discsAll,
            Options = options.Signature
        };
        string path = Path.Combine(outDir, $"vimm-{slug}.json");
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(list));
        File.Move(path + ".tmp", path, overwrite: true);
        Console.WriteLine($"Wrote {path}: {list.Games.Count} games, DiscsAll={discsAll}");
    }
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Failed: {ex.Message}");
    return 1;
}
