using System.Globalization;
using System.Management;

namespace LegionHub.Hw;

// WMI from inside the process. The Electron app reached the same classes by starting PowerShell
// for every reading; here a connection per namespace is opened once and kept.
static class Wmi
{
    static readonly Dictionary<string, ManagementScope> scopes = new();
    static readonly EnumerationOptions Fast = new() { ReturnImmediately = true, Rewindable = false };

    static ManagementScope Scope(string ns)
    {
        lock (scopes)
        {
            if (!scopes.TryGetValue(ns, out var s))
            {
                s = new ManagementScope(ns);
                s.Connect();
                scopes[ns] = s;
            }
            return s;
        }
    }

    public static List<ManagementObject> All(string wql, string ns = @"root\cimv2")
    {
        using var q = new ManagementObjectSearcher(Scope(ns), new ObjectQuery(wql), Fast);
        var list = new List<ManagementObject>();
        foreach (ManagementObject o in q.Get()) list.Add(o);
        return list;
    }

    public static ManagementObject First(string wql, string ns = @"root\cimv2")
    {
        using var q = new ManagementObjectSearcher(Scope(ns), new ObjectQuery(wql), Fast);
        foreach (ManagementObject o in q.Get()) return o;
        return null;
    }

    static object V(ManagementBaseObject o, string p)
    {
        if (o == null) return null;
        try { return o[p]; } catch (ManagementException) { return null; }
    }

    public static string S(ManagementBaseObject o, string p) => V(o, p)?.ToString()?.Trim() ?? "";
    public static long? L(ManagementBaseObject o, string p) { var v = V(o, p); return v == null ? null : Convert.ToInt64(v, CultureInfo.InvariantCulture); }
    public static int? I(ManagementBaseObject o, string p) { var v = V(o, p); return v == null ? null : Convert.ToInt32(v, CultureInfo.InvariantCulture); }
    public static bool? B(ManagementBaseObject o, string p) => V(o, p) is bool b ? b : null;

    public static string Date(ManagementBaseObject o, string p, string format)
    {
        if (V(o, p) is not string s || s.Length == 0) return "";
        try { return ManagementDateTimeConverter.ToDateTime(s).ToString(format, CultureInfo.InvariantCulture); }
        catch { return ""; }
    }
}
