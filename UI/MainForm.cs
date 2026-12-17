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
        private TabPage tabGetGames;
        private TabPage tabSoftmod;
        private readonly Dictionary<ListView, ColumnHeader[]> _techColumns = new(); // Attributes and Absolute Offset, shown on request
        private ToolStripMenuItem techColumnsMenuItem;
        private readonly Dictionary<ListView, ListViewSorter> _sorters = new();
        
        // Softmod Tab Components
        private ComboBox cbUsbDrives;
        private Button btnInstallSoftmod;
        private Button btnRefreshUsb;
        private Label lblNoUsb;
        
        // Get Games tab fields live in MainForm.GetGames.cs
        private readonly ToolTip _tips = new ToolTip();
        private CancellationTokenSource? _unpackCts;
        private Task? _unpackTask;                // running Unpack and open, awaited before closing
        private CancellationTokenSource? _extractCts;
        private Task? _extractTask;               // running ISO extract, awaited before closing
        private ToolStripButton btnCancelExtract;
        private bool _closeConfirmed;             // user already said "cancel and close"
        private bool _closeWaiting;               // waiting for jobs to stop before closing
        private int _busyCount;     // long jobs in progress (extract, burn, format, softmod)
        private int _criticalCount; // of those, jobs that must never be cut off (burn, format, softmod install)
        private ListView lvMyDownloads;
        private Button btnRefreshDownloads; // My Downloads tab: see MainForm.MyDownloads.cs
        
        private StatusStrip statusStrip;
        private ToolStripStatusLabel statusIsoLabel; // "7 folders · 167 files · 5.7 GB", only on the Game page
        
        private ToolStripStatusLabel currentFileLabelText;
        private ToolStripProgressBar currentFileProgress;
        
        private ToolStripStatusLabel overallLabelText;
        private ToolStripProgressBar overallProgress;
        
        private ToolStripStatusLabel currentFileNameLabel;

        private ContextMenuStrip itemContextMenu;
        private ToolStripMenuItem extractMenuItem;
        private ToolStripMenuItem burnMenuItem;

        private GdfxArchive _currentArchive;      // the open game (only one at a time)
        private bool _currentIsClassic;           // it is an original Xbox game
        private long _currentGameBytes;           // size of its files (what a full extract copies)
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
            this.Text = "Xbox Image Extractor";
            this.Icon = AppIcon.Load();
            this.Width = 1000;
            this.Height = 650;
            this.MinimumSize = new Size(800, 500);

            // Menu
            menuStrip = new MenuStrip();
            fileMenu = new ToolStripMenuItem("File");
            openIsoMenuItem = new ToolStripMenuItem("Open game\u2026");
            openDvdMenuItem = new ToolStripMenuItem("Open disc drive");
            closeIsoMenuItem = new ToolStripMenuItem("Close game");
            exitMenuItem = new ToolStripMenuItem("Exit");
            
            closeIsoMenuItem.Enabled = false;
            openIsoMenuItem.ShortcutKeys = Keys.Control | Keys.O;
            closeIsoMenuItem.ShortcutKeys = Keys.Control | Keys.W;

            // A placeholder so the submenu arrow shows; the drives are listed when it opens
            openDvdMenuItem.DropDownItems.Add(new ToolStripMenuItem("Looking for drives\u2026") { Enabled = false });
            fileMenu.DropDownItems.Add(openIsoMenuItem);
            fileMenu.DropDownItems.Add(openDvdMenuItem);
            fileMenu.DropDownItems.Add(closeIsoMenuItem);
            fileMenu.DropDownItems.Add(new ToolStripSeparator());
            fileMenu.DropDownItems.Add(exitMenuItem);
            menuStrip.Items.Add(fileMenu);

            var helpMenu = new ToolStripMenuItem("Help");
            var aboutMenuItem = new ToolStripMenuItem("About");
            aboutMenuItem.Click += (s, e) => { using var about = new AboutDialog(); about.ShowDialog(this); };
            helpMenu.DropDownItems.Add(aboutMenuItem);
            menuStrip.Items.Add(helpMenu);

            // Context Menu
            itemContextMenu = new ContextMenuStrip();
            extractMenuItem = new ToolStripMenuItem("Extract\u2026");
            burnMenuItem = new ToolStripMenuItem("Burn to DVD\u2026");
            itemContextMenu.Items.Add(extractMenuItem);
            itemContextMenu.Items.Add(burnMenuItem);
            techColumnsMenuItem = new ToolStripMenuItem("Show technical columns") { CheckOnClick = true };
            techColumnsMenuItem.CheckedChanged += (s, e) => SetTechnicalColumns(techColumnsMenuItem.Checked);
            itemContextMenu.Items.Add(new ToolStripSeparator());
            itemContextMenu.Items.Add(techColumnsMenuItem);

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
            tabControl = new PageHost { Dock = DockStyle.Fill };
            tabSoftmod = new TabPage("Softmod USB");
            var lblDrives = new Label { Text = "USB stick:", AutoSize = true };
            cbUsbDrives = new ComboBox { Width = Dp(310), DropDownStyle = ComboBoxStyle.DropDownList };
            cbUsbDrives.DropDown += (s, e) => RefreshUsbDrives();

            lblNoUsb = new Label { Text = "No USB stick found. Plug one in and press Refresh.", AutoSize = true, MaximumSize = new Size(Dp(310), 0), ForeColor = SystemColors.GrayText, Visible = false };
            btnRefreshUsb = new FlatButton("Refresh") { Width = Dp(100), Height = Dp(30) };
            btnRefreshUsb.Click += (s, e) => RefreshUsbDrives((cbUsbDrives.SelectedItem as UsbDriveItem)?.Name);
            
            btnInstallSoftmod = new FlatButton("Copy softmod files to USB stick", primary: true) { Width = Dp(310), Height = Dp(40), Margin = new Padding(3, 12, 3, 3) };
            btnInstallSoftmod.Click += BtnInstallSoftmod_Click;

            var rtbInstructions = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BackColor = Theme.HomeBack,
                BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 10f)
            };
            AddInstructions(rtbInstructions);
            // The steps sit on a soft grey panel with room around the text
            var instructionsPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.HomeBack, Padding = new Padding(18, 14, 8, 8), Margin = new Padding(16, 3, 3, 3) };
            instructionsPanel.Controls.Add(rtbInstructions);

            // Drive picker on the left, the steps fill the rest
            var softmodLeft = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            softmodLeft.Controls.Add(lblDrives);
            softmodLeft.Controls.Add(cbUsbDrives);
            softmodLeft.Controls.Add(lblNoUsb);
            softmodLeft.Controls.Add(btnRefreshUsb);
            softmodLeft.Controls.Add(btnInstallSoftmod);
            var softmodLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(20, 18, 20, 16) };
            softmodLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Dp(340))); // grows with the buttons at higher scaling
            softmodLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            softmodLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            softmodLayout.Controls.Add(softmodLeft, 0, 0);
            softmodLayout.Controls.Add(instructionsPanel, 1, 0);
            tabSoftmod.Controls.Add(softmodLayout);

            RefreshUsbDrives();

            // === TAB 5: GAME DOWNLOADER ===
            tabGetGames = BuildGetGamesTab();
            
            // === TAB 7: MY DOWNLOADS === (built in MainForm.MyDownloads.cs)
            var tabMyDownloads = BuildMyDownloadsTab();

            // Page names are what the sidebar shows
            tabControl.TabPages.Add(BuildHomeTab());
            tabControl.TabPages.Add(BuildGameTab());
            tabControl.TabPages.Add(tabGetGames);
            tabControl.TabPages.Add(tabMyDownloads);
            tabControl.TabPages.Add(tabSoftmod);
            foreach (TabPage page in tabControl.TabPages)
            {
                page.UseVisualStyleBackColor = false;
                page.BackColor = Theme.PageBack;
            }

            // Flat menu and status bar
            menuStrip.Renderer = new ToolStripProfessionalRenderer(new FlatMenuColors()) { RoundedEdges = false };
            itemContextMenu.Renderer = new ToolStripProfessionalRenderer(new FlatMenuColors()) { RoundedEdges = false };
            statusStrip.Renderer = new ToolStripProfessionalRenderer(new FlatMenuColors()) { RoundedEdges = false };
            menuStrip.BackColor = Color.White;
            menuStrip.Padding = new Padding(6, 2, 0, 2);

            // Layout: docking runs from the last added control, so the sidebar sits between the menu and the status bar
            this.Controls.Add(tabControl);
            this.Controls.Add(BuildSidebar());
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

            extractMenuItem.Click += ExtractMenuItem_Click;
            burnMenuItem.Click += BurnMenuItem_Click;
            itemContextMenu.Opening += (s, e) =>
            {
                var (entry, _) = GetSelection();
                extractMenuItem.Enabled = entry != null;
                burnMenuItem.Enabled = entry?.IsDirectory == true;
            };
        }

        private void OpenDvdMenuItem_DropDownOpening(object sender, EventArgs e)
        {
            openDvdMenuItem.DropDownItems.Clear();
            openDvdMenuItem.DropDownItems.AddRange(BuildDriveMenuItems());
        }

        private async void OpenIsoMenuItem_Click(object sender, EventArgs e) => await OpenGameFromDialogAsync();

        // Opens an ISO (Xbox 360 or original Xbox) on the Game page, closing the game that was open.
        // Used by File > Open, the Home page, Recent and drag and drop. Returns true only if it opened.
        private async Task<bool> OpenIsoFileAsync(string path)
        {
            if (_openingImage || _busyCount > 0 || _closeWaiting || _closeConfirmed) return false;
            _openingImage = true;
            try { return await LoadGameAsync(path); } // shows its own error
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

        // ---- Drag and drop: drop an .iso or a downloaded archive anywhere on the window ----
        private void EnableFileDrop(Control c)
        {
            if (c is TextBoxBase || c is ComboBox) return; // they keep their own text drops
            c.AllowDrop = true;
            c.DragEnter += OnFileDragEnter;
            c.DragDrop += OnFileDrop;
            c.ControlAdded += (s, e) => { if (e.Control != null) EnableFileDrop(e.Control); }; // controls made later (Recent rows) too
            foreach (Control child in c.Controls) EnableFileDrop(child);
        }

        private string? DroppedIso(DragEventArgs e)
        {
            if (_openingImage || _busyCount > 0 || _closeWaiting || _closeConfirmed) return null; // window is locked or busy opening
            if (e.Data?.GetData(DataFormats.FileDrop) is not string[] files) return null;
            return files.FirstOrDefault(f => f.EndsWith(".iso", StringComparison.OrdinalIgnoreCase));
        }

        // A dropped .7z/.zip/.rar goes onto the My Downloads list (an .iso is opened instead)
        private string? DroppedArchive(DragEventArgs e)
        {
            if (_openingImage || _busyCount > 0 || _closeWaiting || _closeConfirmed) return null;
            if (e.Data?.GetData(DataFormats.FileDrop) is not string[] files) return null;
            return files.FirstOrDefault(f => IsArchiveFile(f) && File.Exists(f));
        }

        private void OnFileDragEnter(object? sender, DragEventArgs e)
        {
            e.Effect = DroppedIso(e) != null || DroppedArchive(e) != null ? DragDropEffects.Copy : DragDropEffects.None;
        }

        private void OnFileDrop(object? sender, DragEventArgs e)
        {
            string? path = DroppedIso(e);
            if (path == null)
            {
                string? archive = DroppedArchive(e);
                if (archive != null) BeginInvoke(new Action(async () => await AddDroppedArchiveAsync(archive)));
                return;
            }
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

        // Kept for callers that open an Xbox 360 image (and for the screenshot tool); any game works
        private Task<bool> LoadIsoAsync(string filePath) => LoadGameAsync(filePath);
        public Task<bool> LoadClassicIsoAsync(string filePath) => LoadGameAsync(filePath);

        // Opens a game image (or a disc drive, \\.\D:) on the Game page. The new file is read first;
        // only if that works does it replace the game that was open. On failure the open game stays
        // as it was and the error is shown. Returns true only if the new game is shown.
        // Callers check that no job is running; Unpack and open calls this while its own job counts as busy.
        private async Task<bool> LoadGameAsync(string filePath)
        {
            GdfxArchive? archive = null; // ours until it becomes the open game
            bool swapped = false;
            string? previousStatus = currentFileNameLabel.Text;
            try
            {
                this.UseWaitCursor = true;
                currentFileNameLabel.Text = "Reading the game...";

                archive = new GdfxArchive(filePath);
                await archive.LoadAsync();
                bool classic = await IsClassicGameAsync(archive);
                long bytes = SumFileSizes(archive.RootDirectory);
                if (IsDisposed) { archive.Dispose(); return false; } // the window closed meanwhile

                // It opened: now close the old game and show the new one
                CloseCurrentIso();
                _currentArchive = archive;
                archive = null;
                swapped = true;
                _currentIsClassic = classic;
                _currentGameBytes = bytes;
                tabControl.SelectedTab = tabGame;

                ShowGameLoaded(true);
                PopulateTree(_currentArchive.RootDirectory); // selects the top folder, so its files show at once
                UpdateImageMenus();

                string displayName = filePath.StartsWith(@"\\.\") ? filePath.Substring(4) + " (disc drive)" : Path.GetFileName(filePath);
                this.Text = $"{displayName} - Xbox Image Extractor";
                currentFileNameLabel.Text = "";
                AddRecentFile(filePath);
                if (!_currentIsClassic) _ = ReadGameIdsAsync(_currentArchive);
                return true;
            }
            catch (Exception ex)
            {
                archive?.Dispose(); // the new file only; the open game is untouched
                if (IsDisposed) return false;
                if (swapped) CloseCurrentIso(); // failed while showing it: don't leave half a game on screen
                else currentFileNameLabel.Text = previousStatus ?? "";
                bool isDrive = filePath.StartsWith(@"\\.\");
                ShowError(isDrive ? "Couldn't read the disc." : "Couldn't open the game.", ex, "Open Game");
                return false;
            }
            finally
            {
                if (!IsDisposed) this.UseWaitCursor = _busyCount > 0;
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
            Text("1. Copy a game to the USB stick with this app: open it on the Game page, choose Extract whole game and pick the USB stick.");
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

        private void CloseIsoMenuItem_Click(object sender, EventArgs e) => CloseGame();

        // File > Close game and the Game page's button
        private void CloseGame()
        {
            // Not while a game is loading or a job (extract, burn, unpack) is using it
            if (_openingImage || _busyCount > 0 || _closeWaiting || _closeConfirmed) return;
            CloseCurrentIso();
        }

        private void UpdateImageMenus()
        {
            if (IsDisposed) return; // can run from a finally after the window closed
            // Opening a game replaces the current one, so Open stays enabled
            closeIsoMenuItem.Enabled = !_openingImage && _currentArchive != null;
            UpdateGameButtons();
            UpdateIsoStats();
        }

        // Folder, file and size counts of the open game, on the Game page only
        private void UpdateIsoStats()
        {
            var archive = tabControl.SelectedTab == tabGame ? _currentArchive : null;
            statusIsoLabel.Visible = archive != null;
            if (archive == null) return;
            statusIsoLabel.Text = $"{archive.DirectoryCount} {(archive.DirectoryCount == 1 ? "folder" : "folders")} · "
                + $"{archive.FileCount} {(archive.FileCount == 1 ? "file" : "files")} · {FormatBytes(_currentGameBytes)}";
        }

        private void CloseCurrentIso()
        {
            if (_currentArchive != null)
            {
                _currentArchive.Dispose();
                _currentArchive = null;
            }
            
            _currentIsClassic = false;
            treeView.Nodes.Clear();
            listView.Items.Clear();
            ShowGameLoaded(false);

            UpdateImageMenus();
            
            this.Text = "Xbox Image Extractor";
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
            // Header click sorts by that column (sizes and offsets as numbers); folders always stay first
            _sorters[lv] = new ListViewSorter(lv, (item, col) =>
            {
                if (item.Tag is not GdfxEntry entry) return item.Text;
                return col switch
                {
                    0 => entry.Name.ToLowerInvariant(),
                    1 => entry.IsDirectory ? -1L : entry.Size,
                    3 => (long)entry.Attributes,
                    4 => entry.AbsoluteOffset,
                    _ => item.SubItems[col].Text
                };
            }, item => item.Tag is GdfxEntry { IsDirectory: true } ? 0 : 1);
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
            FitNameColumn();
        }

        // Double-click on a folder in a file list opens it in the tree next to it
        private void OpenFolderFromList(ListView lv)
        {
            var tree = treeView;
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
            // Folders first, then files, each by name (a header click sorts differently, still folders first)
            foreach (var child in directory.Children.OrderBy(c => c.IsDirectory ? 0 : 1).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
            {
                string type = child.IsDirectory ? "Folder"
                    : Path.GetExtension(child.Name) is { Length: > 1 } ext ? ext.Substring(1).ToUpperInvariant() : "File";
                var item = new ListViewItem(child.Name);
                item.SubItems.Add(child.IsDirectory ? "" : FormatBytes(child.Size));
                item.SubItems.Add(type);
                item.SubItems.Add("0x" + child.Attributes.ToString("X2"));
                item.SubItems.Add("0x" + child.AbsoluteOffset.ToString("X8"));
                item.Tag = child;
                item.ImageKey = child.IsDirectory ? "folder" : "file";
                lv.Items.Add(item);
            }
            lv.EndUpdate();
            _sorters[lv].Apply(); // keep the sort the user picked
        }

        private string RootNameDisplay() => GameDisplayName(_currentArchive.ImagePath);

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
            UpdateGameButtons(); // after the list is refilled, so an old list pick doesn't count
        }

        private void PopulateListView(GdfxEntry directory) => FillIsoList(listView, directory);

        private async void BurnMenuItem_Click(object sender, EventArgs e)
        {
            var (targetEntry, archive) = GetSelection();
            if (targetEntry == null || archive == null) return;
            await BurnEntryAsync(targetEntry, archive);
        }

        // The open game, for the Home page's burn task
        private GdfxArchive? CurrentArchiveForBurn() => _currentArchive;

        // Burns a folder of the open game (the top folder = the whole game) to a blank disc
        private async Task BurnEntryAsync(GdfxEntry targetEntry, GdfxArchive archive)
        {
            if (_openingImage || _busyCount > 0 || _closeWaiting || _closeConfirmed) return;
            if (!targetEntry.IsDirectory)
            {
                MessageBox.Show("Pick a folder to burn (the top folder is the whole game). Single files can't be burned.", "Burn to DVD", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // Which burner? None: stop. One: use it. Several: let the user choose.
            var recorders = DiscBurner.GetRecorders();
            if (recorders.Count == 0)
            {
                MessageBox.Show("No disc burner found. Connect a DVD burner and try again.", "Burn to DVD", MessageBoxButtons.OK, MessageBoxIcon.Information);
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

            string what = ReferenceEquals(targetEntry, archive.RootDirectory) ? GameDisplayName(archive.ImagePath) : $"'{targetEntry.Name}'";
            var confirm = MessageBox.Show($"The files of {what} will first be copied to a temporary folder (about {FormatBytes(needed)}), then burned to a blank disc in {recorder.DisplayName}.\n\nContinue?", "Burn to DVD", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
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
            await ExtractEntryAsync(targetEntry, archive);
        }

        // Copies a file, a folder or the whole game (the top folder) to a folder the user picks
        private async Task ExtractEntryAsync(GdfxEntry targetEntry, GdfxArchive archive)
        {
            if (_openingImage || _busyCount > 0 || _closeWaiting || _closeConfirmed) return;
            using (var fbd = new FolderBrowserDialog())
            {
                fbd.Description = "Select a folder on your disk for the Xbox files:";
                fbd.InitialDirectory = ExistingDir(_settings.LastExtractFolder) ?? "";
                
                if (fbd.ShowDialog(this) == DialogResult.OK)
                {
                    _settings.LastExtractFolder = fbd.SelectedPath;
                    // A USB stick that is too small or can't hold the files stops here; long names get a warning
                    if (!CheckRemovableTarget(fbd.SelectedPath, targetEntry)) return;

                    string srcPath = archive.ImagePath;
                    string destinationFolder = fbd.SelectedPath;
                    // A drive root (e.g. E:\) gets a folder for the game, so it doesn't mix with other files
                    bool wrap = Path.GetPathRoot(destinationFolder) == destinationFolder;
                    try
                    {
                        if (wrap)
                        {
                            // Xbox FATX allows 42 characters at most, so the folder name is shortened
                            string gameName = UniqueFatxFolder(destinationFolder,
                                FatxFolderName(srcPath.StartsWith(@"\\.\") ? "" : Path.GetFileNameWithoutExtension(srcPath)));
                            destinationFolder = Path.Combine(destinationFolder, gameName);
                        }
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        ShowError("Couldn't read the target drive.", ex, "Extract Error");
                        return;
                    }
                    // On a USB stick, say exactly what goes where before anything is written
                    if (!ConfirmRemovableCopy(fbd.SelectedPath, destinationFolder, targetEntry, archive)) return;

                    BeginBusy(false);
                    try
                    {
                        var timer = Stopwatch.StartNew();
                        if (wrap) Directory.CreateDirectory(destinationFolder); // the game's folder on the stick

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

                // The Xbox can't read names over 42 characters: warn, the user decides
                string? longNames = LongNamesWarning(entry);
                if (longNames != null && !AskContinue("Some names are too long for the Xbox", longNames,
                        "Long Names", TaskDialogIcon.Warning, "Copy anyway", defaultIsContinue: false))
                    return false;
            }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is UnauthorizedAccessException)
            {
                // Can't read the drive: go on, the copy will fail clearly if it is full
            }
            return true;
        }

        private const int MaxXboxNameLength = 42; // Xbox FATX limit

        // Names (with their folder path) longer than the Xbox allows, inside a selection. The top folder
        // itself isn't counted: its contents go straight into the target folder.
        private static void CollectLongNames(GdfxEntry entry, List<string> found, string parent = "")
        {
            bool isTop = entry.Name == "/" || entry.Name == "";
            if (entry.Name == "." || entry.Name == "..") return;
            string path = isTop ? "" : parent.Length == 0 ? entry.Name : parent + "\\" + entry.Name;
            if (!isTop && entry.Name.Length > MaxXboxNameLength) found.Add(path);
            if (entry.IsDirectory)
                foreach (var child in entry.Children) CollectLongNames(child, found, path);
        }

        // Text for the long-name warning, or null if every name fits
        private static string? LongNamesWarning(GdfxEntry entry)
        {
            var longNames = new List<string>();
            CollectLongNames(entry, longNames);
            if (longNames.Count == 0) return null;
            // Just the name, shortened if very long; the no-break space keeps the bullet on the name's line
            static string Shorten(string path)
            {
                string name = path.Substring(path.LastIndexOf('\\') + 1);
                return name.Length > 48 ? name.Substring(0, 45) + "\u2026" : name;
            }
            string examples = string.Join("\n", longNames.Take(3).Select(n => "\u2022\u00A0" + Shorten(n)));
            if (longNames.Count > 3) examples += $"\n\u2026and {longNames.Count - 3} more";
            string count = longNames.Count == 1 ? "1 file or folder name" : $"{longNames.Count} file or folder names";
            return $"The Xbox can't read file or folder names longer than {MaxXboxNameLength} characters. This selection has {count} like that:\n\n{examples}\n\n"
                + "You can copy anyway, but the console may not see those files.";
        }

        // Last check before copying to a removable drive: "Copy Halo 3 (7.3 GB) to E:\Halo 3\?"
        // with the folder that will really be written. Other drives aren't asked.
        private bool ConfirmRemovableCopy(string picked, string destinationFolder, GdfxEntry entry, GdfxArchive archive)
        {
            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(picked)!);
                if (drive.DriveType != DriveType.Removable || !drive.IsReady) return true;
            }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is UnauthorizedAccessException) { return true; }

            var (heading, detail) = CopyQuestion(destinationFolder, entry, archive);
            return AskContinue(heading, detail, "Copy to USB Stick", TaskDialogIcon.Information, "Continue");
        }

        // "Copy Halo 3 (7.3 GB) to E:\Halo 3\?" and a line about the folder
        private static (string Heading, string Detail) CopyQuestion(string destinationFolder, GdfxEntry entry, GdfxArchive archive)
        {
            string game = GameDisplayName(archive.ImagePath);
            bool whole = ReferenceEquals(entry, archive.RootDirectory);
            string what = whole ? game : $"\"{entry.Name}\" from {game}";
            long size = entry.IsDirectory ? SumFileSizes(entry) : entry.Size;
            // The top folder's contents go straight into the target; a folder or file keeps its own name inside it
            string target = whole || !entry.IsDirectory ? destinationFolder : Path.Combine(destinationFolder, entry.Name);
            target = target.TrimEnd('\\') + "\\";

            string detail = "The files are copied into this folder on the USB stick.";
            try
            {
                if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
                    detail += " It already has files in it: files with the same names are replaced.";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            return ($"Copy {what} ({FormatBytes(size)}) to {target}?", detail);
        }

        // Continue / Cancel question; true if the user chose to continue
        private bool AskContinue(string heading, string text, string caption, TaskDialogIcon icon, string continueText, bool defaultIsContinue = true)
        {
            try
            {
                var go = new TaskDialogButton(continueText);
                var cancel = TaskDialogButton.Cancel;
                var page = new TaskDialogPage
                {
                    Caption = caption,
                    Heading = heading,
                    Text = text,
                    Icon = icon,
                    Buttons = { go, cancel },
                    DefaultButton = defaultIsContinue ? go : cancel
                };
                return TaskDialog.ShowDialog(this, page) == go;
            }
            catch (Exception)
            {
                // Task dialogs unavailable: fall back to a plain box
                return MessageBox.Show($"{heading}\n\n{text}", caption, MessageBoxButtons.OKCancel,
                    icon == TaskDialogIcon.Warning ? MessageBoxIcon.Warning : MessageBoxIcon.Question,
                    defaultIsContinue ? MessageBoxDefaultButton.Button1 : MessageBoxDefaultButton.Button2) == DialogResult.OK;
            }
        }

        // For the right-click menu: the entry under it (tree node or list item) and the open game;
        // (null, null) if nothing is picked. The top folder in the tree stands for the whole game.
        private (GdfxEntry? Entry, GdfxArchive? Archive) GetSelection()
        {
            var archive = _currentArchive;
            if (archive == null || tabControl.SelectedTab != tabGame) return (null, null);
            var source = itemContextMenu.SourceControl;

            if ((source == listView || source == null && listView.Focused) && listView.SelectedItems.Count > 0
                && listView.SelectedItems[0].Tag is GdfxEntry item && item.Name != "." && item.Name != "..")
                return (item, archive);
            if ((source == treeView || source == null && treeView.Focused) && treeView.SelectedNode?.Tag is GdfxEntry node)
                return (node, archive);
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
            else if (!_closeConfirmed && _busyCount > 0)
            {
                var answer = MessageBox.Show("An extraction is still running. Cancel it and close?", "Operation In Progress", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (answer != DialogResult.Yes)
                {
                    e.Cancel = true;
                }
                else
                {
                    _unpackCts?.Cancel();
                    _extractCts?.Cancel();

                    // Wait for the Unpack and open / ISO extract to delete their partial files, then close
                    var running = new[] { _unpackTask, _extractTask }.OfType<Task>().Where(t => !t.IsCompleted).ToArray();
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
            menuStrip.Enabled = enable;
            sidebar.Enabled = enable;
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



