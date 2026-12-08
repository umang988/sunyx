using System.Diagnostics;

namespace Sunyx.Remote;

// The part that does the work, in the session at the screen. The service starts it as SYSTEM (--agent); a test
// copy runs it as the user (--console --data <dir>). It stops when the service asks, when the service is gone, or
// (a test copy) when it is ended.
static class Agent
{
    public static int Port { get; private set; } = Program.DefaultPort;
    public static bool Test { get; private set; }

    public static int Run(Opts o)
    {
        Test = o.Console;
        if (Test && string.IsNullOrEmpty(o.Data)) return 2;   // a test copy never uses the real data folder
        Store.Init(Test ? o.Data : Store.DefaultDir, !Test);
        if (o.Port > 0) Port = o.Port;
        Log.Write($"agent {Program.Version}: session {Process.GetCurrentProcess().SessionId}, port {Port}{(Test ? ", test copy" + (o.FakeScreen ? " with a test screen" : "") : "")}");

        Desk.Start(Test && o.FakeScreen);
        using var stop = new CancellationTokenSource();
        var tasks = new List<Task> { Serve(stop.Token), Pipe.Run(stop.Token) };
        if (o.Discovery) tasks.Add(Discovery.Run(stop.Token));

        var waits = new List<WaitHandle>();
        if (!Test)
        {
            try { waits.Add(EventWaitHandle.OpenExisting(Service.StopEvent)); }
            catch (Exception e) { Log.Write("no stop signal from the service: " + e.Message); }
        }
        Process parent = null;
        if (o.Parent > 0) { try { parent = Process.GetProcessById(o.Parent); } catch { return 0; } }   // the service is already gone

        while (true)
        {
            if (parent != null && parent.WaitForExit(0)) { Log.Write("service gone: stopping"); break; }
            if (waits.Count > 0 && WaitHandle.WaitAny(waits.ToArray(), 1000) != WaitHandle.WaitTimeout) { Log.Write("asked to stop"); break; }
            if (waits.Count == 0) Thread.Sleep(1000);
            if (tasks.Any(t => t.IsFaulted)) { Log.Write("stopping after an error: " + tasks.First(t => t.IsFaulted).Exception?.InnerException); return 1; }
        }
        stop.Cancel();
        return 0;
    }

    // The HTTPS port can still be held for a moment by the agent of the last session: try again until it is free.
    static async Task Serve(CancellationToken ct)
    {
        for (int i = 0; !ct.IsCancellationRequested; i++)
        {
            try { await new Server(Port).Run(ct); return; }
            catch (System.Net.Sockets.SocketException e) when (e.SocketErrorCode == System.Net.Sockets.SocketError.AddressAlreadyInUse)
            {
                if (i % 30 == 0) Log.Write($"port {Port} is in use; waiting for it");
                await Task.Delay(1000, ct).ContinueWith(_ => { });
            }
        }
    }
}
