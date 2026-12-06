using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace LegionHub.Api;

// PowerShell and other programs, for the few things that are asked for once in a while (a device
// list, the battery report) where the Electron app's own script is kept word for word.
// Nothing that is polled goes through here. As in src/ps.js, values never become script text:
// they travel as environment variables LH_<NAME>, read inside as $env:LH_<NAME>.
static class Ps
{
    const string Prefix = "$ProgressPreference='SilentlyContinue';$ErrorActionPreference='Stop';[Console]::OutputEncoding=[Text.Encoding]::UTF8;";

    public static async Task<string> Run(string script, object args = null, int timeout = 60000)
    {
        var full = $"{Prefix}try {{ {script} }} catch {{ [Console]::Error.WriteLine($_.Exception.Message); exit 1 }}";
        var psi = Start("powershell.exe", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(full)));
        if (args != null)
            foreach (var p in args.GetType().GetProperties())
                psi.Environment["LH_" + p.Name.ToUpperInvariant()] = Str(p.GetValue(args));
        var (code, stdout, stderr) = await Wait(psi, timeout);
        if (code != 0)
        {
            int clixml = stderr.IndexOf("#< CLIXML", StringComparison.Ordinal);
            var msg = (clixml >= 0 ? stderr[..clixml] : stderr).Trim();
            throw new Bad(First(msg.Length > 0 ? msg : code == -1 ? "Timed out" : $"PowerShell failed ({code})"));
        }
        return stdout;
    }

    // A script whose output becomes JSON, parsed.
    public static async Task<JsonNode> Json(string script, object args = null, int timeout = 60000)
    {
        var t = (await Run($"& {{ {script} }} | ConvertTo-Json -Depth 6 -Compress", args, timeout)).Trim();
        return t.Length == 0 ? null : JsonNode.Parse(t);
    }

    // run() in src/ps.js: a program with arguments, its output as text.
    public static async Task<string> Exec(string file, params string[] args) => await Exec(60000, file, args);
    public static async Task<string> Exec(int timeout, string file, params string[] args)
    {
        var (code, stdout, stderr) = await Wait(Start(file, args), timeout);
        if (code != 0) throw new Bad(First((stderr.Trim().Length > 0 ? stderr : stdout.Trim().Length > 0 ? stdout : code == -1 ? "Timed out" : $"{file} failed ({code})").Trim()));
        return stdout;
    }

    // PowerShell 5.1 writes a one-item array as the item itself.
    public static JsonArray Arr(JsonNode n) => n switch { null => new JsonArray(), JsonArray a => a, _ => new JsonArray(n.DeepClone()) };

    static ProcessStartInfo Start(string file, params string[] args)
    {
        var psi = new ProcessStartInfo(file)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        return psi;
    }

    static async Task<(int, string, string)> Wait(ProcessStartInfo psi, int timeout)
    {
        Process p;
        try { p = Process.Start(psi); }
        catch (Win32Exception e) { throw new Bad($"Could not start {psi.FileName}: {e.Message}"); }
        using (p)
        {
            var o = p.StandardOutput.ReadToEndAsync();
            var e = p.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(timeout);
            try { await p.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException)
            {
                try { p.Kill(true); } catch { /* already gone */ }
                return (-1, "", "Timed out");
            }
            return (p.ExitCode, await o, await e);
        }
    }

    static string First(string s) { var l = s.Split('\n')[0].Trim(); return l.Length > 400 ? l[..400] : l; }

    static string Str(object v) => v switch
    {
        null => "",
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString(),
    };
}
