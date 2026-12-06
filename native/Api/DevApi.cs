using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace LegionHub.Api;

// Connected devices and the mouse, touchpad and keyboard settings (src/devices.js).
// The settings go through SystemParametersInfo wherever Windows offers it: the change is live at
// once and Windows stores it itself. The Electron app compiled the same calls into PowerShell on
// every read; here they are direct.
static class DevApi
{
    // TOUCHPAD_PARAMETERS (Windows 11 24H2+): f1 is what the hardware is and does, f2 the user's switches.
    [StructLayout(LayoutKind.Sequential)] struct TP { public uint ver, contacts, legacy, f1, f2, sens, speed, haptic, force, zoneW, zoneH; }
    // STICKYKEYS, TOGGLEKEYS and FILTERKEYS all start with a size and a flags word.
    [StructLayout(LayoutKind.Sequential)] struct AK { public uint cb, flags, a, b, c, d; }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] static extern bool SpiTp(uint a, uint u, ref TP p, uint f);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] static extern bool SpiAk(uint a, uint u, ref AK p, uint f);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] static extern bool SpiRef(uint a, uint u, ref uint p, uint f);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] static extern bool SpiPtr(uint a, uint u, IntPtr p, uint f);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] static extern bool SpiArr(uint a, uint u, int[] p, uint f);
    [DllImport("user32.dll")] static extern uint GetDoubleClickTime();
    [DllImport("user32.dll")] static extern uint GetCaretBlinkTime();
    [DllImport("user32.dll")] static extern bool SetCaretBlinkTime(uint ms);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int LCIDToLocaleName(uint lcid, StringBuilder name, int size, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetLocaleInfoEx(string locale, uint type, StringBuilder data, int size);

    static uint Get(uint a) { uint v = 0; SpiRef(a, 0, ref v, 0); return v; }
    static bool SetU(uint a, uint v) => SpiPtr(a, v, IntPtr.Zero, 3);                 // value travels in uiParam
    static bool SetP(uint a, uint v) => SpiPtr(a, 0, new IntPtr((long)v), 3);        // value travels in pvParam
    static bool Accel(bool on) => SpiArr(4, 0, on ? new[] { 6, 10, 1 } : new[] { 0, 0, 0 }, 3);
    static uint Ak(uint a, uint cb) { var k = new AK { cb = cb }; return SpiAk(a, cb, ref k, 0) ? k.flags : 0; }
    static bool AkSet(uint a, uint cb, uint bit, bool on)
    {
        var k = new AK { cb = cb };
        if (!SpiAk(a, cb, ref k, 0)) return false;
        k.flags = on ? k.flags | bit : k.flags & ~bit;
        return SpiAk(a + 1, cb, ref k, 3);
    }
    static bool Pad(ref TP p) { p = new TP { ver = 1 }; return SpiTp(0xAE, 44, ref p, 0); }
    // field 1/2: one bit of f1/f2. 3 sensitivity, 4 cursor speed, 5 haptic strength, 6 click force. 0 re-applies what is set.
    static bool PadSet(int field, int bit, uint v)
    {
        var p = new TP();
        if (!Pad(ref p) || (p.f1 & 1) == 0) return false;
        uint m = 1u << bit;
        switch (field)
        {
            case 1: p.f1 = v != 0 ? p.f1 | m : p.f1 & ~m; break;
            case 2: p.f2 = v != 0 ? p.f2 | m : p.f2 & ~m; break;
            case 3: p.sens = v; break;
            case 4: p.speed = v; break;
            case 5: p.haptic = v; break;
            case 6: p.force = v; break;
        }
        return SpiTp(0xAF, 44, ref p, 3);
    }
    static bool B(uint v, int n) => ((v >> n) & 1) != 0;

    const string PadKey = @"Software\Microsoft\Windows\CurrentVersion\PrecisionTouchPad";

    // Multi-finger gestures are not part of the touchpad API; Windows keeps them only in the registry.
    static bool Gesture(string name, int v)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(PadKey)) k.SetValue(name, v, RegistryValueKind.DWord);
        PadSet(0, 0, 0);
        return true;
    }

    static void SetKey(string key, string name, object value, RegistryValueKind kind)
    {
        using var k = Registry.CurrentUser.CreateSubKey(key);
        k.SetValue(name, value, kind);
    }

    // Every setting the page may change: which values are allowed, and how it is applied (false when Windows refuses).
    static readonly Dictionary<string, (Func<int, bool> fits, Func<int, bool> apply)> InputSet = new()
    {
        // mouse and pointer
        ["speed"] = (R(1, 20), v => SetP(0x71, (uint)v)),
        ["accel"] = (OnOff, v => Accel(v != 0)),
        ["swap"] = (OnOff, v => SetU(0x21, (uint)v)),
        ["lines"] = (v => v == -1 || (v >= 1 && v <= 100), v => SetU(0x69, v < 0 ? uint.MaxValue : (uint)v)),   // -1: one screen per notch
        ["chars"] = (R(1, 100), v => SetU(0x6D, (uint)v)),
        ["hover"] = (OnOff, v => SetP(0x201D, v != 0 ? 2u : 0u)),
        ["dbl"] = (R(200, 900), v => SetU(0x20, (uint)v)),
        ["clickLock"] = (OnOff, v => SetP(0x101F, (uint)v)),
        ["trails"] = (R(0, 16), v => SetU(0x5D, (uint)v)),
        ["snap"] = (OnOff, v => SetU(0x60, (uint)v)),
        ["vanish"] = (OnOff, v => SetP(0x1021, (uint)v)),
        ["sonar"] = (OnOff, v => SetP(0x101D, (uint)v)),
        // keyboard
        ["repeat"] = (R(0, 31), v => SetU(0x0B, (uint)v)),
        ["delay"] = (R(0, 3), v => SetU(0x17, (uint)v)),
        // -1: no blinking. The live call lasts the session, the registry carries it over.
        ["blink"] = (v => v == -1 || (v >= 200 && v <= 1200), v => { SetKey(@"Control Panel\Desktop", "CursorBlinkRate", v.ToString(), RegistryValueKind.String); return SetCaretBlinkTime(v < 0 ? uint.MaxValue : (uint)v); }),
        ["cues"] = (OnOff, v => SetP(0x100B, (uint)v)),
        ["sticky"] = (OnOff, v => AkSet(0x3A, 8, 1, v != 0)),
        ["stickyKey"] = (OnOff, v => AkSet(0x3A, 8, 4, v != 0)),
        ["filter"] = (OnOff, v => AkSet(0x32, 24, 1, v != 0)),
        ["filterKey"] = (OnOff, v => AkSet(0x32, 24, 4, v != 0)),
        ["toggle"] = (OnOff, v => AkSet(0x34, 8, 1, v != 0)),
        ["toggleKey"] = (OnOff, v => AkSet(0x34, 8, 4, v != 0)),
        ["prtsc"] = (OnOff, v => { SetKey(@"Control Panel\Keyboard", "PrintScreenKeyForSnippingEnabled", v, RegistryValueKind.DWord); return true; }),
        ["numlock"] = (OnOff, v => { SetKey(@"Control Panel\Keyboard", "InitialKeyboardIndicators", (2 * v).ToString(), RegistryValueKind.String); return true; }),
        // touchpad
        ["padOn"] = (OnOff, v => PadSet(1, 3, (uint)v)),
        ["padWithMouse"] = (OnOff, v => PadSet(2, 0, (uint)v)),
        ["padHaptic"] = (OnOff, v => PadSet(2, 1, (uint)v)),
        ["padTap"] = (OnOff, v => PadSet(2, 2, (uint)v)),
        ["padTapDrag"] = (OnOff, v => PadSet(2, 3, (uint)v)),
        ["padTwoTap"] = (OnOff, v => PadSet(2, 4, (uint)v)),
        ["padCorner"] = (OnOff, v => PadSet(2, 5, (uint)v)),
        ["padPan"] = (OnOff, v => PadSet(2, 7, (uint)v)),
        ["padZoom"] = (OnOff, v => PadSet(2, 8, (uint)v)),
        ["padReverse"] = (OnOff, v => PadSet(2, 9, (uint)v)),
        ["padSens"] = (R(0, 4), v => PadSet(3, 0, (uint)v)),
        ["padSpeed"] = (R(1, 20), v => PadSet(4, 0, (uint)v)),
        ["padHapticLevel"] = (R(0, 100), v => PadSet(5, 0, (uint)v)),
        ["padForce"] = (R(0, 100), v => PadSet(6, 0, (uint)v)),
        ["padSwipe3"] = (R(0, 3), v => Gesture("ThreeFingerSlideEnabled", v)),
        ["padTap3"] = (R(0, 4), v => Gesture("ThreeFingerTapEnabled", v)),
        ["padSwipe4"] = (R(0, 3), v => Gesture("FourFingerSlideEnabled", v)),
        ["padTap4"] = (R(0, 4), v => Gesture("FourFingerTapEnabled", v)),
    };
    static bool OnOff(int v) => v is 0 or 1;
    static Func<int, bool> R(int lo, int hi) => v => v >= lo && v <= hi;

    public static void Register()
    {
        // Asked once per visit (and the page says it takes a while), so the Electron app's script is kept.
        Api.On("dev.list", async _ =>
        {
            // Read beside the script, which takes far longer. A failure only leaves the jack out.
            var jacks = Task.Run(() => { try { return Hw.Audio.Jacks(); } catch { return new List<Hw.Audio.Jack>(); } });
            var d = await Ps.Json("""
                $sys = '00000000-0000-0000-ffff-ffffffffffff'
                $generic = 'USB Composite Device', 'USB Input Device', 'USB Mass Storage Device', 'USB Attached SCSI (UAS) Mass Storage Device'
                $usb = Get-PnpDevice -PresentOnly -ea 0 | ? { $_.InstanceId -match '^USB\\VID_[0-9A-F]{4}&PID_[0-9A-F]{4}\\' } | % {
                  $p = @{}
                  Get-PnpDeviceProperty -InstanceId $_.InstanceId -KeyName DEVPKEY_Device_LocationInfo, DEVPKEY_Device_BusReportedDeviceDesc, DEVPKEY_Device_RemovalPolicy -ea 0 | % { $p[$_.KeyName] = $_.Data }
                  $bus = "$($p.DEVPKEY_Device_BusReportedDeviceDesc)".Trim()
                  $name = if ($bus -and ($generic -contains $_.FriendlyName -or !$_.FriendlyName)) { $bus } else { "$($_.FriendlyName)" }
                  @{ name = $name; cls = "$($_.Class)"; loc = "$($p.DEVPKEY_Device_LocationInfo)"; builtIn = ([int]$p.DEVPKEY_Device_RemovalPolicy -eq 1)
                     maker = "$($_.Manufacturer)"; id = $_.InstanceId; ok = ($_.Status -eq 'OK') }
                }
                $bt = Get-PnpDevice -Class Bluetooth -ea 0 | % {
                  if ($_.InstanceId -match '^BTH(ENUM|LE)\\DEV_([0-9A-F]{12})') {
                    $mac = $Matches[2]
                    $p = @{}   # 15: connected. 4: Bluetooth class of device, which says what kind of thing it is
                    Get-PnpDeviceProperty -InstanceId $_.InstanceId -KeyName '{83DA6326-97A6-4088-9453-A1923F573B29} 15', '{2BD67D8B-8BEB-48D5-87E0-6CDA3428040A} 4' -ea 0 | % { $p[$_.KeyName] = $_.Data }
                    @{ name = "$($_.FriendlyName)"; mac = $mac; connected = [bool]$p['{83DA6326-97A6-4088-9453-A1923F573B29} 15']; cod = [int]$p['{2BD67D8B-8BEB-48D5-87E0-6CDA3428040A} 4'] }
                  }
                }
                # How each display is wired: 0x80000000, embedded DisplayPort (11), UDI embedded (13) and LVDS (6) are the laptop's own panel.
                $wired = @{}
                Get-CimInstance -Namespace root\wmi -ClassName WmiMonitorConnectionParams -ea 0 | % { $wired[($_.InstanceName -replace '_\d+$', '').ToUpper()] = [int64]$_.VideoOutputTechnology }
                $other = Get-PnpDevice -PresentOnly -Class Monitor, AudioEndpoint, Camera, DiskDrive -ea 0 | % {
                  $t = $wired[$_.InstanceId.ToUpper()]
                  @{ name = "$($_.FriendlyName)"; cls = "$($_.Class)"; ext = ($_.Class -eq 'Monitor' -and $t -ne $null -and (2147483648, 11, 13, 6) -notcontains $t) }
                }
                @{ usb = @($usb); bt = @($bt); other = @($other) }
                """);
            var usb = new JsonArray();
            foreach (var u in Ps.Arr(d?["usb"]))
            {
                var o = (JsonObject)u.DeepClone();
                var m = Regex.Match(o["loc"]?.ToString() ?? "", @"Port_#(\d+)\.Hub_#(\d+)");
                var ids = Regex.Match(o["id"]?.ToString() ?? "", "VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase);
                o["port"] = m.Success ? $"{int.Parse(m.Groups[2].Value)}.{int.Parse(m.Groups[1].Value)}" : null;
                o["vid"] = ids.Success ? ids.Groups[1].Value : null;
                o["pid"] = ids.Success ? ids.Groups[2].Value : null;
                usb.Add(o);
            }
            var bt = new Dictionary<string, JsonObject>();
            var order = new List<string>();
            foreach (var b in Ps.Arr(d?["bt"]))
            {
                var mac = b?["mac"]?.ToString() ?? "";
                bt.TryGetValue(mac, out var cur);
                if (cur == null) order.Add(mac);
                bt[mac] = new JsonObject
                {
                    ["name"] = b?["name"]?.ToString(),
                    ["mac"] = Regex.Replace(mac, "(..)(?=.)", "$1:"),
                    ["connected"] = Args.Truthy(b?["connected"]) || (cur != null && Args.Truthy(cur["connected"])),
                    ["cod"] = Args.Truthy(b?["cod"]) ? Args.Number(b["cod"]) : cur != null ? Args.Number(cur["cod"]) : 0,
                };
            }
            // What is in the headphone jack. Its endpoints also come up in the device list, where they would
            // pass for the built-in speakers and microphone; they are marked there so the page can tell.
            var jack = await jacks;
            var onJack = jack.Select(j => j.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var other = new JsonArray();
            foreach (var o in Ps.Arr(d?["other"]))
            {
                var c = (JsonObject)o.DeepClone();
                if (c["cls"]?.ToString() == "AudioEndpoint" && onJack.Contains(c["name"]?.ToString() ?? "")) c["jack"] = true;
                other.Add(c);
            }
            return new { usb, bt = order.Select(k => bt[k]), other, jack = jack.Select(j => new { name = j.Name, @out = j.Out, ff = j.FormFactor, side = j.Side }) };
        });

        Api.Sync("dev.input", _ => Input());

        Api.Sync("dev.setInput", a =>
        {
            var what = a.Str("what");
            if (what == null || !InputSet.TryGetValue(what, out var spec)) throw new Bad("Unknown setting");
            double v = a.Num("value");
            if (double.IsNaN(v) || v != Math.Floor(v) || !spec.fits((int)v)) throw new Bad("Value out of range");
            if (!spec.apply((int)v)) throw new Bad("Windows refused the change");
            return true;
        });
    }

    // Everything Windows itself offers for the three, read live in one go.
    static object Input()
    {
        using var ms = Registry.CurrentUser.OpenSubKey(@"Control Panel\Mouse");
        using var kb = Registry.CurrentUser.OpenSubKey(@"Control Panel\Keyboard");
        uint lines = Get(0x68);
        var mouse = new
        {
            speed = (int)Get(0x70), accel = Int(ms?.GetValue("MouseSpeed")) > 0, swap = GetSystemMetrics(23) != 0,
            lines = lines > 1000 ? -1 : (int)lines, chars = (int)Get(0x6C), hover = Get(0x201C) != 0,
            dbl = (int)GetDoubleClickTime(), clickLock = Get(0x101E) != 0, trails = (int)Get(0x5E),
            snap = Get(0x5F) != 0, vanish = Get(0x1020) != 0, sonar = Get(0x101C) != 0,
        };

        uint blink = GetCaretBlinkTime(), sk = Ak(0x3A, 8), fk = Ak(0x32, 24), tk = Ak(0x34, 8);
        var prt = kb?.GetValue("PrintScreenKeyForSnippingEnabled");   // absent until someone changes it; Windows 11 then treats it as on
        var keys = new
        {
            repeat = (int)Get(0x0A), delay = (int)Get(0x16), blink = blink > 100000 ? -1 : (int)blink, cues = Get(0x100A) != 0,
            sticky = B(sk, 0), stickyKey = B(sk, 2), filter = B(fk, 0), filterKey = B(fk, 2), toggle = B(tk, 0), toggleKey = B(tk, 2),
            prtsc = prt == null || Int(prt) != 0, numlock = (Int(kb?.GetValue("InitialKeyboardIndicators")) & 2) != 0,
            layouts = Layouts(),
        };

        var p = new TP();
        bool has = Pad(ref p) && B(p.f1, 0);
        using var reg = Registry.CurrentUser.OpenSubKey(PadKey);
        int D(string n, int def) { var x = reg?.GetValue(n); return x == null ? def : (int)(Convert.ToInt64(x) & 0xFFFF); }
        var pad = new
        {
            present = has, contacts = (int)p.contacts, mouse = B(p.f1, 2), on = B(p.f1, 3), active = B(p.f1, 4), canHaptic = B(p.f1, 5), canForce = B(p.f1, 6),
            withMouse = B(p.f2, 0), haptic = B(p.f2, 1), tap = B(p.f2, 2), tapDrag = B(p.f2, 3), twoTap = B(p.f2, 4), corner = B(p.f2, 5),
            pan = B(p.f2, 7), zoom = B(p.f2, 8), reverse = B(p.f2, 9), sens = (int)p.sens, speed = (int)p.speed, hapticLevel = (int)p.haptic, force = (int)p.force,
            swipe3 = D("ThreeFingerSlideEnabled", 1), tap3 = D("ThreeFingerTapEnabled", 1), swipe4 = D("FourFingerSlideEnabled", 2), tap4 = D("FourFingerTapEnabled", 2),
        };
        return new { mouse, keys, pad };
    }

    // "1" or 1 -> 1; a registry value may be either.
    static long Int(object v)
    {
        if (v == null) return 0;
        if (v is int i) return i;
        if (v is long l) return l;
        return long.TryParse(v.ToString()?.Trim(), out var n) ? n : 0;
    }

    // The keyboard layouts the user has added, in their order, with the language of each.
    static List<object> Layouts()
    {
        var list = new List<object>();
        using var pre = Registry.CurrentUser.OpenSubKey(@"Keyboard Layout\Preload");
        if (pre == null) return list;
        using var sub = Registry.CurrentUser.OpenSubKey(@"Keyboard Layout\Substitutes");
        foreach (var n in pre.GetValueNames().Where(n => Regex.IsMatch(n, @"^\d+$")).OrderBy(int.Parse))
        {
            var id = pre.GetValue(n)?.ToString() ?? "";
            var k = sub?.GetValue(id) is string s && s.Length > 0 ? s : id;
            using var lk = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Keyboard Layouts\" + k);
            string lang = "";
            try
            {
                var name = new StringBuilder(85);
                if (id.Length >= 8 && LCIDToLocaleName(Convert.ToUInt32(id[4..], 16), name, name.Capacity, 0) > 0)
                {
                    var disp = new StringBuilder(256);
                    if (GetLocaleInfoEx(name.ToString(), 0x2 /* LOCALE_SLOCALIZEDDISPLAYNAME */, disp, disp.Capacity) > 0) lang = disp.ToString();
                }
            }
            catch { /* unknown language id */ }
            list.Add(new { lang, layout = lk?.GetValue("Layout Text")?.ToString() ?? "" });
        }
        return list;
    }
}
