using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LegionHub.Core;
using LegionHub.Hw;
using Microsoft.Win32;

namespace LegionHub.Api;

// Power plans, the Windows power mode, brightness, timers, session keys, battery health and the
// Legion firmware switches (power.* and legion.* in src/handlers.js).
static class PowerApi
{
    static readonly Dictionary<string, Guid> Overlays = new()
    {
        ["efficiency"] = new("961cc777-2547-4f9d-8174-7d86181b8a7a"),
        ["balanced"] = Guid.Empty,
        ["performance"] = new("ded574b5-45a0-4f42-8737-46345c09c238"),
    };

    static readonly Dictionary<string, int[]> LegionSet = new()
    {
        ["SetSmartFanMode"] = new[] { 1, 2, 3 },
        ["SetODStatus"] = new[] { 0, 1 },
        ["SetWinKeyStatus"] = new[] { 0, 1 },
        ["SetTPStatus"] = new[] { 0, 1 },
    };

    static readonly Regex GuidRx = new("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$", RegexOptions.IgnoreCase);

    // Sub-group and setting of the two timers, for PowerRead/WriteAC/DCValueIndex.
    static readonly Guid SubVideo = new("7516b95f-f776-4464-8c53-06167f40cc99"), VideoIdle = new("3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e");
    static readonly Guid SubSleep = new("238c9fa8-0aad-41ed-83f4-97be242c8f20"), StandbyIdle = new("29f6c1db-86da-48c5-9fdb-f2b67b1f44da");

    [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr guid);
    [DllImport("powrprof.dll")] static extern uint PowerReadACValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, out uint value);
    [DllImport("powrprof.dll")] static extern uint PowerReadDCValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, out uint value);
    // Not in the SDK headers, but what Settings uses for its power mode slider.
    [DllImport("powrprof.dll")] static extern uint PowerSetActiveOverlayScheme(Guid overlay);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);

    static (DateTime at, JsonNode v)? healthCache;

    public static void Register()
    {
        Api.Sync("power.state", _ => new
        {
            plans = PowerPlans.List().Select(p => new { guid = p.Guid.ToString(), name = p.Name, active = p.Active }),
            overlay = Try(Overlay),
            brightness = Try(Brightness),
            screen = Try(() => Timeouts(SubVideo, VideoIdle)),
            sleep = Try(() => Timeouts(SubSleep, StandbyIdle)),
        });

        Api.Sync("power.overlay", _ => Overlay());

        Api.Sync("power.watch", _ => Watch());

        Api.Sync("power.setPlan", a =>
        {
            var g = a.Str("guid");
            if (g == null || !GuidRx.IsMatch(g)) throw new Bad("Invalid plan");
            PowerPlans.SetActive(Guid.Parse(g));
            return true;
        });

        Api.Sync("power.setOverlay", a =>
        {
            var mode = a.Str("mode");
            if (mode == null || !Overlays.TryGetValue(mode, out var g)) throw new Bad("Invalid mode");
            uint r = PowerSetActiveOverlayScheme(g);
            if (r != 0) throw new Bad($"Windows rejected the power mode (error {r})");
            return true;
        });

        Api.Sync("power.setBrightness", a =>
        {
            double v = Math.Round(a.Num("level"), MidpointRounding.AwayFromZero);
            if (!(v >= 0 && v <= 100)) throw new Bad("Invalid brightness");
            var m = Wmi.First("SELECT * FROM WmiMonitorBrightnessMethods", @"root\wmi") ?? throw new Bad("This display does not let apps set the brightness");
            var p = m.GetMethodParameters("WmiSetBrightness");
            p["Timeout"] = 1u;
            p["Brightness"] = (byte)v;
            m.InvokeMethod("WmiSetBrightness", p, null);
            return true;
        });

        Api.On("power.setTimeout", async a =>
        {
            var w = a.Str("what") switch { "screen" => "monitor-timeout", "sleep" => "standby-timeout", _ => throw new Bad("Invalid setting") };
            var source = a.Str("source");
            if (source is not ("ac" or "dc")) throw new Bad("Invalid source");
            double m = Math.Round(a.Num("minutes"), MidpointRounding.AwayFromZero);
            if (!(m >= 0 && m <= 600)) throw new Bad("Invalid minutes");
            await Ps.Exec("powercfg", "/change", $"{w}-{source}", ((int)m).ToString());
            return true;
        });

        Api.On("power.session", async a =>
        {
            var action = a.Str("action");
            if (action is not ("lock" or "sleep" or "hibernate" or "restart" or "shutdown" or "signout" or "screenoff")) throw new Bad("Invalid action");
            Guard.Enforce(Guard.SessionRisk(action), a.Ack, "This");
            switch (action)
            {
                case "lock": case "sleep": case "screenoff": await Actions.Session(action); break;
                case "hibernate": await Ps.Exec("shutdown.exe", "/h"); break;
                case "restart": await Ps.Exec("shutdown.exe", "/r", "/t", "0"); break;
                case "shutdown": await Ps.Exec("shutdown.exe", "/s", "/t", "0"); break;
                case "signout": await Ps.Exec("shutdown.exe", "/l"); break;
            }
            return true;
        });

        // The battery report is slow to make (about a second), and the figures change over weeks, not minutes.
        Api.On("power.batteryHealth", async _ =>
        {
            if (healthCache is var (at, v) && DateTime.UtcNow - at < TimeSpan.FromMinutes(10)) return v;
            var d = await Ps.Json("""
                $f = Join-Path $env:TEMP 'legionhub-battery.xml'
                powercfg /batteryreport /xml /output $f | Out-Null
                [xml]$x = Get-Content -LiteralPath $f -Raw
                $b = @($x.BatteryReport.Batteries.Battery)[0]
                @{ design = [int64]$b.DesignCapacity; full = [int64]$b.FullChargeCapacity; cycles = "$($b.CycleCount)"; chem = "$($b.Chemistry)"; maker = "$($b.Manufacturer)"; id = "$($b.Id)" }
                """);
            healthCache = (DateTime.UtcNow, d);
            return d;
        });

        Api.On("power.batteryReport", async _ =>
        {
            var f = Path.Combine(Path.GetTempPath(), "legionhub-battery-report.html");
            await Ps.Exec("powercfg", "/batteryreport", "/output", f);
            Process.Start(new ProcessStartInfo(f) { UseShellExecute = true })?.Dispose();
            return true;
        });

        // --------------------------------------------------- Lenovo Legion (admin only)
        Api.Sync("legion.status", _ =>
        {
            var s = Legion.Read();
            return new
            {
                lights = s.Lights.Select(l => new { id = l.Id, type = l.Type, iface = l.Iface, state = l.State, level = l.Level }),
                kbLight = s.KbLight, fanMode = s.FanMode, cpuTemp = s.CpuTemp, gpuTemp = s.GpuTemp, winKey = s.WinKey,
                touchpad = s.Touchpad, od = s.Od, igpu = s.Igpu, gsync = s.Gsync, fans = s.Fans,
            };
        });

        Api.Sync("legion.set", a =>
        {
            var method = a.Str("method");
            if (method == null || !LegionSet.TryGetValue(method, out var allowed)) throw new Bad("Unsupported setting");
            double v = a.Num("value");
            if (!allowed.Any(x => x == v)) throw new Bad("Unsupported value");
            Legion.Set(method, (uint)v);
            return true;
        });
    }

    static T Try<T>(Func<T> f) where T : class { try { return f(); } catch { return null; } }

    // ---- changes as they happen --------------------------------------------------------------------------------
    // power.watch: from then until the page engine closes, the page hears at once (lh.on) when the brightness keys,
    // Fn+Q or Settings change the screen brightness ('power.brightness' { level }), the Legion thermal mode
    // ('legion.fanMode' { mode }, numbered as GetSmartFanMode numbers it) or the Windows power mode ('power.overlay',
    // as power.overlay answers). A standard user hears all three; only the firmware's Get... readings need an administrator.
    // Nothing is polled: the monitor and Lenovo drivers raise the WMI events, and Windows calls back on a power mode change.
    static readonly object watchGate = new();
    static List<(string name, ManagementEventWatcher w)> watchers;
    static IntPtr modeHandle;
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void ModeChanged(int mode, IntPtr context);
    static readonly ModeChanged onMode = (_, _) => { try { Api.Send("power.overlay", Overlay()); } catch { /* registry unreadable */ } };   // kept alive here for Windows
    [DllImport("powrprof.dll")] static extern int PowerRegisterForEffectivePowerModeNotifications(uint version, ModeChanged callback, IntPtr context, out IntPtr handle);
    [DllImport("powrprof.dll")] static extern int PowerUnregisterFromEffectivePowerModeNotifications(IntPtr handle);

    static object Watch()
    {
        lock (watchGate)
        {
            if (watchers == null)
            {
                watchers = new();
                Listen("WmiMonitorBrightnessEvent", e => Api.Send("power.brightness", new { level = Convert.ToInt32(e["Brightness"], CultureInfo.InvariantCulture) }));
                Listen("LENOVO_GAMEZONE_SMART_FAN_MODE_EVENT", e => Api.Send("legion.fanMode", new { mode = Convert.ToInt32(e["mode"], CultureInfo.InvariantCulture) }));
                // version 2 also reports the game and mixed-reality modes; Windows calls back once straight away with the current mode
                try { if (PowerRegisterForEffectivePowerModeNotifications(2, onMode, IntPtr.Zero, out var h) == 0) modeHandle = h; }
                catch { /* Windows before 10 1809 */ }
            }
            return new
            {
                brightness = watchers.Any(x => x.name == "WmiMonitorBrightnessEvent"),
                fanMode = watchers.Any(x => x.name == "LENOVO_GAMEZONE_SMART_FAN_MODE_EVENT"),
                overlay = modeHandle != IntPtr.Zero,
            };
        }
    }

    static void Listen(string cls, Action<ManagementBaseObject> fn)
    {
        var w = new ManagementEventWatcher(new ManagementScope(@"root\wmi"), new WqlEventQuery("SELECT * FROM " + cls));
        w.EventArrived += (_, e) => { try { fn(e.NewEvent); } catch { /* a reading it cannot use */ } };
        try { w.Start(); watchers.Add((cls, w)); }
        catch { w.Dispose(); }   // no such event on this machine
    }

    // When the page engine closes (the window went to the tray), nobody is left to tell.
    public static void StopWatch()
    {
        lock (watchGate)
        {
            if (watchers == null) return;
            foreach (var (_, w) in watchers) { try { w.Stop(); } catch { /* already gone */ } w.Dispose(); }
            watchers = null;
            if (modeHandle != IntPtr.Zero) { PowerUnregisterFromEffectivePowerModeNotifications(modeHandle); modeHandle = IntPtr.Zero; }
        }
    }

    // The Windows 11 power mode, per power source, from where Settings keeps it.
    static object Overlay()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes");
        string Name(string value)
        {
            var g = (k?.GetValue(value) as string ?? "").Trim().ToLowerInvariant();
            return Overlays.FirstOrDefault(o => o.Value.ToString() == g).Key ?? "balanced";
        }
        return new { ac = Name("ActiveOverlayAcPowerScheme"), dc = Name("ActiveOverlayDcPowerScheme") };
    }

    static object Brightness()
    {
        var b = Wmi.First("SELECT CurrentBrightness FROM WmiMonitorBrightness", @"root\wmi");
        return b == null ? null : Wmi.I(b, "CurrentBrightness");
    }

    // Minutes for plugged in and on battery, in the active plan.
    static object Timeouts(Guid sub, Guid setting)
    {
        if (PowerGetActiveScheme(IntPtr.Zero, out var p) != 0) return null;
        var scheme = Marshal.PtrToStructure<Guid>(p);
        LocalFree(p);
        if (PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref sub, ref setting, out var ac) != 0) return null;
        if (PowerReadDCValueIndex(IntPtr.Zero, ref scheme, ref sub, ref setting, out var dc) != 0) return null;
        return new { ac = ac / 60.0, dc = dc / 60.0 };
    }
}
