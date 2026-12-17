using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace XboxImageExtractor.UI
{
    // Colours, fonts and small helpers for the Windows 10/11 look
    internal static class Theme
    {
        public static readonly Color Accent = Color.FromArgb(0x2E, 0xA0, 0x43);        // the app icon's green
        public static readonly Color AccentTint = Color.FromArgb(0xE6, 0xF4, 0xEA);    // light green backgrounds
        public static readonly Color AccentText = Color.FromArgb(0x1A, 0x7F, 0x37);    // green text on white
        public static readonly Color PrimaryBack = Color.FromArgb(0x1F, 0x88, 0x3D);   // green button (white text stays readable)
        public static readonly Color PrimaryHover = Color.FromArgb(0x1A, 0x7F, 0x37);
        public static readonly Color PrimaryPressed = Color.FromArgb(0x15, 0x6B, 0x2E);

        public static readonly Color SidebarBack = Color.FromArgb(0xF3, 0xF3, 0xF3);
        public static readonly Color SidebarHover = Color.FromArgb(0xEA, 0xEA, 0xEA);
        public static readonly Color SidebarSelected = Color.FromArgb(0xE3, 0xE3, 0xE3);
        public static readonly Color Divider = Color.FromArgb(0xE0, 0xE0, 0xE0);

        public static readonly Color PageBack = Color.White;
        public static readonly Color HomeBack = Color.FromArgb(0xF9, 0xF9, 0xF9);
        public static readonly Color CardBorder = Color.FromArgb(0xE3, 0xE3, 0xE3);
        public static readonly Color CardHoverBorder = Color.FromArgb(0x9C, 0xD3, 0xAB);
        public static readonly Color CardHoverBack = Color.FromArgb(0xF6, 0xFB, 0xF7);

        public static readonly Color Text = Color.FromArgb(0x1B, 0x1B, 0x1B);
        public static readonly Color MutedText = Color.FromArgb(0x5F, 0x5F, 0x5F);
        public static readonly Color DisabledText = Color.FromArgb(0xA0, 0xA0, 0xA0);
        public static readonly Color ButtonBorder = Color.FromArgb(0xD1, 0xD1, 0xD1);
        public static readonly Color ButtonHover = Color.FromArgb(0xF5, 0xF5, 0xF5);
        public static readonly Color ButtonPressed = Color.FromArgb(0xEB, 0xEB, 0xEB);

        private static string? _iconFamily;
        private static bool _iconChecked;

        // Windows' own symbol font (Segoe Fluent Icons on 11, Segoe MDL2 Assets on 10); null if neither is installed
        public static Font? IconFont(float size)
        {
            if (!_iconChecked)
            {
                _iconChecked = true;
                foreach (var name in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
                {
                    try
                    {
                        using var probe = new Font(name, 10f);
                        if (string.Equals(probe.Name, name, StringComparison.OrdinalIgnoreCase)) { _iconFamily = name; break; }
                    }
                    catch (ArgumentException) { }
                }
            }
            return _iconFamily == null ? null : new Font(_iconFamily, size);
        }

        // Symbol codes, the same in both fonts
        public const string GlyphHome = "";
        public const string GlyphGame = "";
        public const string GlyphSearch = "";
        public const string GlyphDownload = "";
        public const string GlyphUsb = "";
        public const string GlyphFolder = "";
        public const string GlyphFile = "";
        public const string GlyphOpen = "";   // folder opening
        public const string GlyphDisc = "";
        public const string GlyphUpload = "";

        public static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { path.AddRectangle(r); return path; }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string? pszSubIdList);

        // File Explorer's style for trees and lists: arrows instead of +/- boxes, soft selection
        public static void UseExplorerStyle(Control c)
        {
            void Apply()
            {
                try { SetWindowTheme(c.Handle, "Explorer", null); } catch (Exception) { } // only looks
            }
            if (c.IsHandleCreated) Apply();
            c.HandleCreated += (s, e) => Apply();
        }

        // Small images (folder, file) drawn from the symbol font, for the tree and the file list
        public static ImageList? FileIcons(int size)
        {
            using var font = IconFont(size * 0.62f);
            if (font == null) return null;
            var list = new ImageList { ImageSize = new Size(size, size), ColorDepth = ColorDepth.Depth32Bit };
            list.Images.Add("folder", Glyph(font, GlyphFolder, Color.FromArgb(0xC8, 0x9B, 0x2A), size));
            list.Images.Add("file", Glyph(font, GlyphFile, Color.FromArgb(0x70, 0x70, 0x70), size));
            return list;
        }

        private static Bitmap Glyph(Font font, string glyph, Color color, int size)
        {
            var bmp = new Bitmap(size, size);
            using var g = Graphics.FromImage(bmp);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using var brush = new SolidBrush(color);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(glyph, font, brush, new RectangleF(0, 1, size, size), sf);
            return bmp;
        }
    }

    // A TabControl without its tab strip: the sidebar picks the page
    internal sealed class PageHost : TabControl
    {
        private const int TCM_ADJUSTRECT = 0x1328;

        public PageHost()
        {
            // The pages cover the whole control, so skipping the background erase only cuts flicker
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        }

        protected override void WndProc(ref Message m)
        {
            // Report the whole control as the page area, so no tabs or border are drawn
            if (m.Msg == TCM_ADJUSTRECT && !DesignMode)
            {
                m.Result = (IntPtr)1;
                return;
            }
            base.WndProc(ref m);
        }
    }

    // A panel drawn through a back buffer, so scrolling and resizing don't flicker
    internal sealed class BufferedPanel : Panel
    {
        public BufferedPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
        }
    }

    // Base for the owner-drawn buttons: tracks hover and press, no dotted focus box
    internal abstract class PaintedButton : Button
    {
        protected bool Hover { get; private set; }
        protected bool Pressed { get; private set; }

        protected PaintedButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseMnemonic = false;
            Cursor = Cursors.Hand;
        }

        protected override bool ShowFocusCues => false;

        protected override void OnMouseEnter(EventArgs e) { Hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { Hover = false; Pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { Pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { Pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { if (!Enabled) { Hover = false; Pressed = false; } Invalidate(); base.OnEnabledChanged(e); }

        protected Color ParentBack => Parent?.BackColor ?? SystemColors.Control;

        protected int Dp(int px) => (int)Math.Round(px * DeviceDpi / 96.0);
    }

    // Sidebar item: full width, green bar on the left when selected
    internal sealed class NavButton : PaintedButton
    {
        private bool _selected;
        private readonly string _glyph;
        private Font? _iconFont;
        private Font? _boldFont;

        public NavButton(string text, string glyph)
        {
            Text = text;
            _glyph = glyph;
            Font = new Font("Segoe UI", 10f);
            Dock = DockStyle.Top;
            Height = Dp(40);
            TabStop = true;
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Selected
        {
            get => _selected;
            set { if (_selected != value) { _selected = value; Invalidate(); } }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color back = Selected ? Theme.SidebarSelected
                : Enabled && Pressed ? Theme.SidebarSelected
                : Enabled && Hover ? Theme.SidebarHover
                : ParentBack;
            g.Clear(back);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            if (Selected)
            {
                int barH = Height - Dp(18);
                using var bar = Theme.RoundedRect(new RectangleF(Dp(4), (Height - barH) / 2f, Dp(4), barH), Dp(2));
                using var brush = new SolidBrush(Enabled ? Theme.Accent : Theme.DisabledText);
                g.FillPath(brush, bar);
            }

            Color fore = Enabled ? Theme.Text : Theme.DisabledText;
            int x = Dp(20);
            _iconFont ??= Theme.IconFont(12f);
            if (_iconFont != null)
            {
                var iconRect = new Rectangle(x, 0, Dp(20), Height);
                TextRenderer.DrawText(g, _glyph, _iconFont, iconRect, Selected && Enabled ? Theme.AccentText : fore,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                x += Dp(32);
            }
            _boldFont ??= new Font("Segoe UI Semibold", Font.Size);
            TextRenderer.DrawText(g, Text, Selected ? _boldFont : Font, new Rectangle(x, 0, Width - x - Dp(8), Height), fore,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _iconFont?.Dispose(); _boldFont?.Dispose(); }
            base.Dispose(disposing);
        }
    }

    // Rounded, flat button. Primary = green with white text; otherwise white with a thin border.
    internal sealed class FlatButton : PaintedButton
    {
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Primary { get; set; }
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public int Radius { get; set; } = 4;

        public FlatButton(string text, bool primary = false)
        {
            Text = text;
            Primary = primary;
            Height = Dp(32);
            Padding = new Padding(Dp(14), 0, Dp(14), 0);
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            var text = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            return new Size(text.Width + Padding.Horizontal + Dp(4), Math.Max(Height, text.Height + Dp(10)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(ParentBack);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color back, border, fore;
            if (!Enabled)
            {
                back = Primary ? Color.FromArgb(0xE4, 0xE4, 0xE4) : Color.FromArgb(0xFA, 0xFA, 0xFA);
                border = Primary ? back : Color.FromArgb(0xE5, 0xE5, 0xE5);
                fore = Theme.DisabledText;
            }
            else if (Primary)
            {
                back = Pressed ? Theme.PrimaryPressed : Hover ? Theme.PrimaryHover : Theme.PrimaryBack;
                border = back;
                fore = Color.White;
            }
            else
            {
                back = Pressed ? Theme.ButtonPressed : Hover ? Theme.ButtonHover : Color.White;
                border = Theme.ButtonBorder;
                fore = Theme.Text;
            }

            var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = Theme.RoundedRect(rect, Dp(Radius)))
            using (var brush = new SolidBrush(back))
            using (var pen = new Pen(border))
            {
                g.FillPath(brush, path);
                g.DrawPath(pen, path);
            }
            if (Focused && Enabled && !Primary)
            {
                // Keyboard focus: a green outline instead of the old dotted box
                using var focusPath = Theme.RoundedRect(new RectangleF(1.5f, 1.5f, Width - 3.5f, Height - 3.5f), Dp(Radius));
                using var focusPen = new Pen(Theme.Accent);
                g.DrawPath(focusPen, focusPath);
            }
            TextRenderer.DrawText(g, Text, Font, new Rectangle(Padding.Left / 2, 0, Width - Padding.Left, Height), fore, back,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }
    }

    // Home page task: white card with a symbol, a bold title and one muted line
    internal sealed class TaskCard : PaintedButton
    {
        public string Title { get; }
        public string Description { get; }
        private readonly string _glyph;
        private Font? _iconFont;
        private readonly Font _titleFont = new Font("Segoe UI Semibold", 11f);
        private readonly Font _descFont = new Font("Segoe UI", 9f);

        public TaskCard(string title, string description, string glyph)
        {
            Title = title;
            Description = description;
            Text = title; // for screen readers
            AccessibleDescription = description;
            _glyph = glyph;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(ParentBack);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool hot = Enabled && (Hover || Focused);
            Color back = !Enabled ? Color.FromArgb(0xFA, 0xFA, 0xFA) : Pressed ? Theme.AccentTint : hot ? Theme.CardHoverBack : Color.White;
            Color border = hot ? Theme.CardHoverBorder : Theme.CardBorder;

            using (var path = Theme.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Dp(6)))
            using (var brush = new SolidBrush(back))
            using (var pen = new Pen(border))
            {
                g.FillPath(brush, path);
                g.DrawPath(pen, path);
            }

            int pad = Dp(18);
            int x = pad;
            _iconFont ??= Theme.IconFont(16f);
            if (_iconFont != null)
            {
                int box = Dp(44);
                var boxRect = new Rectangle(pad, (Height - box) / 2, box, box);
                using (var tile = Theme.RoundedRect(boxRect, Dp(8)))
                using (var tileBrush = new SolidBrush(Enabled ? Theme.AccentTint : Color.FromArgb(0xF0, 0xF0, 0xF0)))
                    g.FillPath(tileBrush, tile);
                TextRenderer.DrawText(g, _glyph, _iconFont, boxRect, Enabled ? Theme.AccentText : Theme.DisabledText, Enabled ? Theme.AccentTint : Color.FromArgb(0xF0, 0xF0, 0xF0),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                x = pad + box + Dp(16);
            }

            int textW = Math.Max(10, Width - x - pad);
            var flags = TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            var titleSize = TextRenderer.MeasureText(g, Title, _titleFont, new Size(textW, int.MaxValue), flags);
            var descSize = TextRenderer.MeasureText(g, Description, _descFont, new Size(textW, int.MaxValue), flags);
            int gap = Dp(4);
            int top = Math.Max(Dp(8), (Height - titleSize.Height - gap - descSize.Height) / 2);
            TextRenderer.DrawText(g, Title, _titleFont, new Rectangle(x, top, textW, titleSize.Height), Enabled ? Theme.Text : Theme.DisabledText, back, flags);
            TextRenderer.DrawText(g, Description, _descFont, new Rectangle(x, top + titleSize.Height + gap, textW, Math.Min(descSize.Height, Height - top - titleSize.Height - gap - Dp(6))),
                Enabled ? Theme.MutedText : Theme.DisabledText, back, flags);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _iconFont?.Dispose(); _titleFont.Dispose(); _descFont.Dispose(); }
            base.Dispose(disposing);
        }
    }

    // Dashed area that invites a drop; turns green while a usable file is dragged over it
    internal sealed class DropZone : Control
    {
        private bool _active;
        private Font? _iconFont;

        public DropZone(string text)
        {
            Text = text;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Active
        {
            get => _active;
            set { if (_active != value) { _active = value; Invalidate(); } }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color parent = Parent?.BackColor ?? SystemColors.Control;
            Color back = Active ? Theme.AccentTint : parent;
            g.Clear(parent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float dp = DeviceDpi / 96f;
            using (var path = Theme.RoundedRect(new RectangleF(1, 1, Width - 3, Height - 3), 8 * dp))
            using (var brush = new SolidBrush(back))
            using (var pen = new Pen(Active ? Theme.Accent : Color.FromArgb(0xB4, 0xB4, 0xB4), Math.Max(1f, dp)) { DashStyle = DashStyle.Dash })
            {
                g.FillPath(brush, path);
                g.DrawPath(pen, path);
            }
            Color fore = !Enabled ? Theme.DisabledText : Active ? Theme.AccentText : Theme.MutedText;
            _iconFont ??= Theme.IconFont(14f);
            var textSize = TextRenderer.MeasureText(g, Text, Font);
            int iconW = _iconFont != null ? (int)(28 * dp) : 0;
            int x = (Width - textSize.Width - iconW) / 2;
            if (_iconFont != null)
                TextRenderer.DrawText(g, Theme.GlyphUpload, _iconFont, new Rectangle(x, 0, iconW, Height), fore, back,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(x + iconW, 0, Width - x - iconW, Height), fore, back,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _iconFont?.Dispose();
            base.Dispose(disposing);
        }
    }

    // One line in a list of links (Recent games): a title and a muted detail, highlighted on hover
    internal sealed class ListRow : PaintedButton
    {
        public string Title { get; }
        public string Detail { get; }
        private readonly Font _titleFont = new Font("Segoe UI", 9.5f);
        private Font? _iconFont;

        public ListRow(string title, string detail)
        {
            Title = title;
            Detail = detail;
            Text = title;
            AccessibleDescription = detail;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(ParentBack);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color back = ParentBack;
            if (Enabled && (Hover || Focused))
            {
                back = Pressed ? Theme.ButtonPressed : Color.FromArgb(0xEE, 0xEE, 0xEE);
                using var path = Theme.RoundedRect(new RectangleF(0, 0, Width - 1, Height - 1), Dp(4));
                using var brush = new SolidBrush(back);
                g.FillPath(brush, path);
            }
            int x = Dp(10);
            _iconFont ??= Theme.IconFont(11f);
            if (_iconFont != null)
            {
                TextRenderer.DrawText(g, Theme.GlyphDisc, _iconFont, new Rectangle(x, 0, Dp(20), Height), Enabled ? Theme.MutedText : Theme.DisabledText, back,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                x += Dp(30);
            }
            var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            int titleW = Math.Min(TextRenderer.MeasureText(g, Title, _titleFont, Size.Empty, flags).Width, (int)((Width - x) * 0.6));
            TextRenderer.DrawText(g, Title, _titleFont, new Rectangle(x, 0, titleW, Height), Enabled ? Theme.Text : Theme.DisabledText, back, flags | TextFormatFlags.EndEllipsis);
            int dx = x + titleW + Dp(12);
            if (dx < Width - Dp(40))
                TextRenderer.DrawText(g, Detail, Font, new Rectangle(dx, 0, Width - dx - Dp(10), Height), Enabled ? Theme.MutedText : Theme.DisabledText, back,
                    flags | TextFormatFlags.PathEllipsis);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _titleFont.Dispose(); _iconFont?.Dispose(); }
            base.Dispose(disposing);
        }
    }

    // Small rounded label, e.g. "Xbox 360"
    internal sealed class PillLabel : Control
    {
        public PillLabel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = new Font("Segoe UI Semibold", 8.5f);
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            var t = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            float dp = DeviceDpi / 96f;
            return new Size(t.Width + (int)(20 * dp), t.Height + (int)(8 * dp));
        }

        protected override void OnTextChanged(EventArgs e) { Size = GetPreferredSize(Size.Empty); Invalidate(); base.OnTextChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Color.White);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Theme.RoundedRect(new RectangleF(0, 0, Width - 1, Height - 1), (Height - 1) / 2f))
            using (var brush = new SolidBrush(Theme.AccentTint))
                g.FillPath(brush, path);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Enabled ? Theme.AccentText : Theme.DisabledText, Theme.AccentTint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
    }

    // Flat colours for the menu bar, its menus and the status bar
    internal sealed class FlatMenuColors : ProfessionalColorTable
    {
        private static readonly Color Back = Color.White;
        private static readonly Color Hot = Color.FromArgb(0xEB, 0xEB, 0xEB);

        public FlatMenuColors() { UseSystemColors = false; }

        public override Color MenuStripGradientBegin => Back;
        public override Color MenuStripGradientEnd => Back;
        public override Color MenuItemSelected => Hot;
        public override Color MenuItemBorder => Hot;
        public override Color MenuItemSelectedGradientBegin => Hot;
        public override Color MenuItemSelectedGradientEnd => Hot;
        public override Color MenuItemPressedGradientBegin => Hot;
        public override Color MenuItemPressedGradientMiddle => Hot;
        public override Color MenuItemPressedGradientEnd => Hot;
        public override Color MenuBorder => Color.FromArgb(0xD5, 0xD5, 0xD5);
        public override Color ToolStripDropDownBackground => Back;
        public override Color ImageMarginGradientBegin => Back;
        public override Color ImageMarginGradientMiddle => Back;
        public override Color ImageMarginGradientEnd => Back;
        public override Color SeparatorDark => Theme.Divider;
        public override Color SeparatorLight => Back;
        public override Color StatusStripGradientBegin => Theme.SidebarBack;
        public override Color StatusStripGradientEnd => Theme.SidebarBack;
        public override Color ButtonSelectedHighlight => Hot;
        public override Color ButtonSelectedGradientBegin => Hot;
        public override Color ButtonSelectedGradientEnd => Hot;
        public override Color ButtonSelectedBorder => Theme.ButtonBorder;
        public override Color ButtonPressedGradientBegin => Theme.ButtonPressed;
        public override Color ButtonPressedGradientEnd => Theme.ButtonPressed;
        public override Color ButtonPressedBorder => Theme.ButtonBorder;
        public override Color ToolStripBorder => Back;
    }
}
