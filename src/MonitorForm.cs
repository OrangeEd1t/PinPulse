using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PinPulse
{
    internal sealed class MonitorForm : Form
    {
        private readonly string appDir;
        private readonly MonitorService monitorService;
        private readonly Timer refreshTimer;
        private readonly Timer visibilityTimer;
        private readonly Timer positionSaveTimer;
        private readonly NotifyIcon notifyIcon;
        private ContextMenuStrip activeMenu;
        private AppConfig config;
        private bool isRefreshing;
        private bool pendingForceApiRefresh;
        private bool isSettingsOpen;
        private bool isMenuOpen;
        private bool isClosing;
        private bool dragging;
        private bool initialPositionApplied;
        private Point dragOffset;
        private Font displayFont;
        private bool renderDirty = true;
        private readonly List<byte[]> displayImageSources = new List<byte[]>();
        private readonly List<Bitmap> displayImages = new List<Bitmap>();
        private readonly List<RectangleF> imageBounds = new List<RectangleF>();
        private int textHeight;
        private string displayText = "BTC --   ETH --";
        private readonly List<string> wrapItems = new List<string>();
        private readonly List<List<string>> gridRows = new List<List<string>>();
        private DisplayTextLayout measuredText;
        private Color displayColor = Color.Black;
        private bool displayIsError;
        private Color windowBackgroundColor = Color.White;
        private bool windowBackgroundTransparent = true;
        private bool windowTextWrap;
        private int maxWidth;
        private int maxHeight;
        private bool taskbarMode;
        private bool userHidden;
        private Rectangle taskbarArea;

        public MonitorForm(string appDir, AppConfig config)
        {
            this.appDir = appDir;
            this.config = config;
            monitorService = appDir == null ? null : new MonitorService();

            FormBorderStyle = FormBorderStyle.None;
            ShowIcon = false;
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = Color.Black;
            ForeColor = Color.Black;
            SetDisplayFont(config);
            displayColor = displayIsError ? Color.FromArgb(190, 30, 30) : ParseColor(config == null ? null : config.WindowFontColor, Color.Black);
            Height = 34;
            Width = 420;
            Padding = new Padding(10, 4, 10, 4);
            Text = "PinPulse";

            MouseDown += DragMouseDown;
            MouseMove += DragMouseMove;
            MouseUp += DragMouseUp;

            refreshTimer = new Timer();
            refreshTimer.Tick += delegate { RefreshData(); };

            visibilityTimer = new Timer();
            visibilityTimer.Interval = 2000;
            visibilityTimer.Tick += delegate { UpdateTaskbarPlacement(); EnsureShown(); };
            visibilityTimer.Start();

            positionSaveTimer = new Timer();
            positionSaveTimer.Interval = 500;
            positionSaveTimer.Tick += delegate
            {
                positionSaveTimer.Stop();
                SaveWindowPosition();
            };

            notifyIcon = new NotifyIcon();
            notifyIcon.Icon = LoadAppIcon();
            notifyIcon.Text = "PinPulse";
            notifyIcon.Visible = appDir != null;
            notifyIcon.DoubleClick += delegate { ShowSettings(); };

            if (config != null)
            {
                ApplyConfig(config);
                SetMenu(BuildMenu());
                Shown += delegate { RefreshData(); };
            }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                cp.ExStyle &= ~WS_EX_APPWINDOW;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            EnsureTopMost();
            RenderLayeredWindow();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            isClosing = true;
            base.OnFormClosing(e);
        }

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            if (IsHandleCreated && Visible)
            {
                RenderLayeredWindow();
                ScheduleWindowPositionSave();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !isClosingResourcesDisposed)
            {
                isClosingResourcesDisposed = true;
                isClosing = true;
                if (refreshTimer != null) refreshTimer.Dispose();
                if (visibilityTimer != null) visibilityTimer.Dispose();
                if (positionSaveTimer != null) positionSaveTimer.Dispose();
                if (monitorService != null) monitorService.Dispose();
                SetMenu(null);
                if (notifyIcon != null)
                {
                    Icon icon = notifyIcon.Icon;
                    notifyIcon.Visible = false;
                    notifyIcon.Dispose();
                    if (icon != null) icon.Dispose();
                }
                ClearImages();
            }
            base.Dispose(disposing);
            if (disposing && displayFont != null)
            {
                displayFont.Dispose();
                displayFont = null;
            }
        }

        private bool isClosingResourcesDisposed;

        protected override void OnHandleCreated(EventArgs e)
        {
            renderDirty = true;
            base.OnHandleCreated(e);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            renderDirty = true;
            base.OnSizeChanged(e);
        }

        private void ClearImages()
        {
            foreach (Bitmap image in displayImages) image.Dispose();
            displayImages.Clear();
            displayImageSources.Clear();
            imageBounds.Clear();
            renderDirty = true;
        }

        public void SetContent(MonitorContent content)
        {
            if (IsDisposed || isClosing) return;
            bool sameImages = displayImageSources.Count == content.Images.Count;
            for (int i = 0; sameImages && i < content.Images.Count; i++)
                sameImages = Object.ReferenceEquals(displayImageSources[i], content.Images[i]);
            if (!sameImages)
            {
                // Decode before replacing the currently displayed images so failures leave it intact.
                List<Bitmap> decoded = new List<Bitmap>();
                try
                {
                    foreach (byte[] bytes in content.Images) decoded.Add(MonitorContent.DecodeImage(bytes));
                }
                catch
                {
                    foreach (Bitmap image in decoded) image.Dispose();
                    throw;
                }
                ClearImages();
                displayImages.AddRange(decoded);
                displayImageSources.AddRange(content.Images);
            }
            bool sameWrapItems = wrapItems.Count == content.WrapItems.Count;
            for (int i = 0; sameWrapItems && i < wrapItems.Count; i++) sameWrapItems = wrapItems[i] == content.WrapItems[i];
            if (!sameWrapItems) { wrapItems.Clear(); wrapItems.AddRange(content.WrapItems); renderDirty = true; }
            bool sameRows = gridRows.Count == content.GridRows.Count;
            for (int r = 0; sameRows && r < gridRows.Count; r++)
            {
                sameRows = gridRows[r].Count == content.GridRows[r].Count;
                for (int c = 0; sameRows && c < gridRows[r].Count; c++) sameRows = gridRows[r][c] == content.GridRows[r][c];
            }
            if (!sameRows)
            {
                gridRows.Clear(); foreach (List<string> row in content.GridRows) gridRows.Add(new List<string>(row));
                renderDirty = true;
            }
            UpdateText(content.Text, false);
        }

        public void SetText(string text, bool isError)
        {
            if (wrapItems.Count > 0) { wrapItems.Clear(); renderDirty = true; }
            if (gridRows.Count > 0) { gridRows.Clear(); renderDirty = true; }
            if (displayImages.Count > 0) ClearImages();
            UpdateText(text, isError);
        }

        private void UpdateText(string text, bool isError)
        {
            if (IsDisposed || isClosing)
            {
                return;
            }

            text = text ?? "";
            if (!renderDirty && displayText == text && displayIsError == isError) return;
            renderDirty = true;
            displayText = text;
            displayIsError = isError;
            displayColor = isError ? Color.FromArgb(190, 30, 30) : ParseColor(config == null ? null : config.WindowFontColor, Color.Black);
            ResizeToText();
            if (isSettingsOpen) return;
            EnsureShown();
            RenderLayeredWindow();
        }

        public void ApplyConfig(AppConfig config)
        {
            if (config == null)
            {
                return;
            }

            bool wasTaskbar = taskbarMode;
            this.config = config;
            taskbarMode = config.WindowDisplayMode == "taskbar";
            visibilityTimer.Interval = taskbarMode ? 250 : 2000;
            if (wasTaskbar && !taskbarMode) RestoreWindowPosition();
            renderDirty = true;
            maxWidth = config.TaskbarMaxWidth <= 0 ? 0 : Clamp(config.TaskbarMaxWidth, 80, 4000);
            maxHeight = config.WindowMaxHeight <= 0 ? 0 : Clamp(config.WindowMaxHeight, 28, 4000);
            SetDisplayFont(config);
            displayColor = displayIsError ? Color.FromArgb(190, 30, 30) : ParseColor(config == null ? null : config.WindowFontColor, Color.Black);
            windowBackgroundColor = ParseColor(config.WindowBackgroundColor, Color.White);
            windowBackgroundTransparent = config.WindowBackgroundTransparent;
            windowTextWrap = config.WindowTextWrap &&
                (config.DisplayRows.Count > 0 || DisplayLayout.IsOneItemPerLine(AppConfig.DecodeTextEscapes(config.ItemSeparator)));
            ResizeToText();
            ApplyInitialWindowPosition();
            UpdateTaskbarPlacement();

            refreshTimer.Stop();
            refreshTimer.Interval = Math.Max(AppConfig.MinRefreshSeconds, config.GetPollIntervalSeconds()) * 1000;
            refreshTimer.Start();
            EnsureShown();
        }

        public void SetMenu(ContextMenuStrip menu)
        {
            if (activeMenu != null)
            {
                activeMenu.Opened -= MenuOpened;
                activeMenu.Closed -= MenuClosed;
            }

            ContextMenuStrip oldMenu = activeMenu;
            activeMenu = menu;
            if (activeMenu != null)
            {
                activeMenu.Opened += MenuOpened;
                activeMenu.Closed += MenuClosed;
            }

            ContextMenuStrip = null;
            if (notifyIcon != null) notifyIcon.ContextMenuStrip = menu;
            if (oldMenu != null && oldMenu != menu) oldMenu.Dispose();
        }

        public void EnsureShown()
        {
            if (IsDisposed || isClosing || isSettingsOpen || isMenuOpen)
            {
                return;
            }

            if (userHidden || (taskbarMode && taskbarArea.IsEmpty)) { Hide(); return; }

            if (!Visible)
            {
                Show();
            }

            if (WindowState != FormWindowState.Normal)
            {
                WindowState = FormWindowState.Normal;
            }

            TopMost = true;
            EnsureTopMost();
            RenderLayeredWindow();
        }

        private void MenuOpened(object sender, EventArgs e)
        {
            isMenuOpen = true;
            visibilityTimer.Stop();
        }

        private void MenuClosed(object sender, ToolStripDropDownClosedEventArgs e)
        {
            isMenuOpen = false;
            if (!isSettingsOpen && !visibilityTimer.Enabled)
            {
                visibilityTimer.Start();
            }
        }

        private ContextMenuStrip BuildMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add(new ToolStripMenuItem(Localization.Text(config, "MenuShowHide"), null, delegate { ToggleWindow(); }));
            menu.Items.Add(new ToolStripMenuItem(Localization.Text(config, "MenuRefreshNow"), null, delegate { RefreshData(true); }));
            menu.Items.Add(new ToolStripMenuItem(Localization.Text(config, "MenuSettings"), null, delegate { ShowSettings(); }));
            menu.Items.Add(new ToolStripMenuItem(Localization.Text(config, "MenuOpenConfigFolder"), null, delegate { OpenConfigFolder(); }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem(Localization.Text(config, "MenuExit"), null, delegate { Close(); }));
            return menu;
        }

        private void RefreshData(bool forceApiRefresh = false)
        {
            if (monitorService == null || config == null || IsDisposed || isClosing)
            {
                return;
            }
            if (isRefreshing)
            {
                pendingForceApiRefresh |= forceApiRefresh;
                return;
            }

            isRefreshing = true;
            monitorService.FetchAsync(config, forceApiRefresh).ContinueWith(delegate(Task<MonitorContent> task)
            {
                if (IsDisposed || isClosing || !IsHandleCreated)
                {
                    isRefreshing = false;
                    return;
                }

                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        try
                        {
                            if (IsDisposed || isClosing)
                            {
                                return;
                            }

                            if (task.IsFaulted)
                            {
                                Exception ex = task.Exception == null ? null : task.Exception.GetBaseException();
                                string message = ex == null ? Localization.Text(config, "UpdateFailed") : ex.Message;
                                ShowError(message);
                            }
                            else
                            {
                                ShowText(task.Result);
                            }
                        }
                        catch (Exception ex)
                        {
                            Program.LogException(ex, "Refresh UI update failed");
                        }
                        finally
                        {
                            isRefreshing = false;
                            if (pendingForceApiRefresh)
                            {
                                pendingForceApiRefresh = false;
                                RefreshData(true);
                            }
                        }
                    });
                }
                catch (Exception ex)
                {
                    isRefreshing = false;
                    Program.LogException(ex, "Refresh callback could not reach UI");
                }
            }, TaskScheduler.Default);
        }

        private void ShowText(MonitorContent content)
        {
            SetContent(content);
            notifyIcon.Text = TruncateNotifyText("PinPulse - " + content.Text);
        }

        private void ShowError(string message)
        {
            SetText(Localization.Text(config, "ApiError"), true);
            notifyIcon.Text = TruncateNotifyText("PinPulse - " + message);
        }

        private void ShowSettings()
        {
            if (config == null || isSettingsOpen)
            {
                return;
            }

            isSettingsOpen = true;
            visibilityTimer.Stop();
            refreshTimer.Stop();
            TopMost = false;

            try
            {
                using (SettingsForm settings = new SettingsForm(config))
                {
                    settings.Saved += SettingsSaved;
                    settings.ShowDialog();
                    settings.Saved -= SettingsSaved;
                }
            }
            finally
            {
                isSettingsOpen = false;
                TopMost = true;
                visibilityTimer.Start();
                if (!refreshTimer.Enabled)
                {
                    refreshTimer.Start();
                }

                EnsureShown();
            }
        }

        private void SettingsSaved(object sender, EventArgs e)
        {
            config.Save(appDir);
            SetMenu(BuildMenu());
            ApplyConfig(config);
            RefreshData();
            RenderLayeredWindow();
        }

        private void EnsureTopMost()
        {
            if (IsDisposed || !IsHandleCreated || isSettingsOpen)
            {
                return;
            }

            TopMost = true;
            SetWindowPos(
                Handle,
                HWND_TOPMOST,
                0,
                0,
                0,
                0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }

        private void ToggleWindow()
        {
            userHidden = !userHidden;
            EnsureShown();
        }

        private void OpenConfigFolder()
        {
            if (!String.IsNullOrEmpty(appDir))
            {
                Process.Start("explorer.exe", appDir);
            }
        }

        private void DragMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || (taskbarMode && taskbarArea.IsEmpty))
            {
                return;
            }

            dragging = true;
            Capture = true;
            dragOffset = e.Location;
        }

        private void DragMouseMove(object sender, MouseEventArgs e)
        {
            if (!dragging)
            {
                return;
            }

            Point screen = Cursor.Position;
            Point proposed = new Point(screen.X - dragOffset.X, screen.Y - dragOffset.Y);
            Location = taskbarMode ? ConstrainTaskbarDrag(proposed) : proposed;
        }

        private void DragMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                dragging = false;
                Capture = false;
                SaveWindowPosition();
            }
        }

        private void ScheduleWindowPositionSave()
        {
            if (taskbarMode || config == null || String.IsNullOrEmpty(appDir) || !initialPositionApplied || isSettingsOpen)
            {
                return;
            }

            positionSaveTimer.Stop();
            positionSaveTimer.Start();
        }

        private void ApplyInitialWindowPosition()
        {
            if (taskbarMode || initialPositionApplied || IsHandleCreated || Visible)
            {
                return;
            }

            initialPositionApplied = true;
            RestoreWindowPosition();
        }

        private void RestoreWindowPosition()
        {
            if (config != null && config.HasSavedWindowPosition())
            {
                Point saved = new Point(config.WindowLeft, config.WindowTop);
                if (IsPointNearAnyScreen(saved))
                {
                    Location = saved;
                    return;
                }
            }

            CenterToScreen();
        }

        private void SaveWindowPosition()
        {
            if (config == null || String.IsNullOrEmpty(appDir))
            {
                return;
            }

            if (!taskbarMode) { config.WindowLeft = Left; config.WindowTop = Top; }
            try
            {
                config.Save(appDir);
            }
            catch
            {
                // The app should keep running even if config cannot be written.
            }
        }

        private bool IsPointNearAnyScreen(Point point)
        {
            Rectangle windowBounds = new Rectangle(point.X, point.Y, Math.Max(1, Width), Math.Max(1, Height));
            foreach (Screen screen in Screen.AllScreens)
            {
                Rectangle area = screen.WorkingArea;
                area.Inflate(80, 80);
                if (area.IntersectsWith(windowBounds))
                {
                    return true;
                }
            }

            return false;
        }

        private void ResizeToText()
        {
            int maxWidth = this.maxWidth, maxHeight = this.maxHeight;
            if (taskbarMode && !taskbarArea.IsEmpty)
            {
                maxWidth = maxWidth > 0 ? Math.Min(maxWidth, taskbarArea.Width) : taskbarArea.Width;
                maxHeight = Math.Min(maxHeight > 0 ? maxHeight : taskbarArea.Height, taskbarArea.Height);
            }
            int targetWidth;
            int targetHeight;
            using (Bitmap bitmap = new Bitmap(1, 1))
            using (Graphics graphics = Graphics.FromImage(bitmap))
            {
                graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                measuredText = DisplayTextLayout.Measure(graphics, Font, displayText, wrapItems,
                    AppConfig.DecodeTextEscapes(config.ItemSeparator), 1, maxWidth, maxHeight, windowTextWrap, config.WindowTextAlignment, gridRows);
                targetWidth = measuredText.Width;
                targetHeight = (int)Math.Ceiling(measuredText.TextHeight);
            }

            imageBounds.Clear();
            textHeight = targetHeight;
            if (displayImages.Count > 0)
            {
                if (String.IsNullOrWhiteSpace(displayText)) textHeight = 0;
                Rectangle area = Screen.FromControl(this).WorkingArea;
                int widthLimit = Math.Max(1, (maxWidth > 0 ? maxWidth : area.Width) - Padding.Horizontal);
                int heightLimit = Math.Max(1, (maxHeight > 0 ? maxHeight : area.Height) - Padding.Vertical - textHeight - 4);
                float imageWidth = 0, imageHeight = 0;
                foreach (Bitmap image in displayImages)
                {
                    imageWidth = Math.Max(imageWidth, image.Width);
                    imageHeight += image.Height;
                }
                float scale = Math.Min(1F, Math.Min(widthLimit / imageWidth, heightLimit / imageHeight));
                int imageAreaWidth = Math.Max(1, (int)Math.Ceiling(imageWidth * scale));
                targetWidth = Math.Min(widthLimit + Padding.Horizontal, Math.Max(targetWidth, imageAreaWidth + Padding.Horizontal));
                float y = Padding.Top + textHeight;
                foreach (Bitmap image in displayImages)
                {
                    float w = image.Width * scale, h = image.Height * scale;
                    imageBounds.Add(new RectangleF((targetWidth - w) / 2F, y, w, h));
                    y += h;
                }
                targetHeight = textHeight + (int)Math.Ceiling(imageHeight * scale);
            }
            Width = targetWidth;
            int naturalHeight = Math.Max(28, targetHeight + Padding.Vertical + 4);
            Height = maxHeight > 0 ? Math.Min(naturalHeight, maxHeight) : naturalHeight;
            if (taskbarMode && !taskbarArea.IsEmpty)
            {
                Width = Math.Min(Width, taskbarArea.Width);
                Height = Math.Min(Height, taskbarArea.Height);
                Location = TaskbarPlacement.Constrain(taskbarArea, Size,
                    new Point(taskbarArea.Right - Width - config.TaskbarPositionOffset, taskbarArea.Bottom - Height - config.TaskbarPositionOffset));
            }
        }

        private Point ConstrainTaskbarDrag(Point proposed)
        {
            if (taskbarArea.IsEmpty) return Location;
            Point position = TaskbarPlacement.Constrain(taskbarArea, Size, proposed);
            config.TaskbarPositionOffset = taskbarArea.Width >= taskbarArea.Height
                ? taskbarArea.Right - position.X - Width : taskbarArea.Bottom - position.Y - Height;
            return position;
        }

        private void UpdateTaskbarPlacement()
        {
            if (!taskbarMode) return;
            Rectangle next = TaskbarPlacement.AvailableArea();
            if (next == taskbarArea) return;
            taskbarArea = next;
            renderDirty = true;
            if (next.IsEmpty) Hide();
            else ResizeToText();
        }

        private void RenderLayeredWindow()
        {
            try
            {
                RenderLayeredWindowCore();
            }
            catch (Exception ex)
            {
                Program.LogException(ex, "Layered window render failed");
            }
        }

        private void RenderLayeredWindowCore()
        {
            if (!renderDirty || IsDisposed || !IsHandleCreated || Width <= 0 || Height <= 0)
            {
                return;
            }

            const int renderScale = 3;
            using (Bitmap highResBitmap = new Bitmap(Width * renderScale, Height * renderScale, PixelFormat.Format32bppPArgb))
            using (Bitmap bitmap = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb))
            {
                using (Graphics graphics = Graphics.FromImage(highResBitmap))
                {
                    graphics.Clear(Color.Transparent);
                    graphics.CompositingMode = CompositingMode.SourceOver;
                    graphics.CompositingQuality = CompositingQuality.HighQuality;
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    graphics.SmoothingMode = SmoothingMode.HighQuality;
                    graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    graphics.ScaleTransform(renderScale, renderScale);

                    if (!windowBackgroundTransparent)
                    {
                        using (Brush background = new SolidBrush(Color.FromArgb(255, windowBackgroundColor)))
                        {
                            graphics.FillRectangle(background, 0, 0, Width, Height);
                        }
                    }

                    using (Brush brush = new SolidBrush(displayColor))
                    {
                        RectangleF rect = new RectangleF(
                            Padding.Left,
                            Padding.Top,
                            Math.Max(1, Width - Padding.Horizontal),
                            Math.Max(1, displayImages.Count > 0 ? textHeight : Height - Padding.Vertical));
                        if (displayImages.Count == 0 || textHeight > 0)
                            measuredText.Draw(graphics, Font, brush, rect, config.WindowTextAlignment, windowTextWrap,
                                measuredText.NaturalHeight > Height || (windowTextWrap && (maxHeight > 0 || taskbarMode)));
                    }
                }

                using (Graphics graphics = Graphics.FromImage(highResBitmap))
                {
                    graphics.ScaleTransform(renderScale, renderScale);
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    for (int i = 0; i < displayImages.Count; i++) graphics.DrawImage(displayImages[i], imageBounds[i]);
                }

                using (Graphics graphics = Graphics.FromImage(bitmap))
                {
                    graphics.Clear(Color.Transparent);
                    graphics.CompositingMode = CompositingMode.SourceCopy;
                    graphics.CompositingQuality = CompositingQuality.HighQuality;
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    graphics.SmoothingMode = SmoothingMode.HighQuality;
                    graphics.DrawImage(
                        highResBitmap,
                        new Rectangle(0, 0, Width, Height),
                        new Rectangle(0, 0, highResBitmap.Width, highResBitmap.Height),
                        GraphicsUnit.Pixel);
                }

                IntPtr screenDc = GetDC(IntPtr.Zero);
                if (screenDc == IntPtr.Zero)
                {
                    return;
                }

                IntPtr memoryDc = IntPtr.Zero;
                IntPtr bitmapHandle = IntPtr.Zero;
                IntPtr oldBitmap = IntPtr.Zero;
                try
                {
                    memoryDc = CreateCompatibleDC(screenDc);
                    if (memoryDc == IntPtr.Zero)
                    {
                        return;
                    }

                    bitmapHandle = bitmap.GetHbitmap(Color.FromArgb(0));
                    if (bitmapHandle == IntPtr.Zero)
                    {
                        return;
                    }

                    oldBitmap = SelectObject(memoryDc, bitmapHandle);
                    NativePoint topPos = new NativePoint(Left, Top);
                    NativeSize size = new NativeSize(Width, Height);
                    NativePoint source = new NativePoint(0, 0);
                    BlendFunction blend = new BlendFunction();
                    blend.BlendOp = AC_SRC_OVER;
                    blend.BlendFlags = 0;
                    blend.SourceConstantAlpha = 255;
                    blend.AlphaFormat = AC_SRC_ALPHA;
                    if (UpdateLayeredWindow(Handle, screenDc, ref topPos, ref size, memoryDc, ref source, 0, ref blend, ULW_ALPHA))
                        renderDirty = false;
                }
                finally
                {
                    if (memoryDc != IntPtr.Zero && oldBitmap != IntPtr.Zero)
                    {
                        SelectObject(memoryDc, oldBitmap);
                    }

                    if (bitmapHandle != IntPtr.Zero)
                    {
                        DeleteObject(bitmapHandle);
                    }

                    if (memoryDc != IntPtr.Zero)
                    {
                        DeleteDC(memoryDc);
                    }

                    ReleaseDC(IntPtr.Zero, screenDc);
                }
            }
        }

        private static string TruncateNotifyText(string text)
        {
            if (String.IsNullOrEmpty(text) || text.Length <= 63)
            {
                return text;
            }

            return text.Substring(0, 60) + "...";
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

        private void SetDisplayFont(AppConfig value)
        {
            Font next = CreateDisplayFont(value);
            if (displayFont != null && displayFont.Equals(next))
            {
                next.Dispose();
                return;
            }
            Font previous = displayFont;
            displayFont = next;
            Font = displayFont;
            if (previous != null) previous.Dispose();
        }

        private static Font CreateDisplayFont(AppConfig config)
        {
            string family = config == null || String.IsNullOrWhiteSpace(config.TaskbarFontFamily)
                ? "Microsoft YaHei UI"
                : config.TaskbarFontFamily.Trim();
            float size = config == null ? 10F : Clamp(config.TaskbarFontSize, 6, 36);
            FontStyle style = config != null && config.TaskbarFontBold ? FontStyle.Bold : FontStyle.Regular;

            try
            {
                return new Font(family, size, style, GraphicsUnit.Point);
            }
            catch
            {
                return new Font("Microsoft YaHei UI", 10F, FontStyle.Regular, GraphicsUnit.Point);
            }
        }

        private static Color ParseColor(string value, Color fallback)
        {
            string normalized = AppConfig.NormalizeColorHex(value, "");
            if (normalized.Length == 0)
            {
                return fallback;
            }

            try
            {
                return ColorTranslator.FromHtml(normalized);
            }
            catch
            {
                return fallback;
            }
        }

        private static Icon LoadAppIcon()
        {
            try
            {
                Icon icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (icon != null)
                {
                    return icon;
                }
            }
            catch
            {
            }

            return (Icon)SystemIcons.Application.Clone();
        }

        protected override void WndProc(ref Message m)
        {
            if (taskbarMode && m.Msg == 0x0216 && !taskbarArea.IsEmpty) // WM_MOVING
            {
                MovingRect rect = (MovingRect)Marshal.PtrToStructure(m.LParam, typeof(MovingRect));
                Point position = ConstrainTaskbarDrag(new Point(rect.Left, rect.Top));
                rect.Left = position.X; rect.Top = position.Y;
                rect.Right = position.X + Width; rect.Bottom = position.Y + Height;
                Marshal.StructureToPtr(rect, m.LParam, false);
                m.Result = new IntPtr(1); return;
            }
            if (m.Msg == WM_CONTEXTMENU)
            {
                return;
            }

            if (m.Msg == WM_NCLBUTTONDBLCLK)
            {
                return;
            }

            base.WndProc(ref m);

            if (m.Msg == WM_EXITSIZEMOVE)
            {
                positionSaveTimer.Stop();
                SaveWindowPosition();
                return;
            }

            if (m.Msg == WM_NCHITTEST && (int)m.Result == HTCLIENT)
            {
                m.Result = new IntPtr(HTCAPTION);
            }
        }

        private const int WS_EX_LAYERED = 0x00080000;
        [StructLayout(LayoutKind.Sequential)]
        private struct MovingRect { public int Left, Top, Right, Bottom; }
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_APPWINDOW = 0x00040000;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WM_CONTEXTMENU = 0x007B;
        private const int WM_NCHITTEST = 0x0084;
        private const int WM_NCLBUTTONDBLCLK = 0x00A3;
        private const int WM_EXITSIZEMOVE = 0x0232;
        private const int HTCLIENT = 1;
        private const int HTCAPTION = 2;
        private const int ULW_ALPHA = 0x00000002;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const byte AC_SRC_OVER = 0x00;
        private const byte AC_SRC_ALPHA = 0x01;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public int X;
            public int Y;

            public NativePoint(int x, int y)
            {
                X = x;
                Y = y;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeSize
        {
            public int Width;
            public int Height;

            public NativeSize(int width, int height)
            {
                Width = width;
                Height = height;
            }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BlendFunction
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(
            IntPtr hwnd,
            IntPtr hdcDst,
            ref NativePoint pptDst,
            ref NativeSize psize,
            IntPtr hdcSrc,
            ref NativePoint pptSrc,
            int crKey,
            ref BlendFunction pblend,
            int dwFlags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(
            IntPtr hwnd,
            IntPtr hwndInsertAfter,
            int x,
            int y,
            int cx,
            int cy,
            uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr GetDC(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool DeleteObject(IntPtr hObject);
    }
}
