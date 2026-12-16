using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

namespace PinPulse
{
    internal sealed class HardwareConfig
    {
        public static readonly string[] Metrics = { "cpuUsage", "cpuTemperature", "memoryUsage", "memoryUsed", "memoryTemperature", "gpuUsage", "gpuMemoryUsed", "gpuTemperature", "networkUpload", "networkDownload" };
        public readonly Dictionary<string, bool> MetricsEnabled = new Dictionary<string, bool>();
        public int RefreshSeconds = 2;
        internal const string LegacySensorUrl = "http://127.0.0.1:8085/data.json";
        public string SensorUrl = "";
        public bool IsEnabled(string key) { bool value; return MetricsEnabled.TryGetValue(key, out value) && value; }
        public bool AnyEnabled { get { foreach (string key in Metrics) if (IsEnabled(key)) return true; return false; } }
        public Dictionary<string, object> ToDictionary()
        {
            var result = new Dictionary<string, object>();
            result["refreshSeconds"] = Math.Max(1, Math.Min(60, RefreshSeconds));
            result["sensorUrl"] = SensorUrl;
            foreach (string key in Metrics) result[key] = IsEnabled(key);
            return result;
        }
        public static HardwareConfig FromDictionary(Dictionary<string, object> root)
        {
            HardwareConfig result = new HardwareConfig(); object value;
            if (root == null) return result;
            if (root.TryGetValue("refreshSeconds", out value))
            {
                int seconds;
                if (Int32.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), out seconds)) result.RefreshSeconds = Math.Max(1, Math.Min(60, seconds));
            }
            if (root.TryGetValue("sensorUrl", out value) && value is string) result.SensorUrl = (string)value;
            foreach (string key in Metrics) if (root.TryGetValue(key, out value) && value is bool) result.MetricsEnabled[key] = (bool)value;
            return result;
        }
    }

    internal sealed class HardwareMonitor : IDisposable
    {
        private string options;
        private long sampled;
        private bool hasSample, cpuReady;
        private ulong previousIdle, previousTotal;
        private SafePdhQuery query;
        private IntPtr gpu, gpuMemory, upload, download;
        private Dictionary<string, double> values = new Dictionary<string, double>();
        private readonly object temperatureLock = new object();
        private TemperatureSampler temperatureSampler;
        private bool disposed;
        private long retryTemperaturesAt;

        public List<string> Read(AppConfig config)
        {
            HardwareConfig hardware = config.Hardware;
            List<string> result = new List<string>();
            if (!hardware.AnyEnabled) { Reset(); return result; }
            string current = new JavaScriptSerializer().Serialize(hardware.ToDictionary());
            if (options != current)
            {
                Reset(); options = current;
                if (hardware.IsEnabled("gpuUsage") || hardware.IsEnabled("gpuMemoryUsed") || hardware.IsEnabled("networkUpload") || hardware.IsEnabled("networkDownload"))
                {
                    SafePdhQuery opened;
                    if (PdhOpenQuery(null, UIntPtr.Zero, out opened) == 0)
                    {
                        query = opened;
                        if (hardware.IsEnabled("gpuUsage")) PdhAddEnglishCounter(query, @"\GPU Engine(*)\Utilization Percentage", UIntPtr.Zero, out gpu);
                        if (hardware.IsEnabled("gpuMemoryUsed")) PdhAddEnglishCounter(query, @"\GPU Adapter Memory(*)\Dedicated Usage", UIntPtr.Zero, out gpuMemory);
                        if (hardware.IsEnabled("networkUpload")) PdhAddEnglishCounter(query, @"\Network Interface(*)\Bytes Sent/sec", UIntPtr.Zero, out upload);
                        if (hardware.IsEnabled("networkDownload")) PdhAddEnglishCounter(query, @"\Network Interface(*)\Bytes Received/sec", UIntPtr.Zero, out download);
                    }
                    else if (opened != null) opened.Dispose();
                }
            }
            long now = Stopwatch.GetTimestamp();
            if (!hasSample || (now - sampled) / (double)Stopwatch.Frequency >= hardware.RefreshSeconds)
            {
                hasSample = true; sampled = now; values.Clear();
                if (hardware.IsEnabled("cpuUsage"))
                {
                    ulong idle, kernel, user;
                    if (GetSystemTimes(out idle, out kernel, out user))
                    {
                        ulong total = kernel + user;
                        if (cpuReady && total > previousTotal && idle >= previousIdle)
                            values["cpuUsage"] = Math.Max(0, Math.Min(100, 100.0 * (1 - (idle - previousIdle) / (double)(total - previousTotal))));
                        previousIdle = idle; previousTotal = total; cpuReady = true;
                    }
                    else cpuReady = false;
                }
                if (hardware.IsEnabled("memoryUsage") || hardware.IsEnabled("memoryUsed"))
                {
                    MemoryStatus memory = new MemoryStatus(); memory.Length = (uint)Marshal.SizeOf(typeof(MemoryStatus));
                    if (GlobalMemoryStatusEx(ref memory) && memory.TotalPhysical > 0)
                    {
                        values["memoryUsage"] = 100.0 * (memory.TotalPhysical - memory.AvailablePhysical) / memory.TotalPhysical;
                        values["memoryUsed"] = (memory.TotalPhysical - memory.AvailablePhysical) / (1024.0 * 1024 * 1024);
                        values["memoryTotal"] = memory.TotalPhysical / (1024.0 * 1024 * 1024);
                    }
                }
                if (query != null && PdhCollectQueryData(query) == 0)
                {
                    Set("gpuUsage", ReadCounter(gpu, true)); Set("gpuMemoryUsed", ReadCounter(gpuMemory, false, 1024.0 * 1024 * 1024));
                    Set("networkUpload", ReadCounter(upload, false)); Set("networkDownload", ReadCounter(download, false));
                }
                ReadTemperatures(hardware);
            }
            foreach (string key in HardwareConfig.Metrics) if (hardware.IsEnabled(key))
            {
                double number; string value = "--";
                if (values.TryGetValue(key, out number))
                {
                    if (key == "networkUpload" || key == "networkDownload")
                    {
                        result.Add(DisplayLabel(config, key) + " " + FormatNetworkRate(number));
                        continue;
                    }
                    value = number.ToString("F1", CultureInfo.InvariantCulture);
                    if (key == "memoryUsed" && values.ContainsKey("memoryTotal")) value += " / " + values["memoryTotal"].ToString("F1", CultureInfo.InvariantCulture);
                    value += key.EndsWith("Usage", StringComparison.Ordinal) ? "%" : key.EndsWith("Used", StringComparison.Ordinal) ? " GiB" : " °C";
                }
                result.Add(DisplayLabel(config, key) + " " + value);
            }
            return result;
        }

        internal static string DisplayLabel(AppConfig config, string key)
        {
            if (key == "networkUpload") return "\u2191";
            if (key == "networkDownload") return "\u2193";
            return Localization.Text(config, "Hardware_" + key);
        }
        private void Set(string key, double value) { if (!Double.IsNaN(value) && !Double.IsInfinity(value)) values[key] = value; }
        private void Reset()
        {
            if (query != null) query.Dispose(); query = null; gpu = gpuMemory = upload = download = IntPtr.Zero;
            options = null; hasSample = cpuReady = false; values.Clear();
            lock (temperatureLock)
            {
                if (temperatureSampler != null) temperatureSampler.Dispose();
                temperatureSampler = null;
                retryTemperaturesAt = 0;
            }
        }

        public void Dispose()
        {
            lock (temperatureLock)
            {
                disposed = true;
                if (temperatureSampler != null) temperatureSampler.Dispose();
                temperatureSampler = null;
            }
        }

        private void ReadTemperatures(HardwareConfig hardware)
        {
            int metrics = 0;
            for (int i = 0; i < TemperatureSampler.Keys.Length; i++)
                if (hardware.IsEnabled(TemperatureSampler.Keys[i])) metrics |= 1 << i;
            if (metrics == 0) return;

            string url = (hardware.SensorUrl ?? "").Trim();
            if (url.Length == 0 || url == HardwareConfig.LegacySensorUrl)
            {
                lock (temperatureLock)
                {
                    if (!disposed && Stopwatch.GetTimestamp() >= retryTemperaturesAt)
                    {
                        try
                        {
                            if (temperatureSampler == null) temperatureSampler = new TemperatureSampler(metrics);
                            foreach (var pair in temperatureSampler.Read()) values[pair.Key] = pair.Value;
                        }
                        catch (Exception ex)
                        {
                            if (temperatureSampler != null) temperatureSampler.Dispose();
                            temperatureSampler = null;
                            retryTemperaturesAt = Stopwatch.GetTimestamp() + 30 * Stopwatch.Frequency;
                            Program.LogException(ex, "Sampling hardware temperatures");
                        }
                    }
                }
            }
            if (url.Length == 0 || Array.TrueForAll(TemperatureSampler.Keys, key => !hardware.IsEnabled(key) || values.ContainsKey(key))) return;

            try
            {
                var item = new ApiItemConfig { Url = url, TimeoutSeconds = 1 };
                string contentType;
                byte[] bytes = MonitorService.DownloadBytes(item, 1, out contentType);
                var serializer = new JavaScriptSerializer { MaxJsonLength = 10 * 1024 * 1024, RecursionLimit = 128 };
                foreach (var pair in ParseTemperatures(serializer.DeserializeObject(System.Text.Encoding.UTF8.GetString(bytes))))
                    if (!values.ContainsKey(pair.Key)) values.Add(pair.Key, pair.Value);
            }
            catch { } // Missing sensors/provider must not prevent other metrics from updating.
        }
        internal static Dictionary<string, double> ParseTemperatures(object tree)
        {
            Dictionary<string, double> result = new Dictionary<string, double>();
            VisitTemperature(tree as Dictionary<string, object>, result, 0); return result;
        }
        private static void VisitTemperature(Dictionary<string, object> node, Dictionary<string, double> result, int depth)
        {
            if (node == null || depth > 64) return;
            object raw; string id = node.TryGetValue("SensorId", out raw) ? Convert.ToString(raw).ToLowerInvariant() : "";
            if (id.Contains("/temperature/"))
            {
                string key = id.Contains("cpu/") ? "cpuTemperature" : id.Contains("gpu/") ? "gpuTemperature" :
                    id.StartsWith("/ram/", StringComparison.Ordinal) || id.StartsWith("/memory/", StringComparison.Ordinal) ? "memoryTemperature" : null;
                double value = Double.NaN;
                if (node.TryGetValue("RawValue", out raw))
                {
                    if (raw != null && !(raw is string) && !(raw is bool) && !Double.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) value = Double.NaN;
                }
                else if (node.TryGetValue("Value", out raw))
                {
                    string text = Convert.ToString(raw);
                    if (text.Contains("C"))
                    {
                        var match = System.Text.RegularExpressions.Regex.Match(text, @"^\s*(-?\d+(?:[.,]\d+)?)");
                        if (match.Success) Double.TryParse(match.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
                    }
                }
                if (key != null && !Double.IsNaN(value) && value >= -20 && value <= 150 && (!result.ContainsKey(key) || value > result[key])) result[key] = value;
            }
            if (node.TryGetValue("Children", out raw))
            {
                object[] children = raw as object[];
                if (children != null) foreach (object child in children) VisitTemperature(child as Dictionary<string, object>, result, depth + 1);
            }
        }
        internal static string FormatNetworkRate(double bytesPerSecond)
        {
            if (Double.IsNaN(bytesPerSecond) || Double.IsInfinity(bytesPerSecond) || bytesPerSecond < 0) return "--";
            string[] units = { "B/s", "K/s", "M/s", "G/s" }; int unit = 0;
            while (bytesPerSecond >= 1024 && unit + 1 < units.Length) { bytesPerSecond /= 1024; unit++; }
            return bytesPerSecond.ToString("F1", CultureInfo.InvariantCulture) + " " + units[unit];
        }
        private static double ReadCounter(IntPtr counter, bool usage, double divisor = 1)
        {
            if (counter == IntPtr.Zero) return Double.NaN;
            uint bytes = 0, count = 0; const uint format = 0x200 | 0x8000;
            if (PdhGetFormattedCounterArray(counter, format, ref bytes, ref count, IntPtr.Zero) != 0x800007D2 || bytes > 10 * 1024 * 1024) return Double.NaN;
            IntPtr buffer = Marshal.AllocHGlobal((int)bytes);
            try
            {
                if (PdhGetFormattedCounterArray(counter, format, ref bytes, ref count, buffer) != 0) return Double.NaN;
                Dictionary<string, double> engines = new Dictionary<string, double>(); double total = 0; bool valid = false;
                int stride = Marshal.SizeOf(typeof(CounterItem));
                for (int i = 0; i < count; i++)
                {
                    CounterItem item = (CounterItem)Marshal.PtrToStructure(IntPtr.Add(buffer, i * stride), typeof(CounterItem));
                    double number = item.Value.Number;
                    if (item.Value.Status > 1 || Double.IsNaN(number) || Double.IsInfinity(number) || number < 0) continue;
                    valid = true;
                    if (usage)
                    {
                        string name = Marshal.PtrToStringUni(item.Name); int start = name.IndexOf("luid_", StringComparison.Ordinal);
                        if (start >= 0) { name = name.Substring(start); double previous; engines.TryGetValue(name, out previous); engines[name] = previous + number; }
                    }
                    else total += number;
                }
                if (!valid) return Double.NaN;
                if (usage) { foreach (double number in engines.Values) total = Math.Max(total, number); return Math.Min(100, total); }
                return total / divisor;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        private sealed class SafePdhQuery : SafeHandleZeroOrMinusOneIsInvalid
        {
            public SafePdhQuery() : base(true) { }
            protected override bool ReleaseHandle() { return PdhCloseQuery(handle) == 0; }
        }
        [StructLayout(LayoutKind.Explicit, Size = 16)]
        private struct CounterValue { [FieldOffset(0)] public uint Status; [FieldOffset(8)] public double Number; }
        [StructLayout(LayoutKind.Sequential)]
        private struct CounterItem { public IntPtr Name; public CounterValue Value; }
        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatus
        {
            public uint Length, Load;
            public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
        }
        [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
        [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus memory);
        [DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW", CharSet = CharSet.Unicode)] private static extern uint PdhOpenQuery(string source, UIntPtr user, out SafePdhQuery query);
        [DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounter(SafePdhQuery query, string path, UIntPtr user, out IntPtr counter);
        [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(SafePdhQuery query);
        [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(IntPtr query);
        [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")] private static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bytes, ref uint count, IntPtr buffer);
    }
}
