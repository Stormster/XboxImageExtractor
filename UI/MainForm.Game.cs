using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using XboxImageExtractor.Core;

namespace XboxImageExtractor.UI
{
    // Game page: one open game (Xbox 360 or original Xbox), its name and IDs, buttons for the
    // common jobs, and the folder tree with the file list.
    public partial class MainForm
    {
        private TabPage tabGame;
        private Panel gameEmptyPanel;
        private Panel gameLoadedPanel;
        private Panel gameHeader;
        private Label lblGameName;
        private PillLabel pillGameKind;
        private Label lblGameDetails;
        private FlowLayoutPanel gameIdsRow;
        private Label lblTitleIdValue;
        private Label lblMediaIdValue;
        private FlatButton btnExtractGame;
        private FlatButton btnExtractSelected;
        private FlatButton btnBurnGame;
        private FlatButton btnCloseGame;
        private bool _treeWidthSet;
        private bool _gameHeaderLayingOut;

        private TabPage BuildGameTab()
        {
            tabGame = new TabPage("Game");

            // ---- Empty state: nothing open yet ----
            gameEmptyPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.PageBack };
            var emptyStack = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7, BackColor = Theme.PageBack };
            emptyStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            emptyStack.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            for (int i = 0; i < 5; i++) emptyStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            emptyStack.RowStyles.Add(new RowStyle(SizeType.Percent, 50));

            var emptyIcon = new Label
            {
                Text = Theme.GlyphGame,
                AutoSize = true,
                Anchor = AnchorStyles.None,
                ForeColor = Theme.Accent,
                Margin = new Padding(0, 0, 0, 8)
            };
            var iconFont = Theme.IconFont(30f);
            if (iconFont != null) emptyIcon.Font = iconFont; else emptyIcon.Visible = false;
            var emptyTitle = new Label
            {
                Text = "No game open",
                AutoSize = true,
                Anchor = AnchorStyles.None,
                Font = new Font("Segoe UI Semibold", 16f),
                ForeColor = Theme.Text,
                Margin = new Padding(0, 0, 0, 14)
            };
            var btnOpenEmpty = new FlatButton("Open a game\u2026", primary: true) { AutoSize = true, Anchor = AnchorStyles.None, MinimumSize = new Size(Dp(160), Dp(36)) };
            btnOpenEmpty.Click += async (s, e) => await OpenGameFromDialogAsync();
            var emptyHint = new Label
            {
                Text = "or drop an ISO here",
                AutoSize = true,
                Anchor = AnchorStyles.None,
                ForeColor = Theme.MutedText,
                Margin = new Padding(0, 10, 0, 4)
            };
            var lnkDisc = new LinkLabel
            {
                Text = "Read a disc drive\u2026",
                AutoSize = true,
                Anchor = AnchorStyles.None,
                LinkColor = Theme.AccentText,
                ActiveLinkColor = Theme.PrimaryPressed,
                LinkBehavior = LinkBehavior.HoverUnderline
            };
            var discMenu = new ContextMenuStrip { Renderer = new ToolStripProfessionalRenderer(new FlatMenuColors()) { RoundedEdges = false } };
            lnkDisc.LinkClicked += (s, e) =>
            {
                discMenu.Items.Clear();
                discMenu.Items.AddRange(BuildDriveMenuItems());
                discMenu.Show(lnkDisc, new Point(0, lnkDisc.Height));
            };
            emptyStack.Controls.Add(emptyIcon, 0, 1);
            emptyStack.Controls.Add(emptyTitle, 0, 2);
            emptyStack.Controls.Add(btnOpenEmpty, 0, 3);
            emptyStack.Controls.Add(emptyHint, 0, 4);
            emptyStack.Controls.Add(lnkDisc, 0, 5);
            gameEmptyPanel.Controls.Add(emptyStack);

            // ---- Loaded state ----
            gameLoadedPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.PageBack, Visible = false };

            // Header: name, Xbox 360 / Original Xbox, size and counts, Title ID and Media ID
            gameHeader = new Panel { Dock = DockStyle.Top, Height = Dp(90), BackColor = Theme.PageBack };
            lblGameName = new Label { AutoSize = false, AutoEllipsis = true, Font = new Font("Segoe UI Semibold", 16f), ForeColor = Theme.Text, UseMnemonic = false };
            pillGameKind = new PillLabel { Text = "Xbox 360" };
            lblGameDetails = new Label { AutoSize = true, ForeColor = Theme.MutedText, Font = new Font("Segoe UI", 9.5f) };
            gameIdsRow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Visible = false, BackColor = Theme.PageBack, Margin = Padding.Empty };
            lblTitleIdValue = AddIdToRow(gameIdsRow, "Title ID", "The game's ID on Xbox 360, used by mods and save tools");
            lblMediaIdValue = AddIdToRow(gameIdsRow, "Media ID", "The ID of this disc");
            gameHeader.Controls.Add(lblGameName);
            gameHeader.Controls.Add(pillGameKind);
            gameHeader.Controls.Add(lblGameDetails);
            gameHeader.Controls.Add(gameIdsRow);
            gameHeader.Layout += (s, e) => LayoutGameHeader();

            // Toolbar: the jobs people come here for
            btnExtractGame = new FlatButton("Extract whole game\u2026", primary: true) { AutoSize = true, Margin = new Padding(0, 0, 8, 0) };
            _tips.SetToolTip(btnExtractGame, "Copy all of the game's files to a folder or a USB stick");
            btnExtractGame.Click += async (s, e) =>
            {
                if (_currentArchive != null) await ExtractEntryAsync(_currentArchive.RootDirectory, _currentArchive);
            };
            btnExtractSelected = new FlatButton("Extract selected\u2026") { AutoSize = true, Enabled = false, Margin = new Padding(0, 0, 8, 0) };
            btnExtractSelected.Click += async (s, e) =>
            {
                var entry = SelectedGameEntry();
                if (entry != null && _currentArchive != null) await ExtractEntryAsync(entry, _currentArchive);
            };
            btnBurnGame = new FlatButton("Burn to DVD\u2026") { AutoSize = true, Margin = new Padding(0, 0, 8, 0) };
            _tips.SetToolTip(btnBurnGame, "Burn the whole game to a blank DVD");
            btnBurnGame.Click += async (s, e) =>
            {
                if (_currentArchive != null) await BurnEntryAsync(_currentArchive.RootDirectory, _currentArchive);
            };
            btnCloseGame = new FlatButton("Close game") { AutoSize = true, Margin = Padding.Empty };
            btnCloseGame.Click += (s, e) => CloseGame();

            // One row: the three jobs on the left, Close game on the right
            var toolbar = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = Dp(48),
                Padding = new Padding(Dp(24), 0, Dp(24), Dp(14)),
                BackColor = Theme.PageBack,
                ColumnCount = 5,
                RowCount = 1
            };
            for (int i = 0; i < 3; i++) toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            toolbar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            toolbar.Controls.Add(btnExtractGame, 0, 0);
            toolbar.Controls.Add(btnExtractSelected, 1, 0);
            toolbar.Controls.Add(btnBurnGame, 2, 0);
            toolbar.Controls.Add(btnCloseGame, 4, 0);

            var topDivider = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = Theme.Divider };

            // Tree and file list. The splitter keeps its share of the width when the window is resized.
            splitContainer = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.None, SplitterWidth = Dp(4), BackColor = Theme.PageBack };
            splitContainer.Panel1.BackColor = Theme.PageBack;
            splitContainer.Panel2.BackColor = Theme.PageBack;
            splitContainer.Panel1.Padding = new Padding(Dp(12), Dp(6), 0, 0);
            splitContainer.Resize += (s, e) => { if (!_treeWidthSet) SetTreeWidth(); };

            var fileIcons = Theme.FileIcons(Dp(20));
            treeView = new TreeView
            {
                Dock = DockStyle.Fill,
                HideSelection = false,
                BorderStyle = BorderStyle.None,
                ShowLines = false,
                FullRowSelect = true,
                HotTracking = true,
                ItemHeight = Dp(26),
                ImageList = fileIcons,
                ImageKey = "folder",
                SelectedImageKey = "folder"
            };
            Theme.UseExplorerStyle(treeView);
            var treeDivider = new Panel { Dock = DockStyle.Right, Width = 1, BackColor = Theme.Divider };

            listView = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                MultiSelect = false, // Extract works on one item
                HideSelection = false, // stays visible while the toolbar or a dialog has the focus
                BorderStyle = BorderStyle.None,
                SmallImageList = fileIcons,
                ContextMenuStrip = itemContextMenu
            };
            Theme.UseExplorerStyle(listView);
            ConfigureIsoList(listView);
            listView.Resize += (s, e) => FitNameColumn();
            listView.ColumnWidthChanged += (s, e) => { if (e.ColumnIndex != 0) FitNameColumn(); };

            splitContainer.Panel1.Controls.Add(treeView);
            splitContainer.Panel1.Controls.Add(treeDivider);
            splitContainer.Panel2.Controls.Add(listView);

            // Docking runs from the last added control: header on top, then the toolbar, a line, then the lists
            gameLoadedPanel.Controls.Add(splitContainer);
            gameLoadedPanel.Controls.Add(topDivider);
            gameLoadedPanel.Controls.Add(toolbar);
            gameLoadedPanel.Controls.Add(gameHeader);

            tabGame.Controls.Add(gameLoadedPanel);
            tabGame.Controls.Add(gameEmptyPanel);

            listView.SelectedIndexChanged += (s, e) => UpdateGameButtons();
            return tabGame;
        }

        // The Name column takes the width the other columns leave, so there is no sideways scrolling,
        private bool _fittingColumns;
        private void FitNameColumn()
        {
            if (_fittingColumns || listView.Columns.Count == 0) return;
            _fittingColumns = true;
            try
            {
                int others = 0;
                for (int i = 1; i < listView.Columns.Count; i++) others += listView.Columns[i].Width;
                // Room for the scroll bar is kept, so the columns still fit when it shows up
                // and on very wide windows it stops at 560 px so sizes stay near their names
                int w = Math.Clamp(listView.Width - others - SystemInformation.VerticalScrollBarWidth - 4, Dp(160), Dp(560));
                if (listView.Columns[0].Width != w) listView.Columns[0].Width = w;
            }
            finally { _fittingColumns = false; }
        }

        // "Title ID  4D5307E6  [Copy]" in the header; returns the value label
        private Label AddIdToRow(FlowLayoutPanel row, string name, string tip)
        {
            var caption = new Label { Text = name, AutoSize = true, ForeColor = Theme.MutedText, Font = new Font("Segoe UI", 9.5f), Margin = new Padding(row.Controls.Count == 0 ? 0 : 18, 5, 4, 0) };
            var value = new Label { Text = "", AutoSize = true, ForeColor = Theme.Text, Font = new Font("Segoe UI Semibold", 9.5f), Margin = new Padding(0, 5, 6, 0) };
            _tips.SetToolTip(caption, tip);
            var copy = new FlatButton("Copy") { AutoSize = false, Size = new Size(Dp(64), Dp(26)), Font = new Font("Segoe UI", 8.5f), Margin = new Padding(0, Dp(1), 0, 0) };
            _tips.SetToolTip(copy, "Copy " + name + " to the clipboard");
            copy.Click += async (s, e) =>
            {
                if (string.IsNullOrEmpty(value.Text)) return;
                try { Clipboard.SetText(value.Text); }
                catch (Exception) { return; } // the clipboard is busy in another app: nothing to report
                copy.Text = "Copied";
                await Task.Delay(1500);
                if (!copy.IsDisposed) copy.Text = "Copy";
            };
            row.Controls.Add(caption);
            row.Controls.Add(value);
            row.Controls.Add(copy);
            return value;
        }

        private void LayoutGameHeader()
        {
            if (_gameHeaderLayingOut) return;
            _gameHeaderLayingOut = true;
            try
            {
                int pad = Dp(24), w = gameHeader.ClientSize.Width;
                int y = Dp(16);
                int nameH = lblGameName.PreferredHeight;
                int pillW = pillGameKind.Visible ? pillGameKind.Width + Dp(12) : 0;
                int nameMax = Math.Max(Dp(80), w - 2 * pad - pillW);
                int nameW = Math.Min(TextRenderer.MeasureText(lblGameName.Text, lblGameName.Font).Width + Dp(4), nameMax);
                lblGameName.SetBounds(pad - Dp(3), y, nameW, nameH);
                pillGameKind.Location = new Point(lblGameName.Right + Dp(10), y + (nameH - pillGameKind.Height) / 2 + Dp(2));
                y += nameH + Dp(2);

                lblGameDetails.Location = new Point(pad, y + Dp(4));
                int lineH = Math.Max(lblGameDetails.Height + Dp(4), gameIdsRow.Visible ? gameIdsRow.Height : 0);
                if (gameIdsRow.Visible)
                {
                    int x = lblGameDetails.Right + Dp(24);
                    if (x + gameIdsRow.Width <= w - pad)
                        gameIdsRow.Location = new Point(x, y);
                    else
                    {
                        // Too narrow for one line: the IDs go under the size
                        y += lblGameDetails.Height + Dp(8);
                        gameIdsRow.Location = new Point(pad, y);
                        lineH = gameIdsRow.Height;
                    }
                }
                y += lineH + Dp(14);
                if (gameHeader.Height != y) gameHeader.Height = y;
            }
            finally { _gameHeaderLayingOut = false; }
        }

        // Shows the open game (or the empty page) and fills the header
        private void ShowGameLoaded(bool loaded)
        {
            if (IsDisposed) return;
            if (loaded && _currentArchive != null)
            {
                string path = _currentArchive.ImagePath;
                lblGameName.Text = GameDisplayName(path);
                _tips.SetToolTip(lblGameName, path.StartsWith(@"\\.\") ? path.Substring(4) : Path.GetFileName(path));
                pillGameKind.Text = _currentIsClassic ? "Original Xbox" : "Xbox 360";
                lblGameDetails.Text = $"{FormatBytes(_currentGameBytes)}  ·  "
                    + $"{_currentArchive.FileCount} {(_currentArchive.FileCount == 1 ? "file" : "files")}  ·  "
                    + $"{_currentArchive.DirectoryCount} {(_currentArchive.DirectoryCount == 1 ? "folder" : "folders")}";
            }
            if (loaded && _currentArchive != null)
                _tips.SetToolTip(lblGameDetails, $"The game's files take {FormatBytes(_currentGameBytes)}. The ISO file is {FormatBytes(_currentArchive.TotalImageSize)}.");
            gameIdsRow.Visible = false; // filled in once read
            lblTitleIdValue.Text = lblMediaIdValue.Text = "";
            gameLoadedPanel.Visible = loaded;
            gameEmptyPanel.Visible = !loaded;
            if (loaded)
            {
                LayoutGameHeader();
                SetTreeWidth();
            }
            UpdateGameButtons();
        }

        // Tree about 28 % of the width, never under 200 px; done once, after that the user's splitter stays
        private void SetTreeWidth()
        {
            var sc = splitContainer;
            if (!sc.Visible || sc.Width < Dp(440)) return;
            try
            {
                sc.Panel1MinSize = Dp(200);
                sc.Panel2MinSize = Dp(220);
                if (!_treeWidthSet)
                    sc.SplitterDistance = Math.Max(Dp(200), (int)(sc.Width * 0.28));
                _treeWidthSet = true;
            }
            catch (InvalidOperationException) { } // too small right now; tried again on the next resize
        }

        // What "Extract selected" works on: the item picked in the file list, otherwise the folder
        // picked in the tree (not the top folder: that is the whole game).
        private GdfxEntry? SelectedGameEntry()
        {
            if (_currentArchive == null) return null;
            if (listView.SelectedItems.Count > 0)
            {
                // A "." or ".." row is not something to extract: nothing is selected then
                if (listView.SelectedItems[0].Tag is GdfxEntry item && item.Name != "." && item.Name != "..")
                    return item;
                return null;
            }
            if (treeView.SelectedNode is { Parent: not null, Tag: GdfxEntry folder })
                return folder;
            return null;
        }

        private void UpdateGameButtons()
        {
            if (IsDisposed || btnExtractSelected == null) return;
            var entry = SelectedGameEntry();
            btnExtractSelected.Enabled = entry != null;
            _tips.SetToolTip(btnExtractSelected, entry != null ? $"Copy \"{entry.Name}\" to a folder or a USB stick" : "Pick a folder or file below first");
            btnCloseGame.Enabled = !_openingImage;
        }

        // Title ID and Media ID from default.xex (Xbox 360 only). Read in the background; if they
        // can't be read the row just stays hidden.
        private async Task ReadGameIdsAsync(GdfxArchive archive)
        {
            var xex = archive.RootDirectory.Children.FirstOrDefault(c => !c.IsDirectory && c.Name.Equals("default.xex", StringComparison.OrdinalIgnoreCase));
            if (xex == null) return;
            XexInfo info;
            try
            {
                info = await Task.Run(() =>
                {
                    // Only the header is read, not the whole file
                    using var fs = new FileStream(archive.ImagePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    return XexParser.ParseFromStream(fs, xex.AbsoluteOffset, xex.Size);
                });
            }
            catch (Exception) { return; } // e.g. a disc drive that needs aligned reads: leave the IDs out
            try
            {
                if (IsDisposed || !ReferenceEquals(_currentArchive, archive)) return; // another game was opened meanwhile
                if (info.TitleId == "00000000") return; // not found in the header
                lblTitleIdValue.Text = info.TitleId;
                lblMediaIdValue.Text = info.MediaId;
                gameIdsRow.Visible = true;
                LayoutGameHeader();
            }
            catch (Exception) { } // nobody awaits this: the IDs are only a nicety (e.g. the window just closed)
        }

        // Xbox 360 or original Xbox: decided by the game's start file, else by the original Xbox disc marker
        private static async Task<bool> IsClassicGameAsync(GdfxArchive archive)
        {
            bool Has(string name) => archive.RootDirectory.Children.Any(c => !c.IsDirectory && c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (Has("default.xex")) return false;
            if (Has("default.xbe")) return true;
            if (archive.ImagePath.StartsWith(@"\\.\")) return false; // a drive can't be checked this way
            return await Task.Run(() => IsClassicIso(archive.ImagePath));
        }

        // Drive list for File > Open disc drive and the Game page's link
        private ToolStripItem[] BuildDriveMenuItems()
        {
            var items = DriveInfo.GetDrives()
                .Where(d => d.DriveType == DriveType.CDRom)
                .Select(drive =>
                {
                    var item = new ToolStripMenuItem($"Drive {drive.Name.TrimEnd('\\')}");
                    item.Click += async (s, e) => await LoadRawDriveAsync(@"\\.\" + drive.Name.TrimEnd('\\'));
                    return (ToolStripItem)item;
                })
                .ToList();
            if (items.Count == 0) items.Add(new ToolStripMenuItem("No disc drives found") { Enabled = false });
            return items.ToArray();
        }
    }
}
