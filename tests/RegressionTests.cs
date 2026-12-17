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
            try { Run(); }
            catch (Exception error)
            {
                Console.Error.WriteLine(error.GetType().FullName);
                Console.Error.WriteLine(error.Message);
                Console.Error.WriteLine(error.StackTrace);
                Environment.Exit(1);
            }
        }

        private static void Run()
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
            TestItemTimingSettings();
            TestSettingsFieldInteraction();
            TestSettingsScrollingAndPopup();
            TestCache();
            TestHardware();
            TestDisplayLayout();
            TestTaskbarDisplayMode();
            TestLayoutDragging();
            TestLayoutFieldRemoval();
            double leftInk = AlignmentInkCenter("left"), centerInk = AlignmentInkCenter("center"), rightInk = AlignmentInkCenter("right");
            Check(leftInk + .5 < centerInk && centerInk + .5 < rightInk, "alignment moves actual preview text left, center and right");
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

        private static void TestTaskbarDisplayMode()
        {
            Rectangle horizontal = new Rectangle(-1200, 900, 1000, 44);
            Size size = new Size(180, 30);
            Check(TaskbarPlacement.Constrain(horizontal, size, new Point(-3000, -500)) == new Point(-1200, 907), "horizontal drag clamps left and locks vertical axis");
            Check(TaskbarPlacement.Constrain(horizontal, size, new Point(3000, 3000)) == new Point(-380, 907), "horizontal drag clamps right");
            Rectangle vertical = new Rectangle(0, -1000, 48, 900);
            Check(TaskbarPlacement.Constrain(vertical, new Size(40, 80), new Point(900, -2000)) == new Point(4, -1000), "vertical drag clamps top and locks horizontal axis");
            Check(TaskbarPlacement.Constrain(vertical, new Size(40, 80), new Point(-900, 2000)) == new Point(4, -180), "vertical drag clamps bottom");
            string directory = Path.Combine(Path.GetTempPath(), "PinPulse-taskbar-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                File.WriteAllText(Path.Combine(directory, "config.json"), "{}");
                AppConfig config = AppConfig.Load(directory);
                Check(config.WindowDisplayMode == "floating", "legacy configs keep draggable mode");
                config.WindowLeft = 180; config.WindowTop = 180;
                using (SettingsForm settings = new SettingsForm(config))
                {
                    settings.Show(); Application.DoEvents(); Invoke(settings, "SelectSettingsPage", 1);
                    ComboBox mode = (ComboBox)Field(settings, "windowDisplayModeComboBox");
                    Check(mode.Visible && mode.Items.Count == 2 && mode.SelectedIndex == 0, "display mode selector is on display page");
                    mode.SelectedIndex = 1;
                    using (Bitmap preview = new Bitmap(settings.Width, settings.Height))
                    {
                        settings.DrawToBitmap(preview, settings.ClientRectangle);
                        preview.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "taskbar-settings-preview.png"));
                    }
                    Invoke(settings, "SaveButtonClick", null, EventArgs.Empty);
                    Check(config.WindowDisplayMode == "taskbar", "settings save taskbar mode");
                }
                config.Save(directory);
                config = AppConfig.Load(directory);
                Check(config.WindowDisplayMode == "taskbar" && config.WindowLeft == 180 && config.WindowTop == 180, "mode and floating position survive config round trip");
                config.Items.Clear(); // Keep this window test local; no API requests.
                using (MonitorForm form = new MonitorForm(directory, config))
                {
                    form.Show(); Application.DoEvents(); form.EnsureShown();
                    Rectangle area = TaskbarPlacement.AvailableArea();
                    Check(area.IsEmpty ? !form.Visible : area.Contains(form.Bounds), "fixed window fits taskbar or hides when unavailable");
                    // MouseDown also has a separate drag path from native hit testing.
                    Invoke(form, "DragMouseDown", form, new MouseEventArgs(MouseButtons.Left, 1, 5, 5, 0));
                    Check((bool)Field(form, "dragging") == !area.IsEmpty, "taskbar mode allows dragging when taskbar is available");
                    Invoke(form, "DragMouseUp", form, new MouseEventArgs(MouseButtons.Left, 1, 5, 5, 0));
                    if (!area.IsEmpty)
                    {
                        Point constrained = (Point)Invoke(form, "ConstrainTaskbarDrag", new Point(area.Left - 1000, area.Top - 1000));
                        form.Location = constrained;
                        Invoke(form, "SaveWindowPosition");
                        int offset = config.TaskbarPositionOffset;
                        Check(area.Contains(form.Bounds), "drag cannot leave taskbar");
                        Check(AppConfig.Load(directory).TaskbarPositionOffset == offset, "taskbar drag position is persisted separately");
                        form.ApplyConfig(config);
                        Check(form.Location == constrained, "content and settings updates retain dragged taskbar position");
                    }
                    Invoke(form, "SaveWindowPosition");
                    Check(config.WindowLeft == 180 && config.WindowTop == 180, "fixed mode keeps saved floating position");
                    Invoke(form, "ToggleWindow"); form.EnsureShown();
                    Check(!form.Visible, "manual hide survives fixed mode visibility checks");
                    Invoke(form, "ToggleWindow");
                    config.WindowDisplayMode = "floating"; form.ApplyConfig(config);
                    Check(form.Location == new Point(180, 180) && form.Visible, "switching back restores floating position and visibility");
                }
                File.WriteAllText(Path.Combine(directory, "config.json"), "{\"windowDisplayMode\":\"invalid\"}");
                Check(AppConfig.Load(directory).WindowDisplayMode == "floating", "unknown mode falls back to floating");
            }
            finally { Directory.Delete(directory, true); }
        }

        private static void TestItemTimingSettings()
        {
            foreach (string language in new string[] { "zh-CN", "en" })
            {
                AppConfig config = new AppConfig();
                config.Language = language;
                config.RefreshSeconds = 47;
                config.RequestTimeoutSeconds = 19;
                ApiItemConfig inherited = new ApiItemConfig();
                inherited.Url = "https://example.com";
                inherited.TimeoutSeconds = 7;
                config.Items.Clear();
                config.Items.Add(inherited);
                using (SettingsForm settings = new SettingsForm(config))
                {
                    settings.Show();
                    Application.DoEvents();
                    var items = (System.Collections.Generic.List<ApiItemConfig>)Field(settings, "editingItems");
                    Check(items[0].IntervalSeconds == 47 && items[0].TimeoutSeconds == 7,
                        "legacy inherited interval and explicit timeout preserved");
                    Check(inherited.IntervalSeconds == 0, "opening settings leaves original config unchanged");
                    var pages = (System.Collections.Generic.List<Panel>)Field(settings, "settingsPages");
                    foreach (Panel page in pages) Check(page.Tag == null, "settings pages have no descriptions");
                    Check(pages[0].Contains((Control)Field(settings, "languageComboBox")) &&
                        pages[0].Contains((Control)Field(settings, "startWithWindowsCheckBox")) &&
                        !pages[0].Contains((Control)Field(settings, "itemIntervalNumeric")),
                        "general page contains language and startup settings without item timings");
                    Invoke(settings, "SelectSettingsPage", 3);
                    Invoke(settings, "AddCustomButtonClick", null, EventArgs.Empty);
                    var interval = (NumericUpDown)Field(settings, "itemIntervalNumeric");
                    var timeout = (NumericUpDown)Field(settings, "itemTimeoutNumeric");
                    Check(interval.Visible && timeout.Visible && interval.Enabled && timeout.Enabled,
                        "per-item timings are directly editable");
                    Check(interval.Value == 10 && timeout.Value == 5, "new API item defaults ignore legacy global timings");
                    interval.Value = 23;
                    timeout.Value = 9;
                    Invoke(settings, "SaveCurrentEditor", false);
                    Invoke(settings, "AddCustomButtonClick", null, EventArgs.Empty);
                    Check(items[1].IntervalSeconds == 23 && items[1].TimeoutSeconds == 9,
                        "custom per-item timings survive changing selection");
                    Check(interval.Value == 10 && timeout.Value == 5, "each added API item starts with fixed defaults");
                    var serialized = items[1].ToDictionary();
                    Check((int)serialized["intervalSeconds"] == 23 && (int)serialized["timeoutSeconds"] == 9,
                        "per-item timings persist explicitly");
                }
            }
        }

        private static void TestSettingsFieldInteraction()
        {
            using (SettingsForm settings = new SettingsForm(new AppConfig()))
            {
                settings.Show(); Application.DoEvents(); Invoke(settings, "SelectSettingsPage", 3);
                NumericUpDown number = (NumericUpDown)Field(settings, "itemIntervalNumeric");
                SettingsField frame = (SettingsField)number.Parent;
                Button increase = null, decrease = null;
                foreach (Control control in frame.Controls)
                {
                    if (control.AccessibleName == "Increase value") increase = (Button)control;
                    if (control.AccessibleName == "Decrease value") decrease = (Button)control;
                }
                Check(increase != null && decrease != null, "numeric fields expose accessible stepper buttons");
                number.Value = 20; increase.PerformClick();
                Check(number.Value == 21, "plus button increments the native numeric value");
                decrease.PerformClick();
                Check(number.Value == 20, "minus button decrements the native numeric value");
                number.Value = number.Maximum;
                Check(!increase.Enabled && decrease.Enabled, "increment is disabled at the upper bound");
                number.Value = number.Minimum;
                Check(!decrease.Enabled && increase.Enabled, "decrement is disabled at the lower bound");
                number.Text = "37"; number.UpButton();
                Check(number.Value == 38, "typed numeric input is committed before incrementing");
                number.Enabled = false;
                Check(!increase.Enabled && !decrease.Enabled, "disabled numeric input disables both stepper buttons");
                number.Enabled = true;
                foreach (string name in new string[] { "windowMaxWidthNumeric", "taskbarFontSizeNumeric", "hardwareRefreshNumeric", "itemIntervalNumeric", "itemTimeoutNumeric" })
                {
                    NumericUpDown input = (NumericUpDown)Field(settings, name);
                    foreach (Control child in input.Controls)
                        if (child is TextBox)
                            Check(Math.Abs(2 * (input.Left + child.Left) + child.Width - input.Parent.Width) <= 1,
                                "numeric editor is centered in its visible field: " + name);
                }
                TextBox url = (TextBox)Field(settings, "itemUrlTextBox");
                url.Focus(); Application.DoEvents();
                Check(url.Parent.ContainsFocus, "native text focus reaches the field frame");
                url.Text = "https://example.com"; url.Select(8, 7); url.SelectedText = "测试";
                Check(url.Text == "https://测试.com", "styled text input preserves Unicode selection editing");
                ((CheckBox)Field(settings, "advancedRequestCheckBox")).Checked = true;
                ComboBox method = (ComboBox)Field(settings, "itemMethodComboBox");
                method.SelectedItem = "POST";
                TextBox body = (TextBox)Field(settings, "itemBodyTextBox");
                Check(body.Visible && body.Parent.Visible, "POST reveals the body editor with its frame");
                method.SelectedItem = "GET";
                Check(!body.Visible && !body.Parent.Visible, "GET hides the body editor and its frame together");
            }
        }

        private static void TestSettingsScrollingAndPopup()
        {
            SettingsComboPopup popup = null;
            using (SettingsForm settings = new SettingsForm(new AppConfig()))
            {
                settings.Show(); Application.DoEvents(); Invoke(settings, "SelectSettingsPage", 1);
                SettingsComboBox combo = (SettingsComboBox)Field(settings, "taskbarFontFamilyComboBox");
                int original = combo.SelectedIndex;
                combo.DroppedDown = true; Application.DoEvents();
                Check(combo.DroppedDown, "selectors open the shared popup through the normal ComboBox API");
                popup = (SettingsComboPopup)typeof(SettingsComboBox).GetField("popup", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(combo);
                object surface = Field(popup, "surface");
                ListBox options = (ListBox)Field(surface, "list");
                Check(PopupRowsHaveText(options), "every visible row in a long popup renders its option text");
                int hoverIndex = options.TopIndex == original ? options.TopIndex + 1 : options.TopIndex;
                Rectangle hoverRow = options.GetItemRectangle(hoverIndex);
                int navigationIndex = options.SelectedIndex, redraws = 0;
                bool wholeListRepainted = false;
                InvalidateEventHandler trackRedraw = delegate(object sender, InvalidateEventArgs e)
                {
                    redraws++;
                    if (e.InvalidRect.Height > hoverRow.Height) wholeListRepainted = true;
                };
                options.Invalidated += trackRedraw;
                Invoke(options, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, 12, hoverRow.Top + hoverRow.Height / 2, 0));
                Check(options.SelectedIndex == navigationIndex && redraws > 0 && !wholeListRepainted, "hover repaints only the affected row without changing native selection");
                Check(PopupRowColor(options, hoverIndex).ToArgb() == SettingsTheme.SurfaceVariant.ToArgb(), "moving over an option paints its hover background");
                int previousRedraws = redraws;
                Invoke(options, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, 13, hoverRow.Top + hoverRow.Height / 2, 0));
                Check(redraws == previousRedraws, "moving within one option does not repaint the list repeatedly");
                Invoke(options, "OnMouseLeave", EventArgs.Empty);
                Check(!wholeListRepainted, "clearing hover does not repaint the entire option list");
                options.Invalidated -= trackRedraw;
                Check(PopupRowColor(options, hoverIndex).ToArgb() == SettingsTheme.Surface.ToArgb(), "leaving the option list clears the hover background");
                Check(PopupRowColor(options, original).ToArgb() == SettingsTheme.Selection.ToArgb(), "leaving the list preserves the committed option highlight");
                SettingsScrollBar popupBar = (SettingsScrollBar)Field(surface, "bar");
                Check(popupBar.Visible == (combo.Items.Count > combo.MaxDropDownItems), "long option lists expose a scrollbar only when needed");
                Invoke(surface, "HandleKey", Keys.End);
                Check(combo.SelectedIndex == original && popupBar.Position > 0, "keyboard navigation scrolls long lists without committing a value");
                Invoke(surface, "HandleKey", Keys.Enter);
                Check(combo.SelectedIndex == combo.Items.Count - 1 && !combo.DroppedDown, "Enter commits the highlighted option and closes the popup");
                combo.DroppedDown = true; Application.DoEvents();
                Invoke(surface, "HandleKey", Keys.Home); Invoke(surface, "HandleKey", Keys.Escape);
                Check(combo.SelectedIndex == combo.Items.Count - 1 && !combo.DroppedDown, "Escape cancels popup navigation without changing the selected value");
                combo.SelectedIndex = original;
                Invoke(settings, "SelectSettingsPage", 3);
                SettingsTextBox result = (SettingsTextBox)Field(settings, "itemPreviewTextBox");
                string[] lines = new string[60];
                for (int i = 0; i < lines.Length; i++) lines[i] = "Result " + i + ": example data";
                result.Text = String.Join(Environment.NewLine, lines); Application.DoEvents();
                var resultBar = (SettingsScrollBar)Field(result.Parent, "textScroll");
                Check(resultBar.Visible && result.ScrollBars == ScrollBars.None, "long test results use the shared scrollbar without native arrow buttons");
                Check(result.ClientSize.Width >= 500 && result.ClientSize.Height / result.Font.Height >= 8, "test results provide a wider viewport with at least eight visible lines");
                result.ScrollToLine(25); Application.DoEvents();
                Check(result.FirstLine > 0 && resultBar.Position == result.FirstLine, "text scrolling keeps the custom thumb synchronized");
                result.ScrollToLine(0);
                Message wheel = Message.Create(result.Handle, 0x20A, new IntPtr(-120 << 16), IntPtr.Zero);
                typeof(SettingsTextBox).GetMethod("WndProc", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(result, new object[] { wheel });
                Check(result.FirstLine > 0 && resultBar.Position == result.FirstLine, "mouse wheel scrolls multiline results with native scrollbars hidden");
                result.Text = "Short result"; Application.DoEvents();
                Check(!resultBar.Visible && result.FirstLine == 0, "short results hide the scrollbar and reset the scroll position");
                Button menuAnchor = new Button { Text = "Add content" };
                settings.Controls.Add(menuAnchor);
                int chosen = -1;
                SettingsComboPopup choices = SettingsComboPopup.ShowChoices(menuAnchor,
                    new System.Collections.Generic.List<string>(new string[] { "First", "Second" }),
                    delegate(int index) { chosen = index; menuAnchor.Dispose(); });
                Application.DoEvents();
                object choiceSurface = Field(choices, "surface");
                Check(PopupRowsHaveText((ListBox)Field(choiceSurface, "list")), "both rows of a short popup render their option text");
                Invoke(choiceSurface, "HandleKey", Keys.Home); Invoke(choiceSurface, "HandleKey", Keys.Down);
                Invoke(choiceSurface, "HandleKey", Keys.Enter); Application.DoEvents();
                Check(chosen == 1 && choices.IsDisposed, "action menus commit choices and dispose safely when their owner is rebuilt");
                Invoke(settings, "SelectSettingsPage", 1);
                combo.DroppedDown = true; Application.DoEvents();
            }
            Check(popup != null && popup.IsDisposed, "disposing settings closes and disposes an open selector popup");
        }

        private static bool PopupRowsHaveText(ListBox list)
        {
            using (Bitmap image = new Bitmap(list.ClientSize.Width, list.ClientSize.Height))
            {
                list.DrawToBitmap(image, list.ClientRectangle);
                int rows = Math.Min(list.Items.Count - list.TopIndex, list.ClientSize.Height / list.ItemHeight);
                for (int i = 0; i < rows; i++)
                {
                    Rectangle bounds = list.GetItemRectangle(list.TopIndex + i);
                    bool text = false;
                    for (int y = Math.Max(0, bounds.Top); y < Math.Min(image.Height, bounds.Bottom) && !text; y++)
                        for (int x = 12; x < image.Width - 50; x++)
                        {
                            Color pixel = image.GetPixel(x, y);
                            if (pixel.R < 160 && pixel.G < 160 && pixel.B < 160) { text = true; break; }
                        }
                    if (!text) return false;
                }
                return rows > 0;
            }
        }

        private static Color PopupRowColor(ListBox list, int index)
        {
            using (Bitmap image = new Bitmap(list.ClientSize.Width, list.ClientSize.Height))
            {
                list.DrawToBitmap(image, list.ClientRectangle);
                Rectangle row = list.GetItemRectangle(index);
                return image.GetPixel(5, row.Top + row.Height / 2);
            }
        }

        private static FlowLayoutPanel LayoutChips(SettingsForm settings, int row)
        {
            Panel rows = (Panel)Field(settings, "rowsPanel");
            foreach (Control control in rows.Controls[row].Controls)
                if (control is FlowLayoutPanel) return (FlowLayoutPanel)control;
            throw new InvalidOperationException("Field grid not found");
        }

        private static void ClickLayoutRemove(SettingsForm settings, string key)
        {
            int row = (int)Invoke(settings, "FindLayoutRow", key);
            foreach (Control chip in LayoutChips(settings, row).Controls)
            {
                if ((string)chip.Tag != key) continue;
                Button delete = (Button)chip.Controls[0];
                Check(delete.Enabled && delete.Right <= chip.Width && delete.Top < chip.Height / 2 &&
                    !String.IsNullOrEmpty(delete.AccessibleName), "field has accessible remove icon at top right");
                delete.PerformClick();
                return;
            }
            throw new InvalidOperationException("Field not found: " + key);
        }

        private static void DropLayoutField(SettingsForm settings, string key, int row, int targetIndex, bool after, bool gap)
        {
            FlowLayoutPanel chips = LayoutChips(settings, row);
            Control target = chips.Controls[targetIndex];
            Point point = gap ? new Point(target.Left - 2, target.Top + target.Height / 2) :
                new Point(after ? target.Right - 2 : target.Left + 2, target.Top + target.Height / 2);
            Point screen = chips.PointToScreen(point);
            Type dragType = typeof(SettingsForm).GetNestedType("LayoutDrag", BindingFlags.NonPublic);
            object drag = Activator.CreateInstance(dragType, BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { key }, null);
            DataObject data = new DataObject(); data.SetData(dragType, drag);
            DragEventArgs args = new DragEventArgs(data, 1, screen.X, screen.Y, DragDropEffects.Move, DragDropEffects.None);
            Control receiver = gap ? chips : target;
            Invoke(receiver, "OnDragEnter", args);
            args.Effect = DragDropEffects.None;
            Invoke(receiver, "OnDragOver", args);
            Check(args.Effect == DragDropEffects.Move, "drag remains accepted while moving over a drop target");
            Invoke(receiver, "OnDragDrop", args);
            Application.DoEvents();
        }

        private static void TestLayoutDragging()
        {
            AppConfig config = new AppConfig();
            config.DisplayRows.Add(new System.Collections.Generic.List<string>(new string[] { "item:btc", "item:eth", "time", "date", "count" }));
            config.DisplayRows.Add(new System.Collections.Generic.List<string>());
            using (SettingsForm settings = new SettingsForm(config))
            {
                settings.Show(); Application.DoEvents(); Invoke(settings, "SelectSettingsPage", 1);
                var rows = (System.Collections.Generic.List<System.Collections.Generic.List<string>>)Field(settings, "editingRows");
                DropLayoutField(settings, "time", 0, 0, false, false);
                Check(rows[0][0] == "time", "field can move directly to the beginning");
                DropLayoutField(settings, "time", 0, 2, true, false);
                Check(rows[0][2] == "time", "right half of field inserts after it");
                DropLayoutField(settings, "date", 0, 1, false, true);
                Check(rows[0][1] == "date", "gap inserts at pointer position rather than appending");
                DropLayoutField(settings, "count", 0, 0, false, false);
                Check(rows[0][0] == "count", "wrapped field moves backward to the first line");
                DropLayoutField(settings, "count", 0, 4, true, false);
                Check(rows[0][4] == "count", "field moves forward to the end of a wrapped line");
                DropLayoutField(settings, "count", 0, 4, false, false);
                Check(rows[0][4] == "count", "dropping on itself preserves order");
                Invoke(settings, "MoveLayoutField", "time", 1, null);
                DropLayoutField(settings, "count", 1, 0, false, false);
                Check(rows[1][0] == "count" && rows[1][1] == "time", "cross-row drop can insert at the beginning");
                DropLayoutField(settings, "count", 0, 0, false, false);
                Check(rows[0][0] == "count" && rows[1].Count == 1, "cross-row drop can move back to the previous row");
                ClickLayoutRemove(settings, "item:eth");
                Check((int)Invoke(settings, "FindLayoutRow", "item:eth") == -1 && (string)Field(settings, "selectedLayoutKey") == "count",
                    "remove icon deletes its own field without needing to select it");
            }
        }

        private static void TestLayoutFieldRemoval()
        {
            AppConfig config = new AppConfig();
            config.Hardware.MetricsEnabled["cpuUsage"] = true;
            config.DisplayRows.Add(new System.Collections.Generic.List<string>(new string[] { "item:btc", "item:eth" }));
            config.DisplayRows.Add(new System.Collections.Generic.List<string>(new string[] { "hardware:cpuUsage" }));
            using (SettingsForm settings = new SettingsForm(config))
            {
                settings.Show(); Application.DoEvents(); Invoke(settings, "SelectSettingsPage", 1);
                CheckBox enabled = (CheckBox)Field(settings, "itemEnabledCheckBox");
                enabled.Checked = false;
                Invoke(settings, "SaveCurrentEditor", false);
                Invoke(settings, "MoveLayoutField", "item:btc", 0, "item:eth");
                ClickLayoutRemove(settings, "item:btc");
                Invoke(settings, "UpdateDisplayTemplateUi");
                Check((int)Invoke(settings, "FindLayoutRow", "item:btc") == -1, "removed disabled API field stays removed after refresh");

                var hardware = (System.Collections.Generic.Dictionary<string, CheckBox>)Field(settings, "hardwareCheckBoxes");
                hardware["cpuUsage"].Checked = false;
                Invoke(settings, "MoveLayoutField", "hardware:cpuUsage", 1, null);
                ClickLayoutRemove(settings, "hardware:cpuUsage");
                Invoke(settings, "UpdateDisplayTemplateUi");
                Check((int)Invoke(settings, "FindLayoutRow", "hardware:cpuUsage") == -1, "removed disabled hardware field stays removed after refresh");

                enabled.Checked = true;
                hardware["cpuUsage"].Checked = true;
                Check((int)Invoke(settings, "FindLayoutRow", "item:btc") == -1 &&
                    (int)Invoke(settings, "FindLayoutRow", "hardware:cpuUsage") == -1,
                    "explicit removals remain excluded when fields are re-enabled");
                Invoke(settings, "MoveLayoutField", "item:btc", 0, "item:eth");
                Check((int)Invoke(settings, "FindLayoutRow", "item:btc") >= 0, "adding content restores an excluded field");
                ClickLayoutRemove(settings, "item:btc");
                Invoke(settings, "UpdateDisplayTemplateUi");
                Check((int)Invoke(settings, "FindLayoutRow", "item:btc") == -1, "enabled API fields are not automatically re-added after removal");
                Invoke(settings, "MoveLayoutField", "hardware:cpuUsage", 1, null);
                ClickLayoutRemove(settings, "hardware:cpuUsage");
                Check((int)Invoke(settings, "FindLayoutRow", "hardware:cpuUsage") == -1, "enabled hardware fields remain removed");
                Invoke(settings, "MoveLayoutField", "time", 1, null);
                ClickLayoutRemove(settings, "time");
                Check((int)Invoke(settings, "FindLayoutRow", "time") == -1, "metadata fields remain removable");

                Invoke(settings, "SaveCurrentEditor", false);
                config.DisplayRows = (System.Collections.Generic.List<System.Collections.Generic.List<string>>)Invoke(settings, "SelectedDisplayRows");
                config.DisplayExcludedFields = (System.Collections.Generic.List<string>)Invoke(settings, "SelectedExcludedFields");
                config.Items = (System.Collections.Generic.List<ApiItemConfig>)Field(settings, "editingItems");
                config.Hardware = (HardwareConfig)Invoke(settings, "ReadHardwareConfig");
                string directory = Path.Combine(Path.GetTempPath(), "PinPulse-removed-layout-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(directory);
                try
                {
                    config.Save(directory);
                    AppConfig loaded = AppConfig.Load(directory);
                    Check(loaded.Items.Count == 2 && loaded.Items[0].Enabled && loaded.Hardware.IsEnabled("cpuUsage"),
                        "layout removal preserves enabled data-source settings");
                    Check(loaded.IsDisplayFieldExcluded("ITEM:BTC") && loaded.IsDisplayFieldExcluded("hardware:cpuUsage"),
                        "explicit removals survive config serialization");
                    using (SettingsForm reopened = new SettingsForm(loaded))
                    {
                        Check((int)Invoke(reopened, "FindLayoutRow", "item:btc") == -1 &&
                            (int)Invoke(reopened, "FindLayoutRow", "hardware:cpuUsage") == -1,
                            "enabled field removals survive save and reopen");
                    }
                }
                finally { Directory.Delete(directory, true); }
            }
        }

        private static object Invoke(object target, string method, params object[] args)
        {
            return target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, args);
        }

        private static void TestDisplayLayout()
        {
            var keys = new System.Collections.Generic.List<string>(new string[] { "item:btc", "item:eth", "hardware:cpuUsage" });
            var values = new System.Collections.Generic.List<string>(new string[] { "BTC {time}", "ETH 3", "CPU 20%" });
            var rows = new System.Collections.Generic.List<System.Collections.Generic.List<string>>();
            rows.Add(new System.Collections.Generic.List<string>(new string[] { "item:eth", "item:btc", "item:btc" }));
            rows.Add(new System.Collections.Generic.List<string>(new string[] { "hardware:missing" }));
            rows.Add(new System.Collections.Generic.List<string>(new string[] { "time" }));
            DateTime now = new DateTime(2026, 12, 9, 12, 34, 56);
            string rendered = DisplayLayout.Render("[{count}] {items}", " | ", rows, keys, values, now);
            Check(rendered == "[3] ETH 3 | BTC {time}\n12:34:56\nCPU 20%", "rows preserve order, deduplicate, skip missing, append new items and keep literal API tokens");
            Check(DisplayLayout.Render("{items}", "\\n", null, keys, values, now) == "BTC {time}\nETH 3\nCPU 20%", "legacy newline separator remains compatible");
            var excludedFields = new string[] { "ITEM:BTC", "hardware:cpuUsage" };
            Check(DisplayLayout.Render("[{count}] {items}", " | ", rows, keys, values, now, excludedFields) == "[1] ETH 3\n12:34:56",
                "removed fields are omitted from custom rows and visible item count");
            Check(DisplayLayout.Render("{items}", " | ", null, keys, values, now, excludedFields) == "ETH 3",
                "removed fields remain excluded in preset layouts");
            Check(DisplayLayout.Render("{items}", " | ", rows, keys, values, now, keys) == "12:34:56",
                "metadata can remain when every data field is removed");
            var mixedCaseRows = new System.Collections.Generic.List<System.Collections.Generic.List<string>>();
            mixedCaseRows.Add(new System.Collections.Generic.List<string>(new string[] { "item:BTC-USD-SWAP", "ITEM:FEAR-GREED" }));
            Check(DisplayLayout.Render("{items}", "   ", mixedCaseRows,
                new string[] { "item:btc-usd-swap", "item:fear-greed" }, new string[] { "BTC $47414.1", "FGI: 5" }, now) ==
                "BTC $47414.1   FGI: 5", "mixed-case IDs keep their configured row order");
            Check(DisplayLayout.WrapItems("BTC 65000 | ETH 3500", new string[] { "BTC 65000", "ETH 3500" }, " | ", 18,
                delegate(string text) { return text.Length; }) == "BTC 65000\nETH 3500", "width wrapping prefers complete items and removes separator at line boundary");
            Check(DisplayLayout.WrapItems("BTC 65000\nETH 3500", new string[] { "BTC 65000", "ETH 3500" }, " | ", 30,
                delegate(string text) { return text.Length; }) == "BTC 65000\nETH 3500", "width wrapping preserves explicit line breaks");
            AppConfig config = new AppConfig(); config.Language = "zh-CN"; config.DisplayRows = rows;
            Check(config.WindowTextAlignment == "center", "existing configurations keep centered text by default");
            config.WindowTextAlignment = "right";
            string directory = Path.Combine(Path.GetTempPath(), "PinPulse-layout-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                config.Save(directory);
                AppConfig loaded = AppConfig.Load(directory);
                Check(loaded.DisplayRows.Count == 3 && loaded.DisplayRows[0][0] == "item:eth", "custom rows survive config round trip");
                Check(loaded.WindowTextAlignment == "right", "text alignment survives config round trip");
                loaded.DisplayRows.Clear(); loaded.Save(directory);
                Check(!File.ReadAllText(Path.Combine(directory, "config.json")).Contains("displayRows"), "preset mode removes stale custom rows");
                Check(AppConfig.Load(directory).DisplayRows.Count == 0, "legacy configuration uses legacy layout");
            }
            finally { Directory.Delete(directory, true); }

            config.DisplayRows.Clear();
            config.Hardware.MetricsEnabled["cpuUsage"] = true;
            config.Hardware.MetricsEnabled["memoryUsage"] = true;
            using (SettingsForm settings = new SettingsForm(config))
            {
                settings.Show();
                Application.DoEvents();
                Invoke(settings, "SelectSettingsPage", 1);
                Invoke(settings, "SetLayoutMode", 2);
                var editing = (System.Collections.Generic.List<System.Collections.Generic.List<string>>)Field(settings, "editingRows");
                Check(editing.Count == 1 && editing[0].Count == 4, "row editor starts from enabled API and hardware fields");
                Invoke(settings, "AddDisplayRow");
                Invoke(settings, "MoveLayoutField", "hardware:cpuUsage", 1, null);
                Invoke(settings, "MoveLayoutField", "hardware:memoryUsage", 1, null);
                Invoke(settings, "MoveLayoutField", "time", 1, null);
                Check(editing[0].Count == 2 && editing[1].Count == 3, "moving fields changes row assignment");
                Invoke(settings, "RemapLayoutKey", "item:btc", "item:renamed");
                Check(editing[0][0] == "item:renamed", "changing source ID preserves row position");
                Invoke(settings, "RemapLayoutKey", "item:renamed", "item:btc");
                var advanced = (CheckBox)Field(settings, "advancedDisplayCheckBox"); advanced.Checked = true;
                TextBox template = (TextBox)Field(settings, "displayTemplateTextBox");
                Check(template.Multiline && template.AcceptsReturn, "template accepts Enter as a line break");
                template.Text = "Header\r\n{items}";
                template.Select(0, 6); Invoke(settings, "InsertDisplayToken", "{time}");
                Check(template.Text == "{time}\r\n{items}", "token insertion replaces selected text and preserves actual line breaks");
                template.Text = "{items}"; advanced.Checked = false;
                FlowLayoutPanel actions = (FlowLayoutPanel)Field(settings, "rowActions");
                Check(actions.Controls.Count == 1,
                    "row toolbar contains only add row; removal belongs to individual fields");
                Check(((Label)Field(settings, "rowEditingHint")).Text == "拖动调整位置", "row hint uses requested concise wording");
                var preview = (DisplayPreviewControl)Field(settings, "styledPreview");
                Check(preview.Wrap, "custom rows can wrap at the width limit");
                var windowMode = (ComboBox)Field(settings, "windowDisplayModeComboBox");
                Rectangle taskbar = TaskbarPlacement.AvailableArea();
                windowMode.SelectedIndex = 1;
                if (!taskbar.IsEmpty)
                    Check(preview.MaxWidth == taskbar.Width && preview.MaxHeight == taskbar.Height, "taskbar preview uses the actual available width and height");
                windowMode.SelectedIndex = 0;
                Check(preview.MaxWidth == 0 && preview.MaxHeight == 0, "floating preview is free of taskbar dimensions");
                ComboBox alignment = (ComboBox)Field(settings, "textAlignmentComboBox");
                alignment.SelectedIndex = 0;
                Check(preview.Alignment == "left", "left alignment updates preview immediately");
                alignment.SelectedIndex = 2;
                Check(preview.Alignment == "right", "right alignment updates preview immediately");
                alignment.SelectedIndex = 1;
                Check(preview.Content.Contains("\nCPU --") && preview.Content.Contains("内存 --"), "preview uses selected rows");
                ((NumericUpDown)Field(settings, "taskbarFontSizeNumeric")).Value = 18;
                Check(preview.Points == 18, "font size updates preview immediately");
                ((CheckBox)Field(settings, "windowLimitWidthCheckBox")).Checked = true;
                ((NumericUpDown)Field(settings, "windowMaxWidthNumeric")).Value = 260;
                Check(preview.MaxWidth == 260, "width updates preview immediately");
                Panel editor = (Panel)Field(settings, "displayEditorScroll");
                DisplayScrollViewport viewport = (DisplayScrollViewport)editor.Parent;
                Check(editor.ClientSize.Width >= viewport.ClientSize.Width, "native scrollbar gutter is outside the visible viewport");
                int alignmentBefore = alignment.SelectedIndex;
                Check(ScrollDisplay(viewport, alignment, -120) && editor.AutoScrollPosition.Y < 0 && alignment.SelectedIndex == alignmentBefore,
                    "wheel over a closed dropdown scrolls the editor without changing its value");
                int firstOffset = editor.AutoScrollPosition.Y;
                NumericUpDown fontSize = (NumericUpDown)Field(settings, "taskbarFontSizeNumeric");
                decimal fontBefore = fontSize.Value;
                ScrollDisplay(viewport, fontSize, -120);
                Check(editor.AutoScrollPosition.Y < firstOffset && fontSize.Value == fontBefore,
                    "wheel over a numeric input scrolls the editor without changing its value");
                int secondOffset = editor.AutoScrollPosition.Y;
                ScrollDisplay(viewport, alignment, 120);
                Check(editor.AutoScrollPosition.Y > secondOffset,
                    "wheel can scroll the editor back up");
                ScrollDisplay(viewport, alignment, -12000);
                Check(((Control)Field(settings, "windowBackgroundGroup")).Bottom <= editor.ClientSize.Height,
                    "wheel scrolling can reach the final settings card");
                ScrollDisplay(viewport, alignment, 12000);
                Check(editor.AutoScrollPosition.Y == 0, "upward wheel scrolling stops at the top");
                using (Bitmap image = new Bitmap(settings.ClientSize.Width, settings.ClientSize.Height))
                {
                    settings.DrawToBitmap(image, settings.ClientRectangle);
                    image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "display-rows-zh.png"), ImageFormat.Png);
                }
                Invoke(settings, "DeleteDisplayRow", 0);
                Check(editing.Count == 1 && editing[0].Contains("item:btc"), "deleting a row preserves data fields");
                Invoke(settings, "SetLayoutMode", 1);
                Check((string)Invoke(settings, "SelectedItemSeparator") == "\n", "one per line preset uses real newline");
                Check(preview.Wrap && preview.Content.Contains("\nCPU --\n"), "one per line preview keeps its explicit item breaks");
                Check(((System.Collections.Generic.List<System.Collections.Generic.List<string>>)Invoke(settings, "SelectedDisplayRows")).Count == 0, "preset does not retain active custom row configuration");
                Invoke(settings, "SetLayoutMode", 0);
                Check(!preview.Wrap && !preview.Content.Contains("\n"), "horizontal preview disables automatic wrapping at the selected width");
                using (Bitmap image = new Bitmap(settings.ClientSize.Width, settings.ClientSize.Height))
                {
                    settings.DrawToBitmap(image, settings.ClientRectangle);
                    image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "display-horizontal-zh.png"), ImageFormat.Png);
                }
            }
            config.Language = "en-US";
            config.Items[0].Type = ApiItemConfig.TypeCustomApi; config.Items[0].Id = ""; config.Items[0].Name = "";
            using (SettingsForm settings = new SettingsForm(config))
            {
                settings.Show(); Application.DoEvents(); Invoke(settings, "SelectSettingsPage", 1);
                Invoke(settings, "SetLayoutMode", 2);
                var items = (System.Collections.Generic.List<ApiItemConfig>)Field(settings, "editingItems");
                var editing = (System.Collections.Generic.List<System.Collections.Generic.List<string>>)Field(settings, "editingRows");
                string reference = "item:" + items[0].Id;
                Check(items[0].Id.StartsWith("layout-") && editing[0].Contains(reference), "custom rows assign stable IDs to legacy anonymous sources");
                Invoke(settings, "AddDisplayRow");
                Invoke(settings, "MoveLayoutField", reference, 1, null);
                Invoke(settings, "MoveCurrentItem", 1);
                Check(editing[1].Contains(reference), "source reordering preserves custom row assignment");
                ((CheckBox)Field(settings, "advancedDisplayCheckBox")).Checked = true;
                using (Bitmap image = new Bitmap(settings.Width, settings.Height))
                {
                    settings.DrawToBitmap(image, new Rectangle(Point.Empty, settings.Size));
                    image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "display-rows-en.png"), ImageFormat.Png);
                }
            }
            config.Language = "zh-CN";
            using (SettingsForm settings = new SettingsForm(config))
            {
                settings.Show(); Application.DoEvents(); Invoke(settings, "SelectSettingsPage", 1);
                settings.Scale(new SizeF(2, 2));
                settings.Font = (Font)Invoke(settings, "OwnFont", new Font(settings.Font.FontFamily, 18F));
                typeof(SettingsForm).GetField("layoutScale", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(settings, 2F);
                Invoke(settings, "SetLayoutMode", 2);
                Panel rowsPanel = (Panel)Field(settings, "rowsPanel");
                Panel scaledEditor = (Panel)Field(settings, "displayEditorScroll");
                Check(scaledEditor.ClientSize.Width >= scaledEditor.Parent.ClientSize.Width,
                    "native scrollbar remains outside the visible viewport at 200% DPI");
                Size chipSize = Size.Empty;
                foreach (Panel row in rowsPanel.Controls)
                {
                    Label title = null; FlowLayoutPanel chips = null;
                    foreach (Control control in row.Controls)
                    {
                        if (control is Label) title = (Label)control;
                        if (control is FlowLayoutPanel) chips = (FlowLayoutPanel)control;
                    }
                    Check(title != null && title.PreferredHeight > 22 && title.Height >= 52 && title.Height >= title.PreferredHeight,
                        "row title has enough height after 200% DPI rebuild");
                    Check(chips != null && chips.Top > title.Bottom, "row header and fields do not overlap at 200% DPI");
                    foreach (Control chip in chips.Controls)
                    {
                        if (chipSize.IsEmpty) chipSize = chip.Size;
                        Check(chip.Size == chipSize, "all field buttons have the same dimensions at 200% DPI");
                        Check(chip.Right <= chips.Width, "field buttons stay inside their grid at 200% DPI");
                    }
                }
                using (Bitmap image = new Bitmap(settings.Width, settings.Height))
                {
                    settings.DrawToBitmap(image, new Rectangle(Point.Empty, settings.Size));
                    image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "display-rows-200.png"), ImageFormat.Png);
                }
            }
        }

        private static double AlignmentInkCenter(string alignment)
        {
            using (DisplayPreviewControl preview = new DisplayPreviewControl())
            using (Bitmap bitmap = new Bitmap(300, 240))
            {
                preview.Size = bitmap.Size; preview.Content = "ABCDEFG\nX"; preview.Points = 18;
                preview.FontFamilyName = "Segoe UI"; preview.Wrap = false; preview.Alignment = alignment;
                preview.TransparentBackground = false; preview.BackgroundColor = Color.White;
                preview.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                long sum = 0, count = 0;
                for (int y = 0; y < bitmap.Height; y++) for (int x = 0; x < bitmap.Width; x++)
                {
                    Color pixel = bitmap.GetPixel(x, y);
                    if (pixel.A > 0 && pixel.R < 80 && pixel.G < 80 && pixel.B < 80) { sum += x; count++; }
                }
                Check(count > 0, "alignment preview renders visible text");
                return sum / (double)count;
            }
        }

        private static bool ScrollDisplay(DisplayScrollViewport viewport, Control target, int delta)
        {
            Point screen = viewport.PointToScreen(new Point(20, 20));
            int coordinates = (screen.X & 0xffff) | ((screen.Y & 0xffff) << 16);
            Message wheel = Message.Create(target.Handle, 0x020A, new IntPtr(delta << 16), new IntPtr(coordinates));
            return viewport.PreFilterMessage(ref wheel);
        }

        private static void TestHardware()
        {
            AppConfig config = new AppConfig(); config.Items.Clear(); config.Language = "en-US";
            Check(!config.Hardware.AnyEnabled && config.GetPollIntervalSeconds() == 300, "hardware defaults disabled");
            config.Hardware.MetricsEnabled["cpuUsage"] = true;
            config.Hardware.MetricsEnabled["memoryUsage"] = true;
            config.Hardware.MetricsEnabled["memoryUsed"] = true;
            config.Hardware.MetricsEnabled["gpuUsage"] = true;
            config.Hardware.MetricsEnabled["gpuMemoryUsed"] = true;
            config.Hardware.RefreshSeconds = 1;
            Check(config.GetPollIntervalSeconds() == 1, "hardware poll interval");
            config.DisplayTemplate = "[{count}] {items}";
            MonitorService service = new MonitorService();
            string initial = service.FetchAsync(config).Result.Text;
            Check(initial.StartsWith("[5] CPU --") && initial.Contains("RAM used ") && initial.Contains(" GiB"), "hardware-only content and memory readings");
            System.Threading.Thread.Sleep(1100);
            string next = service.FetchAsync(config).Result.Text;
            Check(!next.Contains("CPU --") && next.Contains("%"), "CPU delta sample");
            Console.WriteLine("Hardware sample: " + next);
            config.Hardware = new HardwareConfig(); config.Hardware.RefreshSeconds = 1;
            config.Hardware.MetricsEnabled["networkUpload"] = true;
            config.Hardware.MetricsEnabled["networkDownload"] = true;
            Check(service.FetchAsync(config).Result.Text == "[2] \u2191 --   \u2193 --", "network-only first sample initializes counters");
            System.Threading.Thread.Sleep(1100);
            string network = service.FetchAsync(config).Result.Text;
            Check(network.StartsWith("[2] \u2191 ") && network.Contains("\u2193 ") && network.Contains("/s") && !network.Contains("--"), "network rates sampled from Windows counters");
            Console.WriteLine("Network sample: " + network);
            config.Hardware.MetricsEnabled["networkUpload"] = false;
            Check(service.FetchAsync(config).Result.Text == "[1] \u2193 --", "upload can be disabled independently");
            Check(HardwareMonitor.FormatNetworkRate(0) == "0.0 B/s" && HardwareMonitor.FormatNetworkRate(1023) == "1023.0 B/s" && HardwareMonitor.FormatNetworkRate(1024) == "1.0 K/s", "network byte and K formatting boundaries");
            Check(HardwareMonitor.FormatNetworkRate(1048576) == "1.0 M/s" && HardwareMonitor.FormatNetworkRate(1073741824) == "1.0 G/s", "network M and G formatting");
            Check(HardwareMonitor.FormatNetworkRate(-1) == "--" && HardwareMonitor.FormatNetworkRate(Double.NaN) == "--", "invalid network rates unavailable");
            config.Hardware = new HardwareConfig();
            config.Hardware.MetricsEnabled["cpuTemperature"] = true;
            config.Hardware.SensorUrl = "invalid://sensor";
            Check(service.FetchAsync(config).Result.Text == "[1] CPU temp --", "unavailable temperature provider");
            var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
            var temperatures = HardwareMonitor.ParseTemperatures(serializer.DeserializeObject("{\"Children\":[{\"SensorId\":\"/intelcpu/0/temperature/0\",\"RawValue\":62.5},{\"SensorId\":\"/intelcpu/0/temperature/1\",\"RawValue\":55},{\"SensorId\":\"/nvidiagpu/0/temperature/0\",\"Value\":\"50,0 °C\"},{\"SensorId\":\"/ram/0/temperature/0\",\"RawValue\":41},{\"SensorId\":\"/nvme/0/temperature/0\",\"RawValue\":70},{\"SensorId\":\"/intelcpu/0/temperature/2\",\"RawValue\":null},{\"SensorId\":\"/intelcpu/0/temperature/3\",\"RawValue\":999}]}"));
            Check(temperatures.Count == 3 && temperatures["cpuTemperature"] == 62.5 && temperatures["gpuTemperature"] == 50 && temperatures["memoryTemperature"] == 41, "temperature classification and maximum");
            string directory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "hardware-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                config.Hardware.MetricsEnabled["networkUpload"] = true;
                config.Hardware.SensorUrl = "http://127.0.0.1:12345/data.json";
                config.Save(directory); AppConfig loaded = AppConfig.Load(directory);
                Check(loaded.Items.Count == 0 && loaded.Hardware.IsEnabled("cpuTemperature") && !loaded.Hardware.IsEnabled("gpuUsage"), "hardware-only config roundtrip");
                Check(loaded.Hardware.IsEnabled("networkUpload") && !loaded.Hardware.IsEnabled("networkDownload"), "network display selection roundtrip");
                loaded.Language = "zh-CN";
                using (SettingsForm settings = new SettingsForm(loaded))
                {
                    var boxes = (System.Collections.Generic.Dictionary<string, CheckBox>)Field(settings, "hardwareCheckBoxes");
                    Check(boxes.Count == 10 && boxes["cpuTemperature"].Checked && !boxes["gpuUsage"].Checked && boxes["networkUpload"].Checked && !boxes["networkDownload"].Checked, "hardware settings restore selection");
                    boxes["gpuUsage"].Checked = true;
                    var read = typeof(SettingsForm).GetMethod("ReadHardwareConfig", BindingFlags.NonPublic | BindingFlags.Instance);
                    var edited = (HardwareConfig)read.Invoke(settings, null);
                    Check(edited.IsEnabled("gpuUsage") && edited.SensorUrl == config.Hardware.SensorUrl, "hardware settings retain a custom temperature source from config.json");
                    typeof(SettingsForm).GetMethod("SelectSettingsPage", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(settings, new object[] { 4 });
                    settings.Show(); Application.DoEvents();
                    using (Bitmap bitmap = new Bitmap(settings.Width, settings.Height))
                    {
                        settings.DrawToBitmap(bitmap, settings.ClientRectangle);
                        bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "hardware-settings.png"), ImageFormat.Png);
                    }
                }
            }
            finally { Directory.Delete(directory, true); }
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
            object cached = cache["second"];
            service.FetchAsync(config).Wait();
            Check(ReferenceEquals(cached, cache["second"]), "scheduled refresh reuses a fresh cache entry");
            service.FetchAsync(config, true).Wait();
            Check(!ReferenceEquals(cached, cache["second"]), "manual refresh fetches before the interval expires");
            cached = cache["second"];
            var lastFetched = cached.GetType().GetField("LastFetched");
            lastFetched.SetValue(cached, DateTime.Now.AddDays(-1));
            item.Type = ApiItemConfig.TypeCustomApi;
            service.FetchAsync(config).Wait();
            Check((DateTime)lastFetched.GetValue(cached) > DateTime.Now.AddSeconds(-5), "failed API attempts respect interval during hardware polling");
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
