using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PinPulse
{
    internal sealed class SettingsNumericUpDown : NumericUpDown
    {
        internal int EditorViewportOffset(int width)
        {
            foreach (Control child in Controls)
                if (child is TextBox) return Math.Max(0, child.Left + (child.Width - width) / 2);
            return 0;
        }
    }

    // A shared frame keeps native editing, IME, selection and keyboard behavior intact.
    internal sealed class SettingsField : Panel
    {
        internal readonly Control Editor;
        private readonly NumericUpDown number;
        private readonly Button decrease, increase;
        private readonly SettingsScrollBar textScroll;
        private bool hovered, arranging;
        private bool updatingTextScroll;
        private float scale = 1;

        internal SettingsField(Control editor, float visualScale)
        {
            Editor = editor; number = editor as NumericUpDown;
            scale = visualScale;
            arranging = true;
            TabStop = false;
            BackColor = SettingsTheme.SurfaceVariant;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Controls.Add(editor);
            editor.TabIndex = 0;
            editor.Enter += delegate { RefreshState(); };
            editor.Leave += delegate { RefreshState(); };
            editor.EnabledChanged += delegate { RefreshState(); };
            HookHover(editor);
            if (number != null)
            {
                number.BorderStyle = BorderStyle.None;
                number.TextAlign = HorizontalAlignment.Center;
                number.Layout += delegate { if (!arranging && !Disposing && !IsDisposed && !number.Disposing) PerformLayout(); };
                decrease = new StepperButton(false);
                increase = new StepperButton(true);
                decrease.Click += delegate { if (number.Enabled) { number.Focus(); number.DownButton(); } };
                increase.Click += delegate { if (number.Enabled) { number.Focus(); number.UpButton(); } };
                Controls.Add(decrease); Controls.Add(increase);
                HookHover(decrease); HookHover(increase);
                number.ValueChanged += delegate { UpdateStepperState(); };
                foreach (Control child in number.Controls)
                {
                    if (child is TextBoxBase) ((TextBoxBase)child).BorderStyle = BorderStyle.None;
                    else child.Visible = false;
                }
            }
            else if (editor is TextBoxBase)
                ((TextBoxBase)editor).BorderStyle = BorderStyle.None;
            SettingsTextBox multiline = editor as SettingsTextBox;
            if (multiline != null && multiline.Multiline)
            {
                multiline.ScrollBars = ScrollBars.None;
                textScroll = new SettingsScrollBar { Visible = false };
                Controls.Add(textScroll);
                textScroll.Scrolled += delegate { multiline.ScrollToLine(textScroll.Position); };
                multiline.ViewportChanged += delegate { UpdateTextScroll(); };
            }
            arranging = false;
            RefreshState();
        }

        internal Color Fill
        {
            get { return !Editor.Enabled ? Color.FromArgb(246, 245, 248) : HasInputFocus ? Color.FromArgb(253, 251, 255) :
                hovered ? Color.FromArgb(240, 236, 246) : SettingsTheme.SurfaceVariant; }
        }
        private bool HasInputFocus { get { ComboBox combo = Editor as ComboBox; return ContainsFocus || (combo != null && !combo.IsDisposed && !combo.Disposing && combo.DroppedDown); } }

        private void HookHover(Control control)
        {
            control.MouseEnter += delegate { hovered = true; RefreshState(); };
            control.MouseLeave += delegate { hovered = ClientRectangle.Contains(PointToClient(Cursor.Position)); RefreshState(); };
            foreach (Control child in control.Controls) HookHover(child);
        }

        internal void RefreshState()
        {
            if (Editor == null || IsDisposed || Disposing || Editor.IsDisposed || Editor.Disposing) return;
            BackColor = Fill;
            Editor.BackColor = Fill;
            Editor.ForeColor = Editor.Enabled ? SettingsTheme.Ink : SettingsTheme.Disabled;
            if (number != null)
                foreach (Control child in number.Controls)
                {
                    child.BackColor = Fill;
                    child.ForeColor = Editor.ForeColor;
                }
            UpdateStepperState();
            if (textScroll != null) { textScroll.Enabled = Editor.Enabled; textScroll.Invalidate(); }
            Editor.Invalidate();
            Invalidate();
        }

        private void UpdateStepperState()
        {
            if (decrease == null) return;
            decrease.Enabled = number.Enabled && number.Value > number.Minimum;
            increase.Enabled = number.Enabled && number.Value < number.Maximum;
            decrease.Invalidate(); increase.Invalidate();
        }

        protected override void OnEnter(EventArgs e) { base.OnEnter(e); RefreshState(); }
        protected override void OnLeave(EventArgs e) { base.OnLeave(e); RefreshState(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); RefreshState(); }
        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (Visible && Editor != null) PerformLayout(); }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovered = true; RefreshState(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = ClientRectangle.Contains(PointToClient(Cursor.Position)); RefreshState(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Editor.Enabled || e.Button != MouseButtons.Left) return;
            Editor.Focus();
            ComboBox combo = Editor as ComboBox;
            if (combo != null) combo.DroppedDown = !combo.DroppedDown;
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Editor == null || arranging || IsDisposed || Disposing || Editor.IsDisposed || Editor.Disposing) return;
            arranging = true;
            try
            {
                using (Graphics g = CreateGraphics()) scale = Math.Max(g.DpiX / 96F, Font.Size / 9F);
                int pad = U(12);
                TextBoxBase text = Editor as TextBoxBase;
                if (number != null)
                {
                    int button = U(30), inset = U(3);
                    decrease.SetBounds(inset, inset, button, Math.Max(1, Height - 2 * inset));
                    increase.SetBounds(Width - button - inset, inset, button, Math.Max(1, Height - 2 * inset));
                    int height = Math.Min(Height - U(8), number.PreferredHeight);
                    int textWidth = Math.Max(1, Width - 2 * (button + inset));
                    // Clip the native spin-button strip, including its background, outside the visible editor.
                    int nativeStrip = SystemInformation.VerticalScrollBarWidth;
                    number.SetBounds(button + inset, (Height - height) / 2, textWidth + nativeStrip, height);
                    SettingsNumericUpDown styledNumber = number as SettingsNumericUpDown;
                    int offset = styledNumber == null ? 0 : styledNumber.EditorViewportOffset(textWidth);
                    number.Left = button + inset - offset;
                    Region previous = number.Region;
                    number.Region = new Region(new Rectangle(offset, 0, textWidth, number.Height));
                    if (previous != null) previous.Dispose();
                }
                else if (text != null && text.Multiline)
                {
                    Editor.SetBounds(pad, U(10), Math.Max(1, Width - 2 * pad - (textScroll != null && textScroll.Visible ? U(10) : 0)), Math.Max(1, Height - U(20)));
                    if (textScroll != null) textScroll.SetBounds(Width - U(14), U(10), U(10), Math.Max(1, Height - U(20)));
                }
                else
                {
                    int height = text != null ? text.Font.Height + U(2) : Editor.Height;
                    Editor.SetBounds(pad, (Height - height) / 2, Math.Max(1, Width - 2 * pad), height);
                }
            }
            finally { arranging = false; }
            UpdateTextScroll();
        }

        private void UpdateTextScroll()
        {
            SettingsTextBox text = Editor as SettingsTextBox;
            if (textScroll == null || text == null || updatingTextScroll || arranging || !text.IsHandleCreated) return;
            updatingTextScroll = true;
            try
            {
                bool before = textScroll.Visible;
                textScroll.SetRange(text.DisplayLineCount, Math.Max(1, text.ClientSize.Height / Math.Max(1, text.Font.Height)), text.FirstLine);
                if (before != textScroll.Visible) PerformLayout();
            }
            finally { updatingTextScroll = false; }
        }

        private int U(int value) { return (int)Math.Round(value * scale); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent == null ? SettingsTheme.Surface : Parent.BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color border = !Editor.Enabled ? Color.FromArgb(238, 235, 242) : HasInputFocus ? SettingsTheme.Primary :
                hovered ? Color.FromArgb(204, 194, 221) : SettingsTheme.Outline;
            SettingsTheme.DrawSurface(g, Size, Fill, border, 9, scale);
        }

        private sealed class StepperButton : Button
        {
            private readonly bool plus;
            private bool hovered, pressed;
            private readonly Timer repeat = new Timer();
            internal StepperButton(bool positive)
            {
                plus = positive;
                AccessibleName = positive ? "Increase value" : "Decrease value";
                TabStop = false; Cursor = Cursors.Hand;
                FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
                repeat.Tick += delegate { repeat.Interval = 75; if (Capture && Enabled) PerformClick(); else repeat.Stop(); };
            }
            protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                pressed = true; repeat.Interval = 450; repeat.Start(); Invalidate();
            }
            protected override void OnMouseUp(MouseEventArgs e) { repeat.Stop(); pressed = false; Invalidate(); base.OnMouseUp(e); }
            protected override void OnMouseCaptureChanged(EventArgs e) { repeat.Stop(); pressed = false; Invalidate(); base.OnMouseCaptureChanged(e); }
            protected override void OnPaint(PaintEventArgs e)
            {
                SettingsField field = (SettingsField)Parent;
                Graphics g = e.Graphics; g.Clear(field.Fill); g.SmoothingMode = SmoothingMode.AntiAlias;
                float s = Math.Max(g.DpiX / 96F, Font.Size / 9F);
                if (Enabled && (hovered || pressed))
                    using (GraphicsPath path = DisplayEditorSurface.Round(new RectangleF(0, 0, Width, Height), 6 * s))
                    using (Brush brush = new SolidBrush(SettingsTheme.Selection)) g.FillPath(brush, path);
                using (Pen pen = new Pen(Enabled ? SettingsTheme.Primary : SettingsTheme.Disabled, 1.4F * s))
                {
                    float x = Width / 2F, y = Height / 2F;
                    g.DrawLine(pen, x - 4 * s, y, x + 4 * s, y);
                    if (plus) g.DrawLine(pen, x, y - 4 * s, x, y + 4 * s);
                }
            }
            protected override void Dispose(bool disposing) { if (disposing) repeat.Dispose(); base.Dispose(disposing); }
        }
    }

    internal class SettingsComboBox : ComboBox
    {
        private SettingsComboPopup popup;
        internal bool Closing { get; private set; }
        internal SettingsComboBox()
        {
            FlatStyle = FlatStyle.Standard;
            DrawMode = DrawMode.OwnerDrawFixed;
            BackColor = SettingsTheme.SurfaceVariant;
            ForeColor = SettingsTheme.Ink;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UpdateRowHeight();
        }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); if (IsHandleCreated) UpdateRowHeight(); }
        private void UpdateRowHeight()
        {
            using (Graphics g = CreateGraphics()) ItemHeight = (int)Math.Round(26 * Math.Max(g.DpiX / 96F, Font.Size / 9F));
        }
        protected override void OnDropDown(EventArgs e) { base.OnDropDown(e); Invalidate(); }
        protected override void OnDropDownClosed(EventArgs e) { base.OnDropDownClosed(e); Invalidate(); }
        private void ShowPopup()
        {
            if (Closing || IsDisposed || !Enabled || Items.Count == 0) return;
            if (popup != null && popup.Visible) { popup.Close(); return; }
            if (popup == null) popup = new SettingsComboPopup(this);
            OnDropDown(EventArgs.Empty);
            popup.Open(); RefreshField();
        }
        internal void CommitPopupSelection(int index)
        {
            SelectedIndex = index;
            OnSelectionChangeCommitted(EventArgs.Empty);
        }
        internal void PopupClosed() { OnDropDownClosed(EventArgs.Empty); RefreshField(); }
        private void RefreshField() { if (Closing || IsDisposed || Disposing) return; SettingsField field = Parent as SettingsField; if (field != null) field.RefreshState(); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); RefreshField(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); RefreshField(); }
        protected override bool ProcessCmdKey(ref Message m, Keys keyData)
        {
            if (keyData == Keys.F4 || keyData == (Keys.Alt | Keys.Down) || keyData == (Keys.Alt | Keys.Up) ||
                (keyData == Keys.Space && DropDownStyle == ComboBoxStyle.DropDownList))
            { ShowPopup(); return true; }
            return base.ProcessCmdKey(ref m, keyData);
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x14F)
            {
                if (m.WParam != IntPtr.Zero) { if (popup == null || !popup.Visible) ShowPopup(); }
                else if (popup != null) popup.Close();
                m.Result = IntPtr.Zero; return;
            }
            if (m.Msg == 0x157) { m.Result = popup != null && popup.Visible ? new IntPtr(1) : IntPtr.Zero; return; }
            if ((m.Msg == 0x201 || m.Msg == 0x203) && (DropDownStyle == ComboBoxStyle.DropDownList ||
                (short)(m.LParam.ToInt64() & 0xffff) >= Width - SystemInformation.VerticalScrollBarWidth))
            { Focus(); ShowPopup(); m.Result = IntPtr.Zero; return; }
            base.WndProc(ref m);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) Closing = true;
            if (disposing && popup != null)
            {
                SettingsComboPopup previous = popup; popup = null;
                previous.Close(); previous.Dispose();
            }
            base.Dispose(disposing);
        }
        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            bool selected = (e.State & DrawItemState.Selected) != 0;
            bool closed = (e.State & DrawItemState.ComboBoxEdit) != 0;
            SettingsField field = Parent as SettingsField;
            using (Brush fill = new SolidBrush(closed ? field == null ? BackColor : field.Fill : selected ? SettingsTheme.Selection : SettingsTheme.Surface))
                e.Graphics.FillRectangle(fill, e.Bounds);
            float s = Math.Max(e.Graphics.DpiX / 96F, Font.Size / 9F);
            Rectangle text = e.Bounds; text.Inflate(-(int)((closed ? 0 : 10) * s), 0);
            TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, text,
                selected ? SettingsTheme.OnSelection : SettingsTheme.Ink,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        // Keep native text editing while the selector face and popup share the settings theme.
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            PaintFace(e.Graphics);
        }

        private void PaintFace(Graphics g)
        {
            SettingsField field = Parent as SettingsField;
            Color fill = field == null ? BackColor : field.Fill;
            if (DropDownStyle == ComboBoxStyle.DropDown)
            {
                ComboInfo info = new ComboInfo(); info.Size = Marshal.SizeOf(typeof(ComboInfo));
                if (GetComboBoxInfo(Handle, ref info))
                    g.ExcludeClip(Rectangle.FromLTRB(info.Item.Left, info.Item.Top, info.Item.Right, info.Item.Bottom));
            }
            using (Brush brush = new SolidBrush(fill)) g.FillRectangle(brush, ClientRectangle);
            float scale = Math.Max(g.DpiX / 96F, Font.Size / 9F);
            Color ink = Enabled ? SettingsTheme.Ink : SettingsTheme.Disabled;
            if (DropDownStyle != ComboBoxStyle.DropDown)
                TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Math.Max(1, Width - (int)(24 * scale)), Height), ink,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float x = Width - 6 * scale, y = Height / 2F;
            using (Pen pen = new Pen(Enabled ? SettingsTheme.Muted : SettingsTheme.Disabled, 1.4F * scale))
            {
                pen.StartCap = pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
                float direction = DroppedDown ? -1 : 1;
                g.DrawLines(pen, new PointF[] { new PointF(x - 4 * scale, y - 2 * scale * direction),
                    new PointF(x, y + 2 * scale * direction), new PointF(x + 4 * scale, y - 2 * scale * direction) });
            }
        }

        [StructLayout(LayoutKind.Sequential)] private struct NativeRect { internal int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct ComboInfo
        {
            internal int Size;
            internal NativeRect Item, Button;
            internal int ButtonState;
            internal IntPtr Combo, Edit, List;
        }
        [DllImport("user32.dll")] private static extern bool GetComboBoxInfo(IntPtr handle, ref ComboInfo info);
    }
}
