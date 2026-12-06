using System.Diagnostics;

namespace LegionHub.Api;

// The Tools page (tools.* in src/handlers.js): Windows' own tools and settings pages, and the
// maintenance commands, which open in a visible elevated console so the user sees them run.
static class ToolsApi
{
    static readonly Dictionary<string, string[]> TOOLS = new()
    {
        ["taskmgr"] = ["taskmgr"], ["devmgmt"] = ["devmgmt.msc"], ["diskmgmt"] = ["diskmgmt.msc"], ["services"] = ["services.msc"],
        ["eventvwr"] = ["eventvwr.msc"], ["control"] = ["control"], ["resmon"] = ["resmon"], ["msinfo"] = ["msinfo32"],
        ["msconfig"] = ["msconfig"], ["dxdiag"] = ["dxdiag"], ["reliability"] = ["perfmon", "/rel"], ["cleanmgr"] = ["cleanmgr"],
        ["programs"] = ["appwiz.cpl"], ["netconn"] = ["ncpa.cpl"], ["sysprops"] = ["sysdm.cpl"], ["tasksched"] = ["taskschd.msc"],
        ["regedit"] = ["regedit"], ["firewall"] = ["wf.msc"], ["mdsched"] = ["mdsched"],
        ["mouse"] = ["ms-settings:mousetouchpad"], ["lighting"] = ["ms-settings:personalization-lighting"], ["datausage"] = ["ms-settings:datausage"],
        ["update"] = ["ms-settings:windowsupdate"], ["security"] = ["windowsdefender:"], ["display"] = ["ms-settings:display"],
        ["sound"] = ["ms-settings:sound"], ["bluetooth"] = ["ms-settings:bluetooth"], ["storage"] = ["ms-settings:storagesense"],
        ["battery"] = ["ms-settings:batterysaver"], ["apps"] = ["ms-settings:appsfeatures"], ["privacy"] = ["ms-settings:privacy"],
        ["touchpad"] = ["ms-settings:devices-touchpad"], ["pointer"] = ["ms-settings:easeofaccess-mousepointer"], ["mouseprops"] = ["main.cpl"],
        ["kbaccess"] = ["ms-settings:easeofaccess-keyboard"], ["typing"] = ["ms-settings:typing"], ["language"] = ["ms-settings:regionlanguage"], ["osk"] = ["osk"],
        ["camera"] = ["ms-settings:camera"], ["usb"] = ["ms-settings:usb"],
        ["sysrestore"] = ["rstrui"], ["features"] = ["optionalfeatures"], ["credman"] = ["control", "/name", "Microsoft.CredentialManager"],
        ["envvars"] = ["rundll32", "sysdm.cpl,EditEnvironmentVariables"], ["classicsound"] = ["mmsys.cpl"], ["controllers"] = ["joy.cpl"], ["powercpl"] = ["powercfg.cpl"],
    };

    static readonly Dictionary<string, string> MAINT = new()
    {
        ["sfc"] = "sfc /scannow",
        ["dism"] = "DISM /Online /Cleanup-Image /RestoreHealth",
        ["chkdsk"] = "chkdsk C: /scan",
        ["optimize"] = "defrag C: /O /U",
        ["restorepoint"] = "Checkpoint-Computer -Description 'Sunyx restore point' -RestorePointType MODIFY_SETTINGS; Write-Host 'Restore point created.'",
        ["defender"] = "Write-Host 'Running Defender quick scan...'; Start-MpScan -ScanType QuickScan; Write-Host 'Scan finished.'; Get-MpThreatDetection | Select-Object -First 10",
        ["wingetall"] = "winget upgrade --all --include-unknown",
        ["componentclean"] = "DISM /Online /Cleanup-Image /StartComponentCleanup",
        // Added with the Tools page's Repair tab (renderer/tools.js). Reports open through explorer.exe,
        // which hands them to the desktop's own browser rather than one running as administrator.
        ["netreset"] = "ipconfig /flushdns; netsh winsock reset; netsh int ip reset; Write-Host ''; Write-Host 'Done. Restart the PC to finish resetting the network.'",
        ["wureset"] = """
            $d = Get-Date -Format yyyyMMdd-HHmmss
            Write-Host 'Stopping Windows Update...'
            Stop-Service wuauserv, bits, cryptsvc, usosvc -Force -ErrorAction SilentlyContinue
            Rename-Item "$env:SystemRoot\SoftwareDistribution" "SoftwareDistribution.old-$d" -ErrorAction Continue
            Rename-Item "$env:SystemRoot\System32\catroot2" "catroot2.old-$d" -ErrorAction Continue
            Start-Service cryptsvc, bits, wuauserv -ErrorAction Continue
            Write-Host ''; Write-Host 'Done. Open Windows Update and check for updates again.'
            """,
        ["timesync"] = "Start-Service w32time -ErrorAction SilentlyContinue; w32tm /resync /force; w32tm /query /status",
        ["sleepstudy"] = "$f = Join-Path $env:TEMP 'legionhub-sleep-study.html'; powercfg /sleepstudy /output $f; if (Test-Path $f) { explorer.exe $f }",
        ["energy"] = "$f = Join-Path $env:TEMP 'legionhub-energy-report.html'; Write-Host 'Watching how the PC uses power for 60 seconds. Leave it idle...'; powercfg /energy /output $f /duration 60; if (Test-Path $f) { explorer.exe $f }",
        ["wlanreport"] = "netsh wlan show wlanreport; $f = \"$env:ProgramData\\Microsoft\\Windows\\WlanReport\\wlan-report-latest.html\"; if (Test-Path $f) { explorer.exe $f }",
    };

    public static void Register()
    {
        Api.On("tools.open", async a =>
        {
            var id = a.Str("id");
            if (id == null || !TOOLS.TryGetValue(id, out var t)) throw new Bad("Unknown tool");
            if (t[0].Contains(':')) Open(t[0]);
            else await Ps.Exec("cmd.exe", ["/c", "start", "", .. t]);
            return true;
        });

        Api.On("tools.maintain", async a =>
        {
            var id = a.Str("id");
            if (id == null || !MAINT.TryGetValue(id, out var cmd)) throw new Bad("Unknown task");
            await Ps.Run("Start-Process powershell.exe -Verb RunAs -ArgumentList '-NoExit', '-NoProfile', '-Command', $env:LH_CMD", new { cmd });
            return true;
        });
    }

    // A link or settings page, opened by whatever Windows has registered for it.
    public static void Open(string uri) => Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();
}
