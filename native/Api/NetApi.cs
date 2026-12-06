using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LegionHub.Hw;

namespace LegionHub.Api;

// The Network page and the network part of the dashboard (net.* in src/handlers.js and src/devices.js).
static class NetApi
{
    [DllImport("iphlpapi.dll")] static extern int GetBestInterface(uint destAddr, out uint index);
    [DllImport("iphlpapi.dll")] static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int af, int tableClass, uint reserved);

    public static void Register()
    {
        Api.On("net.info", async _ => await Info());

        // Light poll: byte counters per adapter (for live speeds) and which adapters are up (so a cable
        // being plugged in is noticed).
        Api.Sync("net.live", _ =>
        {
            var net = SysApi.Adapters(out var up);
            return new { time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), up, net };
        });

        Api.On("net.ping", async a =>
        {
            var host = a.Str("host");
            if (host == null || !Regex.IsMatch(host, @"^[a-zA-Z0-9.\-:]{1,253}$")) throw new Bad("Invalid host");
            var times = new List<long>();
            using var ping = new Ping();
            for (int i = 0; i < 4; i++)
            {
                PingReply r;
                try { r = await ping.SendPingAsync(host, 4000); }
                catch (PingException e) { throw new Bad((e.InnerException ?? e).Message); }
                if (r.Status != IPStatus.Success) throw new Bad($"Testing connection to computer '{host}' failed: {Words(r.Status.ToString())}");
                times.Add(r.RoundtripTime);
                if (i < 3) await Task.Delay(1000);
            }
            return new { times, avg = times.Average() };
        });

        Api.On("net.flushDns", async _ => { await Ps.Exec("ipconfig", "/flushdns"); return true; });

        Api.Sync("net.connections", _ => Connections());

        // Windows keeps per-network usage itself; this reads that record, so the history goes back
        // further than this app has been installed. Asked once per visit, so the WinRT call stays in PowerShell.
        Api.On("net.usage", async a =>
        {
            double nd = Math.Round(a.Num("days"), MidpointRounding.AwayFromZero);
            int n = (int)Math.Max(1, Math.Min(60, double.IsNaN(nd) || nd == 0 ? 30 : nd));
            var d = await Ps.Json("""
                Add-Type -AssemblyName System.Runtime.WindowsRuntime
                $null = [Windows.Networking.Connectivity.NetworkInformation, Windows.Networking.Connectivity, ContentType = WindowsRuntime]
                $asTask = [System.WindowsRuntimeSystemExtensions].GetMethods() | ? { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -like 'IAsyncOperation*' } | Select-Object -First 1
                $listT = [System.Collections.Generic.IReadOnlyList[Windows.Networking.Connectivity.NetworkUsage]]
                $states = New-Object Windows.Networking.Connectivity.NetworkUsageStates
                $states.Roaming = [Windows.Networking.Connectivity.TriStates]::DoNotCare; $states.Shared = [Windows.Networking.Connectivity.TriStates]::DoNotCare
                $n = [int]$env:LH_N; $end = [DateTimeOffset]::Now; $start = [DateTimeOffset]$end.Date.AddDays(-($n - 1))
                $nets = foreach ($p in [Windows.Networking.Connectivity.NetworkInformation]::GetConnectionProfiles()) {
                  try {
                    $task = $asTask.MakeGenericMethod($listT).Invoke($null, @($p.GetNetworkUsageAsync($start, $end, [Windows.Networking.Connectivity.DataUsageGranularity]::PerDay, $states)))
                    if (!$task.Wait(15000)) { continue }
                    $rx = @($task.Result | % { [int64]$_.BytesReceived }); $tx = @($task.Result | % { [int64]$_.BytesSent })
                    if ((($rx + $tx) | Measure-Object -Sum).Sum -gt 0) { @{ name = "$($p.ProfileName)"; rx = $rx; tx = $tx } }
                  } catch {}
                }
                @{ start = $start.ToString('yyyy-MM-dd'); nets = @($nets) }
                """, new { n }, 120000);
            var nets = Ps.Arr(d?["nets"]).Select(x => (name: x?["name"]?.ToString() ?? "", rx: Ps.Arr(x?["rx"]).Select(Args.Number).ToList(), tx: Ps.Arr(x?["tx"]).Select(Args.Number).ToList())).ToList();
            var start = DateTime.ParseExact(d?["start"]?.ToString() ?? DateTime.Today.ToString("yyyy-MM-dd"), "yyyy-MM-dd", CultureInfo.InvariantCulture);
            var days = Enumerable.Range(0, n).Select(i => new
            {
                date = start.AddDays(i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                rx = nets.Sum(x => i < x.rx.Count ? x.rx[i] : 0),
                tx = nets.Sum(x => i < x.tx.Count ? x.tx[i] : 0),
            }).ToList();
            return new { days, nets = nets.Select(x => new { x.name, rx = x.rx.Sum(), tx = x.tx.Sum() }).OrderByDescending(x => x.rx + x.tx) };
        });
    }

    static string Words(string s) => Regex.Replace(s, "(?<=[a-z])(?=[A-Z])", " ").ToLowerInvariant();

    // Each connected adapter tagged with what it physically is (medium 9 is Wi-Fi, 14 is Ethernet;
    // virtual switches and VPNs also claim 14, so a wired link must be real hardware), whether
    // Windows routes through it, and whether Windows' own connectivity check reaches the internet
    // over it. "ports" lists the machine's Ethernet ports even when nothing is plugged into them.
    static async Task<object> Info()
    {
        var wifiText = Ps.Exec(15000, "netsh", "wlan", "show", "interfaces").ContinueWith(t => t.IsCompletedSuccessfully ? t.Result : "");
        var r = await Task.Run(() =>
        {
            var hw = new Dictionary<long, (long medium, bool hardware, bool connector, string name, string desc, bool up)>();
            foreach (var a in Wmi.All("SELECT InterfaceIndex, NdisPhysicalMedium, HardwareInterface, ConnectorPresent, Name, InterfaceDescription, InterfaceOperationalStatus FROM MSFT_NetAdapter", @"root\StandardCimv2"))
                hw[Wmi.L(a, "InterfaceIndex") ?? -1] = (Wmi.L(a, "NdisPhysicalMedium") ?? -1, Wmi.B(a, "HardwareInterface") == true, Wmi.B(a, "ConnectorPresent") == true,
                    Wmi.S(a, "Name"), Wmi.S(a, "InterfaceDescription"), Wmi.L(a, "InterfaceOperationalStatus") == 1);
            var profiles = new Dictionary<long, (string name, long cat, bool inet)>();
            foreach (var p in Wmi.All("SELECT InterfaceIndex, Name, NetworkCategory, IPv4Connectivity, IPv6Connectivity FROM MSFT_NetConnectionProfile", @"root\StandardCimv2"))
                profiles[Wmi.L(p, "InterfaceIndex") ?? -1] = (Wmi.S(p, "Name"), Wmi.L(p, "NetworkCategory") ?? -1, Wmi.L(p, "IPv4Connectivity") == 4 || Wmi.L(p, "IPv6Connectivity") == 4);
            long best = GetBestInterface(0x08080808, out var bi) == 0 ? bi : -1;   // the interface Windows sends internet traffic through

            var adapters = new List<object>();
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                IPInterfaceProperties ip;
                long index;
                try { ip = n.GetIPProperties(); index = ip.GetIPv4Properties()?.Index ?? ip.GetIPv6Properties()?.Index ?? -1; }
                catch { continue; }
                hw.TryGetValue(index, out var h);
                profiles.TryGetValue(index, out var prof);
                adapters.Add(new
                {
                    name = n.Name, desc = n.Description,
                    ip = ip.UnicastAddresses.FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString() ?? "",
                    gw = ip.GatewayAddresses.FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString() ?? "",
                    dns = string.Join(", ", ip.DnsAddresses.Where(x => x.AddressFamily == AddressFamily.InterNetwork)),
                    mac = string.Join("-", n.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2"))),
                    speed = Speed(n.Speed),
                    type = h.medium == 9 ? "wifi" : h.medium == 14 && h.hardware ? "ethernet" : "other",
                    primary = index == best,
                    inet = prof.inet, net = prof.name ?? "", cat = prof.cat switch { 0 => "Public", 1 => "Private", 2 => "DomainAuthenticated", _ => "" },
                });
            }
            var ports = hw.Values.Where(a => a.connector && a.medium == 14).Select(a => new { a.name, a.desc, a.up }).ToList();
            return (adapters, ports);
        });
        var wifi = new Dictionary<string, string>();
        foreach (var line in (await wifiText).Split('\n'))
        {
            var m = Regex.Match(line, @"^\s*([^:]+?)\s*:\s*(.+?)\s*$");
            if (m.Success && !wifi.ContainsKey(m.Groups[1].Value)) wifi[m.Groups[1].Value] = m.Groups[2].Value;
        }
        string W(string k) => wifi.GetValueOrDefault(k);
        return new
        {
            host = Environment.MachineName,
            r.adapters, r.ports,
            wifi = W("SSID") is string ssid ? new { ssid, signal = W("Signal"), band = W("Band"), radio = W("Radio type"), rx = W("Receive rate (Mbps)"), tx = W("Transmit rate (Mbps)"), auth = W("Authentication"), channel = W("Channel") } : null,
        };
    }

    // As Get-NetAdapter words it: "1 Gbps", "866.7 Mbps".
    static string Speed(long bps) => bps <= 0 ? "" : bps >= 1_000_000_000
        ? (bps / 1e9).ToString("0.#", CultureInfo.InvariantCulture) + " Gbps"
        : (bps / 1e6).ToString("0.#", CultureInfo.InvariantCulture) + " Mbps";

    // Established TCP connections to other machines, with the program that holds each.
    static List<object> Connections()
    {
        var names = new Dictionary<int, string>();
        foreach (var p in Process.GetProcesses()) using (p) names[p.Id] = p.ProcessName;
        var list = new List<object>();
        foreach (int af in new[] { 2, 23 })   // AF_INET, AF_INET6
        {
            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, af, 4 /* TCP_TABLE_OWNER_PID_CONNECTIONS */, 0);
            if (size == 0) continue;
            var buf = Marshal.AllocHGlobal(size);
            try
            {
                if (GetExtendedTcpTable(buf, ref size, false, af, 4, 0) != 0) continue;
                int count = Marshal.ReadInt32(buf);
                int rowSize = af == 2 ? 24 : 56, at = af == 2 ? 4 : 4;
                for (int i = 0; i < count; i++)
                {
                    IntPtr row = buf + at + i * rowSize;
                    uint state; IPAddress remote; int port, pid;
                    if (af == 2)
                    {
                        // MIB_TCPROW_OWNER_PID: state, local addr, local port, remote addr, remote port, pid
                        state = (uint)Marshal.ReadInt32(row);
                        remote = new IPAddress((uint)Marshal.ReadInt32(row + 12));
                        port = Port(row + 16);
                        pid = Marshal.ReadInt32(row + 20);
                    }
                    else
                    {
                        // MIB_TCP6ROW_OWNER_PID: local addr[16], local scope, local port, remote addr[16], remote scope, remote port, state, pid
                        var addr = new byte[16];
                        Marshal.Copy(row + 24, addr, 0, 16);
                        remote = new IPAddress(addr);
                        port = Port(row + 44);
                        state = (uint)Marshal.ReadInt32(row + 48);
                        pid = Marshal.ReadInt32(row + 52);
                    }
                    if (state != 5) continue;   // MIB_TCP_STATE_ESTAB
                    if (IPAddress.IsLoopback(remote)) continue;
                    list.Add(new { proc = names.GetValueOrDefault(pid, ""), pid, remote = remote.ToString(), port });
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        return list;
    }

    // Ports are stored in network byte order in the low two bytes.
    static int Port(IntPtr p) { int v = Marshal.ReadInt32(p); return ((v & 0xFF) << 8) | ((v >> 8) & 0xFF); }
}
