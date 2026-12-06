using System.Runtime.InteropServices;
using System.Text;

namespace LegionHub.Hw;

// The NVIDIA GPU: name, temperature, load and memory through NVAPI, power draw through NVML.
// The web version started nvidia-smi.exe every three seconds for the same five numbers.
// (This is the reader the game overlay uses, in overlay/LegionOverlay.cs.)
static class Gpu
{
    public sealed class Reading { public string Name; public int? Temp, Util; public double? MemUsed, MemTotal, Power; }   // memory in MB, power in W

    static readonly object gate = new();
    static bool tried;
    static string name;

    public static Reading Read()
    {
        lock (gate)
        {
            if (!tried) { tried = true; name = NvApi.Open(); }
            if (name == null) throw new InvalidOperationException("NVIDIA GPU not available");
            var r = NvApi.Read();
            r.Name = name;
            r.Power = Nvml.Watts();
            return r;
        }
    }

    // NVIDIA's driver interface, part of every NVIDIA driver. Functions are looked up by their published ids.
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
                var init = Fn<InitFn>(0x0150E828);
                var list = Fn<EnumFn>(0xE5AC921F);
                if (init == null || list == null || init() != 0) return null;
                var gpus = new IntPtr[64];
                if (list(gpus, out int n) != 0 || n < 1) return null;
                gpu = gpus[0];
                thermal = Fn<ThermalFn>(0xE3640A56);
                pstates = Fn<DataFn>(0x60DED2ED);
                memoryEx = Fn<DataFn>(0xC0599498);
                memory = Fn<DataFn>(0x07F9B368);
                buf = Marshal.AllocHGlobal(128);
                var name = Fn<NameFn>(0xCEEE8E9F);
                var sb = new StringBuilder(128);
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

        public static Reading Read()
        {
            var r = new Reading();
            Clear(68, 2);       // thermal settings v2: a count, then sensors of five numbers each
            if (thermal != null && thermal(gpu, 15, buf) == 0 && Marshal.ReadInt32(buf, 4) > 0) r.Temp = Marshal.ReadInt32(buf, 20);
            Clear(72, 1);       // dynamic P-states: eight domains of (present, percent); the first is the graphics engine
            if (pstates != null && pstates(gpu, buf) == 0 && (Marshal.ReadInt32(buf, 8) & 1) != 0) r.Util = Marshal.ReadInt32(buf, 12);
            Clear(80, 1);       // memory info Ex v1, in bytes
            if (memoryEx != null && memoryEx(gpu, buf) == 0)
            {
                long total = Marshal.ReadInt64(buf, 8), free = Marshal.ReadInt64(buf, 40);
                if (total > 0) { r.MemTotal = total / 1048576.0; r.MemUsed = Math.Max(0, total - free) / 1048576.0; }
                return r;
            }
            Clear(24, 2);       // older drivers: memory info v2, in KB
            if (memory != null && memory(gpu, buf) == 0)
            {
                long total = (uint)Marshal.ReadInt32(buf, 4), free = (uint)Marshal.ReadInt32(buf, 20);
                if (total > 0) { r.MemTotal = total / 1024.0; r.MemUsed = Math.Max(0, total - free) / 1024.0; }
            }
            return r;
        }
    }

    // NVML (what nvidia-smi reads) is only loaded for the power reading, which NVAPI does not offer publicly.
    static class Nvml
    {
        [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2")] static extern int Init();
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2")] static extern int Handle(uint index, out IntPtr device);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetPowerUsage")] static extern int Power(IntPtr device, out uint milliwatts);

        static bool tried;
        static IntPtr device = IntPtr.Zero;

        public static double? Watts()
        {
            try
            {
                if (!tried) { tried = true; if (Init() != 0 || Handle(0, out device) != 0) device = IntPtr.Zero; }
                if (device != IntPtr.Zero && Power(device, out uint mw) == 0) return mw / 1000.0;
            }
            catch (DllNotFoundException) { device = IntPtr.Zero; }
            catch (EntryPointNotFoundException) { device = IntPtr.Zero; }
            return null;
        }
    }
}
