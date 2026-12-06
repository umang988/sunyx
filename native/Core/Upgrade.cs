using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Sunyx.Core;

// Until 2026-12-06 this app was called Legion Hub and kept its files under that name. This is the only
// place that still knows the old names: the first copy of Sunyx to run moves those files to the new
// names, so settings, the password vault, the clipboard history and text shortcuts all carry over.
// Every step can be repeated safely. What cannot be done yet, because a file is still in use, is
// tried again on the next start. Once the old folders are gone, nothing here does anything.
static class Upgrade
{
    static readonly string Roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    // ------------------------------------------------------------------ the app
    // A copy from before the rename holds this lock while it runs.
    public static bool OldCopyRunning()
    {
        try
        {
            if (!Mutex.TryOpenExisting(@"Local\LegionHub.Native", out var m)) return false;
            m.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException) { return true; }   // an elevated old copy
        catch { return false; }
    }

    // The data folder, %APPDATA%\Legion Hub before. Its "Local State", the key to the encrypted
    // files, moves with everything else. Returns the folder to use.
    public static string DataFolder(string now, bool owner) => Move(Path.Combine(Roaming, "Legion Hub"), now, owner);

    // Moves the folder old to now, and returns where the files are. now counts as taken only if it
    // holds something. A copy that is not the owner, or a move that fails because a file in old is
    // open, keeps using old as it is: the files are never split between the two.
    internal static string Move(string old, string now, bool owner)
    {
        if (!Directory.Exists(old) || Filled(now)) return now;
        if (!owner) return old;
        try
        {
            if (Directory.Exists(now)) Directory.Delete(now);   // empty
            Directory.Move(old, now);
            return now;
        }
        catch { return old; }
    }

    static bool Filled(string dir) => Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any();

    // The page engine's cache, %LOCALAPPDATA%\LegionHub\WebView2 before. Moved if it can be; if a new
    // one is there already, the old one is only a cache and is removed.
    public static void Cache(string now) => Cache(Path.Combine(Local, "LegionHub"), now);

    internal static void Cache(string old, string now)
    {
        if (!Directory.Exists(old)) return;
        try
        {
            if (!Directory.Exists(now)) { Directory.Move(old, now); return; }
            var web = Path.Combine(old, "WebView2");
            if (Directory.Exists(web)) Directory.Delete(web, true);
            Directory.Delete(old);   // only when nothing else is in it
        }
        catch { /* the old copy's page engine is still closing: next start */ }
    }

    // ---------------------------------------------------------- the game overlay
    // It was LegionOverlay.exe in %LOCALAPPDATA%\Programs\LegionOverlay with its settings in
    // %APPDATA%\LegionOverlay, started with Windows by a Run entry or a scheduled task of that name.
    const string OldOverlay = "LegionOverlay";

    public static void Overlay(bool admin)
    {
        var oldHome = Path.Combine(Local, "Programs", OldOverlay);
        var oldDir = Path.Combine(Roaming, OldOverlay);
        if (Api.OverlayApi.TEST_DIR != null || (!Directory.Exists(oldHome) && !Directory.Exists(oldDir))) return;
        try
        {
            // A scheduled task can only be made or removed with administrator rights. Until Sunyx runs
            // with them, the old overlay stays as it is, so it still starts with Windows.
            bool task = Run("schtasks", "/query", "/tn", OldOverlay);
            if (task && !admin) return;

            if (!QuitOldOverlay(out bool wasRunning)) return;   // still closing: next start

            // Its settings. If new ones are there already, they win and the old ones go.
            if (!Filled(Api.OverlayApi.DIR)) Move(oldDir, Api.OverlayApi.DIR, true);
            else if (Directory.Exists(oldDir)) Directory.Delete(oldDir, true);

            using (var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
            {
                if (run?.GetValue(OldOverlay) != null)
                {
                    Api.OverlayApi.Install();
                    run.SetValue(Api.OverlayApi.TASK, $"\"{Api.OverlayApi.EXE}\"");
                    run.DeleteValue(OldOverlay, false);
                }
            }
            if (task)
            {
                Api.OverlayApi.Install();
                var xml = Path.Combine(Path.GetTempPath(), $"sunyx-overlay-task-{Environment.ProcessId}.xml");
                File.WriteAllText(xml, Api.OverlayApi.TaskXml(), new UnicodeEncoding(false, true));   // UTF-16 with its byte-order mark
                try { if (Run("schtasks", "/create", "/tn", Api.OverlayApi.TASK, "/xml", xml, "/f")) task = !Run("schtasks", "/delete", "/tn", OldOverlay, "/f"); }
                finally { File.Delete(xml); }
            }
            // The old program, once nothing starts it any more.
            if (!task) try { if (Directory.Exists(oldHome)) Directory.Delete(oldHome, true); } catch { /* still closing: next start */ }

            if (wasRunning)
            {
                Api.OverlayApi.Install();
                Process.Start(new ProcessStartInfo(Api.OverlayApi.EXE) { UseShellExecute = true, WorkingDirectory = Api.OverlayApi.HOME })?.Dispose();
            }
        }
        catch { /* left as it is: tried again on the next start */ }
    }

    // Asks a running old overlay to leave, as its own --quit did. False if it is still running.
    static bool QuitOldOverlay(out bool wasRunning)
    {
        wasRunning = Running();
        if (!wasRunning) return true;
        var w = FindWindow(null, "LegionOverlayWindow");
        if (w != IntPtr.Zero) PostMessage(w, RegisterWindowMessage("LegionOverlay.Quit"), IntPtr.Zero, IntPtr.Zero);
        for (int i = 0; i < 30; i++)
        {
            Thread.Sleep(100);
            if (!Running()) return true;
        }
        return false;
    }

    static bool Running()
    {
        var list = Process.GetProcessesByName(OldOverlay);
        foreach (var p in list) p.Dispose();
        return list.Length > 0;
    }

    static bool Run(string exe, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p.WaitForExit(15000)) return p.ExitCode == 0;
            try { p.Kill(); } catch { /* exited */ }
            return false;
        }
        catch { return false; }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr w, IntPtr l);
}
