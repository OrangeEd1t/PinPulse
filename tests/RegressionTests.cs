using System;
using System.Collections;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace PinPulse
{
    internal static class RegressionTests
    {
        private static int checks;

        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            AppConfig config = new AppConfig();
            config.TaskbarMaxWidth = 320;
            config.WindowMaxHeight = 240;
            MonitorForm form = new MonitorForm(null, config);
            try
            {
                form.Show();
                Application.DoEvents();
                MonitorContent content = new MonitorContent();
                content.Text = "BTC 95000.00   ETH 3500.00";
                form.SetContent(content);
                Check(!(bool)Field(form, "renderDirty"), "text rendered");
                Font font = form.Font;
                for (int i = 0; i < 20; i++) form.ApplyConfig(config);
                Check(Object.ReferenceEquals(font, form.Font), "equal font remains valid");
                Check(font.GetHeight() > 0, "font usable after config changes");
                ContextMenuStrip menu = new ContextMenuStrip();
                form.SetMenu(menu);
                form.SetMenu(new ContextMenuStrip());
                Check(menu.IsDisposed, "old menu disposed");
                content.Images.Add(ImageBytes(Color.SteelBlue));
                form.SetContent(content);
                IList images = (IList)Field(form, "displayImages");
                object firstImage = images[0];
                for (int i = 0; i < 200; i++)
                {
                    form.SetContent(content);
                    form.EnsureShown();
                }
                Check(Object.ReferenceEquals(firstImage, images[0]), "cached image reused");
                Check(!(bool)Field(form, "renderDirty"), "unchanged content stays clean");
                MonitorContent invalid = new MonitorContent();
                invalid.Images.Add(new byte[] { 1, 2, 3 });
                bool rejected = false;
                try { form.SetContent(invalid); } catch (ArgumentException) { rejected = true; }
                Check(rejected && Object.ReferenceEquals(firstImage, images[0]), "decode failure preserves displayed image");
                content.Images[0] = ImageBytes(Color.OrangeRed);
                form.SetContent(content);
                Check(!Object.ReferenceEquals(firstImage, images[0]), "changed image replaced");
                Check(!(bool)Field(form, "renderDirty"), "changed image rendered");
                config.WindowBackgroundTransparent = false;
                config.TaskbarFontSize = 16;
                form.ApplyConfig(config);
                Check(form.Font.Size == 16 && !(bool)Field(form, "renderDirty"), "style changes rendered");
                form.SetText("error", true);
                Check(images.Count == 0 && (bool)Field(form, "displayIsError"), "error clears images");
                form.Hide(); form.Show();
                form.Location = new Point(form.Left + 10, form.Top + 10);
                form.EnsureShown();
                Check(form.Visible && !(bool)Field(form, "renderDirty"), "show and move remain usable");
            }
            finally { form.Dispose(); }
            Check(((IList)Field(form, "displayImages")).Count == 0, "direct disposal clears images");
            Check(!((Timer)Field(form, "visibilityTimer")).Enabled, "direct disposal stops timers");
            Check(((NotifyIcon)Field(form, "notifyIcon")).Visible == false, "direct disposal removes tray icon");
            using (SettingsForm settings = new SettingsForm(config))
            {
                PictureBox preview = (PictureBox)Field(settings, "itemPreviewPictureBox");
                preview.Image = new Bitmap(16, 16);
                settings.Dispose();
                Check(preview.Image == null, "settings disposal releases preview");
                Check(((IList)Field(settings, "ownedFonts")).Count == 0, "settings disposal releases fonts");
            }
            TestCache();
            System.Web.Script.Serialization.JavaScriptSerializer serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
            var fixtures = serializer.DeserializeObject(File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "template-cases.json"))) as System.Collections.Generic.Dictionary<string, object>;
            foreach (object entry in (object[])fixtures["cases"])
            {
                var test = (System.Collections.Generic.Dictionary<string, object>)entry;
                Check(JsonTemplateRenderer.Render((string)test["json"], (string)test["template"]) == (string)test["expected"], "shared template case");
            }
            Check(JsonTemplateRenderer.Render("{\"value\":12.345}", "${$.value:0.00}") == "12.35", "JSON template unchanged");
            Console.WriteLine("Passed " + checks + " checks (" + (IntPtr.Size * 8) + " bit).");
        }

        private static void TestCache()
        {
            AppConfig config = new AppConfig();
            config.Items.Clear();
            ApiItemConfig item = new ApiItemConfig();
            item.Id = "first"; item.Type = ApiItemConfig.TypeHttpStatus;
            // Invalid URI exercises the status error path without any network access.
            item.Url = "invalid://test";
            config.Items.Add(item);
            MonitorService service = new MonitorService();
            service.FetchAsync(config).Result.ToString();
            IDictionary cache = (IDictionary)Field(service, "cachedItems");
            Check(cache.Count == 1, "status cached");
            item.Id = "second";
            service.FetchAsync(config).Result.ToString();
            Check(cache.Count == 1 && cache.Contains("second"), "removed item cache evicted");
            item.Enabled = false;
            try { service.FetchAsync(config).Wait(); } catch (AggregateException) { }
            Check(cache.Count == 0, "disabled item cache evicted");
        }

        private static byte[] ImageBytes(Color color)
        {
            using (Bitmap bitmap = new Bitmap(512, 512))
            using (Graphics graphics = Graphics.FromImage(bitmap))
            using (MemoryStream stream = new MemoryStream())
            {
                graphics.Clear(color);
                bitmap.Save(stream, ImageFormat.Png);
                return stream.ToArray();
            }
        }

        private static object Field(object target, string name)
        {
            return target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception("Failed: " + message);
            checks++;
        }
    }
}
