using System.Globalization;
using System.Management;

namespace Sunyx.Hw;

// Lenovo Legion firmware, through Lenovo's WMI classes in root\WMI. Windows only opens them to
// administrators.
static class Legion
{
    public sealed class Status
    {
        public int? CpuTemp, GpuTemp, FanMode, KbLight, WinKey, Touchpad, Od, Igpu, Gsync;
        public List<int> Fans = new();
        public List<Light> Lights = new();
    }

    public sealed record Light(int? Id, int? Type, int? Iface, int? State, int? Level);

    static readonly object gate = new();
    static ManagementObject zone, fan, other;

    static ManagementObject First(string cls) => Wmi.First("SELECT * FROM " + cls, @"root\WMI");

    // One of LENOVO_GAMEZONE_DATA's Get... methods, or null when this model lacks it.
    static int? M(string method)
    {
        try { return Convert.ToInt32(zone.InvokeMethod(method, null, null)?["Data"], CultureInfo.InvariantCulture); }
        catch { return null; }
    }

    // A temperature in °C, or null. Older models answer GetCPUTemp and GetGPUTemp. Newer ones (this
    // Gen 10 among them) answer 0 there and report the temperature as a LENOVO_OTHER_METHOD feature
    // instead. 0 is never a real reading.
    static int? Temp(string method, uint feature)
    {
        static int? Real(int? t) => t is > 0 and < 150 ? t : null;
        return Real(M(method)) ?? Real(Feature(feature));
    }

    // One of LENOVO_OTHER_METHOD's feature values (a read), or null when this model lacks the class or the feature.
    static int? Feature(uint id)
    {
        try
        {
            other ??= First("LENOVO_OTHER_METHOD");
            if (other == null) return null;
            var p = other.GetMethodParameters("GetFeatureValue");
            p["IDs"] = id;
            return Convert.ToInt32(other.InvokeMethod("GetFeatureValue", p, null)["Value"], CultureInfo.InvariantCulture);
        }
        catch { return null; }
    }

    public static Status Read()
    {
        lock (gate)
        {
            zone ??= First("LENOVO_GAMEZONE_DATA") ?? throw new InvalidOperationException("This laptop has no Lenovo Legion firmware interface");
            var s = new Status
            {
                KbLight = M("GetKeyboardLight"), FanMode = M("GetSmartFanMode"), CpuTemp = Temp("GetCPUTemp", 0x05040000), GpuTemp = Temp("GetGPUTemp", 0x05050000),
                WinKey = M("GetWinKeyStatus"), Touchpad = M("GetTPStatus"), Od = M("GetODStatus"), Igpu = M("GetIGPUModeStatus"), Gsync = M("GetGSyncStatus"),
            };
            s.Fans = Fans();
            s.Lights = Lights();
            return s;
        }
    }

    // Only the readings that change by the second: temperatures, thermal mode and fans, without the lights.
    // Sunyx Remote (remote/Controls.cs) reads these every few seconds.
    public static Status Quick()
    {
        lock (gate)
        {
            zone ??= First("LENOVO_GAMEZONE_DATA") ?? throw new InvalidOperationException("This laptop has no Lenovo Legion firmware interface");
            return new Status { FanMode = M("GetSmartFanMode"), CpuTemp = Temp("GetCPUTemp", 0x05040000), GpuTemp = Temp("GetGPUTemp", 0x05050000), Fans = Fans() };
        }
    }

    // One of the Set... methods. The caller has checked the method and the value.
    public static void Set(string method, uint value)
    {
        lock (gate)
        {
            zone ??= First("LENOVO_GAMEZONE_DATA") ?? throw new InvalidOperationException("This laptop has no Lenovo Legion firmware interface");
            var p = zone.GetMethodParameters(method);
            p["Data"] = value;
            zone.InvokeMethod(method, p, null);
        }
    }

    // The logo and port lights the firmware drives, with their current state.
    static List<Light> Lights()
    {
        var list = new List<Light>();
        try
        {
            var lm = First("LENOVO_LIGHTING_METHOD");
            if (lm == null) return list;
            foreach (var ld in Wmi.All("SELECT * FROM LENOVO_LIGHTING_DATA", @"root\WMI"))
            {
                int? id = Wmi.I(ld, "Lighting_Id"), state = null, level = null;
                try
                {
                    var p = lm.GetMethodParameters("Get_Lighting_Current_Status");
                    p["Lighting_ID"] = (byte)(id ?? 0);
                    var r = lm.InvokeMethod("Get_Lighting_Current_Status", p, null);
                    state = Wmi.I(r, "Current_State_Type"); level = Wmi.I(r, "Current_Brightness_Level");
                }
                catch { /* this light has no reading */ }
                list.Add(new Light(id, Wmi.I(ld, "Lighting_Type"), Wmi.I(ld, "Control_Interface"), state, level));
            }
        }
        catch { list.Clear(); }
        return list;
    }

    static List<int> Fans()
    {
        var rpm = new List<int>();
        try
        {
            fan ??= First("LENOVO_FAN_METHOD");
            if (fan != null)
            {
                for (byte i = 0; i < 2; i++)
                {
                    var p = fan.GetMethodParameters("Fan_GetCurrentFanSpeed");
                    p["FanID"] = i;
                    rpm.Add(Convert.ToInt32(fan.InvokeMethod("Fan_GetCurrentFanSpeed", p, null)["CurrentFanSpeed"], CultureInfo.InvariantCulture));
                }
                return rpm;
            }
        }
        catch { fan = null; rpm.Clear(); }
        try
        {
            // Newer models report fan speed through this class instead.
            other ??= First("LENOVO_OTHER_METHOD");
            if (other == null) return rpm;
            foreach (uint id in new uint[] { 0x04030001, 0x04030002 })
            {
                var p = other.GetMethodParameters("GetFeatureValue");
                p["IDs"] = id;
                rpm.Add(Convert.ToInt32(other.InvokeMethod("GetFeatureValue", p, null)["Value"], CultureInfo.InvariantCulture));
            }
        }
        catch { rpm.Clear(); }
        return rpm;
    }
}
