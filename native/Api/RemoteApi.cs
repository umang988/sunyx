using System.IO;
using System.IO.Pipes;
using System.Management;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace Sunyx.Api;

// Remote control from a phone (remote.*). The laptop side is SunyxRemote.exe (remote/), a separate program built
// into this exe. Turned on, it is copied to Program Files and installed as the Windows service "SunyxRemote", which
// runs it as SYSTEM in the signed-in session, so a phone also reaches the sign-in and lock screens and can start the
// laptop's sessions after a restart. The phone side is the Android app in phone/, which that exe carries in turn.
//
// This page asks the running service for its state and for pairing codes over the named pipe "SunyxRemote", which
// only SYSTEM and administrators may open: pairing a phone hands it the whole PC, so it takes an elevated Sunyx.
static class RemoteApi
{
    const string SERVICE = "SunyxRemote";
    const string BUNDLED = "remote/SunyxRemote.exe";
    const int PORT = 47860, FIND_PORT = 47861;
    static readonly string HOME = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Sunyx", "Remote");
    static readonly string EXE = Path.Combine(HOME, "SunyxRemote.exe");
    // Paired phones and the laptop's certificate (remote/Store.cs).
    static readonly string DATA = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SunyxRemote");
    // Phones on the local network and on a Tailscale network (100.64.0.0/10) may connect. Any network profile, because
    // Windows calls most home Wi-Fi "Public"; a phone still has to be paired here before it is let in.
    const string RULE_TCP = "Sunyx Remote (phone control)", RULE_UDP = "Sunyx Remote (finding the laptop)";

    // SUNYX_REMOTE_PIPE: talk to a test copy instead (remote\bin\publish\SunyxRemote.exe --console --data <scratch>
    // --port <n>, whose pipe is SunyxRemote-test-<n> and open to the user who started it). Nothing is installed,
    // turned off or removed then.
    static readonly string TEST_PIPE = Environment.GetEnvironmentVariable("SUNYX_REMOTE_PIPE") is { Length: > 0 } t ? t : null;

    static Exception NeedsAdmin(string what) => new Bad($"{what} needs administrator rights.");
    static void Real(string what) { if (TEST_PIPE != null) throw new Bad($"{what} is not done while Sunyx talks to a test copy of Sunyx Remote."); }

    // ------------------------------------------------------------------ the program
    static bool Bundled => typeof(RemoteApi).Assembly.GetManifestResourceInfo(BUNDLED) != null;
    static byte[] bundledHash;

    static byte[] BundledBytes()
    {
        using var s = typeof(RemoteApi).Assembly.GetManifestResourceStream(BUNDLED);
        if (s == null) return null;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    // True when the installed copy is not the one built into this Sunyx.
    static bool Outdated()
    {
        if (!Bundled || !File.Exists(EXE)) return false;
        try
        {
            bundledHash ??= SHA256.HashData(BundledBytes());
            return !SHA256.HashData(File.ReadAllBytes(EXE)).AsSpan().SequenceEqual(bundledHash);
        }
        catch { return false; }   // being replaced right now
    }

    static void CopyOut(byte[] src)
    {
        Directory.CreateDirectory(HOME);
        foreach (var f in Directory.GetFiles(HOME, "SunyxRemote.exe.old*"))
            try { File.Delete(f); } catch { /* still in use */ }
        if (File.Exists(EXE))
        {
            if (SHA256.HashData(File.ReadAllBytes(EXE)).AsSpan().SequenceEqual(SHA256.HashData(src))) return;
            File.Move(EXE, $"{EXE}.old-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");   // a running copy can still be moved aside
        }
        File.WriteAllBytes(EXE, src);
    }

    // ------------------------------------------------------------------ the service
    sealed record Svc(string State, string StartMode);

    static Svc Service()
    {
        using var q = new ManagementObjectSearcher($"SELECT State, StartMode FROM Win32_Service WHERE Name='{SERVICE}'");
        foreach (ManagementObject o in q.Get())
            using (o) return new Svc(o["State"]?.ToString(), o["StartMode"]?.ToString());
        return null;
    }

    static async Task<Svc> WaitFor(string state, int ms)
    {
        Svc s = null;
        for (int i = 0; i < ms / 250; i++)
        {
            s = await Task.Run(Service);
            if (s == null || s.State == state) return s;
            await Task.Delay(250);
        }
        return s;
    }

    static async Task Sc(params string[] args) => await Ps.Exec(30000, "sc.exe", args);

    static async Task StopService()
    {
        var s = await Task.Run(Service);
        if (s == null || s.State == "Stopped") return;
        try { await Sc("stop", SERVICE); } catch { /* already stopping */ }
        if ((await WaitFor("Stopped", 20000))?.State is string st && st != "Stopped")
            throw new Bad("Sunyx Remote did not stop. Try again in a moment.");
    }

    static async Task StartService()
    {
        try { await Sc("start", SERVICE); }
        catch (Bad e) when (e.Message.Contains("1056")) { /* already running */ }
        await WaitFor("Running", 10000);
    }

    static async Task Firewall(bool on)
    {
        foreach (var name in new[] { RULE_TCP, RULE_UDP })
            try { await Ps.Exec("netsh", "advfirewall", "firewall", "delete", "rule", $"name={name}"); } catch { /* not there */ }
        if (!on) return;
        await Ps.Exec("netsh", "advfirewall", "firewall", "add", "rule", $"name={RULE_TCP}", "dir=in", "action=allow", $"program={EXE}",
            "protocol=TCP", $"localport={PORT}", "remoteip=localsubnet,100.64.0.0/10", "profile=any",
            "description=Lets your paired phone reach Sunyx Remote. Set up from Sunyx.");
        await Ps.Exec("netsh", "advfirewall", "firewall", "add", "rule", $"name={RULE_UDP}", "dir=in", "action=allow", $"program={EXE}",
            "protocol=UDP", $"localport={FIND_PORT}", "remoteip=localsubnet", "profile=any",
            "description=Lets the Sunyx Remote app find this laptop on the network. Set up from Sunyx.");
    }

    static async Task Enable()
    {
        Real("Turning on remote control");
        if (!App.IsAdmin) throw NeedsAdmin("Turning on remote control");
        var src = BundledBytes() ?? throw new Bad(@"Sunyx Remote is missing from this copy of Sunyx. Build it with native\build.cmd.");
        var svc = await Task.Run(Service);
        if (svc != null && Outdated()) await StopService();
        CopyOut(src);
        var bin = $"\"{EXE}\" --service";
        if (svc == null)
        {
            await Sc("create", SERVICE, "binPath=", bin, "start=", "auto", "DisplayName=", "Sunyx Remote");
            await Sc("description", SERVICE, "Lets your paired phone see and control this laptop, also at the sign-in screen. Set up from Sunyx.");
            // Started again if it ever stops on its own.
            await Sc("failure", SERVICE, "reset=", "86400", "actions=", "restart/5000/restart/5000/restart/60000");
        }
        else await Sc("config", SERVICE, "binPath=", bin, "start=", "auto");
        await Firewall(true);
        await StartService();
    }

    // Off until turned on again. The paired phones stay paired.
    static async Task Disable()
    {
        Real("Turning off remote control");
        if (!App.IsAdmin) throw NeedsAdmin("Turning off remote control");
        if (await Task.Run(Service) == null) return;
        await Sc("config", SERVICE, "start=", "disabled");
        await StopService();
    }

    // Everything it put on this PC: the service, the firewall rules, the program, the paired phones and its certificate.
    static async Task Remove()
    {
        Real("Removing Sunyx Remote");
        if (!App.IsAdmin) throw NeedsAdmin("Removing Sunyx Remote");
        if (await Task.Run(Service) != null)
        {
            await StopService();
            await Sc("delete", SERVICE);
        }
        await Firewall(false);
        try { if (Directory.Exists(HOME)) Directory.Delete(HOME, true); }
        catch { /* a file still held: removed with the next attempt */ }
        try { if (Directory.Exists(DATA)) Directory.Delete(DATA, true); }
        catch (Exception e) { throw new Bad($"The service is removed, but its data folder could not be deleted ({e.Message})."); }
    }

    // A Sunyx with a newer Sunyx Remote inside updates the installed copy when it starts with administrator rights.
    public static void UpdateInstalled()
    {
        if (TEST_PIPE != null || !App.IsAdmin) return;
        _ = Task.Run(async () =>
        {
            try
            {
                var svc = Service();
                if (svc == null || !Outdated()) return;
                bool running = svc.State != "Stopped";
                if (running) await StopService();
                CopyOut(BundledBytes());
                if (running) await StartService();
            }
            catch { /* tried again on the next start, or from the page */ }
        });
    }

    // ------------------------------------------------------------------ talking to it
    // One JSON line out, one back (remote/Pipe.cs).
    static async Task<JsonObject> Ask(object req)
    {
        try
        {
            using var p = new NamedPipeClientStream(".", TEST_PIPE ?? SERVICE, PipeDirection.InOut, PipeOptions.Asynchronous);
            using var cts = new CancellationTokenSource(5000);
            await p.ConnectAsync(cts.Token);
            await p.WriteAsync(Encoding.UTF8.GetBytes(Api.Json(req) + "\n"), cts.Token);
            await p.FlushAsync(cts.Token);
            using var r = new StreamReader(p, new UTF8Encoding(false));
            var line = await r.ReadLineAsync(cts.Token);
            if ((line == null ? null : JsonNode.Parse(line)) is not JsonObject o) throw new Bad("Sunyx Remote did not answer.");
            if (o["error"] != null) throw new Bad(o["error"].ToString());
            return o;
        }
        catch (UnauthorizedAccessException) { throw NeedsAdmin("Talking to Sunyx Remote"); }
        catch (OperationCanceledException) { throw new Bad("Sunyx Remote is not answering. It may still be starting."); }
        catch (IOException) { throw new Bad("Sunyx Remote is not answering. It may still be starting."); }
    }

    static async Task<JsonObject> Status()
    {
        var svc = TEST_PIPE != null ? new Svc("Running", "Auto") : await Task.Run(Service);
        var res = new JsonObject
        {
            ["available"] = Bundled || TEST_PIPE != null,
            ["admin"] = App.IsAdmin,
            ["test"] = TEST_PIPE != null,
            ["installed"] = svc != null,
            ["state"] = svc?.State,
            ["on"] = svc != null && svc.StartMode != "Disabled",
            ["outdated"] = TEST_PIPE == null && Outdated(),
            ["port"] = PORT,
        };
        if (svc?.State == "Running" && (App.IsAdmin || TEST_PIPE != null))
        {
            try { res["host"] = await Ask(new { op = "status" }); }
            catch (Bad e) { res["hostError"] = e.Message; }
        }
        return res;
    }

    // ------------------------------------------------------------------ waking up
    const string POWER_KEY = @"SYSTEM\CurrentControlSet\Control\Session Manager\Power";

    static bool? FastStartup()
    {
        using var k = Registry.LocalMachine.OpenSubKey(POWER_KEY);
        return k?.GetValue("HiberbootEnabled") is int v ? v != 0 : null;
    }

    // The network cards Windows can see, and whether each listens for a wake-up packet.
    static async Task<object> Wake()
    {
        var cards = Ps.Arr(await Ps.Json("""
            Get-NetAdapter -Physical | Where-Object { $_.Status -ne 'Not Present' } | ForEach-Object {
              $p = Get-NetAdapterAdvancedProperty -Name $_.Name -ErrorAction SilentlyContinue
              @{ name = $_.Name; desc = $_.InterfaceDescription; status = "$($_.Status)"; mac = $_.MacAddress; wired = ($_.MediaType -eq '802.3')
                 magic = "$(($p | Where-Object RegistryKeyword -eq '*WakeOnMagicPacket').DisplayValue)"
                 s5 = "$(($p | Where-Object RegistryKeyword -eq 'WakeOnMagicPacketFromS5').DisplayValue)" }
            }
            """, null, 30000));
        return new { cards, fastStartup = FastStartup() };
    }

    public static void Register()
    {
        Api.On("remote.status", async _ => await Status());
        Api.On("remote.wake", async _ => await Wake());
        Api.On("remote.enable", async _ => { await Enable(); return await Status(); });
        Api.On("remote.disable", async _ => { await Disable(); return await Status(); });
        Api.On("remote.remove", async a =>
        {
            if (!a.Ack) throw new Bad("Removing Sunyx Remote has to be confirmed.");
            await Remove();
            return await Status();
        });
        Api.On("remote.update", async _ =>
        {
            Real("Updating Sunyx Remote");
            if (!App.IsAdmin) throw NeedsAdmin("Updating Sunyx Remote");
            var svc = await Task.Run(Service);
            if (svc == null) throw new Bad("Sunyx Remote is not installed.");
            bool running = svc.State != "Stopped";
            if (running) await StopService();
            CopyOut(BundledBytes() ?? throw new Bad("Sunyx Remote is missing from this copy of Sunyx."));
            if (running) await StartService();
            return await Status();
        });
        Api.On("remote.pair", async _ => await Ask(new { op = "pair" }));
        Api.On("remote.stopPair", async _ => await Ask(new { op = "stopPair" }));
        Api.On("remote.forget", async a =>
        {
            var id = a.Str("id");
            if (id == null || !System.Text.RegularExpressions.Regex.IsMatch(id, "^[0-9a-f]{8,64}$")) throw new Bad("Unknown phone");
            return await Ask(new { op = "forget", id });
        });
        Api.On("remote.fastStartup", async a =>
        {
            Real("Changing Fast Startup");
            if (!App.IsAdmin) throw NeedsAdmin("Changing Fast Startup");
            bool on = a.Truthy("on");
            await Task.Run(() =>
            {
                using var k = Registry.LocalMachine.OpenSubKey(POWER_KEY, true) ?? throw new Bad("The power settings could not be opened.");
                k.SetValue("HiberbootEnabled", on ? 1 : 0, RegistryValueKind.DWord);
            });
            return FastStartup();
        });
    }
}
