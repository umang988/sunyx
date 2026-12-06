using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using LegionHub.Hw;
using Microsoft.Win32;

namespace LegionHub.Api;

// The Tools page's own tools (tune.*, renderer/tools.js): the check-up on the service bay and the
// quick fixes (this file), removing preinstalled apps (TuneApps.cs), privacy and Windows tweaks
// (TuneTweaks.cs), and crash, wake, Wi-Fi and driver-store tools (TuneDiag.cs).
// Reading is open to anyone. Every change is one of a fixed list named here by id, and is checked
// here again (Guard verdicts, administrator rights) before it runs, whatever the page sends.
static partial class TuneApi
{
    public static void Register()
    {
        // ---- the check-up
        Api.Sync("tune.status", _ => Status());
        Api.On("tune.restore", async _ => await RestorePoints());
        Api.Sync("tune.av", _ => Antivirus());
        Api.On("tune.update", async _ => await LastUpdate());

        // ---- quick fixes that run in the background (the console ones are tools.maintain)
        Api.On("tune.fix", async a => await Fix(a.Str("id"), a.Ack));

        RegisterApps();
        RegisterTweaks();
        RegisterDiag();
    }

    // act() in app.js adds "restart as administrator" to any message that mentions administrators.
    static Exception NeedsAdmin(string what) => new Bad($"{what} needs administrator rights.");
    static string Iso(DateTime? t) => t?.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);

    // --------------------------------------------------------------- check-up
    // The quick readings, all from the registry and one directory listing.
    static object Status()
    {
        bool Has(string path) { try { using var k = Registry.LocalMachine.OpenSubKey(path); return k != null; } catch { return false; } }
        var reboot = new List<string>();
        if (Has(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending")) reboot.Add("Windows has installed an update or feature that finishes on restart.");
        if (Has(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired")) reboot.Add("Windows Update is waiting for a restart.");

        // System Protection: RPSessionInterval is 1 while restore points are being made for some drive.
        bool? restoreOn = null;
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore");
            if (k?.GetValue("RPSessionInterval") is int rp) restoreOn = rp != 0;
            using var pol = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows NT\SystemRestore");
            if (pol?.GetValue("DisableSR") is int off && off == 1) restoreOn = false;
        }
        catch { /* unreadable: unknown */ }
        return new { reboot, restoreOn, hiber = HiberBytes(), admin = App.IsAdmin };
    }

    // The size of the hibernation file, or null when there is none. Listing the folder works where
    // opening the file (locked by Windows) would not.
    static long? HiberBytes()
    {
        try
        {
            var root = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
            foreach (var f in new DirectoryInfo(root).EnumerateFiles("hiberfil.sys", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true }))
                return f.Length;
        }
        catch { /* unreadable */ }
        return null;
    }

    // Restore points are shadow copies, which Windows lists to administrators only.
    static async Task<object> RestorePoints()
    {
        if (!App.IsAdmin) throw NeedsAdmin("Listing restore points");
        var list = Ps.Arr(await Ps.Json("""
            Get-ComputerRestorePoint | ForEach-Object {
              @{ at = ([Management.ManagementDateTimeConverter]::ToDateTime($_.CreationTime)).ToUniversalTime().ToString('o'); desc = "$($_.Description)" }
            }
            """));
        return new { list };
    }

    // The antivirus products Windows Security knows of, and any leftover firewall or antispyware
    // entries. productState packs the state into bits: 0x1000 set when it is switched on, 0x10 set
    // when its definitions are out of date. A product whose program files are all gone is a leftover
    // ("ghost"): it was removed without telling Windows and still claims to protect the PC. Firewall
    // and antispyware entries are listed only when they are leftovers (kind "firewall"/"antispyware").
    // Defender's row says whether a group policy keeps it off (policyOff): that is the owner's choice,
    // and removing a leftover does not switch Defender back on then.
    static readonly string[] PRODUCT_CLASSES = ["AntiVirusProduct", "FirewallProduct", "AntiSpywareProduct"];

    static JsonArray Antivirus()
    {
        var list = new JsonArray();
        bool policyOff = DefenderPolicyOff();
        foreach (var cls in PRODUCT_CLASSES)
            foreach (var o in Wmi.All($"SELECT displayName, productState, pathToSignedProductExe, pathToSignedReportingExe, timestamp, instanceGuid FROM {cls}", @"root\SecurityCenter2"))
            {
                using (o)
                {
                    int st = Wmi.I(o, "productState") ?? 0;
                    string name = Wmi.S(o, "displayName"), prod = ExePath(Wmi.S(o, "pathToSignedProductExe")), rep = ExePath(Wmi.S(o, "pathToSignedReportingExe"));
                    bool ghost = (prod != null || rep != null) && !(prod != null && File.Exists(prod)) && !(rep != null && File.Exists(rep));
                    string kind = cls == "AntiVirusProduct" ? "av" : cls == "FirewallProduct" ? "firewall" : "antispyware";
                    if (kind != "av" && !ghost) continue;
                    bool defender = kind == "av" && name.Contains("Defender", StringComparison.OrdinalIgnoreCase) && (rep == null || rep.Contains(@"\Windows Defender\", StringComparison.OrdinalIgnoreCase));
                    DateTime? stamp = DateTime.TryParse(Wmi.S(o, "timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) ? t : null;
                    var row = new JsonObject
                    {
                        ["name"] = name, ["kind"] = kind, ["cls"] = cls, ["on"] = (st & 0x1000) != 0, ["current"] = (st & 0x10) == 0, ["defender"] = defender,
                        ["ghost"] = ghost, ["stamp"] = Iso(stamp), ["id"] = Wmi.S(o, "instanceGuid"),
                    };
                    if (defender) row["policyOff"] = policyOff;
                    list.Add(row);
                }
            }
        return list;
    }

    // Group policy that turns Microsoft Defender's antivirus or its real-time protection off.
    static bool DefenderPolicyOff()
    {
        static bool Set(string key, string name) { try { using var k = Registry.LocalMachine.OpenSubKey(key); return k?.GetValue(name) is int v && v != 0; } catch { return false; } }
        const string P = @"SOFTWARE\Policies\Microsoft\Windows Defender";
        return Set(P, "DisableAntiSpyware") || Set(P, "DisableAntiVirus") || Set(P + @"\Real-Time Protection", "DisableRealtimeMonitoring");
    }

    static string ExePath(string p)
    {
        if (string.IsNullOrWhiteSpace(p) || p.Contains("://")) return null;
        p = Environment.ExpandEnvironmentVariables(p.Trim().Trim('"'));
        if (p.StartsWith(@"\\?\", StringComparison.Ordinal)) p = p[4..];
        try { return Path.IsPathFullyQualified(p) ? p : null; } catch { return null; }
    }

    // The newest update Windows Update installed successfully (history entries are newest first).
    // The last update Windows Update installed for Windows itself or a driver. Its history also lists
    // Microsoft Store app updates (titled by Store id, "9NRZT3Q9R3DL-Microsoft...") and the daily
    // Defender definitions, which would make it look up to date when it is not, so those are skipped.
    static async Task<object> LastUpdate() => await Ps.Json("""
        $h = (New-Object -ComObject Microsoft.Update.Session).CreateUpdateSearcher()
        $n = $h.GetTotalHistoryCount()
        $last = $null
        if ($n -gt 0) {
            foreach ($e in $h.QueryHistory(0, [Math]::Min($n, 400))) {
                if ($e.ResultCode -ne 2 -or $e.Operation -ne 1) { continue }
                if ("$($e.Title)" -match '^[0-9A-Z]{12}-|Security Intelligence Update|Definition Update|KB2267602') { continue }
                $last = $e; break
            }
        }
        if ($last) { @{ at = [DateTime]::SpecifyKind($last.Date, 'Utc').ToString('o'); title = "$($last.Title)"; count = $n } }
        else { @{ at = $null; title = ''; count = $n } }
        """, timeout: 45000);

    // ------------------------------------------------------------- quick fixes
    static readonly Guard.Verdict EXPLORER = new("caution", "The taskbar and desktop disappear for a few seconds, and open File Explorer windows close.");
    static readonly Guard.Verdict GHOST_AV = new("caution", "Windows Security forgets the antivirus and firewall entries whose files are gone. Microsoft Defender then switches itself on, unless a policy keeps it off. If that program is in fact still installed, it registers itself again the next time it runs.");

    static async Task<object> Fix(string id, bool ack)
    {
        switch (id)
        {
            case "icons":     // rebuilds the icon cache for this account; no restart of Explorer needed
                await Ps.Exec("ie4uinit.exe", "-show");
                return true;
            case "store":     // wsreset clears the Microsoft Store cache, then opens the Store
                Process.Start(new ProcessStartInfo("wsreset.exe") { UseShellExecute = true })?.Dispose();
                return true;
            case "explorer":
                Guard.Enforce(EXPLORER, ack, "Restarting File Explorer");
                await RestartExplorer();
                return true;
            case "sound":
                if (!App.IsAdmin) throw NeedsAdmin("Restarting the sound service");
                Guard.Enforce(Guard.SvcRisk("Audiosrv", null), ack, "Windows Audio");
                await Ps.Run("Restart-Service -Name Audiosrv -Force");
                return true;
            case "ghostav":
                return await ClearGhostAv(ack);
            default:
                throw new Bad("Unknown fix");
        }
    }

    public static async Task RestartExplorer()
    {
        int sid = Process.GetCurrentProcess().SessionId;
        bool Running(bool kill)
        {
            bool any = false;
            foreach (var p in Process.GetProcessesByName("explorer"))
                using (p)
                {
                    try
                    {
                        if (p.SessionId != sid) continue;
                        any = true;
                        if (kill) { p.Kill(); p.WaitForExit(3000); }
                    }
                    catch { /* already gone */ }
                }
            return any;
        }
        await Task.Run(() => Running(true));
        // Windows starts the shell again by itself (Winlogon's AutoRestartShell); start it only if it does not.
        for (int i = 0; i < 25; i++)
        {
            await Task.Delay(200);
            if (Running(false)) return;
        }
        // Started from an elevated process the shell would run elevated as well, so it drops to normal rights first.
        var psi = App.IsAdmin ? new ProcessStartInfo("runas.exe", "/trustlevel:0x20000 explorer.exe") { CreateNoWindow = true } : new ProcessStartInfo("explorer.exe");
        psi.UseShellExecute = false;
        Process.Start(psi)?.Dispose();
    }

    static async Task<object> ClearGhostAv(bool ack)
    {
        if (!App.IsAdmin) throw NeedsAdmin("Removing a leftover antivirus entry");
        var ghosts = Antivirus().Where(x => x["ghost"]?.GetValue<bool>() == true && !string.IsNullOrEmpty(x["id"]?.GetValue<string>()))
            .Select(x => $"{x["cls"]!.GetValue<string>()}/{x["id"]!.GetValue<string>()}").ToList();
        if (ghosts.Count == 0) throw new Bad("No leftover antivirus entries were found.");
        Guard.Enforce(GHOST_AV, ack, "The leftover antivirus entry");
        await Ps.Run("""
            $want = $env:LH_IDS -split ','
            foreach ($cls in 'AntiVirusProduct', 'FirewallProduct', 'AntiSpywareProduct') {
                Get-CimInstance -Namespace root/SecurityCenter2 -ClassName $cls -ErrorAction SilentlyContinue | Where-Object { $want -contains "$cls/$($_.instanceGuid)" } | Remove-CimInstance
            }
            """, new { ids = string.Join(",", ghosts) });
        return ghosts.Count;
    }
}
