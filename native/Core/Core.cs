using System.IO;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace LegionHub.Core;

static class Paths
{
    // %APPDATA%\Legion Hub, the folder the earlier Electron app used, so settings, the password vault and
    // the clipboard history carried straight over. Its "Local State" file holds the key that decrypts them
    // (Core/SafeStorage.cs): never delete it. --profile points tests at a scratch folder instead.
    public static string Data { get; private set; }
    // The page engine's cache, kept apart from the data and out of the roaming profile.
    public static string Web { get; private set; }
    public static string Exe => Environment.ProcessPath;

    public static void Init(string profile)
    {
        Data = profile ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Legion Hub");
        Web = profile != null ? Path.Combine(profile, "WebView2") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionHub", "WebView2");
        Directory.CreateDirectory(Data);
    }
}

static class Admin
{
    // True only when elevated: under UAC an administrator's normal token is filtered.
    public static bool Check()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }
}

// settings.json: the same file, keys and defaults as main.js in the Electron app.
// portNames: the user's own label per Windows port number. portSpots: which physical port of the case that number is.
// vaultLockMin: minutes without activity before the password vault locks itself.
// vaultFillKey: the shortcut that fills a saved password into any app ('' for none).
static class Settings
{
    static readonly string DefaultsJson = """
        { "closeToTray": true, "startMinimized": false, "lowOn": true, "low": 20, "highOn": false, "high": 80,
          "portNames": {}, "portSpots": {}, "vaultLockMin": 5, "vaultFillKey": "Ctrl+Alt+P" }
        """;
    static readonly JsonObject Defaults = (JsonObject)JsonNode.Parse(DefaultsJson);
    static readonly object gate = new();
    static JsonObject o = (JsonObject)Defaults.DeepClone();
    static string File => Path.Combine(Paths.Data, "settings.json");

    // { ...DEFAULTS, ...file }
    public static void Load()
    {
        lock (gate)
        {
            o = (JsonObject)Defaults.DeepClone();
            try
            {
                if (JsonNode.Parse(System.IO.File.ReadAllText(File)) is JsonObject f)
                    foreach (var (k, v) in f) o[k] = v?.DeepClone();
            }
            catch { /* first run */ }
        }
    }

    public static JsonObject All { get { lock (gate) return (JsonObject)o.DeepClone(); } }

    // Only known keys, and only with the type of their default, as saveSettings() in main.js.
    public static JsonObject Save(JsonObject patch)
    {
        lock (gate)
        {
            foreach (var (k, d) in Defaults)
                if (patch != null && patch.ContainsKey(k) && Kind(patch[k]) == Kind(d)) o[k] = patch[k]?.DeepClone();
            var tmp = File + ".tmp";
            System.IO.File.WriteAllText(tmp, o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            System.IO.File.Move(tmp, File, true);
            return (JsonObject)o.DeepClone();
        }
    }

    // typeof in JavaScript: objects, arrays and null are all "object".
    static string Kind(JsonNode n) => n?.GetValueKind() switch
    {
        JsonValueKind.True or JsonValueKind.False => "boolean",
        JsonValueKind.Number => "number",
        JsonValueKind.String => "string",
        _ => "object",
    };

    static JsonNode Get(string k) { lock (gate) return o[k]; }
    static bool B(string k) { try { return Get(k)?.GetValue<bool>() ?? Defaults[k].GetValue<bool>(); } catch { return Defaults[k].GetValue<bool>(); } }
    static double N(string k) { try { return Get(k)?.GetValue<double>() ?? Defaults[k].GetValue<double>(); } catch { return Defaults[k].GetValue<double>(); } }

    public static bool CloseToTray => B("closeToTray");
    public static bool StartMinimized => B("startMinimized");
    public static bool LowOn => B("lowOn");
    public static double Low => N("low");
    public static bool HighOn => B("highOn");
    public static double High => N("high");
}

// Start with Windows: a value under HKCU\...\Run, named after the app.
static class Autostart
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "Sunyx";
    // Until 2026-12-06 the app was Legion Hub, run from "Legion Hub.exe", which the build moves away.
    const string OldName = "Legion Hub";

    // Re-creates an entry left under the old name for this exe, so starting with Windows keeps working.
    public static void Migrate()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key, true);
            if (k?.GetValue(OldName) is not string) return;
            k.SetValue(Name, $"\"{Paths.Exe}\" --hidden");
            k.DeleteValue(OldName, false);
        }
        catch { /* left as it was: the switch in the app sets it again */ }
    }

    public static bool On
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            return k?.GetValue(Name) is string s && s.Contains(Paths.Exe, StringComparison.OrdinalIgnoreCase);
        }
    }

    public static void Set(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(Key);
        if (on) k.SetValue(Name, $"\"{Paths.Exe}\" --hidden");
        else k.DeleteValue(Name, false);
    }
}
