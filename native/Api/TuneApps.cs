using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;

namespace LegionHub.Api;

// Preinstalled Store apps (tune.apps, tune.appRemove): what each one is, and whether it is safe to
// remove. Apps not in the list below are shown as "other" when they come from Microsoft Store, and
// not at all when they are part of Windows (signed by the system) or are the identity of a desktop
// program (developer-signed). Removing goes by the last listing, so only listed apps can go.
static partial class TuneApi
{
    // kind  bloat     ads, trials and retired apps: safe to remove, and picked by default
    //       optional  fine to remove when you do not use it
    //       keep      something depends on it: allowed after a warning (Guard caution, `why`)
    //       lock      Windows, the Store or this app depends on it: never listed, always refused
    sealed record AppDef(Regex Re, string Title, string What, string Kind, string Why);
    static AppDef D(string re, string title, string what, string kind = "bloat", string why = null) =>
        new(new Regex("^(?:" + re + ")$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), title, what, kind, why);

    const string RETIRED = "Microsoft has retired it.";
    const string EVERYDAY = "It is part of everyday Windows: the files it opens are left with nothing to open them.";

    // First match wins, so the specific entries come before the broad ones.
    static readonly AppDef[] CATALOG =
    {
        // ---- ads, trials and retired apps
        D(@"king\.com\..*", null, "A game Windows installs to advertise it."),
        D(@"Microsoft\.BingSearch", "Bing Search", "Adds Bing web results to the search in Start."),
        D(@"Microsoft\.BingNews", "Microsoft News", "A news feed."),
        D(@"Microsoft\.Bing(Finance|Sports|Travel|FoodAndDrink|HealthAndFitness)", null, "A Bing content app. " + RETIRED),
        D(@"Microsoft\.GetHelp", "Get Help", "Microsoft's support chat."),
        D(@"Microsoft\.Getstarted", "Tips", "Windows tips and tours."),
        D(@"Microsoft\.MicrosoftSolitaireCollection", "Solitaire & Casual Games", "Card games with ads and a paid tier."),
        D(@"Microsoft\.WindowsFeedbackHub", "Feedback Hub", "For sending feedback to Microsoft."),
        D(@"Microsoft\.PowerAutomateDesktop", "Power Automate", "A business automation tool."),
        D(@"Microsoft\.Windows\.DevHome", "Dev Home", "A developer dashboard. " + RETIRED),
        D(@"Clipchamp\.Clipchamp", "Clipchamp", "An online video editor with a paid tier."),
        D(@"Microsoft\.549981C3F5F10", "Cortana", "The voice assistant. " + RETIRED),
        D(@"microsoft\.windowscommunicationsapps", "Mail and Calendar", "Replaced by the new Outlook. " + RETIRED),
        D(@"Microsoft\.(People|WindowsMaps|ZuneVideo|MixedReality\.Portal|Microsoft3DViewer|MSPaint|Print3D|3DBuilder|SkypeApp|Messaging|OneConnect|Wallet|Office\.OneNote|Office\.Sway)", null, RETIRED),
        D(@"McAfeeWPSSparsePackage|5A894077\.McAfeeSecurity", "McAfee", "What is left of the trial antivirus the laptop came with. Windows Security protects this PC without it."),

        // ---- fine to remove when unused
        D(@"Microsoft\.MicrosoftOfficeHub", "Microsoft 365 Copilot", "A launcher for Office on the web and Copilot. Installed Office apps keep working.", "optional"),
        D(@"Microsoft\.OutlookForWindows", "Outlook (new)", "Email and calendar.", "optional"),
        D(@"Microsoft\.Copilot|Microsoft\.Windows\.Ai\.Copilot\.Provider", "Copilot", "Microsoft's AI assistant.", "optional"),
        D(@"MicrosoftTeams|MSTeams", "Microsoft Teams", "Chat and meetings.", "optional"),
        D(@"Microsoft\.Todos", "Microsoft To Do", "Task lists.", "optional"),
        D(@"Microsoft\.MicrosoftJournal", "Journal", "Handwritten notes for pen users.", "optional"),
        D(@"Microsoft\.Edge\.GameAssist", "Game Assist", "A browser overlay for games, part of Edge.", "optional"),
        D(@"Microsoft\.YourPhone", "Phone Link", "Texts, calls and photos from your phone on the PC.", "optional"),
        D(@"MicrosoftWindows\.CrossDevice", "Cross-device experience", "Shows your phone in Start and File Explorer. Phone Link uses it.", "optional"),
        D(@"MicrosoftWindows\.Client\.WebExperience", "Widgets", "The news and weather board on the taskbar.", "optional"),
        D(@"Microsoft\.WidgetsPlatformRuntime", "Widgets platform", "What Widgets run on.", "optional"),
        D(@"Microsoft\.GamingApp", "Xbox", "Game Pass and the Xbox PC store.", "optional"),
        D(@"Microsoft\.XboxGamingOverlay", "Game Bar", "The Win+G overlay: clips, screenshots and performance.", "optional"),
        D(@"Microsoft\.XboxSpeechToTextOverlay", "Xbox speech to text", "Captions for Xbox party chat.", "optional"),
        D(@"Microsoft\.ZuneMusic", "Media Player", "Windows' music and video player.", "optional"),
        D(@"Microsoft\.WindowsSoundRecorder", "Sound Recorder", "Records audio.", "optional"),
        D(@"Microsoft\.WindowsAlarms", "Clock", "Alarms, timers and focus sessions.", "optional"),
        D(@"Microsoft\.MicrosoftStickyNotes", "Sticky Notes", "Notes on the desktop.", "optional"),
        D(@"Microsoft\.BingWeather", "Weather", "Forecasts.", "optional"),
        D(@"Microsoft\.WindowsCamera", "Camera", "Photos and video from the webcam. Other apps can still use the webcam without it.", "optional"),
        D(@"MicrosoftCorporationII\.QuickAssist", "Quick Assist", "Lets someone help you remotely.", "optional"),
        D(@"MicrosoftCorporationII\.WindowsHDRCalibration", "HDR Calibration", "Tunes HDR for your display.", "optional"),
        D(@"AINowContextWIN11", "Lenovo AI Now", "Part of Lenovo's AI assistant.", "optional"),
        D(@"SpotifyAB\.SpotifyMusic|Disney\..*|BytedancePte\.Ltd\.TikTok|Facebook\..*|.*\.Instagram.*|AmazonVideo\.PrimeVideo|Amazon\.com\.Amazon|AdobeSystemsIncorporated\.AdobePhotoshopExpress|.*Duolingo.*|PandoraMediaInc\..*|ROBLOXCORPORATION\.ROBLOX|.*Playtika.*|7EE7776C\.LinkedInforWindows|4DF9E0F8\.Netflix",
            null, "A promoted app, often installed with Windows.", "optional"),

        // ---- something depends on it
        D(@"E046963F\.LenovoCompanion", "Lenovo Vantage", "Lenovo's settings and updates app.", "keep", "Battery conservation mode, firmware and driver updates and the warranty details are set from it."),
        D(@"E0469640\.LenovoUtility|E046963F\.LenovoUtility", "Lenovo Utility", "Makes Lenovo's hotkeys work.", "keep", "The Fn hotkeys for the camera, microphone and display can stop working."),
        D(@"LegionLightingController|SmartConnectExtInstaller|E046963F\..*|E0469640\..*", null, "Software for the laptop's own hardware.", "keep", "It belongs to Lenovo's hardware software. Lighting, hotkeys or Lenovo apps can stop working."),
        D(@"A-Volute\.Nahimic|DolbyLaboratories\..*|RealtekSemiconductorCorp\..*|WavesAudio\..*", null, "Sound tuning for the built-in speakers.", "keep", "The speakers lose their tuning and sound flatter and quieter."),
        D(@"NVIDIACorp\..*", null, "NVIDIA graphics settings.", "keep", "You lose the NVIDIA Control Panel, where G-Sync and per-game graphics settings are set."),
        D(@"AppUp\.Intel.*", null, "Intel graphics settings.", "keep", "You lose Intel's graphics and display settings."),
        D(@"ELANMicroelectronicsCorpo\..*|SynapticsIncorporated\..*", null, "Touchpad settings.", "keep", "Touchpad gestures and settings can stop working."),
        D(@"Microsoft\.(AV1VideoExtension|AVCEncoderVideoExtension|HEIFImageExtension|HEVCVideoExtension|MPEG2VideoExtension|RawImageExtension|VP9VideoExtensions|WebMediaExtensions|WebpImageExtension|DolbyAudioExtensions)",
            null, "Lets apps open more photo and video formats.", "keep", "Photos, video players and browsers can no longer open some image or video files."),
        D(@"Microsoft\.WindowsNotepad", "Notepad", "The plain text editor.", "keep", EVERYDAY),
        D(@"Microsoft\.WindowsCalculator", "Calculator", "", "keep", EVERYDAY),
        D(@"Microsoft\.WindowsTerminal", "Terminal", "The command line.", "keep", EVERYDAY),
        D(@"Microsoft\.Paint", "Paint", "", "keep", EVERYDAY),
        D(@"Microsoft\.Windows\.Photos", "Photos", "Windows' picture viewer.", "keep", EVERYDAY),
        D(@"Microsoft\.ScreenSketch", "Snipping Tool", "Screenshots with Win+Shift+S and Print Screen.", "keep", "Win+Shift+S and the Print Screen key stop taking screenshots."),
        D(@"Microsoft\.(Xbox\.TCUI|XboxIdentityProvider|GamingServices)", null, "Xbox sign-in for games.", "keep", "Games from Game Pass, Microsoft Store or with Xbox sign-in can refuse to start."),
        D(@"Microsoft\.StartExperiencesApp", "Start experiences", "Part of the Start menu.", "keep", "Parts of the Start menu can stop working."),
        D(@"Microsoft\.Ink\.Handwriting\..*", null, "Handwriting recognition for pen input.", "keep", "Writing with a pen is no longer turned into text."),

        // ---- never
        D(@"Microsoft\.WindowsStore", "Microsoft Store", "", "lock", "Without it no Store app can be installed or updated, including any removed here."),
        D(@"Microsoft\.StorePurchaseApp", "Store purchases", "", "lock", "Microsoft Store uses it for purchases and sign-in."),
        D(@"Microsoft\.DesktopAppInstaller|Microsoft\.Winget\.Source", "App Installer", "", "lock", "Apps & updates checks for updates with it (winget)."),
        D(@"Microsoft\.SecHealthUI", "Windows Security", "", "lock", "It is the Windows Security app."),
        D(@"Microsoft\.MicrosoftEdge(\.Stable)?|Microsoft\.MicrosoftEdgeDevToolsClient", "Microsoft Edge", "", "lock", "Windows opens help pages, sign-in windows and web links with it."),
        D(@"Microsoft\.LanguageExperiencePack.*", null, "", "lock", "Windows shows its menus in this language."),
        D(@"MicrosoftCorporationII\.WinAppRuntime\..*|Microsoft\.WindowsAppRuntime.*|Microsoft\.(VCLibs|UI\.Xaml|NET\.Native|Services\.Store\.Engagement).*", null, "", "lock", "Other apps are built on it and would stop starting."),
    };

    static readonly object appGate = new();
    // Package full name -> (title, verdict, family name) for every app in the last listing.
    static readonly Dictionary<string, (string title, Guard.Verdict verdict, string family)> appSeen = new();
    static readonly Dictionary<string, string> appIcons = new();   // install folder -> data URL ("" when none)
    static readonly Regex FULL_NAME = new(@"^[A-Za-z0-9.\-]{2,}_[0-9.]+_[A-Za-z0-9]*_[A-Za-z0-9.\-~]*_[a-z0-9]{13}$");

    static void RegisterApps()
    {
        Api.On("tune.apps", async _ => await AppList());

        Api.On("tune.appRemove", async a =>
        {
            var names = a.Arr("names").Select(n => n is JsonValue v && v.TryGetValue(out string s) ? s : null).Distinct().ToList();
            if (names.Count == 0 || names.Count > 150 || names.Any(n => n == null || !FULL_NAME.IsMatch(n))) throw new Bad("Choose the apps to remove");
            bool everyone = a.Truthy("everyone");
            if (everyone && !App.IsAdmin) throw NeedsAdmin("Removing apps for new accounts");
            bool known;
            lock (appGate) known = names.All(appSeen.ContainsKey);
            if (!known) await AppList();
            var families = new List<string>();
            lock (appGate)
                foreach (var n in names)
                {
                    if (!appSeen.TryGetValue(n, out var app)) throw new Bad("That app is no longer installed. Refresh the list.");
                    Guard.Enforce(app.verdict, a.Ack, app.title);
                    families.Add(app.family);
                }
            var results = Ps.Arr(await Ps.Json("""
                $out = @()
                foreach ($f in ($env:LH_NAMES -split '\|')) {
                  try { Remove-AppxPackage -Package $f -ErrorAction Stop; $out += @{ f = $f; ok = $true } }
                  catch { $m = ($_.Exception.Message -split "`r?`n")[0]; if ($m.Length -gt 220) { $m = $m.Substring(0, 220) }; $out += @{ f = $f; ok = $false; err = $m } }
                }
                if ($env:LH_EVERYONE -eq 'true') {
                  $want = $env:LH_FAMILIES -split '\|'
                  Get-AppxProvisionedPackage -Online | Where-Object { $want -contains $_.DisplayName } | ForEach-Object {
                    try { Remove-AppxProvisionedPackage -Online -PackageName $_.PackageName -ErrorAction Stop | Out-Null } catch { }
                  }
                }
                $out
                """, new { names = string.Join("|", names), everyone, families = string.Join("|", families.Distinct()) }, timeout: 600000));
            lock (appGate) foreach (var r in results) if (r?["ok"]?.GetValue<bool>() == true) appSeen.Remove(r["f"]?.GetValue<string>() ?? "");
            return results;
        });
    }

    static async Task<object> AppList()
    {
        var raw = Ps.Arr(await Ps.Json("""
            Get-AppxPackage | Where-Object { -not $_.IsFramework -and -not $_.IsResourcePackage } | ForEach-Object {
              @{ n = $_.Name; f = $_.PackageFullName; v = "$($_.Version)"; s = "$($_.SignatureKind)"; nr = [bool]$_.NonRemovable; d = "$($_.InstallLocation)" }
            }
            """));
        var rows = new List<(JsonObject row, string full, string title, Guard.Verdict v, string family, string dir)>();
        foreach (var p in raw)
        {
            string name = Str(p?["n"]), full = Str(p?["f"]), sig = Str(p?["s"]), dir = Str(p?["d"]);
            if (name.Length == 0 || !FULL_NAME.IsMatch(full) || p?["nr"]?.GetValue<bool>() == true || sig == "System") continue;
            var def = CATALOG.FirstOrDefault(d => d.Re.IsMatch(name));
            if (def?.Kind == "lock") continue;
            if (def == null && sig != "Store") continue;   // developer-signed: a desktop program's identity, removed with that program
            var kind = def?.Kind ?? "other";
            var title = def?.Title ?? Manifest(dir, full, name) ?? Pretty(name);
            var verdict = kind == "keep" ? new Guard.Verdict("caution", def.Why) : null;
            var row = new JsonObject { ["full"] = full, ["id"] = name, ["title"] = title, ["what"] = def?.What ?? "", ["kind"] = kind, ["ver"] = Str(p?["v"]) };
            rows.Add((Guard.Tag(row, verdict), full, title, verdict, name, dir));
        }
        // Icons last, many at once: each is a small file read from the app's own folder.
        var icons = new string[rows.Count];
        Parallel.For(0, rows.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => icons[i] = Logo(rows[i].dir));
        lock (appGate)
        {
            appSeen.Clear();
            foreach (var r in rows) appSeen[r.full] = (r.title, r.v, r.family);
        }
        var list = new JsonArray();
        for (int i = 0; i < rows.Count; i++) { if (!string.IsNullOrEmpty(icons[i])) rows[i].row["icon"] = icons[i]; list.Add(rows[i].row); }
        return new { list, admin = App.IsAdmin };
    }

    static string Str(JsonNode n) => n is JsonValue v && v.TryGetValue(out string s) ? s : "";

    // "15EF7777.Crunchyroll" -> "Crunchyroll", "Microsoft.MinecraftJavaEdition" -> "Minecraft Java Edition"
    static string Pretty(string name)
    {
        var s = Regex.Replace(name, @"^([0-9A-F]{8}\.|Microsoft(Corporation(II)?|Windows)?\.)", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s.Replace('.', ' '), "(?<=[a-z])(?=[A-Z])", " ");
        return s.Length > 0 ? s : name;
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    static extern int SHLoadIndirectString(string source, StringBuilder buf, int size, IntPtr reserved);

    static XmlDocument ReadManifest(string dir)
    {
        if (string.IsNullOrEmpty(dir)) return null;
        var f = Path.Combine(dir, "AppxManifest.xml");
        if (!File.Exists(f)) return null;
        var x = new XmlDocument { XmlResolver = null };
        using var r = XmlReader.Create(f, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        x.Load(r);
        return x;
    }

    static XmlElement First(XmlDocument x, string local, string attr = null)
    {
        foreach (XmlElement e in x.GetElementsByTagName("*"))
            if (e.LocalName == local && (attr == null || e.HasAttribute(attr))) return e;
        return null;
    }

    // The app's name as Windows shows it: the manifest's DisplayName, looked up in the app's own
    // resources when it is a reference (ms-resource:...).
    static string Manifest(string dir, string full, string name)
    {
        try
        {
            var x = ReadManifest(dir);
            var dn = x == null ? null : First(x, "DisplayName")?.InnerText?.Trim();
            if (string.IsNullOrEmpty(dn)) return null;
            if (!dn.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) return dn;
            var rest = dn["ms-resource:".Length..];
            var uri = rest.StartsWith("//") ? "ms-resource:" + rest : rest.StartsWith("/") ? $"ms-resource://{name}{rest}" : $"ms-resource://{name}/Resources/{rest}";
            var sb = new StringBuilder(512);
            return SHLoadIndirectString($"@{{{full}?{uri}}}", sb, sb.Capacity, IntPtr.Zero) == 0 && sb.Length > 0 ? sb.ToString() : null;
        }
        catch { return null; }
    }

    // The app's list icon from its manifest (Square44x44Logo, else the Store logo), as a data URL.
    // Of the sizes it ships, a 48 px plain one is preferred: no coloured plate behind it.
    static string Logo(string dir)
    {
        if (string.IsNullOrEmpty(dir)) return null;
        lock (appGate) if (appIcons.TryGetValue(dir, out var known)) return known;
        string url = "";
        try
        {
            var x = ReadManifest(dir);
            var logo = x == null ? null : First(x, "VisualElements", "Square44x44Logo")?.GetAttribute("Square44x44Logo") ?? First(x, "Logo")?.InnerText?.Trim();
            if (!string.IsNullOrEmpty(logo))
            {
                var folder = Path.GetFullPath(Path.Combine(dir, Path.GetDirectoryName(logo) ?? ""));
                string stem = Path.GetFileNameWithoutExtension(logo), ext = Path.GetExtension(logo);
                if (folder.StartsWith(Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase) && Directory.Exists(folder))
                {
                    static int Score(string f)
                    {
                        var n = Path.GetFileName(f).ToLowerInvariant();
                        if (n.Contains("contrast") || n.Contains("lightunplated")) return 99;
                        return n.Contains("targetsize-48_altform-unplated") ? 0 : n.Contains("targetsize-64_altform-unplated") || n.Contains("targetsize-44_altform-unplated") ? 1
                            : n.Contains("targetsize-48") ? 2 : n.Contains("scale-200") ? 3 : n.Contains("scale-100") ? 4 : n.Contains("targetsize-") ? 5 : 6;
                    }
                    var best = Directory.EnumerateFiles(folder, stem + "*" + ext).Where(f => Score(f) < 99 && new FileInfo(f).Length < 200_000).OrderBy(Score).FirstOrDefault();
                    if (best != null) url = "data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(best));
                }
            }
        }
        catch { /* no icon: the page draws the initial instead */ }
        lock (appGate) appIcons[dir] = url;
        return url;
    }
}
