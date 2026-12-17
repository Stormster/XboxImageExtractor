using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using XboxImageExtractor.Core;

namespace XboxImageExtractor.UI
{
    // Get Games tab: finds games on Vimm's Lair and opens their page in the user's own browser.
    // Downloading happens there, not in this app.
    public partial class MainForm
    {
        private const int MinSearchChars = 3;     // Vimm's own minimum
        private const string NoSavedMatchText = "No match in your saved list.";
        private const string EmptyGamesText = "Type at least 3 letters to search Vimm's Lair.";

        // What the System drop-down offers, and which Vimm systems each choice covers
        private static readonly (string Label, string[] Slugs)[] SystemChoices =
        {
            ("All", new[] { "Xbox360", "Xbox", "X360-D" }),
            ("Xbox 360", new[] { "Xbox360" }),
            ("Xbox", new[] { "Xbox" }),
            ("Xbox 360 (Digital)", new[] { "X360-D" }),
        };

        private ListView lvGames;
        private TextBox txtSearchGames;
        private ComboBox cbSystemFilter;
        private Button btnLoadGameList;
        private Button btnVimmOptions;
        private Button btnOpenOnVimm;
        private Label lblGamesInfo;                // empty state, progress and messages
        private Button btnGamesRetry;
        private Button btnGamesOpenBrowser;
        private Action? _gamesRetryAction;
        private bool _gamesProblem;                // the info line shows an error, so list refreshes leave it alone
        private System.Windows.Forms.Timer _searchDebounceTimer;
        private System.Windows.Forms.Timer _retryTimer;
        private DateTime _retryDueUtc;
        private CancellationTokenSource? _searchCts;
        private CancellationTokenSource? _browseCts; // running "Browse full list"
        private ListViewSorter _gamesSorter;
        private List<VimmGame> _allGames = new List<VimmGame>();   // everything we know locally
        private readonly Dictionary<string, SavedGameList> _savedLists = new(); // saved full lists by system, loaded at startup
        private ComboBox cbRegionFilter;
        private CheckBox chkIncludeWorld;
        private LinkLabel lblListSaved;                              // "Game list saved <date>." (with a Refresh list link when it is stale)
        private Label lblDlcNote;                                    // DLC is not in Vimm's A-Z lists; shown under local results that include Xbox 360 (Digital)
        private Label lblDiscNote;                                   // about multi-disc games; depends on what is saved
        private LinkLabel lnkSearchDirect;                          // "Search Vimm's Lair directly", under the results
        private List<VimmGame>? _searchResults;                      // answer of the last search sent to Vimm (null: showing the local list)

        private static readonly object[] RegionChoices = { "All regions", "USA", "Europe", "World", "Japan", "Other" };
        private static readonly string[] NamedRegions = { "USA", "Europe", "World", "Japan" };

        // Exact match on any of the game's regions; "Other" is any region that is not one of the four named ones.
        // World releases are added to a specific region while "Include World releases" is ticked.
        private bool MatchesRegion(VimmGame g)
        {
            string region = (string)(cbRegionFilter.SelectedItem ?? "All regions");
            if (region == "All regions") return true;
            bool Has(string r) => g.Regions.Any(x => string.Equals(x, r, StringComparison.OrdinalIgnoreCase));
            bool match = region == "Other" ? g.Regions.Any(x => !NamedRegions.Contains(x, StringComparer.OrdinalIgnoreCase)) : Has(region);
            return match || (chkIncludeWorld.Checked && Has("World"));
        }

        private string[] SelectedSlugs => SystemChoices[Math.Max(0, cbSystemFilter.SelectedIndex)].Slugs;
        private string SelectedSystemParam => SelectedSlugs.Length == 1 ? SelectedSlugs[0] : "All";

        private static string SystemLabel(string slug) => slug switch
        {
            "Xbox360" => "Xbox 360",
            "Xbox" => "Xbox",
            "X360-D" => "Xbox 360 (Digital)",
            _ => slug
        };

        private TabPage BuildGetGamesTab()
        {
            var tab = new TabPage("Get Games");

            var lblFilter = new Label { Text = "System:", Margin = new Padding(3, 8, 3, 3), AutoSize = true };
            cbSystemFilter = new ComboBox { Width = 140, DropDownStyle = ComboBoxStyle.DropDownList };
            cbSystemFilter.Items.AddRange(SystemChoices.Select(c => (object)c.Label).ToArray());
            cbSystemFilter.SelectedIndex = 0;
            cbSystemFilter.SelectedIndexChanged += (s, e) => { UpdateListStatus(); OnSearchInputChanged(); };

            var lblRegion = new Label { Text = "Region:", Margin = new Padding(15, 8, 3, 3), AutoSize = true };
            cbRegionFilter = new ComboBox { Width = 110, DropDownStyle = ComboBoxStyle.DropDownList };
            cbRegionFilter.Items.AddRange(RegionChoices);
            cbRegionFilter.SelectedIndex = 0;
            chkIncludeWorld = new CheckBox { Text = "Include World releases", Checked = true, AutoSize = true, Margin = new Padding(6, 6, 3, 3) };
            cbRegionFilter.SelectedIndexChanged += (s, e) =>
            {
                // World rows are added to a specific region; "All regions" and "World" already include them
                chkIncludeWorld.Enabled = cbRegionFilter.SelectedIndex > 0 && (string)cbRegionFilter.SelectedItem! != "World";
                FilterGameList();
            };
            chkIncludeWorld.CheckedChanged += (s, e) => FilterGameList();
            chkIncludeWorld.Enabled = false;

            var lblSearch = new Label { Text = "Search:", Margin = new Padding(15, 8, 3, 3), AutoSize = true };
            txtSearchGames = new TextBox { Width = 230, PlaceholderText = "Type a game name..." };
            txtSearchGames.TextChanged += (s, e) => OnSearchInputChanged();

            // Debounced search: waits until typing stops
            _searchDebounceTimer = new System.Windows.Forms.Timer { Interval = 700 };
            _searchDebounceTimer.Tick += async (s, e) =>
            {
                _searchDebounceTimer.Stop();
                await RunSearchAsync();
            };

            // Counts down a "slow down" wait; Retry only works once it is over
            _retryTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _retryTimer.Tick += (s, e) => UpdateRetryCountdown();

            btnLoadGameList = new Button { Text = "Browse full list", Margin = new Padding(15, 3, 3, 3), Width = 130, Height = 28 };
            btnLoadGameList.Click += BtnLoadGameList_Click;

            btnVimmOptions = new Button { Text = "Vimm options\u2026", AutoSize = true, Height = 28 };
            btnVimmOptions.Click += (s, e) => ShowVimmOptionsDialog();
            _tips.SetToolTip(btnVimmOptions, "Which games Vimm's full list includes: versions, translations, prototypes and so on.");
            btnOpenOnVimm = new Button { Text = "Open on Vimm's Lair", Width = 150, Height = 28, Enabled = false };
            _tips.SetToolTip(btnLoadGameList, "Loads Vimm's whole list for the chosen system, one page at a time, so searching needs no further requests.");
            _tips.SetToolTip(btnOpenOnVimm, "Opens the game's page on Vimm's Lair in your web browser. You download it there.");
            btnOpenOnVimm.Click += (s, e) => OpenSelectedOnVimm();

            lvGames = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                MultiSelect = false
            };
            lvGames.Columns.Add("Title", 360);
            lvGames.Columns.Add("System", 120);
            lvGames.Columns.Add("Type", 60);
            lvGames.Columns.Add("Region", 130);
            lvGames.Columns.Add("Version", 60);
            lvGames.Columns.Add("Disc", 45);
            // Title takes whatever width the other columns leave, so nothing is cut off at the right edge
            lvGames.ClientSizeChanged += (s, e) =>
            {
                int others = 0;
                for (int i = 1; i < lvGames.Columns.Count; i++) others += lvGames.Columns[i].Width;
                lvGames.Columns[0].Width = Math.Max(180, lvGames.ClientSize.Width - others - 4);
            };
            // The Disc column sorts as a number (blank = disc 1); the others as text
            _gamesSorter = new ListViewSorter(lvGames, (item, col) => col == 5 ? (IComparable)(item.Tag is VimmGame g ? g.Disc : 1) : item.SubItems[col].Text);
            lvGames.MouseDoubleClick += (s, e) => { if (lvGames.GetItemAt(e.X, e.Y) != null) OpenSelectedOnVimm(); };
            lvGames.SelectedIndexChanged += (s, e) => { btnOpenOnVimm.Enabled = lvGames.SelectedItems.Count > 0; };

            // Controls sit in a top bar; the list fills the rest, so nothing falls off the tab
            var pnlGamesTop = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true };
            // Each label stays with its control when the bar wraps; search comes first
            static FlowLayoutPanel Group(params Control[] items)
            {
                var g = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0) };
                g.Controls.AddRange(items);
                return g;
            }
            lblSearch.Margin = new Padding(3, 8, 3, 3);
            lblFilter.Margin = new Padding(15, 8, 3, 3);
            pnlGamesTop.Controls.Add(Group(lblSearch, txtSearchGames));
            pnlGamesTop.Controls.Add(Group(btnLoadGameList, btnVimmOptions, btnOpenOnVimm));
            pnlGamesTop.Controls.Add(Group(lblFilter, cbSystemFilter));
            pnlGamesTop.Controls.Add(Group(lblRegion, cbRegionFilter, chkIncludeWorld));
            lblListSaved = new LinkLabel { AutoSize = true, MaximumSize = new Size(640, 0), Margin = new Padding(15, 8, 3, 3), ForeColor = SystemColors.GrayText };
            lblListSaved.LinkClicked += (s, e) => { if (_browseCts == null) btnLoadGameList.PerformClick(); }; // same as the Refresh list button
            pnlGamesTop.Controls.Add(lblListSaved);

            // One gated request on demand, for a game the saved list does not have
            lnkSearchDirect = new LinkLabel { Text = "Search Vimm's Lair directly", AutoSize = true, Dock = DockStyle.Bottom, Padding = new Padding(0, 6, 0, 0), Visible = false };
            lnkSearchDirect.LinkClicked += (s, e) => _ = RunSearchAsync(direct: true);
            _tips.SetToolTip(lnkSearchDirect, "Asks Vimm's Lair for this search (one request). New games found are added to your saved list. Direct searches list only the first disc.");

            lblGamesInfo = new Label { AutoSize = true, MaximumSize = new Size(640, 0), Margin = new Padding(3, 6, 3, 3), Text = EmptyGamesText };
            btnGamesRetry = new Button { Text = "Retry", AutoSize = true, Visible = false };
            btnGamesRetry.Click += (s, e) => _gamesRetryAction?.Invoke();
            btnGamesOpenBrowser = new Button { Text = "Open in browser", AutoSize = true, Visible = false };
            btnGamesOpenBrowser.Click += (s, e) => OpenInBrowser("https://vimm.net/vault/");
            var pnlGamesInfo = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
            pnlGamesInfo.Controls.Add(lblGamesInfo);
            pnlGamesInfo.Controls.Add(btnGamesRetry);
            pnlGamesInfo.Controls.Add(btnGamesOpenBrowser);

            lblDlcNote = new Label
            {
                Text = "DLC and add-ons aren't in Vimm's A\u2013Z lists. Use Search Vimm's Lair directly to find them.",
                Dock = DockStyle.Bottom,
                AutoSize = true,
                ForeColor = SystemColors.GrayText,
                Visible = false
            };

            lblDiscNote = new Label
            {
                Dock = DockStyle.Bottom,
                AutoSize = true,
                ForeColor = SystemColors.GrayText,
                Padding = new Padding(0, 6, 0, 0)
            };

            tab.Padding = new Padding(10);
            // The note wraps at the tab's width instead of running off the edge
            void FitDiscNote() => lblDiscNote.MaximumSize = new Size(Math.Max(100, tab.ClientSize.Width - tab.Padding.Horizontal), 0);
            tab.Resize += (s, e) => { FitDiscNote(); lblDlcNote.MaximumSize = lblDiscNote.MaximumSize; };
            FitDiscNote();
            lblDlcNote.MaximumSize = lblDiscNote.MaximumSize;
            LoadSavedLists(); // from disk, no network
            tab.Controls.Add(lvGames);
            tab.Controls.Add(lnkSearchDirect);
            tab.Controls.Add(lblDlcNote);
            tab.Controls.Add(lblDiscNote);
            tab.Controls.Add(pnlGamesInfo);
            tab.Controls.Add(pnlGamesTop);
            UpdateListStatus();
            FilterGameList();
            return tab;
        }

        // "Vimm options..." dialog: which games Vimm's full list includes (the same choices as Vimm's own Filters dialog)
        private void ShowVimmOptionsDialog()
        {
            var o = _settings.VimmOptions;
            using var dlg = new Form
            {
                Text = "Vimm options",
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                MaximizeBox = false,
                MinimizeBox = false,
                ShowInTaskbar = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(12)
            };
            var panel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };

            var grpVersions = new GroupBox { Text = "Versions", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 4, 8, 6) };
            var versionsFlow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
            var rbNew = new RadioButton { Text = "Newest only", AutoSize = true, Checked = o.Versions != "old" && o.Versions != "all" };
            var rbOld = new RadioButton { Text = "Oldest only", AutoSize = true, Checked = o.Versions == "old" };
            var rbAll = new RadioButton { Text = "All versions", AutoSize = true, Checked = o.Versions == "all" };
            versionsFlow.Controls.AddRange(new Control[] { rbNew, rbOld, rbAll });
            grpVersions.Controls.Add(versionsFlow);

            var grpExtras = new GroupBox { Text = "Extras", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 4, 8, 6) };
            var extrasFlow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
            var chkTranslated = new CheckBox { Text = "Translated", AutoSize = true, Checked = o.Translated };
            var chkPrototype = new CheckBox { Text = "Prototype", AutoSize = true, Checked = o.Prototype };
            var chkDemo = new CheckBox { Text = "Demo", AutoSize = true, Checked = o.Demo };
            var chkUnlicensed = new CheckBox { Text = "Unlicensed", AutoSize = true, Checked = o.Unlicensed };
            var chkBonus = new CheckBox { Text = "Bonus disc", AutoSize = true, Checked = o.Bonus };
            extrasFlow.Controls.AddRange(new Control[] { chkTranslated, chkPrototype, chkDemo, chkUnlicensed, chkBonus });
            grpExtras.Controls.Add(extrasFlow);

            var lblNote = new Label
            {
                Text = "Applied when the full list is loaded. Refresh the list after changing them.",
                AutoSize = true,
                MaximumSize = new Size(300, 0),
                ForeColor = SystemColors.GrayText,
                Margin = new Padding(3, 8, 3, 8)
            };

            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Width = 300 };
            var btnCancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
            var btnOk = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
            buttons.Controls.Add(btnCancel);
            buttons.Controls.Add(btnOk);
            dlg.AcceptButton = btnOk;
            dlg.CancelButton = btnCancel;

            panel.Controls.AddRange(new Control[] { grpVersions, grpExtras, lblNote, buttons });
            dlg.Controls.Add(panel);
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            _settings.VimmOptions = new VimmFilterOptions
            {
                Versions = rbAll.Checked ? "all" : rbOld.Checked ? "old" : "new",
                Translated = chkTranslated.Checked,
                Prototype = chkPrototype.Checked,
                Demo = chkDemo.Checked,
                Unlicensed = chkUnlicensed.Checked,
                Bonus = chkBonus.Checked
            };
            _settings.Save();
            UpdateListStatus(); // a saved list built with other options now says so
        }

        // Opens a vimm.net page in the user's default browser
        private static readonly Regex VimmVaultUrl = new Regex(@"\Ahttps://vimm\.net/vault/(?:[0-9]{1,9}(?:\?disc=(?:[2-9]|[1-9][0-9]))?)?\z", RegexOptions.Compiled);

        private void OpenInBrowser(string url)
        {
            if (!VimmVaultUrl.IsMatch(url)) return; // only ever https://vimm.net/vault/, a game page, or a game page with ?disc=2 to 99 (ASCII digits)
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception)
            {
                SetGamesInfo("Couldn't open your browser. Go to vimm.net and search for the game there.", null, true);
            }
        }

        private void OpenSelectedOnVimm()
        {
            if (lvGames.SelectedItems.Count == 0 || lvGames.SelectedItems[0].Tag is not VimmGame game) return;
            OpenInBrowser(game.Url);
        }

        // Message line above the games list; retry (if given) shows a Retry button that runs it
        private void SetGamesInfo(string text, Action? retry = null, bool problem = false, bool offerBrowser = false)
        {
            if (IsDisposed) return;
            _retryTimer.Stop();
            lblGamesInfo.Text = text;
            _gamesRetryAction = retry;
            _gamesProblem = problem;
            btnGamesRetry.Visible = retry != null;
            btnGamesRetry.Enabled = true;
            btnGamesOpenBrowser.Visible = offerBrowser;
        }

        // Vimm asked us to slow down: say so, count down, and enable Retry only when it is due
        private void ShowRateLimited(TimeSpan wait, Action retry)
        {
            if (IsDisposed) return;
            SetGamesInfo(string.Empty, retry, true);
            _retryDueUtc = DateTime.UtcNow + wait;
            btnGamesRetry.Enabled = false;
            UpdateRetryCountdown();
            _retryTimer.Start();
        }

        private void UpdateRetryCountdown()
        {
            int left = (int)Math.Ceiling((_retryDueUtc - DateTime.UtcNow).TotalSeconds);
            if (left > 0)
            {
                lblGamesInfo.Text = $"Vimm's Lair asked us to slow down. Try again in {HowLong(left)}.";
                return;
            }
            _retryTimer.Stop();
            lblGamesInfo.Text = "Vimm's Lair asked us to slow down. You can try again now.";
            btnGamesRetry.Enabled = true;
        }

        private void ShowBlocked()
            => SetGamesInfo("Vimm's Lair is asking for a human check. Open vimm.net in your browser. The app will wait 10 minutes before trying again.", null, true, true);

        // The user changed the text or the system: drop old results and decide between local filtering and a Vimm search
        private void OnSearchInputChanged()
        {
            if (_searchDebounceTimer == null || lvGames == null) return; // still building the tab
            _searchDebounceTimer.Stop();
            _searchCts?.Cancel();   // the old search is for text or a system that is gone
            _searchResults = null;
            _gamesProblem = false;
            FilterGameList();
            if (!IsCoveredBySavedList() && txtSearchGames.Text.Trim().Length >= MinSearchChars)
                _searchDebounceTimer.Start();
        }

        // Is there a saved full list for every system the System box covers?
        private bool IsCoveredBySavedList() => SelectedSlugs.All(_savedLists.ContainsKey);

        private void LoadSavedLists()
        {
            foreach (var slug in VimmScraper.SystemSlugs)
            {
                var list = VimmListStore.Load(slug);
                if (list != null) _savedLists[slug] = list;
            }
            RebuildPool(null);
        }

        // _allGames = the saved lists, with the games of a running fetch laid over them
        private void RebuildPool(Dictionary<string, List<VimmGame>>? fresh)
        {
            var pool = new Dictionary<string, VimmGame>();
            foreach (var slug in VimmScraper.SystemSlugs)
            {
                if (fresh != null && fresh.TryGetValue(slug, out var list))
                    foreach (var g in list) pool[$"{g.Id}/{g.Disc}"] = g;
                if (_savedLists.TryGetValue(slug, out var saved))
                    foreach (var g in saved.Games) pool.TryAdd($"{g.Id}/{g.Disc}", g);
            }
            _allGames = pool.Values.OrderBy(g => g.Title, StringComparer.OrdinalIgnoreCase).ThenBy(g => g.Disc).ToList();
        }

        // "Game list saved <date>." for the chosen system, and Browse becomes Refresh once it is saved
        private void UpdateListStatus()
        {
            if (lblListSaved == null || btnLoadGameList == null) return;
            var slugs = SelectedSlugs;
            var saved = slugs.Where(_savedLists.ContainsKey).ToList();
            string text;
            if (saved.Count == slugs.Length)
            {
                var oldest = saved.Min(sl => _savedLists[sl].SavedUtc);
                if (saved.Any(sl => _savedLists[sl].IsOld))
                {
                    int months = Math.Max(1, (int)((DateTime.UtcNow - oldest).TotalDays / 30));
                    text = $"Game list is {months} month{(months == 1 ? "" : "s")} old; Vimm may have added games since. Refresh list";
                }
                else
                    text = $"Game list from {oldest.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture)}" + (saved.Any(sl => _savedLists[sl].IsBundled) ? " (included with the app). Refresh list" : ".");
                if (saved.Any(sl => _savedLists[sl].Options != _settings.VimmOptions.Signature))
                    text += (text.EndsWith("Refresh list") ? ". " : " ") + "Saved with different options. Refresh list to apply.";
            }
            else if (saved.Count == 0)
                text = "No saved game list yet. Browse the full list once and searching will not need Vimm's Lair.";
            else
                text = $"Saved for {string.Join(", ", saved.Select(SystemLabel))}; not yet for {string.Join(", ", slugs.Except(saved).Select(SystemLabel))}.";
            lblListSaved.Text = text;
            // "Refresh list" (the last one in the text) is a link to the same action as the button
            int link = text.LastIndexOf("Refresh list", StringComparison.Ordinal);
            lblListSaved.LinkArea = link >= 0 ? new LinkArea(link, "Refresh list".Length) : new LinkArea(0, 0);
            // Disc note: a saved list loaded with "Discs: All" has every disc, so then there is nothing to say
            if (lblDiscNote != null)
            {
                bool allDiscs = saved.Count == slugs.Length && saved.All(sl => !NeedsDiscConfirmation(sl) || _savedLists[sl].DiscsAll);
                lblDiscNote.Visible = !allDiscs;
                lblDiscNote.Text = saved.Count < slugs.Length
                    ? "Searching Vimm directly shows only the first disc of multi-disc games. Load the full list once to include every disc."
                    : "This saved list has only the first disc of multi-disc games. Refresh the list to include every disc.";
            }
            if (_browseCts == null) btnLoadGameList.Text = saved.Count == slugs.Length ? "Refresh list" : "Browse full list";
        }

        private static readonly TimeSpan MaxAutoWait = TimeSpan.FromMinutes(2);

        private static string HowLong(int seconds)
            => seconds > 90 * 60 ? $"about {(seconds + 1800) / 3600} hours"
             : seconds >= 120 ? $"about {(seconds + 59) / 60} minutes"
             : $"about {seconds} seconds";

        // The page count is not known up front (big letters have several pages), so these are typical sizes
        private static int TypicalPages(string slug) => slug switch { "Xbox360" => 38, "Xbox" => 30, _ => 35 };

        private static string EstimateText(int pages)
        {
            int minutes = (int)Math.Round(pages * VimmScraper.MinGapMs / 60000.0);
            return $"about {pages} pages, " + (minutes <= 1 ? "roughly a minute" : $"roughly {minutes} minutes");
        }

        // direct = the "Search Vimm's Lair directly" link: ask Vimm even though a saved list covers the search
        private async Task RunSearchAsync(bool direct = false)
        {
            string query = txtSearchGames.Text.Trim();
            if (query.Length < MinSearchChars) return;
            if (!direct && IsCoveredBySavedList()) { FilterGameList(); return; } // no request: filter the saved list
            if (_browseCts != null)
            {
                // A Browse is loading the list; no second kind of request meanwhile. Local filtering of what is loaded still works.
                SetGamesInfo("Loading the full list\u2026 search will use it when done.");
                return;
            }

            _searchCts?.Cancel();
            var cts = _searchCts = new CancellationTokenSource();
            var token = cts.Token;
            int systemIndex = cbSystemFilter.SelectedIndex;
            _gamesProblem = false;
            SetGamesInfo($"Searching for '{query}'...");
            if (direct) lnkSearchDirect.Enabled = false; // one direct search at a time
            try
            {
                var results = await VimmScraper.SearchGamesAsync(query, SelectedSystemParam, token);
                if (token.IsCancellationRequested) return;
                // The box or the system changed while we waited: these results are stale
                if (txtSearchGames.Text.Trim() != query || cbSystemFilter.SelectedIndex != systemIndex) return;
                _searchResults = results;
                if (direct) MergeIntoSavedLists(results);
                FilterGameList();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // a newer search replaced this one
            }
            catch (VimmRateLimitedException ex)
            {
                if (!token.IsCancellationRequested) ShowRateLimited(ex.RetryAfter, () => _ = RunSearchAsync(direct));
            }
            catch (VimmBlockedException)
            {
                if (!token.IsCancellationRequested) ShowBlocked();
            }
            catch (Exception)
            {
                if (!token.IsCancellationRequested)
                    SetGamesInfo("Couldn't reach Vimm's Lair.", () => _ = RunSearchAsync(direct), true);
            }
            finally
            {
                if (direct && !IsDisposed) lnkSearchDirect.Enabled = true; // also when cancelled or replaced by a newer search
            }
        }

        // Games a direct search found that the saved list lacks are added to it (by id and disc) and the file is saved again
        private void MergeIntoSavedLists(List<VimmGame> results)
        {
            bool changed = false;
            foreach (var bySystem in results.GroupBy(g => g.System))
            {
                if (!_savedLists.TryGetValue(bySystem.Key, out var saved)) continue;
                var known = new HashSet<(string, int)>(saved.Games.Select(g => (g.Id, g.Disc)));
                var added = bySystem.Where(g => known.Add((g.Id, g.Disc))).ToList();
                if (added.Count == 0) continue;
                saved.Games.AddRange(added);
                if (VimmListStore.Save(saved)) saved.IsBundled = false; // now the user's own file; a failed save is not fatal; the list is still used this session
                changed = true;
            }
            if (changed) RebuildPool(null);
        }

        // Starts the full-list fetch (or refresh); while it runs the same button cancels it
        private async void BtnLoadGameList_Click(object? sender, EventArgs e)
        {
            if (_browseCts != null)
            {
                _browseCts.Cancel();
                btnLoadGameList.Enabled = false;
                btnLoadGameList.Text = "Cancelling...";
                return;
            }
            var slugs = SelectedSlugs;
            int total = slugs.Sum(TypicalPages);
            var ask = MessageBox.Show($"This loads {EstimateText(total)} from Vimm's Lair. The app waits about {VimmScraper.MinGapMs / 1000} seconds between pages to be gentle, so it goes slowly. The list is saved on this PC, so you only need to do this once; use Refresh list later to pick up new games. You can cancel any time.",
                "Load the full list", MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
            if (ask != DialogResult.OK) return;

            var cts = _browseCts = new CancellationTokenSource();
            var ct = cts.Token;
            btnLoadGameList.Text = "Cancel";
            _searchDebounceTimer.Stop();
            _searchCts?.Cancel();
            var fresh = new Dictionary<string, List<VimmGame>>();
            RebuildPool(fresh);
            FilterGameList();
            SetGamesInfo($"This loads {EstimateText(total)} from Vimm's Lair.");

            var options = _settings.VimmOptions.Copy(); // fixed for this load; a change in the dialog applies to the next one
            var discsApplied = new Dictionary<string, bool>();
            int failedPages = 0, slowDowns = 0, savedSystems = 0, failedInARow = 0;
            try
            {
                foreach (var slug in slugs)
                {
                    var list = fresh[slug] = new List<VimmGame>();
                    int failedHere = 0;
                    foreach (var section in VimmScraper.Sections)
                    {
                        ct.ThrowIfCancellationRequested();
                        string sectionName = section == "#" ? "numbers" : section;
                        try
                        {
                            // Page 1 of the first section comes through the filters URL (same single gated request) so Vimm
                            // remembers the options and the disc setting for the pages that follow. Later pages of the
                            // section are followed from the pager links.
                            var result = await VimmScraper.FetchSectionAsync(slug, section, section == VimmScraper.Sections[0], options, ct,
                                n => SetGamesInfo($"Loading {SystemLabel(slug)}: {sectionName}, page {n}..."),
                                async ex =>
                                {
                                    // Wait and retry only for a short slow-down; a long one stops the browse (countdown + Retry below)
                                    if (ex.RetryAfter > MaxAutoWait || ++slowDowns >= 3) return false; // keep what loaded
                                    await WaitOutSlowDownAsync(ex.RetryAfter, ct);
                                    return true;
                                });
                            list.AddRange(result.Games);
                            if (section == VimmScraper.Sections[0]) discsApplied[slug] = !NeedsDiscConfirmation(slug) || result.DiscsAll;
                            // The system counts as "all discs" only if every loaded page confirmed it
                            else if (NeedsDiscConfirmation(slug) && !result.DiscsAll) discsApplied[slug] = false;
                            slowDowns = 0;
                            failedInARow = 0;
                        }
                        catch (Exception ex) when (ex is not VimmBlockedException && ex is not VimmRateLimitedException && !ct.IsCancellationRequested)
                        {
                            failedHere++; // this section could not be read; carry on with the next
                            // Three sections in a row failing means Vimm is down or blocking us: stop (keeps what loaded)
                            if (++failedInARow >= 3) throw new HttpRequestException("Three sections in a row could not be loaded.");
                        }
                        RebuildPool(fresh);
                        FilterGameList();
                    }
                    failedPages += failedHere;
                    if (failedHere == 0 && list.Count > 0)
                    {
                        var saved = new SavedGameList
                        {
                            System = slug,
                            SavedUtc = DateTime.UtcNow,
                            DiscsAll = discsApplied.TryGetValue(slug, out bool applied) && applied,
                            Options = options.Signature,
                            Games = list.GroupBy(g => (g.Id, g.Disc)).Select(g => g.First()).ToList()
                        };
                        if (VimmListStore.Save(saved)) { _savedLists[slug] = saved; savedSystems++; }
                        else _savedLists[slug] = saved; // still used this session
                        fresh.Remove(slug);
                        RebuildPool(fresh);
                    }
                }
                // The filter bar of each first page should say "Discs: All"; if Vimm ignored the setting only first discs are listed
                bool discsMissed = slugs.Any(sl => discsApplied.TryGetValue(sl, out bool ok) && !ok);
                const string DiscsMissedText = "Vimm didn't apply the disc setting, so only first discs are listed.";
                if (failedPages > 0 && _allGames.Count == 0)
                    SetGamesInfo("Couldn't reach Vimm's Lair.", () => btnLoadGameList.PerformClick(), true);
                else if (failedPages > 0)
                    SetGamesInfo($"Couldn't load {failedPages} part{(failedPages == 1 ? "" : "s")} of the list. The rest is shown, but the list was not saved for the systems that missed parts." + (discsMissed ? " " + DiscsMissedText : ""), () => btnLoadGameList.PerformClick(), true);
                else if (discsMissed)
                    SetGamesInfo(DiscsMissedText);
                else
                    SetGamesInfo($"Loaded {_allGames.Count} games and saved the list.");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                SetGamesInfo($"Cancelled. {_allGames.Count} games loaded so far; an unfinished list is not saved.");
            }
            catch (VimmRateLimitedException ex)
            {
                ShowRateLimited(ex.RetryAfter, () => btnLoadGameList.PerformClick());
            }
            catch (VimmBlockedException)
            {
                ShowBlocked();
            }
            catch (Exception)
            {
                SetGamesInfo("Couldn't reach Vimm's Lair.", () => btnLoadGameList.PerformClick(), true);
            }
            finally
            {
                _browseCts = null;
                cts.Dispose();
                if (!IsDisposed)
                {
                    RebuildPool(fresh); // partial games of unfinished systems stay visible
                    // The search that Browse paused (or the older answer on screen) is shown again from what is loaded, locally:
                    // the saved list if it is complete, otherwise the partial games. No request is sent.
                    if (IsCoveredBySavedList() || txtSearchGames.Text.Trim().Length >= MinSearchChars) _searchResults = null;
                    FilterGameList();
                    btnLoadGameList.Enabled = true;
                    UpdateListStatus();
                }
            }
        }

        // Xbox 360 (Digital) has no discs, so its pages may have no "Discs:" filter bar; only the disc systems are checked
        private static bool NeedsDiscConfirmation(string slug) => slug == "Xbox360" || slug == "Xbox";

        // "Continuing in N s..." while Vimm's slow-down time runs out; cancellable
        private async Task WaitOutSlowDownAsync(TimeSpan wait, CancellationToken ct)
        {
            var due = DateTime.UtcNow + wait;
            while (true)
            {
                int left = (int)Math.Ceiling((due - DateTime.UtcNow).TotalSeconds);
                if (left <= 0) return;
                SetGamesInfo($"Vimm's Lair asked us to slow down. Continuing in {left} s...");
                await Task.Delay(1000, ct);
            }
        }

        private static ListViewItem MakeGameItem(VimmGame g)
        {
            var item = new ListViewItem(g.Title);
            item.SubItems.Add(SystemLabel(g.System));
            item.SubItems.Add(g.IsDigital ? "Digital" : "Disc");
            item.SubItems.Add(string.Join(", ", g.Regions));
            item.SubItems.Add(g.Version);
            item.SubItems.Add(g.Disc > 1 ? g.Disc.ToString() : string.Empty);
            item.Tag = g; // Tag keeps the Vimm id
            return item;
        }

        // Shows the search answer if there is one, otherwise the local list filtered by system and text
        private void FilterGameList()
        {
            if (lvGames == null) return;
            string search = txtSearchGames.Text.Trim();
            var slugs = SelectedSlugs;

            IEnumerable<VimmGame> source = _searchResults != null
                ? _searchResults
                : _allGames.Where(g => slugs.Contains(g.System)
                    && (search.Length == 0 || g.Title.Contains(search, StringComparison.OrdinalIgnoreCase)));
            var shown = source.Where(MatchesRegion).OrderBy(g => g.Title, StringComparer.OrdinalIgnoreCase).ThenBy(g => g.Disc).ToList();

            lvGames.BeginUpdate();
            lvGames.Items.Clear();
            foreach (var g in shown) lvGames.Items.Add(MakeGameItem(g));
            lvGames.EndUpdate();
            _gamesSorter.Apply();

            // A search the saved list answers can still be sent to Vimm on request
            bool localSearch = _searchResults == null && search.Length >= MinSearchChars && _browseCts == null && IsCoveredBySavedList();
            if (lnkSearchDirect != null) lnkSearchDirect.Visible = localSearch;
            if (lblDlcNote != null) lblDlcNote.Visible = localSearch && slugs.Contains("X360-D");

            // Say what the list shows (not over an error or the progress of a running fetch)
            if (_gamesProblem || _browseCts != null) return;
            if (_searchResults != null)
                SetGamesInfo(shown.Count > 0 ? $"Found {shown.Count} results for '{search}'. Direct searches list only the first disc of multi-disc games." : $"No games found for '{search}'.");
            else if (shown.Count == 0)
                SetGamesInfo(search.Length < MinSearchChars && _allGames.Count == 0 ? EmptyGamesText
                    : search.Length >= MinSearchChars && !IsCoveredBySavedList() && _allGames.Count == 0 && (_searchDebounceTimer.Enabled || _searchCts is { IsCancellationRequested: false }) ? $"Searching for '{search}'..."
                    : localSearch ? NoSavedMatchText
                    : "No games match.");
            else if (localSearch)
                SetGamesInfo($"{shown.Count} match{(shown.Count == 1 ? "" : "es")} in your game list.");
            else if (lblGamesInfo.Text == NoSavedMatchText || lblGamesInfo.Text == "No games match." || lblGamesInfo.Text == EmptyGamesText || lblGamesInfo.Text.EndsWith(" in your game list."))
                SetGamesInfo(string.Empty); // matches again: drop the stale hint
        }
    }
}
