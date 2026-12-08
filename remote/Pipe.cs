using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json.Nodes;

namespace Sunyx.Remote;

// How Sunyx (running as administrator) asks the agent for its state and for a pairing code: a named pipe that
// only SYSTEM and administrators may open. One JSON line in, one JSON line out:
//   { "op": "status" }              the state below
//   { "op": "pair" }                a new six-digit code for five minutes, then the state
//   { "op": "stopPair" }            no code any more
//   { "op": "forget", "id": "..." } remove a paired device (its open connections end too)
static class Pipe
{
    public static string Name => Agent.Test ? $"SunyxRemote-test-{Agent.Port}" : "SunyxRemote";

    public static async Task Run(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream p;
            try { p = NamedPipeServerStreamAcl.Create(Name, PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, Security()); }
            catch (Exception e) { Log.Write("pipe: " + e.Message); await Task.Delay(5000, ct).ContinueWith(_ => { }); continue; }
            try { await p.WaitForConnectionAsync(ct); }
            catch { p.Dispose(); continue; }
            _ = Serve(p);
        }
    }

    static PipeSecurity Security()
    {
        var s = new PipeSecurity();
        var who = Agent.Test
            ? new[] { WindowsIdentity.GetCurrent().User }
            : new[] { new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) };
        foreach (var sid in who) s.AddAccessRule(new PipeAccessRule(sid, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance, AccessControlType.Allow));
        return s;
    }

    static async Task Serve(NamedPipeServerStream p)
    {
        using (p)
        {
            try
            {
                using var cts = new CancellationTokenSource(5000);
                var r = new StreamReader(p, Encoding.UTF8, false, 4096, true);
                var line = await r.ReadLineAsync(cts.Token);
                var req = line == null ? null : JsonNode.Parse(line) as JsonObject;
                JsonObject res;
                try { res = Handle(req); }
                catch (Exception e) { res = new JsonObject { ["error"] = e.Message }; }
                var b = Encoding.UTF8.GetBytes(res.ToJsonString() + "\n");
                await p.WriteAsync(b, cts.Token);
                await p.FlushAsync(cts.Token);
                p.WaitForPipeDrain();
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or System.Text.Json.JsonException) { }
        }
    }

    static JsonObject Handle(JsonObject req)
    {
        switch (req?["op"]?.ToString())
        {
            case "status": return Status();
            case "pair": Store.StartPairing(); return Status();
            case "stopPair": Store.StopPairing(); return Status();
            case "forget":
            {
                var id = req["id"]?.ToString();
                Store.Forget(id);
                foreach (var s in Session.All.Keys.Where(s => s.Device?.Id == id)) s.Kick();
                return Status();
            }
            default: return new JsonObject { ["error"] = "Unknown request" };
        }
    }

    static JsonObject Status()
    {
        var online = Session.All.Keys.ToList();
        var pairing = Store.Pairing;
        return new JsonObject
        {
            ["version"] = Program.Version, ["id"] = Store.Id, ["name"] = Store.Name, ["port"] = Agent.Port, ["test"] = Agent.Test,
            ["fp"] = Store.Fingerprint, ["desk"] = Desk.Name,
            ["devices"] = new JsonArray(Store.Devices.Select(d => (JsonNode)new JsonObject
            {
                ["id"] = d.Id, ["name"] = d.Name, ["added"] = d.Added, ["seen"] = d.Seen, ["online"] = online.Any(s => s.Device?.Id == d.Id),
            }).ToArray()),
            ["clients"] = new JsonArray(online.Select(s => (JsonNode)new JsonObject
            {
                ["device"] = s.Device?.Name, ["ip"] = s.From?.ToString(), ["since"] = new DateTimeOffset(s.Since).ToUnixTimeMilliseconds(), ["watching"] = s.Watching,
            }).ToArray()),
            ["pairing"] = pairing.HasValue ? new JsonObject { ["code"] = pairing.Value.code, ["until"] = pairing.Value.until } : null,
            ["addresses"] = new JsonArray(Addresses().Select(x => (JsonNode)x).ToArray()),
        };
    }

    // The addresses a phone can reach this laptop at (to type in by hand, or for a browser).
    static List<string> Addresses()
    {
        var list = new List<string>();
        foreach (var n in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up || n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
            foreach (var u in n.GetIPProperties().UnicastAddresses)
            {
                if (u.Address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                var b = u.Address.GetAddressBytes();
                if (b[0] == 169 && b[1] == 254) continue;
                list.Add(u.Address.ToString());
            }
        }
        return list;
    }
}
