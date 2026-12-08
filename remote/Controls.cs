using System.Diagnostics;
using System.Text.Json.Nodes;
using Microsoft.Win32;
using Sunyx.Hw;

namespace Sunyx.Remote;

// What the phone's controls can do. A short fixed list: nothing here ends processes, changes services,
// deletes files or reads the clipboard or passwords. A test copy (--console) reads for real but changes nothing.
//   stats                          live readings
//   state                          thermal mode, power mode, brightness
//   fanMode { mode: 1|2|3 }        Legion thermal mode: quiet, balanced, performance (the Fn+Q modes)
//   powerMode { mode }             Windows power mode: efficiency, balanced, performance
//   brightness { level: 0..100 }
//   media { key }                  VolumeUp, VolumeDown, VolumeMute, MediaPlay, MediaNext, MediaPrev
//   power { action, sure }         lock, screenoff, sleep, hibernate, restart, shutdown, signout (the last four need sure)
static class Controls
{
    static readonly Dictionary<string, Guid> Overlays = new()
    {
        ["efficiency"] = new("961cc777-2547-4f9d-8174-7d86181b8a7a"),
        ["balanced"] = Guid.Empty,
        ["performance"] = new("ded574b5-45a0-4f42-8737-46345c09c238"),
    };
    static readonly string[] MediaKeys = { "VolumeUp", "VolumeDown", "VolumeMute", "MediaPlay", "MediaNext", "MediaPrev" };

    public static async Task<JsonNode> Call(string name, JsonObject a, Session s)
    {
        switch (name)
        {
            case "stats": return await Task.Run(Stats);
            case "state": return await Task.Run(State);
            case "fanMode":
            {
                int mode = Int(a, "mode");
                if (mode is not (1 or 2 or 3)) throw new UserError("Unknown thermal mode");
                if (Did($"thermal mode {mode}")) return true;
                await Task.Run(() => Legion.Set("SetSmartFanMode", (uint)mode));
                return true;
            }
            case "powerMode":
            {
                var mode = a["mode"]?.ToString();
                if (mode == null || !Overlays.TryGetValue(mode, out var g)) throw new UserError("Unknown power mode");
                if (Did($"power mode {mode}")) return true;
                uint r = W.PowerSetActiveOverlayScheme(g);
                if (r != 0) throw new UserError($"Windows refused the power mode (error {r})");
                return true;
            }
            case "brightness":
            {
                int level = Int(a, "level");
                if (level is < 0 or > 100) throw new UserError("Brightness is 0 to 100");
                if (Did($"brightness {level}")) return true;
                await Task.Run(() =>
                {
                    var m = Wmi.First("SELECT * FROM WmiMonitorBrightnessMethods", @"root\wmi") ?? throw new UserError("This display does not let apps set the brightness");
                    var p = m.GetMethodParameters("WmiSetBrightness");
                    p["Timeout"] = 1u;
                    p["Brightness"] = (byte)level;
                    m.InvokeMethod("WmiSetBrightness", p, null);
                });
                return true;
            }
            case "media":
            {
                var key = a["key"]?.ToString();
                if (!MediaKeys.Contains(key)) throw new UserError("Unknown key");
                await Desk.Press(key);
                return true;
            }
            case "power": return await Power(a["action"]?.ToString(), a["sure"]?.GetValueKind() == System.Text.Json.JsonValueKind.True, s);
            default: throw new UserError($"Unknown call: {name}");
        }
    }

    static int Int(JsonObject a, string k)
    {
        try { return (int)Math.Round(a[k]?.GetValue<double>() ?? double.NaN); }
        catch { return int.MinValue; }
    }

    // A test copy only logs what it would have done.
    static bool Did(string what)
    {
        if (!Agent.Test) return false;
        Log.Write("test: would set " + what);
        return true;
    }

    static async Task<JsonNode> Power(string action, bool sure, Session s)
    {
        if (action is not ("lock" or "screenoff" or "sleep" or "hibernate" or "restart" or "shutdown" or "signout")) throw new UserError("Unknown action");
        if (action is "hibernate" or "restart" or "shutdown" or "signout" && !sure) throw new UserError("Confirm this first: it closes every app.");
        Log.Write($"{s.Device?.Name}: {action}{(Agent.Test ? " (test: not done)" : "")}");
        if (Agent.Test) return true;
        uint session = (uint)Process.GetCurrentProcess().SessionId;
        switch (action)
        {
            case "lock":
                if (!await Desk.Lock()) W.WTSDisconnectSession(IntPtr.Zero, session, false);   // shows the sign-in screen too
                return true;
            case "screenoff":
                await Desk.ScreenOff();
                return true;
        }
        // The rest take the laptop away: answer first, then do it.
        _ = Task.Run(async () =>
        {
            await Task.Delay(500);
            try
            {
                W.EnablePrivilege("SeShutdownPrivilege");
                switch (action)
                {
                    case "sleep": W.SetSuspendState(false, false, false); break;
                    case "hibernate": W.SetSuspendState(true, false, false); break;
                    case "restart": Run("shutdown.exe", "/r", "/t", "0"); break;
                    case "shutdown": Run("shutdown.exe", "/s", "/t", "0"); break;   // a full shut down (not hybrid), so wake-on-LAN can start it again
                    case "signout": W.WTSLogoffSession(IntPtr.Zero, session, false); break;
                }
            }
            catch (Exception e) { Log.Write($"{action}: {e.Message}"); }
        });
        return true;
    }

    static void Run(string file, params string[] args)
    {
        var psi = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var x in args) psi.ArgumentList.Add(x);
        Process.Start(psi)?.Dispose();
    }

    // ---- readings, shared by every phone for a second and a half
    static readonly object statsGate = new();
    static (long at, JsonObject v) statsCache;

    static JsonNode Stats()
    {
        lock (statsGate)
        {
            if (statsCache.v != null && Environment.TickCount64 - statsCache.at < 1500) return statsCache.v.DeepClone();
            var o = new JsonObject();
            try
            {
                var l = Usage.Live();
                o["cpu"] = Math.Round(l.Cpu, 3);
                o["memTotal"] = l.MemTotal; o["memFree"] = l.MemFree; o["uptime"] = Math.Round(l.Uptime);
            }
            catch (Exception e) { Log.Write("live: " + e.Message); }
            try
            {
                var q = Legion.Quick();
                o["cpuTemp"] = q.CpuTemp; o["gpuTemp"] = q.GpuTemp; o["fanMode"] = q.FanMode;
                o["fans"] = new JsonArray(q.Fans.Select(x => (JsonNode)x).ToArray());
            }
            catch { /* not a Legion, or not allowed (a test copy without administrator rights) */ }
            try
            {
                var g = Gpu.Read();
                o["gpu"] = new JsonObject { ["name"] = g.Name, ["util"] = g.Util, ["temp"] = g.Temp, ["power"] = g.Power is double p ? Math.Round(p, 1) : null };
            }
            catch { /* no NVIDIA GPU, or it is asleep */ }
            try
            {
                var r = Usage.Slow();
                if (r.HasBattery) o["battery"] = new JsonObject { ["pct"] = r.Pct, ["ac"] = r.Ac, ["charge"] = r.Charge, ["discharge"] = r.Discharge };
            }
            catch { /* no battery reading */ }
            o["desk"] = Desk.Name;
            o["user"] = W.SessionUser((uint)Process.GetCurrentProcess().SessionId);
            statsCache = (Environment.TickCount64, o);
            return o.DeepClone();
        }
    }

    static JsonNode State()
    {
        var o = new JsonObject();
        try { o["fanMode"] = Legion.Quick().FanMode; } catch { }
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes");
            string Mode(string value)
            {
                var g = (k?.GetValue(value) as string ?? "").Trim().ToLowerInvariant();
                return Overlays.FirstOrDefault(x => x.Value.ToString() == g).Key ?? "balanced";
            }
            o["powerMode"] = new JsonObject { ["ac"] = Mode("ActiveOverlayAcPowerScheme"), ["dc"] = Mode("ActiveOverlayDcPowerScheme") };
        }
        catch { }
        try
        {
            var b = Wmi.First("SELECT CurrentBrightness FROM WmiMonitorBrightness", @"root\wmi");
            if (b != null) o["brightness"] = Wmi.I(b, "CurrentBrightness");
        }
        catch { }
        try { o["onBattery"] = Core.Native.GetSystemPowerStatus(out var ps) && ps.ACLineStatus == 0; } catch { }
        return o;
    }
}
