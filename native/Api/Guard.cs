using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LegionHub.Core;

namespace LegionHub.Api;

// What is sensitive, and how sensitive: src/guard.js, rule for rule. Every list the page shows is
// tagged from here, and every change is checked here again before it runs, so the page cannot be
// talked into something this file forbids.
//   protected  changing it can stop Windows from starting, signing in or staying up, or switches
//              its protection off: always refused
//   caution    allowed, but only once the user has read `why` and confirmed (ack)
static class Guard
{
    public sealed record Verdict(string Risk, string Why);

    const string P = "protected", C = "caution";
    static Verdict V(string risk, string why) => new(risk, why);
    static string Low(string s) => (s ?? "").ToLowerInvariant();
    static bool Inside(string f, string dir) => f == dir || f.StartsWith(dir + "\\", StringComparison.Ordinal);
    static string Env(string k, string dflt) => Low(Environment.GetEnvironmentVariable(k) ?? dflt).TrimEnd('\\');

    // rows of [risk, why, "name,name,..."] -> lowercased name -> verdict
    static Dictionary<string, Verdict> Table(params (string risk, string why, string names)[] rows)
    {
        var m = new Dictionary<string, Verdict>();
        foreach (var (risk, why, names) in rows) foreach (var n in names.Split(',')) m[Low(n)] = V(risk, why);
        return m;
    }

    static readonly string WIN = Env("SystemRoot", @"C:\Windows");
    static readonly string DRIVE = Env("SystemDrive", "C:");
    static readonly string DATA = Env("ProgramData", @"C:\ProgramData");
    static readonly string[] PROGRAMS = new[] { Env("ProgramFiles", @"C:\Program Files"), Env("ProgramFiles(x86)", @"C:\Program Files (x86)"), Env("ProgramW6432", @"C:\Program Files") }.Distinct().ToArray();

    // ------------------------------------------------------------------ processes
    // Names as Get-Process reports them (no .exe).
    static readonly Dictionary<string, Verdict> PROCS = Table(
        (P, "It is part of the Windows kernel. Ending it crashes the PC.", "system,idle,registry,secure system,memory compression,memcompression"),
        (P, "Windows stops with a blue screen the moment it ends, and unsaved work in every app is lost.", "smss,csrss,wininit,services,lsass,lsaiso,winlogon,fontdrvhost"),
        (P, "It hosts Windows services, and ending the wrong one restarts the PC. To stop a single service, use the Services page.", "svchost"),
        (P, "It is Microsoft Defender, which protects this PC from malware.", "msmpeng,mpdefendercoreservice,nissrv,securityhealthservice,sgrmbroker"),
        (C, "The taskbar, Start menu and desktop disappear and open folder windows close until Explorer is started again.", "explorer"),
        (C, "The screen goes black for a moment while Windows restarts it and redraws every window.", "dwm"),
        (C, "It is part of the Windows desktop. The Start menu, taskbar, typing or notifications can stop working until you sign out and back in.",
            "sihost,ctfmon,taskhostw,shellhost,startmenuexperiencehost,shellexperiencehost,textinputhost,searchhost,lockapp,runtimebroker,applicationframehost,userinit,logonui"),
        (C, "It installs Windows updates or apps. Ending it part-way can leave an update or an installation broken.", "trustedinstaller,tiworker,msiexec,mousocoreworker,wuauclt"));
    static readonly Verdict SERVICE_PROC = V(C, "It runs in the background as a service or driver host. Ending it can break the app or hardware that depends on it; stopping it from the Services page is cleaner.");
    static readonly string[] DEFENDER = new[] { DATA + @"\microsoft\windows defender" }.Concat(PROGRAMS.Select(d => d + @"\windows defender")).ToArray();

    // n name, p path of the executable (empty when Windows will not reveal it), s session id
    public static Verdict ProcRisk(string n, string p, int s)
    {
        string exe = Low(p);
        // A file outside the Windows folders that only borrows a system name gets no protection.
        if (PROCS.TryGetValue(Low(n), out var hit) && (exe.Length == 0 || Inside(exe, WIN) || DEFENDER.Any(d => Inside(exe, d)))) return hit;
        return s == 0 ? SERVICE_PROC : null;   // session 0 holds services, never the user's own apps
    }

    // ------------------------------------------------------------------- services
    static readonly Dictionary<string, Verdict> SVCS = Table(
        (P, "Windows cannot start, sign you in or keep running without it.",
            "RpcSs,RpcEptMapper,DcomLaunch,LSM,SamSs,BrokerInfrastructure,SystemEventsBroker,CoreMessagingRegistrar,Power,PlugPlay,ProfSvc,UserManager,gpsvc,StateRepository,EventLog,Schedule,Winmgmt,Appinfo,KeyIso"),
        (P, "It protects this PC. Without it Windows is open to malware and to attacks from the network.",
            "WinDefend,WdNisSvc,MDCoreSvc,Sense,SecurityHealthService,wscsvc,webthreatdefsvc,webthreatdefusersvc,mpssvc,BFE"),
        (C, "Networking depends on it. Wi-Fi, Ethernet or internet access can stop working.",
            "Dhcp,Dnscache,nsi,NlaSvc,netprofm,Wcmsvc,WlanSvc,Dot3Svc,LanmanWorkstation,iphlpsvc,Netman,WinHttpAutoProxySvc,RmSvc"),
        (C, "Sound depends on it. Speakers, headphones and microphones go silent.", "Audiosrv,AudioEndpointBuilder"),
        (C, "Windows Update and app installers depend on it. Updates and installations fail while it is off.",
            "wuauserv,UsoSvc,WaaSMedicSvc,BITS,DoSvc,TrustedInstaller,msiserver,CryptSvc,AppXSvc,ClipSVC,InstallService,LicenseManager,sppsvc"),
        (C, "Hardware depends on it: Bluetooth, printing, fingerprint sign-in, or new devices being recognised.",
            "bthserv,BTAGService,BthAvctpSvc,BluetoothUserService,DeviceAssociationService,DeviceInstall,DsmSvc,hidserv,Spooler,WbioSrvc,StorSvc,ShellHWDetection,WudfSvc,SensorService,SensrSvc,DisplayEnhancementService"),
        (C, "The Windows desktop depends on it: themes, fonts, typing, notifications, the clipboard or signing in to apps.",
            "Themes,FontCache,TextInputManagementService,TabletInputService,WpnService,WpnUserService,cbdhsvc,CDPSvc,CDPUserSvc,TokenBroker,UdkUserSvc,DispBrokerDesktopSvc,camsvc,EventSystem,SENS,TimeBrokerSvc,VaultSvc,NgcSvc,NgcCtnrSvc,W32Time"),
        (C, "System Restore and backups depend on it.", "VSS,swprv,SDRSVC"));
    static readonly Verdict DRIVER_SVC = V(C, "It belongs to a hardware driver or to Lenovo system software. The device it runs (graphics, sound, touchpad, hotkeys, fans) can stop working properly.");

    // name service name, exe its command line when known
    public static Verdict SvcRisk(string name, string exe)
    {
        // Per-user services carry a random suffix: cbdhsvc_5f2a1 is cbdhsvc.
        if (SVCS.TryGetValue(Regex.Replace(Low(name), "_[0-9a-f]{3,}$", ""), out var hit)) return hit;
        return Regex.IsMatch(exe ?? "", @"\\driverstore\\|\\system32\\drivers\\", RegexOptions.IgnoreCase)
            || Regex.IsMatch(name ?? "", "^(lenovo|legion|imcontroller|lits)", RegexOptions.IgnoreCase) ? DRIVER_SVC : null;
    }
    // Starting a service or setting it to start automatically only restores it.
    public static bool SvcWeakens(string action) => action != "start" && action != "Automatic";

    // ---------------------------------------------------------------------- files
    static readonly Verdict F_WIN = V(P, "It is a Windows system file. Deleting it can stop Windows or your apps from starting.");
    static readonly Verdict F_MEMORY = V(P, "Windows uses this file for virtual memory or hibernation. Its size is changed in Windows settings, not by deleting it.");
    static readonly Verdict F_VOLUME = V(P, "Windows keeps the Recycle Bin and restore points for this drive here.");
    static readonly Verdict F_BOOT = V(P, "Windows needs it to start and to repair itself.");
    static readonly Verdict F_INSTALLER = V(P, "It is the Windows Installer cache. Apps need these files to update, repair and uninstall.");
    static readonly Verdict F_HIVE = V(P, "The settings of a Windows account are stored in this file.");
    static readonly Verdict F_WINJUNK = V(C, "It is a Windows log, crash dump or temporary file. It is safe to remove, but it sits among system files, so check the path first.");
    static readonly Verdict F_APP = V(C, "It belongs to an installed app. Deleting it can break the app; uninstall the app from Apps instead.");
    static readonly Verdict F_UPGRADE = V(C, "It is left over from a Windows upgrade. Remove it with Disk Cleanup (\"Previous Windows installations\") instead of file by file.");
    static readonly Verdict F_APPDATA = V(C, "It is app data: settings, sign-ins or saved work of an installed app. Deleting it can reset the app or lose data.");
    static readonly Verdict F_VDISK = V(C, "It is a virtual disk. A whole virtual machine, WSL distribution or Docker environment is stored in this one file.");
    static readonly Verdict F_MAIL = V(C, "It is an Outlook mailbox file holding email, calendar and contacts.");

    // The path with junctions, links and 8.3 short names in its folders resolved, so a detour
    // through a link cannot hide where a file really lives. `cache` saves repeat lookups when many
    // files share a folder.
    public static string RealPath(string file, Dictionary<string, string> cache = null)
    {
        var abs = Path.GetFullPath(file);
        var dir = Path.GetDirectoryName(abs) ?? abs;
        cache ??= new();
        if (!cache.TryGetValue(dir, out var real))
        {
            real = dir;
            try { real = Native.FinalPath(dir) ?? dir; } catch { /* unreadable: judge the path as written */ }
            cache[dir] = real;
        }
        return Path.Combine(real, Path.GetFileName(abs));
    }

    static Verdict PlaceRisk(string f)
    {
        string Rel(string dir) => Inside(f, dir) ? f[(dir.Length + 1)..] : null;
        static bool Under(string r, params string[] dirs) => r != null && dirs.Any(d => Inside(r, d));
        if (Regex.IsMatch(f, @"^[a-z]:\\(pagefile|hiberfil|swapfile)\.sys$")) return F_MEMORY;
        if (Regex.IsMatch(f, @"^[a-z]:\\(\$recycle\.bin|system volume information)(\\|$)")) return F_VOLUME;
        if (Regex.IsMatch(f, @"^[a-z]:\\users\\[^\\]+\\(ntuser\.[^\\]*|appdata\\local\\microsoft\\windows\\usrclass\.dat[^\\]*)$")) return F_HIVE;
        var root = Rel(DRIVE);
        if (Under(root, "boot", "efi", "recovery", "$winreagent", "bootmgr", "bootnxt")) return F_BOOT;
        var win = Rel(WIN);
        if (win != null)
        {
            if (Under(win, "installer")) return F_INSTALLER;
            return Under(win, "temp", "logs", "minidump", "livekernelreports", "memory.dmp", @"softwaredistribution\download") ? F_WINJUNK : F_WIN;
        }
        foreach (var dir in PROGRAMS)
        {
            var r = Rel(dir);
            if (r != null) return Under(r, "windowsapps", "windows defender", "windows defender advanced threat protection", "windows security", "windows nt") ? F_WIN : F_APP;
        }
        var data = Rel(DATA);
        if (data != null)
        {
            if (Under(data, @"microsoft\windows\wer")) return F_WINJUNK;
            return Under(data, @"microsoft\windows", @"microsoft\windows defender", @"microsoft\crypto") ? F_WIN : F_APP;
        }
        if (Under(root, "windows.old", "$windows.~bt", "$windows.~ws")) return F_UPGRADE;
        if (Regex.IsMatch(f, @"^[a-z]:\\users\\[^\\]+\\appdata(\\|$)") && !f.Contains(@"\appdata\local\temp\")) return F_APPDATA;
        return null;
    }

    // Works for files and folders.
    public static Verdict FileRisk(string file, Dictionary<string, string> cache = null)
    {
        var f = Low(RealPath(file, cache)).TrimEnd('\\');
        var where = PlaceRisk(f);
        if (where?.Risk == P) return where;
        if (Regex.IsMatch(f, @"\.(vhdx?|avhdx?|vmdk|vdi|qcow2)$")) return F_VDISK;
        if (Regex.IsMatch(f, @"\.(pst|ost)$")) return F_MAIL;
        return where;
    }

    // ----------------------------------------------------------------------- apps
    static readonly Regex HW_MAKER = new(@"intel|advanced micro devices|\bamd\b|nvidia|realtek|qualcomm|mediatek|synaptics|\belan\b|goodix|lenovo|dolby|nahimic|killer");
    static readonly Regex HW_PART = new(@"driver|chipset|graphics|radeon|adrenalin|amd software|physx|audio|sound|bluetooth|wireless|wi-?fi|wlan|\blan\b|ethernet|network|serial io|management engine|storage|thunderbolt|\busb\b|touchpad|pointing|fingerprint|card reader|thermal|tuning|hotkey|energy|power|firmware|display|camera|sensor");
    static readonly Regex RUNTIME = new(@"visual c\+\+.*(redistributable|runtime)|\.net.*(runtime|framework)|windows desktop runtime|asp\.net core|directx|vulkan run ?time|openal|windows app runtime|xna framework|gameinput|^java(\(tm\))? \d+ update|java.*runtime");

    // name and pub as shown in the list; noRemove is the registry's own "cannot be removed" mark
    public static Verdict AppRisk(string name, string pub, bool noRemove)
    {
        var n = Low(name);
        if (n.Contains("webview2")) return V(P, "Windows and many apps draw parts of their windows with it. Removing it leaves them blank or unable to start.");
        if (Regex.IsMatch(n, @"rapid storage|\bvmd\b|(intel|amd)\W.*\braid\b")) return V(P, "It is the driver for the drive Windows starts from. Without it this PC may not boot.");
        if (noRemove) return V(P, "Windows marks it as not removable because other parts of the system rely on it.");
        if (RUNTIME.IsMatch(n)) return V(C, "It is a shared runtime. Other apps and games need it and will not start without it.");
        if (Regex.IsMatch(n, @"\bdrivers?\b") || (HW_MAKER.IsMatch(n + " " + Low(pub)) && HW_PART.IsMatch(n))) return V(C, "It is a hardware driver or its companion software. The device it runs can stop working until it is installed again.");
        if (Regex.IsMatch(n, "^microsoft edge( update)?$")) return V(C, "Windows itself opens help pages, sign-in windows and web links with it.");
        return null;
    }

    // -------------------------------------------------------------------- startup
    // Turning a startup entry off is always reversible, so nothing is locked here.
    public static Verdict StartupRisk(string name, string cmd)
    {
        var s = Low(name + " " + cmd);
        if (Regex.IsMatch(s, "securityhealth|windows defender|msascui")) return V(C, "It is the Windows Security icon and its alerts. Protection keeps running, but you stop seeing its warnings.");
        if (Regex.IsMatch(s, @"\\driverstore\\|rtkaud|realtek|rthdv|nahimic|dolby|maxxaudio|synaptics|syntp|etdctrl|\belan|touchpad|hotkey|fnkey")) return V(C, "It is a helper for built-in hardware. Sound enhancements, touchpad gestures or the Fn hotkeys may stop working after the next sign-in.");
        return null;
    }

    // ------------------------------------------------------- clean-up and session
    static readonly Dictionary<string, Verdict> JUNK = new()
    {
        ["recycle"] = V(C, "Everything in the Recycle Bin is deleted for good and cannot be restored."),
        ["wuCache"] = V(C, "Updates that are downloaded but not installed yet have to be downloaded again. Do not clean this while an update is installing."),
    };
    public static Verdict JunkRisk(string id) => JUNK.GetValueOrDefault(id);
    static readonly Verdict CLOSES_APPS = V(C, "Every open app is closed. Anything you have not saved is lost.");
    public static Verdict SessionRisk(string action) => action is "signout" or "restart" or "shutdown" ? CLOSES_APPS : null;

    // ---------------------------------------------------------------- enforcement
    // Refuses protected things outright, and sensitive ones the user has not confirmed.
    public static void Enforce(Verdict v, bool ack, string what)
    {
        if (v == null) return;
        if (v.Risk == P) throw new Bad($"{what} is protected and cannot be changed here. {v.Why}");
        if (!ack) throw new Bad($"{what} needs your confirmation first. {v.Why}");
    }

    // A row for the page with its verdict (risk, why) added.
    public static JsonObject Tag(JsonObject row, Verdict v)
    {
        if (v != null) { row["risk"] = v.Risk; row["why"] = v.Why; }
        return row;
    }
}
