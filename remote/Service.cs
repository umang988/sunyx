using System.IO;
using System.Runtime.InteropServices;
using System.ServiceProcess;

namespace Sunyx.Remote;

// The Windows service (LocalSystem, started with Windows). It does no remote work itself: it keeps one agent
// running in the session that is at the screen (the console session), as SYSTEM, so the phone can see and use the
// sign-in screen after a remote start, the lock screen, and administrator prompts. When that session changes
// (sign-in, sign-out, switching user) the agent is started again in the new one.
sealed class RemoteService : ServiceBase
{
    readonly ManualResetEvent stopping = new(false);
    readonly AutoResetEvent kick = new(false);
    EventWaitHandle stopAgent;
    Thread watcher;
    IntPtr agent;
    uint agentSession = uint.MaxValue;
    long agentStarted;
    int quickExits;

    public RemoteService()
    {
        ServiceName = Program.ServiceName;
        CanStop = true;
        CanShutdown = true;
        CanHandleSessionChangeEvent = true;
        AutoLog = false;
    }

    protected override void OnStart(string[] args)
    {
        Store.Init(Store.DefaultDir, true);   // the locked data folder and the certificate, before the agent needs them
        Log.Write($"service {Program.Version} started");
        stopAgent = new EventWaitHandle(false, EventResetMode.ManualReset, Service.StopEvent);
        watcher = new Thread(Watch) { IsBackground = true, Name = "watch" };
        watcher.Start();
    }

    protected override void OnStop()
    {
        stopping.Set();
        watcher?.Join(8000);
        Log.Write("service stopped");
    }

    protected override void OnShutdown() => OnStop();

    protected override void OnSessionChange(SessionChangeDescription d) => kick.Set();

    void Watch()
    {
        while (!stopping.WaitOne(0))
        {
            try
            {
                if (agent != IntPtr.Zero && W.WaitForSingleObject(agent, 0) == 0)
                {
                    W.CloseHandle(agent); agent = IntPtr.Zero;
                    quickExits = Environment.TickCount64 - agentStarted < 15000 ? quickExits + 1 : 0;
                    Log.Write("agent exited");
                }
                uint session = W.WTSGetActiveConsoleSessionId();
                if (session == 0xFFFFFFFF) StopAgent();   // between sessions
                else if (agent == IntPtr.Zero || agentSession != session)
                {
                    StopAgent();
                    if (quickExits >= 5)
                    {
                        Log.Write("the agent keeps stopping; trying again in a minute");
                        quickExits = 0;
                        WaitHandle.WaitAny(new WaitHandle[] { stopping }, 60000);
                        continue;
                    }
                    Start(session);
                }
            }
            catch (Exception e) { Log.Write("watch: " + e); }
            WaitHandle.WaitAny(new WaitHandle[] { stopping, kick }, 2000);
        }
        StopAgent();
    }

    void StopAgent()
    {
        if (agent == IntPtr.Zero) return;
        stopAgent.Set();
        if (W.WaitForSingleObject(agent, 3000) != 0) W.TerminateProcess(agent, 1);
        W.CloseHandle(agent);
        agent = IntPtr.Zero;
        agentSession = uint.MaxValue;
        stopAgent.Reset();
    }

    // The agent as SYSTEM in the given session, on its interactive desktop.
    void Start(uint session)
    {
        var exe = Environment.ProcessPath;
        const uint access = 0x0001 | 0x0002 | 0x0008 | 0x0080 | 0x0100;   // ASSIGN_PRIMARY, DUPLICATE, QUERY, ADJUST_DEFAULT, ADJUST_SESSIONID
        if (!W.OpenProcessToken(W.GetCurrentProcess(), access, out var token)) { Log.Write($"token: {Marshal.GetLastWin32Error()}"); return; }
        IntPtr dup = IntPtr.Zero, env = IntPtr.Zero;
        try
        {
            if (!W.DuplicateTokenEx(token, 0x02000000, IntPtr.Zero, 2, 1, out dup)) { Log.Write($"duplicate token: {Marshal.GetLastWin32Error()}"); return; }
            if (!W.SetTokenInformation(dup, 12 /* TokenSessionId */, ref session, 4)) { Log.Write($"session {session}: {Marshal.GetLastWin32Error()}"); return; }
            W.CreateEnvironmentBlock(out env, dup, false);
            var si = new W.STARTUPINFO { cb = Marshal.SizeOf<W.STARTUPINFO>(), Desktop = @"winsta0\default" };
            var cmd = new System.Text.StringBuilder($"\"{exe}\" --agent --parent {Environment.ProcessId}");
            const uint flags = 0x00000400 | 0x08000000;   // CREATE_UNICODE_ENVIRONMENT | CREATE_NO_WINDOW
            if (!W.CreateProcessAsUser(dup, exe, cmd, IntPtr.Zero, IntPtr.Zero, false, flags, env, Path.GetDirectoryName(exe), ref si, out var pi))
            {
                Log.Write($"start agent in session {session}: {Marshal.GetLastWin32Error()}");
                return;
            }
            W.CloseHandle(pi.Thread);
            agent = pi.Process;
            agentSession = session;
            agentStarted = Environment.TickCount64;
            Log.Write($"agent started in session {session} (pid {pi.Pid})");
        }
        finally
        {
            if (env != IntPtr.Zero) W.DestroyEnvironmentBlock(env);
            if (dup != IntPtr.Zero) W.CloseHandle(dup);
            W.CloseHandle(token);
        }
    }
}

static class Service
{
    // Set by the service when the agent should end (manual reset; only SYSTEM can open it).
    public const string StopEvent = @"Global\SunyxRemote.Stop";
}
