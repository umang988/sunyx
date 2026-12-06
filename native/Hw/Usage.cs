using System.IO;
using System.Runtime.InteropServices;
using LegionHub.Core;
using Microsoft.Win32;

namespace LegionHub.Hw;

// Live load figures for the dashboard.
//   Live()  processor (per logical core), memory, uptime: cheap kernel calls, polled every 1.5 s
//   Slow()  battery and drive space: polled every 5 s
static class Usage
{
    public sealed record LiveReading(double Cpu, double[] Cores, double SpeedMhz, ulong MemTotal, ulong MemFree, double Uptime);

    public sealed class Drive { public string D, Label; public long Size, Free; }

    public sealed class SlowReading
    {
        public bool HasBattery;
        public int? Pct, Status, Runtime;
        public long? Full, Charge, Discharge, Remaining;   // mWh and mW, as the battery driver reports them
        public bool? Ac;
        public long Time;                                   // Unix ms
        public List<Drive> Drives = new();
    }

    // SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION: times in 100 ns units; kernel time includes idle time.
    [StructLayout(LayoutKind.Sequential)]
    struct Sppi { public long Idle, Kernel, User, Dpc, Interrupt; public uint Count; }

    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int cls, [Out] Sppi[] info, int length, out int returned);

    static readonly object gate = new();
    static Sppi[] prev;
    static readonly double speed = ReadSpeed();

    // The rated clock in MHz, as Windows records it at boot (what the web version showed too).
    static double ReadSpeed()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return Convert.ToDouble(k?.GetValue("~MHz") ?? 0);
        }
        catch { return 0; }
    }

    static Sppi[] Times()
    {
        int n = Environment.ProcessorCount;
        var t = new Sppi[n];
        NtQuerySystemInformation(8, t, n * Marshal.SizeOf<Sppi>(), out _);
        return t;
    }

    // Takes the first reading at start-up, so the first dashboard figure is a real average.
    public static void Prime() { lock (gate) prev = Times(); }

    public static LiveReading Live()
    {
        lock (gate)
        {
            var cur = Times();
            prev ??= cur;
            var cores = new double[cur.Length];
            double idleAll = 0, totalAll = 0;
            for (int i = 0; i < cur.Length; i++)
            {
                var p = i < prev.Length ? prev[i] : cur[i];
                double idle = cur[i].Idle - p.Idle, total = cur[i].Kernel + cur[i].User - p.Kernel - p.User;
                idleAll += idle; totalAll += total;
                cores[i] = total > 0 ? Math.Clamp(1 - idle / total, 0, 1) : 0;
            }
            prev = cur;
            var mem = Native.Memory();
            return new LiveReading(totalAll > 0 ? Math.Clamp(1 - idleAll / totalAll, 0, 1) : 0, cores, speed, mem[0], mem[1], Environment.TickCount64 / 1000.0);
        }
    }

    public static SlowReading Slow()
    {
        var r = new SlowReading { Time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
        try
        {
            var b = Wmi.First("SELECT EstimatedChargeRemaining, BatteryStatus, EstimatedRunTime FROM Win32_Battery");
            if (b != null) { r.HasBattery = true; r.Pct = Wmi.I(b, "EstimatedChargeRemaining"); r.Status = Wmi.I(b, "BatteryStatus"); r.Runtime = Wmi.I(b, "EstimatedRunTime"); }
        }
        catch { /* no battery class */ }
        if (r.HasBattery)
        {
            try
            {
                var s = Wmi.First("SELECT ChargeRate, DischargeRate, PowerOnline, RemainingCapacity FROM BatteryStatus", @"root\wmi");
                r.Charge = Wmi.L(s, "ChargeRate"); r.Discharge = Wmi.L(s, "DischargeRate"); r.Ac = Wmi.B(s, "PowerOnline"); r.Remaining = Wmi.L(s, "RemainingCapacity");
            }
            catch { /* rates not reported */ }
            try { r.Full = Wmi.L(Wmi.First("SELECT FullChargedCapacity FROM BatteryFullChargedCapacity", @"root\wmi"), "FullChargedCapacity"); }
            catch { /* not reported */ }
        }


        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                r.Drives.Add(new Drive { D = d.Name.TrimEnd('\\'), Label = d.VolumeLabel, Size = d.TotalSize, Free = d.TotalFreeSpace });
            }
            catch { /* not readable */ }
        }
        return r;
    }
}
