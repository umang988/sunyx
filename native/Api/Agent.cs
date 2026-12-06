using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace LegionHub.Api;

// The background helper behind the Clipboard and Text shortcuts pages (src/agent.js), which in the
// Electron app was a separate PowerShell process. Here it is one thread of this app:
//   - it hears when the Windows clipboard changes, and whether the app that filled it marked the
//     content as private (password managers do);
//   - it expands text shortcuts. A low-level keyboard hook follows what is typed (raw input does,
//     in Legion Hub's own windows, which Windows keeps from the app's own hook); when the last
//     characters spell a shortcut it removes them and types the replacement in their place.
// Privacy: to compare against the shortcuts it keeps the last 96 typed characters, in memory only.
// It never stores keys and never reports them: OnClip and the status are all it ever says.
// The hook and clipboard code is the Electron helper's C#, kept as it was.
static class Agent
{
    // ------------------------------------------------------------------ the outside
    public static Action<bool, uint> OnClip;    // (private, pid of the program that filled the clipboard, 0 if unknown)
    public static Action OnChange;              // whenever Status() would answer differently

    static volatile string state = "off", error = "", hookError = "";
    static volatile bool hookOn;
    static bool want;
    static string[] table = [];
    static bool pausedWanted;
    static Thread loop;     // the helper thread that should be running
    static Thread alive;    // the one that is running, until it has fully closed
    static readonly object gate = new();

    public static JsonObject Status() => new() { ["state"] = state, ["error"] = error, ["hook"] = hookOn, ["hookError"] = hookError };

    static void Set(string s, string e = "") { state = s; error = e; OnChange?.Invoke(); }

    // on: whether the helper should run at all. shortcuts: (trigger, text) to expand; none leaves the keyboard alone.
    public static void Apply(bool on, IEnumerable<(string trigger, string text)> shortcuts)
    {
        var next = shortcuts.Select(s => s.trigger + "\u0000" + s.text).ToArray();
        lock (gate)
        {
            bool changed = !next.SequenceEqual(table);
            table = next;
            if (on != want) { want = on; if (on) StartLocked(); else StopLocked(); }
            else if (changed && hwnd != IntPtr.Zero) Post(() => SetTable(next));
        }
    }

    public static void Pause(bool p)
    {
        lock (gate)
        {
            if (p == pausedWanted) return;
            pausedWanted = p;
            if (hwnd != IntPtr.Zero) Post(() => { paused = p; if (p) len = 0; });
        }
    }

    public static void Retry() { lock (gate) if (want && loop == null) StartLocked(); }

    // For when the app is going away.
    public static void Kill() { lock (gate) { want = false; StopLocked(); } }

    static void StartLocked()
    {
        if (loop != null) return;
        Set("starting");
        if (alive != null) return;   // still closing: it starts the next one when it is done
        var t = new Thread(Loop) { IsBackground = true, Name = "Legion Hub helper", Priority = ThreadPriority.Highest };   // every key press waits for this thread
        t.SetApartmentState(ApartmentState.STA);
        loop = alive = t;
        t.Start();
    }

    static void StopLocked()
    {
        var t = loop;
        loop = null;
        if (t != null && hwnd != IntPtr.Zero) PostMessage(hwnd, WM_STOP, IntPtr.Zero, IntPtr.Zero);
        hookOn = false;
        Set("off");
    }

    static readonly ConcurrentQueue<Action> lines = new();
    static void Post(Action a) { lines.Enqueue(a); PostMessage(hwnd, WM_LINE, IntPtr.Zero, IntPtr.Zero); }

    // ------------------------------------------------------------------- Win32
    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    delegate IntPtr WndProcFn(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Explicit)] struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public INPUTUNION u; }
    [StructLayout(LayoutKind.Sequential)] struct RAWINPUTDEVICE { public ushort page, usage; public uint flags; public IntPtr target; }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; public uint priv; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASSEX { public int cbSize; public uint style; public IntPtr wndProc; public int clsExtra, wndExtra; public IntPtr instance, icon, cursor, background; public string menuName, className; public IntPtr iconSm; }

    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc fn, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, [Out] char[] buf, int size, uint flags, IntPtr layout);
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr h);
    [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] d, uint n, uint size);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr h, uint cmd, IntPtr data, ref uint size, uint header);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern ushort RegisterClassEx(ref WNDCLASSEX c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateWindowEx(int exStyle, string cls, string title, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr DefWindowProc(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG m);
    [DllImport("user32.dll")] static extern void PostQuitMessage(int code);

    const int WM_SEND = 0x8001, WM_LINE = 0x8002, WM_STOP = 0x8003;
    const int BATCH = 100;      // key events handed to Windows in one go
    const int LIMIT = 4000;     // ms an expansion may take before the keyboard is given back regardless
    static readonly IntPtr MAGIC = (IntPtr)0x4C4841;                 // marks the key events this helper sends
    static readonly int SIZE = Marshal.SizeOf<INPUT>();
    static readonly uint HEADER = (uint)(8 + 2 * IntPtr.Size);       // RAWINPUTHEADER

    static readonly HookProc proc = Hook;                            // kept here so they are never collected
    static readonly WndProcFn wndProc = WndProc;
    static ushort atom;
    static IntPtr hook = IntPtr.Zero, hwnd = IntPtr.Zero;
    static uint fExclude, fHistory;

    static string[] trig = [], text = [];
    static bool paused;
    static readonly char[] buf = new char[96]; static int len;       // what was typed last
    static readonly byte[] ks = new byte[256]; static readonly char[] tu = new char[8];
    static IntPtr lastFg = IntPtr.Zero;

    static bool busy, shifted; static int busySince, sent;           // an expansion being typed
    static IntPtr target = IntPtr.Zero;
    static readonly uint me = (uint)Environment.ProcessId;
    static bool hookHeard; static int hookAt;                        // the hook passed on a key the user pressed, and when
    static bool Mine() { GetWindowThreadProcessId(GetForegroundWindow(), out uint pid); return pid == me; }
    static readonly List<INPUT> queue = new();
    static readonly List<INPUT> held = new();
    static int lastHook, prevRaw, lastRehook;
    static readonly IntPtr raw = Marshal.AllocHGlobal(128);

    // ---- lifetime: a window nobody sees, receiving the clipboard and raw-input notices and this helper's own messages
    static void Loop()
    {
        var me = Thread.CurrentThread;
        try
        {
            var inst = GetModuleHandle(null);
            if (atom == 0)
            {
                var wc = new WNDCLASSEX { cbSize = Marshal.SizeOf<WNDCLASSEX>(), wndProc = Marshal.GetFunctionPointerForDelegate(wndProc), instance = inst, className = "LegionHubHelper" };
                atom = RegisterClassEx(ref wc);
                if (atom == 0) throw new InvalidOperationException($"Windows refused the helper window (error {Marshal.GetLastWin32Error()})");
            }
            hwnd = CreateWindowEx(0, "LegionHubHelper", "", 0, 0, 0, 0, 0, (IntPtr)(-3) /* HWND_MESSAGE */, IntPtr.Zero, inst, IntPtr.Zero);
            if (hwnd == IntPtr.Zero) throw new InvalidOperationException($"Windows refused the helper window (error {Marshal.GetLastWin32Error()})");
            fExclude = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
            fHistory = RegisterClipboardFormat("CanIncludeInClipboardHistory");
            AddClipboardFormatListener(hwnd);
        }
        catch (Exception e)
        {
            lock (gate) { alive = null; if (loop == me) { loop = null; Set("failed", e.Message); } }
            return;
        }
        // "ready": take the table and pause state as they are now.
        lock (gate)
        {
            if (loop != me)
            {
                RemoveClipboardFormatListener(hwnd); DestroyWindow(hwnd); hwnd = IntPtr.Zero;
                alive = null;
                if (want && loop == null) StartLocked();
                return;
            }
            var t = table; var p = pausedWanted;
            Post(() => { paused = p; SetTable(t); });
            Set("on");
        }
        while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref m); DispatchMessage(ref m); }
        SetHook(false);
        RemoveClipboardFormatListener(hwnd);
        DestroyWindow(hwnd);
        hwnd = IntPtr.Zero;
        while (lines.TryDequeue(out _)) { }
        // Asked to run again while this one was closing: start a fresh one.
        lock (gate) { alive = null; if (want && loop == null) StartLocked(); }
    }

    static IntPtr WndProc(IntPtr h, uint msg, IntPtr w, IntPtr l)
    {
        try
        {
            switch (msg)
            {
                case 0x031D: OnClipboard(); break;
                case 0x00FF: OnRaw(l); break;
                case WM_SEND: Pump(); return IntPtr.Zero;
                case WM_LINE: while (lines.TryDequeue(out var a)) a(); return IntPtr.Zero;
                case WM_STOP: PostQuitMessage(0); return IntPtr.Zero;
            }
        }
        catch { /* keep the helper running */ }
        return DefWindowProc(h, msg, w, l);
    }

    static void SetTable(string[] items)
    {
        List<string> t = new(), x = new();
        foreach (var item in items)
        {
            int i = item.IndexOf('\u0000');
            string a = item[..i], b = item[(i + 1)..];
            if (a.Length == 0 || a.Length > 64 || b.Length == 0) continue;
            t.Add(a.ToUpperInvariant()); x.Add(b);
        }
        Release();
        trig = t.ToArray(); text = x.ToArray(); len = 0;
        SetHook(trig.Length > 0);
    }

    static void HookState(bool on, string why = "") { hookOn = on; hookError = why; OnChange?.Invoke(); }

    // ---- clipboard
    static void OnClipboard()
    {
        bool priv = IsClipboardFormatAvailable(fExclude);
        if (!priv && IsClipboardFormatAvailable(fHistory))
        {
            priv = true;                                                 // if it cannot be read, treat it as private
            if (OpenClipboard(hwnd))
            {
                try
                {
                    IntPtr h = GetClipboardData(fHistory), p = h == IntPtr.Zero ? IntPtr.Zero : GlobalLock(h);
                    if (p != IntPtr.Zero) { priv = Marshal.ReadInt32(p) == 0; GlobalUnlock(h); }
                }
                finally { CloseClipboard(); }
            }
        }
        uint pid = 0; IntPtr owner = GetClipboardOwner();
        if (owner != IntPtr.Zero) GetWindowThreadProcessId(owner, out pid);
        OnClip?.Invoke(priv, pid);
    }

    // ---- keyboard hook
    static void SetHook(bool on)
    {
        if (on == (hook != IntPtr.Zero)) { if (on) HookState(true); return; }
        var d = new RAWINPUTDEVICE[2];
        d[0].page = 1; d[0].usage = 2; d[1].page = 1; d[1].usage = 6;  // mouse, keyboard
        if (on)
        {
            hook = SetWindowsHookEx(13, proc, GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero) { HookState(false, "Windows refused the keyboard hook (error " + Marshal.GetLastWin32Error() + ")"); return; }
            lastHook = Environment.TickCount; prevRaw = 0; len = 0;
            d[0].flags = d[1].flags = 0x100; d[0].target = d[1].target = hwnd;
            RegisterRawInputDevices(d, 2, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
            HookState(true);
        }
        else
        {
            Release();
            UnhookWindowsHookEx(hook); hook = IntPtr.Zero; len = 0;
            d[0].flags = d[1].flags = 1;
            RegisterRawInputDevices(d, 2, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
            HookState(false);
        }
    }

    // Raw input runs beside the hook and cannot slow typing down. It tells us three things the
    // hook cannot: that a mouse button went down (the caret may have moved, so what was typed
    // before no longer sits in front of it); what is typed into Legion Hub's own windows, because
    // Windows never calls a program's low-level hook for keys going to that same program; and that
    // keys are arriving elsewhere while the hook stays silent, which means Windows dropped the
    // hook and it has to be set again.
    static void OnRaw(IntPtr h)
    {
        uint size = 128, got = GetRawInputData(h, 0x10000003, raw, ref size, HEADER);
        if (got == 0 || got == 0xFFFFFFFF) return;
        int type = Marshal.ReadInt32(raw, 0);
        if (type == 0) { if ((Marshal.ReadInt16(raw, (int)HEADER + 4) & 0x0155) != 0) len = 0; }
        else if (type == 1 && Marshal.ReadIntPtr(raw, 8) != IntPtr.Zero)
        {
            int now = Environment.TickCount, at = (int)HEADER;                  // RAWKEYBOARD
            bool down = (Marshal.ReadInt16(raw, at + 2) & 1) == 0;              // RI_KEY_BREAK not set
            bool heard = hookHeard && now - hookAt < 1000;                      // the hook already had this key
            if (down) hookHeard = false;
            if (Mine())
            {
                // Typing into our own window: the key has already reached it, so a shortcut it
                // completes is removed whole (OnKey with swallowed false).
                lastHook = now;
                uint vk = (ushort)Marshal.ReadInt16(raw, at + 6), scan = (ushort)Marshal.ReadInt16(raw, at);
                if (down && !heard && !busy && hook != IntPtr.Zero && vk != 0xFF && !Filler(vk)) OnKey(vk, scan, false);
            }
            else if (hook != IntPtr.Zero && prevRaw != 0 && prevRaw - lastHook > 1500 && now - lastRehook > 10000)
            {
                lastRehook = now; lastHook = now;
                UnhookWindowsHookEx(hook);
                hook = SetWindowsHookEx(13, proc, GetModuleHandle(null), 0);
                if (hook != IntPtr.Zero) HookState(true); else HookState(false, "Windows dropped the keyboard hook");
            }
            prevRaw = now;
        }
    }

    static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
    static bool Modifier(uint vk) => (vk >= 0x10 && vk <= 0x12) || (vk >= 0xA0 && vk <= 0xA5) || vk == 0x14 || vk == 0x90 || vk == 0x91;
    // Keys other programs press only to keep something awake or to cancel a menu; they type nothing.
    static bool Filler(uint vk) => vk == 0xE8 || vk == 0x07 || vk == 0xFF || (vk >= 0x7C && vk <= 0x87);

    static IntPtr Hook(int code, IntPtr w, IntPtr l)
    {
        try
        {
            if (code == 0)
            {
                int msg = w.ToInt32();
                uint vk = (uint)Marshal.ReadInt32(l, 0), scan = (uint)Marshal.ReadInt32(l, 4), flags = (uint)Marshal.ReadInt32(l, 8);
                bool down = msg == 0x100 || msg == 0x104;
                if ((flags & 0x10) != 0)
                {
                    // Typed by a program. Never matched against the shortcuts; if another program
                    // typed text, what the user typed before is no longer what sits at the caret.
                    if (down && Marshal.ReadIntPtr(l, 16) != MAGIC && !Modifier(vk) && !Filler(vk)) len = 0;
                }
                else
                {
                    lastHook = Environment.TickCount;
                    if (busy && lastHook - busySince > LIMIT) Release();
                    // While a replacement is being typed, hold back the user's own keys and play them
                    // afterwards, so they cannot land in the middle of it.
                    if (busy) { held.Add(Key((ushort)vk, (ushort)scan, ((flags & 1) != 0 ? 1u : 0u) | (down ? 0u : 2u))); return (IntPtr)1; }
                    if (down && OnKey(vk, scan, true)) return (IntPtr)1;
                    if (down) { hookHeard = true; hookAt = lastHook; }
                }
            }
        }
        catch { len = 0; }
        return CallNextHookEx(hook, code, w, l);
    }

    // One key the user pressed. True when it completed a shortcut. swallowed: the caller keeps that
    // key from the app (the hook does; raw input comes too late to).
    static bool OnKey(uint vk, uint scan, bool swallowed)
    {
        IntPtr fg = GetForegroundWindow();
        if (fg != lastFg) { len = 0; lastFg = fg; }
        if (paused || trig.Length == 0) { len = 0; return false; }
        if (Modifier(vk)) return false;
        bool ctrl = Down(0x11), alt = Down(0x12);
        if (vk == 0x5B || vk == 0x5C || Down(0x5B) || Down(0x5C) || ctrl != alt) { len = 0; return false; }   // a keyboard shortcut, not typing
        if (vk == 0x08) { if (len > 0) len--; return false; }
        // Enter, Tab, Esc, arrows and the like: the caret leaves the text that was typed.
        if (vk == 0x0D || vk == 0x09 || vk == 0x1B || (vk >= 0x21 && vk <= 0x28) || vk == 0x2D || vk == 0x2E || vk == 0x5D || (vk >= 0x70 && vk <= 0x87)) { len = 0; return false; }
        Array.Clear(ks, 0, 256);
        if (Down(0x10)) ks[0x10] = 0x80;
        if (ctrl) { ks[0x11] = 0x80; ks[0x12] = 0x80; }                // Ctrl+Alt together is AltGr
        // Flag 4 leaves the keyboard's own state alone, so accents typed with dead keys keep working.
        int n = ToUnicodeEx(vk, scan, ks, tu, tu.Length, 4, GetKeyboardLayout(GetWindowThreadProcessId(fg, out _)));
        if (n <= 0) { if (n < 0) len = 0; return false; }
        for (int i = 0; i < n; i++)
        {
            if (tu[i] < ' ') { len = 0; return false; }
            if (len == buf.Length) { Array.Copy(buf, 24, buf, 0, len - 24); len -= 24; }
            buf[len++] = tu[i];
        }
        int hit = Match();
        if (hit < 0) return false;
        Fire(hit, fg, swallowed);
        return true;
    }

    // The longest shortcut the typed text ends with, ignoring case. A shortcut that starts with a
    // letter or digit does not count at the end of a longer word: "email1" stays quiet in "myemail1".
    static int Match()
    {
        int best = -1;
        for (int i = 0; i < trig.Length; i++)
        {
            string t = trig[i]; int n = t.Length, at = len - n, j = 0;
            if (at < 0 || (best >= 0 && n <= trig[best].Length)) continue;
            while (j < n && char.ToUpperInvariant(buf[at + j]) == t[j]) j++;
            if (j < n) continue;
            if (at > 0 && char.IsLetterOrDigit(t[0]) && char.IsLetterOrDigit(buf[at - 1])) continue;
            best = i;
        }
        return best;
    }

    static INPUT Key(ushort vk, ushort scan, uint flags)
    {
        var i = new INPUT { type = 1 };
        i.u.ki.vk = vk; i.u.ki.scan = scan; i.u.ki.flags = flags; i.u.ki.extra = MAGIC;
        return i;
    }
    static void Tap(ushort vk, ushort scan) { queue.Add(Key(vk, scan, 0)); queue.Add(Key(vk, scan, 2)); }

    // Queues the keys that turn the typed shortcut into its text. A swallowed key, the one that
    // completed the shortcut, never reached the app, so there is one character less to remove.
    static void Fire(int i, IntPtr fg, bool swallowed)
    {
        queue.Clear(); sent = 0;
        for (int k = trig[i].Length - (swallowed ? 1 : 0); k > 0; k--) Tap(0x08, 0x0E);
        foreach (char c in text[i])
        {
            if (c == '\r') continue;
            // A line break is typed as Shift+Enter: a plain Enter would send the message in a chat app.
            if (c == '\n') { queue.Add(Key(0x10, 0x2A, 0)); Tap(0x0D, 0x1C); queue.Add(Key(0x10, 0x2A, 2)); }
            else if (c == '\t') Tap(0x09, 0x0F);
            else { queue.Add(Key(0, c, 4)); queue.Add(Key(0, c, 6)); }
        }
        len = 0; target = fg; busy = true; busySince = Environment.TickCount;
        PostMessage(hwnd, WM_SEND, IntPtr.Zero, IntPtr.Zero);
    }

    // Types the next part. Stops if the user has moved to another window: the text belongs
    // where the shortcut was typed and nowhere else.
    static void Pump()
    {
        if (!busy) return;
        int n = Math.Min(BATCH, queue.Count - sent);
        bool go = n > 0 && GetForegroundWindow() == target && Environment.TickCount - busySince < LIMIT;
        if (go)
        {
            var part = new INPUT[n]; queue.CopyTo(sent, part, 0, n);
            for (int i = 0; i < n; i++) if (part[i].u.ki.vk == 0x10) shifted = (part[i].u.ki.flags & 2) == 0;
            go = SendInput((uint)n, part, SIZE) == (uint)n; sent += n;
        }
        if (go && sent < queue.Count) PostMessage(hwnd, WM_SEND, IntPtr.Zero, IntPtr.Zero); else Release();
    }

    // Ends an expansion, finished or not, and gives the user's held-back keys to the app.
    static void Release()
    {
        queue.Clear(); sent = 0; len = 0;
        if (shifted) held.Insert(0, Key(0x10, 0x2A, 2));
        shifted = false;
        if (held.Count > 0) { var h = held.ToArray(); held.Clear(); SendInput((uint)h.Length, h, SIZE); }
        busy = false;
    }
}
