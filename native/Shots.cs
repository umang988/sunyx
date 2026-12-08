using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace Sunyx;

// Test mode (--shots <dir>): opens the window far off-screen without taking focus, shows each page,
// saves a PNG of it once it has had time to load, writes memory and processor figures to stats.txt,
// then exits. Nothing is clicked, so nothing on the PC changes. Pass --profile so settings and data
// go to a scratch folder.
//   --pages a,b,c   which pages, by the ids in renderer/app.js (default: all)
//   --wait ms       time each page gets before it is captured (default 3000). Over 10 s, the
//                   processor use of the last (wait - warm) ms is measured too.
//   --warm ms       start-up time not measured (default 5000)
//   --width px      window width (default 1280)
//   --eval js       script run in the page after each page is shown (for measurements)
static class Shots
{
    static readonly string[] All = { "dashboard", "power", "overlay", "processes", "startup", "storage", "network", "remote", "devices", "lighting",
        "clipboard", "shortcuts", "apps", "services", "passwords", "system", "tools", "settings" };

    public static async Task Run(MainWindow w, Options a)
    {
        Directory.CreateDirectory(a.Shots);
        var log = new List<string>();
        try
        {
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = -12000; w.Top = 40;
            w.ShowActivated = false;
            w.ShowInTaskbar = false;
            if (a.Width > 0) w.Width = a.Width;
            w.Show();
            var sw = Stopwatch.StartNew();
            bool ok = await w.Host.Ready;
            log.Add($"page loaded: {ok} after {sw.ElapsedMilliseconds} ms");
            if (!ok) throw new InvalidOperationException("the page did not load");
            // The page opens the dashboard itself once app.info has answered; going elsewhere before that would be undone.
            for (int i = 0; i < 100 && await w.Host.Core.ExecuteScriptAsync("!!document.querySelector('#nav button.on')") != "true"; i++) await Task.Delay(100);

            foreach (var id in a.Pages ?? All)
            {
                sw.Restart();
                await w.Host.Core.ExecuteScriptAsync($"go({System.Text.Json.JsonSerializer.Serialize(id)})");
                if (a.Eval != null) log.Add($"{id}: eval -> {await Eval(w, a.Eval)}");
                if (a.Wait > 10000)
                {
                    await Task.Delay(a.Warm);
                    var (c0, t0) = (Cpu(w), Stopwatch.StartNew());
                    await Task.Delay(a.Wait - a.Warm);
                    double used = Cpu(w) - c0;
                    log.Add($"{id}: steady cpu {used:F2} s over {t0.Elapsed.TotalSeconds:F1} s = {used / t0.Elapsed.TotalSeconds * 100:F1}% of one core (app + page engine)");
                }
                else await Task.Delay(a.Wait);
                await Save(w, Path.Combine(a.Shots, id + ".png"));
                var errors = await w.Host.Core.ExecuteScriptAsync("[...document.querySelectorAll('#page .empty')].map(e => e.textContent).filter(t => /could not|unknown call|failed|error/i.test(t)).join(' | ')");
                log.Add($"{id}: captured after {sw.ElapsedMilliseconds} ms" + (errors.Length > 2 ? $"  PAGE SAYS: {errors}" : ""));
            }

            using var me = Process.GetCurrentProcess();
            me.Refresh();
            var (ws, priv, _, n) = w.Host.Usage();
            log.Add($"app: working set {me.WorkingSet64 / 1048576.0:F1} MB, private {me.PrivateMemorySize64 / 1048576.0:F1} MB, managed heap {GC.GetTotalMemory(false) / 1048576.0:F1} MB");
            log.Add($"page engine: {n} processes, working set {ws:F1} MB, private {priv:F1} MB");
            log.Add($"total: working set {me.WorkingSet64 / 1048576.0 + ws:F1} MB, private {me.PrivateMemorySize64 / 1048576.0 + priv:F1} MB");

            // What it costs in the tray: the window hidden and the page engine closed, as MainWindow does after a minute.
            var pids = w.Host.Pids();
            w.Hide();
            w.Host.Release();
            var gone = Stopwatch.StartNew();
            while (pids.Any(Alive) && gone.ElapsedMilliseconds < 15000) await Task.Delay(100);
            long goneMs = gone.ElapsedMilliseconds;
            Core.Native.Trim();
            await Task.Delay(1500);
            me.Refresh();
            log.Add($"in the tray: working set {me.WorkingSet64 / 1048576.0:F1} MB, private {me.PrivateMemorySize64 / 1048576.0:F1} MB, page engine processes still running {pids.Count(Alive)} of {pids.Count} (the others closed within {goneMs} ms)");
        }
        catch (Exception e) { log.Add("FAILED: " + e); }
        File.WriteAllLines(Path.Combine(a.Shots, "stats.txt"), log);
        App.Quit();
    }

    static bool Alive(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch { return false; }
    }

    static double Cpu(MainWindow w)
    {
        using var me = Process.GetCurrentProcess();
        return me.TotalProcessorTime.TotalSeconds + w.Host.Usage().cpu;
    }

    // Runs js in the page and waits for it when it is a promise (lh.call(...).then(...)).
    static async Task<string> Eval(MainWindow w, string js)
    {
        var req = System.Text.Json.JsonSerializer.Serialize(new { expression = js, awaitPromise = true, returnByValue = true });
        var res = System.Text.Json.Nodes.JsonNode.Parse(await w.Host.Core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", req));
        return res?["exceptionDetails"] != null ? "THREW " + res["exceptionDetails"].ToJsonString() : res?["result"]?["value"]?.ToJsonString() ?? "undefined";
    }

    static async Task Save(MainWindow w, string file)
    {
        using var f = File.Create(file);
        await w.Host.Core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, f);
    }
}
