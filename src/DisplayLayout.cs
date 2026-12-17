using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace PinPulse
{
    // References use stable item IDs, independent of names and source-list order.
    internal static class DisplayLayout
    {
        internal static bool IsOneItemPerLine(string separator)
        {
            return separator == "\n" || separator == "\r\n";
        }

        internal static string WrapItems(string text, IList<string> items, string separator, float width, Func<string, float> measure)
        {
            if (items.Count == 0 || width <= 0) return text;
            System.Text.StringBuilder output = new System.Text.StringBuilder();
            string line = "";
            for (int pos = 0; pos < text.Length;)
            {
                string item = null;
                foreach (string value in items)
                    if (!String.IsNullOrEmpty(value) && value.IndexOf('\n') < 0 && value.IndexOf('\r') < 0 &&
                        (item == null || value.Length > item.Length) && pos + value.Length <= text.Length &&
                        String.CompareOrdinal(text, pos, value, 0, value.Length) == 0) item = value;
                if (item == null)
                {
                    char ch = text[pos++]; output.Append(ch);
                    line = ch == '\n' || ch == '\r' ? "" : line + ch;
                    continue;
                }
                if (line.Trim().Length > 0 && measure(line + item) > width)
                {
                    if (!String.IsNullOrEmpty(separator) && separator.IndexOf('\n') < 0 && line.EndsWith(separator, StringComparison.Ordinal))
                        output.Length -= separator.Length;
                    output.Append('\n'); line = "";
                }
                output.Append(item); line += item; pos += item.Length;
            }
            return output.ToString();
        }

        internal static string Render(string template, string separator, List<List<string>> rows,
            IList<string> keys, IList<string> values, DateTime now, ICollection<string> excludedFields = null,
            List<List<string>> resolvedRows = null)
        {
            if (resolvedRows != null) resolvedRows.Clear();
            string normalizedTemplate = AppConfig.DecodeTextEscapes(String.IsNullOrEmpty(template) ? "{items}" : template);
            bool captureRows = resolvedRows != null && normalizedTemplate == "{items}";
            if (excludedFields != null && excludedFields.Count > 0)
            {
                HashSet<string> excluded = new HashSet<string>(excludedFields, StringComparer.OrdinalIgnoreCase);
                List<string> visibleKeys = new List<string>(), visibleValues = new List<string>();
                for (int i = 0; i < keys.Count; i++) if (!excluded.Contains(keys[i]))
                { visibleKeys.Add(keys[i]); visibleValues.Add(values[i]); }
                keys = visibleKeys; values = visibleValues;
            }
            separator = AppConfig.DecodeTextEscapes(separator);
            string joined = String.Join(separator, new List<string>(values).ToArray());
            if (rows != null && rows.Count > 0)
            {
                Dictionary<string, string> fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < keys.Count; i++) fields[keys[i]] = values[i];
                fields["time"] = now.ToString("HH:mm:ss");
                fields["date"] = now.ToString("yyyy-MM-dd");
                fields["count"] = values.Count.ToString();
                HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                List<string> lines = new List<string>();
                foreach (List<string> row in rows)
                {
                    List<string> line = new List<string>();
                    foreach (string key in row)
                    {
                        string value;
                        if (fields.TryGetValue(key, out value) && used.Add(key) && value.Length > 0) line.Add(value);
                    }
                    // Disabled/deleted items must not leave empty phantom rows.
                    if (line.Count > 0)
                    {
                        lines.Add(String.Join(separator, line.ToArray()));
                        if (captureRows) resolvedRows.Add(line);
                    }
                }
                List<string> remaining = new List<string>();
                for (int i = 0; i < keys.Count; i++) if (used.Add(keys[i]) && values[i].Length > 0) remaining.Add(values[i]);
                if (remaining.Count > 0)
                {
                    lines.Add(String.Join(separator, remaining.ToArray()));
                    if (captureRows) resolvedRows.Add(remaining);
                }
                joined = String.Join("\n", lines.ToArray());
            }
            string items = joined;
            // One pass: API content containing tokens stays literal.
            return Regex.Replace(normalizedTemplate,
                @"\{(items|count|date|time)\}", delegate(Match match)
                {
                    switch (match.Groups[1].Value)
                    {
                        case "items": return items;
                        case "count": return values.Count.ToString();
                        case "date": return now.ToString("yyyy-MM-dd");
                        default: return now.ToString("HH:mm:ss");
                    }
                });
        }
    }
}
