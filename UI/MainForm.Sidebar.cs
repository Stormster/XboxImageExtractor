using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace XboxImageExtractor.UI
{
    // Left sidebar: one item per page. The pages still live in tabControl (its tab strip is hidden),
    // so everything that selects a page in code keeps working and the sidebar follows it.
    public partial class MainForm
    {
        private Panel sidebar;
        private readonly List<NavButton> _navButtons = new();

        private static string PageGlyph(string pageText) => pageText switch
        {
            "Home" => Theme.GlyphHome,
            "Game" => Theme.GlyphGame,
            "Get Games" => Theme.GlyphSearch,
            "My Downloads" => Theme.GlyphDownload,
            "Softmod USB" => Theme.GlyphUsb,
            _ => Theme.GlyphFolder
        };

        private Panel BuildSidebar()
        {
            sidebar = new Panel { Dock = DockStyle.Left, Width = Dp(200), BackColor = Theme.SidebarBack };

            // App name at the top, small, with the app's own icon
            var header = new Panel { Dock = DockStyle.Top, Height = Dp(56), BackColor = Theme.SidebarBack };
            var appIcon = new PictureBox { Size = new Size(Dp(20), Dp(20)), Location = new Point(Dp(20), Dp(18)), SizeMode = PictureBoxSizeMode.Zoom };
            try { if (Icon != null) appIcon.Image = new Icon(Icon, 32, 32).ToBitmap(); } catch (Exception) { } // only looks
            var appName = new Label
            {
                Text = "Xbox Image Extractor",
                AutoSize = true,
                Location = new Point(Dp(48), Dp(19)),
                Font = new Font("Segoe UI Semibold", 9.5f),
                ForeColor = Theme.MutedText
            };
            header.Controls.Add(appIcon);
            header.Controls.Add(appName);

            var navList = new Panel { Dock = DockStyle.Fill, BackColor = Theme.SidebarBack };
            foreach (TabPage page in tabControl.TabPages)
            {
                var nav = new NavButton(page.Text, PageGlyph(page.Text)) { Dock = DockStyle.None, Tag = page };
                nav.Click += (s, e) => tabControl.SelectedTab = page;
                _navButtons.Add(nav);
                navList.Controls.Add(nav);
            }
            navList.Layout += (s, e) =>
            {
                int y = 0;
                foreach (var nav in _navButtons)
                {
                    nav.SetBounds(0, y, navList.ClientSize.Width, nav.Height);
                    y += nav.Height + Dp(2);
                }
            };

            var divider = new Panel { Dock = DockStyle.Right, Width = 1, BackColor = Theme.Divider };

            // Docking runs from the last added control: the divider takes the full height first
            sidebar.Controls.Add(navList);
            sidebar.Controls.Add(header);
            sidebar.Controls.Add(divider);

            tabControl.SelectedIndexChanged += (s, e) => UpdateSidebarSelection();
            UpdateSidebarSelection();
            return sidebar;
        }

        private void UpdateSidebarSelection()
        {
            foreach (var nav in _navButtons) nav.Selected = ReferenceEquals(nav.Tag, tabControl.SelectedTab);
        }
    }
}
