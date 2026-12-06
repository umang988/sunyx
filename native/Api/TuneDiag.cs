using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using LegionHub.Hw;

namespace LegionHub.Api;

// Diagnostics on the Tools page: crashes and unexpected shutdowns, what wakes the PC, saved Wi-Fi
// networks, and old packages in the driver store. The event logs are read in-process; powercfg,
// netsh and pnputil answer the rest. Changes (wake devices, forgetting a network, removing a driver
// package) need administrator rights and go by the last listing.
static partial class TuneApi
{
    static void RegisterDiag()
    {
        Api.Sync("tune.crashes", _ => Crashes());
        Api.On("tune.wake", async _ => await Wake());
        Api.On("tune.wakeSet", async a =>
        {
            var name = a.Str("name");
            if (!App.IsAdmin) throw NeedsAdmin("Changing what can wake the PC");
            var (armed, can) = await WakeDevices();
            if (name == null || !(armed.Contains(name) || can.Contains(name))) throw new Bad("Unknown device");
            await Ps.Exec("powercfg", a.Truthy("on") ? "/deviceenablewake" : "/devicedisablewake", name);
            return true;
        });

        Api.On("tune.wifi", async _ => new { list = await WifiNames(), admin = App.IsAdmin });
        Api.On("tune.wifiKey", async a =>
        {
            var name = a.Str("name");
            if (name == null || !(await WifiNames()).Contains(name)) throw new Bad("Unknown network");
            if (!App.IsAdmin) throw NeedsAdmin("Showing a saved Wi-Fi password");
            var o = await Ps.Exec("netsh", "wlan", "show", "profile", "name=" + name, "key=clear");
            var key = Regex.Match(o, @"^\s*Key Content\s*:\s?(.*?)\s*$", RegexOptions.Multiline);
            var auth = Regex.Match(o, @"^\s*Authentication\s*:\s?(.*?)\s*$", RegexOptions.Multiline);
            return new { key = key.Success ? key.Groups[1].Value : null, auth = auth.Success ? auth.Groups[1].Value : "" };
        });
        Api.On("tune.wifiForget", async a =>
        {
            var name = a.Str("name");
            if (name == null || !(await WifiNames()).Contains(name)) throw new Bad("Unknown network");
            if (!App.IsAdmin) throw NeedsAdmin("Forgetting a Wi-Fi network");
            Guard.Enforce(FORGET_WIFI, a.Ack, name);
            await Ps.Exec("netsh", "wlan", "delete", "profile", "name=" + name);
            return true;
        });

        Api.On("tune.drivers", async a => await Drivers(a.Truthy("fresh")));
        Api.On("tune.driverRemove", async a =>
        {
            var inf = a.Str("inf")?.ToLowerInvariant();
            if (inf == null || !Regex.IsMatch(inf, @"^oem\d{1,5}\.inf$")) throw new Bad("Invalid driver package");
            (string title, Guard.Verdict v) seen;
            lock (drvGate) if (!drvSeen.TryGetValue(inf, out seen)) throw new Bad("Scan the driver store first.");
            Guard.Enforce(seen.v, a.Ack, seen.title);
            if (!App.IsAdmin) throw NeedsAdmin("Removing a driver package");
            // Without /force pnputil refuses a package that a device is using, whatever this list said.
            await Ps.Run("""
                $o = pnputil /delete-driver $env:LH_INF 2>&1
                if ($LASTEXITCODE -ne 0) { throw ((@($o) | ForEach-Object { "$_".Trim() } | Where-Object { $_ -and $_ -notmatch 'PnP Utility' }) -join ' ') }
                """, new { inf });
            lock (drvGate) { drvCache = null; drvSeen.Remove(inf); }
            return true;
        });
    }

    static readonly Guard.Verdict FORGET_WIFI = new("caution", "Windows stops joining this network by itself, and you need its password to join it again.");

    // ---------------------------------------------------------------- event logs
    sealed record Ev(DateTime At, int Id, string Provider, List<(string Name, string Value)> Data, string Text);

    static List<Ev> ReadLog(string log, string xpath, int max, bool text = false)
    {
        var list = new List<Ev>();
        try
        {
            using var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, xpath) { ReverseDirection = true });
            for (EventRecord e; list.Count < max && (e = reader.ReadEvent()) != null;)
                using (e)
                {
                    try
                    {
                        string desc = null;
                        if (text) try { desc = e.FormatDescription(); } catch { /* no message text */ }
                        list.Add(new Ev(e.TimeCreated ?? DateTime.Now, e.Id, e.ProviderName ?? "", Data(e), desc));
                    }
                    catch { /* malformed record: skipped */ }
                }
        }
        catch (EventLogException) { /* log missing or unreadable */ }
        catch (UnauthorizedAccessException) { }
        return list;
    }

    static List<(string, string)> Data(EventRecord e)
    {
        var d = new List<(string, string)>();
        var x = XElement.Parse(e.ToXml());
        var ns = x.Name.Namespace;
        foreach (var el in x.Descendants(ns + "EventData").Elements(ns + "Data")) d.Add(((string)el.Attribute("Name") ?? "", el.Value));
        return d;
    }

    static string Get(Ev e, string name) => e.Data.FirstOrDefault(x => x.Name == name).Value ?? "";
    static string Nth(Ev e, int i) => i < e.Data.Count ? e.Data[i].Value ?? "" : "";

    // ------------------------------------------------------------------- crashes
    // System: the PC restarting without shutting down (Kernel-Power 41, EventLog 6008), blue screens
    // (WER BugCheck 1001) and fatal hardware errors (WHEA 1, 18), over 90 days. All are written while
    // Windows starts again: a Kernel-Power 41 for each start after a crash, and the others within a
    // minute or two of it. So each 41 begins an incident and the rest join the start they came with;
    // a crash loop (eight restarts in an hour) stays eight incidents.
    // 6008 names the last time Windows recorded itself running, but many PCs record that only when they
    // start, and with Fast Startup that can be days before the crash, so it is not shown.
    // Application: programs that crashed or stopped responding, over 30 days, counted per program.
    static object Crashes()
    {
        const string SYS = "*[System[((Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41) or (Provider[@Name='EventLog'] and EventID=6008)"
            + " or (Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001) or (Provider[@Name='Microsoft-Windows-WHEA-Logger'] and (EventID=1 or EventID=18)))"
            + " and TimeCreated[timediff(@SystemTime) <= 7776000000]]]";
        var evs = ReadLog("System", SYS, 600).OrderBy(e => e.At).ToList();
        var incidents = new List<JsonObject>();
        JsonObject cur = null;
        DateTime curAt = default;
        bool has41 = false;
        foreach (var e in evs)
        {
            if (cur == null || (e.At - curAt).TotalMinutes > 5 || (e.Id == 41 && has41))
            {
                cur = new JsonObject { ["at"] = Iso(e.At), ["kind"] = "power", ["code"] = 0L };
                curAt = e.At;
                has41 = false;
                incidents.Add(cur);
            }
            switch (e.Id)
            {
                case 41:
                    has41 = true;
                    cur["at"] = Iso(e.At);
                    if (long.TryParse(Get(e, "BugcheckCode"), out var bc) && bc != 0) { cur["kind"] = "bugcheck"; cur["code"] = bc; }
                    if (Get(e, "LongPowerButtonPressDetected") == "true" || (long.TryParse(Get(e, "PowerButtonTimestamp"), out var pb) && pb != 0)) cur["held"] = true;
                    if (Get(e, "SleepInProgress") is var sl && sl.Length > 0 && sl != "0" && sl != "false") cur["sleep"] = true;
                    break;
                case 6008:   // only joins the incident
                    break;
                case 1001:
                {
                    var m = e.Data.Select(d => Regex.Match(d.Value ?? "", @"0x([0-9a-fA-F]{1,8})\b")).FirstOrDefault(x => x.Success);
                    if (m != null && long.TryParse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code) && code != 0) { cur["kind"] = "bugcheck"; cur["code"] = code; }
                    break;
                }
                default:   // WHEA
                    if ((string)cur["kind"] != "bugcheck") cur["kind"] = "hardware";
                    break;
            }
        }
        incidents.Reverse();

        const string APP = "*[System[((Provider[@Name='Application Error'] and EventID=1000) or (Provider[@Name='Application Hang'] and EventID=1002))"
            + " and TimeCreated[timediff(@SystemTime) <= 2592000000]]]";
        const int APP_MAX = 5000;
        var appEvs = ReadLog("Application", APP, APP_MAX);
        var apps = appEvs
            .Select(e => (e, app: Nth(e, 0)))
            .Where(x => x.app.Length > 0)
            .GroupBy(x => x.app.ToLowerInvariant())
            .Select(g => new JsonObject
            {
                ["app"] = g.First().app, ["count"] = g.Count(), ["hangs"] = g.Count(x => x.e.Id == 1002), ["last"] = Iso(g.Max(x => x.e.At)),
                ["module"] = g.Where(x => x.e.Id == 1000).Select(x => Nth(x.e, 3)).Where(m => m.Length > 0).GroupBy(m => m.ToLowerInvariant()).OrderByDescending(m => m.Count()).Select(m => m.First()).FirstOrDefault() ?? "",
            })
            .OrderByDescending(o => (int)o["count"]).Take(10);

        var list = new JsonArray();
        foreach (var i in incidents) list.Add(i);
        return new { incidents = list, apps = new JsonArray(apps.Cast<JsonNode>().ToArray()), appsCapped = appEvs.Count >= APP_MAX };
    }

    // ---------------------------------------------------------------------- wake
    // Power-Troubleshooter 1 is written each time the PC resumes: from sleep, from hibernation, or
    // from a Fast Startup shutdown (which is a hibernation of Windows itself).
    static async Task<object> Wake()
    {
        var hist = new JsonArray();
        foreach (var e in ReadLog("System", "*[System[Provider[@Name='Microsoft-Windows-Power-Troubleshooter'] and EventID=1]]", 12, text: true))
        {
            var src = e.Text != null ? Regex.Match(e.Text, @"Wake Source:\s*(.+)").Groups[1].Value.Trim() : "";
            if (src.Length == 0) src = Get(e, "WakeSourceText");
            string target = Get(e, "TargetState"), effective = Get(e, "EffectiveState");
            hist.Add(new JsonObject
            {
                ["at"] = Iso(e.At), ["source"] = src.Length > 0 ? src : "Unknown",
                ["from"] = effective == "4" ? "sleep" : effective == "5" ? (target == "6" ? "faststart" : "hibernate") : "sleep",
                ["slept"] = Get(e, "SleepTime"),
            });
        }
        var (armed, can) = await WakeDevices();
        var devices = new JsonArray();
        foreach (var n in can.Union(armed).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)) devices.Add(new JsonObject { ["name"] = n, ["armed"] = armed.Contains(n) });
        var timers = new JsonArray();
        if (App.IsAdmin)
            try
            {
                var o = await Ps.Exec("powercfg", "/waketimers");
                foreach (Match m in Regex.Matches(o, @"^Timer set by \[(.+?)\]\s*(.*?) expires at (.+?)\.?\s*$", RegexOptions.Multiline))
                    timers.Add(new JsonObject { ["by"] = (m.Groups[1].Value + " " + m.Groups[2].Value).Trim(), ["at"] = m.Groups[3].Value.Trim() });
            }
            catch { /* no timers, or not allowed */ }
        return new { history = hist, devices, timers, admin = App.IsAdmin };
    }

    static async Task<(HashSet<string> armed, HashSet<string> can)> WakeDevices()
    {
        static HashSet<string> Lines(string s) => s.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l != "NONE").ToHashSet(StringComparer.Ordinal);
        var armed = Lines(await Ps.Exec("powercfg", "/devicequery", "wake_armed"));
        var can = Lines(await Ps.Exec("powercfg", "/devicequery", "wake_programmable"));
        return (armed, can);
    }

    // ---------------------------------------------------------------------- Wi-Fi
    // netsh lists each saved profile indented, as "    All User Profile     : Name".
    static async Task<List<string>> WifiNames()
    {
        var o = await Ps.Exec("netsh", "wlan", "show", "profiles");
        return Regex.Matches(o, @"^ {4}[^:\r\n]+?\s:\s(.+?)\s*$", RegexOptions.Multiline).Select(m => m.Groups[1].Value).Distinct().ToList();
    }

    // -------------------------------------------------------------- driver store
    // Every driver package Windows keeps (pnputil /enum-drivers), which ones are in use, and how much
    // room each takes in the store. A package is "old" when the store holds a newer version of the
    // same driver, "idle" when nothing uses it and it is the newest it has, and "inuse" otherwise.
    // In use means any of: a device's own driver (Win32_PnPSignedDriver, and pnputil /enum-devices
    // /drivers, which also counts devices not plugged in now), an extension driver layered on a
    // device (Intel graphics, audio effects: Win32_PnPSignedDriver does not list those), or a printer
    // driver the print spooler has installed (print queues are not devices either).
    static readonly object drvGate = new();
    static (DateTime at, object data)? drvCache;
    static readonly Dictionary<string, (string title, Guard.Verdict v)> drvSeen = new();
    static readonly Guard.Verdict DRV_INUSE = new("protected", "A device or a printer is using this driver.");
    static readonly Guard.Verdict DRV_IDLE = new("caution", "No device uses it now, but it may belong to something you plug in only now and then, such as a dock, a controller or a printer. Windows would then have to find the driver again.");

    sealed record Pkg(string Inf, string Original, string Provider, string Cls, DateTime? Date, Version Ver, string VerText);

    static async Task<object> Drivers(bool fresh)
    {
        lock (drvGate) if (!fresh && drvCache is { } c && DateTime.UtcNow - c.at < TimeSpan.FromMinutes(10)) return c.data;
        var text = await Ps.Exec(90000, "pnputil", "/enum-drivers");
        string devs = null;
        try { devs = await Ps.Exec(90000, "pnputil", "/enum-devices", "/drivers"); } catch { /* Windows before 2004: WMI alone */ }
        var data = await Task.Run(() =>
        {
            var pkgs = ParsePnp(text);
            var inUse = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var o in Wmi.All("SELECT InfName FROM Win32_PnPSignedDriver")) using (o) { var n = Wmi.S(o, "InfName"); if (n.Length > 0) inUse.Add(n); }
            if (devs != null) DevicesUsing(devs, inUse);
            var printers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // store folders the spooler's drivers came from
            foreach (var o in Wmi.All("SELECT InfPath FROM MSFT_PrinterDriver", @"root\StandardCimv2"))
                using (o) { var f = Wmi.S(o, "InfPath"); if (f.Length > 0 && Path.GetDirectoryName(f) is { } d) printers.Add(Path.TrimEndingDirectorySeparator(d)); }
            var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var repo = Path.Combine(win, @"System32\DriverStore\FileRepository");
            var groups = pkgs.GroupBy(p => (p.Original.ToLowerInvariant(), p.Provider.ToLowerInvariant(), p.Cls.ToLowerInvariant())).ToList();
            var rows = new List<(JsonObject row, string inf, string title, Guard.Verdict v)>();
            long reclaim = 0, total = 0;
            int old = 0;
            foreach (var g in groups)
                foreach (var p in g)
                {
                    var dir = StoreFolder(win, repo, p);
                    bool used = inUse.Contains(p.Inf) || (dir != null && printers.Contains(Path.TrimEndingDirectorySeparator(dir)));
                    bool newer = g.Any(o => o != p && (o.Ver > p.Ver || (o.Ver == p.Ver && o.Date > p.Date)));
                    var status = used ? "inuse" : newer ? "old" : "idle";
                    long size = dir == null ? 0 : FolderSize(dir);
                    total += size;
                    if (status == "old") { reclaim += size; old++; }
                    var v = status == "inuse" ? DRV_INUSE : status == "idle" ? DRV_IDLE : null;
                    var title = $"{p.Original} {p.VerText}";
                    var row = new JsonObject
                    {
                        ["inf"] = p.Inf, ["name"] = p.Original, ["provider"] = p.Provider, ["cls"] = p.Cls, ["ver"] = p.VerText,
                        ["date"] = p.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "", ["size"] = size, ["status"] = status,
                    };
                    rows.Add((Guard.Tag(row, v), p.Inf.ToLowerInvariant(), title, v));
                }
            lock (drvGate)
            {
                drvSeen.Clear();
                foreach (var r in rows) drvSeen[r.inf] = (r.title, r.v);
            }
            var list = new JsonArray();
            foreach (var r in rows) list.Add(r.row);
            return (object)new { list, reclaim, old, total, admin = App.IsAdmin };
        });
        lock (drvGate) drvCache = (DateTime.UtcNow, data);
        return data;
    }

    // pnputil /enum-devices /drivers lists every device, plugged in or not, with its own driver
    // ("Driver Name:"), the drivers that match it and their status ("... / Installed"), and the
    // extension drivers layered on it ("Extension Driver Names:", one or more, wrapped onto further lines).
    static void DevicesUsing(string text, HashSet<string> inUse)
    {
        string matching = null;
        bool extList = false;
        foreach (var line in text.Replace("\r", "").Split('\n'))
        {
            Match m;
            if ((m = Regex.Match(line, @"^Driver Name:\s+(\S+)")).Success) { inUse.Add(m.Groups[1].Value); extList = false; }
            else if ((m = Regex.Match(line, @"^Extension Driver Names:\s*(.*)$")).Success)
            {
                foreach (Match x in Regex.Matches(m.Groups[1].Value, @"[^\s,]+\.inf", RegexOptions.IgnoreCase)) inUse.Add(x.Value);
                extList = true;
            }
            else if (extList && (m = Regex.Match(line, @"^\s+([^\s,]+\.inf)\s*$", RegexOptions.IgnoreCase)).Success) inUse.Add(m.Groups[1].Value);
            else if ((m = Regex.Match(line, @"^\s+Driver Name:\s+(\S+)")).Success) { matching = m.Groups[1].Value; extList = false; }
            else if ((m = Regex.Match(line, @"^\s+Driver Status:\s+(.*)$")).Success)
            {
                if (matching != null && m.Groups[1].Value.Contains("Installed", StringComparison.OrdinalIgnoreCase)) inUse.Add(matching);
                extList = false;
            }
            else if (line.Length > 0 && !char.IsWhiteSpace(line[0])) extList = false;
        }
    }

    static List<Pkg> ParsePnp(string text)
    {
        var list = new List<Pkg>();
        foreach (var block in Regex.Split(text.Replace("\r", ""), @"\n\s*\n"))
        {
            var f = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in Regex.Matches(block, @"^([^:\n]+?):\s+(.*)$", RegexOptions.Multiline)) f[m.Groups[1].Value.Trim()] = m.Groups[2].Value.Trim();
            if (!f.TryGetValue("Published Name", out var inf) || !Regex.IsMatch(inf, @"^oem\d+\.inf$", RegexOptions.IgnoreCase)) continue;
            var dv = (f.GetValueOrDefault("Driver Version") ?? "").Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            DateTime? date = dv.Length > 0 && DateTime.TryParseExact(dv[0], "MM/dd/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
            var verText = dv.Length > 1 ? dv[1] : "";
            list.Add(new Pkg(inf.ToLowerInvariant(), f.GetValueOrDefault("Original Name") ?? inf, f.GetValueOrDefault("Provider Name") ?? "", f.GetValueOrDefault("Class Name") ?? "",
                date, Version.TryParse(verText, out var ver) ? ver : new Version(0, 0), verText));
        }
        return list;
    }

    // %windir%\INF\oemNN.inf is a copy of the package's INF, so the store folder holding the same file is the package's.
    static string StoreFolder(string win, string repo, Pkg p)
    {
        try
        {
            var oem = Path.Combine(win, "INF", p.Inf);
            if (!File.Exists(oem) || !Directory.Exists(repo)) return null;
            long len = new FileInfo(oem).Length;
            byte[] hash = null;
            foreach (var dir in Directory.EnumerateDirectories(repo, p.Original + "_*"))
            {
                var inf = Path.Combine(dir, p.Original);
                if (!File.Exists(inf) || new FileInfo(inf).Length != len) continue;
                hash ??= SHA256.HashData(File.ReadAllBytes(oem));
                if (SHA256.HashData(File.ReadAllBytes(inf)).AsSpan().SequenceEqual(hash)) return dir;
            }
        }
        catch { /* unreadable: size unknown */ }
        return null;
    }

    static long FolderSize(string dir)
    {
        try { return new DirectoryInfo(dir).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 }).Sum(f => f.Length); }
        catch { return 0; }
    }
}
