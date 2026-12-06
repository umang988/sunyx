using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using LegionHub.Core;
using LegionHub.Web;

namespace LegionHub.Api;

// Filling saved logins into other apps and websites, as a password manager's autofill does
// (fill.* from src/fill.js).
//
// A global shortcut (Ctrl+Alt+P unless changed) works in any window. When it is pressed:
//   1. it notes which window is in front and what its title says,
//   2. a picker opens with the saved logins that match that title first,
//   3. on a pick the picker goes away, that same window is brought back to the front and the
//      chosen value is typed into whatever box has focus there, like a keyboard would.
// It types only into the window the shortcut was pressed in, checks before every character that it
// is still the one in front, and never presses Enter: sending the form stays with the user.
// Passwords never reach the picker page.
static class FillApi
{
    // Shortcuts on offer. Ctrl+Shift+L is left out: code editors use it.
    static readonly string[] KEYS = ["Ctrl+Alt+P", "Ctrl+Alt+K", "Ctrl+Shift+Alt+P"];

    sealed record Session(IntPtr hwnd, string title, string exe);
    static Session session;
    static bool busy, starting;
    static string wanted = "", held = "";     // the shortcut asked for, and the one actually registered
    static Picker picker;

    static void Notify(string title, string body) => Application.Current?.Dispatcher.BeginInvoke(() => App.Tray?.Notify(title, body));
    static void Tell(string name) => picker?.Host.Send(name, new JsonObject());

    // ------------------------------------------------------------------ start
    public static void Start()
    {
        wanted = Settings.All["vaultFillKey"] is JsonValue v && v.TryGetValue(out string k) ? k : "";
        try { SetKey(wanted); } catch { /* an unknown key in the settings: none */ }
        VaultApi.Locked += () => Application.Current?.Dispatcher.BeginInvoke(() => { if (picker?.IsVisible == true) Tell("fill.open"); });
    }

    public static void Stop()
    {
        if (held.Length > 0) Hotkeys.Unregister();
        held = "";
        picker?.Quit();
    }

    // ------------------------------------------------------------ the shortcut
    static (uint mods, uint vk) Parse(string key) => key switch
    {
        "Ctrl+Alt+P" => (0x2 | 0x1, 'P'),
        "Ctrl+Alt+K" => (0x2 | 0x1, 'K'),
        "Ctrl+Shift+Alt+P" => (0x2 | 0x4 | 0x1, 'P'),
        _ => throw new Bad("Unknown shortcut"),
    };

    // On the window's thread.
    static JsonObject SetKey(string next)
    {
        next ??= "";
        if (next.Length > 0 && !KEYS.Contains(next)) throw new Bad("Unknown shortcut");
        var before = held;
        if (held.Length > 0) { Hotkeys.Unregister(); held = ""; }
        if (next.Length == 0) { wanted = ""; return new JsonObject { ["key"] = "", ["ok"] = true }; }
        var (m, vk) = Parse(next);
        if (Hotkeys.Register(m, vk, () => _ = Begin())) { held = wanted = next; return new JsonObject { ["key"] = next, ["ok"] = true }; }
        // Taken by another app: keep the one that worked before.
        if (before.Length > 0) { var (bm, bvk) = Parse(before); if (Hotkeys.Register(bm, bvk, () => _ = Begin())) held = before; }
        return new JsonObject { ["key"] = held, ["ok"] = false };
    }

    // What the shortcut does (on the window's thread).
    static async Task Begin()
    {
        if (picker?.IsVisible == true) { Cancel(); return; }
        if (starting || busy) return;
        starting = true;
        try
        {
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return;
            GetWindowThreadProcessId(fg, out uint pid);
            if (pid == Environment.ProcessId) return;               // one of Legion Hub's own windows
            var sb = new StringBuilder(1024);
            GetWindowText(fg, sb, sb.Capacity);
            session = new Session(fg, sb.ToString(), ExeOf(pid));
            await ShowPicker();
        }
        catch (Exception e) { Notify("Could not start filling", e.Message); }
        finally { starting = false; }
    }

    static async Task ShowPicker()
    {
        picker ??= new Picker();
        picker.Place();
        picker.Show();
        picker.Activate();
        var host = picker.Host;
        await host.Show();
        // A page that has loaded already is told; one still loading asks by itself when it is ready.
        if (host.Ready.IsCompleted) Tell("fill.open");
    }

    static void Cancel()
    {
        session = null;
        if (picker?.IsVisible == true) { picker.Hide(); Tell("fill.close"); }
    }

    static Task OnUi(Action a) => Application.Current.Dispatcher.InvokeAsync(a).Task;
    static Task<T> OnUi<T>(Func<T> f) => Application.Current.Dispatcher.InvokeAsync(f).Task;

    // ---------------------------------------------------------------- matching
    static readonly Dictionary<string, string> BROWSERS = new()
    {
        ["chrome"] = "Chrome", ["msedge"] = "Edge", ["firefox"] = "Firefox", ["brave"] = "Brave", ["opera"] = "Opera",
        ["vivaldi"] = "Vivaldi", ["chromium"] = "Chromium", ["arc"] = "Arc",
    };
    static string ExeBase(string exe) => Regex.Replace(exe ?? "", @"\.exe$", "", RegexOptions.IgnoreCase).ToLowerInvariant();
    static string AppName(string exe)
    {
        var b = ExeBase(exe);
        return BROWSERS.TryGetValue(b, out var n) ? n : b.Length > 0 ? char.ToUpperInvariant(b[0]) + b[1..] : "";
    }
    // A browser window's title without the browser's own name, which would match every entry saved for
    // that company ("Google Chrome" and a Google login).
    static string CleanTitle(string title)
    {
        var t = Regex.Replace(title ?? "", "[​-‏⁠]", "");
        t = Regex.Replace(t, @"\s+[-–—]\s+(Google Chrome|Microsoft\s*Edge|Mozilla Firefox|Firefox|Brave|Opera|Vivaldi|Chromium)$", "", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"\s+[-–—]\s+(Personal|Work|Profile \d+|InPrivate|Guest)$", "", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"\s+and \d+ more pages?$", "", RegexOptions.IgnoreCase);
        return t.Trim();
    }
    static string Words(string s) => Regex.Replace((s ?? "").ToLowerInvariant(), @"[^\p{L}\p{N}.]+", " ").Trim();

    // How well each entry fits the window: its website in the title counts most, then the site's
    // name, then the entry's own name, then the program's file name.
    static JsonArray Rank(List<JsonObject> entries, string title, string exe)
    {
        var t = $" {Words(CleanTitle(title))} ";
        var proc = ExeBase(exe);
        var ranked = entries.Select(it =>
        {
            string brand = (it["site"]?.GetValue<string>() ?? "").ToLowerInvariant(), host = (it["host"]?.GetValue<string>() ?? "").ToLowerInvariant();
            var name = Regex.Replace(Words(it["name"]?.GetValue<string>()), @"^www\.", "");
            int match = 0;
            if (host.Length > 0 && t.Contains(host, StringComparison.Ordinal)) match += 4;
            if (brand.Length >= 3 && t.Contains(" " + brand, StringComparison.Ordinal)) match += 3;
            if (name.Length >= 3 && name != brand && name != host && t.Contains(" " + name, StringComparison.Ordinal)) match += 2;
            if (brand.Length >= 3 && proc.Length > 0 && !BROWSERS.ContainsKey(proc) && proc.Contains(brand, StringComparison.Ordinal)) match += 2;
            it["match"] = match;
            return it;
        }).ToList();
        ranked.Sort((a, b) =>
        {
            int d = b["match"]!.GetValue<int>() - a["match"]!.GetValue<int>();
            return d != 0 ? d : string.Compare(a["name"]?.GetValue<string>(), b["name"]?.GetValue<string>(), StringComparison.OrdinalIgnoreCase);
        });
        return new JsonArray(ranked.Select(o => (JsonNode)o).ToArray());
    }

    // ---------------------------------------------------------------- handlers
    static readonly Dictionary<string, string> FAILS = new()
    {
        ["gone"] = "The window you started from has closed.",
        ["focus"] = "That window could not be brought back to the front. Click into the box and press the shortcut again.",
        ["keys"] = "Keys were still held down. Let go of them and try again.",
        ["moved"] = "Typing stopped because another window came to the front. Part of it may already be in the box.",
        ["error"] = "The typing helper ran into a problem.",
    };

    public static void Register()
    {
        Api.On("fill.begin", async _ => { await OnUi(() => Begin()).Unwrap(); return true; });
        Api.Sync("fill.keyStatus", _ => new JsonObject { ["key"] = wanted, ["ok"] = wanted.Length == 0 || held == wanted, ["keys"] = new JsonArray(KEYS.Select(k => (JsonNode)k).ToArray()) });
        Api.On("fill.setKey", async a => await OnUi(() => SetKey(a.Str("key"))));

        // For the picker page.
        Api.Sync("fill.state", _ =>
        {
            var s = session;
            JsonNode target = s == null ? null : new JsonObject { ["title"] = CleanTitle(s.title), ["app"] = AppName(s.exe) };
            if (!VaultApi.Exists) return new JsonObject { ["target"] = target, ["exists"] = false };
            if (!VaultApi.IsOpen) return new JsonObject { ["target"] = target, ["exists"] = true, ["locked"] = true };
            return new JsonObject { ["target"] = target, ["exists"] = true, ["locked"] = false, ["entries"] = Rank(VaultApi.Logins(), s?.title ?? "", s?.exe ?? "") };
        });
        Api.On("fill.unlock", async a =>
        {
            busy = true;
            try { return await VaultApi.Unlock(a[ "password"] == null ? "" : Args.String(a["password"])); }
            finally { busy = false; }
        });
        Api.On("fill.cancel", async _ => { await OnUi(Cancel); return true; });
        Api.On("fill.openApp", async _ =>
        {
            await OnUi(() =>
            {
                Cancel();
                App.ShowMain();
                ((MainWindow)Application.Current.MainWindow).Host.Send("vault.show", new JsonObject());
            });
            return true;
        });

        Api.On("fill.pick", async a =>
        {
            var s = session ?? throw new Bad("Press the shortcut again in the box you want to fill");
            var (username, password) = VaultApi.Secret(a.Str("id"));
            var mode = a.Str("mode");
            string[] parts = mode == "username" ? [username] : mode == "both" ? [username, password] : [password];
            if (!parts.All(p => !string.IsNullOrEmpty(p)))
                throw new Bad(string.IsNullOrEmpty(username) && mode != "password" ? "No username is saved for this entry" : "No password is saved for this entry");
            busy = true;
            session = null;
            await OnUi(() => { if (picker != null) { picker.Hide(); Tell("fill.close"); } });
            try
            {
                var r = await Typist.Type(s.hwnd, parts);
                if (r == "ok") return new JsonObject { ["ok"] = true };
                var why = FAILS.GetValueOrDefault(r, FAILS["error"]);
                Notify("Nothing was filled", why);
                return new JsonObject { ["ok"] = false, ["why"] = why };
            }
            catch (Exception e)
            {
                Notify("Nothing was filled", e.Message);
                return new JsonObject { ["ok"] = false, ["why"] = e.Message };
            }
            finally { busy = false; }
        });
    }

    // ---------------------------------------------------------------- Win32
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);

    static string ExeOf(uint pid)
    {
        var p = ProcApi.ImagePath((int)pid);
        return p == null ? "" : Path.GetFileName(p);
    }

    // ------------------------------------------------------------ the picker
    sealed class Picker : Window
    {
        public Host Host { get; }
        readonly DispatcherTimer release = new() { Interval = TimeSpan.FromMinutes(5) };
        bool quitting;

        public Picker()
        {
            Title = "Fill a password";
            Width = 440; Height = 500;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
            Topmost = true; ShowInTaskbar = false; ShowActivated = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Background = new SolidColorBrush(Color.FromRgb(0x12, 0x15, 0x1d));
            var root = new Grid();
            var note = new TextBlock { Visibility = Visibility.Collapsed, Margin = new Thickness(20), TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White };
            root.Children.Add(note);
            Content = root;
            Host = new Host(root, note, "fill.html");
            // Kept ready for a while after use, then its page engine is closed to give the memory back.
            release.Tick += (_, _) => { release.Stop(); if (!IsVisible) Host.Release(); };
            IsVisibleChanged += (_, _) => { if (IsVisible) release.Stop(); else release.Start(); };
            Deactivated += (_, _) => { if (!busy && IsVisible) Cancel(); };
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            Native.DarkTitleBar(new WindowInteropHelper(this).Handle);
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (!quitting) { e.Cancel = true; Cancel(); }
        }

        public void Quit() { quitting = true; Host.Release(); Close(); }

        // Centred on the screen the mouse is on, a third of the way down.
        public void Place()
        {
            var h = new WindowInteropHelper(this).EnsureHandle();
            if (!GetCursorPos(out var pt)) return;
            var mon = MonitorFromPoint(pt, 2 /* MONITOR_DEFAULTTONEAREST */);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(mon, ref mi)) return;
            double scale = GetDpiForMonitor(mon, 0, out uint dpi, out _) == 0 ? dpi / 96.0 : 1;
            int w = (int)Math.Round(440 * scale), hh = (int)Math.Round(500 * scale);
            int x = mi.work.left + (mi.work.right - mi.work.left - w) / 2, y = mi.work.top + (mi.work.bottom - mi.work.top - hh) / 3;
            SetWindowPos(h, new IntPtr(-1) /* HWND_TOPMOST */, x, y, w, hh, 0x0010 /* SWP_NOACTIVATE */);
        }

        [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int left, top, right, bottom; }
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT monitor, work; public uint flags; }
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr mon, int type, out uint x, out uint y);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
    }

    // ----------------------------------------------------- the global shortcut
    static class Hotkeys
    {
        static HwndSource window;
        static Action onPress;
        const int ID = 0x4C48;

        [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);

        public static bool Register(uint mods, uint vk, Action press)
        {
            window ??= Make();
            onPress = press;
            return RegisterHotKey(window.Handle, ID, mods | 0x4000 /* MOD_NOREPEAT */, vk);
        }

        public static void Unregister() { if (window != null) UnregisterHotKey(window.Handle, ID); }

        static HwndSource Make()
        {
            var s = new HwndSource(new HwndSourceParameters("Legion Hub shortcuts") { ParentWindow = new IntPtr(-3) /* HWND_MESSAGE */, WindowStyle = 0 });
            s.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (msg == 0x0312 /* WM_HOTKEY */ && w.ToInt32() == ID) { handled = true; onPress?.Invoke(); }
                return IntPtr.Zero;
            });
            return s;
        }
    }

    // ------------------------------------------------------ typing into a window
    // The Electron helper's C#: brings the window back and types like a keyboard would.
    static class Typist
    {
        [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Explicit)] struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public INPUTUNION u; }
        [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; public uint priv; }

        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
        [DllImport("user32.dll")] static extern bool PeekMessage(out MSG m, IntPtr h, uint min, uint max, uint remove);

        // On a thread of its own, which has to have a message queue for AttachThreadInput.
        public static Task<string> Type(IntPtr h, string[] parts)
        {
            var done = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var t = new Thread(() =>
            {
                try { PeekMessage(out _, IntPtr.Zero, 0, 0, 0); done.TrySetResult(Run(h, parts)); }
                catch { done.TrySetResult("error"); }
            }) { IsBackground = true, Name = "Legion Hub fill" };
            t.Start();
            return done.Task;
        }

        static bool ModsDown()
        {
            foreach (int vk in new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C }) if ((GetAsyncKeyState(vk) & 0x8000) != 0) return true;
            return false;
        }

        // Brings h to the front. Sharing input with the thread that is in front now lets
        // SetForegroundWindow work from a background thread.
        static bool Bring(IntPtr h)
        {
            if (IsIconic(h)) ShowWindow(h, 9);
            if (GetForegroundWindow() == h) return true;
            uint me = GetCurrentThreadId();
            uint other = GetWindowThreadProcessId(GetForegroundWindow(), out _);
            bool attached = other != 0 && other != me && AttachThreadInput(me, other, true);
            try { BringWindowToTop(h); SetForegroundWindow(h); }
            finally { if (attached) AttachThreadInput(me, other, false); }
            for (int i = 0; i < 40 && GetForegroundWindow() != h; i++) Thread.Sleep(25);
            return GetForegroundWindow() == h;
        }

        static void Send(INPUT[] seq) => SendInput((uint)seq.Length, seq, Marshal.SizeOf<INPUT>());
        static INPUT KeyInput(ushort vk, ushort scan, uint flags)
        {
            var i = new INPUT { type = 1 };
            i.u.ki.vk = vk; i.u.ki.scan = scan; i.u.ki.flags = flags;
            return i;
        }
        static void Char(char c) => Send([KeyInput(0, c, 4), KeyInput(0, c, 4 | 2)]);   // KEYEVENTF_UNICODE
        static void Key(ushort vk)
        {
            var sc = (ushort)MapVirtualKey(vk, 0);
            Send([KeyInput(vk, sc, 0), KeyInput(vk, sc, 2)]);
        }

        // Types the parts into window h with Tab between them. Stops as soon as h is not in front.
        static string Run(IntPtr h, string[] parts)
        {
            if (!IsWindow(h)) return "gone";
            if (!Bring(h)) return "focus";
            for (int i = 0; i < 120 && ModsDown(); i++) Thread.Sleep(25);
            if (ModsDown()) return "keys";
            Thread.Sleep(150);                                   // the window puts focus back in its box
            for (int p = 0; p < parts.Length; p++)
            {
                if (GetForegroundWindow() != h) return "moved";
                if (p > 0) { Key(0x09); Thread.Sleep(90); }
                foreach (char c in parts[p])
                {
                    if (GetForegroundWindow() != h) return "moved";
                    Char(c); Thread.Sleep(4);
                }
            }
            return "ok";
        }
    }
}
