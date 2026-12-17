using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace PinPulse
{
    internal sealed partial class SettingsForm
    {
        private GroupBox displayGroup;
        private GroupBox displayModeGroup;
        private ComboBox windowDisplayModeComboBox;
        private ComboBox displayFormatComboBox;
        private TextBox displayTemplateTextBox;
        private Button insertItemsButton, insertTimeButton, insertDateButton, insertCountButton;
        private TextBox itemSeparatorTextBox;
        private ComboBox separatorComboBox;
        private ComboBox textAlignmentComboBox;
        private Label textAlignmentLabel;
        private Label itemSeparatorLabel, displayTemplateLabel, displayTemplateHintLabel;
        private CheckBox advancedDisplayCheckBox;
        private Label rowEditingHint;
        private Panel displayEditorScroll, advancedDisplayPanel, rowsPanel;
        private Panel layoutButtons;
        private FlowLayoutPanel rowActions;
        private readonly ToolTip layoutFieldToolTip = new ToolTip();
        private readonly List<Button> layoutPresetButtons = new List<Button>();
        private readonly List<List<string>> editingRows = new List<List<string>>();
        private readonly Dictionary<string, string> layoutNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> excludedLayoutFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private DisplayPreviewControl styledPreview;
        private int layoutMode; // 0 horizontal, 1 one item per line, 2 custom rows
        private string selectedLayoutKey;
        private string rowsSignature = "";
        private bool displayControlsReady;
        private readonly IntPtr previewOwnerWindow;
        private Timer displayPreviewTimer;

        private string D(string key) { return Localization.Text(Config, key); }
        private int S(int value) { return ScaleValue(value, layoutScale); }

        private void InitializeDisplayControls(Panel page)
        {
            foreach (List<string> row in Config.DisplayRows) editingRows.Add(new List<string>(row));
            foreach (string key in Config.DisplayExcludedFields) excludedLayoutFields.Add(key);
            layoutMode = editingRows.Count > 0 ? 2 : DisplayLayout.IsOneItemPerLine(AppConfig.DecodeTextEscapes(Config.ItemSeparator)) ? 1 : 0;
            if (layoutMode == 2) EnsureRowItemIds();
            DisplayScrollViewport editorViewport = new DisplayScrollViewport();
            editorViewport.SetBounds(8, 0, 522, 532);
            displayEditorScroll = editorViewport.Content;
            page.Controls.Add(editorViewport);
            displayModeGroup = AddGroup(displayEditorScroll, D("WindowDisplayMode"), 6, 4, 498, 142);
            windowDisplayModeComboBox = new WheelSafeComboBox();
            windowDisplayModeComboBox.DropDownStyle = ComboBoxStyle.DropDownList;
            windowDisplayModeComboBox.SetBounds(14, 36, 466, 24);
            windowDisplayModeComboBox.Items.AddRange(new object[] { D("WindowModeFloating"), D("WindowModeTaskbar") });
            windowDisplayModeComboBox.SelectedIndex = Config.WindowDisplayMode == "taskbar" ? 1 : 0;
            windowDisplayModeComboBox.SelectedIndexChanged += delegate { UpdateStyledPreview(); };
            displayModeGroup.Controls.Add(windowDisplayModeComboBox);
            AddHint(displayModeGroup, D("WindowDisplayModeHint"), 14, 78, 466).Height = 52;
            displayGroup = AddGroup(displayEditorScroll, D("LayoutTitle"), 6, 4, 498, 280);
            displayGroup.Top = displayModeGroup.Bottom + 12;
            layoutButtons = new DisplayEditorSurface { BackColor = SettingsTheme.SurfaceVariant, BorderColor = Color.Empty };
            layoutButtons.SetBounds(14, 36, 466, 40);
            displayGroup.Controls.Add(layoutButtons);
            string[] modes = { "LayoutHorizontal", "LayoutVertical", "LayoutRows" };
            for (int i = 0; i < modes.Length; i++)
            {
                int mode = i;
                DisplayEditorButton button = AddDisplayEditorButton(layoutButtons, D(modes[i]), 4 + i * 154, 4, 150, 32,
                    DisplayEditorButtonKind.Preset, delegate { SetLayoutMode(mode); });
                button.PresetIndex = i;
                layoutPresetButtons.Add(button);
            }
            itemSeparatorLabel = AddLabel(displayGroup, D("ItemSeparator"), 14, 88, 224);
            itemSeparatorLabel.ForeColor = SettingsTheme.Muted;
            separatorComboBox = new WheelSafeComboBox();
            separatorComboBox.DropDownStyle = ComboBoxStyle.DropDownList;
            separatorComboBox.SetBounds(14, 112, 224, 24);
            separatorComboBox.Items.AddRange(new object[] { D("SeparatorSpace"), D("SeparatorBar"), D("DisplayFormatCustom") });
            displayGroup.Controls.Add(separatorComboBox);
            string separator = AppConfig.DecodeTextEscapes(Config.ItemSeparator);
            itemSeparatorTextBox = AddTextBox(displayGroup, 14, 160, 466, Config.ItemSeparator);
            separatorComboBox.SelectedIndex = layoutMode == 1 || separator == "   " ? 0 : separator == " | " ? 1 : 2;
            separatorComboBox.SelectedIndexChanged += delegate { UpdateDisplayTemplateUi(); };
            itemSeparatorTextBox.TextChanged += delegate { UpdateDisplayTemplateUi(); };
            textAlignmentLabel = AddLabel(displayGroup, D("TextAlignment"), 256, 88, 224);
            textAlignmentLabel.ForeColor = SettingsTheme.Muted;
            textAlignmentComboBox = new WheelSafeComboBox();
            textAlignmentComboBox.DropDownStyle = ComboBoxStyle.DropDownList;
            textAlignmentComboBox.SetBounds(256, 112, 224, 24);
            textAlignmentComboBox.Items.Add(new CodeOption(D("AlignLeft"), "left"));
            textAlignmentComboBox.Items.Add(new CodeOption(D("AlignCenter"), "center"));
            textAlignmentComboBox.Items.Add(new CodeOption(D("AlignRight"), "right"));
            string alignment = AppConfig.NormalizeTextAlignment(Config.WindowTextAlignment);
            textAlignmentComboBox.SelectedIndex = alignment == "left" ? 0 : alignment == "right" ? 2 : 1;
            textAlignmentComboBox.SelectedIndexChanged += delegate { UpdateStyledPreview(); };
            displayGroup.Controls.Add(textAlignmentComboBox);
            rowsPanel = new Panel();
            rowsPanel.SetBounds(14, 144, 466, 10);
            displayGroup.Controls.Add(rowsPanel);
            rowActions = new FlowLayoutPanel();
            rowActions.SetBounds(14, 155, 466, 30);
            rowActions.WrapContents = false;
            displayGroup.Controls.Add(rowActions);
            Button addRow = AddDisplayEditorButton(rowActions, D("AddDisplayRow"), 0, 0, 144, 30,
                DisplayEditorButtonKind.Outline, delegate { AddDisplayRow(); });
            addRow.Margin = Padding.Empty;
            rowEditingHint = AddHint(displayGroup, D("RowEditingHint"), 14, 220, 466);
            rowEditingHint.Height = 22;
            rowEditingHint.ForeColor = SettingsTheme.Muted;
            advancedDisplayCheckBox = new SettingsToggle();
            advancedDisplayCheckBox.Text = D("AdvancedDisplay");
            advancedDisplayCheckBox.SetBounds(14, 230, 466, 26);
            advancedDisplayCheckBox.Checked = Config.DisplayTemplate != "{items}";
            advancedDisplayCheckBox.CheckedChanged += delegate
            {
                if (!advancedDisplayCheckBox.Checked) advancedDisplayCheckBox.Focus();
                UpdateDisplayTemplateUi();
                if (!advancedDisplayCheckBox.Checked) displayEditorScroll.AutoScrollPosition = Point.Empty;
            };
            displayGroup.Controls.Add(advancedDisplayCheckBox);
            advancedDisplayPanel = new Panel();
            advancedDisplayPanel.SetBounds(14, 265, 466, 270);
            displayGroup.Controls.Add(advancedDisplayPanel);
            AddLabel(advancedDisplayPanel, D("DisplayFormat"), 0, 0, 110);
            displayFormatComboBox = AddDisplayFormatComboBox(advancedDisplayPanel, 118, 0, Config.DisplayTemplate);
            displayFormatComboBox.Width = 348;
            displayTemplateLabel = AddLabel(advancedDisplayPanel, D("DisplayTemplate"), 0, 34, 466);
            displayTemplateTextBox = AddMultilineTextBox(advancedDisplayPanel, 0, 62, 466, 90,
                AppConfig.DecodeTextEscapes(Config.DisplayTemplate).Replace("\r\n", "\n").Replace("\n", Environment.NewLine));
            displayTemplateTextBox.AcceptsReturn = true;
            displayTemplateTextBox.TextChanged += DisplayTemplateTextBoxChanged;
            insertItemsButton = AddButton(advancedDisplayPanel, D("TokenItems"), 0, 162, 84, InsertDisplayItemsButtonClick);
            insertTimeButton = AddButton(advancedDisplayPanel, D("TokenTime"), 94, 162, 84, InsertDisplayTimeButtonClick);
            insertDateButton = AddButton(advancedDisplayPanel, D("TokenDate"), 188, 162, 84, InsertDisplayDateButtonClick);
            insertCountButton = AddButton(advancedDisplayPanel, D("TokenCount"), 282, 162, 84, InsertDisplayCountButtonClick);
            AddButton(advancedDisplayPanel, D("InsertLineBreak"), 376, 162, 90,
                delegate { InsertDisplayToken(Environment.NewLine); });
            displayTemplateHintLabel = AddHint(advancedDisplayPanel, D("MultilineTemplateHint"), 0, 200, 466);
            displayTemplateHintLabel.Height = 52;
            displayFormatComboBox.SelectedIndexChanged += DisplayFormatComboBoxSelectedIndexChanged;
            SelectDisplayFormatForTemplate(displayTemplateTextBox.Text);

            GroupBox previewCard = AddGroup(page, D("LivePreview"), 536, 4, 318, 348);
            styledPreview = new DisplayPreviewControl();
            styledPreview.Tag = Config.Language;
            styledPreview.SetBounds(14, 36, 290, 294);
            previewCard.Controls.Add(styledPreview);
            displayControlsReady = true;
            UpdateDisplayTemplateUi();
        }

        private void FinishDisplayPage(Panel page)
        {
            page.AutoScroll = false;
            navigationButtons[2].Visible = false;
            navigationButtons[3].Top = S(240);
            navigationButtons[4].Top = S(294);
            windowSizeGroup.Parent = displayEditorScroll;
            windowAppearanceGroup.Parent = displayEditorScroll;
            windowBackgroundGroup.Parent = displayEditorScroll;
            windowLimitWidthCheckBox.Text = D("WindowWidthLimitChoice");
            windowLimitWidthCheckBox.Width = S(158);
            windowMaxWidthNumeric.Left = S(180);
            foreach (InputLabelBinding binding in inputLabelBindings)
                if (binding.Input == windowMaxWidthNumeric)
                    binding.Label.Left = binding.Input.Right + S(8);
            // Keep typography compact in the left column.
            taskbarFontBoldCheckBox.Left = S(350);
            taskbarFontBoldCheckBox.Width = S(130);
            windowBackgroundTransparentCheckBox.Width = S(460);
            windowBackgroundTransparentCheckBox.Left = S(14);
            Control[] previewInputs = { windowLimitWidthCheckBox,
                windowMaxWidthNumeric, taskbarFontFamilyComboBox, taskbarFontSizeNumeric,
                taskbarFontBoldCheckBox, windowFontColorTextBox, windowBackgroundColorTextBox, windowBackgroundTransparentCheckBox };
            foreach (Control input in previewInputs)
            {
                CheckBox check = input as CheckBox;
                NumericUpDown numeric = input as NumericUpDown;
                ComboBox combo = input as ComboBox;
                if (check != null) check.CheckedChanged += delegate { UpdateStyledPreview(); };
                else if (numeric != null) numeric.ValueChanged += delegate { UpdateStyledPreview(); };
                else if (combo != null) combo.SelectedIndexChanged += delegate { UpdateStyledPreview(); };
                else input.TextChanged += delegate { UpdateStyledPreview(); };
            }
            LayoutDisplayEditor();
            UpdateDisplayTemplateUi();
            if (previewOwnerWindow != IntPtr.Zero)
            {
                displayPreviewTimer = new Timer(); displayPreviewTimer.Interval = 1000;
                displayPreviewTimer.Tick += delegate { if (settingsPages[1].Visible) UpdateStyledPreview(); };
                displayPreviewTimer.Start();
            }
        }

        private void SetLayoutMode(int mode)
        {
            displayEditorScroll.AutoScrollPosition = Point.Empty;
            int previousMode = layoutMode;
            layoutMode = mode;
            if (mode == 2) EnsureRowItemIds();
            if (mode == 2 && editingRows.Count == 0)
            {
                List<string> keys, values;
                BuildPreviewFields(out keys, out values);
                if (previousMode == 1 || AppConfig.DecodeTextEscapes(Config.ItemSeparator).Contains("\n"))
                    foreach (string key in keys) editingRows.Add(new List<string>(new string[] { key }));
                else editingRows.Add(new List<string>(keys));
            }
            rowsSignature = "";
            UpdateDisplayTemplateUi();
        }

        private string SelectedItemSeparator()
        {
            if (layoutMode == 1) return "\n";
            if (separatorComboBox.SelectedIndex == 0) return "   ";
            if (separatorComboBox.SelectedIndex == 1) return " | ";
            return itemSeparatorTextBox.Text;
        }

        private string SelectedTextAlignment()
        {
            CodeOption option = textAlignmentComboBox.SelectedItem as CodeOption;
            return option == null ? "center" : option.Code;
        }

        private List<List<string>> SelectedDisplayRows()
        {
            List<List<string>> rows = new List<List<string>>();
            if (layoutMode == 2) foreach (List<string> row in editingRows) rows.Add(new List<string>(row));
            return rows;
        }

        private List<string> SelectedExcludedFields()
        {
            List<string> fields = new List<string>(excludedLayoutFields);
            fields.Sort(StringComparer.Ordinal);
            return fields;
        }

        private void BuildPreviewFields(out List<string> keys, out List<string> values)
        {
            keys = new List<string>(); values = new List<string>(); layoutNames.Clear();
            for (int i = 0; i < editingItems.Count; i++)
            {
                ApiItemConfig item = PreviewItemAt(i);
                if (item == null) continue;
                string key = "item:" + editingItems[i].EffectiveId(i);
                layoutNames[key] = LayoutFieldName(item, i) + (item.Enabled ? "" : " (" + D("LayoutDisabled") + ")");
                if (!item.Enabled || excludedLayoutFields.Contains(key)) continue;
                keys.Add(key); values.Add(CreateItemPreviewText(item, i));
            }
            foreach (string metric in HardwareConfig.Metrics)
            {
                bool enabled = hardwareCheckBoxes[metric].Checked;
                string key = "hardware:" + metric;
                string fieldName = metric == "networkUpload" ? D("LayoutNetworkUpload") :
                    metric == "networkDownload" ? D("LayoutNetworkDownload") : HardwareMonitor.DisplayLabel(Config, metric);
                layoutNames[key] = fieldName + (enabled ? "" : " (" + D("LayoutDisabled") + ")");
                if (!enabled || excludedLayoutFields.Contains(key)) continue;
                keys.Add(key); values.Add(HardwareMonitor.DisplayLabel(Config, metric) + " --");
            }
            layoutNames["time"] = D("TokenTime"); layoutNames["date"] = D("TokenDate"); layoutNames["count"] = D("TokenCount");
        }

        private void UpdateDisplayTemplateUi()
        {
            if (!displayControlsReady) return;
            List<string> keys, values;
            BuildPreviewFields(out keys, out values);
            excludedLayoutFields.RemoveWhere(delegate(string key) { return !layoutNames.ContainsKey(key); });
            if (layoutMode == 2)
            {
                if (editingRows.Count == 0) editingRows.Add(new List<string>(keys));
                Dictionary<string, string> canonicalKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string key in layoutNames.Keys) canonicalKeys[key] = key;
                HashSet<string> assigned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (List<string> row in editingRows)
                {
                    for (int i = 0; i < row.Count; i++)
                    {
                        string canonical;
                        if (canonicalKeys.TryGetValue(row[i], out canonical)) row[i] = canonical;
                    }
                    row.RemoveAll(delegate(string key) { return !layoutNames.ContainsKey(key) || excludedLayoutFields.Contains(key) || !assigned.Add(key); });
                }
                List<string> unassigned = new List<string>();
                foreach (string key in keys) if (!assigned.Contains(key)) unassigned.Add(key);
                if (unassigned.Count > 0) editingRows.Add(unassigned);
                RebuildRows();
            }
            ((DisplayEditorSurface)layoutButtons).VisualScale = layoutScale;
            for (int i = 0; i < layoutPresetButtons.Count; i++) ((DisplayEditorButton)layoutPresetButtons[i]).Selected = i == layoutMode;
            itemSeparatorLabel.Visible = layoutMode != 1;
            SetInputVisible(separatorComboBox, layoutMode != 1);
            SetInputVisible(itemSeparatorTextBox, layoutMode != 1 && separatorComboBox.SelectedIndex == 2);
            rowsPanel.Visible = rowActions.Visible = layoutMode == 2;
            rowEditingHint.Visible = layoutMode == 2;
            advancedDisplayPanel.Visible = advancedDisplayCheckBox.Checked;
            LayoutDisplayEditor();
            UpdateStyledPreview();
        }

        private void LayoutDisplayEditor()
        {
            if (!displayControlsReady) return;
            bool paired = layoutMode != 1;
            textAlignmentLabel.Left = FieldHost(textAlignmentComboBox).Left = paired ? S(256) : S(14);
            int top = Math.Max(FieldHost(separatorComboBox).Bottom, FieldHost(textAlignmentComboBox).Bottom) + S(14);
            if (itemSeparatorTextBox.Visible) top = Math.Max(top, FieldHost(itemSeparatorTextBox).Bottom + S(12));
            if (layoutMode == 2)
            {
                rowEditingHint.Top = top;
                rowsPanel.Top = rowEditingHint.Bottom + S(4);
                rowActions.Top = rowsPanel.Bottom + S(4);
                top = rowActions.Bottom + S(16);
            }
            advancedDisplayCheckBox.Top = top; top += S(34);
            advancedDisplayPanel.Top = top;
            displayGroup.Height = top + (advancedDisplayCheckBox.Checked ? advancedDisplayPanel.Height : 0) + S(14);
            PositionDisplayCards();
        }

        private void PositionDisplayCards()
        {
            if (windowSizeGroup == null || displayEditorScroll == null || windowSizeGroup.Parent != displayEditorScroll) return;
            foreach (GroupBox group in new GroupBox[] { windowSizeGroup, windowAppearanceGroup, windowBackgroundGroup })
            {
                group.Left = displayGroup.Left; group.Width = displayGroup.Width;
            }
            windowSizeGroup.Top = displayGroup.Bottom + S(SettingsTheme.CardGap);
            windowAppearanceGroup.Top = windowSizeGroup.Bottom + S(SettingsTheme.CardGap);
            windowBackgroundGroup.Top = windowAppearanceGroup.Bottom + S(SettingsTheme.CardGap);
            displayEditorScroll.AutoScrollMinSize = new Size(0, windowBackgroundGroup.Bottom + S(14) - displayEditorScroll.AutoScrollPosition.Y);
        }

        private void UpdateStyledPreview()
        {
            if (!displayControlsReady || taskbarFontFamilyComboBox == null || windowBackgroundTransparentCheckBox == null) return;
            List<string> keys, values;
            BuildPreviewFields(out keys, out values);
            DisplayPreviewSnapshot snapshot = DisplayPreviewSnapshot.Read(previewOwnerWindow);
            if (snapshot != null)
            {
                Dictionary<string, string> templates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < editingItems.Count; i++)
                {
                    ApiItemConfig item = PreviewItemAt(i);
                    if (item != null) templates["item:" + editingItems[i].EffectiveId(i)] = item.Template;
                }
                for (int i = 0; i < keys.Count; i++)
                {
                    string value, sourceTemplate, currentTemplate;
                    if (!snapshot.Values.TryGetValue(keys[i], out value)) continue;
                    if (keys[i].StartsWith("item:", StringComparison.OrdinalIgnoreCase) &&
                        (!snapshot.Templates.TryGetValue(keys[i], out sourceTemplate) || !templates.TryGetValue(keys[i], out currentTemplate) ||
                        !String.Equals(sourceTemplate, currentTemplate, StringComparison.Ordinal))) continue;
                    values[i] = value;
                }
            }
            List<List<string>> rows = SelectedDisplayRows();
            string separator = SelectedItemSeparator();
            styledPreview.Content = values.Count == 0 && excludedLayoutFields.Count == 0 ? "--" : DisplayLayout.Render(GetDisplayTemplate(), separator,
                rows, keys, values, DateTime.Now, null, styledPreview.GridRows);
            if (values.Count == 0 && excludedLayoutFields.Count == 0) styledPreview.GridRows.Clear();
            styledPreview.WrapItems.Clear(); styledPreview.WrapItems.AddRange(values);
            styledPreview.Separator = AppConfig.DecodeTextEscapes(separator);
            styledPreview.FontFamilyName = GetSelectedFontFamily();
            styledPreview.Points = (float)taskbarFontSizeNumeric.Value;
            styledPreview.Bold = taskbarFontBoldCheckBox.Checked;
            styledPreview.Alignment = SelectedTextAlignment();
            Color color;
            styledPreview.TextColor = TryParseColorHex(windowFontColorTextBox.Text, out color) ? color : Color.Black;
            styledPreview.BackgroundColor = TryParseColorHex(windowBackgroundColorTextBox.Text, out color) ? color : Color.White;
            styledPreview.TransparentBackground = windowBackgroundTransparentCheckBox.Checked;
            styledPreview.MaxWidth = windowLimitWidthCheckBox.Checked ? (int)windowMaxWidthNumeric.Value : 0;
            styledPreview.MaxHeight = 0;
            if (windowDisplayModeComboBox.SelectedIndex == 1)
            {
                Rectangle area = TaskbarPlacement.AvailableArea();
                if (!area.IsEmpty)
                {
                    styledPreview.MaxWidth = styledPreview.MaxWidth > 0 ? Math.Min(styledPreview.MaxWidth, area.Width) : area.Width;
                    styledPreview.MaxHeight = area.Height;
                }
            }
            styledPreview.Wrap = Config.WindowTextWrap && (rows.Count > 0 || DisplayLayout.IsOneItemPerLine(styledPreview.Separator));
            styledPreview.LayoutDpiScale = snapshot == null ? layoutScale : snapshot.DpiScale;
            styledPreview.Invalidate();
        }

        private void RemapLayoutKey(string oldKey, string newKey)
        {
            if (oldKey == newKey) return;
            foreach (List<string> row in editingRows)
                for (int i = 0; i < row.Count; i++) if (String.Equals(row[i], oldKey, StringComparison.OrdinalIgnoreCase)) row[i] = newKey;
            if (selectedLayoutKey == oldKey) selectedLayoutKey = newKey;
            if (excludedLayoutFields.Remove(oldKey)) excludedLayoutFields.Add(newKey);
        }

        private string LayoutFieldName(ApiItemConfig item, int index)
        {
            return String.IsNullOrWhiteSpace(item.Name) && item.Id.StartsWith("layout-", StringComparison.Ordinal)
                ? D("LayoutItem") + " " + (index + 1) : item.DisplayName(index);
        }

        private void EnsureRowItemIds()
        {
            bool wasLoading = loadingItem;
            loadingItem = true;
            try
            {
                for (int i = 0; i < editingItems.Count; i++)
                {
                    ApiItemConfig item = editingItems[i];
                    if (item == null || !String.IsNullOrWhiteSpace(item.Id)) continue;
                    string previousKey = "item:" + item.EffectiveId(i);
                    item.Id = UniqueItemId("layout-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    RemapLayoutKey(previousKey, "item:" + item.Id);
                    if (i == currentItemIndex && itemIdTextBox != null) itemIdTextBox.Text = item.Id;
                }
            }
            finally { loadingItem = wasLoading; }
        }

        private void RebuildRows()
        {
            System.Text.StringBuilder signature = new System.Text.StringBuilder();
            signature.Append(layoutScale).Append(':').Append(rowsPanel.Width);
            foreach (List<string> row in editingRows)
            {
                signature.Append('\n');
                foreach (string key in row) signature.Append(key.Length).Append(':').Append(key).Append(layoutNames[key]).Append('\0');
            }
            signature.Append(selectedLayoutKey);
            if (signature.ToString() == rowsSignature) return;
            rowsSignature = signature.ToString();
            rowsPanel.SuspendLayout();
            layoutFieldToolTip.RemoveAll();
            while (rowsPanel.Controls.Count > 0) rowsPanel.Controls[0].Dispose();
            int top = 0;
            for (int r = 0; r < editingRows.Count; r++)
            {
                int rowIndex = r;
                Panel rowPanel = new DisplayEditorSurface { VisualScale = layoutScale };
                rowPanel.SetBounds(0, top, rowsPanel.Width, S(90));
                rowsPanel.Controls.Add(rowPanel);
                int innerWidth = rowsPanel.Width - S(24), gap = S(8);
                const int columns = 3;
                int fieldWidth = (innerWidth - (columns - 1) * gap) / columns;
                Label title = AddLabel(rowPanel, String.Format(D("DisplayRow"), r + 1), S(12), S(8), fieldWidth);
                title.ForeColor = SettingsTheme.Ink;
                int headerHeight = Math.Max(S(26), TextRenderer.MeasureText(title.Text, title.Font).Height + S(6));
                title.Height = headerHeight;
                DisplayEditorButton add = AddDisplayEditorButton(rowPanel, D("RowAddField"), rowsPanel.Width - S(244), S(6), S(132), S(30),
                    DisplayEditorButtonKind.Tonal, delegate(object sender, EventArgs e) { ShowRowFieldMenu((Button)sender, rowIndex); });
                add.PlusIcon = true;
                Button remove = AddDisplayEditorButton(rowPanel, D("RowDelete"), rowsPanel.Width - S(104), S(6), S(92), S(30),
                    DisplayEditorButtonKind.Danger, delegate { DeleteDisplayRow(rowIndex); });
                remove.Enabled = editingRows.Count > 1;
                FlowLayoutPanel chips = new FlowLayoutPanel();
                int fieldHeight = Math.Max(S(36), TextRenderer.MeasureText(title.Text, title.Font).Height + S(12));
                chips.SetBounds(S(12), Math.Max(title.Bottom, add.Bottom) + S(6), innerWidth, fieldHeight);
                chips.Margin = Padding.Empty; chips.Padding = Padding.Empty;
                chips.AutoSize = true; chips.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                chips.MaximumSize = new Size(innerWidth, 0);
                chips.MinimumSize = new Size(innerWidth, fieldHeight);
                rowPanel.Controls.Add(chips);
                for (int fieldIndex = 0; fieldIndex < editingRows[r].Count; fieldIndex++)
                {
                    string key = editingRows[r][fieldIndex];
                    string reference = key;
                    DisplayEditorButton chip = AddDisplayEditorButton(chips, layoutNames[key], 0, 0, fieldWidth, fieldHeight,
                        DisplayEditorButtonKind.Field, delegate { selectedLayoutKey = reference; rowsSignature = ""; UpdateDisplayTemplateUi(); });
                    chip.Tag = reference;
                    chip.AutoSize = false; chip.AutoEllipsis = true;
                    int lastGridRow = (editingRows[r].Count - 1) / columns;
                    chip.Margin = new Padding(0, 0, fieldIndex % columns == columns - 1 ? 0 : gap,
                        fieldIndex / columns == lastGridRow ? 0 : gap);
                    layoutFieldToolTip.SetToolTip(chip, layoutNames[key]);
                    chip.Selected = key == selectedLayoutKey;
                    DisplayEditorButton delete = AddDisplayEditorButton(chip, "", fieldWidth - S(22), S(2), S(20), S(20),
                        DisplayEditorButtonKind.DeleteIcon, delegate { RemoveLayoutField(reference); });
                    delete.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                    delete.AccessibleName = D("RowDeleteField") + ": " + layoutNames[key];
                    layoutFieldToolTip.SetToolTip(delete, D("RowDeleteField"));
                    Point down = Point.Empty;
                    chip.MouseDown += delegate(object sender, MouseEventArgs e) { down = e.Location; };
                    chip.MouseMove += delegate(object sender, MouseEventArgs e)
                    {
                        if (e.Button == MouseButtons.Left && (Math.Abs(e.X - down.X) > SystemInformation.DragSize.Width / 2 ||
                            Math.Abs(e.Y - down.Y) > SystemInformation.DragSize.Height / 2))
                            chip.DoDragDrop(new LayoutDrag(reference), DragDropEffects.Move);
                    };
                    EnableRowDrop(chip, rowIndex, chips);
                    EnableRowDrop(delete, rowIndex, chips);
                }
                EnableRowDrop(chips, rowIndex, chips); EnableRowDrop(rowPanel, rowIndex, chips);
                EnableRowDrop(title, rowIndex, chips);
                chips.PerformLayout();
                rowPanel.Height = chips.Bottom + S(12);
                top = rowPanel.Bottom + S(10);
            }
            rowsPanel.Height = Math.Max(S(20), top);
            rowsPanel.ResumeLayout(false);
        }

        private DisplayEditorButton AddDisplayEditorButton(Control parent, string text, int left, int top, int width, int height,
            DisplayEditorButtonKind kind, EventHandler click)
        {
            DisplayEditorButton button = new DisplayEditorButton(kind);
            button.Text = text; button.SetBounds(left, top, width, height);
            button.Click += click; parent.Controls.Add(button); return button;
        }

        private void EnableRowDrop(Control control, int row, FlowLayoutPanel chips)
        {
            control.AllowDrop = true;
            DragEventHandler accept = delegate(object sender, DragEventArgs e)
            { e.Effect = e.Data.GetDataPresent(typeof(LayoutDrag)) ? DragDropEffects.Move : DragDropEffects.None; };
            control.DragEnter += accept;
            control.DragOver += accept;
            control.DragDrop += delegate(object sender, DragEventArgs e)
            {
                LayoutDrag drag = e.Data.GetData(typeof(LayoutDrag)) as LayoutDrag;
                if (drag == null) return;
                string before = LayoutDropBefore(chips, chips.PointToClient(new Point(e.X, e.Y)), drag.Key);
                // Rebuild after OLE has released the source and target controls.
                BeginInvoke((Action)delegate { if (!IsDisposed) MoveLayoutField(drag.Key, row, before); });
            };
        }

        private string LayoutDropBefore(FlowLayoutPanel chips, Point point, string movingKey)
        {
            for (int i = 0; i < chips.Controls.Count; i++)
            {
                Control chip = chips.Controls[i];
                string key = (string)chip.Tag;
                if (key == movingKey) continue;
                if (point.Y < chip.Top || (point.Y < chip.Bottom && point.X < chip.Left + chip.Width / 2)) return key;
            }
            return null;
        }

        private void ShowRowFieldMenu(Button owner, int row)
        {
            List<string> keys = new List<string>(), labels = new List<string>();
            foreach (KeyValuePair<string, string> pair in layoutNames)
            {
                string key = pair.Key;
                if (key.StartsWith("hardware:") && !hardwareCheckBoxes[key.Substring(9)].Checked && !excludedLayoutFields.Contains(key)) continue;
                keys.Add(key); labels.Add(pair.Value);
            }
            SettingsComboPopup.ShowChoices(owner, labels, delegate(int index) { MoveLayoutField(keys[index], row, null); });
        }

        private int FindLayoutRow(string key)
        {
            if (key != null) for (int r = 0; r < editingRows.Count; r++) if (editingRows[r].Contains(key)) return r;
            return -1;
        }

        private void MoveLayoutField(string key, int targetRow, string before)
        {
            if (targetRow < 0 || targetRow >= editingRows.Count || key == before) return;
            excludedLayoutFields.Remove(key);
            foreach (List<string> row in editingRows) row.Remove(key);
            List<string> target = editingRows[targetRow];
            int index = before == null ? target.Count : target.IndexOf(before);
            target.Insert(index < 0 ? target.Count : index, key);
            selectedLayoutKey = key; rowsSignature = ""; UpdateDisplayTemplateUi();
        }

        private void DeleteDisplayRow(int row)
        {
            if (editingRows.Count <= 1) return;
            int target = row > 0 ? row - 1 : 1;
            editingRows[target].AddRange(editingRows[row]);
            editingRows.RemoveAt(row); rowsSignature = ""; UpdateDisplayTemplateUi();
        }

        private void AddDisplayRow()
        {
            editingRows.Add(new List<string>());
            rowsSignature = ""; UpdateDisplayTemplateUi();
        }

        private void RemoveLayoutField(string key)
        {
            int row = FindLayoutRow(key);
            if (row < 0) return;
            if (key.StartsWith("item:", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("hardware:", StringComparison.OrdinalIgnoreCase)) excludedLayoutFields.Add(key);
            editingRows[row].Remove(key);
            if (selectedLayoutKey == key) selectedLayoutKey = null;
            rowsSignature = ""; UpdateDisplayTemplateUi();
        }

        [Serializable]
        private sealed class LayoutDrag
        {
            internal readonly string Key;
            internal LayoutDrag(string key) { Key = key; }
        }
    }
}
