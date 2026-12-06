using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace LegionHub.Api;

// Privacy and Windows tweaks (tune.tweaks, tune.setTweak): switches for settings Windows hides in
// the registry or has no switch for at all. Each is either a set of registry values, written when
// it is turned on and put back to Windows' own default when it is turned off, or a small action
// of its own (a service, the hibernation file). Only the tweaks listed here can be changed.
static partial class TuneApi
{
    // A registry value: `on` when the tweak is on, `off` to restore Windows' default (null deletes the value).
    sealed record Val(bool User, string Key, string Name, object On, object Off);
    // group  ads, tracking, explorer, system
    // after  what makes the change show: "explorer" (once File Explorer restarts), "signout", or null for at once
    // why    turning it on takes something away: a caution, confirmed before it is applied
    sealed record Tweak(string Id, string Group, string Title, string What, bool Admin, string After, string Why, Func<bool?> Read, Func<bool, Task> Apply);

    const string CDM = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    const string ADV = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    const string CLASSIC_MENU = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";
    static Val U(string key, string name, object on, object off) => new(true, key, name, on, off);
    static Val M(string key, string name, object on, object off) => new(false, key, name, on, off);

    // A tweak made of registry values. It needs administrator rights when it writes machine-wide
    // values or policies (HKCU\Software\Policies is read-only to standard users).
    static Tweak Reg(string id, string group, string title, string what, string after, params Val[] vals) => RegWhy(id, group, title, what, after, null, vals);
    static Tweak RegWhy(string id, string group, string title, string what, string after, string why, params Val[] vals) =>
        new(id, group, title, what, vals.Any(v => !v.User || v.Key.StartsWith(@"Software\Policies\", StringComparison.OrdinalIgnoreCase)), after, why,
            () => vals.All(IsOn), on => { foreach (var v in vals) Put(v, on ? v.On : v.Off); return Task.CompletedTask; });

    static readonly Tweak[] TWEAKS =
    {
        // ---- ads and suggestions
        Reg("startAds", "ads", "No ads or app suggestions in Start", "Start stops recommending apps from the Store, tips and websites.", null,
            U(CDM, "SubscribedContent-338388Enabled", 0, 1), U(CDM, "SystemPaneSuggestionsEnabled", 0, 1), U(ADV, "Start_IrisRecommendations", 0, 1)),
        Reg("lockAds", "ads", "No tips or ads on the lock screen", "The lock screen shows only your picture, without fun facts and offers.", null,
            U(CDM, "RotatingLockScreenOverlayEnabled", 0, 1), U(CDM, "SubscribedContent-338387Enabled", 0, 1)),
        Reg("tipsNotif", "ads", "No tips and suggestions notifications", "Windows stops sending notifications with tips about itself.", null,
            U(CDM, "SubscribedContent-338389Enabled", 0, 1), U(CDM, "SoftLandingEnabled", 0, 1)),
        Reg("settingsAds", "ads", "No suggested content in Settings", "The Settings app stops showing offers and suggestions.", null,
            U(CDM, "SubscribedContent-338393Enabled", 0, 1), U(CDM, "SubscribedContent-353694Enabled", 0, 1), U(CDM, "SubscribedContent-353696Enabled", 0, 1)),
        Reg("welcome", "ads", "No “finish setting up” screens", "No full-screen offers for Microsoft 365, OneDrive or Game Pass after updates.", null,
            U(CDM, "SubscribedContent-310093Enabled", 0, 1), U(@"Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0, 1)),
        Reg("autoApps", "ads", "Windows installs no apps by itself", "Stops promoted apps and games appearing in Start without being asked for.", null,
            U(CDM, "SilentInstalledAppsEnabled", 0, 1), U(CDM, "OemPreInstalledAppsEnabled", 0, 1), U(CDM, "PreInstalledAppsEnabled", 0, 1)),
        Reg("explorerAds", "ads", "No OneDrive offers in File Explorer", "File Explorer stops showing banners for OneDrive and Microsoft 365.", "explorer",
            U(ADV, "ShowSyncProviderNotifications", 0, 1)),
        Reg("accountAds", "ads", "No account reminders in Start", "Start stops nudging you to back up or sign in with a Microsoft account.", null,
            U(ADV, "Start_AccountNotifications", 0, 1)),
        Reg("webSearch", "ads", "Search only this PC", "Search in Start finds your apps, files and settings without Bing web results.", "explorer",
            U(@"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1, null), U(@"Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 0, null)),
        Reg("widgets", "ads", "Turn off Widgets", "Removes the news and weather board, and its button, from the taskbar.", "explorer",
            M(@"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0, null)),

        // ---- tracking and data
        Reg("adId", "tracking", "No advertising ID", "Apps cannot use an ID that links your activity across them to show personal ads.", null,
            U(@"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, 1)),
        Reg("tailored", "tracking", "No tailored experiences", "Microsoft does not use your diagnostic data to pick tips and offers for you.", null,
            U(@"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, 1)),
        Reg("feedback", "tracking", "Never ask for feedback", "Windows stops popping up surveys about itself.", null,
            U(@"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0, null)),
        Reg("typing", "tracking", "Keep typing and handwriting private", "What you type and write is not sent to Microsoft to improve recognition.", null,
            U(@"Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 1, 0), U(@"Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 1, 0),
            U(@"Software\Microsoft\InputPersonalization\TrainedDataStore", "HarvestContacts", 0, 1), U(@"Software\Microsoft\Personalization\Settings", "AcceptedPrivacyPolicy", 0, 1),
            U(@"Software\Microsoft\Input\TIPC", "Enabled", 0, 1)),
        Reg("activity", "tracking", "No activity history", "Windows does not keep or upload a record of the apps and files you use.", null,
            M(@"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", 0, null), M(@"SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities", 0, null)),
        Reg("telemetry", "tracking", "Send only required diagnostic data", "Locks diagnostic data at the minimum Windows needs to stay secure and up to date.", null,
            M(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 1, null)),
        new("diagTrack", "tracking", "Stop the telemetry service", "Connected User Experiences and Telemetry, the service that sends diagnostic data to Microsoft, stays off.", true, null, null,
            () => { using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\DiagTrack"); return k == null ? null : k.GetValue("Start") is int s && s == 4; },
            async on => await Ps.Run(on ? "Stop-Service -Name DiagTrack -Force -ErrorAction SilentlyContinue; Set-Service -Name DiagTrack -StartupType Disabled"
                                        : "Set-Service -Name DiagTrack -StartupType Automatic; Start-Service -Name DiagTrack")),

        // ---- File Explorer and taskbar
        new("classicMenu", "explorer", "Full right-click menu", "Every option at once, without “Show more options”, as in Windows 10.", false, "explorer", null,
            () => { using var k = Registry.CurrentUser.OpenSubKey(CLASSIC_MENU + @"\InprocServer32"); return k != null && k.GetValue("") is string s && s.Length == 0; },
            on =>
            {
                if (on) { using var k = Registry.CurrentUser.CreateSubKey(CLASSIC_MENU + @"\InprocServer32", true); k.SetValue("", "", RegistryValueKind.String); }
                else Registry.CurrentUser.DeleteSubKeyTree(CLASSIC_MENU, false);
                return Task.CompletedTask;
            }),
        Reg("fileExt", "explorer", "Show file extensions", "See .exe, .pdf or .jpg after every file name, so a disguised file stands out.", null, U(ADV, "HideFileExt", 0, 1)),
        Reg("hidden", "explorer", "Show hidden files", "Hidden files and folders, such as AppData, show in File Explorer, a little faded.", null, U(ADV, "Hidden", 1, 2)),
        Reg("thisPC", "explorer", "Open File Explorer to This PC", "It opens on your drives instead of Home and recent files.", null, U(ADV, "LaunchTo", 1, null)),
        Reg("compact", "explorer", "Compact File Explorer", "Tighter rows, so more files fit on screen.", null, U(ADV, "UseCompactMode", 1, 0)),
        Reg("taskbarLeft", "explorer", "Taskbar icons on the left", "Start and your apps line up on the left, as in Windows 10.", null, U(ADV, "TaskbarAl", 0, null)),
        Reg("endTask", "explorer", "“End task” on the taskbar", "Right-click an app on the taskbar to close it at once when it hangs.", null,
            U(ADV + @"\TaskbarDeveloperSettings", "TaskbarEndTask", 1, null)),
        Reg("seconds", "explorer", "Seconds on the taskbar clock", "The clock shows seconds. Uses slightly more power.", "explorer", U(ADV, "ShowSecondsInSystemClock", 1, 0)),

        // ---- system, updates and games
        RegWhy("wuDrivers", "system", "Keep Windows Update away from drivers", "Windows Update stops replacing drivers you installed yourself, such as the NVIDIA one.", null,
            "Drivers then update only when you install them, with the NVIDIA app or Lenovo Vantage, so fixes Windows Update would bring are missed.",
            M(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "ExcludeWUDriversInQualityUpdate", 1, null)),
        Reg("noAutoReboot", "system", "No automatic restarts while you are signed in", "Updates wait for you to restart, so a render or download left running overnight is not cut off.", null,
            M(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoRebootWithLoggedOnUsers", 1, null)),
        Reg("fastStartup", "system", "Turn off Fast Startup", "Shutting down really shuts down, so drivers and updates start fresh. Starting takes a few seconds longer.", null,
            M(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0, 1)),
        new("hibernate", "system", "Turn off hibernation", "Deletes the hibernation file, which keeps a copy of memory on the drive.", true, null,
            "Hibernate and Fast Startup stop working, and the laptop can no longer save your work to the drive when the battery runs out.",
            () => HiberBytes() == null,
            async on => await Ps.Exec("powercfg", "/hibernate", on ? "off" : "on")),
        Reg("gameDvr", "system", "No background game recording", "Windows stops recording the last minutes of play in the background. Game Bar screenshots and clips still work.", null,
            U(@"System\GameConfigStore", "GameDVR_Enabled", 0, 1), U(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, 1)),
    };

    static void RegisterTweaks()
    {
        Api.Sync("tune.tweaks", _ =>
        {
            var list = new JsonArray();
            foreach (var t in TWEAKS)
            {
                bool? on;
                try { on = t.Read(); } catch { on = null; }
                if (on == null) continue;   // not on this PC (a service that is not installed)
                var row = new JsonObject { ["id"] = t.Id, ["group"] = t.Group, ["title"] = t.Title, ["what"] = t.What, ["admin"] = t.Admin, ["after"] = t.After, ["on"] = on };
                list.Add(Guard.Tag(row, t.Why == null ? null : new Guard.Verdict("caution", t.Why)));
            }
            return list;
        });

        Api.On("tune.setTweak", async a =>
        {
            var t = TWEAKS.FirstOrDefault(x => x.Id == a.Str("id")) ?? throw new Bad("Unknown tweak");
            bool on = a.Truthy("on");
            if (t.Admin && !App.IsAdmin) throw NeedsAdmin($"“{t.Title}”");
            if (on && t.Why != null) Guard.Enforce(new Guard.Verdict("caution", t.Why), a.Ack, t.Title);
            await Task.Run(async () => { await t.Apply(on); Announce(); });
            bool? now;
            try { now = t.Read(); } catch { now = null; }
            return new { on = now };
        });
    }

    static RegistryKey Hive(Val v) => v.User ? Registry.CurrentUser : Registry.LocalMachine;

    static bool IsOn(Val v)
    {
        try { using var k = Hive(v).OpenSubKey(v.Key); return Same(k?.GetValue(v.Name), v.On); }
        catch { return false; }
    }

    static bool Same(object have, object want) => want switch
    {
        int i => have is int j ? i == j : have is string s && int.TryParse(s, out var p) && p == i,
        string s => have is string t && t == s,
        _ => have == null,
    };

    static void Put(Val v, object value)
    {
        if (value == null)
        {
            using var k = Hive(v).OpenSubKey(v.Key, true);
            k?.DeleteValue(v.Name, false);
            return;
        }
        using var w = Hive(v).CreateSubKey(v.Key, true);
        w.SetValue(v.Name, value, value is int ? RegistryValueKind.DWord : RegistryValueKind.String);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr w, string l, uint flags, uint timeout, out IntPtr result);
    [DllImport("shell32.dll")] static extern void SHChangeNotify(int eventId, uint flags, IntPtr a, IntPtr b);

    // Tells running programs that settings changed, so the taskbar and open windows pick up what they can without a restart.
    static void Announce()
    {
        foreach (var area in new[] { "Policy", "TraySettings", "ImmersiveColorSet" })
            SendMessageTimeout((IntPtr)0xFFFF, 0x001A, IntPtr.Zero, area, 0x0002, 400, out _);   // WM_SETTINGCHANGE, SMTO_ABORTIFHUNG
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);   // SHCNE_ASSOCCHANGED: File Explorer redraws its windows
    }
}
