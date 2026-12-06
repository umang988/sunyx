using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Sunyx.Api;

// Game overlay (overlay.* from src/overlay.js). The overlay itself is SunyxOverlay.exe, a separate
// small program built into this exe, so it keeps running while Sunyx is closed. This copies it to
// a fixed folder, starts and stops it, edits its settings and renders previews of it. The two share two
// files in %APPDATA%\SunyxOverlay:
//   config.ini  key=value settings; the overlay picks up any change to the file within half a second
//   status.ini  written by the running overlay: pid, admin (1/0), fps (ok / denied / error N), hotkey (ok / taken / none)
static class OverlayApi
{
    // SUNYX_OVERLAY_DIR keeps a test run away from the real files; the overlay reads it too.
    internal static readonly string TEST_DIR = Environment.GetEnvironmentVariable("SUNYX_OVERLAY_DIR") is { Length: > 0 } t ? t : null;
    internal static readonly string DIR = TEST_DIR ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SunyxOverlay");
    internal static readonly string HOME = TEST_DIR ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "SunyxOverlay");
    internal static readonly string EXE = Path.Combine(HOME, "SunyxOverlay.exe");
    static readonly string CONFIG = Path.Combine(DIR, "config.ini");
    static readonly string STATUS = Path.Combine(DIR, "status.ini");
    // The scheduled task and the Run entry that start it with Windows.
    internal const string TASK = "SunyxOverlay";
    const string RUN_KEY = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run";
    const string BUNDLED = "overlay/SunyxOverlay.exe";

    // ----------------------------------------------------------------- settings
    // The same keys, defaults and rules as Config in overlay/SunyxOverlay.cs.
    static readonly (string k, string v)[] DEFAULTS =
    [
        ("enabled", "1"), ("show", "auto"), ("corner", "tr"), ("layout", "v"), ("scale", "1"), ("opacity", "65"), ("hotkey", "Ctrl+Shift+F10"),
        ("fps", "1"), ("low", "1"), ("gpu", "1"), ("vram", "1"), ("power", "0"), ("cpu", "1"), ("ram", "1"), ("fans", "0"), ("clock", "0"), ("name", "1"),
    ];
    static readonly HashSet<string> FLAGS = ["enabled", "fps", "low", "gpu", "vram", "power", "cpu", "ram", "fans", "clock", "name"];
    static readonly Regex HOTKEY = new(@"^((ctrl|control|alt|shift|win)\+){0,4}(f([1-9]|1[0-9]|2[0-4])|[a-z0-9])$", RegexOptions.IgnoreCase);

    static bool Valid(string k, string v) => k switch
    {
        "show" => v is "auto" or "always",
        "corner" => v is "tl" or "tr" or "bl" or "br",
        "layout" => v is "v" or "h",
        "scale" => Regex.IsMatch(v, @"^\d(\.\d{1,2})?$") && double.Parse(v, System.Globalization.CultureInfo.InvariantCulture) is >= 0.5 and <= 3,
        "opacity" => Regex.IsMatch(v, @"^\d{1,3}$") && int.Parse(v) <= 100,
        "hotkey" => v == "none" || (v.Length <= 40 && HOTKEY.IsMatch(v)),
        _ => v is "0" or "1",
    };

    static Dictionary<string, string> ReadIni(string file)
    {
        var o = new Dictionary<string, string>();
        try
        {
            foreach (var line in File.ReadAllText(file, Encoding.UTF8).Split('\n'))
            {
                var l = line.TrimEnd('\r');
                int i = l.IndexOf('=');
                if (i > 0) o[l[..i].Trim().ToLowerInvariant()] = l[(i + 1)..].Trim();
            }
        }
        catch { /* not there yet */ }
        return o;
    }

    static Dictionary<string, string> ReadConfig()
    {
        var raw = ReadIni(CONFIG);
        var c = DEFAULTS.ToDictionary(d => d.k, d => d.v);
        foreach (var (k, _) in DEFAULTS) if (raw.TryGetValue(k, out var v) && Valid(k, v)) c[k] = v;
        return c;
    }

    // The page works with true/false and numbers; the file holds 1/0 and text.
    static JsonObject ForUi(Dictionary<string, string> c)
    {
        var o = new JsonObject();
        foreach (var (k, _) in DEFAULTS)
        {
            var v = c[k];
            o[k] = FLAGS.Contains(k) ? JsonValue.Create(v == "1")
                : k is "scale" or "opacity" ? JsonValue.Create(double.Parse(v, System.Globalization.CultureInfo.InvariantCulture))
                : JsonValue.Create(v);
        }
        return o;
    }

    static async Task WriteConfig(Dictionary<string, string> c)
    {
        Directory.CreateDirectory(DIR);
        var tmp = CONFIG + ".tmp";
        File.WriteAllText(tmp, string.Join("\r\n", DEFAULTS.Select(d => $"{d.k}={c[d.k]}")) + "\r\n", new UTF8Encoding(false));
        // Swapped in whole so the overlay never reads half a file. It may be reading the old one at this
        // very moment, which blocks the swap for a few milliseconds.
        for (int i = 0; ; i++)
        {
            try { File.Move(tmp, CONFIG, true); return; }
            catch when (i < 8) { await Task.Delay(40); }
        }
    }

    // ------------------------------------------------------------------ process
    // The running overlays, with the memory each uses (working set, in bytes).
    static List<(int pid, long mem)> Running()
    {
        var list = new List<(int, long)>();
        foreach (var p in Process.GetProcessesByName("SunyxOverlay"))
            using (p) { try { list.Add((p.Id, p.WorkingSet64)); } catch { /* exited */ } }
        return list;
    }

    static bool? hubAdmin;
    static bool HubAdmin => hubAdmin ??= Core.Admin.Check();

    static bool Bundled => typeof(OverlayApi).Assembly.GetManifestResourceInfo(BUNDLED) != null;

    static byte[] BundledBytes()
    {
        using var s = typeof(OverlayApi).Assembly.GetManifestResourceStream(BUNDLED);
        if (s == null) return null;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    // Copies the overlay out of Sunyx to its own folder. Returns true when that copy changed.
    internal static bool Install()
    {
        var src = BundledBytes() ?? throw new Bad(@"The overlay program is missing from this copy of Sunyx. Build it with overlay\build.cmd.");
        try
        {
            if (File.Exists(EXE) && new FileInfo(EXE).Length == src.Length && SHA256.HashData(File.ReadAllBytes(EXE)).AsSpan().SequenceEqual(SHA256.HashData(src))) return false;
        }
        catch { /* unreadable: replace it */ }
        Directory.CreateDirectory(HOME);
        foreach (var f in Directory.GetFiles(HOME, "SunyxOverlay.exe.old*"))
            try { File.Delete(f); } catch { /* still running */ }
        // A running copy keeps its file locked, but the file can still be moved out of the way.
        if (File.Exists(EXE)) File.Move(EXE, $"{EXE}.old-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");
        File.WriteAllBytes(EXE, src);
        return true;
    }

    static async Task<JsonObject> Status(bool full = false)
    {
        var list = Running();
        var st = ReadIni(STATUS);
        var me = list.FirstOrDefault(p => st.TryGetValue("pid", out var pid) && p.pid.ToString() == pid);
        bool mine = me.pid != 0;
        long mem = mine ? me.mem : list.Count > 0 ? list[0].mem : 0;
        var res = new JsonObject
        {
            ["available"] = Bundled,
            ["running"] = list.Count > 0,
            ["mem"] = mem > 0 ? mem : null,
            ["admin"] = mine ? st.GetValueOrDefault("admin") == "1" : null,
            ["fps"] = mine ? st.GetValueOrDefault("fps") : null,
            ["hotkey"] = mine ? st.GetValueOrDefault("hotkey") : null,
            ["hubAdmin"] = HubAdmin,
            ["config"] = ForUi(ReadConfig()),
        };
        if (full) res["autostart"] = await AutostartState();
        return res;
    }

    static async Task Stop()
    {
        if (File.Exists(EXE))
            try { await Ps.Exec(5000, EXE, "--quit"); } catch { /* not running */ }
        else
            try { await Bundle(async f => await Ps.Exec(5000, f, "--quit")); } catch { /* not running */ }
        for (int i = 0; i < 25; i++)
        {
            if (Running().Count == 0) return;
            await Task.Delay(150);
        }
        throw new Bad("The overlay did not close. Use Exit in its tray menu.");
    }

    // A copy of the bundled overlay in a temporary file, for the length of fn.
    static async Task<T> Bundle<T>(Func<string, Task<T>> fn)
    {
        var f = Path.Combine(Path.GetTempPath(), $"sunyx-overlay-{Environment.ProcessId}-{Guid.NewGuid():N}.exe");
        File.WriteAllBytes(f, BundledBytes() ?? throw new Bad("The overlay program is missing from this copy of Sunyx."));
        try { return await fn(f); }
        finally { try { File.Delete(f); } catch { /* still closing */ } }
    }

    // admin: start it elevated (one Windows prompt), which FPS needs unless Sunyx itself is elevated.
    static async Task<JsonObject> Start(bool admin, bool restart)
    {
        bool changed = Install();
        if (Running().Count > 0)
        {
            bool elevate = admin && ReadIni(STATUS).GetValueOrDefault("admin") != "1";
            if (!changed && !restart && !elevate) return await Status();
            await Stop();
        }
        var since = DateTime.UtcNow.AddSeconds(-1);
        if (admin)
        {
            try { await Ps.Run("Start-Process -FilePath $env:LH_EXE -Verb RunAs", new { exe = EXE }, 120000); }
            catch { throw new Bad("Elevation was cancelled"); }
        }
        else
        {
            // Started by an elevated Sunyx it is elevated too.
            Process.Start(new ProcessStartInfo(EXE) { UseShellExecute = true, WorkingDirectory = HOME })?.Dispose();
        }
        for (int i = 0; i < 40; i++)
        {
            await Task.Delay(100);
            try { if (File.GetLastWriteTimeUtc(STATUS) >= since) break; } catch { /* not written yet */ }
        }
        return await Status();
    }

    // ---------------------------------------------------------------- autostart
    // With administrator rights it is a scheduled task that starts the overlay elevated at sign-in, so
    // FPS works without a prompt. Without them it is a Run entry, which cannot elevate.
    static async Task<bool> Quiet(Task t) { try { await t; return true; } catch { return false; } }

    static async Task<string> AutostartState()
    {
        if (await Quiet(Ps.Exec(8000, "schtasks", "/query", "/tn", TASK))) return "admin";
        if (await Quiet(Ps.Exec(8000, "reg", "query", RUN_KEY, "/v", TASK))) return "normal";
        return "off";
    }

    static string XmlEsc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    internal static string TaskXml()
    {
        var user = XmlEsc($"{Environment.GetEnvironmentVariable("USERDOMAIN") ?? Environment.MachineName}\\{Environment.UserName}");
        // A task's defaults would keep it from starting on battery and stop it after three days.
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Description>Sunyx game overlay: FPS and temperatures over games. Set up from Sunyx.</Description></RegistrationInfo>
              <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{user}</UserId><Delay>PT5S</Delay></LogonTrigger></Triggers>
              <Principals><Principal id="Author"><UserId>{user}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>6</Priority>
              </Settings>
              <Actions Context="Author"><Exec><Command>{XmlEsc(EXE)}</Command></Exec></Actions>
            </Task>
            """.ReplaceLineEndings("\n");
    }

    static int previews;

    public static void Register()
    {
        Api.On("overlay.status", async a => await Status(a.Truthy("full")));
        Api.On("overlay.start", async a => await Start(a.Truthy("admin"), a.Truthy("restart")));
        Api.On("overlay.stop", async _ => { await Stop(); return await Status(); });

        Api.On("overlay.save", async a =>
        {
            var c = ReadConfig();
            foreach (var (k, v) in a.Raw)
            {
                if (!c.ContainsKey(k)) throw new Bad($"Unknown overlay setting: {k}");
                // String(v) as JavaScript writes it: booleans as 1/0 here, numbers without a trailing .0.
                string s = v is JsonValue jv && jv.TryGetValue(out bool b) ? (b ? "1" : "0")
                    : v is JsonValue nv && nv.TryGetValue(out double d) ? d.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                    : v is JsonValue sv && sv.TryGetValue(out string str) ? str
                    : v == null ? "null" : v.ToJsonString();
                if (!Valid(k, s)) throw new Bad($"That is not a valid value for {k}.");
                c[k] = s;
            }
            await WriteConfig(c);
            return ForUi(c);
        });

        // The overlay drawn by the overlay program itself, with sample figures. zoom: the screen's scaling.
        Api.On("overlay.preview", async a =>
        {
            double n = a.Num("zoom");
            double z = Math.Min(4, Math.Max(0.5, double.IsNaN(n) || n == 0 ? 1 : n));
            if (!Bundled) throw new Bad("The overlay program is missing from this copy of Sunyx.");
            var file = Path.Combine(Path.GetTempPath(), $"sunyx-overlay-preview-{Environment.ProcessId}-{Interlocked.Increment(ref previews)}.png");
            try
            {
                await Bundle(async exe => await Ps.Exec(15000, exe, "--snapshot", file, "--demo", "--zoom", z.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)));
                return "data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(file));
            }
            finally { try { File.Delete(file); } catch { /* not written */ } }
        });

        Api.On("overlay.autostart", async a =>
        {
            if (!a.Truthy("on"))
            {
                await Quiet(Ps.Exec("reg", "delete", RUN_KEY, "/v", TASK, "/f"));
                if (await Quiet(Ps.Exec("schtasks", "/query", "/tn", TASK))) await Ps.Exec("schtasks", "/delete", "/tn", TASK, "/f");   // needs administrator rights
                return await AutostartState();
            }
            Install();
            if (HubAdmin)
            {
                var file = Path.Combine(Path.GetTempPath(), $"sunyx-overlay-task-{Environment.ProcessId}.xml");
                File.WriteAllText(file, TaskXml(), new UnicodeEncoding(false, true));   // UTF-16 with its byte-order mark
                try { await Ps.Exec("schtasks", "/create", "/tn", TASK, "/xml", file, "/f"); }
                finally { File.Delete(file); }
                await Quiet(Ps.Exec("reg", "delete", RUN_KEY, "/v", TASK, "/f"));     // one way of starting is enough
            }
            else if (await AutostartState() == "off")
            {
                await Ps.Exec("reg", "add", RUN_KEY, "/v", TASK, "/t", "REG_SZ", "/d", $"\"{EXE}\"", "/f");
            }
            return await AutostartState();
        });
    }
}
