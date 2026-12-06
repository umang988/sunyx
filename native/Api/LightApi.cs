using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Win32.SafeHandles;

namespace LegionHub.Api;

// Keyboard lighting (src/lighting.js). Talks to the keyboard's RGB controller (ITE "Spectrum",
// vendor 048D) with 960-byte HID feature reports:
//   [7, operation, sizeLo, sizeHi, payload...]
// Replies use the same shape; size is the payload length. The controller answers a beat late, so
// reads retry until the reply matches the request. The Electron app compiled this same code into
// PowerShell on every call; here it is called directly.
static class LightApi
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFile(string n, uint access, uint share, IntPtr sa, uint disp, uint flags, IntPtr t);
    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_SetFeature(SafeFileHandle h, byte[] b, int len);
    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_GetFeature(SafeFileHandle h, byte[] b, int len);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_List_Size(out int len, ref Guid cls, string device, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_List(ref Guid cls, string device, char[] buffer, int len, int flags);

    static Guid HidClass = new("4d1e55b2-f16f-11cf-88cb-001111000030");
    static readonly object gate = new();   // one conversation with the controller at a time

    static SafeFileHandle Open(string path) => CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
    static byte[] Req(byte op, byte v) { var r = new byte[960]; r[0] = 7; r[1] = op; r[2] = 0xC0; r[3] = 3; r[4] = v; return r; }

    static int Get(string path, byte op)
    {
        using var h = Open(path);
        if (h.IsInvalid || !HidD_SetFeature(h, Req(op, 0), 960)) return -1;
        for (int t = 0; t < 12; t++)
        {
            Thread.Sleep(25);
            var res = new byte[960]; res[0] = 7;
            if (!HidD_GetFeature(h, res, 960)) return -1;
            if (res[0] == 7 && res[1] == op) return res[4];
        }
        return -1;
    }

    static bool Set(string path, byte op, byte v)
    {
        using var h = Open(path);
        return !h.IsInvalid && HidD_SetFeature(h, Req(op, v), 960);
    }

    // Sends a full request given as hex. With read, returns the reply payload as hex.
    static string Xfer(string path, string hex, int expect, bool read)
    {
        var req = new byte[960];
        for (int i = 0; i < hex.Length / 2 && i < 960; i++) req[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        using var h = Open(path);
        if (h.IsInvalid) throw new Bad("The keyboard lighting controller could not be opened");
        for (int attempt = 0; attempt < 4; attempt++)
        {
            if (!HidD_SetFeature(h, req, 960)) throw new Bad("The keyboard did not accept the request");
            if (!read) { Thread.Sleep(80); return ""; }
            for (int t = 0; t < 12; t++)
            {
                Thread.Sleep(25);
                var res = new byte[960]; res[0] = 7;
                if (!HidD_GetFeature(h, res, 960)) break;
                if (res[1] != req[1] || (expect >= 0 && res[4] != expect)) continue;
                int n = Math.Min(res[2] + 256 * res[3], 956);
                return Convert.ToHexString(res, 4, n);
            }
            Thread.Sleep(120);
        }
        throw new Bad("The keyboard did not answer");
    }

    // Every present HID interface whose path contains all the given parts (lower case).
    static List<string> Hid(params string[] parts)
    {
        var found = new List<string>();
        if (CM_Get_Device_Interface_List_Size(out int len, ref HidClass, null, 0) != 0 || len <= 1) return found;
        var buf = new char[len];
        if (CM_Get_Device_Interface_List(ref HidClass, null, buf, len, 0) != 0) return found;
        foreach (var p in new string(buf).Split('\0', StringSplitOptions.RemoveEmptyEntries))
            if (parts.All(x => p.Contains(x, StringComparison.OrdinalIgnoreCase))) found.Add(p);
        return found;
    }

    // The controller answers on its second collection; the light bars sit on interface 1.
    static string KbPath() => Hid("vid_048d&pid_c1", "&col02#").FirstOrDefault(p => Get(p, 0xCD) >= 0);

    static JsonObject KbState(string kb)
    {
        bool bars = Hid("vid_048d&pid_c1", "&mi_01#").Count > 0;
        if (kb == null) return new JsonObject { ["supported"] = false, ["bars"] = bars };
        return new JsonObject { ["supported"] = true, ["brightness"] = Get(kb, 0xCD), ["profile"] = Get(kb, 0xCA), ["logo"] = Get(kb, 0xA5), ["bars"] = bars };
    }

    static string NeedKb() => KbPath() ?? throw new Bad("Keyboard lighting controller not found");
    static void UseProfile(string kb, int p) { if (Get(kb, 0xCA) != p) { Set(kb, 0xC8, (byte)p); Thread.Sleep(150); } }
    static string ReadFx(string kb, int p) => Xfer(kb, "07CCC003" + Hx(p), p, true);
    static JsonObject StateFx(string kb, out string fx)
    {
        var st = KbState(kb);
        fx = ReadFx(kb, (int)Args.Number(st["profile"]));
        return st;
    }
    static JsonObject WithFx(JsonObject st, string fx)
    {
        if (Args.Truthy(st["supported"])) st["effects"] = ParseEffects(fx ?? "");
        return st;
    }

    // ---- effect layers codec ---------------------------------------------------
    // Every LED the controller drives: 101 keys, the U-shaped front light bar (501-510), the rear
    // strip (1001-1018) and one extra LED (1501).
    static readonly HashSet<int> Leds = BuildLeds();
    static HashSet<int> BuildLeds()
    {
        var s = new HashSet<int>();
        foreach (var r in "01-14,16-22,26-29,38,40,42-51,55,58-5D,5F,68,6A,6D-77,79,7B,7C,7F,80,82,83,87,88,8D,8E,90,92,96-98,9A-9D,9F,A1,A3,A5,A7".Split(','))
        {
            var ab = r.Split('-').Select(x => Convert.ToInt32(x, 16)).ToArray();
            for (int i = ab[0]; i <= (ab.Length > 1 ? ab[1] : ab[0]); i++) s.Add(i);
        }
        for (int i = 0; i < 10; i++) s.Add(501 + i);
        for (int i = 0; i < 18; i++) s.Add(1001 + i);
        s.Add(1501);
        return s;
    }
    // What each effect type takes: s speed, d direction, w spin, c colours, r random colours allowed
    static readonly Dictionary<int, string> Fx = new() { [1] = "sw", [2] = "sd", [3] = "scr", [4] = "scr", [5] = "sdcr", [6] = "scr", [7] = "scr", [8] = "scr", [9] = "", [10] = "", [11] = "c", [12] = "scr" };
    static string Hx(int n) => (n & 255).ToString("X2");

    // payload: profile, 1, 1, then per layer:
    //   number, 6, (1 type)(2 speed)(3 spin)(4 direction)(5 colour mode)(6 0), nColours, RGB..., nKeys, uint16 codes...
    static JsonArray ParseEffects(string hex)
    {
        var b = new int[hex.Length / 2];
        for (int j = 0; j < b.Length; j++) b[j] = Convert.ToInt32(hex.Substring(j * 2, 2), 16);
        int At(int k) => k < b.Length ? b[k] : 0;
        var outp = new JsonArray();
        int i = 3;
        while (i + 2 <= b.Length)
        {
            int n = b[i + 1];
            if (b[i] == 0 || n == 0) break;   // zero padding after the last layer
            var f = new Dictionary<int, int>();
            i += 2;
            for (int j = 0; j < n; j++, i += 2) f[At(i)] = At(i + 1);
            var colors = new JsonArray();
            int c = At(i++);
            for (; c > 0; c--, i += 3) colors.Add(new JsonArray(At(i), At(i + 1), At(i + 2)));
            var keys = new JsonArray();
            int kc = At(i++);
            for (; kc > 0; kc--, i += 2) keys.Add(At(i) | (At(i + 1) << 8));
            if (i > b.Length) break;
            outp.Add(new JsonObject
            {
                ["type"] = f.GetValueOrDefault(1), ["speed"] = f.GetValueOrDefault(2), ["clockwise"] = f.GetValueOrDefault(3),
                ["direction"] = f.GetValueOrDefault(4), ["colorMode"] = f.GetValueOrDefault(5), ["colors"] = colors, ["keys"] = keys,
            });
        }
        return outp;
    }

    static (string hex, string body) BuildEffects(int profile, JsonNode effects)
    {
        if (effects is not JsonArray list || list.Count == 0 || list.Count > 24) throw new Bad("A profile needs between 1 and 24 effect layers");
        var used = new HashSet<int>();
        var body = new StringBuilder(Hx(profile) + "0101");
        for (int idx = 0; idx < list.Count; idx++)
        {
            var e = list[idx] as JsonObject;
            double t = Args.Number(e?["type"]);
            if (double.IsNaN(t) || t != Math.Floor(t) || !Fx.TryGetValue((int)t, out var cap)) throw new Bad("Unknown effect type");
            int type = (int)t;
            int Int(JsonNode v, int lo, int hi, int dflt) { double n = Math.Round(Args.Number(v), MidpointRounding.AwayFromZero); return n >= lo && n <= hi ? (int)n : dflt; }
            int speed = cap.Contains('s') ? Int(e?["speed"], 1, 3, 2) : 0;
            int clockwise = cap.Contains('w') ? Int(e?["clockwise"], 1, 2, 1) : 0;
            int direction = cap.Contains('d') ? Int(e?["direction"], 1, 4, 3) : 0;
            var colors = new List<int[]>();
            if (cap.Contains('c') && e?["colors"] is JsonArray cs)
                foreach (var c in cs.Take(type == 11 ? 1 : 4))
                    colors.Add(new[] { 0, 1, 2 }.Select(j => Int(c is JsonArray ca && j < ca.Count ? ca[j] : null, 0, 255, 0)).ToArray());
            int colorMode = 0;
            if (cap.Contains('c'))
            {
                bool random = e?["colorMode"] is JsonValue cm && cm.TryGetValue(out double cmv) && cmv == 1;
                if (cap.Contains('r') && (random || colors.Count == 0)) { colorMode = 1; colors.Clear(); }
                else { colorMode = 2; if (colors.Count == 0) colors.Add(new[] { 255, 255, 255 }); }
            }
            var keys = new List<int>();
            if (e?["keys"] is JsonArray ks)
                foreach (var k in ks)
                {
                    double kv = Args.Number(k);
                    int key = double.IsNaN(kv) || kv != Math.Floor(kv) ? int.MinValue : (int)kv;
                    if (!keys.Contains(key)) keys.Add(key);
                }
            if (keys.Count == 0) throw new Bad("Layer " + (idx + 1) + " has no keys assigned");
            foreach (var k in keys)
            {
                if (!Leds.Contains(k)) throw new Bad("Unknown key in layer " + (idx + 1));
                if (!used.Add(k)) throw new Bad("A key is assigned to two layers");
            }
            body.Append(Hx(idx + 1)).Append("06").Append("01").Append(Hx(type)).Append("02").Append(Hx(speed)).Append("03").Append(Hx(clockwise))
                .Append("04").Append(Hx(direction)).Append("05").Append(Hx(colorMode)).Append("0600")
                .Append(Hx(colors.Count)).Append(string.Concat(colors.Select(c => string.Concat(c.Select(Hx)))))
                .Append(Hx(keys.Count)).Append(string.Concat(keys.Select(k => Hx(k) + Hx(k >> 8))));
        }
        int len = body.Length / 2;
        if (len > 956) throw new Bad("That design is too large for the keyboard to store");
        return ("07CB" + Hx(len) + Hx(len >> 8) + body, body.ToString());
    }

    static int ProfileNo(JsonNode p)
    {
        double n = Math.Round(Args.Number(p), MidpointRounding.AwayFromZero);
        if (!(n >= 1 && n <= 6)) throw new Bad("Profile must be 1 to 6");
        return (int)n;
    }

    static void On(string name, Func<Args, object> fn) => Api.Sync(name, a => { lock (gate) return fn(a); });

    public static void Register()
    {
        On("light.get", _ => KbState(KbPath()));

        On("light.set", a =>
        {
            double v = Math.Round(a.Num("value"), MidpointRounding.AwayFromZero);
            (int lo, int hi, byte op) spec = a.Str("what") switch
            {
                "brightness" => (0, 9, (byte)0xCE),
                "profile" => (1, 6, (byte)0xC8),
                "logo" => (0, 1, (byte)0xA6),
                _ => throw new Bad("Unknown setting"),
            };
            if (!(v >= spec.lo && v <= spec.hi)) throw new Bad("Value out of range");
            var kb = NeedKb();
            if (!Set(kb, spec.op, (byte)v)) throw new Bad("The keyboard did not accept the change");
            Thread.Sleep(150);
            return KbState(kb);
        });

        // Full state plus the effect layers of the active profile. Given a profile number it first
        // switches the keyboard to that profile.
        On("light.load", a =>
        {
            int p = a["profile"] == null ? 0 : ProfileNo(a["profile"]);
            var kb = KbPath();
            if (kb == null) return KbState(null);
            if (p > 0) UseProfile(kb, p);
            return WithFx(StateFx(kb, out var fx), fx);
        });

        // Reads another profile's layers for "copy from". Asking for a profile's layers makes the
        // controller switch to it, so switch back afterwards.
        On("light.peek", a =>
        {
            int p = ProfileNo(a["profile"]);
            var kb = NeedKb();
            int was = Get(kb, 0xCA);
            var fx = ReadFx(kb, p);
            if (was >= 1) UseProfile(kb, was);
            return ParseEffects(fx);
        });

        // Stores effect layers in a profile, then reads back what the keyboard kept.
        On("light.apply", a =>
        {
            int p = ProfileNo(a["profile"]);
            var (hex, body) = BuildEffects(p, a["effects"]);
            var kb = NeedKb();
            UseProfile(kb, p);
            Xfer(kb, hex, -1, false);
            var st = StateFx(kb, out var fx);
            st["verified"] = fx == body;
            return WithFx(st, fx);
        });

        // Puts a profile back to the keyboard's built-in default.
        On("light.reset", a =>
        {
            int p = ProfileNo(a["profile"]);
            var kb = NeedKb();
            UseProfile(kb, p);
            Xfer(kb, "07C9C003" + Hx(p), -1, false);
            Thread.Sleep(250);
            return WithFx(StateFx(kb, out var fx), fx);
        });
    }
}
