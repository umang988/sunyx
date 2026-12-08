using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Sunyx.Remote;

// The phone app finds laptops on the same network by broadcasting {"q":"sunyx"} to UDP 47861; each answers
// with its name, port, certificate fingerprint and the network cards a wake-up packet can be sent to.
// Nothing secret is in the answer: pairing still needs the code Sunyx shows.
static class Discovery
{
    public static async Task Run(CancellationToken ct)
    {
        UdpClient udp;
        try { udp = new UdpClient(new IPEndPoint(IPAddress.Any, Program.DiscoveryPort)) { EnableBroadcast = true }; }
        catch (Exception e) { Log.Write("discovery port busy: " + e.Message); return; }
        using (udp)
        {
            long windowStart = 0; int answered = 0;
            while (!ct.IsCancellationRequested)
            {
                UdpReceiveResult r;
                try { r = await udp.ReceiveAsync(ct); }
                catch (OperationCanceledException) { break; }
                catch (SocketException) { continue; }   // a port-unreachable from an earlier answer
                if (r.Buffer.Length > 200) continue;
                try
                {
                    if (JsonNode.Parse(Encoding.UTF8.GetString(r.Buffer))?["q"]?.GetValue<string>() != "sunyx") continue;
                }
                catch { continue; }
                long now = Environment.TickCount64;
                if (now - windowStart > 1000) { windowStart = now; answered = 0; }
                if (++answered > 20) continue;
                var reply = Encoding.UTF8.GetBytes(Hello(true).ToJsonString());
                try { await udp.SendAsync(reply, r.RemoteEndPoint, ct); } catch { /* phone went away */ }
            }
        }
    }

    // Who this laptop is. With wake: also its network cards and the networks' broadcast addresses.
    public static JsonObject Hello(bool wake)
    {
        var o = new JsonObject
        {
            ["sunyx"] = 1, ["id"] = Store.Id, ["name"] = Store.Name, ["port"] = Agent.Port,
            ["fp"] = Store.Fingerprint, ["version"] = Program.Version,
        };
        if (wake) { o["macs"] = JsonSerializer.SerializeToNode(Cards()); o["bcast"] = JsonSerializer.SerializeToNode(Broadcasts()); }
        return o;
    }

    public sealed record Card(string mac, string kind, string name, bool up);

    // The physical wired and Wi-Fi cards. Only the wired one can wake the laptop from shut down; Wi-Fi can
    // wake it from sleep at most. Virtual adapters (Wi-Fi Direct, Hyper-V, VPNs, Bluetooth) are left out.
    public static List<Card> Cards()
    {
        var list = new List<Card>();
        var all = NetworkInterface.GetAllNetworkInterfaces();
        foreach (var n in all)
        {
            // Windows adds numbered copies of a Wi-Fi card ("... #2") for Wi-Fi Direct and hotspots: only the card itself wakes.
            var numbered = System.Text.RegularExpressions.Regex.Match(n.Description, @"^(.*?) #\d+");
            if (numbered.Success && all.Any(o => o.Description == numbered.Groups[1].Value)) continue;
            var kind = n.NetworkInterfaceType switch
            {
                NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT => "ethernet",
                NetworkInterfaceType.Wireless80211 => "wifi",
                _ => null,
            };
            if (kind == null) continue;
            var d = (n.Description + " " + n.Name).ToLowerInvariant();
            if (new[] { "virtual", "hyper-v", "vpn", "tap-", "tunnel", "bluetooth", "loopback", "wi-fi direct", "vmware", "virtualbox", "tailscale", "wireguard", "zerotier", "npcap", "filter" }.Any(d.Contains)) continue;
            var b = n.GetPhysicalAddress().GetAddressBytes();
            if (b.Length != 6 || b.All(x => x == 0)) continue;
            if ((b[0] & 0x02) != 0) continue;   // a locally made-up address: a virtual adapter, or a phone's USB network
            var mac = string.Join(":", b.Select(x => x.ToString("X2")));
            if (list.Any(c => c.mac == mac)) continue;
            list.Add(new Card(mac, kind, n.Name, n.OperationalStatus == OperationalStatus.Up));
        }
        return list.OrderBy(c => c.kind == "ethernet" ? 0 : 1).ToList();
    }

    // The broadcast address of each network the laptop is on now (e.g. 192.168.1.255), for wake-up packets.
    public static List<string> Broadcasts()
    {
        var list = new List<string>();
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (var u in n.GetIPProperties().UnicastAddresses)
            {
                if (u.Address.AddressFamily != AddressFamily.InterNetwork || u.IPv4Mask == null) continue;
                var ip = u.Address.GetAddressBytes(); var mask = u.IPv4Mask.GetAddressBytes();
                if (ip[0] == 169 && ip[1] == 254) continue;
                if (ip[0] == 100 && (ip[1] & 0xC0) == 64) continue;   // Tailscale's addresses: no broadcast there
                var bc = new byte[4];
                for (int i = 0; i < 4; i++) bc[i] = (byte)(ip[i] | ~mask[i]);
                var s = new IPAddress(bc).ToString();
                if (!list.Contains(s)) list.Add(s);
            }
        }
        return list;
    }
}
