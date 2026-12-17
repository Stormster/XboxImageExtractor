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
        public string Id { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string System { get; set; } = string.Empty; // "Xbox360", "Xbox" or "X360-D" (Xbox 360 Digital)
        public List<string> Regions { get; set; } = new List<string>(); // flag names, or the cell text when Vimm shows no flag
        public string Version { get; set; } = string.Empty;
        public bool IsDigital { get; set; }                // "Digital media" (DLC, Arcade) rather than a disc
        public int Disc { get; set; } = 1;                 // 1 = the first (or only) disc; later discs are 2 to 99
        public string Url => Disc > 1 ? $"https://vimm.net/vault/{Id}?disc={Disc}" : $"https://vimm.net/vault/{Id}";
    }

    // The list filters Vimm's own Filters dialog offers (regions stay a local filter in the app)
    public sealed class VimmFilterOptions
    {
        public string Versions { get; set; } = "new";   // "new" (newest only), "old" (oldest only) or "all"
        public bool Translated { get; set; } = true;
        public bool Prototype { get; set; }
        public bool Demo { get; set; }
        public bool Unlicensed { get; set; }
        public bool Bonus { get; set; }                 // bonus discs

        private string NormalVersions => Versions == "old" || Versions == "all" ? Versions : "new";

        /// <summary>Query-string part for Vimm's filter URL. Built only from our own fixed words, never from stored text.</summary>
        public string ToQuery()
        {
            var q = new System.Text.StringBuilder();
            if (Translated) q.Append("&translated=1");
            if (Prototype) q.Append("&prototype=1");
            if (Demo) q.Append("&demo=1");
            if (Unlicensed) q.Append("&unlicensed=1");
            if (Bonus) q.Append("&bonus=1");
            q.Append("&version=").Append(NormalVersions);
            return q.ToString();
        }

        /// <summary>Short text that says which options a list was built with, to compare against the current ones.</summary>
        public string Signature => ToQuery().TrimStart('&');

        public VimmFilterOptions Copy() => (VimmFilterOptions)MemberwiseClone();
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
        // No redirects: one gated start is one request. A 3xx counts as a failed request.
        // Cookies live in memory only (Vimm remembers the list filters in its session cookie); nothing is written to disk.
        private static readonly HttpClient _httpClient = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = true,
            CookieContainer = new System.Net.CookieContainer()
        });

        // One gate for every vimm.net request: one at a time, at least MinGapMs between starts.
        // 2 s was too fast for a long run (Vimm answered 429 about every 45 pages), so it is 4 s.
        public const int MinGapMs = 4000;
        private static readonly TimeSpan DefaultRetryAfter = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromHours(24); // sanity bound only: the server's own value is kept
        private static readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private static long _lastStartTick = long.MinValue / 2;   // Environment.TickCount64 of the last request start
        private static long _slowDownUntilTick = long.MinValue / 2; // after a 429, nothing is sent before this time
        private static readonly TimeSpan BlockedPause = TimeSpan.FromMinutes(10);
        private static long _blockedUntilTick = long.MinValue / 2;  // after a human check, nothing is sent before this time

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
                if (now < _blockedUntilTick)
                    throw new VimmBlockedException(); // remembered human check: no request sent
                if (now < _slowDownUntilTick)
                    throw new VimmRateLimitedException(TimeSpan.FromMilliseconds(_slowDownUntilTick - now)); // no request sent

                long wait = _lastStartTick + MinGapMs - now;
                if (wait > 0) await Task.Delay((int)wait, ct);
                _lastStartTick = Environment.TickCount64;

                using var response = await _httpClient.GetAsync(url, ct);
                if ((int)response.StatusCode == 429)
                {
                    var ra = response.Headers.RetryAfter; // seconds, or a date
                    var retry = ra?.Delta ?? (ra?.Date != null ? ra.Date.Value - DateTimeOffset.UtcNow : DefaultRetryAfter);
                    if (retry < TimeSpan.FromSeconds(1)) retry = DefaultRetryAfter;
                    if (retry > MaxRetryAfter) retry = MaxRetryAfter;
                    _slowDownUntilTick = Environment.TickCount64 + (long)retry.TotalMilliseconds;
                    throw new VimmRateLimitedException(retry);
                }

                string body = await response.Content.ReadAsStringAsync(ct);
                if (body.Contains("Checking if you are human", StringComparison.OrdinalIgnoreCase))
                {
                    _blockedUntilTick = Environment.TickCount64 + (long)BlockedPause.TotalMilliseconds;
                    throw new VimmBlockedException();
                }
                int code = (int)response.StatusCode;
                if (code >= 300 && code < 400)
                    throw new HttpRequestException($"Vimm's Lair redirected the request ({code}).");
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
            // An honest client: the app's name and version, and where to find it
            string version = typeof(VimmScraper).Assembly
                .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
                .Select(a => a.InformationalVersion).FirstOrDefault() ?? "1.0";
            int plus = version.IndexOf('+');
            if (plus >= 0) version = version.Substring(0, plus);
            if (version.Length == 0) version = "1.0";
            _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"XboxImageExtractor/{version} (+https://github.com/Stormster/XboxImageExtractor)");
            _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "text/html");
            _httpClient.Timeout = TimeSpan.FromSeconds(20);
        }

        /// <summary>The systems the app lists. Vimm's own slugs.</summary>
        public static readonly string[] SystemSlugs = { "Xbox360", "Xbox", "X360-D" };

        /// <summary>
        /// Search Vimm's Lair (its own search page). system is a slug from SystemSlugs, or "All" for the three.
        /// URL: https://vimm.net/vault/?p=list&amp;q=halo  (all systems)  or  ...&amp;system=Xbox360&amp;q=halo
        /// Throws VimmRateLimitedException / VimmBlockedException / HttpRequestException; the caller shows them.
        /// </summary>
        public static async Task<List<VimmGame>> SearchGamesAsync(string query, string system, CancellationToken ct = default)
        {
            bool all = system == "All";
            string url = "https://vimm.net/vault/?p=list" + (all ? "" : $"&system={Uri.EscapeDataString(system)}") + $"&q={Uri.EscapeDataString(query)}";
            string html = await GetHtmlAsync(url, ct);
            return ParseRows(html, all ? null : system);
        }

        /// <summary>
        /// Fetch a single letter page from Vimm's Lair. Throws if the page can't be loaded.
        /// URL: https://vimm.net/vault/?p=list&system=Xbox360&section=A
        /// </summary>
        public static async Task<List<VimmGame>> FetchLetterAsync(string letter, string system, CancellationToken ct = default)
            => (await FetchLetterWithDiscsAsync(letter, system, ct)).Games;

        /// <summary>Same single request as FetchLetterAsync; DiscsAll also says whether that page's filter bar shows "Discs: All".</summary>
        public static async Task<(List<VimmGame> Games, bool DiscsAll)> FetchLetterWithDiscsAsync(string letter, string system, CancellationToken ct = default)
        {
            try
            {
                string section = letter == "#" ? "number" : letter;
                string url = $"https://vimm.net/vault/?p=list&system={system}&section={section}";
                string html = await GetHtmlAsync(url, ct);
                return (ParseRows(html, system), ShowsAllDiscs(html));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw; // cancelled by the caller, not a failed page
            }
        }

        private static readonly Regex DiscsAllRegex = new Regex(@"Discs:\s*<div\s+class\s*=\s*[""']rounded[""']\s*>\s*All\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Does the page's filter bar say "Discs: All"?</summary>
        public static bool ShowsAllDiscs(string html) => DiscsAllRegex.IsMatch(html);

        /// <summary>
        /// The first list page of a system, requested through Vimm's filter URL (the same request as saving the Filters
        /// dialog, which is a plain GET). The response is that section's list page, and Vimm remembers the filters in its
        /// session cookie for the later pages. DiscsAll says whether the page's filter bar confirms "Discs: All".
        /// URL: https://vimm.net/vault/?p=list&amp;action=filters&amp;section=number&amp;system=Xbox360&amp;countries_all=1&amp;translated=1&amp;version=new&amp;discs=all
        /// </summary>
        public static async Task<(List<VimmGame> Games, bool DiscsAll)> FetchFirstPageWithFiltersAsync(string system, VimmFilterOptions options, CancellationToken ct = default)
        {
            if (!SystemSlugs.Contains(system)) throw new ArgumentException("Unknown system.", nameof(system));
            string section = Sections[0] == "#" ? "number" : Sections[0];
            string url = $"https://vimm.net/vault/?p=list&action=filters&section={section}&system={system}&countries_all=1{options.ToQuery()}&discs=all";
            string html = await GetHtmlAsync(url, ct);
            return (ParseRows(html, system), ShowsAllDiscs(html));
        }

        /// <summary>Most pages followed for one section: a safety limit (the biggest section is about 4 pages).</summary>
        public const int MaxPagesPerSection = 20;

        // The pager's own links: /vault/<system>/<section letter or "number">/?page=N. Nothing else is ever followed.
        private static readonly Regex PageLinkRegex = new Regex(
            @"\bhref\s*=\s*[""'](/vault/(Xbox360|Xbox|X360-D)/([A-Z]|number)/\?page=([0-9]{1,3}))[""']",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>The page numbers the pager links to for this system and section (validated hrefs only).</summary>
        public static List<int> FindPageLinks(string html, string system, string section)
        {
            string sec = section == "#" ? "number" : section;
            var pages = new List<int>();
            foreach (Match m in PageLinkRegex.Matches(html))
            {
                if (m.Groups[2].Value != system || m.Groups[3].Value != sec) continue;
                if (int.TryParse(m.Groups[4].Value, out int n) && n >= 2 && !pages.Contains(n)) pages.Add(n);
            }
            return pages;
        }

        /// <summary>
        /// One whole section (a letter, or "#"): page 1, then the "Next" pager links until there are none (at most
        /// MaxPagesPerSection), every page through the gate. Rows are merged by id and disc. DiscsAll is true only if every
        /// page confirmed "Discs: All". first = send page 1 through the filters URL (so Vimm remembers the options).
        /// onPage(n) is told before each page is requested. onRateLimited is asked what to do on a 429: return true to
        /// retry that page (after waiting), false to give up (the exception is rethrown). Other failures are thrown.
        /// </summary>
        public static async Task<(List<VimmGame> Games, bool DiscsAll)> FetchSectionAsync(
            string system, string section, bool first, VimmFilterOptions options, CancellationToken ct = default,
            Action<int>? onPage = null, Func<VimmRateLimitedException, Task<bool>>? onRateLimited = null)
        {
            if (!SystemSlugs.Contains(system)) throw new ArgumentException("Unknown system.", nameof(system));
            if (!Sections.Contains(section)) throw new ArgumentException("Unknown section.", nameof(section));
            string sec = section == "#" ? "number" : section;
            var games = new List<VimmGame>();
            var seen = new HashSet<(string, int)>();
            bool discsAll = true;
            int page = 1;
            while (true)
            {
                string url = page == 1
                    ? (first
                        ? $"https://vimm.net/vault/?p=list&action=filters&section={sec}&system={system}&countries_all=1{options.ToQuery()}&discs=all"
                        : $"https://vimm.net/vault/?p=list&system={system}&section={sec}")
                    : $"https://vimm.net/vault/{system}/{sec}/?page={page}";
                onPage?.Invoke(page);
                string html;
                while (true)
                {
                    try { html = await GetHtmlAsync(url, ct); break; }
                    catch (VimmRateLimitedException ex)
                    {
                        if (onRateLimited == null || !await onRateLimited(ex)) throw;
                    }
                }
                foreach (var g in ParseRows(html, system))
                    if (seen.Add((g.Id, g.Disc))) games.Add(g);
                if (!ShowsAllDiscs(html)) discsAll = false;
                if (page >= MaxPagesPerSection || !FindPageLinks(html, system, section).Contains(page + 1)) break;
                page++;
            }
            return (games, discsAll);
        }

        /// <summary>The list pages of one system: "#" (numbers) then A to Z. 27 pages.</summary>
        public static readonly string[] Sections =
            { "#", "A","B","C","D","E","F","G","H","I","J","K","L","M","N","O","P","Q","R","S","T","U","V","W","X","Y","Z" };

        private static readonly Regex RowRegex = new Regex(@"<tr(?:\s[^>]*)?>(.*?)</tr>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
        private static readonly Regex CellRegex = new Regex(@"<td(?:\s[^>]*)?>(.*?)</td>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
        private static readonly Regex LinkRegex = new Regex(@"<a\b[^>]*\bhref\s*=\s*[""']/vault/([0-9]{1,9})(?:\?disc=([0-9]{1,2}))?[""'][^>]*>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
        private static readonly Regex DiscBadgeRegex = new Regex(@"\btitle\s*=\s*[""']Disc ([0-9]{1,2})[""']", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex ImgRegex = new Regex(@"<img\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex TitleAttrRegex = new Regex(@"\btitle\s*=\s*[""']([^""']*)[""']", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex TagRegex = new Regex("<.*?>", RegexOptions.Singleline | RegexOptions.Compiled);

        private static string PlainText(string html) => System.Net.WebUtility.HtmlDecode(TagRegex.Replace(html, string.Empty)).Trim();

        /// <summary>
        /// The one row parser, used for search results and letter pages.
        /// pageSystem is the system of a per-system page (no System column); null means the all-systems
        /// layout, where the first column is the system. Header rows (th) and other systems are skipped.
        /// </summary>
        public static List<VimmGame> ParseRows(string html, string? pageSystem)
        {
            var games = new List<VimmGame>();
            var seen = new HashSet<string>();
            int offset = pageSystem == null ? 1 : 0;

            foreach (Match row in RowRegex.Matches(html))
            {
                string rowHtml = row.Groups[1].Value;
                if (rowHtml.Contains("<th", StringComparison.OrdinalIgnoreCase)) continue;

                var cells = CellRegex.Matches(rowHtml);
                if (cells.Count < offset + 3) continue; // title, region, version at least

                string system = pageSystem ?? PlainText(cells[0].Groups[1].Value);
                if (!SystemSlugs.Contains(system)) continue;

                string titleCell = cells[offset].Groups[1].Value;
                var link = LinkRegex.Match(titleCell);
                if (!link.Success) continue;
                string id = link.Groups[1].Value;
                string title = PlainText(link.Groups[3].Value);

                // Later discs: ?disc=N in the link and/or a "Disc N" badge beside it. Only 1 to 99 counts, anything else is disc 1.
                int disc = 1;
                if (link.Groups[2].Success)
                {
                    if (int.TryParse(link.Groups[2].Value, out int fromLink) && fromLink >= 1) disc = fromLink;
                }
                else
                {
                    var badge = DiscBadgeRegex.Match(titleCell);
                    if (badge.Success && int.TryParse(badge.Groups[1].Value, out int fromBadge) && fromBadge >= 1) disc = fromBadge;
                }
                if (title.Length == 0 || !seen.Add($"{id}/{disc}")) continue;

                // Media icon: title="Disc" or "Digital media"
                bool digital = system == "X360-D";
                foreach (Match img in ImgRegex.Matches(titleCell))
                {
                    if (img.Value.Contains("media-icon", StringComparison.OrdinalIgnoreCase))
                    {
                        var t = TitleAttrRegex.Match(img.Value);
                        if (t.Success) digital = t.Groups[1].Value.Contains("Digital", StringComparison.OrdinalIgnoreCase);
                    }
                }

                // Region: flag names, or plain text such as "Latin America" when there is no flag
                var regions = new List<string>();
                string regionCell = cells[offset + 1].Groups[1].Value;
                foreach (Match img in ImgRegex.Matches(regionCell))
                {
                    var t = TitleAttrRegex.Match(img.Value);
                    if (t.Success && t.Groups[1].Value.Trim().Length > 0) regions.Add(System.Net.WebUtility.HtmlDecode(t.Groups[1].Value).Trim());
                }
                if (regions.Count == 0)
                {
                    string text = PlainText(regionCell);
                    if (text.Length > 0 && text != "-") regions.Add(text);
                }

                games.Add(new VimmGame
                {
                    Id = id,
                    Title = title,
                    System = system,
                    Regions = regions,
                    Version = PlainText(cells[offset + 2].Groups[1].Value),
                    IsDigital = digital,
                    Disc = disc
                });
            }
            return games;
        }
    }
}
