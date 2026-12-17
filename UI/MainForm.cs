using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;
using XboxImageExtractor.Core;
using System.Globalization;
using System.Diagnostics;

namespace XboxImageExtractor.UI
{
    public partial class MainForm : Form
    {
        private MenuStrip menuStrip;
        private ToolStripMenuItem fileMenu;
        private ToolStripMenuItem openIsoMenuItem;
        private ToolStripMenuItem openDvdMenuItem;
        private ToolStripMenuItem closeIsoMenuItem;
        private ToolStripMenuItem exitMenuItem;
        
        private SplitContainer splitContainer;
        private TreeView treeView;
        private ListView listView;
        private TabControl tabControl;
        private TabPage tab360;
        private TabPage tabClassic;
        private readonly Dictionary<ListView, ColumnHeader[]> _techColumns = new(); // Attributes and Absolute Offset, shown on request
        private ToolStripMenuItem techColumnsMenuItem;
        private readonly Dictionary<ListView, ListViewSorter> _sorters = new();
        private ListViewSorter _gamesSorter;
        
        // Classic Xbox Tab Components
        private SplitContainer splitContainerClassic;
        private TreeView treeViewClassic;
        private ListView listViewClassic;
        private GdfxArchive _currentClassicArchive;
        private Button btnLoadClassicIso;
        
        // Softmod Tab Components
        private ComboBox cbUsbDrives;
        private Button btnInstallSoftmod;
        private Button btnRefreshUsb;
        private Label lblNoUsb;
        
        // Game Downloader Tab Components
        private ListView lvGames;
        private TextBox txtSearchGames;
        private ComboBox cbSystemFilter;
        private Button btnLoadGameList;
        private Button btnDownloadGame;
        private Button btnDownloadsMenu;
        private readonly ToolTip _tips = new ToolTip();
        private Button btnPauseDownload;
        private Button btnCancelDownload;
        private Panel pnlDownloadNotification;
        private Label lblDownloadStatus;
        private ProgressBar pbDownload;
        private List<VimmGame> _allGames = new List<VimmGame>();
        private CancellationTokenSource _downloadCts;
        private Task? _downloadTask;              // running game download, awaited before closing
        private CancellationTokenSource? _unpackCts;
        private Task? _unpackTask;                // running Extract & Load, awaited before closing
        private CancellationTokenSource? _extractCts;
        private Task? _extractTask;               // running ISO extract, awaited before closing
        private ToolStripButton btnCancelExtract;
        private bool _closeConfirmed;             // user already said "cancel and close"
        private bool _closeWaiting;               // waiting for jobs to stop before closing
        private bool _isDownloading = false;
        private System.Windows.Forms.Timer _hidePanelTimer; // hides the download panel 15 s after a download ends
        private int _busyCount;     // long jobs in progress (extract, burn, format, softmod)
        private int _criticalCount; // of those, jobs that must never be cut off (burn, format, softmod install)
        private CancellationTokenSource? _browseCts; // running "Browse full list"
        private Label lblGamesInfo;                // empty state, progress and messages on the Get Games tab
        private Button btnGamesRetry;
        private Action? _gamesRetryAction;
        private System.Windows.Forms.Timer _searchDebounceTimer;
        private CancellationTokenSource _searchCts;
        private ListView lvMyDownloads;
        private Button btnRefreshDownloads;
        
        private StatusStrip statusStrip;
        private ToolStripStatusLabel statusIsoLabel; // "7 folders · 167 files · 7.3 GB", only on the ISO tabs
        
        private ToolStripStatusLabel currentFileLabelText;
        private ToolStripProgressBar currentFileProgress;
        
        private ToolStripStatusLabel overallLabelText;
        private ToolStripProgressBar overallProgress;
        
        private ToolStripStatusLabel currentFileNameLabel;

        private ContextMenuStrip itemContextMenu;
        private ToolStripMenuItem extractMenuItem;
        private ToolStripMenuItem burnMenuItem;

        private GdfxArchive _currentArchive;
        private bool _openingImageValue;
        // An ISO is being opened (File > Open, drop, drive, My Downloads). Close Image is off meanwhile.
        private bool _openingImage
        {
            get => _openingImageValue;
            set { _openingImageValue = value; UpdateImageMenus(); }
        }
        private readonly AppSettings _settings = AppSettings.Load();

        public MainForm()
        {
            InitializeComponent();
            SetupEventHandlers();
            ApplyWindowSettings();
        }

        private void InitializeComponent()
        {
            this.Text = "Xbox Image Extractor by Dromex (GDFX/XISO)";
            this.Width = 1000;
            this.Height = 650;
            this.MinimumSize = new Size(800, 500);

            // Menu
            menuStrip = new MenuStrip();
            fileMenu = new ToolStripMenuItem("File");
            openIsoMenuItem = new ToolStripMenuItem("Open ISO Image...");
            openDvdMenuItem = new ToolStripMenuItem("Open from DVD/CD Drive");
            closeIsoMenuItem = new ToolStripMenuItem("Close Image");
            exitMenuItem = new ToolStripMenuItem("Exit");
            
            closeIsoMenuItem.Enabled = false;
            openIsoMenuItem.ShortcutKeys = Keys.Control | Keys.O;
            closeIsoMenuItem.ShortcutKeys = Keys.Control | Keys.W;

            fileMenu.DropDownItems.Add(openIsoMenuItem);
            fileMenu.DropDownItems.Add(openDvdMenuItem);
            fileMenu.DropDownItems.Add(closeIsoMenuItem);
            fileMenu.DropDownItems.Add(new ToolStripSeparator());
            fileMenu.DropDownItems.Add(exitMenuItem);
            menuStrip.Items.Add(fileMenu);

            var helpMenu = new ToolStripMenuItem("Help");
            var aboutMenuItem = new ToolStripMenuItem("About...");
            aboutMenuItem.Click += (s, e) => { using var about = new AboutDialog(); about.ShowDialog(this); };
            helpMenu.DropDownItems.Add(aboutMenuItem);
            menuStrip.Items.Add(helpMenu);

            // Context Menu
            itemContextMenu = new ContextMenuStrip();
            extractMenuItem = new ToolStripMenuItem("Extract...");
            burnMenuItem = new ToolStripMenuItem("Burn Folder to CD/DVD...");
            itemContextMenu.Items.Add(extractMenuItem);
            itemContextMenu.Items.Add(burnMenuItem);
            techColumnsMenuItem = new ToolStripMenuItem("Show technical columns") { CheckOnClick = true };
            techColumnsMenuItem.CheckedChanged += (s, e) => SetTechnicalColumns(techColumnsMenuItem.Checked);
            itemContextMenu.Items.Add(new ToolStripSeparator());
            itemContextMenu.Items.Add(techColumnsMenuItem);

            // Split Container
            splitContainer = new SplitContainer
            {
                Dock = DockStyle.Fill,
                FixedPanel = FixedPanel.Panel1 // the tree keeps its width, the file list takes the rest
            };
            // The control has no real size yet: set the tree width once the window is shown
            this.Shown += (s, e) => SetTreeWidth(splitContainer);

            // Tree View
            treeView = new TreeView
            {
                Dock = DockStyle.Fill,
                HideSelection = false
            };
            
            // List View
            listView = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                ContextMenuStrip = itemContextMenu
            };

            ConfigureIsoList(listView);

            splitContainer.Panel1.Controls.Add(treeView);
            splitContainer.Panel2.Controls.Add(listView);

            // Status Strip
            statusStrip = new StatusStrip();
            statusIsoLabel = new ToolStripStatusLabel() { Visible = false };
            
            currentFileNameLabel = new ToolStripStatusLabel("") { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
            
            currentFileLabelText = new ToolStripStatusLabel("File Progress: 0%") { Visible = false };
            currentFileProgress = new ToolStripProgressBar() { Width = 100, Visible = false };
            
            overallLabelText = new ToolStripStatusLabel("Total Progress: 0%") { Visible = false };
            overallProgress = new ToolStripProgressBar() { Width = 100, Visible = false };

            btnCancelExtract = new ToolStripButton("Cancel") { Visible = false };
            btnCancelExtract.Click += (s, e) =>
            {
                _extractCts?.Cancel();
                btnCancelExtract.Enabled = false;
                currentFileNameLabel.Text = "Cancelling...";
            };

            statusStrip.Items.AddRange(new ToolStripItem[] 
            { 
                statusIsoLabel,
                currentFileNameLabel,
                btnCancelExtract,
                currentFileLabelText,
                currentFileProgress, 
                overallLabelText,
                overallProgress
            });

            // Tabs creation
            tabControl = new TabControl { Dock = DockStyle.Fill };
            tab360 = new TabPage("Xbox 360 ISO");
            tab360.Controls.Add(splitContainer);
            
            tabClassic = new TabPage("Original Xbox ISO");
            
            splitContainerClassic = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, Visible = false };
            treeViewClassic = new TreeView { Dock = DockStyle.Fill, HideSelection = false, ContextMenuStrip = itemContextMenu };
            listViewClassic = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = true, ContextMenuStrip = itemContextMenu };
            
            ConfigureIsoList(listViewClassic);
            
            splitContainerClassic.Panel1.Controls.Add(treeViewClassic);
            splitContainerClassic.Panel2.Controls.Add(listViewClassic);
            
            btnLoadClassicIso = new Button { Text = "Open an Original Xbox ISO...", Width = 250, Height = 50 };
            btnLoadClassicIso.Location = new Point(350, 250);
            btnLoadClassicIso.Click += BtnLoadClassicIso_Click;
            
            tabClassic.Controls.Add(btnLoadClassicIso);
            tabClassic.Controls.Add(splitContainerClassic);

            var tabGod = new TabPage("Title ID");
            var btnGodTest = new Button { Text = "Open an Xbox 360 ISO to read its Title ID...", Width = 300, Height = 50, Location = new Point(20, 20) };
            btnGodTest.Click += BtnGodTest_Click;
            var lblGodStatus = new Label { Name = "lblGodStatus", Text = "Open an Xbox 360 ISO to see its Title ID and Media ID.\nConverting to Games on Demand format isn't supported yet.", AutoSize = true, Location = new Point(20, 80) };
            tabGod.Controls.Add(btnGodTest);
            tabGod.Controls.Add(lblGodStatus);

            var tabSoftmod = new TabPage("Softmod USB");
            var lblDrives = new Label { Text = "USB stick:", AutoSize = true };
            cbUsbDrives = new ComboBox { Width = 310, DropDownStyle = ComboBoxStyle.DropDownList };
            cbUsbDrives.DropDown += (s, e) => RefreshUsbDrives();

            lblNoUsb = new Label { Text = "No USB stick found. Plug one in and press Refresh.", AutoSize = true, MaximumSize = new Size(310, 0), ForeColor = SystemColors.GrayText, Visible = false };
            btnRefreshUsb = new Button { Text = "Refresh", Width = 100, Height = 28 };
            btnRefreshUsb.Click += (s, e) => RefreshUsbDrives((cbUsbDrives.SelectedItem as UsbDriveItem)?.Name);
            
            btnInstallSoftmod = new Button { Text = "Copy softmod files to USB stick", Width = 310, Height = 45, Margin = new Padding(3, 12, 3, 3) };
            btnInstallSoftmod.Click += BtnInstallSoftmod_Click;

            var rtbInstructions = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 10f),
                Margin = new Padding(12, 3, 3, 3)
            };
            AddInstructions(rtbInstructions);

            // Drive picker on the left, the steps fill the rest
            var softmodLeft = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            softmodLeft.Controls.Add(lblDrives);
            softmodLeft.Controls.Add(cbUsbDrives);
            softmodLeft.Controls.Add(lblNoUsb);
            softmodLeft.Controls.Add(btnRefreshUsb);
            softmodLeft.Controls.Add(btnInstallSoftmod);
            var softmodLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(10) };
            softmodLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 340));
            softmodLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            softmodLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            softmodLayout.Controls.Add(softmodLeft, 0, 0);
            softmodLayout.Controls.Add(rtbInstructions, 1, 0);
            tabSoftmod.Controls.Add(softmodLayout);

            RefreshUsbDrives();

            // === TAB 5: GAME DOWNLOADER ===
            var tabDownloader = new TabPage("Get Games");
            
            var lblFilter = new Label { Text = "System:", Margin = new Padding(3, 8, 3, 3), AutoSize = true };
            cbSystemFilter = new ComboBox { Width = 120, DropDownStyle = ComboBoxStyle.DropDownList };
            cbSystemFilter.Items.AddRange(new object[] { "All", "Xbox 360", "Xbox" });
            cbSystemFilter.SelectedIndex = 0;
            cbSystemFilter.SelectedIndexChanged += (s, e) => {
                _searchCts?.Cancel(); // a search for the old system must not fill the list
                FilterGameList();
                if (txtSearchGames.Text.Trim().Length >= 2) { _searchDebounceTimer.Stop(); _searchDebounceTimer.Start(); } // search again for the new system
            };
            
            var lblSearch = new Label { Text = "Search:", Margin = new Padding(15, 8, 3, 3), AutoSize = true };
            txtSearchGames = new TextBox { Width = 250 };
            txtSearchGames.PlaceholderText = "Type a game name...";
            
            // Debounced live search - queries Vimm API after 500ms of no typing
            _searchDebounceTimer = new System.Windows.Forms.Timer { Interval = 500 };
            _searchDebounceTimer.Tick += async (s2, e2) => {
                _searchDebounceTimer.Stop();
                string query = txtSearchGames.Text.Trim();
                if (query.Length < 2) { _searchCts?.Cancel(); FilterGameList(); return; }
                
                // Cancel previous search
                _searchCts?.Cancel();
                _searchCts = new CancellationTokenSource();
                var token = _searchCts.Token;
                
                SetGamesInfo($"Searching for '{query}'...");
                try
                {
                    string systemFilter = cbSystemFilter.SelectedItem?.ToString() ?? "All";
                    string vimmSystem = systemFilter == "Xbox 360" ? "Xbox360" : (systemFilter == "Xbox" ? "Xbox" : "All");
                    var results = await VimmScraper.SearchGamesAsync(query, vimmSystem, token);
                    
                    if (token.IsCancellationRequested) return;
                    // The box or the system changed while we waited: these results are stale
                    if (txtSearchGames.Text.Trim() != query || (cbSystemFilter.SelectedItem?.ToString() ?? "All") != systemFilter) return;
                    
                    // Merge search results into master list
                    foreach (var g in results)
                    {
                        if (!_allGames.Any(x => x.VaultId == g.VaultId))
                            _allGames.Add(g);
                    }
                    
                    // Show ONLY search results in the list (direct display)
                    lvGames.Items.Clear();
                    lvGames.BeginUpdate();
                    foreach (var game in results.OrderBy(g => g.Title))
                    {
                        var item = new ListViewItem(game.Title);
                        item.SubItems.Add(game.System == "Xbox360" ? "Xbox 360" : "Xbox");
                        item.SubItems.Add(game.VaultId);
                        item.Tag = game;
                        lvGames.Items.Add(item);
                    }
                    lvGames.EndUpdate();
                    _gamesSorter.Apply();
                    SetGamesInfo(results.Count > 0 ? $"Found {results.Count} results for '{query}'." : $"No games found for '{query}'.");
                }
                catch (Exception ex)
                {
                    // A newer search replaced this one: say nothing. Otherwise show why it failed.
                    if (!token.IsCancellationRequested) SetGamesInfo($"Search failed: {ex.Message}", () => { _searchDebounceTimer.Stop(); _searchDebounceTimer.Start(); });
                }
            };
            txtSearchGames.TextChanged += (s, e) => {
                _searchDebounceTimer.Stop();
                _searchCts?.Cancel(); // the old search is for text that is gone
                if (txtSearchGames.Text.Trim().Length < 2) { FilterGameList(); return; }
                _searchDebounceTimer.Start();
            };
            
            btnLoadGameList = new Button { Text = "Browse full list", Margin = new Padding(15, 3, 3, 3), Width = 130, Height = 28 };
            btnLoadGameList.Click += BtnLoadGameList_Click;
            
            btnDownloadGame = new Button { Text = "Download Selected", Width = 140, Height = 28, Enabled = false };
            btnDownloadGame.Click += BtnDownloadGame_Click;

            // Shows or hides the download progress panel; the count appears while a download runs
            btnDownloadsMenu = new Button 
            { 
                Text = "Downloads", 
                Margin = new Padding(20, 3, 3, 3),
                Size = new Size(110, 28) // fixed, so "Downloads (1)" fits
            };
            _tips.SetToolTip(btnDownloadsMenu, "Show or hide the download progress");
            btnDownloadsMenu.Click += (s, e) => { pnlDownloadNotification.Visible = !pnlDownloadNotification.Visible; };
            
            lvGames = new ListView 
            { 
                Dock = DockStyle.Fill,
                View = View.Details, 
                FullRowSelect = true, 
                GridLines = true,
                MultiSelect = false
            };
            lvGames.Columns.Add("Title", 500);
            lvGames.Columns.Add("System", 120);
            lvGames.Columns.Add("Vimm ID", 100);
            _gamesSorter = new ListViewSorter(lvGames, (item, col) =>
                col == 2 && long.TryParse(item.SubItems[2].Text, out long id) ? id : item.SubItems[col].Text);
            // Double-click starts the download, with the same checks as the button
            lvGames.MouseDoubleClick += (s, e) => { if (lvGames.GetItemAt(e.X, e.Y) != null) BtnDownloadGame_Click(s, e); };
            lvGames.SelectedIndexChanged += (s, e) => { btnDownloadGame.Enabled = lvGames.SelectedItems.Count > 0 && !_isDownloading; };
            
            // Download notification panel (Chrome-style dropdown menu)
            pnlDownloadNotification = new Panel 
            { 
                Height = 130,
                Dock = DockStyle.Bottom, // sits above the status bar, outside the tab control, so it stays usable while the tabs are locked
                BackColor = Color.FromArgb(240, 240, 240),
                BorderStyle = BorderStyle.FixedSingle,
                Visible = false
            };
            _hidePanelTimer = new System.Windows.Forms.Timer { Interval = 15000 };
            _hidePanelTimer.Tick += (s, e) =>
            {
                _hidePanelTimer.Stop();
                if (IsDisposed || _isDownloading) return;
                pnlDownloadNotification.Visible = false;
                lblDownloadStatus.ForeColor = Color.Black;
            };
            lblDownloadStatus = new Label
            {
                ForeColor = Color.Black,
                Dock = DockStyle.Fill,
                AutoEllipsis = true, // a long title must not push the size line out
                Text = "No active downloads."
            };
            pbDownload = new ProgressBar
            {
                Dock = DockStyle.Fill,
                Style = ProgressBarStyle.Continuous
            };
            btnPauseDownload = new Button { Text = "Pause", Dock = DockStyle.Fill };
            btnCancelDownload = new Button { Text = "Cancel", Dock = DockStyle.Fill };

            btnPauseDownload.Click += (s, e) => {
                GameDownloader.IsPaused = !GameDownloader.IsPaused;
                btnPauseDownload.Text = GameDownloader.IsPaused ? "Resume" : "Pause";
            };
            btnCancelDownload.Click += (s, e) => {
                _downloadCts?.Cancel();
                btnCancelDownload.Enabled = false;
            };

            // Status text on top, progress bar under it, the two buttons in a row at the bottom
            var downloadLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Left,
                Width = 340,
                ColumnCount = 2,
                RowCount = 3,
                Padding = new Padding(6)
            };
            downloadLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            downloadLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            downloadLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            downloadLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            downloadLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            downloadLayout.Controls.Add(lblDownloadStatus, 0, 0);
            downloadLayout.SetColumnSpan(lblDownloadStatus, 2);
            downloadLayout.Controls.Add(pbDownload, 0, 1);
            downloadLayout.SetColumnSpan(pbDownload, 2);
            downloadLayout.Controls.Add(btnPauseDownload, 0, 2);
            downloadLayout.Controls.Add(btnCancelDownload, 1, 2);
            pnlDownloadNotification.Controls.Add(downloadLayout);

            // Controls sit in a top bar; the list fills the rest, so nothing falls off the tab
            var pnlGamesTop = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true };
            pnlGamesTop.Controls.Add(lblFilter);
            pnlGamesTop.Controls.Add(cbSystemFilter);
            pnlGamesTop.Controls.Add(lblSearch);
            pnlGamesTop.Controls.Add(txtSearchGames);
            pnlGamesTop.Controls.Add(btnLoadGameList);
            pnlGamesTop.Controls.Add(btnDownloadGame);
            pnlGamesTop.Controls.Add(btnDownloadsMenu);
            lblGamesInfo = new Label { AutoSize = true, MaximumSize = new Size(640, 0), Margin = new Padding(3, 6, 3, 3), Text = EmptyGamesText };
            btnGamesRetry = new Button { Text = "Retry", AutoSize = true, Visible = false };
            btnGamesRetry.Click += (s, e) => _gamesRetryAction?.Invoke();
            var pnlGamesInfo = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
            pnlGamesInfo.Controls.Add(lblGamesInfo);
            pnlGamesInfo.Controls.Add(btnGamesRetry);
            tabDownloader.Padding = new Padding(10);
            tabDownloader.Controls.Add(lvGames);
            tabDownloader.Controls.Add(pnlGamesInfo);
            tabDownloader.Controls.Add(pnlGamesTop);
            
            // === TAB 7: MY DOWNLOADS ===
            var tabMyDownloads = new TabPage("My Downloads");

            var dgvDownloads = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                RowHeadersVisible = false,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                ReadOnly = true,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                BackgroundColor = SystemColors.Window,
                BorderStyle = BorderStyle.FixedSingle
            };

            dgvDownloads.Columns.Add(new DataGridViewTextBoxColumn { Name = "colName", HeaderText = "Game File", FillWeight = 50, ReadOnly = true });
            dgvDownloads.Columns.Add(new DataGridViewTextBoxColumn { Name = "colSize", HeaderText = "Size", FillWeight = 15, MinimumWidth = 70, ReadOnly = true });
            dgvDownloads.Columns.Add(new DataGridViewTextBoxColumn { Name = "colDate", HeaderText = "Date Downloaded", FillWeight = 20, MinimumWidth = 110, ReadOnly = true });

            var btnCol = new DataGridViewButtonColumn
            {
                Name = "colExtract",
                HeaderText = "Action",
                Text = "Extract & Load ISO",
                UseColumnTextForButtonValue = true,
                FillWeight = 15,
                MinimumWidth = 130,
                SortMode = DataGridViewColumnSortMode.NotSortable
            };
            dgvDownloads.Columns.Add(btnCol);

            // Header click sorts; size and date compare as numbers, not as text
            dgvDownloads.SortCompare += (s, e) =>
            {
                if (e.Column.Name == "colDate")
                {
                    var a = dgvDownloads.Rows[e.RowIndex1].Tag as XboxImageExtractor.Core.DownloadedGameInfo;
                    var b = dgvDownloads.Rows[e.RowIndex2].Tag as XboxImageExtractor.Core.DownloadedGameInfo;
                    if (a == null || b == null) return;
                    e.SortResult = DateTime.Compare(a.DateModified, b.DateModified);
                    e.Handled = true;
                }
                else if (e.Column.Name == "colSize")
                {
                    long a = dgvDownloads.Rows[e.RowIndex1].Cells["colSize"].Tag as long? ?? 0;
                    long b = dgvDownloads.Rows[e.RowIndex2].Cells["colSize"].Tag as long? ?? 0;
                    e.SortResult = a.CompareTo(b);
                    e.Handled = true;
                }
            };

            var pbExtract = new ProgressBar { Dock = DockStyle.Fill, Height = 18, Visible = false };
            var lblExtractStatus = new Label { Dock = DockStyle.Fill, AutoSize = true, ForeColor = SystemColors.GrayText, Text = "" };
            var lblNoDownloads = new Label
            {
                Dock = DockStyle.Fill,
                Text = "No downloads yet. Games you download in Get Games appear here.",
                ForeColor = SystemColors.GrayText,
                Visible = false
            };

            btnRefreshDownloads = new Button { Text = "Refresh", AutoSize = true, MinimumSize = new Size(90, 28) };
            _tips.SetToolTip(btnRefreshDownloads, "Reload the list of downloaded games (F5)");
            btnRefreshDownloads.Click += (s, e) =>
            {
                dgvDownloads.Rows.Clear();
                var games = XboxImageExtractor.Core.MyDownloadsManager.GetDownloadedGames();
                dgvDownloads.Visible = games.Count > 0;
                lblNoDownloads.Visible = games.Count == 0;
                if (games.Count == 0)
                {
                    lblExtractStatus.Text = "";
                    return;
                }
                lblExtractStatus.Text = $"{games.Count} downloaded game(s) found.";
                foreach (var g in games)
                {
                    int idx = dgvDownloads.Rows.Add(g.FileName, g.FileSize, g.DateModified.ToString("g"));
                    dgvDownloads.Rows[idx].Tag = g;
                    long length = 0;
                    try { length = new FileInfo(g.FullPath).Length; } catch (IOException) { }
                    dgvDownloads.Rows[idx].Cells["colSize"].Tag = length; // for sorting by size
                }
                // Keep the sort the user picked
                if (dgvDownloads.SortedColumn != null)
                    dgvDownloads.Sort(dgvDownloads.SortedColumn, dgvDownloads.SortOrder == SortOrder.Descending ? System.ComponentModel.ListSortDirection.Descending : System.ComponentModel.ListSortDirection.Ascending);
            };

            dgvDownloads.CellContentClick += async (s, e) =>
            {
                if (e.ColumnIndex < 0 || e.RowIndex < 0) return;
                if (dgvDownloads.Columns[e.ColumnIndex].Name != "colExtract") return;

                var g = dgvDownloads.Rows[e.RowIndex].Tag as XboxImageExtractor.Core.DownloadedGameInfo;
                if (g == null) return;
                if (_openingImage) return; // an ISO is already being opened

                lblExtractStatus.Text = $"Unpacking {g.FileName}...";
                pbExtract.Value = 0;
                pbExtract.Visible = true;
                btnRefreshDownloads.Enabled = false;

                var progress = new Progress<int>(p =>
                {
                    if (IsDisposed) return;
                    pbExtract.Value = Math.Min(p, 100);
                    lblExtractStatus.Text = $"Extracting ISO... {p}%";
                });

                BeginBusy(false);
                try
                {
                    // The callback runs on a worker thread; only remember the result here
                    string readyIso = null;
                    bool readyClassic = false;
                    _unpackCts = new CancellationTokenSource();
                    var unpackToken = _unpackCts.Token;
                    _unpackTask = XboxImageExtractor.Core.MyDownloadsManager.ExtractAndLoadArchiveAsync(g.FullPath, progress, (isoPath, isClassic) =>
                    {
                        readyIso = isoPath;
                        readyClassic = isClassic;
                    }, unpackToken);
                    await _unpackTask;

                    // Back on the UI thread: load the ISO and wait for it to finish (not if the window is closing)
                    if (readyIso != null && !unpackToken.IsCancellationRequested)
                    {
                        bool loaded;
                        _openingImage = true; // same one-ISO-at-a-time guard as File > Open
                        try
                        {
                            if (readyClassic)
                            {
                                tabControl.SelectedTab = tabClassic;
                                loaded = await LoadClassicIsoAsync(readyIso);
                            }
                            else
                            {
                                tabControl.SelectedTab = tab360;
                                loaded = await LoadIsoAsync(readyIso);
                            }
                        }
                        finally { _openingImage = false; }
                        // Success only if the ISO really loaded (a failed load already showed its error)
                        if (loaded)
                            MessageBox.Show(
                                "The game is ready.\n\nSelect the top folder in the list, then right-click it and choose Extract to copy the files to your USB stick.",
                                "Ready to Extract", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                }
                catch (OperationCanceledException)
                {
                    // Cancelled because the window is closing: no dialog
                }
                catch (Exception ex)
                {
                    // While the window waits to close, nobody wants an error box
                    if (!_closeWaiting && !_closeConfirmed && !IsDisposed)
                        ShowError("Couldn't unpack the download.", ex, "Unpack Error");
                }
                finally
                {
                    EndBusy(false);
                    if (!IsDisposed) // the window may already be gone
                    {
                        pbExtract.Visible = false;
                        lblExtractStatus.Text = "Done!";
                        btnRefreshDownloads.Enabled = true;
                    }
                }
            };

            tabControl.SelectedIndexChanged += (s, e) =>
            {
                if (tabControl.SelectedTab == tabMyDownloads && dgvDownloads.Rows.Count == 0)
                    btnRefreshDownloads.PerformClick();
            };

            // Everything sits in one table, so it fits at any window size
            var downloadsLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(10)
            };
            downloadsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            downloadsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            downloadsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            downloadsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            downloadsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            downloadsLayout.Controls.Add(btnRefreshDownloads, 0, 0);
            downloadsLayout.Controls.Add(dgvDownloads, 0, 1);
            downloadsLayout.Controls.Add(lblNoDownloads, 0, 1);
            downloadsLayout.Controls.Add(pbExtract, 0, 2);
            downloadsLayout.Controls.Add(lblExtractStatus, 0, 3);
            tabMyDownloads.Controls.Add(downloadsLayout);

            tabControl.TabPages.Add(tab360);
            tabControl.TabPages.Add(tabClassic);
            tabControl.TabPages.Add(tabGod);
            tabControl.TabPages.Add(tabSoftmod);
            tabControl.TabPages.Add(tabDownloader);
            tabControl.TabPages.Add(tabMyDownloads);

            // Layout
            this.Controls.Add(tabControl);
            this.Controls.Add(pnlDownloadNotification);
            this.Controls.Add(statusStrip);
            this.Controls.Add(menuStrip);
            this.MainMenuStrip = menuStrip;

            EnableFileDrop(this);
        }

        private void SetupEventHandlers()
        {
            openIsoMenuItem.Click += OpenIsoMenuItem_Click;
            closeIsoMenuItem.Click += CloseIsoMenuItem_Click;
            tabControl.SelectedIndexChanged += (s, e) => UpdateImageMenus();
            exitMenuItem.Click += (s, e) => this.Close();
            
            openDvdMenuItem.DropDownOpening += OpenDvdMenuItem_DropDownOpening;

            treeView.AfterSelect += TreeView_AfterSelect;
            treeView.NodeMouseClick += (s, e) => { if (e.Button == MouseButtons.Right) treeView.SelectedNode = e.Node; };
            treeView.ContextMenuStrip = itemContextMenu;
            
            treeViewClassic.AfterSelect += TreeViewClassic_AfterSelect;
            treeViewClassic.NodeMouseClick += (s, e) => { if (e.Button == MouseButtons.Right) treeViewClassic.SelectedNode = e.Node; };

            extractMenuItem.Click += ExtractMenuItem_Click;
            burnMenuItem.Click += BurnMenuItem_Click;
        }

        private void OpenDvdMenuItem_DropDownOpening(object sender, EventArgs e)
        {
            openDvdMenuItem.DropDownItems.Clear();
            var drives = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.CDRom).ToList();
            
            foreach (var drive in drives)
            {
                var item = new ToolStripMenuItem($"Read from drive {drive.Name}");
                item.Click += async (ss, ee) => await LoadRawDriveAsync(@"\\.\" + drive.Name.TrimEnd('\\'));
                openDvdMenuItem.DropDownItems.Add(item);
            }
            if (openDvdMenuItem.DropDownItems.Count == 0)
            {
                var empty = new ToolStripMenuItem("No CD/DVD drives found");
                empty.Enabled = false;
                openDvdMenuItem.DropDownItems.Add(empty);
            }
        }

        private async void OpenIsoMenuItem_Click(object sender, EventArgs e)
        {
            using (var ofd = new OpenFileDialog())
            {
                ofd.Filter = "Xbox ISO Images (*.iso)|*.iso|All Files (*.*)|*.*";
                ofd.InitialDirectory = ExistingDir(_settings.LastOpenFolder);
                if (ofd.ShowDialog() == DialogResult.OK)
                {
                    RememberOpenFolder(ofd.FileName);
                    await OpenIsoFileAsync(ofd.FileName);
                }
            }
        }

        // Opens an ISO in the right tab: Classic Xbox if it has the XISO marker, Xbox 360 otherwise
        // (the same test My Downloads uses). Used by File > Open and by drag and drop.
        private async Task OpenIsoFileAsync(string path)
        {
            if (_openingImage || _busyCount > 0 || _closeWaiting || _closeConfirmed) return;
            _openingImage = true;
            try
            {
                bool classic = await Task.Run(() => IsClassicIso(path));
                if (classic)
                {
                    tabControl.SelectedTab = tabClassic;
                    await LoadClassicIsoAsync(path);
                }
                else
                {
                    tabControl.SelectedTab = tab360;
                    await LoadIsoAsync(path);
                }
            }
            finally { _openingImage = false; }
        }

        private static bool IsClassicIso(string path)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                var buf = new byte[20];
                fs.Seek(0x10000, SeekOrigin.Begin);
                int read = fs.Read(buf, 0, buf.Length);
                return read == buf.Length && System.Text.Encoding.ASCII.GetString(buf) == "MICROSOFT*XBOX*MEDIA";
            }
            catch (Exception) { return false; }
        }

        // ---- Drag and drop: drop an .iso anywhere on the window ----
        private void EnableFileDrop(Control c)
        {
            if (c is TextBoxBase || c is ComboBox) return; // they keep their own text drops
            c.AllowDrop = true;
            c.DragEnter += OnFileDragEnter;
            c.DragDrop += OnFileDrop;
            foreach (Control child in c.Controls) EnableFileDrop(child);
        }

        private string? DroppedIso(DragEventArgs e)
        {
            if (_openingImage || _busyCount > 0 || _closeWaiting || _closeConfirmed) return null; // window is locked or busy opening
            if (e.Data?.GetData(DataFormats.FileDrop) is not string[] files) return null;
            return files.FirstOrDefault(f => f.EndsWith(".iso", StringComparison.OrdinalIgnoreCase));
        }

        private void OnFileDragEnter(object? sender, DragEventArgs e)
        {
            e.Effect = DroppedIso(e) != null ? DragDropEffects.Copy : DragDropEffects.None;
        }

        private void OnFileDrop(object? sender, DragEventArgs e)
        {
            string? path = DroppedIso(e);
            if (path == null) return;
            RememberOpenFolder(path);
            // Load after the drop has returned, so the file manager isn't kept waiting
            BeginInvoke(new Action(async () => await OpenIsoFileAsync(path)));
        }

        // ---- Settings: last folders and window placement ----
        private static string? ExistingDir(string? path)
            => !string.IsNullOrEmpty(path) && Directory.Exists(path) ? path : null;

        private void RememberOpenFolder(string filePath)
        {
            string? dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir)) _settings.LastOpenFolder = dir;
        }

        private void ApplyWindowSettings()
        {
            if (_settings.Width >= MinimumSize.Width && _settings.Height >= MinimumSize.Height)
            {
                var saved = new Rectangle(_settings.Left, _settings.Top, _settings.Width, _settings.Height);
                // Only use the saved spot if the title bar (top 30 px) would be reachable on a connected screen
                var titleBar = new Rectangle(saved.Left, saved.Top, saved.Width, 30);
                bool visible = Screen.AllScreens.Any(sc =>
                {
                    var inter = Rectangle.Intersect(sc.WorkingArea, titleBar);
                    return inter.Width >= 100 && inter.Height >= 30;
                });
                if (visible)
                {
                    StartPosition = FormStartPosition.Manual;
                    Bounds = saved;
                }
            }
            if (_settings.Maximized) WindowState = FormWindowState.Maximized;
        }

        // F5 refreshes the list on the current tab, where there is one
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.F5)
            {
                RefreshCurrentList();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void RefreshCurrentList()
        {
            if (!menuStrip.Enabled || _busyCount > 0 || _closeWaiting || _closeConfirmed) return;
            var tab = tabControl.SelectedTab;
            if (tab == null) return;
            if (tab.Contains(btnRefreshDownloads))
                btnRefreshDownloads.PerformClick();
            else if (tab.Contains(btnLoadGameList))
            {
                if (_browseCts == null) btnLoadGameList.PerformClick(); // not while a fetch is already running (it would cancel it)
            }
            else if (tab.Contains(cbUsbDrives))
                RefreshUsbDrives((cbUsbDrives.SelectedItem as UsbDriveItem)?.Name);
        }

        private async Task LoadRawDriveAsync(string drivePath)
        {
            // One image at a time, same as File > Open and drops
            if (_openingImage || _busyCount > 0 || _closeWaiting || _closeConfirmed) return;
            _openingImage = true;
            try
            {
                if (!IsAdministrator())
                {
                    MessageBox.Show("Reading a disc drive directly needs Administrator rights. If this fails, restart the app as Administrator and try again.", "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }

                await LoadIsoAsync(drivePath); // shows its own error
            }
            finally { _openingImage = false; }
        }

        private bool IsAdministrator()
        {
            using (System.Security.Principal.WindowsIdentity identity = System.Security.Principal.WindowsIdentity.GetCurrent())
            {
                System.Security.Principal.WindowsPrincipal principal = new System.Security.Principal.WindowsPrincipal(identity);
                return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
        }

        // Returns true only if the ISO was parsed and shown; on failure the error is already on screen
        private async Task<bool> LoadIsoAsync(string filePath)
        {
            try
            {
                CloseCurrentIso();
                
                this.UseWaitCursor = true;
                currentFileNameLabel.Text = "Reading the ISO...";
                
                _currentArchive = new GdfxArchive(filePath);
                await _currentArchive.LoadAsync();
                
                PopulateTree(_currentArchive.RootDirectory);
                
                UpdateImageMenus();
                
                string displayName = filePath.StartsWith(@"\\.\") ? filePath.Substring(4) + " (Optical Drive)" : Path.GetFileName(filePath);
                this.Text = $"Xbox Image Extractor by Dromex - {displayName}";
                currentFileNameLabel.Text = "";
                return true;
            }
            catch (Exception ex)
            {
                bool isDrive = filePath.StartsWith(@"\\.\");
                ShowError(isDrive ? "Couldn't read the disc." : "Couldn't open the ISO.", ex, "Open ISO");
                CloseCurrentIso();
                return false;
            }
            finally
            {
                this.UseWaitCursor = _busyCount > 0;
            }
        }

        public async Task<bool> LoadClassicIsoAsync(string filePath)
        {
            try
            {
                if (_currentClassicArchive != null) _currentClassicArchive.Dispose();
                
                this.UseWaitCursor = true;
                currentFileNameLabel.Text = "Reading the ISO...";
                
                _currentClassicArchive = new GdfxArchive(filePath);
                await _currentClassicArchive.LoadAsync();
                
                treeViewClassic.Nodes.Clear();
                var rootNode = new TreeNode(Path.GetFileName(filePath)) { Tag = _currentClassicArchive.RootDirectory };
                AddChildrenToNode(rootNode, _currentClassicArchive.RootDirectory);
                treeViewClassic.Nodes.Add(rootNode);
                rootNode.Expand();
                
                btnLoadClassicIso.Visible = false;
                splitContainerClassic.Visible = true;
                SetTreeWidth(splitContainerClassic); // now it has its real size
                treeViewClassic.SelectedNode = rootNode; // show the top folder's files right away
                currentFileNameLabel.Text = "";
                UpdateImageMenus();
                return true;
            }
            catch (Exception ex)
            {
                _currentClassicArchive?.Dispose();
                _currentClassicArchive = null;
                currentFileNameLabel.Text = "";
                ShowError("Couldn't open the Classic Xbox ISO.", ex, "Open ISO");
                return false;
            }
            finally
            {
                this.UseWaitCursor = _busyCount > 0;
            }
        }

        private async void BtnLoadClassicIso_Click(object sender, EventArgs e)
        {
            using (var ofd = new OpenFileDialog())
            {
                ofd.Filter = "Original Xbox ISO Images (*.iso)|*.iso|All Files (*.*)|*.*";
                ofd.InitialDirectory = ExistingDir(_settings.LastOpenFolder);
                if (ofd.ShowDialog() == DialogResult.OK)
                {
                    RememberOpenFolder(ofd.FileName);
                    if (_openingImage || _busyCount > 0 || _closeWaiting || _closeConfirmed) return; // one image at a time
                    _openingImage = true;
                    try { await LoadClassicIsoAsync(ofd.FileName); } // shows its own error
                    finally { _openingImage = false; }
                }
            }
        }

        private async void BtnGodTest_Click(object sender, EventArgs e)
        {
            using (var ofd = new OpenFileDialog { Filter = "Xbox 360 ISO (*.iso)|*.iso|All Files (*.*)|*.*", InitialDirectory = ExistingDir(_settings.LastOpenFolder) })
            {
                if (ofd.ShowDialog() == DialogResult.OK)
                {
                    RememberOpenFolder(ofd.FileName);
                    try
                    {
                        var lbl = (Label)tabControl.TabPages[2].Controls["lblGodStatus"];
                        lbl.Text = "Reading the game's files...";
                        this.UseWaitCursor = true;

                        using (var tempArchive = new GdfxArchive(ofd.FileName))
                        {
                            await tempArchive.LoadAsync();
                            var defaultXexNode = tempArchive.RootDirectory.Children.FirstOrDefault(c => c.Name.Equals("default.xex", StringComparison.OrdinalIgnoreCase));
                            
                            if (defaultXexNode == null) 
                            {
                                lbl.Text = "This ISO has no default.xex in its top folder, so there is no Title ID to read.";
                                return;
                            }

                            lbl.Text = "Reading the game's header...";

                            // Only the header is read, not the whole file
                            XexInfo xexInfo;
                            using (var fs = new FileStream(ofd.FileName, FileMode.Open, FileAccess.Read, FileShare.Read))
                                xexInfo = XexParser.ParseFromStream(fs, defaultXexNode.AbsoluteOffset, defaultXexNode.Size);
                            lbl.Text = $"Title ID: {xexInfo.TitleId}\nMedia ID: {xexInfo.MediaId}\n\nConverting to Games on Demand format isn't supported yet.";
                        }
                    }
                    catch (Exception ex)
                    {
                        ShowError("Couldn't read the XEX file from this ISO.", ex, "XEX Error");
                    }
                    finally
                    {
                        if (!IsDisposed) this.UseWaitCursor = _busyCount > 0;
                    }
                }
            }
        }

        // Snapshot of a removable drive taken when the list was built.
        // Serial is the volume serial number (new after every format); null if it couldn't be read.
        private sealed record UsbDriveItem(string Name, string Label, long TotalSize, string Format, string SizeText, bool Ready, uint? Serial = null)
        {
            public string Describe() => (string.IsNullOrEmpty(Label) ? Name : $"{Name} \"{Label}\"") + $" ({SizeText}, {Format})";
            public override string ToString() => Ready ? Describe() : $"{Name} (Not Ready)";
        }

        // selectName: drive to select afterwards (e.g. "E:\"), if it is still listed
        private void RefreshUsbDrives(string? selectName = null)
        {
            cbUsbDrives.Items.Clear();
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Removable))
            {
                try
                {
                    if (drive.IsReady)
                        cbUsbDrives.Items.Add(new UsbDriveItem(drive.Name, drive.VolumeLabel, drive.TotalSize, drive.DriveFormat, FormatBytes(drive.TotalSize), true, DriveId.TryGetVolumeSerial(drive.Name)));
                    else
                        cbUsbDrives.Items.Add(new UsbDriveItem(drive.Name, "", 0, "", "", false));
                }
                catch (IOException)
                {
                    cbUsbDrives.Items.Add(new UsbDriveItem(drive.Name, "", 0, "", "", false));
                }
            }
            lblNoUsb.Visible = cbUsbDrives.Items.Count == 0;
            btnInstallSoftmod.Enabled = cbUsbDrives.Items.Count > 0;
            if (cbUsbDrives.Items.Count == 0) return;

            int index = 0;
            if (selectName != null)
            {
                for (int i = 0; i < cbUsbDrives.Items.Count; i++)
                {
                    if (cbUsbDrives.Items[i] is UsbDriveItem u && string.Equals(u.Name, selectName, StringComparison.OrdinalIgnoreCase))
                    {
                        index = i;
                        break;
                    }
                }
            }
            cbUsbDrives.SelectedIndex = index;
        }

        // Fills the Softmod USB tab's instructions: bold headings, plain numbered steps
        private static void AddInstructions(RichTextBox rtb)
        {
            var normal = rtb.Font;
            var heading = new Font(rtb.Font.FontFamily, 12f, FontStyle.Bold);
            void Add(string text, Font font)
            {
                int start = rtb.TextLength;
                rtb.AppendText(text + "\n");
                rtb.Select(start, text.Length);
                rtb.SelectionFont = font;
            }
            void Heading(string text) => Add(text, heading);
            void Text(string text) => Add(text, normal);

            Heading("What this does");
            Text("Downloads the softmod package (about 300 MB) from the original app author's GitHub release and copies it to a USB stick. It uses BadUpdate, an exploit for unmodded consoles. The stick must be FAT32; if it isn't, the app offers to format it first and asks before it erases anything.\n");
            Heading("On the console");
            Text("1. Plug the USB stick into the Xbox 360.");
            Text("2. Start Rock Band Blitz. The trial version works.");
            Text("3. Wait for the exploit message, then follow the prompts on the screen.");
            Text("4. The console then loads the homebrew dashboard.\n");
            Text("BadUpdate doesn't stay installed: repeat these steps after each restart. It may take a few tries.\n");
            Heading("Adding games later");
            Text("1. Extract a game to the USB stick with this app: open the ISO on the Xbox 360 ISO tab, right-click the top folder and choose Extract.");
            Text("2. Plug the stick into the console and, in the dashboard's file manager, copy the game folder to the console's hard drive.");
            Text("3. Rescan the games in the dashboard so the new game shows up.");
            rtb.Select(0, 0);
        }

        // True only if the drive is still the same removable stick that was listed.
        // Compares the volume serial and size; the label is not used (format changes it, and blank labels match).
        private static bool IsSameUsbDrive(UsbDriveItem item, out DriveInfo drive)
        {
            drive = null;
            try
            {
                if (item.Serial == null) return false;
                var d = new DriveInfo(item.Name);
                if (d.IsReady && d.DriveType == DriveType.Removable && d.TotalSize == item.TotalSize
                    && DriveId.TryGetVolumeSerial(item.Name) == item.Serial)
                {
                    drive = d;
                    return true;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            return false;
        }

        private void ShowUsbDriveChanged()
        {
            RefreshUsbDrives();
            MessageBox.Show("The USB drive has changed since the list was loaded. The list was refreshed; please select the drive again.", "Drive Changed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private async void BtnInstallSoftmod_Click(object sender, EventArgs e)
        {
            var item = cbUsbDrives.SelectedItem as UsbDriveItem;
            if (item == null) return;
            string driveLetter = item.Name;

            if (!item.Ready)
            {
                MessageBox.Show("The selected drive is not ready. Please verify connection and try again.", "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (!IsSameUsbDrive(item, out var current))
            {
                ShowUsbDriveChanged();
                return;
            }

            BeginBusy(true); // the whole install (format, download, copy) must not be cut off
            try
            {
                // Decide from the drive itself: exFAT or FAT16 must be reformatted too
                // Never format or unpack onto the drive this app is running from
                if (SoftmodInstaller.IsAppDrive(driveLetter))
                {
                    MessageBox.Show("The app is running from this drive. Copy it to your PC first, then try again.", "Can't Use This Drive", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                bool isFat32 = string.Equals(current.DriveFormat, "FAT32", StringComparison.OrdinalIgnoreCase);
                if (!isFat32)
                {
                    var askFormat = MessageBox.Show($"The USB drive {item.Describe()} is not formatted as FAT32 (required by Xbox 360).\n\nFormat it now? EVERYTHING on this drive will be PERMANENTLY ERASED!", "Format Required", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                    if (askFormat == DialogResult.Yes)
                    {
                        if (!IsAdministrator())
                        {
                            MessageBox.Show("Formatting needs Administrator rights. Close the app and start it again as Administrator.", "Access Denied", MessageBoxButtons.OK, MessageBoxIcon.Error);
                            return;
                        }

                        // The dialog may have been open for a while: check the stick again
                        if (!IsSameUsbDrive(item, out _))
                        {
                            ShowUsbDriveChanged();
                            return;
                        }

                        var formatProgress = new Progress<ExtractionProgress>(p => { if (!IsDisposed) currentFileNameLabel.Text = p.CurrentFileName; });
                        btnInstallSoftmod.Enabled = false;
                        bool result;
                        result = await SoftmodInstaller.FormatDriveToFat32Async(driveLetter, formatProgress);
                        if (!result)
                        {
                            MessageBox.Show("Formatting failed or was interrupted by the system.", "FAT32 Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                            btnInstallSoftmod.Enabled = true;
                            currentFileNameLabel.Text = "";
                            return;
                        }

                        // Formatting gave the stick a new serial and label: list it again so a retry matches
                        RefreshUsbDrives(driveLetter);
                    }
                    else return;
                }

                btnInstallSoftmod.Enabled = false;
                ShowProgressBars(false, true);
                var installProgress = new Progress<ExtractionProgress>(p => 
                {
                    if (IsDisposed) return;
                    currentFileNameLabel.Text = p.CurrentFileName;
                    if (p.OverallTotalBytes > 0)
                    {
                        overallProgress.Value = Math.Clamp((int)((double)p.OverallExtractedBytes / p.OverallTotalBytes * 100), 0, 100);
                        overallLabelText.Text = $"Total Progress: {overallProgress.Value}%";
                    }
                });
                try
                {
                    await SoftmodInstaller.DownloadAndInstallAsync(driveLetter, installProgress);
                    MessageBox.Show($"Softmod files copied.\nThe files are on drive {driveLetter}. You can safely remove the USB stick.", "Softmod Ready", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    ShowError("Couldn't download or copy the softmod files.", ex); // title follows the error type: only a real network failure says Network Error
                }
                finally
                {
                    if (!IsDisposed)
                    {
                        ResetProgressBars();
                        btnInstallSoftmod.Enabled = true;
                        currentFileNameLabel.Text = "";
                    }
                }
            }
            finally
            {
                if (!IsDisposed) btnInstallSoftmod.Enabled = cbUsbDrives.Items.Count > 0;
                EndBusy(true);
            }
        }

        private const string EmptyGamesText = "Type a game name to search Vimm's Lair.";

        // Message line above the games list; retry (if given) shows a Retry button that runs it
        private void SetGamesInfo(string text, Action? retry = null)
        {
            if (IsDisposed) return;
            lblGamesInfo.Text = text;
            _gamesRetryAction = retry;
            btnGamesRetry.Visible = retry != null;
        }

        // Starts the full-list fetch; while it runs the same button cancels it
        private async void BtnLoadGameList_Click(object sender, EventArgs e)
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
            txtSearchGames.Clear(); // the full list is shown, not a search (an empty box starts no search)
            lvGames.Items.Clear();
            _allGames.Clear();
            SetGamesInfo("Loading the full list...");

            var progress = new Progress<string>(s => { if (!IsDisposed && _browseCts == cts) SetGamesInfo(s); });
            var gamesFound = new Progress<List<VimmGame>>(batch => 
            {
                // We add the newly discovered batch, deduplicate
                _allGames.AddRange(batch);
                var dedup = _allGames.GroupBy(g => g.VaultId).Select(g => g.First()).OrderBy(g => g.Title).ToList();
                _allGames.Clear();
                _allGames.AddRange(dedup);
                // Only refresh the list if user is NOT actively searching via the search box
                if (string.IsNullOrWhiteSpace(txtSearchGames.Text))
                    FilterGameList();
            });
            
            try
            {
                // Scrape Xbox 360 first
                var failed = await VimmScraper.ScrapeGamesAsync("Xbox360", progress, gamesFound, ct);
                // Scrape Original Xbox second
                failed = failed.Concat(await VimmScraper.ScrapeGamesAsync("Xbox", progress, gamesFound, ct)).Distinct().ToList();
                
                if (failed.Count > 0 && _allGames.Count == 0)
                    SetGamesInfo("Couldn't reach Vimm's Lair. Check your connection.", () => btnLoadGameList.PerformClick());
                else if (failed.Count > 0)
                {
                    string letters = failed.Count > 6 ? $"{string.Join(", ", failed.Take(6))} and {failed.Count - 6} more" : string.Join(", ", failed);
                    SetGamesInfo($"Couldn't load some of the list (letters: {letters}).", () => btnLoadGameList.PerformClick());
                }
                else
                    SetGamesInfo($"Loaded {_allGames.Count} games.");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                SetGamesInfo($"Cancelled. {_allGames.Count} games loaded so far.");
            }
            catch (Exception ex)
            {
                SetGamesInfo($"Couldn't load the game list: {ex.Message}", () => btnLoadGameList.PerformClick());
            }
            finally
            {
                if (!IsDisposed) FilterGameList(); // show what was loaded (batches only redraw while the box is empty); _browseCts is still set, so the message above stays
                _browseCts = null;
                cts.Dispose();
                if (!IsDisposed)
                {
                    btnLoadGameList.Enabled = true;
                    btnLoadGameList.Text = "Browse full list";
                }
            }
        }

        private void FilterGameList()
        {
            string search = txtSearchGames.Text.Trim().ToLowerInvariant();
            string system = cbSystemFilter.SelectedItem?.ToString() ?? "All";

            lvGames.Items.Clear();
            lvGames.BeginUpdate();

            foreach (var game in _allGames)
            {
                bool matchSystem = system == "All" 
                    || (system == "Xbox 360" && game.System == "Xbox360")
                    || (system == "Xbox" && game.System == "Xbox");
                    
                bool matchSearch = string.IsNullOrEmpty(search) || game.Title.ToLowerInvariant().Contains(search);

                if (matchSystem && matchSearch)
                {
                    var item = new ListViewItem(game.Title);
                    item.SubItems.Add(game.System == "Xbox360" ? "Xbox 360" : "Xbox");
                    item.SubItems.Add(game.VaultId);
                    item.Tag = game;
                    lvGames.Items.Add(item);
                }
            }
            lvGames.EndUpdate();
            _gamesSorter.Apply();

            // Nothing to show: say what to do (not while a fetch is writing its own progress)
            if (lvGames.Items.Count == 0 && _browseCts == null)
                SetGamesInfo(string.IsNullOrEmpty(search) || search.Length < 2 ? EmptyGamesText : "No games match.");
        }

        private async void BtnDownloadGame_Click(object sender, EventArgs e)
        {
            if (_isDownloading) return;
            if (_busyCount > 0 || _closeWaiting || _closeConfirmed) return; // window is locked for another job
            if (lvGames.SelectedItems.Count == 0) return;
            _isDownloading = true;
            UpdateDownloadsButton();
            _hidePanelTimer.Stop(); // a new download keeps its panel open
            
            var game = (VimmGame)lvGames.SelectedItems[0].Tag;

            string downloadPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            
            pnlDownloadNotification.Visible = true;
            lblDownloadStatus.Text = $"Starting: {game.Title}";
            pbDownload.Value = 0;
            btnDownloadGame.Enabled = false;

            XboxImageExtractor.Core.GameDownloader.IsPaused = false;
            btnPauseDownload.Text = "Pause";
            btnPauseDownload.Enabled = true;
            btnCancelDownload.Enabled = true;
            _downloadCts = new CancellationTokenSource();
            var progress = new Progress<DownloadProgress>(p =>
            {
                if (p.HasError)
                {
                    lblDownloadStatus.Text = $"Error: {p.ErrorMessage}";
                    lblDownloadStatus.ForeColor = Color.Red;
                    return;
                }
                if (p.IsComplete)
                {
                    lblDownloadStatus.Text = $"Done! {game.Title} was saved to your Downloads folder.";
                    lblDownloadStatus.ForeColor = Color.Green;
                    pbDownload.Value = 100;
                    return;
                }
                lblDownloadStatus.ForeColor = Color.Black;
                string sizeInfo = p.TotalBytes > 0
                    ? $"{FormatBytes(p.DownloadedBytes)} / {FormatBytes(p.TotalBytes)}"
                    : $"{FormatBytes(p.DownloadedBytes)}";
                lblDownloadStatus.Text = $"{game.Title}\n{sizeInfo} ({p.PercentComplete}%)";
                pbDownload.Value = Math.Min(100, Math.Max(0, p.PercentComplete));
            });

            try
            {
                _downloadTask = GameDownloader.DownloadGameAsync(game, downloadPath, progress, _downloadCts.Token);
                await _downloadTask;
            }
            finally
            {
                _isDownloading = false;
                if (!IsDisposed)
                {
                    UpdateDownloadsButton();
                    btnDownloadGame.Enabled = lvGames.SelectedItems.Count > 0;
                    btnPauseDownload.Enabled = false;
                    btnCancelDownload.Enabled = false;
                    GameDownloader.IsPaused = false;
                    btnPauseDownload.Text = "Pause";
                    _hidePanelTimer.Start(); // auto-hide after 15 seconds; a new download stops it
                }
            }
        }

        private void UpdateDownloadsButton()
        {
            btnDownloadsMenu.Text = _isDownloading ? "Downloads (1)" : "Downloads";
        }

        // Close Image closes the image on the visible ISO tab
        private void CloseIsoMenuItem_Click(object sender, EventArgs e)
        {
            if (_openingImage) return; // don't close an image while it is loading
            if (tabControl.SelectedTab == tabClassic) CloseCurrentClassicIso();
            else if (tabControl.SelectedTab == tab360) CloseCurrentIso();
        }

        private void UpdateImageMenus()
        {
            if (IsDisposed) return; // can run from a finally after the window closed
            // Opening an image replaces the current one, so Open stays enabled
            closeIsoMenuItem.Enabled = !_openingImage && (tabControl.SelectedTab == tab360 && _currentArchive != null
                || tabControl.SelectedTab == tabClassic && _currentClassicArchive != null);
            UpdateIsoStats();
        }

        // Folder, file and size counts of the image on the visible ISO tab; hidden on every other tab
        private void UpdateIsoStats()
        {
            var archive = tabControl.SelectedTab == tab360 ? _currentArchive
                : tabControl.SelectedTab == tabClassic ? _currentClassicArchive : null;
            statusIsoLabel.Visible = archive != null;
            if (archive == null) return;
            statusIsoLabel.Text = $"{archive.DirectoryCount} {(archive.DirectoryCount == 1 ? "folder" : "folders")} · "
                + $"{archive.FileCount} {(archive.FileCount == 1 ? "file" : "files")} · {FormatBytes(archive.TotalImageSize)}";
        }

        private void CloseCurrentClassicIso()
        {
            _currentClassicArchive?.Dispose();
            _currentClassicArchive = null;
            treeViewClassic.Nodes.Clear();
            listViewClassic.Items.Clear();
            splitContainerClassic.Visible = false;
            btnLoadClassicIso.Visible = true;
            UpdateImageMenus();
        }

        private void CloseCurrentIso()
        {
            if (_currentArchive != null)
            {
                _currentArchive.Dispose();
                _currentArchive = null;
            }
            
            treeView.Nodes.Clear();
            listView.Items.Clear();
            
            UpdateImageMenus();
            
            this.Text = "Xbox Image Extractor by Dromex (GDFX/XISO)";
            currentFileNameLabel.Text = "";
            ResetProgressBars();
        }

        private void PopulateTree(GdfxEntry root)
        {
            treeView.Nodes.Clear();
            var rootNode = new TreeNode(RootNameDisplay());
            rootNode.Tag = root;
            
            AddChildrenToNode(rootNode, root);
            
            treeView.Nodes.Add(rootNode);
            rootNode.Expand();
            treeView.SelectedNode = rootNode; // show the top folder's files right away
        }

        // Tree on the left at a fixed width; skipped if the control is too small to hold it
        private static void SetTreeWidth(SplitContainer sc)
        {
            if (sc.Width > 480) sc.SplitterDistance = 280;
        }

        // Name, Size and Type are always shown; Attributes and Absolute Offset only with "Show technical columns"
        private void ConfigureIsoList(ListView lv)
        {
            lv.Columns.Add("Name", 260);
            lv.Columns.Add("Size", 90, HorizontalAlignment.Right);
            lv.Columns.Add("Type", 90);
            _techColumns[lv] = new[]
            {
                new ColumnHeader { Text = "Attributes", Width = 80 },
                new ColumnHeader { Text = "Absolute Offset", Width = 130 }
            };
            lv.ItemActivate += (s, e) => OpenFolderFromList(lv);
            // Header click sorts: folders first by name, sizes and offsets as numbers
            _sorters[lv] = new ListViewSorter(lv, (item, col) =>
            {
                if (item.Tag is not GdfxEntry entry) return item.Text;
                return col switch
                {
                    0 => (entry.IsDirectory ? "0" : "1") + entry.Name.ToLowerInvariant(),
                    1 => entry.IsDirectory ? -1L : entry.Size,
                    3 => (long)entry.Attributes,
                    4 => entry.AbsoluteOffset,
                    _ => item.SubItems[col].Text
                };
            });
        }

        private void SetTechnicalColumns(bool show)
        {
            foreach (var (lv, cols) in _techColumns)
            {
                foreach (var c in cols)
                {
                    if (show && !lv.Columns.Contains(c)) lv.Columns.Add(c);
                    else if (!show && lv.Columns.Contains(c)) lv.Columns.Remove(c);
                }
            }
        }

        // Double-click on a folder in a file list opens it in the tree next to it
        private void OpenFolderFromList(ListView lv)
        {
            var tree = lv == listViewClassic ? treeViewClassic : treeView;
            if (lv.SelectedItems.Count == 0 || tree.SelectedNode == null) return;
            if (lv.SelectedItems[0].Tag is not GdfxEntry entry || !entry.IsDirectory) return;
            if (entry.Name == ".") return;
            if (entry.Name == "..")
            {
                if (tree.SelectedNode.Parent != null) tree.SelectedNode = tree.SelectedNode.Parent;
                return;
            }
            foreach (TreeNode child in tree.SelectedNode.Nodes)
            {
                if (ReferenceEquals(child.Tag, entry))
                {
                    tree.SelectedNode.Expand();
                    tree.SelectedNode = child;
                    return;
                }
            }
        }

        // One row per entry: Name, Size, Type, then the technical columns
        private void FillIsoList(ListView lv, GdfxEntry directory)
        {
            lv.Items.Clear();
            lv.BeginUpdate();
            foreach (var child in directory.Children)
            {
                string type = child.IsDirectory ? "Folder"
                    : Path.GetExtension(child.Name) is { Length: > 1 } ext ? ext.Substring(1).ToUpperInvariant() : "File";
                var item = new ListViewItem(child.Name);
                item.SubItems.Add(child.IsDirectory ? "" : FormatBytes(child.Size));
                item.SubItems.Add(type);
                item.SubItems.Add("0x" + child.Attributes.ToString("X2"));
                item.SubItems.Add("0x" + child.AbsoluteOffset.ToString("X8"));
                item.Tag = child;
                if (child.IsDirectory) item.Font = new Font(item.Font, FontStyle.Bold);
                lv.Items.Add(item);
            }
            lv.EndUpdate();
            _sorters[lv].Apply(); // keep the sort the user picked
        }

        private string RootNameDisplay()
        {
            if (_currentArchive.ImagePath.StartsWith(@"\\.\")) return _currentArchive.ImagePath.Substring(4);
            return Path.GetFileName(_currentArchive.ImagePath);
        }

        private void AddChildrenToNode(TreeNode parentNode, GdfxEntry directory)
        {
            foreach (var child in directory.Children)
            {
                if (child.IsDirectory && child.Name != ".." && child.Name != ".")
                {
                    var childNode = new TreeNode(child.Name);
                    childNode.Tag = child;
                    AddChildrenToNode(childNode, child);
                    parentNode.Nodes.Add(childNode);
                }
            }
        }

        private void TreeView_AfterSelect(object sender, TreeViewEventArgs e)
        {
            if (e.Node == null || e.Node.Tag == null) return;
            
            GdfxEntry entry = (GdfxEntry)e.Node.Tag;
            PopulateListView(entry);
        }

        private void PopulateListView(GdfxEntry directory) => FillIsoList(listView, directory);

        private void TreeViewClassic_AfterSelect(object sender, TreeViewEventArgs e)
        {
            if (e.Node == null || e.Node.Tag == null) return;
            PopulateListViewClassic((GdfxEntry)e.Node.Tag);
        }

        private void PopulateListViewClassic(GdfxEntry directory) => FillIsoList(listViewClassic, directory);

        private async void BurnMenuItem_Click(object sender, EventArgs e)
        {
            var (targetEntry, archive) = GetSelection();
            if (targetEntry == null || archive == null) return;
            
            if (!targetEntry.IsDirectory)
            {
                MessageBox.Show("You must select a directory (e.g. the root) to burn to a new disc. Individual files cannot be burned.", "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // Which burner? None: stop. One: use it. Several: let the user choose.
            var recorders = DiscBurner.GetRecorders();
            if (recorders.Count == 0)
            {
                MessageBox.Show("No disc burner found. Connect a CD/DVD burner and try again.", "Burn to Disc", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            RecorderInfo? recorder = recorders.Count == 1 ? recorders[0] : PickRecorder(recorders);
            if (recorder == null) return;

            // The files are copied to a temp folder first: make sure that drive has room
            string tempPath = Path.Combine(Path.GetTempPath(), "XboxImageExtractorBurn_" + Guid.NewGuid().ToString());
            long needed = SumFileSizes(targetEntry);
            try
            {
                var tempDrive = new DriveInfo(Path.GetPathRoot(tempPath)!);
                long free = tempDrive.AvailableFreeSpace;
                if (free < needed + 64L * 1024 * 1024)
                {
                    MessageBox.Show($"Not enough free space for the temporary copy. The game needs about {FormatBytes(needed)} on drive {tempDrive.Name}, but only {FormatBytes(free)} is free.\n\nFree up some space and try again.", "Not Enough Space", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is UnauthorizedAccessException)
            {
                // Can't read the free space (e.g. a network temp folder): go on, the copy will fail clearly if it is full
            }

            var confirm = MessageBox.Show($"The files of '{targetEntry.Name}' will first be copied to a temporary folder (about {FormatBytes(needed)}), then burned to a blank disc in {recorder.DisplayName}.\n\nContinue?", "Burn to Disc", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;
            
            bool cancelled = false;
            BeginBusy(true);
            try
            {
                Directory.CreateDirectory(tempPath);
                
                string srcPath = archive.ImagePath;
                int skipped = 0;
                await ExecuteActionWithProgressAsync(
                    targetEntry, tempPath, "Preparing the files...", async (extractor, entry, dest, prog, ct) => {
                        skipped = (await extractor.ExtractAsync(srcPath, entry, dest, prog, ct)).SkippedFiles;
                    }
                );

                // A disc missing files is no good: stop here (finally deletes the temp folder)
                if (skipped > 0)
                {
                    MessageBox.Show($"Nothing was burned: {skipped} files were skipped because their names aren't safe to write on Windows, so the disc would be missing files.", "Burn Cancelled", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                currentFileNameLabel.Text = "Preparing the burner...";
                var burnProgress = new Progress<string>(s => { if (!IsDisposed) currentFileNameLabel.Text = s; });
                await DiscBurner.BurnFolderToDiscAsync(tempPath, burnProgress, recorder.Id);
                
                MessageBox.Show("The game was burned to the disc.", "Burn Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);

            }
            catch (DiscBurnerException ex)
            {
                // Disc problems (no disc, not blank, too small) come with a plain English message
                MessageBox.Show(ex.Message, "Can't Burn the Disc", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (OperationCanceledException)
            {
                cancelled = true; // the buffering extract was cancelled: nothing was burned
            }
            catch (Exception ex)
            {
                ShowError("Couldn't burn the disc.", ex, "Burn Error");
            }
            finally
            {
                try { Directory.Delete(tempPath, true); } catch { } 
                if (!IsDisposed)
                {
                    currentFileNameLabel.Text = cancelled ? "Extraction cancelled" : "";
                    ResetProgressBars();
                }
                EndBusy(true);
            }
        }

        // Total size of the files under a directory entry
        private static long SumFileSizes(GdfxEntry entry)
        {
            long total = 0;
            foreach (var child in entry.Children)
            {
                if (!child.IsDirectory) total += child.Size;
                else if (child.Name != ".." && child.Name != ".") total += SumFileSizes(child);
            }
            return total;
        }

        // Small dialog to choose between several burners; null if cancelled
        private RecorderInfo? PickRecorder(IReadOnlyList<RecorderInfo> recorders)
        {
            using var dlg = new Form
            {
                Text = "Choose a Disc Burner",
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                MaximizeBox = false,
                MinimizeBox = false,
                ShowInTaskbar = false,
                ClientSize = new Size(380, 110)
            };
            var label = new Label { Text = "Burn with:", Location = new Point(15, 15), AutoSize = true };
            var combo = new ComboBox { Location = new Point(15, 38), Width = 350, DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (var r in recorders) combo.Items.Add(r.DisplayName);
            combo.SelectedIndex = 0;
            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(195, 72), Size = new Size(80, 28) };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(285, 72), Size = new Size(80, 28) };
            dlg.Controls.AddRange(new Control[] { label, combo, ok, cancel });
            dlg.AcceptButton = ok;
            dlg.CancelButton = cancel;
            return dlg.ShowDialog(this) == DialogResult.OK ? recorders[combo.SelectedIndex] : null;
        }

        private async void ExtractMenuItem_Click(object sender, EventArgs e)
        {
            var (targetEntry, archive) = GetSelection();
            if (targetEntry == null || archive == null) return;

            using (var fbd = new FolderBrowserDialog())
            {
                fbd.Description = "Select a folder on your disk for the Xbox files:";
                fbd.InitialDirectory = ExistingDir(_settings.LastExtractFolder) ?? "";
                
                if (fbd.ShowDialog() == DialogResult.OK)
                {
                    _settings.LastExtractFolder = fbd.SelectedPath;
                    if (!CheckRemovableTarget(fbd.SelectedPath, targetEntry)) return; // a USB stick that is too small or can't hold the files
                    BeginBusy(false);
                    try
                    {
                        var timer = Stopwatch.StartNew();
                        string srcPath = archive.ImagePath;
                        string destinationFolder = fbd.SelectedPath;

                        // Add wrapping folder if user simply selects a root drive letter (e.g. D:\)
                        if (Path.GetPathRoot(destinationFolder) == destinationFolder)
                        {
                            // Xbox FATX allows 42 characters at most, so the folder name is shortened
                            string gameName = UniqueFatxFolder(destinationFolder,
                                FatxFolderName(srcPath.StartsWith(@"\\.\") ? "" : Path.GetFileNameWithoutExtension(srcPath)));
                            destinationFolder = Path.Combine(destinationFolder, gameName);
                            Directory.CreateDirectory(destinationFolder); // Ensure the wrapping folder is created on the pendrive
                        }

                        int skipped = 0;
                        await ExecuteActionWithProgressAsync(
                            targetEntry, destinationFolder, "Copying files...", async (extractor, entry, dest, prog, ct) => {
                                skipped = (await extractor.ExtractAsync(srcPath, entry, dest, prog, ct)).SkippedFiles;
                            }
                        );
                        timer.Stop();
                        currentFileNameLabel.Text = $"Finished in: {timer.Elapsed.TotalSeconds:F1}s";
                        if (skipped > 0)
                            MessageBox.Show($"Extracted, but {skipped} files were skipped because their names aren't safe to write on Windows.", "Extraction Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        else if (MessageBox.Show($"Extraction finished in {timer.Elapsed.TotalSeconds:F1} seconds. Open the folder?", "Extraction Finished", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                        {
                            try { Process.Start(new ProcessStartInfo(destinationFolder) { UseShellExecute = true }); }
                            catch (Exception) { } // no folder window is not worth an error box
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        // Cancelled by the user or by closing: no error box
                        if (!IsDisposed) currentFileNameLabel.Text = "Extraction cancelled";
                    }
                    catch (Exception ex)
                    {
                        if (!_closeWaiting && !_closeConfirmed && !IsDisposed)
                            ShowError("Couldn't extract the files.", ex, "Extract Error");
                    }
                    finally
                    {
                        EndBusy(false);
                        if (!IsDisposed) ResetProgressBars();
                    }
                }
            }
        }

        // Folder name for the game on a drive root: the ISO name without (region) and [tag] groups,
        // only characters Xbox FATX allows, at most 42 long; "Game" if nothing is left
        private static string FatxFolderName(string isoName)
        {
            // Bracketed tags like (World) or (En,Ja,Fr) go; "(Disc 2)" stays so two discs don't share a folder
            string name = System.Text.RegularExpressions.Regex.Replace(isoName,
                @"\s*(\((?!\s*(?:disc|disk|cd)\s*\d)[^)]*\)|\[[^\]]*\])", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            const string allowed = " !#$%&'()-.@[]^_`{}~";
            var sb = new System.Text.StringBuilder();
            // Accented letters keep their base letter (é -> e) instead of being dropped
            foreach (char c in name.Normalize(System.Text.NormalizationForm.FormD))
                if (char.IsAsciiLetterOrDigit(c) || allowed.Contains(c)) sb.Append(c);
            string result = sb.ToString().Trim();
            if (result.Length > 42)
            {
                // Keep a trailing "(Disc N)" / "(Disc N of M)" and cut the base name instead, so discs stay apart
                var disc = System.Text.RegularExpressions.Regex.Match(result,
                    @"\s*\((?:disc|disk|cd)\s*\d+(?:\s*of\s*\d+)?\)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (disc.Success && disc.Value.Trim().Length < 40)
                {
                    string suffix = " " + disc.Value.Trim();
                    string baseName = result.Substring(0, disc.Index).TrimEnd();
                    baseName = baseName.Substring(0, Math.Min(baseName.Length, 42 - suffix.Length)).TrimEnd();
                    result = (baseName + suffix).Trim();
                }
                else
                    result = result.Substring(0, 42);
            }
            result = result.TrimEnd(' ', '.'); // Windows can't make folders that end in a space or dot
            if (result.Length == 0) return "Game";
            // CON, NUL, COM1... can't be folder names on Windows, with or without an extension
            // (the "_" goes right after the device word: "CON.x_" would still be the CON device)
            if (System.Text.RegularExpressions.Regex.IsMatch(result, @"^(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                result = System.Text.RegularExpressions.Regex.Replace(result.Substring(0, Math.Min(result.Length, 41)), @"^\w+?(?=\.|$)", "$&_");
            return result;
        }

        // A folder name under root that won't mix with another game: the name itself if the folder is
        // absent or empty, else "Name (2)", "Name (3)"... (still at most 42 long)
        private static string UniqueFatxFolder(string root, string name)
        {
            for (int n = 1; n < 1000; n++)
            {
                string candidate = name;
                if (n > 1)
                {
                    // "(2)" goes before a trailing "(Disc N)", which stays whole; only the base name is cut
                    var disc = System.Text.RegularExpressions.Regex.Match(name,
                        @"\s*\((?:disc|disk|cd)\s*\d+(?:\s*of\s*\d+)?\)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    string tail = disc.Success ? " " + disc.Value.Trim() : "";
                    string baseName = disc.Success ? name.Substring(0, disc.Index) : name;
                    string tag = $" ({n})";
                    baseName = baseName.Substring(0, Math.Min(baseName.Length, 42 - tag.Length - tail.Length)).TrimEnd(' ', '.');
                    candidate = baseName + tag + tail;
                }
                string path = Path.Combine(root, candidate);
                if (File.Exists(path)) continue;
                if (!Directory.Exists(path) || !Directory.EnumerateFileSystemEntries(path).Any()) return candidate;
            }
            return name;
        }

        private static long MaxFileSize(GdfxEntry entry)
        {
            if (!entry.IsDirectory) return entry.Size;
            long max = 0;
            foreach (var child in entry.Children)
                if (child.Name != ".." && child.Name != ".") max = Math.Max(max, MaxFileSize(child));
            return max;
        }

        // Before extracting to a removable drive: enough free space, and no file too big for FAT32.
        // Shows the reason and returns false if it won't work; other drives are not checked here.
        private bool CheckRemovableTarget(string destination, GdfxEntry entry)
        {
            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(destination)!);
                if (drive.DriveType != DriveType.Removable || !drive.IsReady) return true;

                long needed = entry.IsDirectory ? SumFileSizes(entry) : entry.Size;
                long free = drive.AvailableFreeSpace;
                if (free < needed)
                {
                    MessageBox.Show($"There is not enough room on drive {drive.Name}. The files need {FormatBytes(needed)}, but only {FormatBytes(free)} is free.\n\nFree up some space or use a bigger USB stick.", "Not Enough Space", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
                if (string.Equals(drive.DriveFormat, "FAT32", StringComparison.OrdinalIgnoreCase) && MaxFileSize(entry) >= 4L * 1024 * 1024 * 1024)
                {
                    MessageBox.Show($"Drive {drive.Name} is formatted as FAT32, and FAT32 USB sticks can't hold files of 4 GB or more. This game has one.\n\nExtract it to a folder on your PC instead, then move it to the console another way (for example over the network with FTP, or with a hard-drive tool).", "File Too Big for FAT32", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is UnauthorizedAccessException)
            {
                // Can't read the drive: go on, the copy will fail clearly if it is full
            }
            return true;
        }

        // The entry picked in the visible ISO tab and the archive it belongs to; (null, null) if nothing is picked.
        // Each tab works on its own: the Classic tab needs no Xbox 360 ISO and the other way round.
        private (GdfxEntry? Entry, GdfxArchive? Archive) GetSelection()
        {
            bool classic = tabControl.SelectedTab == tabClassic;
            if (!classic && tabControl.SelectedTab != tab360) return (null, null);

            var archive = classic ? _currentClassicArchive : _currentArchive;
            if (archive == null) return (null, null);
            var list = classic ? listViewClassic : listView;
            var tree = classic ? treeViewClassic : treeView;

            if (list.Focused && list.SelectedItems.Count > 0)
                return ((GdfxEntry)list.SelectedItems[0].Tag, archive);
            if (tree.Focused && tree.SelectedNode?.Tag != null)
                return ((GdfxEntry)tree.SelectedNode.Tag, archive);
            return (null, null);
        }

        private async Task ExecuteActionWithProgressAsync(GdfxEntry entry, string dest, string statusInit, Func<GdfxExtractor, GdfxEntry, string, IProgress<ExtractionProgress>, CancellationToken, Task> action)
        {
            currentFileNameLabel.Text = statusInit;

            var progressIndicator = new Progress<ExtractionProgress>(p => 
            {
                if (IsDisposed) return;
                currentFileNameLabel.Text = $"Copying files: {FormatBytes(p.OverallExtractedBytes)} of {FormatBytes(p.OverallTotalBytes)} ({p.ExtractedFiles} of {p.TotalFiles} files)";
                
                int filePct = p.CurrentFileTotalBytes > 0 ? (int)((double)p.CurrentFileExtractedBytes / p.CurrentFileTotalBytes * 100) : 100;
                currentFileProgress.Value = Math.Clamp(filePct, 0, 100);
                currentFileLabelText.Text = $"File Progress: {currentFileProgress.Value}%";
                
                int overallPct = p.OverallTotalBytes > 0 ? (int)((double)p.OverallExtractedBytes / p.OverallTotalBytes * 100) : 100;
                overallProgress.Value = Math.Clamp(overallPct, 0, 100);
                overallLabelText.Text = $"Total Progress: {overallProgress.Value}%";
            });

            ShowProgressBars(true, true);
            var extractor = new GdfxExtractor();
            _extractCts = new CancellationTokenSource();
            btnCancelExtract.Enabled = true;
            btnCancelExtract.Visible = true;
            try
            {
                _extractTask = action(extractor, entry, dest, progressIndicator, _extractCts.Token);
                await _extractTask;
            }
            finally
            {
                _extractTask = null;
                _extractCts = null;
                if (!IsDisposed) btnCancelExtract.Visible = false;
            }
        }

        private void ResetProgressBars()
        {
            currentFileProgress.Value = 0;
            currentFileLabelText.Text = "File Progress: 0%";
            overallProgress.Value = 0;
            overallLabelText.Text = "Total Progress: 0%";
            ShowProgressBars(false, false); // bars show only while a job runs
        }

        private void ShowProgressBars(bool fileBar, bool overallBar)
        {
            currentFileLabelText.Visible = currentFileProgress.Visible = fileBar;
            overallLabelText.Visible = overallProgress.Visible = overallBar;
        }

        private void BeginBusy(bool critical)
        {
            _busyCount++;
            if (critical) _criticalCount++;
            EnableUI(false);
        }

        private void EndBusy(bool critical)
        {
            if (_busyCount > 0) _busyCount--;
            if (critical && _criticalCount > 0) _criticalCount--;
            EnableUI(true);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            // Remember the window; use the restore size if it is maximised or minimised
            var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            _settings.Left = bounds.Left;
            _settings.Top = bounds.Top;
            _settings.Width = bounds.Width;
            _settings.Height = bounds.Height;
            _settings.Maximized = WindowState == FormWindowState.Maximized;
            _settings.Save();
            _hidePanelTimer?.Dispose();
            _browseCts?.Cancel();
            base.OnFormClosed(e);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_criticalCount > 0)
            {
                e.Cancel = true;
                _closeConfirmed = false;
                MessageBox.Show("A burn, format or USB softmod install is still running. Closing now could damage the disc or the drive. Please wait until it finishes.", "Operation In Progress", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            else if (_closeWaiting)
            {
                // Already stopping the jobs; the window closes when they end
                e.Cancel = true;
            }
            else if (!_closeConfirmed && (_busyCount > 0 || _isDownloading))
            {
                var answer = MessageBox.Show("An extraction or download is still running. Cancel it and close?", "Operation In Progress", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (answer != DialogResult.Yes)
                {
                    e.Cancel = true;
                }
                else
                {
                    _downloadCts?.Cancel();
                    _unpackCts?.Cancel();
                    _extractCts?.Cancel();

                    // Wait for the download / Extract & Load / ISO extract to delete their partial files, then close
                    var running = new[] { _downloadTask, _unpackTask, _extractTask }.OfType<Task>().Where(t => !t.IsCompleted).ToArray();
                    if (running.Length > 0)
                    {
                        e.Cancel = true;
                        _ = CloseWhenStoppedAsync(running);
                    }
                }
            }
            base.OnFormClosing(e);
        }

        // Never blocks the UI thread: the jobs need it to finish
        private async Task CloseWhenStoppedAsync(Task[] running)
        {
            _closeWaiting = true;
            EnableUI(false); // so no burn or format can start while we wait
            currentFileNameLabel.Text = "Cancelling, please wait...";
            try { await Task.WhenAll(running); }
            catch { } // errors don't matter now, the window is closing
            _closeWaiting = false;
            _closeConfirmed = true;
            BeginInvoke(new Action(Close)); // after this closing event has fully returned
        }

        private void EnableUI(bool enable)
        {
            if (IsDisposed) return;
            if (enable && _busyCount > 0) return; // another long job is still running
            if (enable && (_closeWaiting || _closeConfirmed)) return; // the window is about to close
            if (!enable && _isDownloading) pnlDownloadNotification.Visible = true; // keep Pause/Cancel reachable
            menuStrip.Enabled = enable;
            tabControl.Enabled = enable;
            treeView.Enabled = enable;
            listView.Enabled = enable;
            this.UseWaitCursor = !enable;
        }

        // Plain sentence on top, technical reason below in smaller text. The title says what kind of problem it is.
        private void ShowError(string whatFailed, Exception ex, string? title = null)
        {
            if (IsDisposed) return;
            title ??= ex switch
            {
                HttpRequestException => "Network Error",
                UnauthorizedAccessException => "Access Denied",
                IOException => "File Error",
                _ => "Error"
            };
            try
            {
                var page = new TaskDialogPage
                {
                    Caption = title,
                    Heading = whatFailed,
                    Text = "Details: " + ex.Message,
                    Icon = TaskDialogIcon.Error,
                    Buttons = { TaskDialogButton.OK }
                };
                TaskDialog.ShowDialog(this, page);
            }
            catch (Exception)
            {
                // Task dialogs unavailable: fall back to a plain box
                MessageBox.Show($"{whatFailed}\n\nDetails: {ex.Message}", title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static string FormatBytes(long bytes)
        {
            string[] suf = { "B", "KB", "MB", "GB", "TB", "PB", "EB" }; 
            if (bytes == 0) return "0 B";
            long bytesAbs = Math.Abs(bytes);
            int place = Convert.ToInt32(Math.Floor(Math.Log(bytesAbs, 1024)));
            double num = Math.Round(bytesAbs / Math.Pow(1024, place), 1);
            return (Math.Sign(bytes) * num).ToString(CultureInfo.InvariantCulture) + " " + suf[place];
        }
    }
}



