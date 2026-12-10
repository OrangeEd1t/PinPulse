using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PinPulse
{
    // A shared popup removes native popup borders and scroll arrows from every selector.
    internal sealed class SettingsComboPopup : ToolStripDropDown
    {
        private readonly SettingsComboBox combo;
        private readonly PopupSurface surface;
        private readonly ToolStripControlHost host;
        private Control menuAnchor;
        private Action<int> chooseMenuItem;

        internal static SettingsComboPopup ShowChoices(Control owner, IList<string> choices, Action<int> choose)
        {
            if (choices.Count == 0) return null;
            SettingsComboBox model = new SettingsComboBox { Visible = false, Font = owner.Font, DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (string choice in choices) model.Items.Add(choice);
            SettingsComboPopup menu = new SettingsComboPopup(model);
            menu.menuAnchor = owner; menu.chooseMenuItem = choose;
            Form form = owner.FindForm();
            menu.Closed += delegate
            {
                if (form != null && !form.IsDisposed && form.IsHandleCreated)
                    form.BeginInvoke((Action)delegate { if (!menu.IsDisposed) menu.Dispose(); });
                else menu.Dispose();
            };
            menu.Open();
            return menu;
        }

        internal SettingsComboPopup(SettingsComboBox owner)
        {
            combo = owner;
            AutoSize = false; Padding = Padding.Empty; Margin = Padding.Empty;
            BackColor = SettingsTheme.Surface; DropShadowEnabled = true;
            surface = new PopupSurface(owner, Commit, Cancel);
            host = new ToolStripControlHost(surface) { AutoSize = false, Margin = Padding.Empty, Padding = Padding.Empty };
            Items.Add(host);
        }

        internal void Open()
        {
            Control anchor = menuAnchor ?? (combo.Parent is SettingsField ? combo.Parent : combo);
            Rectangle bounds = anchor.RectangleToScreen(anchor.ClientRectangle);
            Rectangle screen = Screen.FromControl(anchor).WorkingArea;
            float scale;
            using (Graphics g = anchor.CreateGraphics()) scale = Math.Max(g.DpiX / 96F, combo.Font.Size / 9F);
            int gap = (int)(5 * scale), padding = (int)(12 * scale), row = (int)(32 * scale);
            int textWidth = 0;
            using (Graphics g = anchor.CreateGraphics())
                foreach (object item in combo.Items)
                    textWidth = Math.Max(textWidth, TextRenderer.MeasureText(g, combo.GetItemText(item), combo.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width);
            int menuWidth = Math.Min((int)(320 * scale), textWidth + (int)((combo.Items.Count > combo.MaxDropDownItems ? 76 : 60) * scale));
            int width = Math.Min(screen.Width, Math.Max(menuWidth, Math.Max(bounds.Width, combo.DropDownWidth)));
            int rows = Math.Min(combo.Items.Count, Math.Max(1, combo.MaxDropDownItems));
            int height = row * rows + padding;
            int below = screen.Bottom - bounds.Bottom - gap, above = bounds.Top - screen.Top - gap;
            bool up = below < height && above > below;
            height = Math.Min(height, Math.Max(row + padding, up ? above : below));
            Font = combo.Font; surface.Font = combo.Font;
            surface.Configure(new Size(width, height), scale, row);
            host.Size = surface.Size; Size = surface.Size;
            using (GraphicsPath path = DisplayEditorSurface.Round(new RectangleF(0, 0, width, height), SettingsTheme.ControlRadius * scale))
            {
                Region previous = Region; Region = new Region(path); if (previous != null) previous.Dispose();
            }
            int left = Math.Max(screen.Left, Math.Min(screen.Right - width, bounds.Left));
            Show(new Point(left, up ? bounds.Top - gap - height : bounds.Bottom + gap));
            surface.FocusList();
        }

        private void Commit()
        {
            if (chooseMenuItem != null)
            {
                int index = surface.SelectedIndex;
                Close(ToolStripDropDownCloseReason.ItemClicked);
                if (index >= 0) chooseMenuItem(index);
                return;
            }
            if (surface.SelectedIndex >= 0) combo.CommitPopupSelection(surface.SelectedIndex);
            Close(ToolStripDropDownCloseReason.ItemClicked);
        }
        private void Cancel() { Close(ToolStripDropDownCloseReason.Keyboard); }
        protected override bool ProcessCmdKey(ref Message m, Keys keyData)
        {
            if (surface.HandleKey(keyData)) return true;
            return base.ProcessCmdKey(ref m, keyData);
        }
        protected override void OnClosed(ToolStripDropDownClosedEventArgs e)
        {
            base.OnClosed(e);
            if (menuAnchor != null)
            {
                if (e.CloseReason == ToolStripDropDownCloseReason.Keyboard && !menuAnchor.IsDisposed) menuAnchor.Focus();
                return;
            }
            if (combo.Closing || combo.IsDisposed || combo.Disposing) return;
            combo.PopupClosed();
            if (e.CloseReason == ToolStripDropDownCloseReason.Keyboard || e.CloseReason == ToolStripDropDownCloseReason.ItemClicked) combo.Focus();
        }
        protected override void OnPaintBackground(PaintEventArgs e) { e.Graphics.Clear(SettingsTheme.Surface); }
        protected override void OnPaint(PaintEventArgs e) { }
        protected override void Dispose(bool disposing)
        {
            if (disposing && menuAnchor != null) combo.Dispose();
            base.Dispose(disposing);
        }

        private sealed class PopupSurface : Panel
        {
            private readonly SettingsComboBox combo;
            private readonly PopupList list;
            private readonly Panel viewport;
            private readonly SettingsScrollBar bar;
            private readonly Action commit, cancel;
            private float scale = 1;
            private int row = 32;
            private int hoveredIndex = -1;
            private bool keyboardNavigation;
            internal int SelectedIndex { get { return !keyboardNavigation && hoveredIndex >= 0 ? hoveredIndex : list.SelectedIndex; } }

            internal PopupSurface(SettingsComboBox owner, Action choose, Action dismiss)
            {
                combo = owner; commit = choose; cancel = dismiss;
                BackColor = SettingsTheme.Surface;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
                viewport = new PopupViewport { BackColor = SettingsTheme.Surface, TabStop = false };
                list = new PopupList { BorderStyle = BorderStyle.None, IntegralHeight = false,
                    DrawMode = DrawMode.OwnerDrawFixed, BackColor = SettingsTheme.Surface, Cursor = Cursors.Hand };
                list.AccessibleName = "Options";
                bar = new SettingsScrollBar();
                viewport.Controls.Add(list); Controls.Add(viewport); Controls.Add(bar); bar.BringToFront();
                list.DrawItem += DrawOption;
                list.SelectedIndexChanged += delegate { UpdateScroll(); };
                list.ViewportChanged += delegate
                {
                    if (Disposing || IsDisposed || list.Disposing || list.IsDisposed) return;
                    UpdateScroll();
                    if (!keyboardNavigation)
                    {
                        Point point = list.PointToClient(Cursor.Position);
                        SetHoveredIndex(list.ClientRectangle.Contains(point) ? list.IndexFromPoint(point) : -1);
                    }
                };
                list.MouseMove += delegate(object sender, MouseEventArgs e)
                {
                    int index = list.IndexFromPoint(e.Location);
                    SetHoveredIndex(index);
                };
                list.MouseLeave += delegate { SetHoveredIndex(-1); };
                list.MouseClick += delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left && list.IndexFromPoint(e.Location) >= 0) commit(); };
                list.KeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (HandleKey(e.KeyData)) { e.Handled = true; e.SuppressKeyPress = true; }
                    else SetKeyboardNavigation();
                };
                bar.Scrolled += delegate { list.TopIndex = bar.Position; list.Invalidate(); };
            }

            internal void Configure(Size size, float dpi, int rowHeight)
            {
                hoveredIndex = -1; keyboardNavigation = false;
                scale = dpi; row = rowHeight; Size = size;
                list.Font = combo.Font; list.ItemHeight = row;
                list.BeginUpdate();
                try
                {
                    list.Items.Clear();
                    foreach (object item in combo.Items) list.Items.Add(combo.GetItemText(item));
                    list.SelectedIndex = Math.Max(-1, Math.Min(list.Items.Count - 1, combo.SelectedIndex));
                }
                finally { list.EndUpdate(); }
                Arrange(); EnsureVisible(); UpdateScroll();
            }
            internal void FocusList() { list.Focus(); EnsureVisible(); UpdateScroll(); }
            protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); if (viewport != null) Arrange(); }
            private void Arrange()
            {
                int pad = (int)(6 * scale), gutter = (int)(12 * scale);
                viewport.SetBounds(pad, pad, Math.Max(1, Width - 2 * pad), Math.Max(1, Height - 2 * pad));
                // The native list keeps selection/type-to-search behavior; its scrollbar is outside the clip.
                list.SetBounds(0, 0, viewport.Width + SystemInformation.VerticalScrollBarWidth, viewport.Height);
                bar.SetBounds(Width - gutter - pad, pad, gutter, viewport.Height);
                UpdateScroll();
            }
            private int Page { get { return Math.Max(1, viewport.Height / Math.Max(1, row)); } }
            private void UpdateScroll() { if (!Disposing && !IsDisposed && bar != null && list != null && !list.IsDisposed) bar.SetRange(list.Items.Count, Page, list.TopIndex); }
            private void EnsureVisible()
            {
                if (list.SelectedIndex < 0) return;
                if (list.SelectedIndex < list.TopIndex) list.TopIndex = list.SelectedIndex;
                else if (list.SelectedIndex >= list.TopIndex + Page) list.TopIndex = list.SelectedIndex - Page + 1;
            }
            private void SetHoveredIndex(int index)
            {
                if (Disposing || IsDisposed || list.Disposing || list.IsDisposed) return;
                if (hoveredIndex == index && !keyboardNavigation) return;
                int previous = keyboardNavigation ? list.SelectedIndex : hoveredIndex;
                hoveredIndex = index; keyboardNavigation = false;
                list.InvalidateItem(previous);
                if (index != previous) list.InvalidateItem(index);
            }
            private void SetKeyboardNavigation()
            {
                int previous = hoveredIndex;
                hoveredIndex = -1; keyboardNavigation = true;
                list.InvalidateItem(previous); list.InvalidateItem(list.SelectedIndex);
            }
            internal bool HandleKey(Keys key)
            {
                if (key == Keys.Enter) { commit(); return true; }
                if (key == Keys.Escape || key == Keys.F4 || key == (Keys.Alt | Keys.Up)) { cancel(); return true; }
                int index = SelectedIndex;
                if (key == Keys.Down) index++;
                else if (key == Keys.Up) index = index < 0 ? list.Items.Count - 1 : index - 1;
                else if (key == Keys.Home) index = 0;
                else if (key == Keys.End) index = list.Items.Count - 1;
                else if (key == Keys.PageDown) index += Page;
                else if (key == Keys.PageUp) index -= Page;
                else return false;
                SetKeyboardNavigation();
                if (list.Items.Count > 0) list.SelectedIndex = Math.Max(0, Math.Min(list.Items.Count - 1, index));
                EnsureVisible(); UpdateScroll(); return true;
            }
            private void DrawOption(object sender, DrawItemEventArgs e)
            {
                if (e.Index < 0) return;
                Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
                using (Brush white = new SolidBrush(SettingsTheme.Surface)) g.FillRectangle(white, e.Bounds);
                bool selected = e.Index == combo.SelectedIndex;
                bool hovered = e.Index == hoveredIndex || (keyboardNavigation && e.Index == list.SelectedIndex);
                RectangleF rect = new RectangleF(0, e.Bounds.Top + 2 * scale, viewport.Width - (bar.Visible ? 14 : 0) * scale, row - 4 * scale);
                using (GraphicsPath path = DisplayEditorSurface.Round(rect, 7 * scale))
                using (Brush brush = new SolidBrush(selected ? SettingsTheme.Selection : hovered ? SettingsTheme.SurfaceVariant : SettingsTheme.Surface))
                    g.FillPath(brush, path);
                Rectangle text = new Rectangle((int)(12 * scale), e.Bounds.Top, Math.Max(1, (int)rect.Width - (int)(42 * scale)), row);
                TextRenderer.DrawText(g, combo.GetItemText(combo.Items[e.Index]), combo.Font, text,
                    selected ? SettingsTheme.OnSelection : SettingsTheme.Ink,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                if (selected)
                    using (Pen pen = new Pen(SettingsTheme.Primary, 1.6F * scale))
                    {
                        pen.StartCap = pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
                        float x = rect.Right - 22 * scale, y = e.Bounds.Top + row / 2F;
                        g.DrawLines(pen, new PointF[] { new PointF(x, y), new PointF(x + 3 * scale, y + 3 * scale), new PointF(x + 9 * scale, y - 4 * scale) });
                    }
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                SettingsTheme.DrawSurface(e.Graphics, Size, SettingsTheme.Surface, SettingsTheme.Outline, SettingsTheme.ControlRadius, scale);
            }

            private sealed class PopupViewport : Panel
            {
                protected override CreateParams CreateParams
                {
                    get
                    {
                        CreateParams parameters = base.CreateParams;
                        // Composite native child painting without changing owner-draw row coordinates.
                        parameters.ExStyle |= 0x02000000; // WS_EX_COMPOSITED
                        return parameters;
                    }
                }
            }

            private sealed class PopupList : ListBox
            {
                internal event EventHandler ViewportChanged;
                internal void InvalidateItem(int index)
                {
                    if (index < 0 || index >= Items.Count || IsDisposed || Disposing) return;
                    Rectangle bounds = Rectangle.Intersect(GetItemRectangle(index), ClientRectangle);
                    if (!bounds.IsEmpty) Invalidate(bounds);
                }
                protected override void WndProc(ref Message m)
                {
                    base.WndProc(ref m);
                    if (m.Msg == 0x20A || m.Msg == 0x115 || m.Msg == 0x101)
                        if (ViewportChanged != null) ViewportChanged(this, EventArgs.Empty);
                }
            }
        }
    }
}
