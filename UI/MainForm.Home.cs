using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace XboxImageExtractor.UI
{
    // Home page: four tasks, a drop area and the recently opened games
    public partial class MainForm
    {
        private const int MaxRecentFiles = 8;

        private TabPage tabHome;
        private BufferedPanel homeScroll;
        private Label lblHomeTitle;
        private TaskCard[] _homeCards = Array.Empty<TaskCard>();
        private DropZone homeDropZone;
        private Label lblRecentTitle;
        private LinkLabel lnkClearRecent;
        private Label lblNoRecent;
        private readonly List<ListRow> _recentRows = new();
        private bool _homeLayingOut;

        private TabPage BuildHomeTab()
        {
            tabHome = new TabPage("Home");
            homeScroll = new BufferedPanel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.HomeBack };

            lblHomeTitle = new Label
            {
                Text = "What do you want to do?",
                AutoSize = true,
                Font = new Font("Segoe UI Semibold", 18f),
                ForeColor = Theme.Text
            };

            var open = new TaskCard("Open a game", "An Xbox or Xbox 360 ISO file", Theme.GlyphOpen);
            open.Click += async (s, e) => await OpenGameFromDialogAsync();
            var get = new TaskCard("Get games", "Find games on Vimm's Lair", Theme.GlyphSearch);
            get.Click += (s, e) => tabControl.SelectedTab = tabGetGames;
            var softmod = new TaskCard("Make a softmod USB", "Set up a USB stick for an Xbox 360", Theme.GlyphUsb);
            softmod.Click += (s, e) => tabControl.SelectedTab = tabSoftmod;
            var burn = new TaskCard("Burn a game to DVD", "Pick an ISO and burn the whole game", Theme.GlyphDisc);
            burn.Click += async (s, e) => await BurnGameFromDialogAsync();
            _homeCards = new[] { open, get, softmod, burn };

            homeDropZone = new DropZone("Drop an .iso, .7z, .zip or .rar here") { Font = new Font("Segoe UI", 10f) };
            _tips.SetToolTip(homeDropZone, "Or click to pick an ISO");
            homeDropZone.Click += async (s, e) => await OpenGameFromDialogAsync();
            // Light up while a file this app can take is dragged over it
            homeDropZone.DragEnter += (s, e) => homeDropZone.Active = DroppedIso(e) != null || DroppedArchive(e) != null;
            homeDropZone.DragLeave += (s, e) => homeDropZone.Active = false;
            homeDropZone.DragDrop += (s, e) => homeDropZone.Active = false;

            lblRecentTitle = new Label { Text = "Recent", AutoSize = true, Font = new Font("Segoe UI Semibold", 11f), ForeColor = Theme.Text };
            lnkClearRecent = new LinkLabel
            {
                Text = "Clear",
                AutoSize = true,
                LinkColor = Theme.AccentText,
                ActiveLinkColor = Theme.PrimaryPressed,
                LinkBehavior = LinkBehavior.HoverUnderline
            };
            _tips.SetToolTip(lnkClearRecent, "Empties this list. No files are deleted.");
            lnkClearRecent.LinkClicked += (s, e) =>
            {
                _settings.RecentFiles.Clear();
                RefreshRecentList();
            };
            // Hidden until the first check of the Recent files is done, so it doesn't flash up
            lblNoRecent = new Label { Text = "Games you open will show up here.", AutoSize = true, ForeColor = Theme.MutedText, Visible = false };

            homeScroll.Controls.Add(lblHomeTitle);
            homeScroll.Controls.AddRange(_homeCards);
            homeScroll.Controls.Add(homeDropZone);
            homeScroll.Controls.Add(lblRecentTitle);
            lnkClearRecent.Visible = false;
            homeScroll.Controls.Add(lnkClearRecent);
            homeScroll.Controls.Add(lblNoRecent);
            homeScroll.Resize += (s, e) => LayoutHome();
            tabHome.Controls.Add(homeScroll);

            tabControl.SelectedIndexChanged += (s, e) => { if (tabControl.SelectedTab == tabHome) RefreshRecentList(); };
            RefreshRecentList();
            return tabHome;
        }

        private int Dp(int px) => (int)Math.Round(px * DeviceDpi / 96.0);

        // Places everything by hand so the page fits any window: four cards in a row when wide,
        // two by two, or one per row when narrow. The page scrolls if it is taller than the window.
        private void LayoutHome(bool relayout = false)
        {
            if (_homeLayingOut || homeScroll.ClientSize.Width <= 0) return;
            _homeLayingOut = true;
            try
            {
                int pad = Dp(32), gap = Dp(12);
                int avail = Math.Max(Dp(200), homeScroll.ClientSize.Width - 2 * pad);
                int cols = avail >= 4 * Dp(260) + 3 * gap ? 4 : avail >= 2 * Dp(230) + gap ? 2 : 1;
                int cardW = Math.Min(Dp(340), (avail - (cols - 1) * gap) / cols);
                int cardH = homeScroll.ClientSize.Height >= Dp(560) ? Dp(110) : Dp(96);
                int rowW = cols * cardW + (cols - 1) * gap; // everything below lines up with the cards
                var origin = homeScroll.AutoScrollPosition; // negative while scrolled
                int x0 = pad + origin.X;
                int y = Dp(26) + origin.Y;

                lblHomeTitle.Location = new Point(x0 - Dp(2), y);
                y += lblHomeTitle.Height + Dp(16);

                for (int i = 0; i < _homeCards.Length; i++)
                {
                    int r = i / cols, c = i % cols;
                    _homeCards[i].SetBounds(x0 + c * (cardW + gap), y + r * (cardH + gap), cardW, cardH);
                }
                int rows = (_homeCards.Length + cols - 1) / cols;
                y += rows * cardH + (rows - 1) * gap + Dp(16);

                homeDropZone.SetBounds(x0, y, rowW, Dp(64));
                y += homeDropZone.Height + Dp(28);

                lblRecentTitle.Location = new Point(x0, y);
                lnkClearRecent.Location = new Point(x0 + rowW - lnkClearRecent.Width, y + (lblRecentTitle.Height - lnkClearRecent.Height) / 2 + 1);
                y += lblRecentTitle.Height + Dp(6);

                lblNoRecent.Location = new Point(x0, y + Dp(4));
                foreach (var row in _recentRows)
                {
                    row.SetBounds(x0 - Dp(4), y, rowW + Dp(8), Dp(36));
                    y += row.Height;
                }
                if (_recentRows.Count == 0) y += lblNoRecent.Height + Dp(4);

                // Scroll height = everything plus room under the last row. If that adds or removes the
                // scroll bar, the width changed: lay out once more for the new width.
                int width = homeScroll.ClientSize.Width;
                homeScroll.AutoScrollMinSize = new Size(0, y - origin.Y + Dp(24));
                if (homeScroll.ClientSize.Width != width && !relayout)
                {
                    _homeLayingOut = false;
                    LayoutHome(relayout: true);
                }
            }
            finally { _homeLayingOut = false; }
        }

        // Shows the recent games that still exist. Missing ones are only hidden, so a game on an
        // unplugged drive comes back when the drive does. The checks run in the background: a slow
        // network drive must not freeze the window. Only the newest refresh fills the list.
        private int _recentRefresh;
        private void RefreshRecentList() => _ = RefreshRecentListAsync();

        private async Task RefreshRecentListAsync()
        {
            if (IsDisposed) return;
            int refresh = ++_recentRefresh;
            var candidates = _settings.RecentFiles.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
            List<string> existing;
            try
            {
                existing = await Task.Run(() => candidates.Where(File.Exists).Take(MaxRecentFiles).ToList());
            }
            catch (Exception) { return; } // nothing worth an error box
            try
            {
                if (IsDisposed || refresh != _recentRefresh) return; // a newer refresh is on its way

                homeScroll.SuspendLayout();
                foreach (var old in _recentRows)
                {
                    _tips.SetToolTip(old, null);
                    homeScroll.Controls.Remove(old);
                    old.Dispose();
                }
                _recentRows.Clear();

                foreach (string path in existing)
                {
                    var row = new ListRow(GameDisplayName(path), Path.GetDirectoryName(path) ?? "");
                    _tips.SetToolTip(row, path);
                    string target = path;
                    row.Click += async (s, e) => await OpenIsoFileAsync(target);
                    _recentRows.Add(row);
                    homeScroll.Controls.Add(row); // EnableFileDrop picks it up through ControlAdded
                }
                lblNoRecent.Visible = _recentRows.Count == 0;
                lnkClearRecent.Visible = _recentRows.Count > 0;
                homeScroll.ResumeLayout();
                LayoutHome();
            }
            catch (Exception) { } // nobody awaits this: a failed refresh just leaves the old list
        }

        // Called after an ISO file opened: puts it at the top of Recent
        private void AddRecentFile(string path)
        {
            if (string.IsNullOrEmpty(path) || path.StartsWith(@"\\.\")) return; // disc drives aren't files
            string full;
            try { full = Path.GetFullPath(path); } catch (Exception) { return; }
            _settings.RecentFiles.RemoveAll(p => string.Equals(p, full, StringComparison.OrdinalIgnoreCase));
            _settings.RecentFiles.Insert(0, full);
            if (_settings.RecentFiles.Count > MaxRecentFiles)
                _settings.RecentFiles.RemoveRange(MaxRecentFiles, _settings.RecentFiles.Count - MaxRecentFiles);
            if (tabControl.SelectedTab == tabHome) RefreshRecentList();
        }

        // "Halo 3 (World) (En,Ja,Fr).iso" -> "Halo 3". A "(Disc 2)" tag stays so two discs can be told apart.
        private static string GameDisplayName(string path)
        {
            if (path.StartsWith(@"\\.\")) return "Disc in drive " + path.Substring(4);
            string name = Path.GetFileNameWithoutExtension(path);
            string clean = System.Text.RegularExpressions.Regex.Replace(name,
                @"\s*(\((?!\s*(?:disc|disk|cd)\s*\d)[^)]*\)|\[[^\]]*\])", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
            return clean.Length > 0 ? clean : name;
        }

        // File > Open game, the Home card and the drop area: pick an ISO and open it
        private async Task<bool> OpenGameFromDialogAsync()
        {
            if (_openingImage || _busyCount > 0 || _closeWaiting || _closeConfirmed) return false;
            using var ofd = new OpenFileDialog
            {
                Title = "Open a game",
                Filter = "Xbox and Xbox 360 games (*.iso)|*.iso|All files (*.*)|*.*",
                InitialDirectory = ExistingDir(_settings.LastOpenFolder)
            };
            if (ofd.ShowDialog(this) != DialogResult.OK) return false;
            RememberOpenFolder(ofd.FileName);
            return await OpenIsoFileAsync(ofd.FileName);
        }

        // Home card: pick an ISO, open it, then burn the whole game with the usual checks
        private async Task BurnGameFromDialogAsync()
        {
            if (!await OpenGameFromDialogAsync()) return;
            var archive = CurrentArchiveForBurn();
            if (archive != null) await BurnEntryAsync(archive.RootDirectory, archive);
        }
    }
}
