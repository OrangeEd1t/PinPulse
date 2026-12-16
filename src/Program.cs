using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace PinPulse
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            AppDomain.CurrentDomain.AssemblyResolve += ResolveTemperatureLibrary;
            if (args.Length > 0 && args[0] == "--temperature-sensors")
            {
                TemperatureSampler.RunWorker(args);
                return;
            }
            EnableDpiAwareness();

            if (args.Length > 0 && args[0] == "--settings")
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                string configDir = AppDomain.CurrentDomain.BaseDirectory;
                IntPtr ownerWindow = IntPtr.Zero;
                for (int i = 1; i + 1 < args.Length; i++)
                {
                    if (args[i] == "--config-dir") configDir = Path.GetFullPath(args[++i]);
                    else if (args[i] == "--owner-window") ownerWindow = new IntPtr(Int64.Parse(args[++i]));
                }
                AppConfig settingsConfig = AppConfig.Load(configDir);
                using (SettingsForm settings = new SettingsForm(settingsConfig, ownerWindow))
                {
                    settings.Saved += delegate
                    {
                        settingsConfig.Save(configDir);
                        if (ownerWindow != IntPtr.Zero)
                            PostMessage(ownerWindow, RegisterWindowMessage("PinPulse.ConfigChanged"), IntPtr.Zero, IntPtr.Zero);
                    };
                    settings.ShowDialog();
                }
                return;
            }

            bool created;
            using (Mutex mutex = new Mutex(true, "Local\\PinPulseTaskbarWindowV2", out created))
            {
                if (!created)
                {
                    MessageBox.Show(
                        "PinPulse is already running. Check the floating window or system tray icon.",
                        "PinPulse",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    LogException(e.Exception, "UI thread exception");
                    MessageBox.Show(
                        "PinPulse recovered from an unexpected error. Details were written to crash.log.",
                        "PinPulse",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
                {
                    LogException(e.ExceptionObject as Exception, "Unhandled exception");
                };

                string appDir = AppDomain.CurrentDomain.BaseDirectory;
                AppConfig config = AppConfig.Load(appDir);
                try
                {
                    StartupManager.SetEnabled(config.StartWithWindows);
                }
                catch
                {
                    // Startup sync should not prevent the monitor from opening.
                }

                using (MonitorForm form = new MonitorForm(appDir, config))
                {
                    Application.Run(form);
                }
            }
        }

        private static Assembly ResolveTemperatureLibrary(object sender, ResolveEventArgs args)
        {
            if (new AssemblyName(args.Name).Name != "LibreHardwareMonitorLib") return null;
            string platform = Environment.Is64BitProcess ? "x64" : "x86";
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sensors", platform, "LibreHardwareMonitorLib.dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        }

        internal static void LogException(Exception ex, string context)
        {
            try
            {
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "crash.log");
                File.AppendAllText(
                    path,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + context + Environment.NewLine +
                    (ex == null ? "Unknown exception" : ex.ToString()) +
                    Environment.NewLine + Environment.NewLine);
            }
            catch
            {
            }
        }

        private static void EnableDpiAwareness()
        {
            try
            {
                if (SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2))
                {
                    return;
                }
            }
            catch
            {
            }

            try
            {
                SetProcessDPIAware();
            }
            catch
            {
            }
        }

        private static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new IntPtr(-4);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint RegisterWindowMessage(string name);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool PostMessage(IntPtr window, uint message, IntPtr wparam, IntPtr lparam);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();
    }
}
