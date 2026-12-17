using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using XboxImageExtractor.Core;

namespace XboxImageExtractor.UI
{
    // My Downloads tab: archives you downloaded in your browser and added here, ready to unpack and open
    public partial class MainForm
    {
        private static readonly string[] ArchiveExtensions = { ".7z", ".zip", ".rar" };

        private TabPage tabMyDownloads;
        private DataGridView dgvDownloads;
        private ProgressBar pbExtract;
        private Label lblExtractStatus;
        private Label lblNoDownloads;
        private Button btnAddDownload;
        private Button btnRemoveDownload;
        private Button btnDeleteUnpacked;

        private static bool IsArchiveFile(string? path)
            => !string.IsNullOrEmpty(path) && ArchiveExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

        private DownloadedGameInfo? SelectedDownload
            => dgvDownloads.SelectedRows.Count > 0 ? dgvDownloads.SelectedRows[0].Tag as DownloadedGameInfo : null;

        private TabPage BuildMyDownloadsTab()
        {
            tabMyDownloads = new TabPage("My Downloads");

            dgvDownloads = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                RowHeadersVisible = false,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                ReadOnly = true,
                MultiSelect = false,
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
                Text = "Unpack and open",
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
                    var a = dgvDownloads.Rows[e.RowIndex1].Tag as DownloadedGameInfo;
                    var b = dgvDownloads.Rows[e.RowIndex2].Tag as DownloadedGameInfo;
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

            pbExtract = new ProgressBar { Dock = DockStyle.Fill, Height = 18, Visible = false };
            lblExtractStatus = new Label { Dock = DockStyle.Fill, AutoSize = true, ForeColor = SystemColors.GrayText, Text = "" };
            lblNoDownloads = new Label
            {
                Dock = DockStyle.Fill,
                Text = "Download a game in your browser, then add it here with Add file... or drag it onto this window.",
                ForeColor = SystemColors.GrayText,
                Visible = false
            };

            btnRefreshDownloads = new Button { Text = "Refresh", AutoSize = true, MinimumSize = new Size(90, 28) };
            _tips.SetToolTip(btnRefreshDownloads, "Reload the list of downloaded games (F5)");
            btnRefreshDownloads.Click += (s, e) => RefreshDownloadsList();

            btnAddDownload = new Button { Text = "Add file...", AutoSize = true, MinimumSize = new Size(90, 28) };
            _tips.SetToolTip(btnAddDownload, "Add a .7z, .zip or .rar you downloaded. You can also drag it onto this window.");
            btnAddDownload.Click += (s, e) => AddDownloadFromDialog();

            btnRemoveDownload = new Button { Text = "Remove from list", AutoSize = true, MinimumSize = new Size(90, 28), Enabled = false };
            _tips.SetToolTip(btnRemoveDownload, "Takes the file off this list. The file itself is not deleted.");
            btnRemoveDownload.Click += (s, e) => RemoveSelectedDownload();

            btnDeleteUnpacked = new Button { Text = "Delete unpacked copy", AutoSize = true, MinimumSize = new Size(90, 28), Enabled = false };
            _tips.SetToolTip(btnDeleteUnpacked, "Deletes the unpacked ISO this app made from the selected archive. The archive stays.");
            btnDeleteUnpacked.Click += async (s, e) => await DeleteUnpackedCopyAsync();

            dgvDownloads.SelectionChanged += (s, e) =>
            {
                bool has = SelectedDownload != null;
                btnRemoveDownload.Enabled = has;
                btnDeleteUnpacked.Enabled = has;
            };

            dgvDownloads.CellContentClick += async (s, e) =>
            {
                if (e.ColumnIndex < 0 || e.RowIndex < 0) return;
                if (dgvDownloads.Columns[e.ColumnIndex].Name != "colExtract") return;
                if (dgvDownloads.Rows[e.RowIndex].Tag is DownloadedGameInfo g) await UnpackAndOpenAsync(g);
            };

            tabControl.SelectedIndexChanged += (s, e) =>
            {
                if (tabControl.SelectedTab == tabMyDownloads && dgvDownloads.Rows.Count == 0)
                    btnRefreshDownloads.PerformClick();
            };

            var buttonRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true };
            buttonRow.Controls.Add(btnRefreshDownloads);
            buttonRow.Controls.Add(btnAddDownload);
            buttonRow.Controls.Add(btnRemoveDownload);
            buttonRow.Controls.Add(btnDeleteUnpacked);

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
            downloadsLayout.Controls.Add(buttonRow, 0, 0);
            downloadsLayout.Controls.Add(dgvDownloads, 0, 1);
            downloadsLayout.Controls.Add(lblNoDownloads, 0, 1);
            downloadsLayout.Controls.Add(pbExtract, 0, 2);
            downloadsLayout.Controls.Add(lblExtractStatus, 0, 3);
            tabMyDownloads.Controls.Add(downloadsLayout);
            return tabMyDownloads;
        }

        private void RefreshDownloadsList(string? selectPath = null)
        {
            dgvDownloads.Rows.Clear();
            var games = MyDownloadsManager.GetDownloadedGames();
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

            dgvDownloads.ClearSelection();
            if (selectPath != null)
                foreach (DataGridViewRow row in dgvDownloads.Rows)
                    if (row.Tag is DownloadedGameInfo g && string.Equals(g.FullPath, selectPath, StringComparison.OrdinalIgnoreCase))
                    {
                        row.Selected = true;
                        dgvDownloads.CurrentCell = row.Cells[0];
                        break;
                    }
        }

        // Puts an archive on the list (nothing is copied or changed); returns false if it can't be added
        private bool RegisterArchive(string path)
        {
            if (!IsArchiveFile(path) || !File.Exists(path))
            {
                MessageBox.Show("Pick a .7z, .zip or .rar file.", "Add File", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            MyDownloadsManager.RegisterDownload(Path.GetFullPath(path));
            RefreshDownloadsList(Path.GetFullPath(path));
            return true;
        }

        private void AddDownloadFromDialog()
        {
            if (_openingImage || _busyCount > 0 || _closeWaiting || _closeConfirmed) return;
            using var ofd = new OpenFileDialog
            {
                Title = "Add a downloaded game",
                Filter = "Game archives (*.7z;*.zip;*.rar)|*.7z;*.zip;*.rar|All files (*.*)|*.*",
                InitialDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
            };
            if (ofd.ShowDialog(this) == DialogResult.OK) RegisterArchive(ofd.FileName);
        }

        // An archive dropped on the window: add it, then offer to unpack it
        private async Task AddDroppedArchiveAsync(string path)
        {
            if (_openingImage || _busyCount > 0 || _closeWaiting || _closeConfirmed) return;
            tabControl.SelectedTab = tabMyDownloads;
            if (!RegisterArchive(path)) return;
            var row = dgvDownloads.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => r.Selected);
            if (row?.Tag is not DownloadedGameInfo g) return;
            var ask = MessageBox.Show($"'{g.FileName}' was added to My Downloads.\n\nUnpack and open now?", "Unpack and Open",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);
            if (ask == DialogResult.Yes) await UnpackAndOpenAsync(g);
        }

        private void RemoveSelectedDownload()
        {
            var g = SelectedDownload;
            if (g == null) return;
            try
            {
                MyDownloadsManager.UnregisterDownload(g.FullPath);
            }
            catch (Exception ex)
            {
                ShowError("Couldn't update the list.", ex);
                return;
            }
            RefreshDownloadsList();
            lblExtractStatus.Text = $"Removed {g.FileName} from the list. The file is still on your PC.";
        }

        // Deletes only the ISO this app unpacked for the selected archive (under Downloads\_xbox_extracted)
        private async Task DeleteUnpackedCopyAsync()
        {
            var g = SelectedDownload;
            if (g == null || _openingImage || _busyCount > 0 || _closeWaiting || _closeConfirmed) return;

            string size = string.Empty;
            try
            {
                string? iso = await Task.Run(() => MyDownloadsManager.GetUnpackedIsoPath(g.FullPath));
                // Something may have started while we looked: do nothing then
                if (IsDisposed || _openingImage || _busyCount > 0 || _closeWaiting || _closeConfirmed) return;
                if (iso == null || !File.Exists(iso))
                {
                    MessageBox.Show($"There is no unpacked copy of '{g.FileName}' to delete.", "Delete Unpacked Copy", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                size = FormatBytes(new FileInfo(iso).Length);
                var ask = MessageBox.Show(
                    $"Delete the unpacked copy of '{g.FileName}' ({size})?\n\nOnly the ISO that this app unpacked is deleted. The downloaded archive stays, and you can unpack it again.",
                    "Delete Unpacked Copy", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (ask != DialogResult.Yes) return;
                if (IsDisposed || _openingImage || _busyCount > 0 || _closeWaiting || _closeConfirmed) return; // the dialog was open a while

                MyDownloadsManager.DeleteUnpackedIso(g.FullPath);
                lblExtractStatus.Text = $"Deleted the unpacked copy ({size}).";
            }
            catch (IOException)
            {
                MessageBox.Show("The unpacked copy is in use, probably because it is open here. Close the image first (File > Close Image) and try again.",
                    "Delete Unpacked Copy", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                ShowError("Couldn't delete the unpacked copy.", ex);
            }
        }

        private async Task UnpackAndOpenAsync(DownloadedGameInfo g)
        {
            if (_openingImage || _busyCount > 0 || _closeWaiting || _closeConfirmed) return; // an ISO is being opened, or another job runs

            lblExtractStatus.Text = $"Unpacking {g.FileName}...";
            pbExtract.Value = 0;
            pbExtract.Visible = true;
            btnRefreshDownloads.Enabled = false;
            string finalStatus = "Done!";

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
                string? readyIso = null;
                bool readyClassic = false;
                _unpackCts = new CancellationTokenSource();
                var unpackToken = _unpackCts.Token;
                _unpackTask = MyDownloadsManager.ExtractAndLoadArchiveAsync(g.FullPath, progress, (isoPath, isClassic) =>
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
            catch (NoIsoInArchiveException)
            {
                finalStatus = "No ISO in this archive.";
                if (!_closeWaiting && !_closeConfirmed && !IsDisposed)
                    MessageBox.Show("This archive has no ISO in it. Digital items like DLC are copied to the console as they are.",
                        "No ISO in This Archive", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
                    lblExtractStatus.Text = finalStatus;
                    btnRefreshDownloads.Enabled = true;
                }
            }
        }
    }
}
