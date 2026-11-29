using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace ConsoleHub
{
    /// <summary>Systemwerte für das Quick-Menü (CPU, RAM, GPU-Last und -Temperatur). Misst nur, solange das Menü offen ist.</summary>
    internal class SystemStats : IDisposable
    {
        public double? Cpu, Ram, Gpu, GpuTemp;
        public string GpuName = "GPU";
        private PerformanceCounter cpuCounter;
        private string gpuLuid;
        private Timer timer;
        private int busy;

        public void Start()
        {
            if (timer == null) timer = new Timer(_ => Sample(), null, 0, 1000);
            else timer.Change(0, 1000);
        }

        public void Stop() => timer?.Change(Timeout.Infinite, Timeout.Infinite);

        private void Sample()
        {
            if (Interlocked.Exchange(ref busy, 1) == 1) return;
            try
            {
                try
                {
                    if (cpuCounter == null)
                    {
                        cpuCounter = PerformanceCounterCategory.Exists("Processor Information")
                            ? new PerformanceCounter("Processor Information", "% Processor Utility", "_Total")
                            : new PerformanceCounter("Processor", "% Processor Time", "_Total");
                        cpuCounter.NextValue();
                    }
                    else Cpu = Math.Min(100, cpuCounter.NextValue());
                }
                catch { Cpu = null; }

                var m = new Native.MEMORYSTATUSEX();
                if (Native.GlobalMemoryStatusEx(m)) Ram = m.dwMemoryLoad;

                try
                {
                    if (gpuLuid == null)
                    {
                        // Grafikkarte mit dem meisten dedizierten Speicher = diskrete GPU (Arc B580)
                        var cat = new PerformanceCounterCategory("GPU Adapter Memory");
                        double best = -1;
                        foreach (var inst in cat.GetInstanceNames())
                        {
                            using (var c = new PerformanceCounter("GPU Adapter Memory", "Dedicated Usage", inst, true))
                            {
                                var v = c.NextValue();
                                if (v > best) { best = v; gpuLuid = inst.Substring(0, inst.IndexOf("_phys", StringComparison.Ordinal)); }
                            }
                        }
                    }
                    if (gpuLuid != null)
                    {
                        var eng = new PerformanceCounterCategory("GPU Engine");
                        var names = eng.GetInstanceNames().Where(n => n.Contains(gpuLuid) && n.EndsWith("engtype_3D")).ToArray();
                        // Zähler bleiben erhalten (Auslastung braucht zwei Messpunkte)
                        Gpu = Math.Min(100, GpuUtil(names));
                        GpuTemp = Native.GpuTemperature(gpuLuid);
                    }
                }
                catch { Gpu = null; }
            }
            finally { Interlocked.Exchange(ref busy, 0); }
        }

        private System.Collections.Generic.Dictionary<string, PerformanceCounter> gpuCounters = new System.Collections.Generic.Dictionary<string, PerformanceCounter>();

        private double GpuUtil(string[] names)
        {
            double sum = 0;
            foreach (var n in names)
            {
                if (!gpuCounters.TryGetValue(n, out var c))
                {
                    try { c = new PerformanceCounter("GPU Engine", "Utilization Percentage", n, true); c.NextValue(); gpuCounters[n] = c; } catch { continue; }
                    continue;
                }
                try { sum += c.NextValue(); } catch { gpuCounters.Remove(n); }
            }
            foreach (var k in gpuCounters.Keys.Except(names).ToList()) { gpuCounters[k].Dispose(); gpuCounters.Remove(k); }
            return sum;
        }

        public void Dispose()
        {
            timer?.Dispose();
            cpuCounter?.Dispose();
            foreach (var c in gpuCounters.Values) c.Dispose();
        }
    }
}
