using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PinPulse
{
    internal sealed class SettingsScrollBar : Control
    {
        private int total = 1, page = 1, position, dragY, dragPosition, wheel;
        private bool hovered, dragging;
        internal event EventHandler Scrolled;
        internal int Position { get { return position; } }

        internal SettingsScrollBar()
        {
            TabStop = false;
            AccessibleRole = AccessibleRole.ScrollBar;
            AccessibleName = "Scroll";
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        internal void SetRange(int content, int viewport, int offset)
        {
            total = Math.Max(1, content); page = Math.Max(1, viewport);
            position = Math.Max(0, Math.Min(total - page, offset));
            Visible = total > page;
            Invalidate();
        }
        private float VisualScale { get { using (Graphics g = CreateGraphics()) return Math.Max(g.DpiX / 96F, Font.Size / 9F); } }
        private RectangleF Thumb
        {
            get
            {
                float height = Math.Min(Height, Math.Max(24 * VisualScale, Height * Math.Min(1, page / (float)total)));
                float top = total > page ? position * (Height - height) / (total - page) : 0;
                return new RectangleF(0, top, Width, height);
            }
        }
        private void MoveTo(int value)
        {
            int next = Math.Max(0, Math.Min(Math.Max(0, total - page), value));
            if (next == position) return;
            position = next; Invalidate();
            if (Scrolled != null) Scrolled(this, EventArgs.Empty);
        }
        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (Thumb.Contains(e.Location)) { dragging = true; dragY = e.Y; dragPosition = position; Capture = true; }
            else MoveTo(position + (e.Y < Thumb.Top ? -page : page));
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging && Height > Thumb.Height)
                MoveTo(dragPosition + (int)Math.Round((e.Y - dragY) * (total - page) / (Height - Thumb.Height)));
        }
        protected override void OnMouseUp(MouseEventArgs e) { dragging = false; Capture = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnMouseCaptureChanged(EventArgs e) { dragging = false; Invalidate(); base.OnMouseCaptureChanged(e); }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            wheel += e.Delta;
            int ticks = wheel / 120; wheel %= 120;
            int lines = SystemInformation.MouseWheelScrollLines;
            MoveTo(position - ticks * (lines < 0 ? page : lines));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.Clear(Parent == null ? SettingsTheme.Surface : Parent.BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float scale = Math.Max(g.DpiX / 96F, Font.Size / 9F);
            float width = (hovered || dragging ? 6 : 4) * scale;
            RectangleF rect = Thumb; rect.X = (Width - width) / 2; rect.Width = width;
            if (rect.Width <= 0 || rect.Height <= 0) return;
            using (GraphicsPath path = DisplayEditorSurface.Round(rect, width / 2))
            using (Brush brush = new SolidBrush(hovered || dragging ? SettingsTheme.Primary : Color.FromArgb(185, 174, 203)))
                g.FillPath(brush, path);
        }
    }

    internal sealed class SettingsTextBox : TextBox
    {
        private int wheel;
        internal event EventHandler ViewportChanged;
        internal int FirstLine { get { return IsHandleCreated ? SendMessage(Handle, 0xCE, IntPtr.Zero, IntPtr.Zero).ToInt32() : 0; } }
        internal int DisplayLineCount { get { return IsHandleCreated ? SendMessage(Handle, 0xBA, IntPtr.Zero, IntPtr.Zero).ToInt32() : Lines.Length; } }
        internal void ScrollToLine(int line) { if (IsHandleCreated) SendMessage(Handle, 0xB6, IntPtr.Zero, new IntPtr(line - FirstLine)); }
        protected override void WndProc(ref Message m)
        {
            if (Multiline && ScrollBars == ScrollBars.None && m.Msg == 0x20A)
            {
                wheel += (short)((m.WParam.ToInt64() >> 16) & 0xffff);
                int ticks = wheel / 120; wheel %= 120;
                int lines = SystemInformation.MouseWheelScrollLines;
                if (lines < 0) lines = Math.Max(1, ClientSize.Height / Math.Max(1, Font.Height));
                ScrollToLine(FirstLine - ticks * lines);
                m.Result = IntPtr.Zero; return;
            }
            base.WndProc(ref m);
            if (Multiline && (m.Msg == 0x20A || m.Msg == 0x115 || m.Msg == 0x101 || m.Msg == 0x202 ||
                m.Msg == 0xB6 || m.Msg == 0xC || m.Msg == 0xC2 || m.Msg == 0x5))
                if (ViewportChanged != null) ViewportChanged(this, EventArgs.Empty);
        }
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wparam, IntPtr lparam);
    }
}
