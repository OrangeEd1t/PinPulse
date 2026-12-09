using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Web.Script.Serialization;
using System.Runtime.InteropServices;

namespace PinPulse
{
    internal static class RenderParityTests
    {
        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                typeof(Program).GetMethod("EnableDpiAwareness", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
                if (args[0] == "--live-preview")
                {
                    VerifyLiveWindow(new IntPtr(Int64.Parse(args[1])), args[2]); return 0;
                }
                if (args[0] == "--preview")
                {
                    IntPtr owner = new IntPtr(Int64.Parse(args[1]));
                    DisplayPreviewSnapshot snapshot = DisplayPreviewSnapshot.Read(owner);
                    if (snapshot == null || snapshot.Values["ITEM:JSON"] != "Value 12.35") throw new Exception("Native preview readings were not received.");
                    using (SettingsForm settings = new SettingsForm(AppConfig.Load(args[2]), owner))
                    {
                        DisplayPreviewControl preview = (DisplayPreviewControl)typeof(SettingsForm)
                            .GetField("styledPreview", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(settings);
                        if (preview.Content != "Value 12.35" || preview.LayoutDpiScale != snapshot.DpiScale)
                            throw new Exception("Settings preview does not use native values/DPI.");
                    }
                    Console.WriteLine("Passed native-to-32-bit-settings preview snapshot check.");
                    return 0;
                }
                object[] cases = (object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(args[0]));
                foreach (Dictionary<string, object> test in cases)
                {
                    float dpi = Convert.ToSingle(test["dpi"]);
                    var keys = Strings((object[])test["keys"]); var values = Strings((object[])test["values"]);
                    var rows = new List<List<string>>();
                    foreach (object[] row in (object[])test["rows"]) rows.Add(Strings(row));
                    var resolvedRows = new List<List<string>>();
                    string text = DisplayLayout.Render("{items}", "   ", rows, keys, values, DateTime.Now, null, resolvedRows);
                    if (text != (string)test["content"]) throw new Exception("Native and managed field order differ.");
                    using (Bitmap bitmap = MeasurementBitmap(dpi))
                    using (Graphics graphics = Graphics.FromImage(bitmap))
                    using (Font font = new Font("Malgun Gothic", 9 * dpi * 96 / 72F, FontStyle.Regular, GraphicsUnit.Pixel))
                    {
                        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                        DisplayTextLayout layout = DisplayTextLayout.Measure(graphics, font, text, values, "   ", dpi,
                            Convert.ToInt32(test["maxWidth"]), Convert.ToInt32(test["maxHeight"]), (bool)test["wrap"], (string)test["alignment"], resolvedRows);
                        if (layout.Text != (string)test["text"] || layout.Width != Convert.ToInt32(test["width"]) ||
                            layout.Height != Convert.ToInt32(test["height"]) || layout.NaturalHeight != Convert.ToInt32(test["naturalHeight"]))
                            throw new Exception("Native/preview geometry differs for " + new JavaScriptSerializer().Serialize(test));
                        object[] cells = (object[])test["cells"];
                        if (cells.Length != layout.Cells.Count) throw new Exception("Native/preview cell counts differ.");
                        for (int i = 0; i < cells.Length; i++)
                        {
                            var cell = (Dictionary<string, object>)cells[i];
                            DisplayTextCell actual = layout.Cells[i];
                            if (actual.Text != (string)cell["text"] || actual.Separator != (bool)cell["separator"] ||
                                Math.Abs(actual.Bounds.X - Convert.ToSingle(cell["x"])) > .01F ||
                                Math.Abs(actual.Bounds.Y - Convert.ToSingle(cell["y"])) > .01F ||
                                Math.Abs(actual.Bounds.Width - Convert.ToSingle(cell["width"])) > .01F ||
                                Math.Abs(actual.Bounds.Height - Convert.ToSingle(cell["height"])) > .01F)
                                throw new Exception("Native/preview cell placement differs.");
                        }
                    }
                }
                Console.WriteLine("Passed " + cases.Length + " native/preview geometry comparisons (100%, 150%, 200% DPI).");
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
        }

        private static List<string> Strings(object[] source)
        {
            var values = new List<string>(); foreach (string value in source) values.Add(value); return values;
        }

        private static Bitmap MeasurementBitmap(float dpi)
        {
            Bitmap bitmap = new Bitmap(1, 1); bitmap.SetResolution(96 * dpi, 96 * dpi); return bitmap;
        }

        private static void VerifyLiveWindow(IntPtr owner, string directory)
        {
            AppConfig config = AppConfig.Load(directory);
            using (SettingsForm settings = new SettingsForm(config, owner))
            {
                DisplayPreviewControl preview = (DisplayPreviewControl)typeof(SettingsForm)
                    .GetField("styledPreview", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(settings);
                for (int attempt = 0; attempt < 5; attempt++)
                {
                    DisplayPreviewSnapshot snapshot = DisplayPreviewSnapshot.Read(owner);
                    if (snapshot == null) throw new Exception("Resident process does not offer preview data.");
                    typeof(SettingsForm).GetMethod("UpdateStyledPreview", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(settings, null);
                    var keys = new List<string>(); var values = new List<string>();
                    for (int i = 0; i < config.Items.Count; i++) if (config.Items[i].Enabled && !config.IsDisplayFieldExcluded("item:" + config.Items[i].EffectiveId(i)))
                        keys.Add("item:" + config.Items[i].EffectiveId(i));
                    foreach (string metric in HardwareConfig.Metrics) if (config.Hardware.IsEnabled(metric) && !config.IsDisplayFieldExcluded("hardware:" + metric)) keys.Add("hardware:" + metric);
                    foreach (string key in keys)
                    {
                        string value;
                        if (!snapshot.Values.TryGetValue(key, out value))
                            throw new Exception("Live snapshot is missing " + key + "; available: " + String.Join(", ", snapshot.Values.Keys));
                        values.Add(value);
                    }
                    var resolvedRows = new List<List<string>>();
                    string text = DisplayLayout.Render(config.DisplayTemplate, config.ItemSeparator, config.DisplayRows, keys, values, DateTime.Now, null, resolvedRows);
                    Rect actual;
                    if (!GetWindowRect(owner, out actual)) throw new Exception("Cannot read floating-window bounds.");
                    DisplayPreviewSnapshot after = DisplayPreviewSnapshot.Read(owner);
                    if (after == null || after.Sequence != snapshot.Sequence) continue;
                    if (preview.Content != text) throw new Exception("Live preview field order/content differs from saved layout.");
                    using (Bitmap bitmap = MeasurementBitmap(snapshot.DpiScale))
                    using (Graphics graphics = Graphics.FromImage(bitmap))
                    using (Font font = new Font(config.TaskbarFontFamily, config.TaskbarFontSize * snapshot.DpiScale * 96 / 72F,
                        config.TaskbarFontBold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
                    {
                        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                        DisplayTextLayout layout = DisplayTextLayout.Measure(graphics, font, preview.Content, values,
                            AppConfig.DecodeTextEscapes(config.ItemSeparator), snapshot.DpiScale, config.TaskbarMaxWidth, config.WindowMaxHeight, config.WindowTextWrap, config.WindowTextAlignment, resolvedRows);
                        if (layout.Width != actual.Right-actual.Left || layout.Height != actual.Bottom-actual.Top)
                            throw new Exception("Actual floating window " + (actual.Right-actual.Left) + "x" + (actual.Bottom-actual.Top) +
                                " differs from preview " + layout.Width + "x" + layout.Height);
                        Console.WriteLine("Passed installed floating-window/preview content, order and size check: " + layout.Width + " x " + layout.Height + " px.");
                        return;
                    }
                }
                throw new Exception("Readings changed during every comparison; retry when stable.");
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out Rect bounds);
    }
}
