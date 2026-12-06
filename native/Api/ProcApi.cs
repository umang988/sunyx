using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

namespace LegionHub.Api;

// The Processes page and the two file actions other pages share (proc.* and shell.* in
// src/handlers.js). The list is polled every 3 s, so it is read in-process instead of through
// Get-Process.
static class ProcApi
{
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
    delegate bool EnumProc(IntPtr hwnd, IntPtr lp);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc fn, IntPtr lp);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int max);
    [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr h);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]   // 64-bit layout: natural alignment
    struct SHFILEOPSTRUCT { public IntPtr hwnd; public uint func; public string from, to; public ushort flags; public bool aborted; public IntPtr names; public string title; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

    static readonly object gate = new();
    static long prevT;
    static Dictionary<int, double> prevCpu = new();

    public static void Register()
    {
        Api.Sync("proc.list", _ => List());

        Api.Sync("proc.kill", a =>
        {
            var ids = a.Arr("ids").Select(Args.Number).ToList();
            if (ids.Count == 0 || ids.Any(n => double.IsNaN(n) || n != Math.Floor(n) || n <= 4)) throw new Bad("Invalid process id");
            // What a process is decides whether it may be ended, so look that up here instead of trusting the caller.
            var found = new List<(int id, string n)>();
            foreach (int id in ids.Select(d => (int)d))
            {
                try
                {
                    using var p = Process.GetProcessById(id);
                    var (name, path, session) = (p.ProcessName, ImagePath(id), Session(p));
                    Guard.Enforce(Guard.ProcRisk(name, path, session), a.Ack, name);
                    found.Add((id, name));
                }
                catch (ArgumentException) { /* already gone */ }
            }
            // Each id must still carry the name that was checked: Windows reuses ids.
            foreach (var (id, n) in found)
            {
                try { using var p = Process.GetProcessById(id); if (p.ProcessName == n) p.Kill(); }
                catch { /* gone, or Windows refused: as Stop-Process -ErrorAction SilentlyContinue */ }
            }
            return true;
        });

        Api.Sync("shell.reveal", a =>
        {
            var file = a.Str("file");
            if (string.IsNullOrWhiteSpace(file)) return true;
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{Path.GetFullPath(file)}\"") { UseShellExecute = true })?.Dispose();
            return true;
        });

        Api.Sync("shell.trash", a =>
        {
            var file = a.Str("file");
            if (file == null || !Path.IsPathFullyQualified(file)) throw new Bad("Invalid file");
            var real = Guard.RealPath(file);
            var info = new FileInfo(real);
            if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new Bad("Only files can be moved to the Recycle Bin from here");
            Guard.Enforce(Guard.FileRisk(real), a.Ack, Path.GetFileName(real));
            Recycle(real);
            return true;
        });
    }

    // To the Recycle Bin, without Windows' own confirmation (the page has asked).
    public static void Recycle(string path)
    {
        var op = new SHFILEOPSTRUCT { func = 3 /* FO_DELETE */, from = path + "\0\0", flags = 0x0040 | 0x0010 | 0x0004 | 0x0400 /* ALLOWUNDO, NOCONFIRMATION, SILENT, NOERRORUI */ };
        int r = SHFileOperation(ref op);
        if (r != 0) throw new Bad($"Windows could not move it to the Recycle Bin (error 0x{r:X})");
        if (op.aborted) throw new Bad("Moving to the Recycle Bin was cancelled");
    }

    static int Session(Process p) { try { return p.SessionId; } catch { return -1; } }

    // The executable's path, or null when Windows will not reveal it.
    public static string ImagePath(int pid)
    {
        IntPtr h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally { CloseHandle(h); }
    }

    // The title of each process's main window: the first visible, unowned window with a title.
    static Dictionary<int, string> Titles()
    {
        var map = new Dictionary<int, string>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || GetWindow(h, 4 /* GW_OWNER */) != IntPtr.Zero) return true;
            int len = GetWindowTextLength(h);
            if (len == 0) return true;
            GetWindowThreadProcessId(h, out int pid);
            if (map.ContainsKey(pid)) return true;
            var sb = new StringBuilder(len + 1);
            GetWindowText(h, sb, sb.Capacity);
            map[pid] = sb.ToString();
            return true;
        }, IntPtr.Zero);
        return map;
    }

    // { id, n, cpu, ws, p, t, s, pct } per process, as Get-Process gave them, plus the guard's verdict.
    static JsonArray List()
    {
        lock (gate)
        {
            var titles = Titles();
            long now = Environment.TickCount64;
            double dt = (now - prevT) / 1000.0;
            int ncpu = Environment.ProcessorCount;
            var next = new Dictionary<int, double>();
            var list = new JsonArray();
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    int id = p.Id;
                    double? cpu = null;
                    try { cpu = p.TotalProcessorTime.TotalSeconds; } catch { /* not readable without admin */ }
                    long ws = 0;
                    try { ws = p.WorkingSet64; } catch { /* exited */ }
                    int s = Session(p);
                    string n = p.ProcessName, path = id > 4 ? ImagePath(id) : null;
                    double c = cpu ?? 0;
                    next[id] = c;
                    double pct = prevCpu.TryGetValue(id, out var before) && dt > 0 && dt < 30 ? Math.Max(0, (c - before) / dt / ncpu * 100) : 0;
                    var row = new JsonObject { ["id"] = id, ["n"] = n, ["cpu"] = cpu, ["ws"] = ws, ["p"] = path, ["t"] = titles.GetValueOrDefault(id, ""), ["s"] = s, ["pct"] = pct };
                    list.Add(Guard.Tag(row, Guard.ProcRisk(n, path, s)));
                }
            }
            prevT = now;
            prevCpu = next;
            return list;
        }
    }
}
