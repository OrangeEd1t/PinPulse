using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PinPulse
{
    internal sealed partial class SettingsForm : Form
    {
        private readonly ComboBox languageComboBox;
        private readonly CheckBox startWithWindowsCheckBox;
        private readonly CheckBox windowLimitWidthCheckBox;
        private readonly NumericUpDown windowMaxWidthNumeric;
        private readonly ComboBox taskbarFontFamilyComboBox;
        private readonly NumericUpDown taskbarFontSizeNumeric;
        private readonly CheckBox taskbarFontBoldCheckBox;
        private readonly TextBox windowFontColorTextBox;
        private readonly Panel windowFontColorPreviewPanel;
        private readonly TextBox windowBackgroundColorTextBox;
        private readonly Panel windowBackgroundPreviewPanel;
        private readonly CheckBox windowBackgroundTransparentCheckBox;

        private readonly List<ApiItemConfig> editingItems;
        private readonly ListBox itemListBox;
        private readonly CheckBox itemEnabledCheckBox;
        private readonly TextBox itemNameTextBox;
        private readonly Label itemPrimaryParamLabel;
        private readonly TextBox itemPrimaryParamTextBox;
        private readonly Label itemQuoteCurrencyLabel;
        private readonly ComboBox itemQuoteCurrencyComboBox;
        private readonly TextBox itemIdTextBox;
        private readonly Label itemUrlLabel;
        private readonly TextBox itemUrlTextBox;
        private readonly ComboBox itemMethodComboBox;
        private readonly Label itemTemplateLabel;
        private readonly TextBox itemTemplateTextBox;
        private readonly Label itemTemplateHintLabel;
        private readonly NumericUpDown itemIntervalNumeric;
        private readonly NumericUpDown itemTimeoutNumeric;
        private readonly TextBox itemHeadersTextBox;
        private readonly TextBox itemBodyTextBox;
        private readonly Button testItemButton;
        private readonly TextBox itemPreviewTextBox;
        private readonly PictureBox itemPreviewPictureBox;
        private readonly Panel itemEditorPanel;
        private readonly GroupBox itemSourceGroupBox;
        private readonly GroupBox itemTimingGroupBox;
        private readonly GroupBox itemRequestGroupBox;
        private readonly GroupBox itemPreviewGroupBox;
        private readonly List<InputLabelBinding> inputLabelBindings = new List<InputLabelBinding>();
        private readonly List<Panel> settingsPages = new List<Panel>();
        private readonly List<Button> navigationButtons = new List<Button>();
        private readonly Dictionary<string, CheckBox> hardwareCheckBoxes = new Dictionary<string, CheckBox>();
        private readonly NumericUpDown hardwareRefreshNumeric;
        private readonly TextBox hardwareSensorUrlTextBox;
        private Label pageTitle, pageDescription;
        private GroupBox windowSizeGroup;
        private GroupBox windowAppearanceGroup;
        private GroupBox windowBackgroundGroup;
        private CheckBox advancedRequestCheckBox;
        private Label emptyItemsLabel;
        private bool layoutReady;
        private float layoutScale = 1F;

        private int currentItemIndex = -1;
        private bool loadingItem;
        private bool updatingDisplayTemplate;
        public AppConfig Config;
        public event EventHandler Saved;

        private readonly List<Font> ownedFonts = new List<Font>();

        public SettingsForm(AppConfig config, IntPtr ownerWindow = default(IntPtr))
        {
            Config = config;
            previewOwnerWindow = ownerWindow;
            editingItems = CloneItems(config.Items);
            // Preserve effective timings from older configurations that used global defaults.
            foreach (ApiItemConfig item in editingItems)
            {
                if (item.IntervalSeconds <= 0) item.IntervalSeconds = config.RefreshSeconds;
                if (item.TimeoutSeconds <= 0) item.TimeoutSeconds = config.RequestTimeoutSeconds;
            }

            Text = Localization.Text(config, "SettingsTitle");
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ShowIcon = false;
            MaximizeBox = false;
            MinimizeBox = false;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(1100, 744);
            DoubleBuffered = true;
            Font = OwnFont(new Font("Segoe UI", 9F, FontStyle.Regular));
            BackColor = SettingsTheme.Canvas;
            ForeColor = SettingsTheme.Ink;
            Label brand = AddLabel(this, "PinPulse", 64, 30, 112);
            brand.Font = OwnFont(new Font(Font.FontFamily, 14F, FontStyle.Bold));
            brand.Height = 32;
            brand.ForeColor = SettingsTheme.Ink;
            brand.BackColor = SettingsTheme.Sidebar;
            Label tagline = AddHint(this, Localization.Text(config, "BrandTagline"), 24, 72, 150);
            tagline.BackColor = SettingsTheme.Sidebar;
            tagline.Height = 24;
            pageTitle = AddLabel(this, "", 214, 24, 840);
            pageTitle.Font = OwnFont(new Font(Font.FontFamily, 19F, FontStyle.Regular));
            pageTitle.Height = 36;
            pageDescription = AddHint(this, "", 215, 65, 840);
            pageDescription.Height = 24;
            Panel generalTab = AddSettingsPage("GeneralSettings");
            Panel displayTab = AddSettingsPage("DisplaySettings");
            Panel windowTab = AddSettingsPage("TaskbarSettings");
            Panel itemsTab = AddSettingsPage("MonitorItems");
            Panel hardwareTab = AddSettingsPage("HardwareSettings");

            GroupBox hardwareGroup = AddGroup(hardwareTab, Localization.Text(config, "HardwareMetrics"), 14, 4, 710, 244);
            for (int i = 0; i < HardwareConfig.Metrics.Length; i++)
            {
                string key = HardwareConfig.Metrics[i];
                CheckBox checkBox = new SettingsToggle();
                checkBox.SetBounds(20 + (i / 5) * 410, 36 + (i % 5) * 38, 390, 28);
                checkBox.Text = Localization.Text(config, "Hardware_" + key);
                checkBox.Checked = config.Hardware.IsEnabled(key);
                hardwareGroup.Controls.Add(checkBox);
                hardwareCheckBoxes.Add(key, checkBox);
            }
            GroupBox hardwareTiming = AddGroup(hardwareTab, Localization.Text(config, "HardwareRefresh"), 14, 260, 710, 86);
            hardwareRefreshNumeric = AddNumeric(hardwareTiming, 180, 36, 1, 60, config.Hardware.RefreshSeconds);
            AddInputLabel(hardwareTiming, Localization.Text(config, "RefreshSeconds"), 14, 150, hardwareRefreshNumeric);
            AddUnitLabel(hardwareTiming, Localization.Text(config, "UnitSeconds"), hardwareRefreshNumeric);
            GroupBox hardwareSensors = AddGroup(hardwareTab, Localization.Text(config, "HardwareSensors"), 14, 358, 710, 160);
            hardwareSensorUrlTextBox = AddTextBox(hardwareSensors, 180, 36, 500, config.Hardware.SensorUrl);
            AddInputLabel(hardwareSensors, Localization.Text(config, "HardwareSensorUrl"), 14, 150, hardwareSensorUrlTextBox);
            Label sensorHint = AddHint(hardwareSensors, Localization.Text(config, "HardwareSensorHint"), 14, 84, 680);
            sensorHint.AutoSize = false; sensorHint.Height = 70;
            foreach (CheckBox checkBox in hardwareCheckBoxes.Values) checkBox.CheckedChanged += delegate { UpdateDisplayTemplateUi(); };

            GroupBox basicGroup = AddGroup(generalTab, Localization.Text(config, "BasicSettings"), 14, 4, 710, 86);
            languageComboBox = AddLanguageComboBox(basicGroup, 620, 36, config.Language);
            languageComboBox.Width = 196;
            AddInputLabel(basicGroup, Localization.Text(config, "Language"), 20, 400, languageComboBox);
            GroupBox startupGroup = AddGroup(generalTab, Localization.Text(config, "StartupSettings"), 14, 102, 710, 104);
            startWithWindowsCheckBox = new SettingsToggle();
            startWithWindowsCheckBox.SetBounds(20, 34, 790, 28);
            startWithWindowsCheckBox.Text = Localization.Text(config, "StartWithWindows");
            startWithWindowsCheckBox.Checked = config.StartWithWindows;
            startupGroup.Controls.Add(startWithWindowsCheckBox);
            AddHint(startupGroup, Localization.Text(config, "StartupHint"), 60, 66, 750).Height = 24;

            InitializeDisplayControls(displayTab);

            GroupBox widthGroup = AddGroup(windowTab, Localization.Text(config, "TaskbarWidth"), 14, 14, 710, 72);
            windowSizeGroup = widthGroup;
            windowLimitWidthCheckBox = new SettingsToggle();
            windowLimitWidthCheckBox.SetBounds(14, 30, 150, 24);
            windowLimitWidthCheckBox.Text = Localization.Text(config, "WindowLimitWidth");
            windowLimitWidthCheckBox.Checked = config.TaskbarMaxWidth > 0;
            widthGroup.Controls.Add(windowLimitWidthCheckBox);
            windowMaxWidthNumeric = AddNumeric(widthGroup, 180, 30, 80, 4000, config.TaskbarMaxWidth > 0 ? config.TaskbarMaxWidth : 520);
            AddUnitLabel(widthGroup, Localization.Text(config, "UnitPixels"), windowMaxWidthNumeric);
            windowLimitWidthCheckBox.CheckedChanged += delegate { LayoutWindowSettings(); };
            GroupBox appearanceGroup = AddGroup(windowTab, Localization.Text(config, "TaskbarAppearance"), 14, 288, 710, 176);
            windowAppearanceGroup = appearanceGroup;
            taskbarFontFamilyComboBox = AddFontFamilyComboBox(appearanceGroup, 180, 36, config.TaskbarFontFamily);
            AddInputLabel(appearanceGroup, Localization.Text(config, "TaskbarFontFamily"), 14, 150, taskbarFontFamilyComboBox);
            taskbarFontSizeNumeric = AddNumeric(appearanceGroup, 180, 80, 6, 36, config.TaskbarFontSize);
            AddUnitLabel(appearanceGroup, Localization.Text(config, "UnitPoints"), taskbarFontSizeNumeric);
            AddInputLabel(appearanceGroup, Localization.Text(config, "TaskbarFontSize"), 14, 150, taskbarFontSizeNumeric);
            taskbarFontBoldCheckBox = new SettingsToggle();
            taskbarFontBoldCheckBox.Left = 380;
            taskbarFontBoldCheckBox.Top = 82;
            taskbarFontBoldCheckBox.Width = 120;
            taskbarFontBoldCheckBox.Text = Localization.Text(config, "TaskbarFontBold");
            taskbarFontBoldCheckBox.Checked = config.TaskbarFontBold;
            appearanceGroup.Controls.Add(taskbarFontBoldCheckBox);
            windowFontColorTextBox = AddTextBox(appearanceGroup, 180, 124, 110, AppConfig.NormalizeColorHex(config.WindowFontColor, "#000000"));
            AddInputLabel(appearanceGroup, Localization.Text(config, "WindowFontColor"), 14, 150, windowFontColorTextBox);
            windowFontColorPreviewPanel = new SettingsColorSwatch();
            windowFontColorPreviewPanel.SetBounds(300, 130, 28, 22);
            windowFontColorPreviewPanel.BorderStyle = BorderStyle.None;
            appearanceGroup.Controls.Add(windowFontColorPreviewPanel);
            AddButton(appearanceGroup, Localization.Text(config, "ChooseColor"), 338, 126, 72, ChooseFontColorButtonClick);
            windowFontColorTextBox.TextChanged += delegate { UpdateFontColorPreview(); };
            UpdateFontColorPreview();


            GroupBox backgroundGroup = AddGroup(windowTab, Localization.Text(config, "WindowBackground"), 14, 418, 710, 96);
            windowBackgroundGroup = backgroundGroup;
            windowBackgroundColorTextBox = AddTextBox(backgroundGroup, 180, 30, 110, AppConfig.NormalizeColorHex(config.WindowBackgroundColor, "#FFFFFF"));
            windowBackgroundColorTextBox.TextChanged += WindowBackgroundColorTextBoxChanged;
            AddInputLabel(backgroundGroup, Localization.Text(config, "WindowBackgroundColor"), 14, 150, windowBackgroundColorTextBox);
            windowBackgroundPreviewPanel = new SettingsColorSwatch();
            windowBackgroundPreviewPanel.Left = 300;
            windowBackgroundPreviewPanel.Top = 30;
            windowBackgroundPreviewPanel.Width = 28;
            windowBackgroundPreviewPanel.Height = 22;
            windowBackgroundPreviewPanel.BorderStyle = BorderStyle.None;
            backgroundGroup.Controls.Add(windowBackgroundPreviewPanel);
            Button chooseBackgroundColorButton = AddButton(backgroundGroup, Localization.Text(config, "ChooseColor"), 338, 27, 72, ChooseBackgroundColorButtonClick);
            windowBackgroundTransparentCheckBox = new SettingsToggle();
            windowBackgroundTransparentCheckBox.Left = 180;
            windowBackgroundTransparentCheckBox.Top = 64;
            windowBackgroundTransparentCheckBox.Width = 220;
            windowBackgroundTransparentCheckBox.Text = Localization.Text(config, "WindowBackgroundTransparent");
            windowBackgroundTransparentCheckBox.Checked = config.WindowBackgroundTransparent;
            backgroundGroup.Controls.Add(windowBackgroundTransparentCheckBox);
            windowBackgroundTransparentCheckBox.CheckedChanged += delegate { LayoutWindowSettings(); };
            UpdateBackgroundPreview();

            GroupBox currentItemsGroup = AddGroup(itemsTab, Localization.Text(config, "CurrentItems"), 14, 4, 210, 504);
            itemListBox = new ListBox();
            itemListBox.Left = 12;
            itemListBox.Top = 36;
            itemListBox.Width = 186;
            itemListBox.Height = 362;
            itemListBox.BorderStyle = BorderStyle.None;
            itemListBox.BackColor = SettingsTheme.Surface;
            itemListBox.DrawMode = DrawMode.OwnerDrawFixed;
            itemListBox.ItemHeight = 42;
            itemListBox.DrawItem += DrawSourceItem;
            itemListBox.SelectedIndexChanged += ItemListBoxSelectedIndexChanged;
            currentItemsGroup.Controls.Add(itemListBox);

            Button addCustomButton = AddButton(currentItemsGroup, Localization.Text(config, "AddCustom"), 12, 410, 90, AddCustomButtonClick);
            Button duplicateButton = AddButton(currentItemsGroup, Localization.Text(config, "Duplicate"), 110, 410, 88, DuplicateButtonClick);
            Button deleteButton = AddButton(currentItemsGroup, Localization.Text(config, "Delete"), 12, 448, 90, DeleteButtonClick);
            ((SettingsButton)deleteButton).Danger = true;
            Button upButton = AddButton(currentItemsGroup, Localization.Text(config, "MoveUp"), 110, 448, 42, MoveUpButtonClick);
            Button downButton = AddButton(currentItemsGroup, Localization.Text(config, "MoveDown"), 156, 448, 42, MoveDownButtonClick);

            DisplayScrollViewport itemViewport = new DisplayScrollViewport();
            itemViewport.SetBounds(244, 4, 620, 532);
            itemEditorPanel = itemViewport.Content;
            itemsTab.Controls.Add(itemViewport);
            emptyItemsLabel = AddHint(itemsTab, Localization.Text(config, "EmptyItems"), 310, 100, 480);

            GroupBox itemBasicsGroup = AddGroup(itemEditorPanel, Localization.Text(config, "ItemBasics"), 14, 0, 576, 86);
            itemEnabledCheckBox = new SettingsToggle();
            itemEnabledCheckBox.Left = 12;
            itemEnabledCheckBox.Top = 36;
            itemEnabledCheckBox.Width = 180;
            itemEnabledCheckBox.Text = Localization.Text(config, "ItemEnabled");
            itemEnabledCheckBox.CheckedChanged += ItemPreviewSourceChanged;
            itemBasicsGroup.Controls.Add(itemEnabledCheckBox);

            itemNameTextBox = AddTextBox(itemBasicsGroup, 266, 36, 110, "");
            itemNameTextBox.TextChanged += ItemPreviewSourceChanged;
            AddInputLabel(itemBasicsGroup, Localization.Text(config, "ItemName"), 206, 52, itemNameTextBox);
            itemIdTextBox = AddTextBox(itemBasicsGroup, 422, 36, 106, "");
            itemIdTextBox.TextChanged += ItemPreviewSourceChanged;
            AddInputLabel(itemBasicsGroup, Localization.Text(config, "ItemId"), 390, 24, itemIdTextBox);

            itemSourceGroupBox = AddGroup(itemEditorPanel, Localization.Text(config, "ItemDataSource"), 14, 98, 576, 128);
            itemPrimaryParamTextBox = AddTextBox(itemSourceGroupBox, 116, 36, 190, "");
            itemPrimaryParamTextBox.TextChanged += ItemPreviewSourceChanged;
            itemPrimaryParamLabel = AddInputLabel(itemSourceGroupBox, Localization.Text(config, "ItemSymbol"), 12, 90, itemPrimaryParamTextBox);
            itemQuoteCurrencyComboBox = AddCurrencyComboBox(itemSourceGroupBox, 376, 26, "USD");
            itemQuoteCurrencyComboBox.TextChanged += ItemPreviewSourceChanged;
            itemQuoteCurrencyComboBox.SelectedIndexChanged += ItemPreviewSourceChanged;
            itemQuoteCurrencyLabel = AddInputLabel(itemSourceGroupBox, Localization.Text(config, "ItemQuoteCurrency"), 318, 50, itemQuoteCurrencyComboBox);
            itemUrlTextBox = AddTextBox(itemSourceGroupBox, 116, 36, 452, "");
            itemUrlLabel = AddInputLabel(itemSourceGroupBox, Localization.Text(config, "ItemUrl"), 12, 90, itemUrlTextBox);
            itemTemplateTextBox = AddTextBox(itemSourceGroupBox, 116, 80, 452, "");
            itemTemplateTextBox.TextChanged += ItemPreviewSourceChanged;
            itemTemplateLabel = AddInputLabel(itemSourceGroupBox, Localization.Text(config, "ItemTemplate"), 12, 90, itemTemplateTextBox);
            itemTemplateHintLabel = AddHint(itemSourceGroupBox, Localization.Text(config, "ItemTemplateHint"), 116, 124, 452);

            itemTimingGroupBox = AddGroup(itemEditorPanel, Localization.Text(config, "ItemRefreshSettings"), 14, 222, 576, 86);
            itemIntervalNumeric = AddNumeric(itemTimingGroupBox, 116, 36, AppConfig.MinRefreshSeconds, AppConfig.MaxRefreshSeconds, 10);
            AddUnitLabel(itemTimingGroupBox, Localization.Text(config, "UnitSeconds"), itemIntervalNumeric);
            AddInputLabel(itemTimingGroupBox, Localization.Text(config, "ItemInterval"), 12, 90, itemIntervalNumeric);
            itemTimeoutNumeric = AddNumeric(itemTimingGroupBox, 388, 36, 3, 120, 5);
            AddUnitLabel(itemTimingGroupBox, Localization.Text(config, "UnitSeconds"), itemTimeoutNumeric);
            AddInputLabel(itemTimingGroupBox, Localization.Text(config, "ItemTimeout"), 318, 64, itemTimeoutNumeric);

            itemRequestGroupBox = AddGroup(itemEditorPanel, Localization.Text(config, "ItemRequestSettings"), 14, 302, 576, 84);
            itemMethodComboBox = AddMethodComboBox(itemRequestGroupBox, 116, 36);
            itemMethodComboBox.SelectedIndexChanged += delegate { LayoutRequestSettings(); };
            AddInputLabel(itemRequestGroupBox, Localization.Text(config, "ItemMethod"), 12, 90, itemMethodComboBox);
            itemHeadersTextBox = AddMultilineTextBox(itemRequestGroupBox, 116, 54, 190, 24, "");
            AddMultilineInputLabel(itemRequestGroupBox, Localization.Text(config, "ItemHeaders"), 12, 90, itemHeadersTextBox);
            itemBodyTextBox = AddMultilineTextBox(itemRequestGroupBox, 376, 24, 152, 54, "");
            AddMultilineInputLabel(itemRequestGroupBox, Localization.Text(config, "ItemBody"), 318, 50, itemBodyTextBox);
            advancedRequestCheckBox = new SettingsToggle();
            advancedRequestCheckBox.SetBounds(26, 300, 500, 26);
            advancedRequestCheckBox.Text = Localization.Text(config, "AdvancedRequest");
            itemEditorPanel.Controls.Add(advancedRequestCheckBox);
            advancedRequestCheckBox.CheckedChanged += delegate { LayoutItemEditor(true); };

            itemPreviewGroupBox = AddGroup(itemEditorPanel, Localization.Text(config, "ItemTestResult"), 14, 394, 576, 248);
            testItemButton = AddButton(itemPreviewGroupBox, Localization.Text(config, "TestItem"), 12, 36, 96, TestItemButtonClick);
            itemPreviewTextBox = AddMultilineTextBox(itemPreviewGroupBox, 12, 78, 516, 92, "");
            itemPreviewTextBox.ReadOnly = true;
            itemPreviewTextBox.TextChanged += delegate
            {
                if (layoutReady && itemPreviewTextBox.TextLength > 0 && settingsPages[3].Visible)
                    itemEditorPanel.ScrollControlIntoView(itemPreviewGroupBox);
            };
            itemPreviewPictureBox = new PictureBox();
            itemPreviewPictureBox.SizeMode = PictureBoxSizeMode.Zoom;
            itemPreviewPictureBox.Visible = false;
            itemPreviewGroupBox.Controls.Add(itemPreviewPictureBox);


            ReloadItemList(editingItems.Count > 0 ? 0 : -1);
            SetEditorEnabled(editingItems.Count > 0);

            Button saveButton = new SettingsButton();
            saveButton.Text = Localization.Text(config, "Save");
            saveButton.SetBounds(974, 690, 100, 36);
            StyleButton(saveButton, true);
            saveButton.Click += SaveButtonClick;
            Controls.Add(saveButton);
            Button cancelButton = AddButton(this, Localization.Text(config, "Cancel"), 862, 690, 100, delegate { Close(); });
            cancelButton.Height = 36;
            cancelButton.DialogResult = DialogResult.Cancel;
            CancelButton = cancelButton;
            AddHint(this, Localization.Text(config, "SaveHint"), 214, 698, 600).Height = 24;

            AcceptButton = saveButton;

            GC.KeepAlive(addCustomButton);
            GC.KeepAlive(duplicateButton);
            GC.KeepAlive(deleteButton);
            GC.KeepAlive(upButton);
            GC.KeepAlive(downButton);
            GC.KeepAlive(insertItemsButton);
            GC.KeepAlive(insertTimeButton);
            GC.KeepAlive(insertDateButton);
            GC.KeepAlive(insertCountButton);

            ApplyDpiLayoutScale();
            layoutReady = true;
            FinishDisplayPage(displayTab);
            LayoutWindowSettings();
            UpdateTimingControls();
            LayoutRequestSettings();
            ApplyControlTheme(this);
            UpdateTimingControls();
            UpdateItemTypeUi();
            LayoutRequestSettings();
            UpdateDisplayTemplateUi();
            LayoutWindowSettings();
            AlignInputLabels();
            SelectSettingsPage(0);
        }

        private void SaveButtonClick(object sender, EventArgs e)
        {
            string displayTemplate = GetDisplayTemplate();
            if (displayTemplate.IndexOf("{items}", StringComparison.Ordinal) < 0)
            {
                MessageBox.Show(this, Localization.Text(Config, "ValidationDisplayTemplateItemsRequired"), "PinPulse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                DialogResult = DialogResult.None;
                return;
            }

            if (!SaveCurrentEditor(true))
            {
                DialogResult = DialogResult.None;
                return;
            }

            if (!ValidateItems())
            {
                DialogResult = DialogResult.None;
                return;
            }

            HardwareConfig hardwareConfig = ReadHardwareConfig();
            if (!HasEnabledItems(editingItems) && !hardwareConfig.AnyEnabled)
            {
                MessageBox.Show(this, Localization.Text(Config, "ValidationApiItemsRequired"), "PinPulse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                DialogResult = DialogResult.None;
                return;
            }

            if (hardwareConfig.SensorUrl.Length > 0 &&
                (hardwareConfig.IsEnabled("cpuTemperature") || hardwareConfig.IsEnabled("memoryTemperature") || hardwareConfig.IsEnabled("gpuTemperature")))
            {
                Uri sensorUri;
                if (!Uri.TryCreate(hardwareConfig.SensorUrl, UriKind.Absolute, out sensorUri) ||
                    (sensorUri.Scheme != Uri.UriSchemeHttp && sensorUri.Scheme != Uri.UriSchemeHttps))
                {
                    SelectSettingsPage(4);
                    MessageBox.Show(this, Localization.Text(Config, "HardwareSensorUrlInvalid"), "PinPulse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    hardwareSensorUrlTextBox.Focus(); DialogResult = DialogResult.None; return;
                }
            }

            Color selectedColor;
            TextBox invalidColorInput = !TryParseColorHex(windowFontColorTextBox.Text, out selectedColor)
                ? windowFontColorTextBox
                : (!windowBackgroundTransparentCheckBox.Checked && !TryParseColorHex(windowBackgroundColorTextBox.Text, out selectedColor)
                    ? windowBackgroundColorTextBox : null);
            if (invalidColorInput != null)
            {
                SelectSettingsPage(2);
                MessageBox.Show(this, Localization.Text(Config, "ValidationColorInvalid"), "PinPulse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                invalidColorInput.Focus();
                DialogResult = DialogResult.None;
                return;
            }

            try
            {
                StartupManager.SetEnabled(startWithWindowsCheckBox.Checked);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, Localization.Text(Config, "StartupUpdateFailed") + Environment.NewLine + ex.Message, "PinPulse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                DialogResult = DialogResult.None;
                return;
            }

            Config.Language = GetSelectedLanguage();
            Config.DisplayTemplate = displayTemplate;
            Config.ItemSeparator = SelectedItemSeparator();
            Config.DisplayRows = SelectedDisplayRows();
            Config.DisplayExcludedFields = SelectedExcludedFields();
            Config.StartWithWindows = startWithWindowsCheckBox.Checked;
            Config.WindowDisplayMode = windowDisplayModeComboBox.SelectedIndex == 1 ? "taskbar" : "floating";
            Config.Hardware = hardwareConfig;
            Config.TaskbarMaxWidth = windowLimitWidthCheckBox.Checked ? Convert.ToInt32(windowMaxWidthNumeric.Value) : 0;
            Config.WindowMaxHeight = 0;
            Config.TaskbarFontFamily = GetSelectedFontFamily();
            Config.TaskbarFontSize = Convert.ToInt32(taskbarFontSizeNumeric.Value);
            Config.TaskbarFontBold = taskbarFontBoldCheckBox.Checked;
            Config.WindowTextAlignment = SelectedTextAlignment();
            Config.WindowFontColor = AppConfig.NormalizeColorHex(windowFontColorTextBox.Text, "#000000");
            Config.WindowTextWrap = true;
            Config.WindowBackgroundColor = GetSelectedBackgroundColor();
            Config.WindowBackgroundTransparent = windowBackgroundTransparentCheckBox.Checked;
            Config.Items = CloneItems(editingItems);

            EventHandler saved = Saved;
            if (saved != null)
            {
                saved(this, EventArgs.Empty);
            }
        }

        private void ChooseBackgroundColorButtonClick(object sender, EventArgs e)
        {
            using (ColorDialog dialog = new ColorDialog())
            {
                Color color;
                dialog.Color = TryParseColorHex(windowBackgroundColorTextBox.Text, out color) ? color : Color.White;
                dialog.FullOpen = true;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    windowBackgroundColorTextBox.Text = ColorToHex(dialog.Color);
                }
            }
        }

        private HardwareConfig ReadHardwareConfig()
        {
            HardwareConfig result = new HardwareConfig();
            result.RefreshSeconds = Convert.ToInt32(hardwareRefreshNumeric.Value);
            result.SensorUrl = hardwareSensorUrlTextBox.Text.Trim();
            foreach (var pair in hardwareCheckBoxes) result.MetricsEnabled[pair.Key] = pair.Value.Checked;
            return result;
        }

        private void ChooseFontColorButtonClick(object sender, EventArgs e)
        {
            using (ColorDialog dialog = new ColorDialog())
            {
                Color color;
                dialog.Color = TryParseColorHex(windowFontColorTextBox.Text, out color) ? color : Color.Black;
                dialog.FullOpen = true;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    windowFontColorTextBox.Text = ColorToHex(dialog.Color);
            }
        }

        private void UpdateFontColorPreview()
        {
            Color color;
            windowFontColorPreviewPanel.BackColor = TryParseColorHex(windowFontColorTextBox.Text, out color) ? color : SettingsTheme.DisabledSurface;
        }

        private void WindowBackgroundColorTextBoxChanged(object sender, EventArgs e)
        {
            UpdateBackgroundPreview();
        }

        private Panel AddSettingsPage(string titleKey)
        {
            Panel page = new Panel();
            page.SetBounds(200, 100, 884, 560);
            page.AutoScroll = true;
            page.Text = Localization.Text(Config, titleKey);
            Controls.Add(page);
            int index = settingsPages.Count;
            settingsPages.Add(page);
            Button button = AddButton(this, page.Text, 16, 132 + index * 54, 152, delegate { SelectSettingsPage(index); });
            button.Height = 46;
            ((SettingsButton)button).NavigationIndex = index;
            button.BackColor = SettingsTheme.Sidebar;
            button.TextAlign = ContentAlignment.MiddleLeft;
            button.Padding = new Padding(12, 0, 0, 0);
            navigationButtons.Add(button);
            return page;
        }

        private void SelectSettingsPage(int index)
        {
            if (index == 2) index = 1;
            for (int i = 0; i < settingsPages.Count; i++)
            {
                bool active = i == index;
                settingsPages[i].Visible = active;
                ((SettingsButton)navigationButtons[i]).Selected = active;
                navigationButtons[i].Invalidate();
                navigationButtons[i].FlatAppearance.BorderSize = 0;
            }
            pageTitle.Text = settingsPages[index].Text;
            string[] descriptions = { "GeneralDescription", "DisplayDescription", "WindowDescription", "ItemsDescription", "HardwareDescription" };
            pageDescription.Text = Localization.Text(Config, descriptions[index]);
        }

        private void SetInputVisible(Control input, bool visible)
        {
            if (input == null) return;
            FieldHost(input).Visible = visible;
            input.Visible = visible;
            foreach (InputLabelBinding binding in inputLabelBindings)
            {
                if (binding.Input == input) binding.Label.Visible = visible;
            }
        }

        private void PlaceInputRow(Control input, int top)
        {
            FieldHost(input).Top = ScaleValue(top, layoutScale);
            foreach (InputLabelBinding binding in inputLabelBindings)
            {
                if (binding.Input == input) AlignLabelWithInput(binding.Label, input, binding.AlignWithFirstLine);
            }
        }

        private void LayoutWindowSettings()
        {
            if (!layoutReady) return;
            windowSizeGroup.SuspendLayout();
            windowLimitWidthCheckBox.Top = ScaleValue(40, layoutScale);
            PlaceInputRow(windowMaxWidthNumeric, 36);
            windowMaxWidthNumeric.Enabled = windowLimitWidthCheckBox.Checked;
            windowSizeGroup.Height = ScaleValue(86, layoutScale);
            windowAppearanceGroup.Top = windowSizeGroup.Bottom + ScaleValue(SettingsTheme.CardGap, layoutScale);
            windowBackgroundGroup.Top = windowAppearanceGroup.Bottom + ScaleValue(SettingsTheme.CardGap, layoutScale);
            bool opaque = !windowBackgroundTransparentCheckBox.Checked;
            foreach (Control control in windowBackgroundGroup.Controls)
                if (control != windowBackgroundTransparentCheckBox) { control.Enabled = opaque; control.Visible = opaque; }
            windowBackgroundTransparentCheckBox.Top = ScaleValue(36, layoutScale);
            PlaceInputRow(windowBackgroundColorTextBox, 80);
            windowBackgroundPreviewPanel.Top = ScaleValue(86, layoutScale);
            foreach (Control control in windowBackgroundGroup.Controls)
                if (control is Button) control.Top = ScaleValue(82, layoutScale);
            windowBackgroundGroup.Height = ScaleValue(opaque ? 130 : 78, layoutScale);
            windowSizeGroup.ResumeLayout(false);
            PositionDisplayCards();
            UpdateStyledPreview();
        }

        private void DisplayFormatComboBoxSelectedIndexChanged(object sender, EventArgs e)
        {
            if (updatingDisplayTemplate)
            {
                return;
            }

            DisplayFormatOption option = displayFormatComboBox.SelectedItem as DisplayFormatOption;
            if (option == null)
            {
                return;
            }

            if (option.Template != null)
            {
                updatingDisplayTemplate = true;
                try
                {
                    displayTemplateTextBox.Text = option.Template;
                }
                finally
                {
                    updatingDisplayTemplate = false;
                }
            }

            UpdateDisplayTemplateUi();
        }

        private void DisplayTemplateTextBoxChanged(object sender, EventArgs e)
        {
            if (!updatingDisplayTemplate)
            {
                SelectDisplayFormatForTemplate(displayTemplateTextBox.Text);
            }

            UpdateDisplayTemplateUi();
        }

        private void InsertDisplayItemsButtonClick(object sender, EventArgs e)
        {
            InsertDisplayToken("{items}");
        }

        private void InsertDisplayTimeButtonClick(object sender, EventArgs e)
        {
            InsertDisplayToken("{time}");
        }

        private void InsertDisplayDateButtonClick(object sender, EventArgs e)
        {
            InsertDisplayToken("{date}");
        }

        private void InsertDisplayCountButtonClick(object sender, EventArgs e)
        {
            InsertDisplayToken("{count}");
        }

        private void ItemPreviewSourceChanged(object sender, EventArgs e)
        {
            if (!loadingItem)
            {
                UpdateDisplayTemplateUi();
            }
        }

        private void ItemListBoxSelectedIndexChanged(object sender, EventArgs e)
        {
            if (loadingItem)
            {
                return;
            }

            SaveCurrentEditor(false);
            currentItemIndex = itemListBox.SelectedIndex;
            LoadCurrentEditor();
        }

        private void AddCustomButtonClick(object sender, EventArgs e)
        {
            SaveCurrentEditor(false);
            ApiItemConfig item = CreateBlankItem();
            item.Id = UniqueItemId(item.Id);
            editingItems.Add(item);
            ReloadItemList(editingItems.Count - 1);
            UpdateDisplayTemplateUi();
        }

        private void TestItemButtonClick(object sender, EventArgs e)
        {
            if (!SaveCurrentEditor(true) || currentItemIndex < 0 || currentItemIndex >= editingItems.Count)
            {
                return;
            }

            ApiItemConfig item = CloneItem(editingItems[currentItemIndex]);
            ClearImagePreview();
            itemPreviewTextBox.Text = Localization.Text(Config, "TestingItem");
            itemEditorPanel.ScrollControlIntoView(itemPreviewGroupBox);
            int testTimeout = item.TimeoutSeconds;
            testItemButton.Enabled = false;

            Task<MonitorContent> task = Task.Factory.StartNew<MonitorContent>(delegate
            {
                return MonitorService.RenderItem(item, testTimeout);
            });

            task.ContinueWith(delegate(Task<MonitorContent> completed)
            {
                if (IsDisposed || !IsHandleCreated)
                {
                    return;
                }

                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        testItemButton.Enabled = currentItemIndex >= 0;
                        if (completed.IsFaulted)
                        {
                            Exception ex = completed.Exception == null ? null : completed.Exception.GetBaseException();
                            itemPreviewTextBox.Text = Localization.Text(Config, "TestItemFailed") + Environment.NewLine + (ex == null ? "" : ex.Message);
                        }
                        else
                        {
                            MonitorContent content = completed.Result;
                            itemPreviewTextBox.Text = Localization.Text(Config, "PreviewRendered") + Environment.NewLine +
                                content.Text + Environment.NewLine + Environment.NewLine +
                                Localization.Text(Config, "PreviewResponse") + Environment.NewLine + Shorten(content.RawResponse, 3000);
                            if (content.Images.Count > 0)
                            {
                                itemPreviewPictureBox.Image = CreateImagePreview(content);
                                itemPreviewPictureBox.Visible = true;
                            }
                            LayoutImagePreview();
                        }
                    }));
                }
                catch (Exception ex)
                {
                    Program.LogException(ex, "Item test callback could not reach settings UI");
                }
            });
        }

        private Font OwnFont(Font font)
        {
            ownedFonts.Add(font);
            return font;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) layoutFieldToolTip.Dispose();
            if (disposing && displayPreviewTimer != null) displayPreviewTimer.Dispose();
            if (disposing && itemPreviewPictureBox != null)
            {
                Image image = itemPreviewPictureBox.Image;
                itemPreviewPictureBox.Image = null;
                if (image != null) image.Dispose();
            }
            base.Dispose(disposing);
            if (disposing)
            {
                foreach (Font font in ownedFonts) font.Dispose();
                ownedFonts.Clear();
            }
        }

        private void ClearImagePreview()
        {
            Image previous = itemPreviewPictureBox.Image;
            itemPreviewPictureBox.Image = null;
            itemPreviewPictureBox.Visible = false;
            if (previous != null) previous.Dispose();
            LayoutImagePreview();
        }

        private void LayoutImagePreview()
        {
            if (itemPreviewPictureBox == null) return;
            Control field = FieldHost(itemPreviewTextBox);
            int available = Math.Max(1, itemPreviewGroupBox.ClientSize.Width - field.Left * 2);
            field.Width = itemPreviewPictureBox.Visible ? available / 2 : available;
            itemPreviewPictureBox.Bounds = new Rectangle(field.Right + 4, field.Top,
                Math.Max(1, available - field.Width - 4), field.Height);
        }

        private static Bitmap CreateImagePreview(MonitorContent content)
        {
            Bitmap preview = new Bitmap(512, 512);
            using (Graphics graphics = Graphics.FromImage(preview))
            {
                graphics.Clear(Color.White);
                graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                int cellHeight = Math.Max(1, 512 / content.Images.Count);
                for (int i = 0; i < content.Images.Count; i++)
                {
                    using (Bitmap image = MonitorContent.DecodeImage(content.Images[i]))
                    {
                        float scale = Math.Min(512F / image.Width, (float)cellHeight / image.Height);
                        float width = image.Width * scale, height = image.Height * scale;
                        graphics.DrawImage(image, (512 - width) / 2, i * cellHeight + (cellHeight - height) / 2, width, height);
                    }
                }
            }
            return preview;
        }

        private void DuplicateButtonClick(object sender, EventArgs e)
        {
            if (currentItemIndex < 0 || currentItemIndex >= editingItems.Count)
            {
                return;
            }

            SaveCurrentEditor(false);
            ApiItemConfig item = CloneItem(editingItems[currentItemIndex]);
            item.Id = UniqueItemId(item.Id + "-copy");
            item.Name = item.Name + " Copy";
            editingItems.Insert(currentItemIndex + 1, item);
            ReloadItemList(currentItemIndex + 1);
            UpdateDisplayTemplateUi();
        }

        private void DeleteButtonClick(object sender, EventArgs e)
        {
            if (currentItemIndex < 0 || currentItemIndex >= editingItems.Count)
            {
                return;
            }

            editingItems.RemoveAt(currentItemIndex);
            int nextIndex = editingItems.Count == 0 ? -1 : Math.Min(currentItemIndex, editingItems.Count - 1);
            currentItemIndex = -1;
            ReloadItemList(nextIndex);
            UpdateDisplayTemplateUi();
        }

        private void MoveUpButtonClick(object sender, EventArgs e)
        {
            MoveCurrentItem(-1);
        }

        private void MoveDownButtonClick(object sender, EventArgs e)
        {
            MoveCurrentItem(1);
        }

        private void MoveCurrentItem(int direction)
        {
            if (currentItemIndex < 0 || currentItemIndex >= editingItems.Count)
            {
                return;
            }

            int target = currentItemIndex + direction;
            if (target < 0 || target >= editingItems.Count)
            {
                return;
            }

            SaveCurrentEditor(false);
            ApiItemConfig item = editingItems[currentItemIndex];
            editingItems.RemoveAt(currentItemIndex);
            editingItems.Insert(target, item);
            ReloadItemList(target);
            UpdateDisplayTemplateUi();
        }

        private bool SaveCurrentEditor(bool showErrors)
        {
            if (currentItemIndex < 0 || currentItemIndex >= editingItems.Count)
            {
                return true;
            }

            ApiItemConfig item = editingItems[currentItemIndex];
            string previousLayoutKey = "item:" + item.EffectiveId(currentItemIndex);
            item.Enabled = itemEnabledCheckBox.Checked;
            item.Name = itemNameTextBox.Text.Trim();
            item.Id = itemIdTextBox.Text.Trim();
            if (layoutMode == 2 && item.Id.Length == 0)
            {
                item.Id = previousLayoutKey.Substring(5);
                itemIdTextBox.Text = item.Id;
            }
            item.Type = ApiItemConfig.TypeCustomApi;
            item.IntervalSeconds = Convert.ToInt32(itemIntervalNumeric.Value);
            item.TimeoutSeconds = Convert.ToInt32(itemTimeoutNumeric.Value);

            Dictionary<string, string> headers;
            string headerError;
            if (!TryReadHeaders(itemHeadersTextBox.Text, out headers, out headerError))
            {
                if (showErrors)
                {
                    MessageBox.Show(this, Localization.Text(Config, "ValidationHeadersInvalid") + Environment.NewLine + headerError, "PinPulse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
            }
            else
            {
                item.Headers = headers;
            }

            item.Url = itemUrlTextBox.Text.Trim();
            item.Method = Convert.ToString(itemMethodComboBox.SelectedItem);
            item.Template = itemTemplateTextBox.Text.Trim();
            item.Body = itemBodyTextBox.Text;

            AppConfig.ApplyItemTypeDefaults(item);

            if (showErrors && item.Url.Length == 0)
            {
                MessageBox.Show(this, Localization.Text(Config, "ValidationApiUrlRequired"), "PinPulse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            RemapLayoutKey(previousLayoutKey, "item:" + item.EffectiveId(currentItemIndex));
            RefreshCurrentListItem();
            UpdateDisplayTemplateUi();
            return true;
        }

        private bool ValidateItems()
        {
            for (int i = 0; i < editingItems.Count; i++)
            {
                ApiItemConfig item = editingItems[i];
                if (item != null)
                {
                    AppConfig.ApplyItemTypeDefaults(item);
                }

                if (item != null && item.Enabled && item.Type == ApiItemConfig.TypeCoin && AppConfig.AlternativeMeDataId(item.Symbol).Length == 0)
                {
                    ReloadItemList(i);
                    MessageBox.Show(this, Localization.Text(Config, "ValidationCoinSymbolUnsupported"), "PinPulse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }

                if (item != null && item.Enabled && String.IsNullOrWhiteSpace(item.Url))
                {
                    ReloadItemList(i);
                    MessageBox.Show(this, Localization.Text(Config, "ValidationApiUrlRequired"), "PinPulse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
            }

            return true;
        }

        private void LoadCurrentEditor()
        {
            if (currentItemIndex < 0 || currentItemIndex >= editingItems.Count)
            {
                SetEditorEnabled(false);
                return;
            }

            loadingItem = true;
            ApiItemConfig item = editingItems[currentItemIndex];
            itemEditorPanel.AutoScrollPosition = Point.Empty;
            AppConfig.ApplyItemTypeDefaults(item);
            itemEnabledCheckBox.Checked = item.Enabled;
            itemNameTextBox.Text = item.Name;
            itemIdTextBox.Text = item.Id;
            itemUrlTextBox.Text = item.Url;
            itemTemplateTextBox.Text = item.Template;
            itemIntervalNumeric.Value = Clamp(item.IntervalSeconds > 0 ? item.IntervalSeconds : Config.RefreshSeconds, AppConfig.MinRefreshSeconds, AppConfig.MaxRefreshSeconds);
            itemTimeoutNumeric.Value = Clamp(item.TimeoutSeconds > 0 ? item.TimeoutSeconds : Config.RequestTimeoutSeconds, 3, 120);
            itemHeadersTextBox.Text = HeadersToText(item.Headers);
            itemBodyTextBox.Text = item.Body;
            bool customHeaders = false;
            if (item.Headers != null)
            {
                foreach (KeyValuePair<string, string> header in item.Headers)
                    if (!String.Equals(header.Key, "Accept", StringComparison.OrdinalIgnoreCase) || header.Value != "application/json") customHeaders = true;
            }
            advancedRequestCheckBox.Checked = !String.Equals(item.Method, "GET", StringComparison.OrdinalIgnoreCase) ||
                !String.IsNullOrEmpty(item.Body) || customHeaders;
            ClearImagePreview();
            itemPreviewTextBox.Text = "";
            SelectMethod(item.Method);
            SetEditorEnabled(true);
            UpdateTimingControls();
            UpdateItemTypeUi();
            LayoutRequestSettings();
            loadingItem = false;
        }

        private void UpdateItemTypeUi()
        {
            itemPrimaryParamLabel.Visible = false;
            SetInputVisible(itemPrimaryParamTextBox, false);
            itemQuoteCurrencyLabel.Visible = false;
            SetInputVisible(itemQuoteCurrencyComboBox, false);
            itemUrlLabel.Visible = true;
            SetInputVisible(itemUrlTextBox, true);
            itemTemplateLabel.Visible = true;
            SetInputVisible(itemTemplateTextBox, true);
            itemTemplateHintLabel.Visible = true;
            itemRequestGroupBox.Visible = advancedRequestCheckBox.Checked;

            LayoutItemEditor(true);
        }

        private void LayoutItemEditor(bool custom)
        {
            if (!layoutReady) return;
            float scale = layoutScale;
            Point scroll = itemEditorPanel.AutoScrollPosition;
            itemEditorPanel.AutoScrollPosition = Point.Empty;
            itemSourceGroupBox.Height = ScaleValue(custom ? 168 : 86, scale);
            itemTimingGroupBox.Top = itemSourceGroupBox.Bottom + ScaleValue(SettingsTheme.CardGap, scale);
            advancedRequestCheckBox.Top = itemTimingGroupBox.Bottom + ScaleValue(10, scale);
            itemRequestGroupBox.Visible = advancedRequestCheckBox.Checked;
            itemRequestGroupBox.Top = advancedRequestCheckBox.Bottom + ScaleValue(6, scale);
            itemPreviewGroupBox.Top = (advancedRequestCheckBox.Checked ? itemRequestGroupBox.Bottom : advancedRequestCheckBox.Bottom) + ScaleValue(10, scale);
            int bottomPadding = ScaleValue(12, scale);
            int previewHeight = ScaleValue(248, scale);
            itemPreviewGroupBox.Height = previewHeight;
            FieldHost(itemPreviewTextBox).Height = Math.Max(ScaleValue(30, scale), previewHeight - ScaleValue(92, scale));
            LayoutImagePreview();
            itemEditorPanel.AutoScrollMinSize = new Size(0, itemPreviewGroupBox.Bottom + bottomPadding);
            itemEditorPanel.AutoScrollPosition = new Point(-scroll.X, -scroll.Y);
        }

        private void LayoutRequestSettings()
        {
            if (!layoutReady) return;
            bool body = !String.Equals(itemMethodComboBox.Text, "GET", StringComparison.OrdinalIgnoreCase);
            SetInputVisible(itemBodyTextBox, body);
            FieldHost(itemHeadersTextBox).SetBounds(ScaleValue(116, layoutScale), ScaleValue(82, layoutScale), ScaleValue(452, layoutScale), ScaleValue(56, layoutScale));
            FieldHost(itemBodyTextBox).SetBounds(ScaleValue(116, layoutScale), ScaleValue(154, layoutScale), ScaleValue(452, layoutScale), ScaleValue(64, layoutScale));
            foreach (InputLabelBinding binding in inputLabelBindings)
            {
                if (binding.Input == itemBodyTextBox || binding.Input == itemHeadersTextBox)
                {
                    binding.Label.Left = ScaleValue(12, layoutScale);
                    binding.Label.Width = ScaleValue(90, layoutScale);
                    AlignLabelWithInput(binding.Label, binding.Input, true);
                }
            }
            itemRequestGroupBox.Height = ScaleValue(body ? 232 : 152, layoutScale);
            LayoutItemEditor(true);
        }

        private void ReloadItemList(int selectedIndex)
        {
            loadingItem = true;
            itemListBox.Items.Clear();
            for (int i = 0; i < editingItems.Count; i++)
            {
                itemListBox.Items.Add(new ApiItemListOption(editingItems[i], i));
            }

            if (selectedIndex >= 0 && selectedIndex < itemListBox.Items.Count)
            {
                itemListBox.SelectedIndex = selectedIndex;
                currentItemIndex = selectedIndex;
            }
            else
            {
                currentItemIndex = -1;
            }

            loadingItem = false;
            LoadCurrentEditor();
        }

        private void RefreshCurrentListItem()
        {
            if (currentItemIndex < 0 || currentItemIndex >= editingItems.Count)
            {
                return;
            }

            int selectedIndex = itemListBox.SelectedIndex;
            loadingItem = true;
            try
            {
                itemListBox.Items[currentItemIndex] = new ApiItemListOption(editingItems[currentItemIndex], currentItemIndex);
                if (selectedIndex >= 0 && selectedIndex < itemListBox.Items.Count)
                {
                    itemListBox.SelectedIndex = selectedIndex;
                }
            }
            finally
            {
                loadingItem = false;
            }
        }

        private void SetEditorEnabled(bool enabled)
        {
            itemEditorPanel.Visible = enabled;
            if (emptyItemsLabel != null) emptyItemsLabel.Visible = !enabled;
            foreach (Control control in itemEditorPanel.Controls)
            {
                control.Enabled = enabled;
            }

            UpdateTimingControls();
            UpdateItemTypeUi();
        }

        private void UpdateTimingControls()
        {
            if (layoutReady)
            {
                PlaceInputRow(itemIntervalNumeric, 36);
                PlaceInputRow(itemTimeoutNumeric, 36);
                itemTimingGroupBox.Height = ScaleValue(86, layoutScale);
                LayoutItemEditor(true);
            }
        }

        private ApiItemConfig CreateBlankItem()
        {
            ApiItemConfig item = new ApiItemConfig();
            item.Type = ApiItemConfig.TypeCustomApi;
            item.Id = "item" + (editingItems.Count + 1).ToString();
            item.Name = Localization.Text(Config, "NewItemName");
            item.Method = "GET";
            item.Template = "${$.value}";
            item.IntervalSeconds = 10;
            item.TimeoutSeconds = 5;
            item.Headers["Accept"] = "application/json";
            return item;
        }

        private string UniqueItemId(string preferredId)
        {
            string baseId = String.IsNullOrWhiteSpace(preferredId) ? "item" + (editingItems.Count + 1).ToString() : preferredId.Trim();
            string candidate = baseId;
            int suffix = 2;
            while (ContainsItemId(candidate))
            {
                candidate = baseId + "-" + suffix.ToString();
                suffix++;
            }

            return candidate;
        }

        private bool ContainsItemId(string id)
        {
            for (int i = 0; i < editingItems.Count; i++)
            {
                ApiItemConfig item = editingItems[i];
                if (item != null && String.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private Label AddLabel(Control parent, string text, int left, int top, int width)
        {
            Label label = new Label();
            label.Text = text;
            label.Left = left;
            label.Top = top;
            label.Width = width;
            label.Height = 22;
            label.TextAlign = ContentAlignment.MiddleLeft;
            parent.Controls.Add(label);
            return label;
        }

        private Label AddInputLabel(Control parent, string text, int left, int width, Control input)
        {
            Label label = AddLabel(parent, text, left, input.Top, width);
            inputLabelBindings.Add(new InputLabelBinding(label, input, false));
            AlignLabelWithInput(label, input, false);
            return label;
        }

        private Label AddMultilineInputLabel(Control parent, string text, int left, int width, Control input)
        {
            Label label = AddLabel(parent, text, left, input.Top, width);
            inputLabelBindings.Add(new InputLabelBinding(label, input, true));
            AlignLabelWithInput(label, input, true);
            return label;
        }

        private Label AddUnitLabel(Control parent, string text, Control input)
        {
            Label label = AddInputLabel(parent, text, input.Right + 8, 30, input);
            label.ForeColor = SettingsTheme.Muted;
            return label;
        }

        private void AlignLabelWithInput(Label label, Control input)
        {
            AlignLabelWithInput(label, input, false);
        }

        private void AlignLabelWithInput(Label label, Control input, bool alignWithFirstLine)
        {
            Control host = FieldHost(input);
            int referenceHeight = host.Height;
            if (alignWithFirstLine)
            {
                int lineHeight = TextRenderer.MeasureText("Ag", input.Font).Height + 6;
                referenceHeight = Math.Min(input.Height, lineHeight);
            }

            label.Height = Math.Max(1, referenceHeight);
            label.Top = host.Top + (alignWithFirstLine && host != input ? ScaleValue(10, Math.Max(layoutScale, input.Font.Size / 9F)) : 0);
        }

        private void AlignInputLabels()
        {
            for (int i = 0; i < inputLabelBindings.Count; i++)
            {
                InputLabelBinding binding = inputLabelBindings[i];
                if (binding.Label != null && binding.Input != null)
                {
                    AlignLabelWithInput(binding.Label, binding.Input, binding.AlignWithFirstLine);
                }
            }
        }

        private Label AddHint(Control parent, string text, int left, int top, int width)
        {
            Label label = new Label();
            label.Text = text;
            label.Left = left;
            label.Top = top;
            label.Width = width;
            label.Height = 34;
            label.ForeColor = SettingsTheme.Muted;
            parent.Controls.Add(label);
            return label;
        }

        private GroupBox AddGroup(Control parent, string text, int left, int top, int width, int height)
        {
            GroupBox group = new SettingsCard();
            group.Text = text;
            group.Left = left;
            group.Top = top;
            group.Width = width == 710 ? 840 : width;
            group.Height = height;
            parent.Controls.Add(group);
            return group;
        }

        private Button AddButton(Control parent, string text, int left, int top, int width, EventHandler handler)
        {
            Button button = new SettingsButton();
            StyleButton(button, false);
            button.Text = text;
            button.Left = left;
            button.Top = top;
            button.Width = width;
            button.Height = 30;
            button.Click += handler;
            parent.Controls.Add(button);
            return button;
        }

        private static void StyleButton(Button button, bool primary)
        {
            SettingsButton themed = button as SettingsButton;
            if (themed != null) themed.Primary = primary;
            button.BackColor = primary ? SettingsTheme.Primary : SettingsTheme.SurfaceVariant;
            button.ForeColor = primary ? Color.White : SettingsTheme.Primary;
            button.Cursor = Cursors.Hand;
            button.UseVisualStyleBackColor = false;
        }

        private TextBox AddTextBox(Control parent, int left, int top, int width, string text)
        {
            TextBox textBox = new SettingsTextBox();
            textBox.Left = left;
            textBox.Top = top;
            textBox.Width = width;
            textBox.Text = text;
            parent.Controls.Add(textBox);
            return textBox;
        }

        private TextBox AddMultilineTextBox(Control parent, int left, int top, int width, int height, string text)
        {
            TextBox textBox = new SettingsTextBox();
            textBox.Left = left;
            textBox.Top = top;
            textBox.Width = width;
            textBox.Height = height;
            textBox.Multiline = true;
            textBox.ScrollBars = ScrollBars.Vertical;
            textBox.Text = text;
            parent.Controls.Add(textBox);
            return textBox;
        }

        private ComboBox AddLanguageComboBox(Control parent, int left, int top, string language)
        {
            ComboBox comboBox = new WheelSafeComboBox();
            comboBox.Left = left;
            comboBox.Top = top;
            comboBox.Width = 140;
            comboBox.DropDownStyle = ComboBoxStyle.DropDownList;
            comboBox.Items.Add(new CodeOption(Localization.LanguageDisplayName(Localization.Chinese), Localization.Chinese));
            comboBox.Items.Add(new CodeOption(Localization.LanguageDisplayName(Localization.English), Localization.English));

            string normalized = Localization.NormalizeLanguage(language);
            SelectCodeOption(comboBox, normalized, 0);
            parent.Controls.Add(comboBox);
            return comboBox;
        }

        private ComboBox AddMethodComboBox(Control parent, int left, int top)
        {
            ComboBox comboBox = new WheelSafeComboBox();
            comboBox.Left = left;
            comboBox.Top = top;
            comboBox.Width = 110;
            comboBox.DropDownStyle = ComboBoxStyle.DropDownList;
            comboBox.Items.Add("GET");
            comboBox.Items.Add("POST");
            comboBox.Items.Add("PUT");
            comboBox.Items.Add("PATCH");
            comboBox.Items.Add("DELETE");
            comboBox.Items.Add("HEAD");
            comboBox.SelectedIndex = 0;
            parent.Controls.Add(comboBox);
            return comboBox;
        }

        private ComboBox AddCurrencyComboBox(Control parent, int left, int top, string currency)
        {
            ComboBox comboBox = new WheelSafeComboBox();
            comboBox.Left = left;
            comboBox.Top = top;
            comboBox.Width = 86;
            comboBox.DropDownStyle = ComboBoxStyle.DropDown;
            comboBox.Items.Add("USD");
            comboBox.Items.Add("CNY");
            comboBox.Items.Add("EUR");
            comboBox.Items.Add("JPY");
            comboBox.Items.Add("HKD");
            comboBox.Items.Add("GBP");
            comboBox.Text = String.IsNullOrWhiteSpace(currency) ? "USD" : currency.Trim().ToUpperInvariant();
            parent.Controls.Add(comboBox);
            return comboBox;
        }

        private ComboBox AddDisplayFormatComboBox(Control parent, int left, int top, string template)
        {
            ComboBox comboBox = new WheelSafeComboBox();
            comboBox.Left = left;
            comboBox.Top = top;
            comboBox.Width = 260;
            comboBox.DropDownStyle = ComboBoxStyle.DropDownList;
            comboBox.Items.Add(new DisplayFormatOption(Localization.Text(Config, "DisplayFormatSimple"), "{items}"));
            comboBox.Items.Add(new DisplayFormatOption(Localization.Text(Config, "DisplayFormatWithTime"), "{time}  {items}"));
            comboBox.Items.Add(new DisplayFormatOption(Localization.Text(Config, "DisplayFormatWithDateTime"), "{date} {time}  {items}"));
            comboBox.Items.Add(new DisplayFormatOption(Localization.Text(Config, "DisplayFormatWithCount"), "{items}  ({count})"));
            comboBox.Items.Add(new DisplayFormatOption(Localization.Text(Config, "DisplayFormatCustom"), null));
            parent.Controls.Add(comboBox);
            return comboBox;
        }

        private ComboBox AddFontFamilyComboBox(Control parent, int left, int top, string fontFamily)
        {
            ComboBox comboBox = new WheelSafeComboBox();
            comboBox.Left = left;
            comboBox.Top = top;
            comboBox.Width = 190;
            comboBox.DropDownStyle = ComboBoxStyle.DropDownList;
            comboBox.MaxDropDownItems = 12;

            using (InstalledFontCollection fonts = new InstalledFontCollection())
            {
                for (int i = 0; i < fonts.Families.Length; i++)
                {
                    comboBox.Items.Add(fonts.Families[i].Name);
                }
            }

            string selectedFont = String.IsNullOrWhiteSpace(fontFamily) ? "Microsoft YaHei UI" : fontFamily;
            int selectedIndex = comboBox.FindStringExact(selectedFont);
            if (selectedIndex < 0)
            {
                comboBox.Items.Insert(0, selectedFont);
                selectedIndex = 0;
            }

            comboBox.SelectedIndex = selectedIndex;
            parent.Controls.Add(comboBox);
            return comboBox;
        }

        private string GetSelectedLanguage()
        {
            CodeOption option = languageComboBox.SelectedItem as CodeOption;
            return option == null ? Localization.English : option.Code;
        }

        private string GetSelectedFontFamily()
        {
            string value = taskbarFontFamilyComboBox.Text.Trim();
            return value.Length == 0 ? "Microsoft YaHei UI" : value;
        }

        private string GetDisplayTemplate()
        {
            return String.IsNullOrWhiteSpace(displayTemplateTextBox.Text) ? "{items}" : displayTemplateTextBox.Text;
        }

        private void SelectDisplayFormatForTemplate(string template)
        {
            if (displayFormatComboBox == null)
            {
                return;
            }

            string normalized = String.IsNullOrWhiteSpace(template) ? "{items}" : template;
            int customIndex = displayFormatComboBox.Items.Count - 1;
            for (int i = 0; i < displayFormatComboBox.Items.Count; i++)
            {
                DisplayFormatOption option = displayFormatComboBox.Items[i] as DisplayFormatOption;
                if (option != null && option.Template != null && String.Equals(option.Template, normalized, StringComparison.Ordinal))
                {
                    SetDisplayFormatIndex(i);
                    return;
                }
            }

            SetDisplayFormatIndex(customIndex);
        }

        private void SetDisplayFormatIndex(int index)
        {
            if (displayFormatComboBox.SelectedIndex == index)
            {
                return;
            }

            updatingDisplayTemplate = true;
            try
            {
                displayFormatComboBox.SelectedIndex = index;
            }
            finally
            {
                updatingDisplayTemplate = false;
            }
        }

        private void InsertDisplayToken(string token)
        {
            displayTemplateTextBox.SelectedText = token;
            displayTemplateTextBox.Focus();
        }

        private ApiItemConfig PreviewItemAt(int index)
        {
            if (index < 0 || index >= editingItems.Count)
            {
                return null;
            }

            ApiItemConfig item = editingItems[index];
            if (index != currentItemIndex || itemTemplateTextBox == null || itemNameTextBox == null ||
                itemIdTextBox == null || itemEnabledCheckBox == null)
            {
                return item;
            }

            ApiItemConfig preview = CloneItem(item);
            preview.Enabled = itemEnabledCheckBox.Checked;
            preview.Name = itemNameTextBox.Text.Trim();
            preview.Id = itemIdTextBox.Text.Trim();
            preview.Template = itemTemplateTextBox.Text.Trim();
            preview.Type = String.Equals(preview.Template, item.Template, StringComparison.Ordinal) ? item.Type : ApiItemConfig.TypeCustomApi;
            AppConfig.ApplyItemTypeDefaults(preview);
            return preview;
        }

        private static string CreateItemPreviewText(ApiItemConfig item, int index)
        {
            if (item == null)
            {
                return "--";
            }

            string type = ApiItemConfig.NormalizeType(item.Type);
            if (type == ApiItemConfig.TypeCoin)
            {
                string symbol = String.IsNullOrWhiteSpace(item.Symbol) ? item.DisplayName(index) : item.Symbol;
                string quote = String.IsNullOrWhiteSpace(item.QuoteCurrency) ? "USD" : item.QuoteCurrency;
                string mark = quote == "USD" ? "$" : quote + " ";
                string price = String.Equals(symbol, "ETH", StringComparison.OrdinalIgnoreCase) ? "3500.00" : "65000.00";
                return symbol.ToUpperInvariant() + " " + mark + price + " (+1.20%)";
            }

            if (type == ApiItemConfig.TypeExchangeRate)
            {
                string baseCurrency = String.IsNullOrWhiteSpace(item.BaseCurrency) ? "USD" : item.BaseCurrency;
                string quoteCurrency = String.IsNullOrWhiteSpace(item.QuoteCurrency) ? "CNY" : item.QuoteCurrency;
                return baseCurrency + "/" + quoteCurrency + " 7.1800";
            }

            if (type == ApiItemConfig.TypeHttpStatus)
            {
                return item.DisplayName(index) + " OK 128ms";
            }

            if (String.IsNullOrWhiteSpace(item.Template))
            {
                return item.DisplayName(index) + ": --";
            }

            try
            {
                string rendered = JsonTemplateRenderer.Render("{}", AppConfig.DecodeTextEscapes(item.Template));
                return String.IsNullOrWhiteSpace(rendered) ? item.DisplayName(index) + ": --" : rendered;
            }
            catch
            {
                return item.DisplayName(index) + ": --";
            }
        }

        private string GetSelectedBackgroundColor()
        {
            return AppConfig.NormalizeColorHex(windowBackgroundColorTextBox.Text, "#FFFFFF");
        }

        private void UpdateBackgroundPreview()
        {
            Color color;
            windowBackgroundPreviewPanel.BackColor = TryParseColorHex(windowBackgroundColorTextBox.Text, out color) ? color : SettingsTheme.DisabledSurface;
        }

        private NumericUpDown AddNumeric(Control parent, int left, int top, int min, int max, int value)
        {
            NumericUpDown numeric = new SettingsNumericUpDown();
            numeric.Left = left;
            numeric.Top = top;
            numeric.Width = 128;
            numeric.Minimum = min;
            numeric.Maximum = max;
            numeric.Value = Clamp(value, min, max);
            parent.Controls.Add(numeric);
            return numeric;
        }

        private void SelectMethod(string method)
        {
            string value = String.IsNullOrEmpty(method) ? "GET" : method.Trim().ToUpperInvariant();
            for (int i = 0; i < itemMethodComboBox.Items.Count; i++)
            {
                if (String.Equals(Convert.ToString(itemMethodComboBox.Items[i]), value, StringComparison.OrdinalIgnoreCase))
                {
                    itemMethodComboBox.SelectedIndex = i;
                    return;
                }
            }

            itemMethodComboBox.SelectedIndex = 0;
        }

        private static void SelectCodeOption(ComboBox comboBox, string code, int fallback)
        {
            for (int i = 0; i < comboBox.Items.Count; i++)
            {
                CodeOption option = comboBox.Items[i] as CodeOption;
                if (option != null && String.Equals(option.Code, code, StringComparison.OrdinalIgnoreCase))
                {
                    comboBox.SelectedIndex = i;
                    return;
                }
            }

            comboBox.SelectedIndex = fallback;
        }

        private static bool TryReadHeaders(string text, out Dictionary<string, string> headers, out string error)
        {
            headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            error = null;
            if (String.IsNullOrWhiteSpace(text))
            {
                return true;
            }

            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                int colon = line.IndexOf(':');
                if (colon <= 0)
                {
                    error = "Line " + (i + 1).ToString() + ": " + line;
                    return false;
                }

                string key = line.Substring(0, colon).Trim();
                string value = line.Substring(colon + 1).Trim();
                if (key.Length == 0)
                {
                    error = "Line " + (i + 1).ToString() + ": " + line;
                    return false;
                }

                headers[key] = value;
            }

            return true;
        }

        private static string HeadersToText(Dictionary<string, string> headers)
        {
            if (headers == null || headers.Count == 0)
            {
                return "";
            }

            List<string> lines = new List<string>();
            foreach (KeyValuePair<string, string> pair in headers)
            {
                lines.Add(pair.Key + ": " + pair.Value);
            }

            return String.Join(Environment.NewLine, lines.ToArray());
        }

        private static string Shorten(string text, int maxLength)
        {
            if (String.IsNullOrEmpty(text) || text.Length <= maxLength)
            {
                return text;
            }

            return text.Substring(0, maxLength) + Environment.NewLine + "...";
        }

        private static bool HasEnabledItems(List<ApiItemConfig> items)
        {
            if (items == null)
            {
                return false;
            }

            for (int i = 0; i < items.Count; i++)
            {
                ApiItemConfig item = items[i];
                if (item != null && item.Enabled)
                {
                    return true;
                }
            }

            return false;
        }

        private static List<ApiItemConfig> CloneItems(List<ApiItemConfig> items)
        {
            List<ApiItemConfig> clones = new List<ApiItemConfig>();
            if (items == null)
            {
                return clones;
            }

            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] != null)
                {
                    clones.Add(CloneItem(items[i]));
                }
            }

            return clones;
        }

        private static ApiItemConfig CloneItem(ApiItemConfig source)
        {
            ApiItemConfig item = new ApiItemConfig();
            item.Type = source.Type;
            item.Symbol = source.Symbol;
            item.BaseCurrency = source.BaseCurrency;
            item.QuoteCurrency = source.QuoteCurrency;
            item.Id = source.Id;
            item.Name = source.Name;
            item.Enabled = source.Enabled;
            item.Url = source.Url;
            item.Method = source.Method;
            item.Body = source.Body;
            item.Template = source.Template;
            item.IntervalSeconds = source.IntervalSeconds;
            item.TimeoutSeconds = source.TimeoutSeconds;
            item.Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (source.Headers != null)
            {
                foreach (KeyValuePair<string, string> pair in source.Headers)
                {
                    item.Headers[pair.Key] = pair.Value;
                }
            }

            return item;
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min)
            {
                return min;
            }

            if (value > max)
            {
                return max;
            }

            return value;
        }

        private void ApplyDpiLayoutScale()
        {
            float scale = GetDpiScale();
            layoutScale = scale;
            if (scale <= 1.05F)
            {
                return;
            }

            SuspendLayout();
            try
            {
                Scale(new SizeF(scale, scale));
                ClientSize = new Size(ScaleValue(1100, scale), ScaleValue(744, scale));
                itemListBox.ItemHeight = ScaleValue(42, scale);
                MinimumSize = Size;
                LayoutDisplayEditor();
                UpdateDisplayTemplateUi();
                AlignInputLabels();
            }
            finally
            {
                ResumeLayout(false);
            }
        }

        private static int ScaleValue(int value, float scale)
        {
            return (int)Math.Round(value * scale);
        }

        private static float GetDpiScale()
        {
            IntPtr dc = GetDC(IntPtr.Zero);
            if (dc == IntPtr.Zero)
            {
                return 1F;
            }

            try
            {
                int dpi = GetDeviceCaps(dc, LOGPIXELSX);
                if (dpi <= 0)
                {
                    return 1F;
                }

                return Math.Max(1F, Math.Min(2.5F, dpi / 96F));
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, dc);
            }
        }

        private static bool TryParseColorHex(string value, out Color color)
        {
            color = Color.Empty;
            string normalized = AppConfig.NormalizeColorHex(value, "");
            if (normalized.Length == 0)
            {
                return false;
            }

            try
            {
                color = ColorTranslator.FromHtml(normalized);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string ColorToHex(Color color)
        {
            return "#" + color.R.ToString("X2") + color.G.ToString("X2") + color.B.ToString("X2");
        }

        private void DrawSourceItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            bool selected = (e.State & DrawItemState.Selected) != 0;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (Brush surface = new SolidBrush(SettingsTheme.Surface)) e.Graphics.FillRectangle(surface, e.Bounds);
            Rectangle bounds = e.Bounds; bounds.Inflate(-2, -3);
            using (GraphicsPath path = DisplayEditorSurface.Round(bounds, S(9)))
            using (Brush brush = new SolidBrush(selected ? SettingsTheme.Selection : SettingsTheme.SurfaceVariant))
                e.Graphics.FillPath(brush, path);
            ApiItemListOption option = (ApiItemListOption)itemListBox.Items[e.Index];
            float iconLeft = bounds.Left + S(12), iconTop = bounds.Top + (bounds.Height - S(16)) / 2F;
            using (Brush brush = new SolidBrush(option.IsEnabled ? SettingsTheme.Primary : SettingsTheme.Outline))
                e.Graphics.FillEllipse(brush, iconLeft, iconTop, S(16), S(16));
            if (option.IsEnabled)
                using (Pen check = new Pen(Color.White, Math.Max(1, S(1))))
                    e.Graphics.DrawLines(check, new PointF[] { new PointF(iconLeft + S(4), iconTop + S(8)),
                        new PointF(iconLeft + S(7), iconTop + S(11)), new PointF(iconLeft + S(12), iconTop + S(5)) });
            bounds.X += S(36); bounds.Width -= S(44);
            TextRenderer.DrawText(e.Graphics, option.DisplayName, e.Font, bounds,
                selected ? SettingsTheme.OnSelection : SettingsTheme.Ink,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if ((e.State & DrawItemState.Focus) != 0) e.DrawFocusRectangle();
        }

        private static Control FieldHost(Control input)
        {
            SettingsField field = input.Parent as SettingsField;
            return field != null && field.Editor == input ? field : input;
        }

        private void ApplyControlTheme(Control parent)
        {
            Control[] children = new Control[parent.Controls.Count];
            parent.Controls.CopyTo(children, 0);
            foreach (Control control in children)
            {
                if (control is SettingsField) continue;
                if (control is TextBox || control is ComboBox || control is NumericUpDown)
                {
                    Rectangle bounds = control.Bounds;
                    TextBox text = control as TextBox;
                    if (text == null || !text.Multiline) bounds.Height = S(34);
                    int tabIndex = control.TabIndex;
                    int order = parent.Controls.GetChildIndex(control);
                    SettingsField field = new SettingsField(control, layoutScale);
                    field.TabIndex = tabIndex;
                    parent.Controls.Add(field);
                    parent.Controls.SetChildIndex(field, order);
                    field.Bounds = bounds;
                    control.Enabled = true;
                    control.Visible = true;
                    field.PerformLayout();
                }
                else ApplyControlTheme(control);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            float scale = layoutScale;
            using (Brush sidebar = new SolidBrush(SettingsTheme.Sidebar))
                e.Graphics.FillRectangle(sidebar, 0, 0, 184 * scale, Height);
            using (Pen border = new Pen(SettingsTheme.Outline))
                e.Graphics.DrawLine(border, 214 * scale, 674 * scale, 1074 * scale, 674 * scale);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath logo = DisplayEditorSurface.Round(new RectangleF(24 * scale, 31 * scale, 30 * scale, 30 * scale), 10 * scale))
            using (Brush brush = new SolidBrush(SettingsTheme.Primary)) e.Graphics.FillPath(brush, logo);
            using (Pen pulse = new Pen(Color.White, 1.7F * scale))
            {
                pulse.LineJoin = LineJoin.Round;
                e.Graphics.DrawLines(pulse, new PointF[] { new PointF(30 * scale, 47 * scale), new PointF(35 * scale, 47 * scale),
                    new PointF(38 * scale, 40 * scale), new PointF(41 * scale, 52 * scale), new PointF(44 * scale, 45 * scale), new PointF(49 * scale, 45 * scale) });
            }
        }

        private sealed class SettingsCard : GroupBox
        {
            public SettingsCard()
            {
                BackColor = SettingsTheme.Surface;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(Parent == null ? SettingsTheme.Canvas : Parent.BackColor);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                float scale = Math.Max(e.Graphics.DpiX / 96F, Font.Size / 9F);
                SettingsTheme.DrawSurface(e.Graphics, Size, SettingsTheme.Surface, SettingsTheme.Outline, SettingsTheme.CardRadius, scale);
                using (Font titleFont = new Font(Font, FontStyle.Bold))
                    TextRenderer.DrawText(e.Graphics, Text, titleFont,
                        new Point((int)(14 * scale), (int)(12 * scale)), SettingsTheme.Ink, TextFormatFlags.NoPadding);
            }
        }

        private sealed class CodeOption
        {
            public readonly string Name;
            public readonly string Code;

            public CodeOption(string name, string code)
            {
                Name = name;
                Code = code;
            }

            public override string ToString()
            {
                return Name;
            }
        }

        private sealed class ApiItemListOption
        {
            private readonly ApiItemConfig item;
            private readonly int index;
            internal string DisplayName { get { return item == null ? "" : item.DisplayName(index); } }
            internal bool IsEnabled { get { return item != null && item.Enabled; } }

            public ApiItemListOption(ApiItemConfig item, int index)
            {
                this.item = item;
                this.index = index;
            }

            public override string ToString()
            {
                string name = item == null ? "" : item.DisplayName(index);
                string mark = item != null && item.Enabled ? "[x] " : "[ ] ";
                return mark + name;
            }
        }

        private sealed class InputLabelBinding
        {
            public readonly Label Label;
            public readonly Control Input;
            public readonly bool AlignWithFirstLine;

            public InputLabelBinding(Label label, Control input, bool alignWithFirstLine)
            {
                Label = label;
                Input = input;
                AlignWithFirstLine = alignWithFirstLine;
            }
        }

        private sealed class DisplayFormatOption
        {
            public readonly string Name;
            public readonly string Template;

            public DisplayFormatOption(string name, string template)
            {
                Name = name;
                Template = template;
            }

            public override string ToString()
            {
                return Name;
            }
        }

        private sealed class WheelSafeComboBox : SettingsComboBox { }

        private const int LOGPIXELSX = 88;

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern int GetDeviceCaps(IntPtr hdc, int index);
    }
}
