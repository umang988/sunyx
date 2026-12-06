// Sunyx Overlay (LegionOverlay.exe; Legion Overlay until 2026-12-06): a small click-through stats panel that sits on top of games.
//
// It is its own little program on purpose. Legion Hub (Electron) costs hundreds of MB while it is
// open; this costs a few tens, so Legion Hub only starts it and writes its settings file and can
// then be closed while playing.
//
// FPS is read from Windows' own frame events (ETW). Nothing is injected into the game, so it is
// safe with anti-cheat. Listening to those events needs administrator rights (or membership of the
// "Performance Log Users" group); without them every other reading still works.
//
// Built by build.cmd with the C# compiler that ships with Windows, so this file must stay C# 5:
// no string interpolation, no "?.", no "out var", no expression-bodied members.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("Sunyx Overlay")]
[assembly: System.Reflection.AssemblyProduct("Sunyx")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.0.0")]

namespace LegionOverlay
{
    // ------------------------------------------------------------------ program
    static class Program
    {
        public const string WindowTitle = "LegionOverlayWindow";
        public static readonly uint QuitMessage = Native.RegisterWindowMessage("LegionOverlay.Quit");

        public static bool IsAdmin()
        {
            try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
            catch { return false; }
        }

        [STAThread]
        static int Main(string[] args)
        {
            // Per-monitor DPI aware, so the panel is positioned in real pixels and its text stays sharp.
            try { Native.SetProcessDpiAwareness(2); } catch { }
            string cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "";
            try
            {
                if (cmd == "--quit") return Quit();
                if (cmd == "--snapshot" && args.Length > 1) return SnapshotTo(args);
                if (cmd == "--selftest" && args.Length > 2) return SelfTest(int.Parse(args[1], CultureInfo.InvariantCulture), args[2]);
            }
            catch (Exception ex) { Log.Write(ex.ToString()); return 1; }

            Mutex single = null;
            try
            {
                // A copy that is restarting itself as administrator needs a moment to leave.
                single = new Mutex(false, "Local\\LegionOverlay.Single");
                bool mine;
                try { mine = single.WaitOne(3000); } catch (AbandonedMutexException) { mine = true; }
                if (!mine) return 2;
            }
            catch (UnauthorizedAccessException) { return 2; }   // an elevated copy is already running

            try { Application.Run(new OverlayApp()); }
            catch (Exception ex) { Log.Write(ex.ToString()); return 1; }
            finally { try { single.ReleaseMutex(); } catch { } }
            return 0;
        }

        // Asks the running copy to leave. Works from a normal process to an elevated one,
        // because the window lets this one message through (see OverlayApp).
        static int Quit()
        {
            IntPtr h = Native.FindWindow(null, WindowTitle);
            if (h != IntPtr.Zero) Native.PostMessage(h, QuitMessage, IntPtr.Zero, IntPtr.Zero);
            return 0;
        }

        // --snapshot <file.png> [--demo] [--zoom N]: draws the panel once with the saved settings.
        // --demo, for the preview inside Legion Hub, shows typical in-game figures straight away
        // (only the card's name and memory size are real); without it the current readings are used.
        static int SnapshotTo(string[] args)
        {
            bool demo = Array.IndexOf(args, "--demo") > 0;
            double zoom = 1;
            int z = Array.IndexOf(args, "--zoom");
            if (z > 0 && z + 1 < args.Length) zoom = Math.Max(0.5, Math.Min(4, double.Parse(args[z + 1], CultureInfo.InvariantCulture)));
            Config c = Config.Load();
            Snapshot s = new Snapshot();
            Sensors sensors = new Sensors();
            if (demo)
            {
                sensors.Sample(s, new Config());     // RAM size, card name and memory size
                s.FpsState = "ok"; s.Fps = 144; s.Low = 117;
                s.Cpu = 38; s.CpuTemp = 76; s.Fan1 = 4300; s.Fan2 = 4500; s.RamUsed = Math.Min(15.2, s.RamTotal * 0.6);
                if (s.GpuOk) { s.GpuUse = 97; s.GpuTemp = 72; s.GpuWatts = 118; s.VramUsed = Math.Min(7.8, s.VramTotal * 0.65); }
            }
            else
            {
                sensors.Sample(s, c);
                Thread.Sleep(350);      // processor load is a difference between two readings
                sensors.Sample(s, c);
                s.FpsState = Program.IsAdmin() ? "ok" : "denied";
            }
            using (Bitmap b = Painter.Render(s, c, zoom)) b.Save(args[1], ImageFormat.Png);
            return 0;
        }

        // --selftest <seconds> <file.txt>: listens for frame events and writes down what it saw.
        static int SelfTest(int seconds, string file)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("admin=" + (IsAdmin() ? 1 : 0));
            Config c = new Config();
            foreach (string f in Config.Flags) c.Set(f, "1");
            Snapshot s = new Snapshot();
            Sensors sensors = new Sensors();
            sensors.Sample(s, c);
            FrameTrace trace = new FrameTrace();
            trace.CountAll = true;
            string state = trace.Start();
            sb.AppendLine("trace=" + state);
            if (IsAdmin()) { Lenovo.Wanted = true; Lenovo.Start(); }
            Thread.Sleep(Math.Max(1, seconds) * 1000);
            sensors.Sample(s, c);
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "cpu={0}% cpuTemp={1} ram={2:0.0}/{3:0.0}GB fans={4},{5}", s.Cpu, s.CpuTemp, s.RamUsed, s.RamTotal, s.Fan1, s.Fan2));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "gpu={0} name={1} use={2}% temp={3} vram={4:0.00}/{5:0.00}GB watts={6:0.0}", s.GpuOk ? "ok" : "none", s.GpuName, s.GpuUse, s.GpuTemp, s.VramUsed, s.VramTotal, s.GpuWatts));
            if (state == "ok")
            {
                int best = 0, bestCount = 0;
                foreach (KeyValuePair<int, int[]> p in trace.Totals())
                {
                    string name = "?";
                    try { name = Process.GetProcessById(p.Key).ProcessName; } catch { }
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "pid={0} name={1} presents/s={2:0.0} kernelPresents/s={3:0.0}", p.Key, name, p.Value[0] / (double)seconds, p.Value[1] / (double)seconds));
                    int n = Math.Max(p.Value[0], p.Value[1]);
                    if (n > bestCount && name != "dwm") { bestCount = n; best = p.Key; }
                }
                sb.AppendLine("events=" + trace.Events);
                if (best != 0)
                {
                    trace.SetTarget(best);
                    Thread.Sleep(3500);
                    double fps, low;
                    bool has = trace.Read(out fps, out low);
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "tracked pid={0} has={1} fps={2:0.0} low={3:0.0}", best, has, fps, low));
                }
            }
            trace.Stop();
            File.WriteAllText(file, sb.ToString());
            return 0;
        }
    }

    static class Log
    {
        public static void Write(string text)
        {
            try
            {
                Directory.CreateDirectory(Paths.Dir);
                string f = Path.Combine(Paths.Dir, "error.log");
                if (File.Exists(f) && new FileInfo(f).Length > 200000) File.Delete(f);
                File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ", CultureInfo.InvariantCulture) + text + Environment.NewLine);
            }
            catch { }
        }
    }

    static class Paths
    {
        // LEGION_OVERLAY_DIR lets a test run keep its settings away from the real ones.
        public static string Dir
        {
            get
            {
                string d = Environment.GetEnvironmentVariable("LEGION_OVERLAY_DIR");
                return string.IsNullOrEmpty(d) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LegionOverlay") : d;
            }
        }
        public static string Config { get { return Path.Combine(Dir, "config.ini"); } }
        public static string Status { get { return Path.Combine(Dir, "status.ini"); } }
    }

    // ----------------------------------------------------------------- settings
    // A plain key=value file, written by Legion Hub and by the tray menu here. src/overlay.js keeps the same list.
    sealed class Config
    {
        public static readonly string[] Flags = { "enabled", "fps", "low", "gpu", "vram", "power", "cpu", "ram", "fans", "clock", "name" };
        static readonly string[] Order = { "enabled", "show", "corner", "layout", "scale", "opacity", "hotkey", "fps", "low", "gpu", "vram", "power", "cpu", "ram", "fans", "clock", "name" };
        readonly Dictionary<string, string> v = new Dictionary<string, string>();
        public DateTime Stamp = DateTime.MinValue;

        public Config()
        {
            v["enabled"] = "1";
            v["show"] = "auto";          // auto: only over a full-screen game, always: all the time
            v["corner"] = "tr";          // tl tr bl br
            v["layout"] = "v";           // v: panel, h: one-line strip
            v["scale"] = "1";
            v["opacity"] = "65";         // darkness of the panel behind the text, in percent
            v["hotkey"] = "Ctrl+Shift+F10";
            v["fps"] = "1"; v["low"] = "1"; v["gpu"] = "1"; v["vram"] = "1"; v["power"] = "0";
            v["cpu"] = "1"; v["ram"] = "1"; v["fans"] = "0"; v["clock"] = "0"; v["name"] = "1";
        }

        public string Get(string k) { return v[k]; }
        public bool On(string k) { return v[k] == "1"; }
        public double Scale { get { return double.Parse(v["scale"], CultureInfo.InvariantCulture); } }
        public int Opacity { get { return int.Parse(v["opacity"], CultureInfo.InvariantCulture); } }
        public void Set(string k, string val) { if (v.ContainsKey(k) && Valid(k, val)) v[k] = val; }

        static bool Valid(string k, string val)
        {
            double d; int i; uint m, key;
            switch (k)
            {
                case "show": return val == "auto" || val == "always";
                case "corner": return val == "tl" || val == "tr" || val == "bl" || val == "br";
                case "layout": return val == "v" || val == "h";
                case "scale": return double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d >= 0.5 && d <= 3;
                case "opacity": return int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out i) && i >= 0 && i <= 100;
                case "hotkey": return val == "none" || Hotkey.Parse(val, out m, out key);
                default: return val == "0" || val == "1";
            }
        }

        public static Config Load()
        {
            Config c = new Config();
            try
            {
                if (File.Exists(Paths.Config))
                {
                    c.Stamp = File.GetLastWriteTimeUtc(Paths.Config);
                    foreach (string line in File.ReadAllLines(Paths.Config))
                    {
                        int eq = line.IndexOf('=');
                        if (eq > 0) c.Set(line.Substring(0, eq).Trim().ToLowerInvariant(), line.Substring(eq + 1).Trim());
                    }
                }
            }
            catch { }
            return c;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Paths.Dir);
                StringBuilder sb = new StringBuilder();
                foreach (string k in Order) sb.Append(k).Append('=').Append(v[k]).Append("\r\n");
                File.WriteAllText(Paths.Config, sb.ToString());
                Stamp = File.GetLastWriteTimeUtc(Paths.Config);
            }
            catch (Exception ex) { Log.Write("settings not saved: " + ex.Message); }
        }
    }

    static class Hotkey
    {
        // "Ctrl+Shift+F10" -> modifier bits and virtual key for RegisterHotKey.
        public static bool Parse(string s, out uint mods, out uint vk)
        {
            mods = 0; vk = 0;
            if (string.IsNullOrEmpty(s) || s.Length > 40) return false;
            foreach (string raw in s.Split('+'))
            {
                string t = raw.Trim().ToLowerInvariant();
                if (t == "ctrl" || t == "control") mods |= 2;
                else if (t == "alt") mods |= 1;
                else if (t == "shift") mods |= 4;
                else if (t == "win") mods |= 8;
                else if (t.Length >= 2 && t[0] == 'f')
                {
                    int n;
                    if (!int.TryParse(t.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) || n < 1 || n > 24) return false;
                    vk = (uint)(0x70 + n - 1);
                }
                else if (t.Length == 1 && ((t[0] >= 'a' && t[0] <= 'z') || (t[0] >= '0' && t[0] <= '9'))) vk = (uint)char.ToUpperInvariant(t[0]);
                else return false;
            }
            return vk != 0;
        }
    }

    // ------------------------------------------------------------------- native
    static class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int W, H; public SIZE(int w, int h) { W = w; H = h; } }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct BLENDFUNCTION { public byte Op, Flags, Alpha, Format; }
        [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }
        [StructLayout(LayoutKind.Sequential)] public struct MEMORYSTATUSEX { public uint Length, Load; public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExt; }

        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
        [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr hWnd);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] public static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO mi);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int cmd);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string name);
        [DllImport("user32.dll")] public static extern bool ChangeWindowMessageFilterEx(IntPtr hWnd, uint msg, uint action, IntPtr info);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hWnd, IntPtr dc);
        [DllImport("user32.dll")] public static extern bool UpdateLayeredWindow(IntPtr hWnd, IntPtr dst, ref POINT pos, ref SIZE size, IntPtr src, ref POINT srcPos, int key, ref BLENDFUNCTION blend, int flags);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr icon);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
        [DllImport("shcore.dll")] public static extern int SetProcessDpiAwareness(int value);
        [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
        [DllImport("kernel32.dll")] public static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32.dll")] public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    }

    // NVIDIA's driver interface, part of every NVIDIA driver. It costs about 3 MB of memory where the
    // management library (NVML, what nvidia-smi reads) costs about 20, so NVML is only loaded for the
    // power reading, which NVAPI does not offer publicly. Functions are looked up by their published ids.
    static class NvApi
    {
        [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr Query(uint id);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int InitFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int EnumFn([Out] IntPtr[] handles, out int count);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi)] delegate int NameFn(IntPtr gpu, StringBuilder name);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int ThermalFn(IntPtr gpu, uint sensor, IntPtr data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DataFn(IntPtr gpu, IntPtr data);

        static IntPtr gpu = IntPtr.Zero, buf = IntPtr.Zero;
        static ThermalFn thermal;
        static DataFn pstates, memoryEx, memory;

        static T Fn<T>(uint id) where T : class
        {
            IntPtr p = Query(id);
            return p == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer(p, typeof(T)) as T;
        }

        // The first NVIDIA card's full name, or null when there is no NVIDIA driver.
        public static string Open()
        {
            try
            {
                InitFn init = Fn<InitFn>(0x0150E828);
                EnumFn list = Fn<EnumFn>(0xE5AC921F);
                if (init == null || list == null || init() != 0) return null;
                IntPtr[] gpus = new IntPtr[64];
                int n;
                if (list(gpus, out n) != 0 || n < 1) return null;
                gpu = gpus[0];
                thermal = Fn<ThermalFn>(0xE3640A56);
                pstates = Fn<DataFn>(0x60DED2ED);
                memoryEx = Fn<DataFn>(0xC0599498);
                memory = Fn<DataFn>(0x07F9B368);
                buf = Marshal.AllocHGlobal(128);
                NameFn name = Fn<NameFn>(0xCEEE8E9F);
                StringBuilder sb = new StringBuilder(128);
                return name != null && name(gpu, sb) == 0 ? sb.ToString() : "NVIDIA";
            }
            catch (DllNotFoundException) { return null; }
            catch (EntryPointNotFoundException) { return null; }
        }

        // Each structure starts with its size and version; the rest is zeroed.
        static void Clear(int size, int version)
        {
            for (int i = 0; i < 128; i += 8) Marshal.WriteInt64(buf, i, 0);
            Marshal.WriteInt32(buf, 0, size | (version << 16));
        }

        public static void Read(Snapshot s)
        {
            if (gpu == IntPtr.Zero) return;
            Clear(68, 2);       // thermal settings v2: a count, then sensors of five numbers each
            if (thermal != null && thermal(gpu, 15, buf) == 0 && Marshal.ReadInt32(buf, 4) > 0) s.GpuTemp = Marshal.ReadInt32(buf, 20);
            Clear(72, 1);       // dynamic P-states: eight domains of (present, percent); the first is the graphics engine
            if (pstates != null && pstates(gpu, buf) == 0 && (Marshal.ReadInt32(buf, 8) & 1) != 0) s.GpuUse = Marshal.ReadInt32(buf, 12);
            Clear(80, 1);       // memory info Ex v1, in bytes
            if (memoryEx != null && memoryEx(gpu, buf) == 0)
            {
                long total = Marshal.ReadInt64(buf, 8), free = Marshal.ReadInt64(buf, 40);
                if (total > 0) { s.VramTotal = total / 1073741824.0; s.VramUsed = Math.Max(0, total - free) / 1073741824.0; }
                return;
            }
            Clear(24, 2);       // older drivers: memory info v2, in KB
            if (memory != null && memory(gpu, buf) == 0)
            {
                long total = (uint)Marshal.ReadInt32(buf, 4), free = (uint)Marshal.ReadInt32(buf, 20);
                if (total > 0) { s.VramTotal = total / 1048576.0; s.VramUsed = Math.Max(0, total - free) / 1048576.0; }
            }
        }
    }

    static class Nvml
    {
        [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2")] public static extern int Init();
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2")] public static extern int Handle(uint index, out IntPtr device);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetPowerUsage")] public static extern int Power(IntPtr device, out uint milliwatts);
    }

    // ------------------------------------------------------------------ readings
    sealed class Snapshot
    {
        public string FpsState = "off";      // ok, denied (no rights to listen), or "error N"
        public double Fps = -1, Low = -1;
        public bool GpuOk;
        public string GpuName = "";
        public int GpuUse = -1, GpuTemp = -1;
        public double VramUsed, VramTotal, GpuWatts = -1;
        public int Cpu = -1, CpuTemp = -1, Fan1 = -1, Fan2 = -1;
        public double RamUsed, RamTotal;
    }

    sealed class Sensors
    {
        long lastIdle, lastTotal;
        bool gpuTried, gpuOk, nvmlTried;
        IntPtr nvml = IntPtr.Zero;
        string gpuName = "";

        public void Sample(Snapshot s, Config c)
        {
            long idle, kernel, user;
            if (Native.GetSystemTimes(out idle, out kernel, out user))
            {
                long total = kernel + user;     // kernel time includes idle time
                if (lastTotal != 0 && total > lastTotal) s.Cpu = (int)Math.Round(100.0 * (1.0 - (double)(idle - lastIdle) / (total - lastTotal)));
                lastIdle = idle; lastTotal = total;
            }
            Native.MEMORYSTATUSEX m = new Native.MEMORYSTATUSEX();
            m.Length = 64;
            if (Native.GlobalMemoryStatusEx(ref m))
            {
                s.RamTotal = m.TotalPhys / 1073741824.0;
                s.RamUsed = (m.TotalPhys - m.AvailPhys) / 1073741824.0;
            }
            if (c.On("gpu") || c.On("vram") || c.On("power") || c.On("name")) SampleGpu(s, c.On("power"));
            s.CpuTemp = Lenovo.Cpu; s.Fan1 = Lenovo.Fan1; s.Fan2 = Lenovo.Fan2;
        }

        public void SampleGpu(Snapshot s, bool power)
        {
            if (!gpuTried)
            {
                gpuTried = true;
                string n = NvApi.Open();
                if (n != null) { gpuOk = true; gpuName = n.Replace("NVIDIA ", "").Replace("GeForce ", "").Replace(" Laptop GPU", "").Trim(); }
            }
            if (!gpuOk) return;
            s.GpuOk = true; s.GpuName = gpuName;
            NvApi.Read(s);
            if (power) s.GpuWatts = Watts();
        }

        double Watts()
        {
            try
            {
                if (!nvmlTried) { nvmlTried = true; if (Nvml.Init() != 0 || Nvml.Handle(0, out nvml) != 0) nvml = IntPtr.Zero; }
                uint mw;
                if (nvml != IntPtr.Zero && Nvml.Power(nvml, out mw) == 0) return mw / 1000.0;
            }
            catch (DllNotFoundException) { nvml = IntPtr.Zero; }
            catch (EntryPointNotFoundException) { nvml = IntPtr.Zero; }
            return -1;
        }
    }

    // Processor temperature and fan speed come from Lenovo's firmware interface, which Windows only
    // opens to administrators. Reading it is slow-ish, so it runs on its own thread every two seconds.
    static class Lenovo
    {
        public static volatile bool Wanted;
        static int cpu = -1, fan1 = -1, fan2 = -1;
        static Thread thread;
        public static int Cpu { get { return Thread.VolatileRead(ref cpu); } }
        public static int Fan1 { get { return Thread.VolatileRead(ref fan1); } }
        public static int Fan2 { get { return Thread.VolatileRead(ref fan2); } }

        public static void Start()
        {
            if (thread != null) return;
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Start();
        }

        static void Loop()
        {
            int fails = 0;
            while (fails < 5)       // not a Legion, or the interface is missing: give up quietly
            {
                if (Wanted)
                {
                    try
                    {
                        int c, f1, f2;
                        LenovoWmi.Read(out c, out f1, out f2);
                        Thread.VolatileWrite(ref cpu, c); Thread.VolatileWrite(ref fan1, f1); Thread.VolatileWrite(ref fan2, f2);
                        fails = 0;
                    }
                    catch { fails++; }
                }
                Thread.Sleep(2000);
            }
        }
    }

    // Kept apart so the WMI library is only loaded when this is really used.
    static class LenovoWmi
    {
        static System.Management.ManagementObject zone, fan, other, feature;   // feature: the CPU temperature's own copy, kept apart from the fan fallback
        static int fanFails;
        static bool noCpuFeature;

        static System.Management.ManagementObject First(string cls)
        {
            using (System.Management.ManagementObjectSearcher s = new System.Management.ManagementObjectSearcher("root\\WMI", "SELECT * FROM " + cls))
                foreach (System.Management.ManagementObject o in s.Get()) return o;
            return null;
        }

        public static void Read(out int cpu, out int fan1, out int fan2)
        {
            cpu = -1; fan1 = -1; fan2 = -1;
            if (zone == null) zone = First("LENOVO_GAMEZONE_DATA");
            if (zone == null) throw new InvalidOperationException("no Lenovo interface");
            cpu = Convert.ToInt32(zone.InvokeMethod("GetCPUTemp", null, null)["Data"], CultureInfo.InvariantCulture);
            if (cpu <= 0 && !noCpuFeature)     // newer models answer 0 there and report it as a feature instead
            {
                try
                {
                    if (feature == null) feature = First("LENOVO_OTHER_METHOD");
                    if (feature == null) noCpuFeature = true;
                    else
                    {
                        System.Management.ManagementBaseObject p = feature.GetMethodParameters("GetFeatureValue");
                        p["IDs"] = 0x05040000u;
                        cpu = Convert.ToInt32(feature.InvokeMethod("GetFeatureValue", p, null)["Value"], CultureInfo.InvariantCulture);
                    }
                }
                catch { noCpuFeature = true; }
            }
            if (fanFails >= 3) return;
            try
            {
                int[] rpm = { -1, -1 };
                if (other == null && fan == null) fan = First("LENOVO_FAN_METHOD");
                if (fan != null)
                {
                    try
                    {
                        for (int i = 0; i < 2; i++)
                        {
                            System.Management.ManagementBaseObject p = fan.GetMethodParameters("Fan_GetCurrentFanSpeed");
                            p["FanID"] = (byte)i;
                            rpm[i] = Convert.ToInt32(fan.InvokeMethod("Fan_GetCurrentFanSpeed", p, null)["CurrentFanSpeed"], CultureInfo.InvariantCulture);
                        }
                    }
                    catch { fan = null; rpm[0] = -1; rpm[1] = -1; }
                }
                if (fan == null)     // newer models report fan speed through this one instead
                {
                    if (other == null) other = First("LENOVO_OTHER_METHOD");
                    if (other == null) throw new InvalidOperationException("no fan interface");
                    uint[] ids = { 0x04030001, 0x04030002 };
                    for (int i = 0; i < 2; i++)
                    {
                        System.Management.ManagementBaseObject p = other.GetMethodParameters("GetFeatureValue");
                        p["IDs"] = ids[i];
                        rpm[i] = Convert.ToInt32(other.InvokeMethod("GetFeatureValue", p, null)["Value"], CultureInfo.InvariantCulture);
                    }
                }
                fan1 = rpm[0]; fan2 = rpm[1];
                fanFails = 0;
            }
            catch { fanFails++; }
        }
    }

    // ---------------------------------------------------------------- frame rate
    // Listens to "a frame was presented" events from DirectX (DXGI, Direct3D 9) and, for games that
    // present another way (Vulkan, OpenGL), from the graphics kernel. Only the event header is read:
    // which program, when. The times of the watched program's frames give FPS and the 1% low.
    sealed class FrameTrace
    {
        const string Session = "LegionOverlayTrace";
        const int ProvDxgi = unchecked((int)0xCA11C036), ProvD3d9 = 0x783ACA0A, ProvKernel = unchecked((int)0x802EC45A);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern uint StartTraceW(out ulong handle, string name, IntPtr properties);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern uint ControlTraceW(ulong handle, string name, IntPtr properties, uint code);
        [DllImport("advapi32.dll")] static extern uint EnableTraceEx2(ulong handle, ref Guid provider, uint code, byte level, ulong matchAny, ulong matchAll, uint timeout, IntPtr parameters);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern ulong OpenTraceW(IntPtr logfile);
        [DllImport("advapi32.dll")] static extern uint ProcessTrace(ulong[] handles, uint count, IntPtr start, IntPtr end);
        [DllImport("advapi32.dll")] static extern uint CloseTrace(ulong handle);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void RecordCallback(IntPtr record);

        sealed class Ring
        {
            const int Size = 4096;                     // ten seconds of frames at up to ~400 FPS
            readonly long[] buf = new long[Size];
            int head, count;                           // head: where the next time is written
            public int Count { get { return count; } }
            public long Last { get { return count == 0 ? 0 : buf[(head - 1) & (Size - 1)]; } }
            public void Clear() { head = 0; count = 0; }
            public void Add(long t) { buf[head] = t; head = (head + 1) & (Size - 1); if (count < Size) count++; }
            // Copies the times that are not older than `since`, oldest first, and returns how many.
            public int Recent(long since, long[] into)
            {
                int n = 0;
                while (n < count && buf[(head - 1 - n) & (Size - 1)] >= since) n++;
                for (int j = 0; j < n; j++) into[j] = buf[(head - n + j) & (Size - 1)];
                return n;
            }
        }

        readonly object gate = new object();
        readonly Ring[] rings = { new Ring(), new Ring() };     // 0: DirectX presents, 1: kernel presents
        readonly long[] scratch = new long[4096];
        readonly Dictionary<int, int[]> totals = new Dictionary<int, int[]>();
        ulong session, consumer;
        int target;
        long events;
        RecordCallback callback;       // kept in a field so it is not collected while Windows still calls it
        public bool CountAll;          // self-test: count presents of every program
        public long Events { get { return Interlocked.Read(ref events); } }

        // The fixed part of EVENT_TRACE_PROPERTIES is 120 bytes on 64-bit Windows; the session name follows it.
        static IntPtr NewProperties()
        {
            int size = 120 + 2 * 520;
            IntPtr p = Marshal.AllocHGlobal(size);
            for (int i = 0; i < size; i += 4) Marshal.WriteInt32(p, i, 0);
            Marshal.WriteInt32(p, 0, size);             // Wnode.BufferSize
            Marshal.WriteInt32(p, 40, 1);               // Wnode.ClientContext: high-resolution clock
            Marshal.WriteInt32(p, 44, 0x00020000);      // Wnode.Flags: WNODE_FLAG_TRACED_GUID
            Marshal.WriteInt32(p, 64, 0x00000100);      // LogFileMode: EVENT_TRACE_REAL_TIME_MODE
            Marshal.WriteInt32(p, 68, 1);               // FlushTimer: hand events over at least once a second
            Marshal.WriteInt32(p, 116, 120);            // LoggerNameOffset
            return p;
        }

        // Returns "ok", "denied" (not allowed to listen) or "error N".
        public string Start()
        {
            IntPtr props = NewProperties();
            uint rc;
            try
            {
                rc = StartTraceW(out session, Session, props);
                if (rc == 183)      // ERROR_ALREADY_EXISTS: left behind by a copy that was killed
                {
                    IntPtr old = NewProperties();
                    ControlTraceW(0, Session, old, 1);
                    Marshal.FreeHGlobal(old);
                    Marshal.FreeHGlobal(props);
                    props = NewProperties();
                    rc = StartTraceW(out session, Session, props);
                }
            }
            finally { Marshal.FreeHGlobal(props); }
            if (rc != 0) { session = 0; return rc == 5 ? "denied" : "error " + rc; }

            Guid dxgi = new Guid("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9"), d3d9 = new Guid("783ACA0A-790E-4D7F-8451-AA850511C6B9"), kernel = new Guid("802EC45A-1E99-4B83-9920-87C98277BA9D");
            rc = EnableTraceEx2(session, ref dxgi, 1, 4, 0x2, 0, 0, IntPtr.Zero);
            if (rc != 0) { Stop(); return rc == 5 ? "denied" : "error " + rc; }
            EnableTraceEx2(session, ref d3d9, 1, 4, 0x2, 0, 0, IntPtr.Zero);
            EnableTraceEx2(session, ref kernel, 1, 4, 0x8000000, 0, 0, IntPtr.Zero);    // keyword "Present" only: the rest of this provider is very chatty

            // EVENT_TRACE_LOGFILEW, 448 bytes on 64-bit Windows.
            callback = OnRecord;
            IntPtr log = Marshal.AllocHGlobal(448);
            for (int i = 0; i < 448; i += 4) Marshal.WriteInt32(log, i, 0);
            Marshal.WriteIntPtr(log, 8, Marshal.StringToHGlobalUni(Session));                   // LoggerName
            Marshal.WriteInt32(log, 28, 0x00000100 | 0x10000000);                               // ProcessTraceMode: real time, event records
            Marshal.WriteIntPtr(log, 424, Marshal.GetFunctionPointerForDelegate(callback));     // EventRecordCallback
            consumer = OpenTraceW(log);
            if (consumer == ulong.MaxValue)
            {
                int err = Marshal.GetLastWin32Error();
                consumer = 0; Stop();
                return "error " + err;
            }
            ulong[] handles = { consumer };
            Thread t = new Thread(delegate () { ProcessTrace(handles, 1, IntPtr.Zero, IntPtr.Zero); });     // returns when the session stops
            t.IsBackground = true;
            t.Start();
            return "ok";
        }

        public void Stop()
        {
            if (session != 0)
            {
                IntPtr p = NewProperties();
                ControlTraceW(session, null, p, 1);     // EVENT_TRACE_CONTROL_STOP
                Marshal.FreeHGlobal(p);
                session = 0;
            }
            if (consumer != 0) { CloseTrace(consumer); consumer = 0; }
        }

        // Which program's frames to time. 0: none.
        public void SetTarget(int pid)
        {
            if (pid == target) return;
            lock (gate) { target = pid; rings[0].Clear(); rings[1].Clear(); }
        }

        public Dictionary<int, int[]> Totals() { lock (gate) return new Dictionary<int, int[]>(totals); }

        // EVENT_RECORD: Flags at 4, ProcessId at 12, TimeStamp at 16, ProviderId at 24, event Id at 40,
        // UserDataLength at 86, UserData at 96.
        void OnRecord(IntPtr rec)
        {
            try
            {
                int provider = Marshal.ReadInt32(rec, 24);      // the first part of the provider GUID is enough to tell them apart
                int id = (ushort)Marshal.ReadInt16(rec, 40);
                int kind;
                if (provider == ProvDxgi)
                {
                    if (id != 42) return;                       // Present start
                    // A "test" present only asks whether the window is visible; it shows no frame.
                    int ptr = (Marshal.ReadInt16(rec, 4) & 0x20) != 0 ? 4 : 8;      // 32-bit game: smaller pointer in front of the flags
                    if ((ushort)Marshal.ReadInt16(rec, 86) >= ptr + 4 && (Marshal.ReadInt32(Marshal.ReadIntPtr(rec, 96), ptr) & 1) != 0) return;
                    kind = 0;
                }
                else if (provider == ProvD3d9) { if (id != 1) return; kind = 0; }
                else if (provider == ProvKernel) { if (id != 184) return; kind = 1; }
                else return;
                int pid = Marshal.ReadInt32(rec, 12);
                long time = Marshal.ReadInt64(rec, 16);         // 100 ns units, same clock as the system time
                Interlocked.Increment(ref events);
                lock (gate)
                {
                    if (pid == target) rings[kind].Add(time);
                    if (CountAll)
                    {
                        int[] c;
                        if (!totals.TryGetValue(pid, out c)) { c = new int[2]; totals[pid] = c; }
                        c[kind]++;
                    }
                }
            }
            catch { }       // nothing may escape into Windows' tracing thread
        }

        // FPS over the last second of the watched program's frames, and the 1% low over the last ten.
        // False while that program is not drawing.
        public bool Read(out double fps, out double low)
        {
            fps = -1; low = -1;
            long now = DateTime.UtcNow.ToFileTimeUtc();
            lock (gate)
            {
                Ring r = null;
                for (int k = 0; k < 2 && r == null; k++)
                    if (rings[k].Count >= 2 && now - rings[k].Last < 25000000) r = rings[k];    // newest frame under 2.5 s old
                if (r == null) return false;
                long last = r.Last;     // events arrive in batches, so measure back from the newest one, not from the clock
                int n = r.Recent(last - 10000000, scratch);
                if (n >= 2 && scratch[n - 1] > scratch[0]) fps = (n - 1) * 1e7 / (scratch[n - 1] - scratch[0]);
                n = r.Recent(last - 100000000, scratch);
                if (n >= 60)
                {
                    for (int i = 0; i < n - 1; i++) scratch[i] = scratch[i + 1] - scratch[i];   // frame times
                    Array.Sort(scratch, 0, n - 1);
                    long slow = scratch[(int)((n - 2) * 0.99)];                                 // the frame time 99% of frames beat
                    if (slow > 0) low = 1e7 / slow;
                }
            }
            return fps > 0;
        }
    }

    // ------------------------------------------------------------------ drawing
    static class Painter
    {
        static readonly Color Accent = Color.FromArgb(255, 86, 200, 255);
        static readonly Color Text = Color.FromArgb(255, 242, 245, 250);
        static readonly Color Dim = Color.FromArgb(255, 165, 174, 190);
        static readonly Color Good = Color.FromArgb(255, 40, 224, 138);
        static readonly Color Warn = Color.FromArgb(255, 255, 190, 40);
        static readonly Color Bad = Color.FromArgb(255, 255, 77, 106);
        static readonly StringFormat Fmt = NewFormat();
        static Font fLabel, fValue;
        static float fontK = -1;

        // One line of the panel: a label, then either two right-aligned columns (A, B) or one wide value.
        sealed class Row
        {
            public string Label, A, B, Wide;
            public Color CA = Text, CB = Text, CW = Text;
            public Row(string label) { Label = label; }
        }

        static StringFormat NewFormat()
        {
            StringFormat f = new StringFormat(StringFormat.GenericTypographic);
            f.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
            return f;
        }

        static void Fonts(float k)
        {
            if (k == fontK) return;
            if (fLabel != null) { fLabel.Dispose(); fValue.Dispose(); }
            fLabel = new Font("Segoe UI Semibold", 11.5f * k, FontStyle.Regular, GraphicsUnit.Pixel);
            fValue = new Font("Segoe UI", 15f * k, FontStyle.Bold, GraphicsUnit.Pixel);
            fontK = k;
        }

        static string N(double v, string format) { return v.ToString(format, CultureInfo.InvariantCulture); }
        static Color Heat(int t, int warn, int bad) { return t >= bad ? Bad : t >= warn ? Warn : Text; }

        static List<Row> Build(Snapshot s, Config c)
        {
            List<Row> rows = new List<Row>();
            if (c.On("fps"))
            {
                Row r = new Row("FPS");
                if (s.FpsState != "ok") { r.Wide = s.FpsState == "denied" ? "needs admin" : "unavailable"; r.CW = Dim; }
                else if (s.Fps <= 0) { r.A = "–"; r.CA = Dim; }
                else
                {
                    r.A = N(Math.Round(s.Fps), "0");
                    r.CA = s.Fps >= 50 ? Good : s.Fps >= 30 ? Warn : Bad;
                    if (c.On("low")) { r.B = N(1000.0 / s.Fps, "0.0") + " ms"; r.CB = Dim; }
                }
                rows.Add(r);
                if (c.On("low") && s.FpsState == "ok")
                {
                    Row l = new Row("1% LOW");
                    if (s.Low > 0) l.A = N(Math.Round(s.Low), "0"); else { l.A = "–"; l.CA = Dim; }
                    rows.Add(l);
                }
            }
            if (s.GpuOk)
            {
                if (c.On("gpu"))
                {
                    Row r = new Row("GPU");
                    r.A = s.GpuUse >= 0 ? s.GpuUse + "%" : "–";
                    if (s.GpuTemp >= 0) { r.B = s.GpuTemp + "°C"; r.CB = Heat(s.GpuTemp, 78, 87); }
                    rows.Add(r);
                }
                if (c.On("vram") && s.VramTotal > 0) { Row r = new Row("VRAM"); r.Wide = N(s.VramUsed, "0.0") + " / " + N(s.VramTotal, "0.0") + " GB"; rows.Add(r); }
                if (c.On("power") && s.GpuWatts >= 0) { Row r = new Row("POWER"); r.Wide = N(s.GpuWatts, "0") + " W"; rows.Add(r); }
            }
            if (c.On("cpu"))
            {
                Row r = new Row("CPU");
                r.A = s.Cpu >= 0 ? s.Cpu + "%" : "–";
                if (s.CpuTemp > 0) { r.B = s.CpuTemp + "°C"; r.CB = Heat(s.CpuTemp, 88, 97); }
                rows.Add(r);
            }
            if (c.On("ram") && s.RamTotal > 0) { Row r = new Row("RAM"); r.Wide = N(s.RamUsed, "0.0") + " / " + N(s.RamTotal, "0.0") + " GB"; rows.Add(r); }
            if (c.On("fans") && (s.Fan1 > 0 || s.Fan2 > 0)) { Row r = new Row("FANS"); r.Wide = Math.Max(0, s.Fan1) + " · " + Math.Max(0, s.Fan2) + " rpm"; rows.Add(r); }
            if (c.On("clock")) { Row r = new Row("TIME"); r.Wide = DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture); rows.Add(r); }
            if (rows.Count == 0) { Row r = new Row("OVERLAY"); r.Wide = "nothing selected"; r.CW = Dim; rows.Add(r); }
            return rows;
        }

        // `zoom` is the monitor's scaling (1 = 96 dpi); the size setting multiplies it.
        public static Bitmap Render(Snapshot s, Config c, double zoom)
        {
            float k = (float)(c.Scale * zoom);
            Fonts(k);
            List<Row> rows = Build(s, c);
            if (c.Get("layout") == "h") return Strip(rows, c, k);
            return Table(rows, c.On("name") && s.GpuOk && s.GpuName.Length > 0 ? s.GpuName : null, c, k);
        }

        static float W(Graphics g, string t, Font f) { return string.IsNullOrEmpty(t) ? 0 : g.MeasureString(t, f, new PointF(0, 0), Fmt).Width; }
        static float Ascent(Font f) { return f.Size * f.FontFamily.GetCellAscent(f.Style) / f.FontFamily.GetEmHeight(f.Style); }

        static void Prepare(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }

        // Text with a soft shadow, so it stays readable over a bright scene even with a faint panel.
        static void Put(Graphics g, string t, Font f, Color c, float x, float baseline, float k)
        {
            if (string.IsNullOrEmpty(t)) return;
            float y = baseline - Ascent(f), d = Math.Max(1f, k);
            using (SolidBrush shadow = new SolidBrush(Color.FromArgb(170, 0, 0, 0))) g.DrawString(t, f, shadow, x + d, y + d, Fmt);
            using (SolidBrush b = new SolidBrush(c)) g.DrawString(t, f, b, x, y, Fmt);
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static void Back(Graphics g, int w, int h, int opacity, float k)
        {
            if (opacity <= 0) return;
            using (GraphicsPath p = Round(new RectangleF(0.5f, 0.5f, w - 1, h - 1), 9 * k))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(opacity * 255 / 100, 10, 12, 18)))
            using (Pen line = new Pen(Color.FromArgb(Math.Min(34, opacity), 255, 255, 255), 1f))
            {
                g.FillPath(b, p);
                g.DrawPath(line, p);
            }
        }

        static Bitmap Table(List<Row> rows, string caption, Config c, float k)
        {
            float pad = 12 * k, top = 8 * k, gap = 18 * k, gapB = 12 * k;
            float rowH = (float)Math.Ceiling(22 * k), capH = caption != null ? (float)Math.Ceiling(20 * k) : 0;
            float wL = 0, wA = 0, wB = 0, wW = 0, wCap;
            using (Bitmap probe = new Bitmap(1, 1))
            using (Graphics g = Graphics.FromImage(probe))
            {
                Prepare(g);
                foreach (Row r in rows)
                {
                    wL = Math.Max(wL, W(g, r.Label, fLabel));
                    wA = Math.Max(wA, W(g, r.A, fValue));
                    wB = Math.Max(wB, W(g, r.B, fValue));
                    wW = Math.Max(wW, W(g, r.Wide, fValue));
                }
                wCap = W(g, caption, fLabel);
            }
            float values = Math.Max(wA + (wB > 0 ? gapB + wB : 0), wW);
            int width = (int)Math.Ceiling(Math.Max(wL + gap + values, wCap) + 2 * pad);
            int height = (int)Math.Ceiling(rows.Count * rowH + capH + 2 * top);
            Bitmap bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                Prepare(g);
                Back(g, width, height, c.Opacity, k);
                float y = top, right = width - pad, xA = right - (wB > 0 ? wB + gapB : 0);
                if (caption != null)
                {
                    Put(g, caption, fLabel, Dim, pad, y + (capH + fLabel.Size * 0.70f) / 2f, k);
                    y += capH;
                }
                foreach (Row r in rows)
                {
                    float baseline = y + (rowH + fValue.Size * 0.70f) / 2f;     // digits sit centred in the row
                    Put(g, r.Label, fLabel, Accent, pad, baseline, k);
                    if (r.Wide != null) Put(g, r.Wide, fValue, r.CW, right - W(g, r.Wide, fValue), baseline, k);
                    else
                    {
                        Put(g, r.A, fValue, r.CA, xA - W(g, r.A, fValue), baseline, k);
                        Put(g, r.B, fValue, r.CB, right - W(g, r.B, fValue), baseline, k);
                    }
                    y += rowH;
                }
            }
            return bmp;
        }

        static Bitmap Strip(List<Row> rows, Config c, float k)
        {
            float pad = 13 * k, group = 18 * k, inner = 7 * k;
            int height = (int)Math.Ceiling(30 * k);
            List<object[]> parts = new List<object[]>();      // text, font, colour, space before
            foreach (Row r in rows)
            {
                parts.Add(new object[] { r.Label, fLabel, Accent, parts.Count == 0 ? 0f : group });
                if (r.Wide != null) parts.Add(new object[] { r.Wide, fValue, r.CW, inner });
                else
                {
                    if (r.A != null) parts.Add(new object[] { r.A, fValue, r.CA, inner });
                    if (r.B != null) parts.Add(new object[] { r.B, fValue, r.CB, inner });
                }
            }
            float total = 0;
            using (Bitmap probe = new Bitmap(1, 1))
            using (Graphics g = Graphics.FromImage(probe))
            {
                Prepare(g);
                foreach (object[] p in parts) total += (float)p[3] + W(g, (string)p[0], (Font)p[1]);
            }
            int width = (int)Math.Ceiling(total + 2 * pad);
            Bitmap bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                Prepare(g);
                Back(g, width, height, c.Opacity, k);
                float x = pad, baseline = (height + fValue.Size * 0.70f) / 2f;
                foreach (object[] p in parts)
                {
                    x += (float)p[3];
                    Put(g, (string)p[0], (Font)p[1], (Color)p[2], x, baseline, k);
                    x += W(g, (string)p[0], (Font)p[1]);
                }
            }
            return bmp;
        }

        // Tray icon: three rising bars on a dark tile, so it is not mistaken for Legion Hub's own icon.
        public static Icon TrayIcon()
        {
            using (Bitmap b = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (GraphicsPath p = Round(new RectangleF(1, 1, 30, 30), 7))
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(255, 15, 17, 21))) g.FillPath(bg, p);
                Color[] cs = { Good, Accent, Color.FromArgb(255, 154, 107, 255) };
                int[] hs = { 8, 14, 20 };
                for (int i = 0; i < 3; i++)
                    using (SolidBrush br = new SolidBrush(cs[i])) g.FillRectangle(br, 7 + i * 7, 26 - hs[i], 5, hs[i]);
                IntPtr h = b.GetHicon();
                try { return (Icon)Icon.FromHandle(h).Clone(); }
                finally { Native.DestroyIcon(h); }
            }
        }
    }

    // ------------------------------------------------------------------- window
    // Layered: drawn from a bitmap with real transparency. Transparent to the mouse, never takes
    // focus, not in the taskbar or Alt+Tab. It is positioned and shown through the API, never by
    // Windows Forms, so that showing it cannot pull focus away from the game.
    sealed class OverlayWindow : Form
    {
        public event EventHandler HotkeyPressed, QuitAsked;

        public OverlayWindow()
        {
            Text = Program.WindowTitle;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                // WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
                cp.ExStyle |= 0x00080000 | 0x00000020 | 0x00000008 | 0x00000080 | 0x08000000;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312) { if (HotkeyPressed != null) HotkeyPressed(this, EventArgs.Empty); }
            else if ((uint)m.Msg == Program.QuitMessage) { if (QuitAsked != null) QuitAsked(this, EventArgs.Empty); }
            base.WndProc(ref m);
        }

        public void Push(Bitmap bmp, int x, int y)
        {
            IntPtr screen = Native.GetDC(IntPtr.Zero), mem = Native.CreateCompatibleDC(screen), hbmp = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                hbmp = bmp.GetHbitmap(Color.FromArgb(0));
                old = Native.SelectObject(mem, hbmp);
                Native.SIZE size = new Native.SIZE(bmp.Width, bmp.Height);
                Native.POINT src = new Native.POINT(0, 0), dst = new Native.POINT(x, y);
                Native.BLENDFUNCTION blend = new Native.BLENDFUNCTION();
                blend.Alpha = 255; blend.Format = 1;        // AC_SRC_ALPHA: use the bitmap's own transparency
                Native.UpdateLayeredWindow(Handle, screen, ref dst, ref size, mem, ref src, 0, ref blend, 2);
            }
            finally
            {
                Native.ReleaseDC(IntPtr.Zero, screen);
                if (hbmp != IntPtr.Zero) { Native.SelectObject(mem, old); Native.DeleteObject(hbmp); }
                Native.DeleteDC(mem);
            }
        }
    }

    // ---------------------------------------------------------------------- app
    sealed class OverlayApp : ApplicationContext
    {
        static readonly string[] FlagNames = { "FPS", "1% low and frame time", "GPU load and temperature", "Video memory", "GPU power draw", "CPU load and temperature", "Memory", "Fan speed", "Clock", "Graphics card name" };

        readonly OverlayWindow win = new OverlayWindow();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly FrameTrace trace = new FrameTrace();
        readonly Sensors sensors = new Sensors();
        readonly Snapshot snap = new Snapshot();
        readonly int ownPid = Process.GetCurrentProcess().Id;
        readonly bool admin = Program.IsAdmin();
        Config cfg = Config.Load();
        string hotkey = "", hotkeyState = "none";
        bool shown;
        IntPtr proven = IntPtr.Zero;        // the full-screen window that was seen drawing its own frames
        int ticks;

        struct Fore { public IntPtr Hwnd; public int Pid; public bool Full; public Rectangle Monitor, Work; public double Zoom; }

        public OverlayApp()
        {
            IntPtr h = win.Handle;      // creates the window without showing it
            Native.ChangeWindowMessageFilterEx(h, Program.QuitMessage, 1, IntPtr.Zero);     // lets a non-elevated "--quit" reach an elevated copy
            win.HotkeyPressed += delegate { Flip("enabled"); };
            win.QuitAsked += delegate { ExitThread(); };

            snap.FpsState = trace.Start();
            if (admin) Lenovo.Start();
            ApplyHotkey();
            WriteStatus();

            ContextMenu menu = new ContextMenu();
            menu.Popup += delegate { FillMenu(menu); };
            FillMenu(menu);
            tray.Icon = Painter.TrayIcon();
            tray.Text = "Sunyx Overlay";
            tray.ContextMenu = menu;
            tray.Visible = true;
            tray.DoubleClick += delegate { Flip("enabled"); };

            timer.Interval = 500;
            timer.Tick += delegate { try { Step(); } catch (Exception ex) { Log.Write(ex.ToString()); } };
            timer.Start();
        }

        protected override void ExitThreadCore()
        {
            timer.Stop();
            trace.Stop();
            Native.UnregisterHotKey(win.Handle, 1);
            tray.Visible = false;
            tray.Dispose();
            try { File.Delete(Paths.Status); } catch { }
            base.ExitThreadCore();
        }

        // What Legion Hub reads to show how this copy is doing.
        void WriteStatus()
        {
            try
            {
                Directory.CreateDirectory(Paths.Dir);
                File.WriteAllText(Paths.Status, "pid=" + ownPid + "\r\nadmin=" + (admin ? 1 : 0) + "\r\nfps=" + snap.FpsState + "\r\nhotkey=" + hotkeyState + "\r\n");
            }
            catch { }
        }

        void ApplyHotkey()
        {
            string want = cfg.Get("hotkey");
            if (want == hotkey) return;
            hotkey = want;
            Native.UnregisterHotKey(win.Handle, 1);
            uint mods, vk;
            if (!Hotkey.Parse(want, out mods, out vk)) hotkeyState = "none";
            else hotkeyState = Native.RegisterHotKey(win.Handle, 1, mods | 0x4000, vk) ? "ok" : "taken";      // 0x4000: do not repeat while held
        }

        void Reload()
        {
            DateTime t = File.Exists(Paths.Config) ? File.GetLastWriteTimeUtc(Paths.Config) : DateTime.MinValue;
            if (t == cfg.Stamp) return;
            cfg = Config.Load();
            string before = hotkeyState;
            ApplyHotkey();
            if (before != hotkeyState) WriteStatus();
        }

        void Change(string key, string value) { cfg.Set(key, value); cfg.Save(); ApplyHotkey(); ticks = 0; }
        void Flip(string key) { Change(key, cfg.On(key) ? "0" : "1"); }

        static Fore ReadFore(int ownPid)
        {
            Fore f = new Fore();
            f.Zoom = 1;
            IntPtr h = Native.GetForegroundWindow();
            IntPtr mon = Native.MonitorFromWindow(h, 1);        // no window in front: the primary monitor
            Native.MONITORINFO mi = new Native.MONITORINFO();
            mi.Size = Marshal.SizeOf(typeof(Native.MONITORINFO));
            if (Native.GetMonitorInfo(mon, ref mi))
            {
                f.Monitor = Rectangle.FromLTRB(mi.Monitor.Left, mi.Monitor.Top, mi.Monitor.Right, mi.Monitor.Bottom);
                f.Work = Rectangle.FromLTRB(mi.Work.Left, mi.Work.Top, mi.Work.Right, mi.Work.Bottom);
            }
            else { f.Monitor = Screen.PrimaryScreen.Bounds; f.Work = Screen.PrimaryScreen.WorkingArea; }
            uint dx, dy;
            try { if (Native.GetDpiForMonitor(mon, 0, out dx, out dy) == 0 && dx > 0) f.Zoom = dx / 96.0; } catch { }
            if (h == IntPtr.Zero) return f;
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            f.Hwnd = h; f.Pid = (int)pid;
            if ((int)pid == ownPid || h == Native.GetShellWindow()) return f;
            StringBuilder cls = new StringBuilder(80);
            Native.GetClassName(h, cls, 80);
            string c = cls.ToString();
            if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd") return f;       // the desktop itself
            Native.RECT r;
            if (!Native.GetWindowRect(h, out r)) return f;
            bool covers = r.Left <= mi.Monitor.Left && r.Top <= mi.Monitor.Top && r.Right >= mi.Monitor.Right && r.Bottom >= mi.Monitor.Bottom;
            // A maximised ordinary window also covers the screen when the taskbar hides itself.
            bool framed = Native.IsZoomed(h) && (Native.GetWindowLongPtr(h, -16).ToInt64() & 0x00C00000) == 0x00C00000;
            f.Full = covers && !framed;
            return f;
        }

        void Hide()
        {
            if (shown) { Native.ShowWindow(win.Handle, 0); shown = false; }
            Lenovo.Wanted = false;
        }

        void Step()
        {
            Reload();
            Fore f = ReadFore(ownPid);
            bool auto = cfg.Get("show") == "auto", tracing = snap.FpsState == "ok";
            if (!cfg.On("enabled") || (auto && !f.Full))
            {
                Hide(); trace.SetTarget(0); proven = IntPtr.Zero;
                return;         // nothing is read while hidden, so an idle graphics card can go to sleep
            }
            if (f.Pid != ownPid) trace.SetTarget(f.Pid);
            double fps = -1, low = -1;
            bool drawing = tracing && trace.Read(out fps, out low);
            if (auto && tracing)
            {
                // Full-screen but not presenting frames itself (a video in a browser, a slideshow) is
                // not a game. Once a window has proved itself it keeps the overlay through loading screens.
                if (drawing) proven = f.Hwnd;
                if (proven != f.Hwnd) { Hide(); return; }
            }
            snap.Fps = drawing ? fps : -1;
            snap.Low = drawing ? low : -1;
            Lenovo.Wanted = admin && (cfg.On("cpu") || cfg.On("fans"));
            if (ticks++ % 2 == 0) sensors.Sample(snap, cfg);        // once a second
            using (Bitmap bmp = Painter.Render(snap, cfg, f.Zoom))
            {
                Rectangle area = f.Full ? f.Monitor : f.Work;
                int margin = (int)Math.Round(14 * f.Zoom);
                string corner = cfg.Get("corner");
                int x = corner[1] == 'l' ? area.Left + margin : area.Right - bmp.Width - margin;
                int y = corner[0] == 't' ? area.Top + margin : area.Bottom - bmp.Height - margin;
                win.Push(bmp, x, y);
            }
            if (!shown) { Native.ShowWindow(win.Handle, 4); shown = true; }       // SW_SHOWNOACTIVATE
            // A game that goes full-screen can climb above other topmost windows; step back on top.
            Native.SetWindowPos(win.Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);     // NOSIZE, NOMOVE, NOACTIVATE
        }

        // ------------------------------------------------------------- tray menu
        MenuItem Choice(string title, string key, string[] values, string[] labels)
        {
            MenuItem parent = new MenuItem(title);
            for (int i = 0; i < values.Length; i++)
            {
                string value = values[i];
                MenuItem item = new MenuItem(labels[i], delegate { Change(key, value); });
                item.RadioCheck = true;
                item.Checked = cfg.Get(key) == value;
                parent.MenuItems.Add(item);
            }
            return parent;
        }

        void FillMenu(ContextMenu m)
        {
            m.MenuItems.Clear();
            MenuItem on = new MenuItem("Show overlay\t" + cfg.Get("hotkey"), delegate { Flip("enabled"); });
            on.Checked = cfg.On("enabled");
            m.MenuItems.Add(on);
            m.MenuItems.Add("-");
            m.MenuItems.Add(Choice("Appears", "show", new string[] { "auto", "always" }, new string[] { "Over full-screen games only", "Always" }));
            m.MenuItems.Add(Choice("Position", "corner", new string[] { "tl", "tr", "bl", "br" }, new string[] { "Top left", "Top right", "Bottom left", "Bottom right" }));
            m.MenuItems.Add(Choice("Layout", "layout", new string[] { "v", "h" }, new string[] { "Panel", "One-line strip" }));
            m.MenuItems.Add(Choice("Size", "scale", new string[] { "0.85", "1", "1.25", "1.5" }, new string[] { "Small", "Medium", "Large", "Extra large" }));
            MenuItem readings = new MenuItem("Readings");
            for (int i = 1; i < Config.Flags.Length; i++)
            {
                string key = Config.Flags[i];
                MenuItem item = new MenuItem(FlagNames[i - 1], delegate { Flip(key); });
                item.Checked = cfg.On(key);
                readings.MenuItems.Add(item);
            }
            m.MenuItems.Add(readings);
            m.MenuItems.Add("-");
            // Starting with Windows is set in Legion Hub, which can also make it start with administrator rights.
            if (!admin) m.MenuItems.Add(new MenuItem(snap.FpsState == "ok" ? "Restart as administrator (adds CPU temperature)" : "Restart as administrator (needed for FPS)", delegate { RestartAsAdmin(); }));
            m.MenuItems.Add(new MenuItem("Exit", delegate { ExitThread(); }));
        }

        void RestartAsAdmin()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath);
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                Process.Start(psi);     // the new copy waits for this one to leave
                ExitThread();
            }
            catch (Win32Exception) { }  // the permission prompt was declined: carry on as before
        }
    }
}
