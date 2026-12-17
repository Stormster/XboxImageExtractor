using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace XboxImageExtractor.UI
{
    // Help > About: who made the app, what this fork changes, where the code lives
    internal sealed class AboutDialog : Form
    {
        public AboutDialog()
        {
            Text = "About Xbox Image Extractor";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(440, 250);

            var layout = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(20, 16, 20, 10)
            };

            layout.Controls.Add(new Label { Text = "Xbox Image Extractor", Font = new Font("Segoe UI", 15, FontStyle.Bold), AutoSize = true });
            layout.Controls.Add(new Label { Text = "Originally created by Dromex", AutoSize = true, Margin = new Padding(3, 8, 3, 0) });
            layout.Controls.Add(new Label { Text = "This fork removes the original's usage analytics.", AutoSize = true, Margin = new Padding(3, 4, 3, 10) });
            layout.Controls.Add(MakeLink("This fork: https://github.com/Stormster/XboxImageExtractor", "https://github.com/Stormster/XboxImageExtractor"));
            layout.Controls.Add(MakeLink("Original: https://github.com/dromex1/XboxImageExtractor", "https://github.com/dromex1/XboxImageExtractor"));
            var license = new LinkLabel { Text = "MIT License (view)", AutoSize = true, Margin = new Padding(3, 10, 3, 0) };
            license.LinkArea = new LinkArea(13, 4);
            license.LinkClicked += (s, e) => ShowLicense(this);
            layout.Controls.Add(license);

            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Size = new Size(90, 28), Location = new Point(330, 210) };
            Controls.Add(layout);
            Controls.Add(ok);
            ok.BringToFront();
            AcceptButton = ok;
            CancelButton = ok;
        }

        // The license text ships inside the exe (the release is a single file), so it travels with every copy
        private static void ShowLicense(IWin32Window owner)
        {
            string text;
            try
            {
                using var stream = typeof(AboutDialog).Assembly.GetManifestResourceStream("LICENSE.txt");
                using var reader = new System.IO.StreamReader(stream!);
                text = reader.ReadToEnd().Replace("\r\n", "\n").Replace("\n", "\r\n");
            }
            catch (Exception) { text = "MIT License. See https://github.com/Stormster/XboxImageExtractor/blob/main/LICENSE"; }

            using var form = new Form
            {
                Text = "License",
                StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(560, 420),
                MinimizeBox = false,
                ShowInTaskbar = false
            };
            var box = new TextBox { Text = text, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Font = new Font("Consolas", 9) };
            box.SelectionStart = 0;
            form.Controls.Add(box);
            form.ShowDialog(owner);
        }

        private static LinkLabel MakeLink(string text, string url)
        {
            var link = new LinkLabel { Text = text, AutoSize = true, Margin = new Padding(3, 2, 3, 2) };
            // Only the part after the label is the link
            int start = text.IndexOf("https://", StringComparison.Ordinal);
            link.LinkArea = new LinkArea(start, text.Length - start);
            link.LinkClicked += (s, e) =>
            {
                try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
                catch (Exception) { } // no browser: nothing useful to do
            };
            return link;
        }
    }
}
