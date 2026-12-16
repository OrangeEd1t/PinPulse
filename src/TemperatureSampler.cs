using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Principal;
using System.Web.Script.Serialization;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.KernelDriver;

namespace PinPulse
{
    internal sealed class TemperatureSampler : IDisposable
    {
        internal static readonly string[] Keys = { "cpuTemperature", "memoryTemperature", "gpuTemperature" };
        private readonly int metrics;
        private Computer computer;

        internal TemperatureSampler(int metrics)
        {
            this.metrics = metrics;
            // The portable driver needs an elevated x64 process to read CPU and DIMM sensors.
            bool lowLevel = false;
            if ((metrics & 3) != 0 && Environment.Is64BitProcess)
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                    lowLevel = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
            if (!lowLevel && (metrics & 4) == 0) return;

            HardwareDriver.Kind = HardwareDriverKind.Hawk;
            computer = new Computer
            {
                IsCpuEnabled = lowLevel && (metrics & 1) != 0,
                IsMemoryEnabled = lowLevel && (metrics & 2) != 0,
                IsGpuEnabled = (metrics & 4) != 0
            };
            try { computer.Open(); }
            catch { Dispose(); throw; }
        }

        internal Dictionary<string, double> Read()
        {
            var values = new Dictionary<string, double>();
            if (computer == null) return values;
            foreach (IHardware hardware in computer.Hardware)
            {
                int index;
                switch (hardware.HardwareType)
                {
                    case HardwareType.Cpu: index = 0; break;
                    case HardwareType.Memory: index = 1; break;
                    case HardwareType.GpuNvidia:
                    case HardwareType.GpuAmd:
                    case HardwareType.GpuIntel: index = 2; break;
                    default: continue;
                }
                if ((metrics & (1 << index)) != 0) ReadHardware(hardware, Keys[index], values);
            }
            return values;
        }

        private static void ReadHardware(IHardware hardware, string key, Dictionary<string, double> values)
        {
            try
            {
                hardware.Update();
                foreach (ISensor sensor in hardware.Sensors)
                {
                    float? value = sensor.Value;
                    double previous;
                    if (sensor.SensorType == SensorType.Temperature && value >= -20 && value <= 150 &&
                        (!values.TryGetValue(key, out previous) || value.Value > previous))
                        values[key] = value.Value;
                }
                foreach (IHardware child in hardware.SubHardware) ReadHardware(child, key, values);
            }
            catch (Exception)
            {
                // A failed device must not hide the temperatures from other devices.
            }
        }

        public void Dispose()
        {
            if (computer == null) return;
            try { computer.Close(); }
            catch (Exception ex) { Program.LogException(ex, "Closing hardware temperature sensors"); }
            finally { computer = null; }
        }

        internal static void RunWorker(string[] args)
        {
            int metrics;
            if (args.Length != 2 || !Int32.TryParse(args[1], out metrics) || metrics < 1 || metrics > 7) return;

            try
            {
                using (var sampler = new TemperatureSampler(metrics))
                using (Stream input = Console.OpenStandardInput())
                using (var output = new StreamWriter(Console.OpenStandardOutput()))
                {
                    var serializer = new JavaScriptSerializer();
                    try
                    {
                        while (input.ReadByte() == 'S')
                        {
                            output.WriteLine(serializer.Serialize(sampler.Read()));
                            output.Flush();
                        }
                    }
                    catch (IOException) { } // The monitor may close its pipes while a sample is in flight.
                }
            }
            catch (Exception ex) { Program.LogException(ex, "Sampling hardware temperatures"); }
        }
    }
}
