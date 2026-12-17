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
            layout.Controls.Add(new Label { Text = "MIT License", AutoSize = true, Margin = new Padding(3, 10, 3, 0) });

            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Size = new Size(90, 28), Location = new Point(330, 210) };
            Controls.Add(layout);
            Controls.Add(ok);
            ok.BringToFront();
            AcceptButton = ok;
            CancelButton = ok;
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
