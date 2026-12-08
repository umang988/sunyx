using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Sunyx.Core;
using Sunyx.Hw;

namespace Sunyx;

// Start-up: one copy per user session, settings, the tray icon and the battery alerts.
// Command line:
//   --hidden          launched at sign-in: stay in the tray if the user asked for that
//   --profile <dir>   keep settings and data in <dir> instead of %APPDATA%\Sunyx (tests)
//   --shots <dir>     render pages to PNG files in <dir> off-screen, then exit (see Shots.cs)
//   --devtools        allow the page's developer tools (F12 is off otherwise)
//   --selftest        with --profile: check the encrypted data files against the Electron app's (SelfTest.cs)
public partial class App : Application
{
    public static bool IsAdmin { get; private set; }
    internal static Tray Tray { get; private set; }
    public static bool Quitting { get; private set; }
    internal static Options Options { get; private set; } = new(Array.Empty<string>());
    public const string Version = "2.0.0";

    const string MutexName = @"Local\Sunyx";
    const string ShowName = @"Local\Sunyx.Show";
    static Mutex single;
    static EventWaitHandle showSignal;
    static RegisteredWaitHandle showWait;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = Options = new Options(e.Args);
        // The window's own drawing is next to nothing (the page has its own engine), so WPF draws on the
        // CPU and does not load the graphics drivers into this process, which would cost ~70 MB.
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        if (args.SelfTest)
        {
            // Only ever on a scratch folder: it reads and writes the data files there.
            if (args.Profile == null) { Shutdown(); return; }
            Paths.Init(args.Profile, false);
            Settings.Load();
            Api.ClipApi.AgentAllowed = false;
            _ = SelfTest.Run();
            return;
        }
        if (args.Shots == null)
        {
            if (!TakeSingleInstance()) { Shutdown(); return; }
            // A copy from before the rename does not see this one's lock. It must be quit first, so the
            // two never share the data folder while it moves.
            if (args.Profile == null && Upgrade.OldCopyRunning())
            {
                MessageBox.Show("An earlier version of Sunyx is still running.\n\nQuit it from its tray icon, then open Sunyx again.", "Sunyx", MessageBoxButton.OK, MessageBoxImage.Information);
                ReleaseSingleInstance();
                Shutdown();
                return;
            }
        }
        Paths.Init(args.Profile, args.Shots == null);

        Settings.Load();
        IsAdmin = Admin.Check();
        Usage.Prime();

        var main = new MainWindow();
        MainWindow = main;
        // The test mode never reads the real clipboard or keyboard.
        if (args.Shots != null) { Api.ClipApi.AgentAllowed = false; _ = Shots.Run(main, args); return; }

        // The game overlay's folders and start-with-Windows entry, from before the rename.
        if (args.Profile == null) Upgrade.Overlay(IsAdmin);
        // A newer Sunyx Remote inside this build replaces the installed one (it needs administrator rights).
        if (args.Profile == null) Api.RemoteApi.UpdateInstalled();

        // Clipboard history, text shortcuts and the fill shortcut work whether or not the window is open.
        Api.ClipApi.Start();
        Api.FillApi.Start();
        // Out of sight means locked: the password vault does not stay open behind a locked screen or through sleep.
        Microsoft.Win32.SystemEvents.SessionSwitch += (_, ev) => { if (ev.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock) Api.VaultApi.Lock("away"); };
        Microsoft.Win32.SystemEvents.PowerModeChanged += (_, ev) => { if (ev.Mode == Microsoft.Win32.PowerModes.Suspend) Api.VaultApi.Lock("away"); };

        Tray = new Tray("Sunyx") { OnOpen = ShowMain, MakeMenu = TrayMenu };
        if (!(Settings.StartMinimized && args.Hidden)) main.Show();
        BatteryAlerts.Start();
    }

    static bool TakeSingleInstance()
    {
        try
        {
            single = new Mutex(true, MutexName, out bool created);
            if (!created)
            {
                single.Dispose(); single = null;
                try { if (EventWaitHandle.TryOpenExisting(ShowName, out var ev)) using (ev) ev.Set(); } catch { /* the other copy is elevated */ }
                return false;
            }
        }
        catch (UnauthorizedAccessException) { return false; }   // an elevated copy holds it
        showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName);
        showWait = ThreadPool.RegisterWaitForSingleObject(showSignal, (_, _) => Current.Dispatcher.BeginInvoke(new Action(ShowMain)), null, -1, false);
        return true;
    }

    static void ReleaseSingleInstance()
    {
        showWait?.Unregister(null); showWait = null;
        showSignal?.Dispose(); showSignal = null;
        if (single != null) { single.ReleaseMutex(); single.Dispose(); single = null; }
    }

    public static void ShowMain()
    {
        var w = (MainWindow)Current.MainWindow;
        if (w == null) return;
        if (!w.IsVisible) w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
    }

    // Settings saved from the page: nothing to refresh yet (the battery alerts read them on every check).
    public static void SettingsChanged() { }

    // The window went to the tray: closing to the tray must not leave the password vault open.
    public static void WindowHidden() => Api.VaultApi.Lock("hidden");

    public static void Quit()
    {
        Quitting = true;
        try { Api.ClipApi.Stop(); } catch { /* saved on the last change anyway */ }
        try { Api.VaultApi.ClearCopied(); Api.FillApi.Stop(); } catch { /* closing */ }
        Tray?.Dispose(); Tray = null;
        Current.Shutdown();
    }

    // Hands over to an elevated copy. The lock is let go first so that copy can take it.
    public static async Task RelaunchAdmin()
    {
        ReleaseSingleInstance();
        try { Process.Start(new ProcessStartInfo(Paths.Exe) { UseShellExecute = true, Verb = "runas" }); }
        catch (Win32Exception)
        {
            TakeSingleInstance();
            throw new InvalidOperationException("Elevation was cancelled");
        }
        await Task.Delay(200);
        Quit();
    }

    // Built fresh on every right-click so the plan list is current.
    static ContextMenu TrayMenu()
    {
        var m = new ContextMenu();
        m.Items.Add(MenuItem("Open Sunyx", ShowMain));
        m.Items.Add(new Separator());
        var plans = new MenuItem { Header = "Power plan" };
        try
        {
            foreach (var p in PowerPlans.List())
            {
                var guid = p.Guid;
                var item = MenuItem(p.Name, () => { try { PowerPlans.SetActive(guid); } catch { /* shown as unchanged next time */ } });
                item.IsChecked = p.Active;
                plans.Items.Add(item);
            }
        }
        catch { /* no plans readable: leave the submenu empty */ }
        plans.IsEnabled = plans.Items.Count > 0;
        m.Items.Add(plans);
        m.Items.Add(MenuItem("Lock", () => _ = Actions.Session("lock")));
        m.Items.Add(new Separator());
        m.Items.Add(MenuItem("Quit", Quit));
        return m;
    }

    static MenuItem MenuItem(string header, Action click)
    {
        var i = new MenuItem { Header = header };
        i.Click += (_, _) => click();
        return i;
    }
}

sealed class Options
{
    public bool Hidden, DevTools, SelfTest;
    public string Profile, Shots, Eval;
    public string[] Pages;
    public int Wait = 3000, Width, Warm = 5000;

    // Off-screen, the page engine would stop drawing a window it thinks nobody can see.
    public string WebArgs => Shots != null ? "--disable-features=CalculateNativeWinOcclusion --disable-backgrounding-occluded-windows --disable-renderer-backgrounding" : null;

    public Options(string[] a)
    {
        for (int i = 0; i < a.Length; i++)
        {
            string next() => i + 1 < a.Length ? a[++i] : null;
            switch (a[i])
            {
                case "--hidden": Hidden = true; break;
                case "--devtools": DevTools = true; break;
                case "--selftest": SelfTest = true; break;
                case "--eval": Eval = next(); if (Eval?.StartsWith("@") == true) Eval = System.IO.File.ReadAllText(Eval[1..]); break;   // @file: the script in a file
                case "--profile": Profile = next(); break;
                case "--shots": Shots = next(); break;
                case "--pages": Pages = next()?.Split(',', StringSplitOptions.RemoveEmptyEntries); break;
                case "--wait": int.TryParse(next(), out Wait); break;
                case "--width": int.TryParse(next(), out Width); break;
                case "--warm": int.TryParse(next(), out Warm); break;
            }
        }
    }
}

// Low and high battery reminders, checked every two minutes from GetSystemPowerStatus.
// Each fires once when the level crosses the threshold, not on every check below it.
static class BatteryAlerts
{
    static int? last;

    public static void Start()
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
        t.Tick += (_, _) => Check();
        t.Start();
        Check();
    }

    static void Check()
    {
        if (!Settings.LowOn && !Settings.HighOn) return;
        if (!Native.GetSystemPowerStatus(out var s) || s.BatteryLifePercent > 100 || (s.BatteryFlag & 128) != 0) return;
        int pct = s.BatteryLifePercent;
        bool charging = s.ACLineStatus == 1;
        if (last is int was)
        {
            if (Settings.LowOn && !charging && pct <= Settings.Low && was > Settings.Low)
                App.Tray?.Notify("Battery low", $"{pct}% remaining. Plug in your charger.");
            if (Settings.HighOn && charging && pct >= Settings.High && was < Settings.High)
                App.Tray?.Notify("Battery charged", $"Battery reached {pct}%. Unplug to reduce battery wear.");
        }
        last = pct;
    }
}
