using System.IO;
using System.Management;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace LegionHub.Api;

// The Startup and Services pages (startup.* and svc.* in src/handlers.js). Both lists are read
// in-process (registry and WMI); changing a service still goes through the PowerShell cmdlets the
// Electron app used, so it fails with the same messages.
static class StartupApi
{
    const string RUN = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string APPROVED = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";

    // Where each entry lives, and where Windows records whether it is turned off (as Task Manager does).
    static readonly Dictionary<string, (RegistryKey hive, string approved)> KEYS = new()
    {
        ["HKCU-Run"] = (Registry.CurrentUser, APPROVED + @"\Run"),
        ["HKLM-Run"] = (Registry.LocalMachine, APPROVED + @"\Run"),
        ["HKLM-Run32"] = (Registry.LocalMachine, APPROVED + @"\Run32"),
        ["HKCU-Folder"] = (Registry.CurrentUser, APPROVED + @"\StartupFolder"),
        ["HKLM-Folder"] = (Registry.LocalMachine, APPROVED + @"\StartupFolder"),
    };

    // Service name -> verdict from the last list (which knows each service's file).
    static readonly Dictionary<string, Guard.Verdict> svcSeen = new();

    public static void Register()
    {
        Api.Sync("startup.list", _ => StartupList());

        Api.Sync("startup.toggle", a =>
        {
            var key = a.Str("key");
            if (key == null || !KEYS.TryGetValue(key, out var where)) throw new Bad("Unknown startup location");
            var name = a.Str("name");
            if (string.IsNullOrEmpty(name) || name.Length > 260) throw new Bad("Invalid name");
            // 12 bytes, the first 2 for on and 3 for off: the same record Task Manager writes.
            var b = new byte[12];
            b[0] = (byte)(Args.Truthy(a["enabled"]) ? 2 : 3);
            try
            {
                using var k = where.hive.CreateSubKey(where.approved, true);
                k.SetValue(name, b, RegistryValueKind.Binary);
            }
            catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException)
            {
                throw new Bad("Requested registry access is not allowed. Entries for all users can only be changed when Sunyx runs as administrator.");
            }
            return true;
        });

        Api.Sync("svc.list", _ => SvcList());

        Api.On("svc.control", async a =>
        {
            var name = a.Str("name");
            if (name == null || !System.Text.RegularExpressions.Regex.IsMatch(name, @"^[\w.\-$ ]{1,256}$")) throw new Bad("Invalid service");
            var script = a.Str("action") switch
            {
                "start" => "Start-Service -Name $env:LH_NAME",
                "stop" => "Stop-Service -Name $env:LH_NAME -Force",
                "restart" => "Restart-Service -Name $env:LH_NAME -Force",
                "Automatic" => "Set-Service -Name $env:LH_NAME -StartupType Automatic",
                "Manual" => "Set-Service -Name $env:LH_NAME -StartupType Manual",
                "Disabled" => "Set-Service -Name $env:LH_NAME -StartupType Disabled",
                _ => throw new Bad("Invalid action"),
            };
            if (Guard.SvcWeakens(a.Str("action")))
            {
                Guard.Verdict v;
                bool seen;
                lock (svcSeen) seen = svcSeen.TryGetValue(name, out v);
                Guard.Enforce(seen ? v : Guard.SvcRisk(name, null), a.Ack, name);
            }
            await Ps.Run(script, new { name });
            return true;
        });
    }

    static bool Off(RegistryKey approved, string name) =>
        approved?.GetValue(name) is byte[] st && st.Length > 0 && (st[0] & 1) != 0;

    // A registry value as PowerShell's "$(...)" would print it.
    static string Text(object v) => v switch
    {
        null => "",
        string s => s,
        string[] a => string.Join(" ", a),
        byte[] b => string.Join(" ", b),
        _ => v.ToString(),
    };

    static JsonArray StartupList()
    {
        var list = new JsonArray();
        void Add(string name, string cmd, string key, bool enabled) =>
            list.Add(Guard.Tag(new JsonObject { ["name"] = name, ["cmd"] = cmd, ["key"] = key, ["enabled"] = enabled }, Guard.StartupRisk(name, cmd)));

        foreach (var (key, hive, path) in new[] {
            ("HKCU-Run", Registry.CurrentUser, RUN),
            ("HKLM-Run", Registry.LocalMachine, RUN),
            ("HKLM-Run32", Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run") })
        {
            try
            {
                using var k = hive.OpenSubKey(path);
                if (k == null) continue;
                using var appr = hive.OpenSubKey(KEYS[key].approved);
                foreach (var n in k.GetValueNames())
                {
                    if (string.IsNullOrEmpty(n)) continue;
                    Add(n, Text(k.GetValue(n)), key, !Off(appr, n));
                }
            }
            catch { /* unreadable key: skipped, as Get-Item -ea 0 did */ }
        }

        foreach (var (key, folder) in new[] { ("HKCU-Folder", Environment.SpecialFolder.Startup), ("HKLM-Folder", Environment.SpecialFolder.CommonStartup) })
        {
            try
            {
                var dir = Environment.GetFolderPath(folder);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                using var appr = KEYS[key].hive.OpenSubKey(KEYS[key].approved);
                var opts = new System.IO.EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true };
                foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", opts))
                {
                    if (f.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    Add(f.Name, f.FullName, key, !Off(appr, f.Name));
                }
            }
            catch { /* unreadable folder */ }
        }
        return list;
    }

    static JsonArray SvcList()
    {
        var list = new JsonArray();
        var seen = new Dictionary<string, Guard.Verdict>();
        using (var q = new ManagementObjectSearcher("SELECT Name, DisplayName, State, StartMode, Description, PathName FROM Win32_Service"))
        using (var rows = q.Get())
        {
            foreach (ManagementObject s in rows)
            {
                using (s)
                {
                    var name = s["Name"] as string;
                    var verdict = Guard.SvcRisk(name, s["PathName"] as string);
                    if (name != null) seen[name] = verdict;
                    list.Add(Guard.Tag(new JsonObject
                    {
                        ["name"] = name, ["disp"] = s["DisplayName"] as string, ["state"] = s["State"] as string,
                        ["mode"] = s["StartMode"] as string, ["desc"] = s["Description"] as string,
                    }, verdict));
                }
            }
        }
        lock (svcSeen)
        {
            svcSeen.Clear();
            foreach (var kv in seen) svcSeen[kv.Key] = kv.Value;
        }
        return list;
    }
}
