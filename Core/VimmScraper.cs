using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace XboxImageExtractor.Core
{
    public class VimmGame
    {
        public string Title { get; set; } = string.Empty;
        public string VaultId { get; set; } = string.Empty;
        public string System { get; set; } = string.Empty; // "Xbox360" or "Xbox"
        public string Url => $"https://vimm.net/vault/{VaultId}";
    }

    // Vimm's Lair answered 429: ask again after RetryAfter
    public class VimmRateLimitedException : Exception
    {
        public TimeSpan RetryAfter { get; }
        public VimmRateLimitedException(TimeSpan retryAfter)
            : base($"Vimm's Lair asked us to slow down (try again in about {(int)Math.Ceiling(retryAfter.TotalSeconds)} seconds).")
        {
            RetryAfter = retryAfter;
        }
    }

    // Vimm's Lair is showing its "Checking if you are human" page. We never try to get past it.
    public class VimmBlockedException : Exception
    {
        public VimmBlockedException() : base("Vimm's Lair is asking for a human check.") { }
    }

    public static class VimmScraper
    {
        private static readonly HttpClient _httpClient = new HttpClient();

        // One gate for every vimm.net request: one at a time, at least MinGapMs between starts
        private const int MinGapMs = 2000;
        private static readonly TimeSpan DefaultRetryAfter = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromMinutes(10);
        private static readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private static long _lastStartTick = long.MinValue / 2;   // Environment.TickCount64 of the last request start
        private static long _slowDownUntilTick = long.MinValue / 2; // after a 429, nothing is sent before this time

        /// <summary>
        /// The one way the app reads a vimm.net page. Waits its turn (cancellable), then sends the request.
        /// Throws VimmRateLimitedException on 429 and VimmBlockedException on the human-check page.
        /// </summary>
        private static async Task<string> GetHtmlAsync(string url, CancellationToken ct)
        {
            await _gate.WaitAsync(ct);
            try
            {
                long now = Environment.TickCount64;
                if (now < _slowDownUntilTick)
                    throw new VimmRateLimitedException(TimeSpan.FromMilliseconds(_slowDownUntilTick - now)); // no request sent

                long wait = _lastStartTick + MinGapMs - now;
                if (wait > 0) await Task.Delay((int)wait, ct);
                _lastStartTick = Environment.TickCount64;

                using var response = await _httpClient.GetAsync(url, ct);
                if ((int)response.StatusCode == 429)
                {
                    var retry = response.Headers.RetryAfter?.Delta ?? DefaultRetryAfter;
                    if (retry < TimeSpan.FromSeconds(1)) retry = DefaultRetryAfter;
                    if (retry > MaxRetryAfter) retry = MaxRetryAfter;
                    _slowDownUntilTick = Environment.TickCount64 + (long)retry.TotalMilliseconds;
                    throw new VimmRateLimitedException(retry);
                }

                string body = await response.Content.ReadAsStringAsync(ct);
                if (body.Contains("Checking if you are human", StringComparison.OrdinalIgnoreCase))
                    throw new VimmBlockedException();
                response.EnsureSuccessStatusCode();
                return body;
            }
            finally
            {
                _gate.Release();
            }
        }

        static VimmScraper()
        {
            _httpClient.DefaultRequestHeaders.Clear();
            _httpClient.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
            _httpClient.DefaultRequestHeaders.Add("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,image/webp,image/apng,*/*;q=0.8");
            _httpClient.DefaultRequestHeaders.Add("Accept-Language", "en-US,en;q=0.9");
            _httpClient.Timeout = TimeSpan.FromSeconds(20);
        }

        /// <summary>
        /// Search Vimm's Lair directly using its search endpoint.
        /// This is the primary way to find games - it bypasses JS rendering issues.
        /// URL: https://vimm.net/vault/?p=list&q=angry
        /// </summary>
        public static async Task<List<VimmGame>> SearchGamesAsync(string query, string system, CancellationToken ct = default)
        {
            // Errors are thrown to the caller, which shows them
            var allGames = new List<VimmGame>();
            try
            {
                // Global search - we have to fetch everything and filter by system
                string url = $"https://vimm.net/vault/?p=list&q={Uri.EscapeDataString(query)}";
                string html = await GetHtmlAsync(url, ct);
                var results = ParseSearchResultsFromHtml(html);
                
                string systemSlug = system; // "Xbox360", "Xbox", or "All"
                foreach (var g in results)
                {
                    if (systemSlug == "All" && (g.System == "Xbox360" || g.System == "Xbox"))
                    {
                        allGames.Add(g);
                    }
                    else if (g.System == systemSlug)
                    {
                        allGames.Add(g);
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw; // a newer search replaced this one
            }
            return allGames;
        }

        private static List<VimmGame> ParseSearchResultsFromHtml(string html)
        {
            var games = new List<VimmGame>();
            // Search results have the system in the first <td>: <tr><td>Xbox360</td><td><a href= "/vault/95005">Game</a>
            var regex = new Regex(@"<tr>\s*<td[^>]*>(.*?)</td>[^<]*<td[^>]*><a[^>]*href\s*=\s*[""']/vault/(\d{4,})[""'][^>]*>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            var matches = regex.Matches(html);
            var seenIds = new HashSet<string>();

            foreach (Match m in matches)
            {
                string sys = m.Groups[1].Value.Trim();
                // We only care about Xbox and Xbox360 right now
                if (sys != "Xbox" && sys != "Xbox360") continue;

                string vaultId = m.Groups[2].Value;
                string rawTitle = Regex.Replace(m.Groups[3].Value, "<.*?>", string.Empty);
                string title = System.Net.WebUtility.HtmlDecode(rawTitle).Trim();

                if (string.IsNullOrWhiteSpace(title) || title.Length < 2 || seenIds.Contains(vaultId)) continue;

                seenIds.Add(vaultId);
                games.Add(new VimmGame { Title = title, VaultId = vaultId, System = sys });
            }
            return games;
        }

        /// <summary>
        /// Fetch a single letter page from Vimm's Lair. Throws if the page can't be loaded.
        /// URL: https://vimm.net/vault/?p=list&system=Xbox360&section=A
        /// </summary>
        public static async Task<List<VimmGame>> FetchLetterAsync(string letter, string system, CancellationToken ct = default)
        {
            try
            {
                string section = letter == "#" ? "number" : letter;
                string url = $"https://vimm.net/vault/?p=list&system={system}&section={section}";
                string html = await GetHtmlAsync(url, ct);
                return ParseGamesFromHtml(html, system);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw; // cancelled by the caller, not a failed page
            }
        }

        /// <summary>
        /// Load all games from A-Z using the ?p=list API endpoint (not the JS-rendered pages).
        /// Reports each letter batch incrementally. Returns the letters that couldn't be loaded.
        /// </summary>
        public static async Task<List<string>> ScrapeGamesAsync(string system, IProgress<string> progress, IProgress<List<VimmGame>> gamesFound, CancellationToken ct = default)
        {
            string[] letters = { "#", "A","B","C","D","E","F","G","H","I","J","K","L","M","N","O","P","Q","R","S","T","U","V","W","X","Y","Z" };

            var failedLetters = new List<string>();
            foreach (var letter in letters)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report($"Fetching {system} games: letter '{letter}'...");

                try
                {
                    var games = await FetchLetterAsync(letter, system, ct);
                    if (games.Count > 0)
                    {
                        gamesFound?.Report(games);
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (ex is VimmRateLimitedException || ex is VimmBlockedException)
                {
                    throw; // the caller decides how to wait or stop
                }
                catch (Exception)
                {
                    failedLetters.Add(letter); // reported to the caller, never as a fake game
                }

            }
            return failedLetters;
        }

        private static List<VimmGame> ParseGamesFromHtml(string html, string system)
        {
            var games = new List<VimmGame>();

            // Added \s*=\s* to handle formatting inconsistencies like href= "/vault/..."
            var regex = new Regex(@"<a[^>]*href\s*=\s*[""']/vault/(\d{4,})[""'][^>]*>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            var matches = regex.Matches(html);

            var seenIds = new HashSet<string>();

            foreach (Match m in matches)
            {
                string vaultId = m.Groups[1].Value;
                string rawTitle = Regex.Replace(m.Groups[2].Value, "<.*?>", string.Empty);
                string title = System.Net.WebUtility.HtmlDecode(rawTitle).Trim();

                if (string.IsNullOrWhiteSpace(title)) continue;
                if (title.Length < 2) continue;
                if (seenIds.Contains(vaultId)) continue;

                seenIds.Add(vaultId);
                games.Add(new VimmGame
                {
                    Title = title,
                    VaultId = vaultId,
                    System = system
                });
            }

            return games;
        }
    }
}
