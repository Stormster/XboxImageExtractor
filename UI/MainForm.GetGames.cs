using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Net.Http;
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
        private List<VimmGame>? _searchResults;                      // answer of the last search sent to Vimm (null: showing the local list)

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
            cbSystemFilter.SelectedIndexChanged += (s, e) => OnSearchInputChanged();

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

            btnOpenOnVimm = new Button { Text = "Open on Vimm's Lair", Width = 150, Height = 28, Enabled = false };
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
            lvGames.Columns.Add("System", 130);
            lvGames.Columns.Add("Type", 60);
            lvGames.Columns.Add("Region", 140);
            lvGames.Columns.Add("Version", 60);
            _gamesSorter = new ListViewSorter(lvGames, (item, col) => item.SubItems[col].Text);
            lvGames.MouseDoubleClick += (s, e) => { if (lvGames.GetItemAt(e.X, e.Y) != null) OpenSelectedOnVimm(); };
            lvGames.SelectedIndexChanged += (s, e) => { btnOpenOnVimm.Enabled = lvGames.SelectedItems.Count > 0; };

            // Controls sit in a top bar; the list fills the rest, so nothing falls off the tab
            var pnlGamesTop = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true };
            pnlGamesTop.Controls.Add(lblFilter);
            pnlGamesTop.Controls.Add(cbSystemFilter);
            pnlGamesTop.Controls.Add(lblSearch);
            pnlGamesTop.Controls.Add(txtSearchGames);
            pnlGamesTop.Controls.Add(btnLoadGameList);
            pnlGamesTop.Controls.Add(btnOpenOnVimm);

            lblGamesInfo = new Label { AutoSize = true, MaximumSize = new Size(640, 0), Margin = new Padding(3, 6, 3, 3), Text = EmptyGamesText };
            btnGamesRetry = new Button { Text = "Retry", AutoSize = true, Visible = false };
            btnGamesRetry.Click += (s, e) => _gamesRetryAction?.Invoke();
            btnGamesOpenBrowser = new Button { Text = "Open in browser", AutoSize = true, Visible = false };
            btnGamesOpenBrowser.Click += (s, e) => OpenInBrowser("https://vimm.net/vault/");
            var pnlGamesInfo = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
            pnlGamesInfo.Controls.Add(lblGamesInfo);
            pnlGamesInfo.Controls.Add(btnGamesRetry);
            pnlGamesInfo.Controls.Add(btnGamesOpenBrowser);

            tab.Padding = new Padding(10);
            tab.Controls.Add(lvGames);
            tab.Controls.Add(pnlGamesInfo);
            tab.Controls.Add(pnlGamesTop);
            return tab;
        }

        // Opens a vimm.net page in the user's default browser
        private void OpenInBrowser(string url)
        {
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
                lblGamesInfo.Text = $"Vimm's Lair asked us to slow down. Try again in about {left} seconds.";
                return;
            }
            _retryTimer.Stop();
            lblGamesInfo.Text = "Vimm's Lair asked us to slow down. You can try again now.";
            btnGamesRetry.Enabled = true;
        }

        private void ShowBlocked()
            => SetGamesInfo("Vimm's Lair is asking for a human check. Open vimm.net in your browser.", null, true, true);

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

        // Is there a saved full list for every system the System box covers? (part 4 fills this in)
        private bool IsCoveredBySavedList() => false;

        private async Task RunSearchAsync()
        {
            string query = txtSearchGames.Text.Trim();
            if (query.Length < MinSearchChars) return;
            if (IsCoveredBySavedList()) { FilterGameList(); return; } // no request: filter the saved list

            _searchCts?.Cancel();
            var cts = _searchCts = new CancellationTokenSource();
            var token = cts.Token;
            int systemIndex = cbSystemFilter.SelectedIndex;
            _gamesProblem = false;
            SetGamesInfo($"Searching for '{query}'...");
            try
            {
                var results = await VimmScraper.SearchGamesAsync(query, SelectedSystemParam, token);
                if (token.IsCancellationRequested) return;
                // The box or the system changed while we waited: these results are stale
                if (txtSearchGames.Text.Trim() != query || cbSystemFilter.SelectedIndex != systemIndex) return;
                _searchResults = results;
                FilterGameList();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // a newer search replaced this one
            }
            catch (VimmRateLimitedException ex)
            {
                if (!token.IsCancellationRequested) ShowRateLimited(ex.RetryAfter, () => _ = RunSearchAsync());
            }
            catch (VimmBlockedException)
            {
                if (!token.IsCancellationRequested) ShowBlocked();
            }
            catch (Exception)
            {
                if (!token.IsCancellationRequested)
                    SetGamesInfo("Couldn't reach Vimm's Lair.", () => _ = RunSearchAsync(), true);
            }
        }

        // Starts the full-list fetch; while it runs the same button cancels it
        private async void BtnLoadGameList_Click(object? sender, EventArgs e)
        {
            if (_browseCts != null)
            {
                _browseCts.Cancel();
                btnLoadGameList.Enabled = false;
                btnLoadGameList.Text = "Cancelling...";
                return;
            }
            var cts = _browseCts = new CancellationTokenSource();
            var ct = cts.Token;
            btnLoadGameList.Text = "Cancel";
            _searchDebounceTimer.Stop();
            _searchCts?.Cancel();
            txtSearchGames.Clear();
            _searchResults = null;
            _allGames.Clear();
            FilterGameList();
            SetGamesInfo("Loading the full list...");

            var progress = new Progress<string>(s => { if (!IsDisposed && _browseCts == cts) SetGamesInfo(s); });
            var gamesFound = new Progress<List<VimmGame>>(batch =>
            {
                _allGames.AddRange(batch);
                _allGames = _allGames.GroupBy(g => g.Id).Select(g => g.First()).OrderBy(g => g.Title).ToList();
                FilterGameList();
            });
            try
            {
                var failed = new List<string>();
                foreach (var slug in SelectedSlugs)
                    failed.AddRange(await VimmScraper.ScrapeGamesAsync(slug, progress, gamesFound, ct));
                if (failed.Count > 0 && _allGames.Count == 0)
                    SetGamesInfo("Couldn't reach Vimm's Lair.", () => btnLoadGameList.PerformClick(), true);
                else if (failed.Count > 0)
                    SetGamesInfo($"Couldn't load some of the list ({failed.Count} pages).", () => btnLoadGameList.PerformClick(), true);
                else
                    SetGamesInfo($"Loaded {_allGames.Count} games.");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                SetGamesInfo($"Cancelled. {_allGames.Count} games loaded so far.");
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
                    FilterGameList();
                    btnLoadGameList.Enabled = true;
                    btnLoadGameList.Text = "Browse full list";
                }
            }
        }

        private static ListViewItem MakeGameItem(VimmGame g)
        {
            var item = new ListViewItem(g.Title);
            item.SubItems.Add(SystemLabel(g.System));
            item.SubItems.Add(g.IsDigital ? "Digital" : "Disc");
            item.SubItems.Add(string.Join(", ", g.Regions));
            item.SubItems.Add(g.Version);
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
            var shown = source.OrderBy(g => g.Title, StringComparer.OrdinalIgnoreCase).ToList();

            lvGames.BeginUpdate();
            lvGames.Items.Clear();
            foreach (var g in shown) lvGames.Items.Add(MakeGameItem(g));
            lvGames.EndUpdate();
            _gamesSorter.Apply();

            // Say what the list shows (not over an error or the progress of a running fetch)
            if (_gamesProblem || _browseCts != null) return;
            if (_searchResults != null)
                SetGamesInfo(shown.Count > 0 ? $"Found {shown.Count} results for '{search}'." : $"No games found for '{search}'.");
            else if (shown.Count == 0)
                SetGamesInfo(search.Length < MinSearchChars && _allGames.Count == 0 ? EmptyGamesText
                    : search.Length >= MinSearchChars && !IsCoveredBySavedList() && _allGames.Count == 0 ? $"Searching for '{search}'..."
                    : "No games match.");
        }
    }
}
