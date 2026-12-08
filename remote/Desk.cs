using System.IO;
using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace Sunyx.Remote;

// The screen and the input, on one thread of their own. Before each job that thread moves to the desktop that
// has the keyboard now: the user's desktop, or (running as SYSTEM) the sign-in and lock screens and the
// administrator prompts. Captures use GDI, which sees what Windows has composed; frames are JPEG.
// With a fake screen (the --console test copy) nothing is captured and no input reaches Windows: a drawn test
// screen lists what the phone sent instead.
static class Desk
{
    public sealed class Frame
    {
        public byte[] Jpeg;            // null: nothing changed since the frame the caller has
        public ulong Hash;
        public int W, H, ScreenW, ScreenH;
        public double CursorX = -1, CursorY = -1;   // 0..1 across the display, -1 when the pointer is elsewhere
        public string Desk;
    }

    public sealed record Mon(int X, int Y, int W, int H, bool Primary);

    // Width cap and JPEG quality for the phone's three choices: fast, balanced, sharp.
    static readonly (int maxW, long q)[] Qualities = { (1024, 55), (1440, 70), (1920, 82) };

    static readonly BlockingCollection<Action> work = new(new ConcurrentQueue<Action>());
    static bool fake;
    static IntPtr desk;
    static volatile string deskName = "Default";
    static volatile List<Mon> mons = new() { new Mon(0, 0, 1600, 1000, true) };

    public static string Name => deskName;

    public static void Start(bool fakeScreen)
    {
        fake = fakeScreen;
        var t = new Thread(Loop) { IsBackground = true, Name = "desk" };
        t.Start();
        if (!fake) Post(() => mons = Monitors());
    }

    static void Loop()
    {
        foreach (var a in work.GetConsumingEnumerable())
        {
            try { if (!fake) Follow(); a(); }
            catch (Exception e) { Log.Write("desk: " + e.Message); }
        }
    }

    static Task<T> On<T>(Func<T> f)
    {
        var t = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        work.Add(() => { try { t.SetResult(f()); } catch (Exception e) { t.SetException(e); } });
        return t.Task;
    }

    static void Post(Action a) { if (work.Count < 1000) work.Add(a); }

    // ---- the desktop that has the keyboard
    static void Follow()
    {
        const uint GENERIC_ALL = 0x10000000, MAXIMUM_ALLOWED = 0x02000000;
        var h = W.OpenInputDesktop(0, false, GENERIC_ALL);
        if (h == IntPtr.Zero) h = W.OpenInputDesktop(0, false, MAXIMUM_ALLOWED);
        if (h == IntPtr.Zero) return;   // not allowed (a test copy at the lock screen): stay where we are
        var name = DesktopName(h);
        if (desk != IntPtr.Zero && name == deskName) { W.CloseDesktop(h); return; }
        if (W.SetThreadDesktop(h))
        {
            if (desk != IntPtr.Zero) W.CloseDesktop(desk);
            desk = h;
            if (name != deskName) Log.Write("desktop: " + name);
            deskName = name;
            FreeGdi();
            mons = Monitors();
        }
        else W.CloseDesktop(h);
    }

    static string DesktopName(IntPtr h)
    {
        var buf = new char[256];
        return W.GetUserObjectInformation(h, 2 /* UOI_NAME */, buf, buf.Length * 2, out _) ? new string(buf).TrimEnd('\0') : "";
    }

    static List<Mon> Monitors()
    {
        var list = new List<Mon>();
        W.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr dc, ref W.RECT r, IntPtr d) =>
        {
            var mi = new W.MONITORINFOEX { Size = Marshal.SizeOf<W.MONITORINFOEX>() };
            if (W.GetMonitorInfo(m, ref mi))
                list.Add(new Mon(mi.Monitor.Left, mi.Monitor.Top, mi.Monitor.Right - mi.Monitor.Left, mi.Monitor.Bottom - mi.Monitor.Top, (mi.Flags & 1) != 0));
            return true;
        }, IntPtr.Zero);
        if (list.Count == 0) list.Add(new Mon(0, 0, Math.Max(1, W.GetSystemMetrics(0)), Math.Max(1, W.GetSystemMetrics(1)), true));
        return list.OrderByDescending(m => m.Primary).ThenBy(m => m.X).ToList();
    }

    public static JsonArray MonitorList() => new(mons.Select(m => (JsonNode)new JsonObject { ["w"] = m.W, ["h"] = m.H, ["primary"] = m.Primary }).ToArray());

    static Mon Pick(int i) { var l = mons; return l[Math.Clamp(i, 0, l.Count - 1)]; }

    // ---- capture
    public static Task<Frame> Grab(int quality, int monitor, ulong last) => On(() => fake ? FakeFrame(quality, last) : Capture(quality, monitor, last));

    static IntPtr memDC, dib, dibBits, oldObj;
    static int dibW, dibH;

    static void FreeGdi()
    {
        if (memDC != IntPtr.Zero) { W.SelectObject(memDC, oldObj); W.DeleteDC(memDC); memDC = IntPtr.Zero; }
        if (dib != IntPtr.Zero) { W.DeleteObject(dib); dib = IntPtr.Zero; }
        dibW = dibH = 0;
    }

    static Frame Capture(int quality, int monitor, ulong last)
    {
        mons = Monitors();
        var m = Pick(monitor);
        var (maxW, q) = Qualities[Math.Clamp(quality, 0, 2)];
        double scale = Math.Min(1.0, (double)maxW / m.W);
        int tw = Math.Max(2, (int)Math.Round(m.W * scale)) & ~1, th = Math.Max(2, (int)Math.Round(m.H * scale)) & ~1;
        var screen = W.GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero) throw new InvalidOperationException("the screen cannot be read on this desktop");
        try
        {
            if (memDC == IntPtr.Zero || tw != dibW || th != dibH)
            {
                FreeGdi();
                memDC = W.CreateCompatibleDC(screen);
                var bi = new W.BITMAPINFOHEADER { Size = 40, Width = tw, Height = -th, Planes = 1, BitCount = 32 };
                dib = W.CreateDIBSection(screen, ref bi, 0, out dibBits, IntPtr.Zero, 0);
                if (dib == IntPtr.Zero) { W.DeleteDC(memDC); memDC = IntPtr.Zero; throw new InvalidOperationException("no memory for the screen"); }
                oldObj = W.SelectObject(memDC, dib);
                dibW = tw; dibH = th;
            }
            const uint SRCCOPY = 0x00CC0020, CAPTUREBLT = 0x40000000;
            if (tw == m.W && th == m.H) W.BitBlt(memDC, 0, 0, tw, th, screen, m.X, m.Y, SRCCOPY | CAPTUREBLT);
            else
            {
                W.SetStretchBltMode(memDC, 4);   // HALFTONE: smooth when made smaller
                W.SetBrushOrgEx(memDC, 0, 0, IntPtr.Zero);
                W.StretchBlt(memDC, 0, 0, tw, th, screen, m.X, m.Y, m.W, m.H, SRCCOPY | CAPTUREBLT);
            }
        }
        finally { W.ReleaseDC(IntPtr.Zero, screen); }

        var f = new Frame { W = tw, H = th, ScreenW = m.W, ScreenH = m.H, Desk = deskName };
        DrawCursor(m, scale, f);
        f.Hash = Hash(dibBits, tw * th * 4);
        if (f.Hash != last) f.Jpeg = Encode(dibBits, tw, th, q);
        return f;
    }

    [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int Type, Width, Height, WidthBytes; public short Planes, BitsPixel; public IntPtr Bits; }
    [DllImport("gdi32.dll")] static extern int GetObject(IntPtr obj, int size, out BITMAP bm);

    // The pointer is not part of what GDI captures: draw it in, at the frame's scale (never smaller than 60%).
    static void DrawCursor(Mon m, double scale, Frame f)
    {
        var ci = new W.CURSORINFO { Size = Marshal.SizeOf<W.CURSORINFO>() };
        if (!W.GetCursorInfo(ref ci)) return;
        f.CursorX = (ci.Pos.X - m.X) / (double)m.W;
        f.CursorY = (ci.Pos.Y - m.Y) / (double)m.H;
        if (f.CursorX < 0 || f.CursorX >= 1 || f.CursorY < 0 || f.CursorY >= 1) { f.CursorX = f.CursorY = -1; return; }
        if ((ci.Flags & 1) == 0 || ci.Cursor == IntPtr.Zero) return;   // hidden (typing, a game)
        int hx = 0, hy = 0, size = 32;
        if (W.GetIconInfo(ci.Cursor, out var ii))
        {
            hx = ii.HotX; hy = ii.HotY;
            if (GetObject(ii.Mask, Marshal.SizeOf<BITMAP>(), out var bm) != 0 && bm.Width > 0) size = bm.Width;
            if (ii.Mask != IntPtr.Zero) W.DeleteObject(ii.Mask);
            if (ii.Color != IntPtr.Zero) W.DeleteObject(ii.Color);
        }
        double cs = Math.Max(0.6, scale);
        int d = (int)Math.Round(size * cs);
        W.DrawIconEx(memDC, (int)Math.Round((ci.Pos.X - m.X) * scale - hx * cs), (int)Math.Round((ci.Pos.Y - m.Y) * scale - hy * cs), ci.Cursor, d, d, 0, IntPtr.Zero, 3);
    }

    static unsafe ulong Hash(IntPtr p, int bytes)
    {
        ulong h = 14695981039346656037;
        foreach (var v in new ReadOnlySpan<ulong>((void*)p, bytes / 8)) h = (h ^ v) * 1099511628211;
        return h == 0 ? 1 : h;
    }

    static readonly ImageCodecInfo JpegCodec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);

    static byte[] Encode(IntPtr bits, int w, int h, long q)
    {
        using var bmp = new Bitmap(w, h, w * 4, PixelFormat.Format32bppRgb, bits);
        return Encode(bmp, q);
    }

    static byte[] Encode(Bitmap bmp, long q)
    {
        using var ms = new MemoryStream(bmp.Width * bmp.Height / 5);
        using var ep = new EncoderParameters(1);
        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, q);
        bmp.Save(ms, JpegCodec, ep);
        return ms.ToArray();
    }

    // ---- input from the phone
    // x and y are 0..1 across the display the phone is showing (mon).
    public static void Input(JsonObject m, int monitor)
    {
        var t = m["t"]?.ToString();
        if (t is not ("mm" or "md" or "mu" or "click" or "rel" or "wheel" or "text" or "key")) return;
        Post(() => { if (fake) FakeInput(t, m); else Do(t, m, monitor); });
    }

    static double N(JsonObject m, string k) { try { return m[k]?.GetValue<double>() ?? double.NaN; } catch { return double.NaN; } }
    static int I(JsonObject m, string k, int def = 0) { var d = N(m, k); return double.IsNaN(d) ? def : (int)Math.Clamp(Math.Round(d), -100000, 100000); }

    static void Do(string t, JsonObject m, int monitor)
    {
        switch (t)
        {
            case "mm": MoveTo(N(m, "x"), N(m, "y"), monitor); break;
            case "md": Button(I(m, "b"), true); break;
            case "mu": Button(I(m, "b"), false); break;
            case "click":
                if (!double.IsNaN(N(m, "x"))) MoveTo(N(m, "x"), N(m, "y"), monitor);
                for (int i = 0, n = Math.Clamp(I(m, "n", 1), 1, 3); i < n; i++) { Button(I(m, "b"), true); Button(I(m, "b"), false); }
                break;
            case "rel": MoveBy(N(m, "dx"), N(m, "dy")); break;
            case "wheel": Wheel(I(m, "dy"), I(m, "dx")); break;
            case "text": Text(m["s"]?.ToString()); break;
            case "key": Key(m["k"]?.ToString(), m["mods"] as JsonArray); break;
        }
    }

    const uint MOVE = 0x1, ABSOLUTE = 0x8000, VIRTUALDESK = 0x4000;

    static void MoveTo(double x, double y, int monitor)
    {
        if (double.IsNaN(x) || double.IsNaN(y)) return;
        var mo = Pick(monitor);
        Abs(mo.X + (int)Math.Round(Math.Clamp(x, 0, 1) * (mo.W - 1)), mo.Y + (int)Math.Round(Math.Clamp(y, 0, 1) * (mo.H - 1)));
    }

    static void MoveBy(double dx, double dy)
    {
        if (double.IsNaN(dx) || double.IsNaN(dy) || !W.GetCursorPos(out var p)) return;
        Abs(p.X + (int)Math.Round(dx), p.Y + (int)Math.Round(dy));
    }

    // A move to a point in screen pixels, through SendInput's 0..65535 scale across all displays.
    static void Abs(int px, int py)
    {
        int vx = W.GetSystemMetrics(76), vy = W.GetSystemMetrics(77), vw = Math.Max(2, W.GetSystemMetrics(78)), vh = Math.Max(2, W.GetSystemMetrics(79));
        px = Math.Clamp(px, vx, vx + vw - 1); py = Math.Clamp(py, vy, vy + vh - 1);
        int nx = (int)Math.Round((px - vx) * 65535.0 / (vw - 1)), ny = (int)Math.Round((py - vy) * 65535.0 / (vh - 1));
        Send(MouseIn(nx, ny, 0, MOVE | ABSOLUTE | VIRTUALDESK));
    }

    static void Button(int b, bool down)
    {
        uint f = b switch { 1 => down ? 0x8u : 0x10u, 2 => down ? 0x20u : 0x40u, _ => down ? 0x2u : 0x4u };
        Send(MouseIn(0, 0, 0, f));
    }

    static void Wheel(int dy, int dx)
    {
        if (dy != 0) Send(MouseIn(0, 0, Math.Clamp(dy, -2400, 2400), 0x800));
        if (dx != 0) Send(MouseIn(0, 0, Math.Clamp(dx, -2400, 2400), 0x1000));
    }

    static W.INPUT MouseIn(int x, int y, int data, uint flags) => new() { Type = 0, U = new W.InputUnion { Mouse = new W.MOUSEINPUT { Dx = x, Dy = y, Data = data, Flags = flags } } };

    static W.INPUT KeyIn(ushort vk, bool up, bool unicode = false, char ch = '\0')
    {
        if (unicode) return new() { Type = 1, U = new W.InputUnion { Key = new W.KEYBDINPUT { Vk = 0, Scan = ch, Flags = 0x4 | (up ? 0x2u : 0) } } };
        uint flags = (up ? 0x2u : 0) | (Extended(vk) ? 0x1u : 0);
        return new() { Type = 1, U = new W.InputUnion { Key = new W.KEYBDINPUT { Vk = vk, Scan = (ushort)W.MapVirtualKey(vk, 0), Flags = flags } } };
    }

    static bool Extended(ushort vk) => vk is >= 0x21 and <= 0x2E or 0x5B or 0x5C or 0x5D or 0x6F or 0x90 or >= 0xA6 and <= 0xB7 or 0xA3 or 0xA5;

    static void Send(params W.INPUT[] ins)
    {
        if (ins.Length == 0) return;
        if (W.SendInput((uint)ins.Length, ins, Marshal.SizeOf<W.INPUT>()) == 0) Log.Write($"input refused on {deskName} ({Marshal.GetLastWin32Error()})");
    }

    // Text as typed characters, whatever the keyboard layout. A new line is Enter.
    static void Text(string s)
    {
        if (string.IsNullOrEmpty(s)) return;
        if (s.Length > 2000) s = s[..2000];
        var list = new List<W.INPUT>();
        foreach (var c in s)
        {
            if (c == '\n') { list.Add(KeyIn(0x0D, false)); list.Add(KeyIn(0x0D, true)); }
            else if (c == '\r') continue;
            else if (c == '\t') { list.Add(KeyIn(0x09, false)); list.Add(KeyIn(0x09, true)); }
            else { list.Add(KeyIn(0, false, true, c)); list.Add(KeyIn(0, true, true, c)); }
        }
        Send(list.ToArray());
    }

    static readonly Dictionary<string, ushort> Keys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Enter"] = 0x0D, ["Backspace"] = 0x08, ["Tab"] = 0x09, ["Escape"] = 0x1B, ["Esc"] = 0x1B, ["Space"] = 0x20,
        ["PageUp"] = 0x21, ["PageDown"] = 0x22, ["End"] = 0x23, ["Home"] = 0x24, ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28,
        ["PrintScreen"] = 0x2C, ["Insert"] = 0x2D, ["Delete"] = 0x2E, ["Win"] = 0x5B, ["Menu"] = 0x5D,
        ["Ctrl"] = 0x11, ["Alt"] = 0x12, ["Shift"] = 0x10,
        ["VolumeMute"] = 0xAD, ["VolumeDown"] = 0xAE, ["VolumeUp"] = 0xAF, ["MediaNext"] = 0xB0, ["MediaPrev"] = 0xB1, ["MediaStop"] = 0xB2, ["MediaPlay"] = 0xB3,
    };

    static ushort Vk(string k)
    {
        if (string.IsNullOrEmpty(k)) return 0;
        if (Keys.TryGetValue(k, out var v)) return v;
        if (k.Length == 1 && char.IsAsciiLetterOrDigit(k[0])) return char.ToUpperInvariant(k[0]);
        if (k.Length is 2 or 3 && (k[0] == 'F' || k[0] == 'f') && int.TryParse(k[1..], out var n) && n is >= 1 and <= 12) return (ushort)(0x6F + n);
        return 0;
    }

    // A key with modifiers held: { k: "C", mods: ["ctrl"] } is Ctrl+C.
    public static void Key(string k, JsonArray mods)
    {
        ushort vk = Vk(k);
        if (vk == 0) return;
        var held = (mods ?? new JsonArray()).Select(x => Vk(x?.ToString())).Where(x => x is 0x11 or 0x12 or 0x10 or 0x5B).Distinct().ToList();
        var list = new List<W.INPUT>();
        foreach (var h in held) list.Add(KeyIn(h, false));
        list.Add(KeyIn(vk, false));
        list.Add(KeyIn(vk, true));
        for (int i = held.Count - 1; i >= 0; i--) list.Add(KeyIn(held[i], true));
        Send(list.ToArray());
    }

    // A media or volume key, for the controls.
    public static Task Press(string k) => On(() => { if (fake) FakeInput("key", new JsonObject { ["k"] = k }); else Key(k, null); return true; });

    public static Task<bool> Lock() => On(() => fake || W.LockWorkStation());

    public static Task<bool> ScreenOff() => On(() => fake || W.PostMessage((IntPtr)0xffff, 0x0112, (IntPtr)0xF170, (IntPtr)2));

    // ---- the test screen
    static readonly List<string> fakeLog = new();
    static double fakeX = 0.5, fakeY = 0.5;
    static bool fakeDown;
    static int fakeChange;

    static void FakeInput(string t, JsonObject m)
    {
        string Fmt(double v) => double.IsNaN(v) ? "?" : v.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
        string btn = I(m, "b") switch { 1 => "right", 2 => "middle", _ => "left" };
        string line = null;
        switch (t)
        {
            case "mm": fakeX = Math.Clamp(N(m, "x"), 0, 1); fakeY = Math.Clamp(N(m, "y"), 0, 1); break;
            case "md": fakeDown = true; line = $"{btn} button down at {Fmt(fakeX)}, {Fmt(fakeY)}"; break;
            case "mu": fakeDown = false; line = $"{btn} button up at {Fmt(fakeX)}, {Fmt(fakeY)}"; break;
            case "click":
                if (!double.IsNaN(N(m, "x"))) { fakeX = Math.Clamp(N(m, "x"), 0, 1); fakeY = Math.Clamp(N(m, "y"), 0, 1); }
                line = $"{btn} click{(I(m, "n", 1) > 1 ? " x" + I(m, "n", 1) : "")} at {Fmt(fakeX)}, {Fmt(fakeY)}"; break;
            case "rel": fakeX = Math.Clamp(fakeX + N(m, "dx") / 1600, 0, 1); fakeY = Math.Clamp(fakeY + N(m, "dy") / 1000, 0, 1); break;
            case "wheel": line = $"scroll {I(m, "dy")}{(I(m, "dx") != 0 ? $", sideways {I(m, "dx")}" : "")}"; break;
            case "text": line = $"typed \"{m["s"]}\""; break;
            case "key":
                var mods = (m["mods"] as JsonArray)?.Select(x => x?.ToString()).Where(x => !string.IsNullOrEmpty(x)) ?? Enumerable.Empty<string>();
                line = "key " + string.Join("+", mods.Append(m["k"]?.ToString())); break;
        }
        if (line != null)
        {
            lock (fakeLog) { fakeLog.Add(line); if (fakeLog.Count > 9) fakeLog.RemoveAt(0); }
            Log.Write("test input: " + line);
        }
        fakeChange++;
    }

    static Frame FakeFrame(int quality, ulong last)
    {
        const int SW = 1600, SH = 1000;
        long second = DateTimeOffset.Now.ToUnixTimeSeconds();
        ulong state = (ulong)(second * 1000003 + fakeChange * 7919 + quality);
        var f = new Frame { W = SW, H = SH, ScreenW = SW, ScreenH = SH, CursorX = fakeX, CursorY = fakeY, Desk = "Test", Hash = state == 0 ? 1 : state };
        if (f.Hash == last) return f;
        var (maxW, q) = Qualities[Math.Clamp(quality, 0, 2)];
        double s = Math.Min(1.0, (double)maxW / SW);
        f.W = (int)(SW * s) & ~1; f.H = (int)(SH * s) & ~1;
        using var bmp = new Bitmap(f.W, f.H, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform((float)s, (float)s);
            using (var bg = new LinearGradientBrush(new Rectangle(0, 0, SW, SH), Color.FromArgb(18, 21, 29), Color.FromArgb(10, 12, 18), 90f)) g.FillRectangle(bg, 0, 0, SW, SH);
            using (var grid = new Pen(Color.FromArgb(34, 40, 56)))
                for (int x = 0; x <= SW; x += 100) { g.DrawLine(grid, x, 0, x, SH); if (x <= SH) g.DrawLine(grid, 0, x, SW, x); }
            var rgb = new[] { Color.FromArgb(255, 40, 90), Color.FromArgb(255, 190, 40), Color.FromArgb(40, 255, 140), Color.FromArgb(40, 190, 255), Color.FromArgb(150, 80, 255) };
            for (int i = 0; i < 5; i++) using (var b = new SolidBrush(rgb[i])) g.FillRectangle(b, 80 + i * 60, 80, 60, 8);
            using var big = new Font("Segoe UI Semibold", 44f, GraphicsUnit.Pixel);
            using var mid = new Font("Segoe UI", 26f, GraphicsUnit.Pixel);
            using var mono = new Font("Consolas", 24f, GraphicsUnit.Pixel);
            using var text = new SolidBrush(Color.FromArgb(233, 236, 243));
            using var dim = new SolidBrush(Color.FromArgb(138, 147, 168));
            g.DrawString("Sunyx Remote test screen", big, text, 76, 110);
            g.DrawString("A test copy: nothing on the laptop is clicked or typed into. What the phone sends is listed here.", mid, dim, 80, 175);
            g.DrawString(DateTime.Now.ToString("HH:mm:ss"), big, text, SW - 300, 110);
            g.DrawString("Corners", mid, dim, 80, 260);
            using (var corner = new SolidBrush(Color.FromArgb(141, 155, 255)))
            {
                g.FillRectangle(corner, 0, 0, 24, 24); g.FillRectangle(corner, SW - 24, 0, 24, 24);
                g.FillRectangle(corner, 0, SH - 24, 24, 24); g.FillRectangle(corner, SW - 24, SH - 24, 24, 24);
            }
            string[] lines;
            lock (fakeLog) lines = fakeLog.ToArray();
            g.DrawString("Last input", mid, dim, 80, 330);
            for (int i = 0; i < lines.Length; i++) g.DrawString(lines[i], mono, text, 80, 375 + i * 40);
            float px = (float)(fakeX * SW), py = (float)(fakeY * SH);
            using (var ring = new Pen(fakeDown ? Color.FromArgb(40, 224, 138) : Color.White, 4f)) g.DrawEllipse(ring, px - 18, py - 18, 36, 36);
            using (var dot = new SolidBrush(fakeDown ? Color.FromArgb(40, 224, 138) : Color.White)) g.FillEllipse(dot, px - 5, py - 5, 10, 10);
        }
        f.Jpeg = Encode(bmp, q);
        return f;
    }
}
