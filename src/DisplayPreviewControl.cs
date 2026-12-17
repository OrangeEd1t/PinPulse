using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace PinPulse
{
    internal sealed class DisplayPreviewControl : Control
    {
        internal string Content = "--", FontFamilyName = "Microsoft YaHei UI";
        internal float Points = 10;
        internal bool Bold, Wrap = true, TransparentBackground = true;
        internal Color TextColor = Color.Black, BackgroundColor = Color.White;
        internal int MaxWidth, MaxHeight;
        internal float LayoutDpiScale = 1;
        internal DisplayTextLayout LastLayout;
        internal readonly System.Collections.Generic.List<string> WrapItems = new System.Collections.Generic.List<string>();
        internal string Separator = "   ";
        internal string Alignment = "center";
        internal readonly System.Collections.Generic.List<System.Collections.Generic.List<string>> GridRows = new System.Collections.Generic.List<System.Collections.Generic.List<string>>();

        internal DisplayPreviewControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.Clear(SettingsTheme.SurfaceVariant);
            float dpi = g.DpiX / 96F;
            // Checkerboard makes transparent text and backgrounds visible.
            using (Brush tile = new SolidBrush(SettingsTheme.Checkerboard))
                for (int y = 0; y < Height; y += (int)(16 * dpi))
                    for (int x = 0; x < Width; x += (int)(16 * dpi))
                        if (((x / (int)(16 * dpi)) + (y / (int)(16 * dpi))) % 2 == 0)
                            g.FillRectangle(tile, x, y, 16 * dpi, 16 * dpi);
            float textDpi = LayoutDpiScale;
            using (Font font = new Font(FontFamilyName, Points * textDpi * 96 / 72F,
                Bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
            {
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                DisplayTextLayout layout = DisplayTextLayout.Measure(g, font, Content, WrapItems, Separator,
                    textDpi, MaxWidth, MaxHeight, Wrap, Alignment, GridRows);
                LastLayout = layout;
                float width = layout.Width, height = layout.Height;
                bool clipped = layout.NaturalHeight > layout.Height;
                float zoom = Math.Min(1, Math.Min((Width - 24 * dpi) / width, (Height - 64 * dpi) / height));
                zoom = Math.Max(.001F, zoom);
                float left = (Width - width * zoom) / 2, top = Math.Max(12 * dpi, (Height - 40 * dpi - height * zoom) / 2);
                GraphicsState state = g.Save();
                g.TranslateTransform(left, top); g.ScaleTransform(zoom, zoom);
                g.SetClip(new RectangleF(0, 0, width, height));
                if (!TransparentBackground) using (Brush background = new SolidBrush(BackgroundColor))
                    g.FillRectangle(background, 0, 0, width, height);
                using (Brush textBrush = new SolidBrush(TextColor))
                    layout.Draw(g, font, textBrush, new RectangleF(10 * textDpi, 4 * textDpi, Math.Max(1, width - 20 * textDpi), Math.Max(1, height - 8 * textDpi)),
                        Alignment, Wrap, clipped || (Wrap && MaxHeight > 0));
                g.Restore(state);
                using (Pen border = new Pen(SettingsTheme.OutlineHover)) g.DrawRectangle(border, left, top, width * zoom, height * zoom);
                string size = Math.Ceiling(width) + " × " + Math.Ceiling(height) + " px · " + Math.Round(zoom * 100) + "%";
                if (clipped) size += " · " + (Localization.NormalizeLanguage(Tag as string) == Localization.Chinese ? "内容被裁切" : "Content clipped");
                TextRenderer.DrawText(g, size, Font, new Rectangle(4, Height - (int)(34 * dpi), Width - 8, (int)(30 * dpi)),
                    clipped ? SettingsTheme.Warning : SettingsTheme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            }
        }
    }
}
