using System.IO;
using System.IO.Enumeration;
using System.Text.Json.Nodes;
using System.Windows;

namespace LegionHub.Api;

// The Storage page (storage.* in src/handlers.js). The junk scan and clean keep the Electron app's
// PowerShell word for word, since they delete things; the folder scans are read in-process, which is
// many times faster than Get-ChildItem -Recurse.
static class StorageApi
{
    // Temp folders only count files untouched for 24h so files belonging to running programs and
    // installers are left alone.
    const string JUNK_PS = """
        $old = (Get-Date).AddDays(-1)
        function Files($id) {
          switch ($id) {
            'userTemp' { Get-ChildItem -LiteralPath $env:TEMP -Recurse -File -Force -ea 0 | ? { $_.LastWriteTime -lt $old -and !$_.FullName.StartsWith($env:LH_SELF, [StringComparison]::OrdinalIgnoreCase) } }
            'winTemp'  { Get-ChildItem -LiteralPath "$env:WINDIR\Temp" -Recurse -File -Force -ea 0 | ? { $_.LastWriteTime -lt $old } }
            'wuCache'  { Get-ChildItem -LiteralPath "$env:WINDIR\SoftwareDistribution\Download" -Recurse -File -Force -ea 0 }
            'crash'    { Get-ChildItem -LiteralPath "$env:LOCALAPPDATA\CrashDumps","$env:WINDIR\Minidump" -Recurse -File -Force -ea 0 }
            'thumbs'   { Get-ChildItem -LiteralPath "$env:LOCALAPPDATA\Microsoft\Windows\Explorer" -File -Force -Filter '*cache_*.db' -ea 0 }
            'edge'     { Get-ChildItem -Path "$env:LOCALAPPDATA\Microsoft\Edge\User Data\*\Cache\Cache_Data" -Recurse -File -Force -ea 0 }
            'chrome'   { Get-ChildItem -Path "$env:LOCALAPPDATA\Google\Chrome\User Data\*\Cache\Cache_Data" -Recurse -File -Force -ea 0 }
          }
        }
        function Scan {
          $r = @()
          foreach ($id in 'userTemp','winTemp','wuCache','crash','thumbs','edge','chrome') {
            $m = Files $id | Measure-Object Length -Sum
            $r += @{ id = $id; bytes = [int64]$m.Sum; count = $m.Count }
          }
          $rb = 0; $rc = 0
          try { $items = (New-Object -ComObject Shell.Application).Namespace(10).Items(); $rc = $items.Count; foreach ($i in $items) { $rb += $i.Size } } catch {}
          $r += @{ id = 'recycle'; bytes = [int64]$rb; count = $rc }
          $r
        }
        """;
    static readonly string[] JUNK_IDS = ["userTemp", "winTemp", "wuCache", "crash", "thumbs", "edge", "chrome", "recycle"];

    // Never clean this app's own files. The exe unpacks WebView2's loader to %TEMP%\.net\<exe name>
    // (Sunyx, for Sunyx.exe) on first start, and needs it there for as long as it is installed.
    static string Self => Path.Combine(Environment.GetEnvironmentVariable("TEMP") ?? Path.GetTempPath(), ".net", Path.GetFileNameWithoutExtension(Environment.ProcessPath)) + "\\";

    static JsonArray JunkRows(JsonNode n)
    {
        var list = Ps.Arr(n);
        foreach (var r in list) if (r is JsonObject o) Guard.Tag(o, Guard.JunkRisk(o["id"]?.GetValue<string>()));
        return list;
    }

    // Tags rows that carry a path in p. One folder cache per list, since its rows share folders.
    static JsonArray FileRows(IEnumerable<JsonObject> rows)
    {
        var cache = new Dictionary<string, string>();
        var list = new JsonArray();
        foreach (var r in rows) list.Add(Guard.Tag(r, Guard.FileRisk(r["p"]!.GetValue<string>(), cache)));
        return list;
    }

    public static void Register()
    {
        Api.On("storage.junkScan", async _ => JunkRows(await Ps.Json(JUNK_PS + "\nScan", new { self = Self }, 180000)));

        Api.On("storage.junkClean", async a =>
        {
            var list = a.Arr("ids").Select(i => i is JsonValue v && v.TryGetValue(out string s) ? s : null).Where(JUNK_IDS.Contains).ToList();
            if (list.Count == 0) throw new Bad("Nothing selected");
            foreach (var id in list) Guard.Enforce(Guard.JunkRisk(id), a.Ack, "This clean-up");
            return JunkRows(await Ps.Json(JUNK_PS + """

                foreach ($id in ($env:LH_IDS -split ',')) {
                  if ($id -eq 'recycle') { Clear-RecycleBin -Force -ea 0; continue }
                  Files $id | Remove-Item -Force -ea 0
                  if ($id -in 'userTemp','winTemp') {
                    $root = if ($id -eq 'userTemp') { $env:TEMP } else { "$env:WINDIR\Temp" }
                    Get-ChildItem -LiteralPath $root -Recurse -Directory -Force -ea 0 | Sort-Object { $_.FullName.Length } -Descending |
                      ? { $_.LastWriteTime -lt $old -and !(Get-ChildItem -LiteralPath $_.FullName -Force -ea 0 | Select-Object -First 1) } | Remove-Item -Force -ea 0
                  }
                }
                Scan
                """, new { ids = string.Join(",", list), self = Self }, 600000));
        });

        Api.On("storage.pickFolder", async _ =>
        {
            return await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                var d = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) };
                return d.ShowDialog(Application.Current.MainWindow) == true ? (object)d.FolderName : null;
            });
        });

        Api.Sync("storage.largeFiles", a =>
        {
            var dir = Folder(a);
            double n = a.Num("minMb");
            double mb = Math.Max(1, Math.Min(100000, double.IsNaN(n) || n == 0 ? 100 : n));
            long min = (long)Math.Round(mb, MidpointRounding.ToEven) * 1048576;   // [int64]$env:LH_MIN * 1MB
            var top = new PriorityQueue<(string p, long s, DateTime m), long>();
            foreach (var f in Walk(dir, (ref FileSystemEntry e) => !e.IsDirectory && e.Length >= min,
                         (ref FileSystemEntry e) => (e.ToFullPath(), e.Length, e.LastWriteTimeUtc.LocalDateTime)))
            {
                top.Enqueue(f, f.Item2);
                if (top.Count > 100) top.Dequeue();
            }
            var rows = new List<(string p, long s, DateTime m)>();
            while (top.Count > 0) rows.Add(top.Dequeue());
            rows.Reverse();
            return FileRows(rows.Select(r => new JsonObject { ["p"] = r.p, ["s"] = r.s, ["m"] = r.m.ToString("yyyy-MM-dd") }));
        });

        Api.Sync("storage.folderSizes", a =>
        {
            var dir = Folder(a);
            if (!Directory.Exists(dir)) return new JsonArray();   // as Get-ChildItem -ea 0: nothing found
            var subs = new DirectoryInfo(dir).EnumerateDirectories("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true })
                .Where(d => !d.Attributes.HasFlag(FileAttributes.ReparsePoint)).ToList();
            var sizes = new (long s, long c)[subs.Count];
            Parallel.For(0, subs.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
            {
                long s = 0, c = 0;
                foreach (var len in Walk(subs[i].FullName, (ref FileSystemEntry e) => !e.IsDirectory, (ref FileSystemEntry e) => e.Length)) { s += len; c++; }
                sizes[i] = (s, c);
            });
            return FileRows(subs.Select((d, i) => new JsonObject { ["p"] = d.FullName, ["n"] = d.Name, ["s"] = sizes[i].s, ["c"] = sizes[i].c }));
        });
    }

    static string Folder(Args a)
    {
        var dir = a.Str("dir");
        if (dir == null || !Path.IsPathFullyQualified(dir)) throw new Bad("Invalid folder");
        return dir;
    }

    // Every file under dir, hidden and system ones included (-Force), skipping folders that cannot
    // be read. Junctions and folder links are not followed, so nothing is counted twice.
    static IEnumerable<T> Walk<T>(string dir, FileSystemEnumerable<T>.FindPredicate include, FileSystemEnumerable<T>.FindTransform pick)
    {
        if (!Directory.Exists(dir)) return [];
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0, ReturnSpecialDirectories = false };
        return new FileSystemEnumerable<T>(dir, pick, opts)
        {
            ShouldIncludePredicate = include,
            ShouldRecursePredicate = (ref FileSystemEntry e) => (e.Attributes & FileAttributes.ReparsePoint) == 0,
        };
    }
}
