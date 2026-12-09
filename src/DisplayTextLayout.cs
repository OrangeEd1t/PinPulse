using System;
using System.Collections.Generic;
using System.Drawing;

namespace PinPulse
{
    // Keep these measurements in step with MeasureDisplayText in native/Core.cpp.
    internal sealed class DisplayTextLayout
    {
        internal string Text;
        internal int Width, Height, NaturalHeight;
        internal float TextHeight;
        internal float AreaWidth;
        internal readonly List<DisplayTextCell> Cells = new List<DisplayTextCell>();

        internal static DisplayTextLayout Measure(Graphics graphics, Font font, string content, IList<string> items,
            string separator, float dpi, int maxWidth, int maxHeight, bool wrap, string alignment = "center", List<List<string>> rows = null)
        {
            if (rows != null && rows.Count > 0 && separator.IndexOfAny(new char[] { '\r', '\n' }) < 0)
                return MeasureGrid(graphics, font, content, separator, dpi, maxWidth, maxHeight, wrap, alignment, rows);
            DisplayTextLayout result = new DisplayTextLayout();
            using (StringFormat single = CreateFormat(false, alignment))
            using (StringFormat format = CreateFormat(wrap, alignment))
            {
                SizeF natural = graphics.MeasureString(content, font, PointF.Empty, single);
                result.Width = Math.Max((int)(80 * dpi), (int)Math.Ceiling(natural.Width + 28 * dpi));
                if (maxWidth > 0) result.Width = Math.Min(result.Width, Math.Max(80, maxWidth));
                float available = Math.Max(1, result.Width - 20 * dpi);
                result.AreaWidth = available;
                result.Text = wrap ? DisplayLayout.WrapItems(content, items, separator, available,
                    delegate(string value) { return graphics.MeasureString(value, font, PointF.Empty, single).Width; }) : content;
                SizeF measured = wrap ? graphics.MeasureString(result.Text, font, new SizeF(available, 10000), format) : natural;
                result.TextHeight = content.Length == 0 ? 0 : (float)Math.Ceiling(measured.Height);
                result.NaturalHeight = Math.Max((int)(28 * dpi), (int)Math.Ceiling(result.TextHeight + 12 * dpi));
                result.Height = maxHeight > 0 ? Math.Min(result.NaturalHeight, maxHeight) : result.NaturalHeight;
            }
            return result;
        }

        private static DisplayTextLayout MeasureGrid(Graphics graphics, Font font, string content, string separator,
            float dpi, int maxWidth, int maxHeight, bool wrap, string alignment, List<List<string>> rows)
        {
            DisplayTextLayout result = new DisplayTextLayout(); result.Text = content;
            int columns = 0; foreach (List<string> row in rows) columns = Math.Max(columns, row.Count);
            float[] widths = new float[columns];
            using (StringFormat single = CreateFormat(false, "left"))
            using (StringFormat format = CreateFormat(wrap, alignment))
            {
                single.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
                foreach (List<string> row in rows) for (int c = 0; c < row.Count; c++)
                    widths[c] = Math.Max(widths[c], (float)Math.Ceiling(graphics.MeasureString(row[c], font, PointF.Empty, single).Width));
                float gap = separator.Length == 0 ? 0 : (float)Math.Ceiling(graphics.MeasureString(separator, font, PointF.Empty, single).Width);
                float naturalWidth = Math.Max(0, columns - 1) * gap;
                foreach (float width in widths) naturalWidth += width;
                result.Width = Math.Max((int)(80 * dpi), (int)Math.Ceiling(naturalWidth + 28 * dpi));
                if (maxWidth > 0) result.Width = Math.Min(result.Width, Math.Max(80, maxWidth));
                result.AreaWidth = Math.Max(1, result.Width - 20 * dpi);
                if (wrap) for (int c = 0; c < columns; c++) widths[c] = Math.Min(widths[c], result.AreaWidth);
                List<int> starts = new List<int>(); starts.Add(0);
                float groupWidth = 0; int groupStart = 0;
                for (int c = 0; c < columns; c++)
                {
                    if (wrap && c > groupStart && groupWidth + gap + widths[c] > result.AreaWidth)
                    { starts.Add(c); groupStart = c; groupWidth = 0; }
                    groupWidth += (c > groupStart ? gap : 0) + widths[c];
                }
                starts.Add(columns);
                float y = 0;
                foreach (List<string> row in rows) for (int group = 0; group + 1 < starts.Count; group++)
                {
                    int start = starts[group], end = starts[group + 1];
                    if (start >= row.Count) continue;
                    float height = 0, span = 0;
                    for (int c = start; c < end; c++)
                    {
                        span += (c > start ? gap : 0) + widths[c];
                        if (c < row.Count) height = Math.Max(height, (float)Math.Ceiling(
                            graphics.MeasureString(row[c], font, new SizeF(Math.Max(1, widths[c]), 10000), format).Height));
                    }
                    float x = Math.Max(0, result.AreaWidth - span) * AlignmentFactor(alignment);
                    for (int c = start; c < end && c < row.Count; c++)
                    {
                        result.Cells.Add(new DisplayTextCell(row[c], new RectangleF(x, y, widths[c], height), false));
                        x += widths[c];
                        if (c + 1 < end && c + 1 < row.Count)
                        {
                            if (gap > 0) result.Cells.Add(new DisplayTextCell(separator, new RectangleF(x, y, gap, height), true));
                            x += gap;
                        }
                    }
                    y += height;
                }
                result.TextHeight = y;
                result.NaturalHeight = Math.Max((int)(28 * dpi), (int)Math.Ceiling(y + 12 * dpi));
                result.Height = maxHeight > 0 ? Math.Min(result.NaturalHeight, maxHeight) : result.NaturalHeight;
            }
            return result;
        }

        internal void Draw(Graphics graphics, Font font, Brush brush, RectangleF bounds, string alignment, bool wrap, bool alignTop)
        {
            using (StringFormat format = CreateFormat(wrap, alignment))
            {
                if (Cells.Count == 0)
                {
                    if (alignTop) format.LineAlignment = StringAlignment.Near;
                    graphics.DrawString(Text, font, brush, bounds, format); return;
                }
                System.Drawing.Drawing2D.GraphicsState state = graphics.Save();
                graphics.SetClip(bounds, System.Drawing.Drawing2D.CombineMode.Intersect);
                float x = bounds.Left + (bounds.Width - AreaWidth) * AlignmentFactor(alignment);
                float y = bounds.Top + (alignTop ? 0 : (bounds.Height - TextHeight) / 2);
                format.LineAlignment = StringAlignment.Near;
                foreach (DisplayTextCell cell in Cells)
                {
                    format.Alignment = cell.Separator ? StringAlignment.Near :
                        AlignmentFactor(alignment) == 0 ? StringAlignment.Near : AlignmentFactor(alignment) == 1 ? StringAlignment.Far : StringAlignment.Center;
                    RectangleF rect = cell.Bounds; rect.Offset(x, y);
                    graphics.DrawString(cell.Text, font, brush, rect, format);
                }
                graphics.Restore(state);
            }
        }

        private static float AlignmentFactor(string alignment)
        {
            string normalized = AppConfig.NormalizeTextAlignment(alignment);
            return normalized == "left" ? 0 : normalized == "right" ? 1 : .5F;
        }

        internal static StringFormat CreateFormat(bool wrap, string alignment = "center")
        {
            StringFormat format = new StringFormat(StringFormat.GenericTypographic);
            string normalized = AppConfig.NormalizeTextAlignment(alignment);
            format.Alignment = normalized == "left" ? StringAlignment.Near : normalized == "right" ? StringAlignment.Far : StringAlignment.Center;
            format.LineAlignment = StringAlignment.Center;
            format.Trimming = wrap ? StringTrimming.None : StringTrimming.EllipsisCharacter;
            format.FormatFlags = wrap ? 0 : StringFormatFlags.NoWrap;
            return format;
        }
    }

    internal sealed class DisplayTextCell
    {
        internal readonly string Text;
        internal readonly RectangleF Bounds;
        internal readonly bool Separator;
        internal DisplayTextCell(string text, RectangleF bounds, bool separator) { Text = text; Bounds = bounds; Separator = separator; }
    }
}
