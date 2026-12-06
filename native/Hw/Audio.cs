using System.Runtime.InteropServices;

namespace LegionHub.Hw;

// What is plugged into the laptop's headphone jack, as the sound driver reports it. Anything on the jack
// is analog, so Windows cannot say what it is: only that the jack is in use, and what the driver calls the
// output (and the microphone, on a combo jack) it opens. A plain device list cannot tell this apart from
// the built-in speakers, so this reads each audio endpoint's jack description.
static class Audio
{
    public record Jack(string Name, bool Out, int FormFactor, int Side);

    [StructLayout(LayoutKind.Sequential)] struct PKey { public Guid fmtid; public int pid; }
    [StructLayout(LayoutKind.Explicit, Size = 24)] struct PropVar { [FieldOffset(0)] public ushort vt; [FieldOffset(8)] public IntPtr p; [FieldOffset(8)] public uint u; }
    // KSJACK_DESCRIPTION
    [StructLayout(LayoutKind.Sequential)] struct JackDesc { public uint channels, color; public int conn, geo, gen, port, connected; }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IMMDeviceCollection list); }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection { [PreserveSig] int GetCount(out int n); [PreserveSig] int Item(int i, out IMMDevice dev); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr par, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetAt(int i, out PKey k); [PreserveSig] int GetValue(ref PKey k, out PropVar v); }
    [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceTopology { [PreserveSig] int GetConnectorCount(out int n); [PreserveSig] int GetConnector(int i, out IConnector c); }
    [ComImport, Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IConnector
    {
        [PreserveSig] int GetType(out int t); [PreserveSig] int GetDataFlow(out int f); [PreserveSig] int ConnectTo(IConnector c); [PreserveSig] int Disconnect();
        [PreserveSig] int IsConnected(out int b); [PreserveSig] int GetConnectedTo(out IConnector c);
    }
    [ComImport, Guid("AE2DE0E4-5BCA-4F2D-AA46-5D13F8FDB3A9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPart
    {
        [PreserveSig] int GetName(out IntPtr s); [PreserveSig] int GetLocalId(out uint id); [PreserveSig] int GetGlobalId(out IntPtr s); [PreserveSig] int GetPartType(out int t);
        [PreserveSig] int GetSubType(out Guid g); [PreserveSig] int GetControlInterfaceCount(out uint n); [PreserveSig] int GetControlInterface(uint i, out IntPtr c);
        [PreserveSig] int EnumPartsIncoming(out IntPtr p); [PreserveSig] int EnumPartsOutgoing(out IntPtr p); [PreserveSig] int GetTopologyObject(out IntPtr t);
        [PreserveSig] int Activate(int ctx, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    }
    [ComImport, Guid("4509F757-2D46-4637-8E62-CE7DB944F57B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IKsJackDescription { [PreserveSig] int GetJackCount(out uint n); [PreserveSig] int GetJackDescription(uint i, out JackDesc d); }
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }

    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVar v);

    static readonly Guid DeviceProps = new("A45C254E-DF1C-4EFD-8020-67D146A850E0");   // 14 friendly name, 24 enumerator
    static readonly Guid EndpointProps = new("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E"); // 0 form factor
    static Guid TopologyId = new("2A07407E-6497-4A18-9787-32F79BD0D98F");
    static Guid JackId = new("4509F757-2D46-4637-8E62-CE7DB944F57B");

    // Analog connectors a person plugs something into: 3.5 mm, 6.3 mm, RCA, optical, other analog, XLR.
    static readonly int[] PlugTypes = { 1, 2, 4, 5, 7, 9 };

    // Every output and input that is open right now because something is in a jack.
    public static List<Jack> Jacks()
    {
        var found = new List<Jack>();
        var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        try
        {
            if (en.EnumAudioEndpoints(2 /* both directions */, 1 /* active */, out var list) != 0) return found;
            list.GetCount(out int n);
            for (int i = 0; i < n; i++)
            {
                if (list.Item(i, out var dev) != 0) continue;
                try
                {
                    dev.GetId(out var id);
                    dev.OpenPropertyStore(0, out var store);
                    string name = Str(store, DeviceProps, 14) ?? "", bus = Str(store, DeviceProps, 24) ?? "";
                    int ff = (int)Num(store, EndpointProps, 0);
                    Release(store);
                    // Bluetooth, USB and virtual devices are listed elsewhere, or are not hardware at all.
                    if (bus.StartsWith("BTH", StringComparison.OrdinalIgnoreCase) || bus.StartsWith("USB", StringComparison.OrdinalIgnoreCase) || bus.Equals("ROOT", StringComparison.OrdinalIgnoreCase)) continue;
                    var j = JackOf(dev);
                    // port 0: a jack only, not a built-in part (1) or a jack that also mutes one (2)
                    if (j is { } d && d.port == 0 && d.connected != 0 && PlugTypes.Contains(d.conn))
                        found.Add(new Jack(name, id != null && id.StartsWith("{0.0.0.", StringComparison.Ordinal), ff, d.geo));
                }
                catch { /* an endpoint that went away while being read */ }
                finally { Release(dev); }
            }
            Release(list);
        }
        finally { Release(en); }
        return found;
    }

    // The first jack the endpoint's driver describes, if it describes any.
    static JackDesc? JackOf(IMMDevice dev)
    {
        if (dev.Activate(ref TopologyId, 1, IntPtr.Zero, out var t) != 0) return null;
        IConnector con = null, other = null; object jo = null;
        try
        {
            var topo = (IDeviceTopology)t;
            if (topo.GetConnector(0, out con) != 0 || con.GetConnectedTo(out other) != 0) return null;
            if (((IPart)other).Activate(1, ref JackId, out jo) != 0) return null;
            var jd = (IKsJackDescription)jo;
            if (jd.GetJackCount(out uint jn) != 0 || jn == 0) return null;
            return jd.GetJackDescription(0, out var d) == 0 ? d : null;
        }
        finally { Release(jo); Release(other); Release(con); Release(t); }
    }

    static string Str(IPropertyStore s, Guid g, int pid)
    {
        var k = new PKey { fmtid = g, pid = pid };
        if (s.GetValue(ref k, out var v) != 0) return null;
        try { return v.vt == 31 /* VT_LPWSTR */ ? Marshal.PtrToStringUni(v.p) : null; }
        finally { PropVariantClear(ref v); }
    }

    static uint Num(IPropertyStore s, Guid g, int pid)
    {
        var k = new PKey { fmtid = g, pid = pid };
        if (s.GetValue(ref k, out var v) != 0) return 0;
        try { return v.vt == 19 /* VT_UI4 */ ? v.u : 0; }
        finally { PropVariantClear(ref v); }
    }

    static void Release(object o) { if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); }
}
