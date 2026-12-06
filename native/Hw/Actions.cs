using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using LegionHub.Core;

namespace LegionHub.Hw;

// Things the user starts from buttons: Windows tools, maintenance consoles and session actions.
static class Actions
{
    // Same ids as the web version (src/handlers.js TOOLS). Opened through the shell, so .msc,
    // .cpl and ms-settings: links all work without a cmd window.
    static readonly Dictionary<string, string[]> Tools = new()
    {
        ["taskmgr"] = new[] { "taskmgr" }, ["devmgmt"] = new[] { "devmgmt.msc" }, ["diskmgmt"] = new[] { "diskmgmt.msc" }, ["services"] = new[] { "services.msc" },
        ["eventvwr"] = new[] { "eventvwr.msc" }, ["control"] = new[] { "control" }, ["resmon"] = new[] { "resmon" }, ["msinfo"] = new[] { "msinfo32" },
        ["msconfig"] = new[] { "msconfig" }, ["dxdiag"] = new[] { "dxdiag" }, ["reliability"] = new[] { "perfmon", "/rel" }, ["cleanmgr"] = new[] { "cleanmgr" },
        ["programs"] = new[] { "appwiz.cpl" }, ["netconn"] = new[] { "ncpa.cpl" }, ["sysprops"] = new[] { "sysdm.cpl" }, ["tasksched"] = new[] { "taskschd.msc" },
        ["regedit"] = new[] { "regedit" }, ["firewall"] = new[] { "wf.msc" }, ["mdsched"] = new[] { "mdsched" },
        ["mouse"] = new[] { "ms-settings:mousetouchpad" }, ["lighting"] = new[] { "ms-settings:personalization-lighting" }, ["datausage"] = new[] { "ms-settings:datausage" },
        ["update"] = new[] { "ms-settings:windowsupdate" }, ["security"] = new[] { "windowsdefender:" }, ["display"] = new[] { "ms-settings:display" },
        ["sound"] = new[] { "ms-settings:sound" }, ["bluetooth"] = new[] { "ms-settings:bluetooth" }, ["storage"] = new[] { "ms-settings:storagesense" },
        ["battery"] = new[] { "ms-settings:batterysaver" }, ["apps"] = new[] { "ms-settings:appsfeatures" }, ["privacy"] = new[] { "ms-settings:privacy" },
        ["touchpad"] = new[] { "ms-settings:devices-touchpad" }, ["pointer"] = new[] { "ms-settings:easeofaccess-mousepointer" }, ["mouseprops"] = new[] { "main.cpl" },
        ["kbaccess"] = new[] { "ms-settings:easeofaccess-keyboard" }, ["typing"] = new[] { "ms-settings:typing" }, ["language"] = new[] { "ms-settings:regionlanguage" }, ["osk"] = new[] { "osk" },
        ["camera"] = new[] { "ms-settings:camera" }, ["usb"] = new[] { "ms-settings:usb" },
    };

    // Maintenance runs in a visible administrator console so the user can watch it.
    static readonly Dictionary<string, string> Maint = new()
    {
        ["sfc"] = "sfc /scannow",
        ["dism"] = "DISM /Online /Cleanup-Image /RestoreHealth",
        ["chkdsk"] = "chkdsk C: /scan",
        ["optimize"] = "defrag C: /O /U",
        ["restorepoint"] = "Checkpoint-Computer -Description 'Sunyx restore point' -RestorePointType MODIFY_SETTINGS; Write-Host 'Restore point created.'",
        ["defender"] = "Write-Host 'Running Defender quick scan...'; Start-MpScan -ScanType QuickScan; Write-Host 'Scan finished.'; Get-MpThreatDetection | Select-Object -First 10",
        ["wingetall"] = "winget upgrade --all --include-unknown",
        ["componentclean"] = "DISM /Online /Cleanup-Image /StartComponentCleanup",
    };

    public static Task OpenTool(string id) => Task.Run(() =>
    {
        if (!Tools.TryGetValue(id, out var t)) throw new ArgumentException("Unknown tool");
        Process.Start(new ProcessStartInfo(t[0]) { UseShellExecute = true, Arguments = string.Join(' ', t.Skip(1)) })?.Dispose();
    });

    public static Task Maintain(string id) => Task.Run(() =>
    {
        if (!Maint.TryGetValue(id, out var cmd)) throw new ArgumentException("Unknown task");
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(cmd));
        try
        {
            Process.Start(new ProcessStartInfo("powershell.exe", $"-NoExit -NoProfile -EncodedCommand {encoded}") { UseShellExecute = true, Verb = "runas" })?.Dispose();
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { throw new InvalidOperationException("Elevation was cancelled"); }
    });

    // lock, screen off and sleep. Sign out, restart and shut down close every app, so they come with
    // the Power page together with the confirmation they need (Guard).
    public static Task Session(string action) => Task.Run(() =>
    {
        switch (action)
        {
            case "lock":
                if (!Native.LockWorkStation()) throw new Win32Exception(Marshal.GetLastWin32Error());
                break;
            case "screenoff":
                Native.PostMessage((IntPtr)0xffff, 0x0112, (IntPtr)0xF170, (IntPtr)2);   // broadcast WM_SYSCOMMAND SC_MONITORPOWER off
                break;
            case "sleep":
                if (!Native.SetSuspendState(false, false, false)) throw new Win32Exception(Marshal.GetLastWin32Error());
                break;
            default:
                throw new ArgumentException("Invalid action");
        }
    });
}

// Windows power plans, through powrprof (the web version parsed "powercfg /list").
static class PowerPlans
{
    public sealed record Plan(Guid Guid, string Name, bool Active);

    [DllImport("powrprof.dll")] static extern uint PowerEnumerate(IntPtr root, IntPtr scheme, IntPtr sub, uint access, uint index, ref Guid buffer, ref uint size);
    [DllImport("powrprof.dll")] static extern uint PowerReadFriendlyName(IntPtr root, ref Guid scheme, IntPtr sub, IntPtr setting, IntPtr buffer, ref uint size);
    [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr guid);
    [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr root, ref Guid guid);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);

    public static List<Plan> List()
    {
        var active = Guid.Empty;
        if (PowerGetActiveScheme(IntPtr.Zero, out var p) == 0) { active = Marshal.PtrToStructure<Guid>(p); LocalFree(p); }
        var list = new List<Plan>();
        for (uint i = 0; i < 64; i++)
        {
            var g = Guid.Empty;
            uint size = 16;
            if (PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16 /* ACCESS_SCHEME */, i, ref g, ref size) != 0) break;
            list.Add(new Plan(g, Name(g), g == active));
        }
        return list;
    }

    static string Name(Guid g)
    {
        uint size = 0;
        PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref size);
        if (size == 0) return g.ToString();
        var buf = Marshal.AllocHGlobal((int)size);
        try { return PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, buf, ref size) == 0 ? Marshal.PtrToStringUni(buf) : g.ToString(); }
        finally { Marshal.FreeHGlobal(buf); }
    }

    public static void SetActive(Guid g)
    {
        uint r = PowerSetActiveScheme(IntPtr.Zero, ref g);
        if (r != 0) throw new Win32Exception((int)r);
    }
}
