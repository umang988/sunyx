using System.IO;
using System.ServiceProcess;
using System.Text;

namespace Sunyx.Remote;

// Command line:
//   --service                      run as the Windows service "SunyxRemote" (Service.cs)
//   --agent --parent <pid>         started by the service in the console session (Agent.cs)
//   --console --data <dir>         a test copy, as the user: its own data folder, and nothing real is done:
//       [--port n]                 no power actions, no settings changed. Keys and clicks only reach the real
//       [--real-screen]            screen with --real-screen; otherwise it shows a drawn test screen that lists them.
//       [--no-discovery]
//   --version                      prints nothing; exit code 0 (used to check the file runs)
static class Program
{
    public const string Version = "1.0.0";
    public const string ServiceName = "SunyxRemote";
    public const int DefaultPort = 47860, DiscoveryPort = 47861;

    [STAThread]
    static int Main(string[] args)
    {
        var o = new Opts(args);
        try
        {
            if (o.Service) { ServiceBase.Run(new RemoteService()); return 0; }
            if (o.Agent || o.Console) return Agent.Run(o);
            if (o.VersionOnly) return 0;
        }
        catch (Exception e)
        {
            Log.Write("fatal: " + e);
            return 1;
        }
        W.MessageBox(IntPtr.Zero,"Sunyx Remote is part of Sunyx.\n\nTurn it on in Sunyx, on the Remote control page.", "Sunyx Remote", 0x40);
        return 1;
    }
}

sealed class Opts
{
    public bool Service, Agent, Console, FakeScreen = true, Discovery = true, VersionOnly;
    public string Data;
    public int Port, Parent;

    public Opts(string[] a)
    {
        for (int i = 0; i < a.Length; i++)
        {
            string next() => i + 1 < a.Length ? a[++i] : null;
            switch (a[i])
            {
                case "--service": Service = true; break;
                case "--agent": Agent = true; break;
                case "--console": Console = true; break;
                case "--data": Data = next(); break;
                case "--port": int.TryParse(next(), out Port); break;
                case "--parent": int.TryParse(next(), out Parent); break;
                case "--real-screen": FakeScreen = false; break;
                case "--no-discovery": Discovery = false; break;
                case "--version": VersionOnly = true; break;
            }
        }
        if (Agent) FakeScreen = false;
    }
}

// A short log in the data folder (remote.log), kept under 1 MB: the service and agent have no window to show errors in.
static class Log
{
    static readonly object gate = new();
    public static string File;

    public static void Write(string line)
    {
        try
        {
            lock (gate)
            {
                var f = File ?? Path.Combine(Path.GetTempPath(), "SunyxRemote.log");
                var fi = new FileInfo(f);
                if (fi.Exists && fi.Length > 1_000_000) System.IO.File.Move(f, f + ".old", true);
                // The service and its agent write to the same file.
                using var s = new FileStream(f, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                var b = Encoding.UTF8.GetBytes($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{Environment.ProcessId}] {line}\r\n");
                s.Write(b, 0, b.Length);
            }
        }
        catch { /* nowhere to report it */ }
    }
}
