using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PinPulse
{
    // Shared Material-inspired surfaces and interaction colors for the settings UI.
    internal static class SettingsTheme
    {
        internal static readonly Color Canvas = Color.FromArgb(248, 247, 251);
        internal static readonly Color Sidebar = Color.FromArgb(241, 239, 247);
        internal static readonly Color Surface = Color.White;
        internal static readonly Color SurfaceVariant = Color.FromArgb(244, 242, 248);
        internal static readonly Color Primary = Color.FromArgb(103, 80, 164);
        internal static readonly Color PrimaryHover = Color.FromArgb(88, 66, 145);
        internal static readonly Color Selection = Color.FromArgb(232, 222, 248);
        internal static readonly Color OnSelection = Color.FromArgb(73, 54, 109);
        internal static readonly Color Ink = Color.FromArgb(34, 31, 41);
        internal static readonly Color Muted = Color.FromArgb(117, 111, 128);
        internal static readonly Color Outline = Color.FromArgb(229, 225, 235);
        internal static readonly Color Disabled = Color.FromArgb(169, 163, 178);
        internal static readonly Color Danger = Color.FromArgb(179, 65, 77);

        internal static void DrawSurface(Graphics g, Size size, Color fill, Color edge, float radius, float scale)
        {
            float stroke = Math.Max(1, (float)Math.Round(scale));
            float inset = edge.IsEmpty ? 0 : stroke / 2;
            using (GraphicsPath path = DisplayEditorSurface.Round(new RectangleF(inset, inset, size.Width - 2 * inset, size.Height - 2 * inset), radius * scale))
            {
                using (Brush brush = new SolidBrush(fill)) g.FillPath(brush, path);
                if (!edge.IsEmpty) using (Pen pen = new Pen(edge, stroke)) g.DrawPath(pen, path);
            }
        }
    }

    // Deriving from the native controls preserves keyboard, focus and accessibility behavior.
    internal sealed class SettingsButton : Button
    {
        internal bool Primary, Selected, Danger;
        internal int NavigationIndex = -1;
        private bool hovered, pressed;

        internal SettingsButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            Cursor = Cursors.Hand;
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

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Color background = NavigationIndex >= 0 ? SettingsTheme.Sidebar : Parent == null ? SettingsTheme.Canvas : Parent.BackColor;
            g.Clear(background); g.SmoothingMode = SmoothingMode.AntiAlias;
            float scale = Math.Max(g.DpiX / 96F, Font.Size / 9F);
            bool nav = NavigationIndex >= 0, active = Enabled && (hovered || pressed);
            Color fill = nav ? Selected ? SettingsTheme.Selection : active ? SettingsTheme.Outline : background :
                Primary ? active ? SettingsTheme.PrimaryHover : SettingsTheme.Primary : active ? SettingsTheme.Selection : SettingsTheme.SurfaceVariant;
            Color ink = !Enabled ? SettingsTheme.Disabled : Primary && !nav ? Color.White :
                nav ? Selected ? SettingsTheme.OnSelection : SettingsTheme.Muted : Danger ? SettingsTheme.Danger : SettingsTheme.Primary;
            if (!Enabled) fill = SettingsTheme.SurfaceVariant;
            using (GraphicsPath path = DisplayEditorSurface.Round(new RectangleF(.5F, .5F, Width - 1, Height - 1), (nav ? 16 : 10) * scale))
            using (Brush brush = new SolidBrush(fill)) g.FillPath(brush, path);
            Rectangle textBounds = ClientRectangle;
            TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            if (!UseMnemonic) flags |= TextFormatFlags.NoPrefix;
            if (nav)
            {
                string[] glyphs = { "\uE713", "\uE7F4", "\uE7F4", "\uE8A5", "\uE950" };
                using (Font icons = new Font("Segoe MDL2 Assets", 14 * 96 / 72F * scale, FontStyle.Regular, GraphicsUnit.Pixel))
                    TextRenderer.DrawText(g, glyphs[Math.Min(NavigationIndex, glyphs.Length - 1)], icons,
                        new Rectangle((int)(14 * scale), 0, (int)(24 * scale), Height), ink,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                textBounds.X = (int)(49 * scale); textBounds.Width -= textBounds.X + (int)(8 * scale);
                flags |= TextFormatFlags.Left;
            }
            else flags |= TextFormatFlags.HorizontalCenter;
            TextRenderer.DrawText(g, Text, Font, textBounds, ink, flags);
            if (Focused && ShowFocusCues)
            {
                Rectangle focus = ClientRectangle; focus.Inflate(-(int)(5 * scale), -(int)(5 * scale));
                ControlPaint.DrawFocusRectangle(g, focus, ink, fill);
            }
        }
    }

    internal sealed class SettingsToggle : CheckBox
    {
        private bool hovered;
        internal SettingsToggle()
        {
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias;
            float scale = Math.Max(g.DpiX / 96F, Font.Size / 9F);
            float width = 30 * scale, height = 18 * scale, top = (Height - height) / 2;
            Color track = !Enabled ? SettingsTheme.Outline : Checked ? hovered ? SettingsTheme.PrimaryHover : SettingsTheme.Primary : SettingsTheme.Outline;
            using (GraphicsPath path = DisplayEditorSurface.Round(new RectangleF(1, top, width, height), height / 2))
            using (Brush brush = new SolidBrush(track)) g.FillPath(brush, path);
            float diameter = 12 * scale;
            using (Brush brush = new SolidBrush(Checked ? Color.White : SettingsTheme.Muted))
                g.FillEllipse(brush, 1 + (Checked ? width - diameter - 3 * scale : 3 * scale), top + 3 * scale, diameter, diameter);
            Rectangle text = new Rectangle((int)(40 * scale), 0, Math.Max(0, Width - (int)(40 * scale)), Height);
            TextRenderer.DrawText(g, Text, Font, text, Enabled ? ForeColor : SettingsTheme.Disabled,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
        }
    }
}
