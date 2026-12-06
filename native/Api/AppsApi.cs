using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace LegionHub.Api;

// The Apps page (apps.* in src/handlers.js): installed apps from the registry, their icons, the
// uninstaller, and updates through winget.
static class AppsApi
{
    static readonly object gate = new();
    static readonly Dictionary<string, string> iconSrc = new();     // lowercased app name -> file holding its icon
    static readonly Dictionary<string, string> iconData = new();    // file -> PNG data URL (null when it has none)
    // Registry key -> { name, verdict } for every app in the last list. Uninstalling goes by this
    // record, so only listed apps can be removed and the page cannot present a protected app as an
    // ordinary one.
    static readonly Dictionary<string, (string name, Guard.Verdict verdict)> appSeen = new();

    public static void Register()
    {
        Api.Sync("apps.list", _ => List());

        // Icons for the installed apps, as { lowercased name: PNG data URL }. Files come from the
        // registry scan, never from the page.
        Api.Sync("apps.icons", _ =>
        {
            bool empty;
            lock (gate) empty = iconSrc.Count == 0;
            if (empty) List();
            KeyValuePair<string, string>[] src;
            lock (gate) src = iconSrc.ToArray();
            var found = new string[src.Length];
            Parallel.For(0, src.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
            {
                var file = src[i].Value;
                string url;
                bool known;
                lock (gate) known = iconData.TryGetValue(file, out url);
                if (!known)
                {
                    url = Icon(file);
                    lock (gate) iconData[file] = url;
                }
                found[i] = url;
            });
            var out_ = new JsonObject();
            for (int i = 0; i < src.Length; i++) if (found[i] != null) out_[src[i].Key] = found[i];
            return out_;
        });

        Api.On("apps.uninstall", async a =>
        {
            var key = a.Str("key");
            if (key == null || !Regex.IsMatch(key, @"\\CurrentVersion\\Uninstall\\[^\\]+$", RegexOptions.IgnoreCase)) throw new Bad("Invalid app");
            bool seen;
            lock (gate) seen = appSeen.ContainsKey(key);
            if (!seen) List();
            (string name, Guard.Verdict verdict) app;
            lock (gate) if (!appSeen.TryGetValue(key, out app)) throw new Bad("Invalid app");
            Guard.Enforce(app.verdict, a.Ack, app.name);
            await Ps.Run("""
                $u = (Get-ItemProperty -LiteralPath $env:LH_KEY).UninstallString
                if (!$u) { throw 'This app has no uninstall command' }
                Start-Process cmd.exe -ArgumentList ('/s /c "' + $u + '"') -WindowStyle Hidden
                """, new { key });
            return true;
        });

        Api.On("apps.updates", async _ =>
        {
            var output = await Ps.Exec(180000, "winget", "upgrade", "--include-unknown", "--accept-source-agreements", "--disable-interactivity");
            var lines = output.Split('\n').Select(l => l.TrimEnd().Split('\r')[^1]).ToList();
            int hi = lines.FindIndex(l => Regex.IsMatch(l, @"^Name\s+Id\s+Version\s+Available"));
            var res = new JsonArray();
            if (hi < 0) return res;
            var head = lines[hi];
            var c = new[] { "Id", "Version", "Available", "Source" }.Select(k => head.IndexOf(k, StringComparison.Ordinal)).ToArray();
            foreach (var l in lines.Skip(hi + 2))
            {
                if (l.Trim().Length == 0 || Regex.IsMatch(l, "upgrades? available", RegexOptions.IgnoreCase)) break;
                var id = Slice(l, c[0], c[1]).Trim();
                if (!Regex.IsMatch(id, @"^[\w.\-+]+$")) continue;
                res.Add(new JsonObject
                {
                    ["name"] = Slice(l, 0, c[0]).Trim(), ["id"] = id, ["ver"] = Slice(l, c[1], c[2]).Trim(),
                    ["avail"] = Slice(l, c[2], c[3] > 0 ? c[3] : int.MaxValue).Trim(),
                });
            }
            return res;
        });

        Api.On("apps.upgrade", async a =>
        {
            var id = a.Str("id");
            if (id == null || !Regex.IsMatch(id, @"^[\w.\-+]{1,200}$")) throw new Bad("Invalid package id");
            await Ps.Exec(1800000, "winget", "upgrade", "--id", id, "-e", "--silent", "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity");
            return true;
        });
    }

    // String.prototype.slice for non-negative ends.
    static string Slice(string s, int a, int b)
    {
        a = Math.Clamp(a, 0, s.Length);
        b = Math.Clamp(b, 0, s.Length);
        return b > a ? s[a..b] : "";
    }

    // ------------------------------------------------------------------------- list

    static readonly (RegistryKey hive, string ps, string path)[] UNINSTALL =
    [
        (Registry.LocalMachine, "HKEY_LOCAL_MACHINE", @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
        (Registry.LocalMachine, "HKEY_LOCAL_MACHINE", @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
        (Registry.CurrentUser, "HKEY_CURRENT_USER", @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
    ];

    static string Text(object v) => v switch { null => "", string s => s, string[] a => string.Join(" ", a), _ => v.ToString() };
    static bool Truthy(object v) => v switch { null => false, string s => s.Length > 0, int i => i != 0, long l => l != 0, byte[] b => b.Length > 0, _ => true };
    static long Long(object v) => v switch
    {
        int i => (uint)i,   // REG_DWORD
        long l => l,
        string s when double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) => (long)Math.Round(d, MidpointRounding.ToEven),
        _ => 0,
    };

    static JsonArray List()
    {
        var rows = new List<(JsonObject row, string key, string name, Guard.Verdict v, string icon, string loc, string id)>();
        foreach (var (hive, psHive, path) in UNINSTALL)
        {
            RegistryKey root;
            try { root = hive.OpenSubKey(path); } catch { continue; }
            if (root == null) continue;
            using (root)
            {
                foreach (var sub in root.GetSubKeyNames())
                {
                    try
                    {
                        using var k = root.OpenSubKey(sub);
                        if (k == null) continue;
                        var name = Text(k.GetValue("DisplayName"));
                        if (name.Length == 0 || Truthy(k.GetValue("SystemComponent")) || Truthy(k.GetValue("ParentKeyName"))) continue;
                        var key = $@"Microsoft.PowerShell.Core\Registry::{psHive}\{path}\{sub}";
                        var pub = Text(k.GetValue("Publisher"));
                        bool noRemove = k.GetValue("NoRemove") is int nr && nr == 1;
                        var verdict = Guard.AppRisk(name, pub, noRemove);
                        var row = new JsonObject
                        {
                            ["name"] = name, ["ver"] = Text(k.GetValue("DisplayVersion")), ["pub"] = pub,
                            ["size"] = Long(k.GetValue("EstimatedSize")) * 1024, ["date"] = Text(k.GetValue("InstallDate")),
                            ["can"] = Truthy(k.GetValue("UninstallString")), ["key"] = key,
                        };
                        rows.Add((Guard.Tag(row, verdict), key, name, verdict, Text(k.GetValue("DisplayIcon")), Text(k.GetValue("InstallLocation")), sub));
                    }
                    catch { /* unreadable entry: skipped, as Get-ItemProperty -ea 0 did */ }
                }
            }
        }

        var links = StartMenuIcons();
        var icons = new Dictionary<string, string>();
        foreach (var r in rows)
        {
            var k = r.name.ToLowerInvariant();
            if (!icons.ContainsKey(k)) { var f = IconFile(r.name, r.icon, r.loc, r.id, links); if (f != null) icons[k] = f; }
        }
        lock (gate)
        {
            iconSrc.Clear(); appSeen.Clear();
            foreach (var kv in icons) iconSrc[kv.Key] = kv.Value;
            foreach (var r in rows) appSeen[r.key] = (r.name, r.v);
        }
        var list = new JsonArray();
        foreach (var r in rows) list.Add(r.row);
        return list;
    }

    // ------------------------------------------------------------------------ icons

    // A registry or shortcut path as a plain file path: no ",0" icon index, no quotes, variables expanded.
    static string Expand(string s)
    {
        s = Regex.Replace((s ?? "").Trim(), @",\s*-?\d+$", "");
        s = Regex.Replace(s, "^\"|\"$", "").Trim();
        return Regex.Replace(s, "%([^%]+)%", m => Environment.GetEnvironmentVariable(m.Groups[1].Value) ?? m.Value);
    }

    static bool IsFile(string f)
    {
        try { return !string.IsNullOrEmpty(f) && Path.IsPathFullyQualified(f) && !f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && File.Exists(f); }
        catch { return false; }
    }

    static string FirstIn(string dir, Func<string, bool> test)
    {
        try
        {
            var n = Directory.EnumerateFileSystemEntries(dir).Select(Path.GetFileName).FirstOrDefault(test);
            return n == null ? null : Path.Combine(dir, n);
        }
        catch { return null; }
    }

    // Finds the file holding an app's icon: the registry DisplayIcon ("C:\App\app.exe,0", possibly
    // quoted), the MSI icon cache, a matching Start-menu shortcut, then any program in the install folder.
    static string IconFile(string name, string icon, string loc, string id, Dictionary<string, string> links)
    {
        var f = Expand(icon);
        if (IsFile(f)) return f;
        if (Regex.IsMatch(id ?? "", "^\\{[0-9a-f-]{36}\\}$", RegexOptions.IgnoreCase))
        {
            var dir = Path.Combine(Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows", "Installer", id);
            var m = FirstIn(dir, n => n.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)) ?? FirstIn(dir, n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
            if (m != null) return m;
        }
        var k = name.ToLowerInvariant();
        if (links.TryGetValue(k, out var hit)) return hit;
        var best = "";
        foreach (var n in links.Keys) if (n.Length >= 4 && n.Length > best.Length && (k.StartsWith(n, StringComparison.Ordinal) || n.StartsWith(k, StringComparison.Ordinal))) best = n;
        if (best.Length > 0) return links[best];
        var d = Expand(loc);
        return d.Length > 0 && Path.IsPathFullyQualified(d)
            ? FirstIn(d, n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !Regex.IsMatch(n, "unins|setup|update|crash|helper", RegexOptions.IgnoreCase))
            : null;
    }

    // Start-menu shortcuts: lowercased shortcut name -> the file its icon comes from.
    static Dictionary<string, string> StartMenuIcons()
    {
        var found = new Dictionary<string, string>();
        void Walk(string dir, int depth)
        {
            string[] dirs, files;
            try { dirs = Directory.GetDirectories(dir); files = Directory.GetFiles(dir); } catch { return; }
            foreach (var p in dirs) if (depth < 4) Walk(p, depth + 1);
            foreach (var p in files)
            {
                var n = Path.GetFileName(p);
                if (!n.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || n.Contains("uninstall", StringComparison.OrdinalIgnoreCase)) continue;
                var (target, icon) = Shortcut(p);
                var f = new[] { Expand(icon), Expand(target) }.FirstOrDefault(x => Regex.IsMatch(x, @"\.(exe|ico)$", RegexOptions.IgnoreCase) && IsFile(x));
                if (f != null) found[n[..^4].ToLowerInvariant()] = f;
            }
        }
        foreach (var b in new[] { Environment.GetEnvironmentVariable("ProgramData"), Environment.GetEnvironmentVariable("APPDATA") })
            if (!string.IsNullOrEmpty(b)) Walk(Path.Combine(b, "Microsoft", "Windows", "Start Menu", "Programs"), 0);
        return found;
    }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int cch, IntPtr fd, uint flags);
        void GetIDList(out IntPtr pidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int cmd);
        void SetShowCmd(int cmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int cch, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    class ShellLink { }

    // A shortcut's target and icon file, as shell.readShortcutLink gave them ("" when unreadable).
    static (string target, string icon) Shortcut(string lnk)
    {
        object o = null;
        try
        {
            o = new ShellLink();
            ((IPersistFile)o).Load(lnk, 0);
            var l = (IShellLinkW)o;
            var t = new StringBuilder(1024);
            l.GetPath(t, t.Capacity, IntPtr.Zero, 0x2 /* SLGP_UNCPRIORITY */);
            var i = new StringBuilder(1024);
            l.GetIconLocation(i, i.Capacity, out _);
            return (t.ToString(), i.ToString());
        }
        catch { return ("", ""); }
        finally { if (o != null) Marshal.ReleaseComObject(o); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEINFO
    {
        public IntPtr hIcon; public int iIcon; public uint attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string displayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string typeName;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SHGetFileInfo(string path, uint attr, ref SHFILEINFO info, uint size, uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

    // The file's icon as Explorer shows it (32 x 32 at 100% scale), as a PNG data URL.
    static string Icon(string file)
    {
        var info = new SHFILEINFO();
        if (SHGetFileInfo(file, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), 0x100 /* SHGFI_ICON | SHGFI_LARGEICON */) == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;
        try
        {
            var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(info.hIcon, System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(src));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
        }
        catch { return null; }
        finally { DestroyIcon(info.hIcon); }
    }
}
