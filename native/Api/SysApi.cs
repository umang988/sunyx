using System.Net.NetworkInformation;
using System.Text.Json.Nodes;
using LegionHub.Hw;

namespace LegionHub.Api;

// Live load, battery, drives and the hardware list (sys.* in src/handlers.js). These are polled
// every few seconds, so they are read in-process: no PowerShell, no nvidia-smi.
static class SysApi
{
    static (DateTime at, object info)? infoCache;

    public static void Register()
    {
        Api.Sync("sys.live", _ =>
        {
            var d = Usage.Live();
            return new { cpu = d.Cpu, cores = d.Cores, speed = d.SpeedMhz, memTotal = d.MemTotal, memFree = d.MemFree, uptime = d.Uptime };
        });

        // Memory in MB and power in W, like nvidia-smi gave them. Throws when there is no NVIDIA GPU.
        Api.Sync("sys.gpu", _ =>
        {
            var g = Gpu.Read();
            return new { name = g.Name, temp = g.Temp, util = g.Util, memUsed = g.MemUsed, memTotal = g.MemTotal, power = g.Power };
        });

        Api.Sync("sys.slow", _ => Slow());

        // Does not change while the app runs, except a display mode; read again after a minute.
        Api.Sync("sys.info", _ =>
        {
            if (infoCache is var (at, cached) && DateTime.UtcNow - at < TimeSpan.FromMinutes(1)) return cached;
            var d = SysInfo.Read().GetAwaiter().GetResult();
            object info = new
            {
                maker = d.Maker, model = d.Model, family = d.Family, name = d.Name, user = d.User,
                os = d.Os, build = d.Build, arch = d.Arch, installed = d.Installed, boot = d.Boot,
                bios = d.Bios, biosDate = d.BiosDate, serial = d.Serial,
                cpu = d.Cpu, cores = d.Cores, threads = d.Threads, maxMhz = d.MaxMhz,
                ram = d.Rams.Select(r => new { size = r.Size, speed = r.Speed, maker = r.Maker, part = r.Part, slot = r.Slot }),
                gpus = d.Gpus.Select(g => new { name = g.Name, driver = g.Driver, w = g.W, h = g.H, hz = g.Hz }),
                disks = d.Disks.Select(k => new { name = k.Name, type = k.Type, bus = k.Bus, size = k.Size, health = k.Health, id = k.Id, letters = k.Letters }),
            };
            infoCache = (DateTime.UtcNow, info);
            return info;
        });
    }

    // Byte counters of every network adapter, by the name Windows shows for it (net.live uses the same).
    public static List<object> Adapters(out string up)
    {
        var list = new List<object>();
        var upNames = new List<string>();
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            try
            {
                var st = n.GetIPStatistics();
                list.Add(new { n = n.Name, rx = st.BytesReceived, tx = st.BytesSent });
                if (n.OperationalStatus == OperationalStatus.Up) upNames.Add(n.Name);
            }
            catch { /* adapter went away */ }
        }
        upNames.Sort(StringComparer.OrdinalIgnoreCase);
        up = string.Join("|", upNames);
        return list;
    }

    static object Slow()
    {
        var r = Usage.Slow();
        return new
        {
            battery = r.HasBattery ? new { pct = r.Pct, status = r.Status, runtime = r.Runtime } : null,
            full = r.Full, charge = r.Charge, discharge = r.Discharge, ac = r.Ac, remaining = r.Remaining,
            net = Adapters(out _),
            drives = r.Drives.Select(v => new { d = v.D, label = v.Label, size = v.Size, free = v.Free }),
            time = r.Time,
        };
    }
}
