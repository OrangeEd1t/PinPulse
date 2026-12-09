using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PinPulse
{
    // Clip the native scrollbar outside the viewport, retaining WinForms scroll ranges and focus handling.
    internal sealed class DisplayScrollViewport : Panel, IMessageFilter
    {
        internal readonly Panel Content = new Panel { AutoScroll = true };
        private readonly SettingsScrollBar scrollBar = new SettingsScrollBar();
        private bool updatingScroll;
        private int wheelRemainder;

        internal DisplayScrollViewport()
        {
            Controls.Add(Content);
            Controls.Add(scrollBar); scrollBar.BringToFront();
            Content.Scroll += delegate { UpdateScrollBar(); };
            Content.Layout += delegate { UpdateScrollBar(); };
            scrollBar.Scrolled += delegate { Content.AutoScrollPosition = new Point(0, scrollBar.Position); UpdateScrollBar(); };
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            if (Disposing || IsDisposed) return;
            Content.SetBounds(0, 0, ClientSize.Width + SystemInformation.VerticalScrollBarWidth, ClientSize.Height);
            float scale;
            using (Graphics g = CreateGraphics()) scale = Math.Max(g.DpiX / 96F, Font.Size / 9F);
            scrollBar.SetBounds(ClientSize.Width - (int)(12 * scale), (int)(6 * scale), (int)(10 * scale), Math.Max(1, ClientSize.Height - (int)(12 * scale)));
            base.OnLayout(e);
            UpdateScrollBar();
        }

        private void UpdateScrollBar()
        {
            if (updatingScroll || Disposing || IsDisposed || Content.IsDisposed || scrollBar.IsDisposed) return;
            updatingScroll = true;
            try { scrollBar.SetRange(Content.DisplayRectangle.Height, Content.ClientSize.Height, -Content.AutoScrollPosition.Y); }
            finally { updatingScroll = false; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Application.AddMessageFilter(this);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            Application.RemoveMessageFilter(this);
            base.OnHandleDestroyed(e);
        }

        public bool PreFilterMessage(ref Message message)
        {
            if (message.Msg != 0x020A || !Visible || !IsHandleCreated) return false;
            long position = message.LParam.ToInt64();
            Point screen = new Point((short)(position & 0xffff), (short)((position >> 16) & 0xffff));
            if (!RectangleToScreen(ClientRectangle).Contains(screen)) return false;
            Control target = Control.FromChildHandle(message.HWnd);
            if (target == null || (target != Content && !Content.Contains(target))) return false;
            for (Control control = target; control != null && control != Content; control = control.Parent)
            {
                ComboBox combo = control as ComboBox;
                TextBoxBase text = control as TextBoxBase;
                // Open lists and multiline editors keep their own scrolling.
                if ((combo != null && combo.DroppedDown) || (text != null && text.Multiline)) return false;
            }
            int lines = SystemInformation.MouseWheelScrollLines;
            if (lines == 0) return true;
            wheelRemainder += (short)((message.WParam.ToInt64() >> 16) & 0xffff);
            int ticks = wheelRemainder / 120;
            wheelRemainder %= 120;
            int distance = lines < 0 ? Content.ClientSize.Height : lines * Font.Height;
            if (ticks != 0) Content.AutoScrollPosition = new Point(0, Math.Max(0, -Content.AutoScrollPosition.Y - ticks * distance));
            UpdateScrollBar();
            return true;
        }
    }

    internal enum DisplayEditorButtonKind { Preset, Field, Outline, Text, Tonal, Danger, DeleteIcon }

    // Keep native Button keyboard/accessibility behavior while giving editor roles distinct visuals.
    internal sealed class DisplayEditorButton : Button
    {
        internal DisplayEditorButtonKind Kind;
        internal int PresetIndex;
        internal bool PlusIcon;
        private bool selected, hovered, pressed;
        internal bool Selected { get { return selected; } set { selected = value; Invalidate(); } }

        internal DisplayEditorButton(DisplayEditorButtonKind kind)
        {
            Kind = kind;
            FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false; Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = e.Button == MouseButtons.Left; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        private float VisualScale { get { return Height / (Kind == DisplayEditorButtonKind.Field ? 36F : Kind == DisplayEditorButtonKind.Preset ? 32F : 30F); } }
        private void GetColors(out Color fill, out Color edge, out Color text)
        {
            Color parent = Parent == null ? SettingsTheme.Surface : Parent.BackColor;
            Color blue = SettingsTheme.Primary, ink = SettingsTheme.Ink;
            fill = parent; edge = Color.Empty; text = ink;
            bool active = Enabled && (hovered || pressed);
            if (Kind == DisplayEditorButtonKind.Preset)
            {
                fill = selected ? Color.White : active ? SettingsTheme.Outline : parent;
                edge = selected ? SettingsTheme.Outline : Color.Empty;
                text = selected ? blue : SettingsTheme.Muted;
            }
            else if (Kind == DisplayEditorButtonKind.Field)
            {
                fill = selected ? SettingsTheme.Selection : active ? SettingsTheme.Outline : SettingsTheme.SurfaceVariant;
                edge = selected ? SettingsTheme.Primary : SettingsTheme.Outline;
                text = selected ? blue : ink;
            }
            else if (Kind == DisplayEditorButtonKind.Outline)
            {
                fill = active ? SettingsTheme.Selection : Color.White;
                edge = SettingsTheme.Outline; text = blue;
            }
            else if (Kind == DisplayEditorButtonKind.Tonal)
            {
                fill = active ? Color.FromArgb(220, 207, 240) : SettingsTheme.Selection;
                edge = Color.FromArgb(202, 185, 226); text = blue;
            }
            else if (Kind == DisplayEditorButtonKind.Danger)
            {
                fill = active ? Color.FromArgb(250, 224, 229) : Color.FromArgb(255, 245, 246);
                edge = Color.FromArgb(235, 205, 211); text = SettingsTheme.Danger;
            }
            else
            {
                text = blue;
                if (active) fill = SettingsTheme.Selection;
            }
            if (!Enabled) { text = SettingsTheme.Disabled; fill = SettingsTheme.SurfaceVariant; edge = SettingsTheme.Outline; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Color parent = Parent == null ? Color.White : Parent.BackColor;
            g.Clear(parent); g.SmoothingMode = SmoothingMode.AntiAlias;
            if (Kind == DisplayEditorButtonKind.DeleteIcon)
            {
                DisplayEditorButton field = Parent as DisplayEditorButton;
                if (field != null)
                {
                    g.Clear(field.Parent == null ? SettingsTheme.Surface : field.Parent.BackColor);
                    Color parentFill, parentEdge, parentText;
                    field.GetColors(out parentFill, out parentEdge, out parentText);
                    GraphicsState state = g.Save();
                    g.TranslateTransform(-Left, -Top);
                    SettingsTheme.DrawSurface(g, field.Size, parentFill, parentEdge, 9, field.VisualScale);
                    g.Restore(state);
                }
                float iconScale = Height / 20F;
                Color color = hovered || pressed ? SettingsTheme.Danger : SettingsTheme.Muted;
                using (Pen pen = new Pen(color, Math.Max(1, 1.4F * iconScale)))
                {
                    g.DrawLine(pen, 7 * iconScale, 7 * iconScale, 13 * iconScale, 13 * iconScale);
                    g.DrawLine(pen, 13 * iconScale, 7 * iconScale, 7 * iconScale, 13 * iconScale);
                }
                if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
                return;
            }
            float scale = VisualScale;
            Color fill, edge, text;
            GetColors(out fill, out edge, out text);
            SettingsTheme.DrawSurface(g, Size, fill, edge, 9, scale);
            Rectangle bounds = new Rectangle((int)(8 * scale), 0, Width - (int)(16 * scale), Height);
            TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            if (Kind == DisplayEditorButtonKind.Field)
            {
                using (Brush dots = new SolidBrush(selected ? SettingsTheme.Primary : SettingsTheme.Muted))
                    for (int x = 0; x < 2; x++) for (int y = 0; y < 3; y++)
                        g.FillEllipse(dots, (10 + x * 4) * scale, Height / 2F + (y * 4 - 5) * scale, 2 * scale, 2 * scale);
                bounds.X = (int)(26 * scale); bounds.Width = Math.Max(1, Width - bounds.X - (int)(24 * scale));
                flags |= TextFormatFlags.Left;
            }
            else if (Kind == DisplayEditorButtonKind.Preset || PlusIcon)
            {
                float labelWidth = TextRenderer.MeasureText(g, Text, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
                float iconX = Math.Max(8 * scale, (Width - labelWidth - 24 * scale) / 2);
                float cy = Height / 2F;
                using (Pen pen = new Pen(text, Math.Max(1, 1.3F * scale)))
                {
                    if (PlusIcon) { g.DrawLine(pen, iconX + 7 * scale, cy - 5 * scale, iconX + 7 * scale, cy + 5 * scale); g.DrawLine(pen, iconX + 2 * scale, cy, iconX + 12 * scale, cy); }
                    else if (PresetIndex == 0) for (int c = 0; c < 3; c++) g.DrawRectangle(pen, iconX + c * 5 * scale, cy - 5 * scale, 3 * scale, 10 * scale);
                    else if (PresetIndex == 1) for (int r = 0; r < 3; r++) g.DrawLine(pen, iconX, cy + (r * 5 - 5) * scale, iconX + 13 * scale, cy + (r * 5 - 5) * scale);
                    else for (int c = 0; c < 2; c++) for (int r = 0; r < 2; r++) g.DrawRectangle(pen, iconX + c * 7 * scale, cy + (r * 7 - 6) * scale, 5 * scale, 5 * scale);
                }
                bounds.X = (int)(iconX + 24 * scale); bounds.Width = Math.Max(1, Width - bounds.X - (int)(5 * scale));
                flags |= TextFormatFlags.Left;
            }
            else flags |= TextFormatFlags.HorizontalCenter;
            TextRenderer.DrawText(g, Text, Font, bounds, text, flags);
            if (Focused && ShowFocusCues)
            {
                Rectangle focus = ClientRectangle; focus.Inflate(-(int)(4 * scale), -(int)(4 * scale));
                ControlPaint.DrawFocusRectangle(g, focus, text, fill);
            }
        }
    }

    internal sealed class DisplayEditorSurface : Panel
    {
        internal Color BorderColor = SettingsTheme.Outline;
        internal float VisualScale = 1;
        internal DisplayEditorSurface()
        {
            BackColor = SettingsTheme.SurfaceVariant;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent == null ? Color.White : Parent.BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float scale = Math.Max(VisualScale, Math.Max(e.Graphics.DpiX / 96F, Font.Size / 9F));
            SettingsTheme.DrawSurface(e.Graphics, Size, BackColor, BorderColor, 12, scale);
        }
        internal static GraphicsPath Round(RectangleF rect, float radius)
        {
            float diameter = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
            GraphicsPath path = new GraphicsPath();
            path.AddArc(rect.Left, rect.Top, diameter, diameter, 180, 90);
            path.AddArc(rect.Right - diameter, rect.Top, diameter, diameter, 270, 90);
            path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(rect.Left, rect.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure(); return path;
        }
    }
}
