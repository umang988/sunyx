using System.IO;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LegionHub.Core;

namespace LegionHub.Api;

// Clipboard history and text shortcuts (clip.*, snip.* and helper.retry from src/clipboard.js).
// Both keep personal text, so nothing here is written to disk in the clear: the one data file and
// the copied pictures are encrypted the way Electron's safeStorage does it (Core/SafeStorage.cs), so
// the Electron app's history opens here. If that is not available, everything still works but lives
// in memory until the app quits. The watching itself is done by Agent; this decides what is kept
// and answers the page.
static class ClipApi
{
    const int MAX_TEXTS = 200;          // unpinned text copies kept
    const int MAX_PICS = 20;            // unpinned pictures kept
    const int MAX_PINNED = 100;
    const int MAX_CHARS = 200000;       // a longer copy is not kept
    const int MAX_TOTAL = 4000000;      // characters across all unpinned text
    const long MAX_PIXELS = 40000000;   // a bigger picture is not kept
    const int MAX_SHORTCUTS = 200, MAX_TRIGGER = 32, MAX_TEXT = 4000;

    // Clips are kept newest first.
    sealed class Clip
    {
        public string id, kind, text, hash, thumb;
        public double at;
        public bool pinned;
        public int w, h;
        public long bytes;
    }
    sealed class Snip { public string id, trigger, text; }

    static readonly object gate = new();
    static bool rec = true, on = true;
    static List<Snip> shortcuts = new();
    static List<Clip> clips = new();
    static int ver = 1;                 // goes up whenever a list the page shows may have changed
    static bool loaded, canSave, editing, focused;
    static Timer saveTimer;
    static DispatcherTimer clipTimer;
    static readonly Dictionary<string, byte[]> mem = new();   // pictures that could not go to disk

    // Whether the helper may run: not in the test mode, which must not read the real clipboard or keyboard.
    public static bool AgentAllowed = true;

    static string DataFile => Path.Combine(Paths.Data, "text-tools.bin");
    static string PicDir => Path.Combine(Paths.Data, "clips");
    static string PicFile(string id) => Path.Combine(PicDir, id + ".bin");
    static string NewId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
    static void Changed() => Interlocked.Increment(ref ver);

    // ------------------------------------------------------------------ start and stop
    public static void Start()
    {
        Agent.OnChange = Changed;
        // Left out: what its source marked private (password managers, the Passwords page), and whatever
        // Legion Hub itself put there, such as an item copied back from this history.
        Agent.OnClip = (priv, pid) =>
        {
            if (priv || pid == Environment.ProcessId) return;
            Application.Current?.Dispatcher.BeginInvoke(() => Later(150, 0));
        };
        Load();
        Sync();
    }

    public static void Stop()
    {
        SaveNow();
        Agent.Kill();
    }

    // The page's window gained or lost focus.
    public static void Focus(bool f) { lock (gate) { focused = f; Pause(); } }

    static IEnumerable<(string, string)> Active() => on ? shortcuts.Select(s => (s.trigger, s.text)).ToList() : [];
    // The helper runs only while there is something for it to do.
    static void Sync() { if (AgentAllowed) Agent.Apply(rec || (on && shortcuts.Count > 0), Active()); }
    // While a shortcut is being edited in our own window, typing its letters must not set it off.
    static void Pause() => Agent.Pause(editing && focused);

    // ---------------------------------------------------------------------- storage
    static void Load()
    {
        lock (gate)
        {
            if (loaded) return;
            canSave = SafeStorage.Available;
            try
            {
                var raw = JsonNode.Parse(SafeStorage.Decrypt(File.ReadAllBytes(DataFile))) as JsonObject;
                static string S(JsonNode n) => n is JsonValue v && v.TryGetValue(out string s) ? s : null;
                rec = !(raw["rec"] is JsonValue r && r.TryGetValue(out bool rb) && !rb);
                on = !(raw["on"] is JsonValue o && o.TryGetValue(out bool ob) && !ob);
                shortcuts = (raw["shortcuts"] as JsonArray ?? []).OfType<JsonObject>()
                    .Where(s => S(s["id"]) != null && S(s["trigger"]) != null && S(s["text"]) != null)
                    .Select(s => new Snip { id = S(s["id"]), trigger = S(s["trigger"]), text = S(s["text"]) }).ToList();
                clips = (raw["clips"] as JsonArray ?? []).OfType<JsonObject>().Select(c => new Clip
                {
                    id = S(c["id"]), kind = S(c["kind"]), text = S(c["text"]), hash = S(c["hash"]), thumb = S(c["thumb"]),
                    at = Args.Number(c["at"]) is double d && !double.IsNaN(d) ? d : 0,
                    pinned = Args.Truthy(c["pinned"]),
                    w = (int)Num(c["w"]), h = (int)Num(c["h"]), bytes = (long)Num(c["bytes"]),
                }).Where(c => c.id != null && Regex.IsMatch(c.id, "^[0-9a-f]{12}$")
                    && (c.kind == "text" ? c.text != null : c.kind == "image" && c.thumb != null && File.Exists(PicFile(c.id)))).ToList();
            }
            catch (Exception e)
            {
                // Unreadable (another Windows account, or a damaged file): start empty, but leave the old file to be found.
                if (e is not FileNotFoundException and not DirectoryNotFoundException)
                    try { File.Move(DataFile, DataFile + ".unreadable", true); } catch { /* keep going */ }
            }
            try
            {
                var known = clips.Select(c => c.id + ".bin").ToHashSet();
                foreach (var f in Directory.GetFiles(PicDir))
                    if (!known.Contains(Path.GetFileName(f))) try { File.Delete(f); } catch { /* in use */ }
            }
            catch { /* no pictures yet */ }
            loaded = true;
        }
    }

    static double Num(JsonNode n) { var d = Args.Number(n); return double.IsNaN(d) ? 0 : d; }

    static void SaveNow()
    {
        lock (gate)
        {
            saveTimer?.Dispose(); saveTimer = null;
            if (!loaded || !canSave) return;
            try
            {
                var o = new JsonObject
                {
                    ["v"] = 1, ["rec"] = rec, ["on"] = on,
                    ["shortcuts"] = new JsonArray(shortcuts.Select(s => (JsonNode)new JsonObject { ["id"] = s.id, ["trigger"] = s.trigger, ["text"] = s.text }).ToArray()),
                    ["clips"] = new JsonArray(clips.Select(Stored).ToArray()),
                };
                Directory.CreateDirectory(Paths.Data);
                File.WriteAllBytes(DataFile + ".tmp", SafeStorage.Encrypt(o.ToJsonString()));
                File.Move(DataFile + ".tmp", DataFile, true);
            }
            catch { /* kept in memory; tried again on the next change */ }
        }
    }

    static JsonNode Stored(Clip c) => c.kind == "image"
        ? new JsonObject { ["id"] = c.id, ["kind"] = c.kind, ["w"] = c.w, ["h"] = c.h, ["bytes"] = c.bytes, ["hash"] = c.hash, ["pinned"] = c.pinned, ["thumb"] = c.thumb, ["at"] = c.at }
        : new JsonObject { ["id"] = c.id, ["kind"] = c.kind, ["text"] = c.text, ["pinned"] = c.pinned, ["at"] = c.at };

    // A list changed: saved now, or within 1.5 s for a new copy (copies can come in quick bursts).
    static void Changed(bool now)
    {
        Changed();
        if (now) SaveNow();
        else lock (gate) saveTimer ??= new Timer(_ => SaveNow(), null, 1500, Timeout.Infinite);
    }

    static void PutPic(string id, byte[] png)
    {
        try
        {
            if (!canSave) throw new InvalidOperationException("no encryption");
            Directory.CreateDirectory(PicDir);
            File.WriteAllBytes(PicFile(id), SafeStorage.Encrypt(Convert.ToBase64String(png)));
        }
        catch { lock (gate) mem[id] = png; }
    }
    static byte[] GetPic(string id)
    {
        lock (gate) if (mem.TryGetValue(id, out var m)) return m;
        try { return Convert.FromBase64String(SafeStorage.Decrypt(File.ReadAllBytes(PicFile(id)))); } catch { return null; }
    }
    static void DropPic(Clip c)
    {
        if (c.kind != "image") return;
        mem.Remove(c.id);
        try { File.Delete(PicFile(c.id)); } catch { /* gone */ }
    }

    // ------------------------------------------------------------------ clipboard history
    // On the window's thread, which the clipboard needs.
    static void Later(int ms, int tries)
    {
        clipTimer?.Stop();
        clipTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        clipTimer.Tick += (_, _) => { clipTimer.Stop(); Capture(tries); };
        clipTimer.Start();
    }

    static void Capture(int tries)
    {
        lock (gate) if (!rec) return;
        string text = "";
        try { if (Clipboard.ContainsText(TextDataFormat.UnicodeText)) text = Clipboard.GetText(TextDataFormat.UnicodeText); } catch { /* busy */ }
        if (text.Length > 0) { if (text.Trim().Length > 0 && text.Length <= MAX_CHARS) AddText(text); return; }
        BitmapSource img = null;
        try { img = ReadImage(); } catch { /* busy */ }
        if (img != null && img.PixelWidth > 0 && img.PixelHeight > 0)
        {
            img.Freeze();
            Task.Run(() => AddImage(img));
            return;
        }
        // Something is there but cannot be read yet: the app that copied it may still be writing.
        bool any = false;
        try { any = Clipboard.GetDataObject()?.GetFormats().Length > 0; } catch { /* busy */ }
        if (tries < 2 && any) Later(300, tries + 1);
    }

    // The picture on the clipboard: its PNG if the app put one there, else the bitmap.
    static BitmapSource ReadImage()
    {
        var d = Clipboard.GetDataObject();
        if (d == null) return null;
        if (d.GetDataPresent("PNG") && d.GetData("PNG") is MemoryStream png)
            return BitmapFrame.Create(png, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if (d.GetDataPresent(DataFormats.Dib) && d.GetData(DataFormats.Dib) is MemoryStream dib && dib.Length > 40)
        {
            // A DIB is a .bmp file without its 14-byte file header.
            var b = dib.ToArray();
            int size = BitConverter.ToInt32(b, 0), bits = BitConverter.ToUInt16(b, 14), comp = BitConverter.ToInt32(b, 16), used = BitConverter.ToInt32(b, 32);
            int colors = used != 0 ? used : bits <= 8 ? 1 << bits : 0;
            int masks = comp == 3 && size == 40 ? 12 : 0;
            var file = new byte[14 + b.Length];
            file[0] = (byte)'B'; file[1] = (byte)'M';
            BitConverter.GetBytes(file.Length).CopyTo(file, 2);
            BitConverter.GetBytes(14 + size + masks + colors * 4).CopyTo(file, 10);
            b.CopyTo(file, 14);
            return BitmapFrame.Create(new MemoryStream(file), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        }
        return Clipboard.ContainsImage() ? Clipboard.GetImage() : null;
    }

    static void ToFront(Clip item)
    {
        lock (gate)
        {
            clips.Remove(item);
            item.at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            clips.Insert(0, item);
            // Oldest unpinned copies make room.
            int texts = 0, pics = 0; long chars = 0;
            clips = clips.Where(c =>
            {
                if (c.pinned) return true;
                bool keep = c.kind == "image" ? ++pics <= MAX_PICS : ++texts <= MAX_TEXTS && (chars += c.text.Length) <= MAX_TOTAL;
                if (!keep) DropPic(c);
                return keep;
            }).ToList();
        }
        Changed(false);
    }

    static void AddText(string text)
    {
        Clip item;
        lock (gate) item = clips.FirstOrDefault(c => c.kind == "text" && c.text == text) ?? new Clip { id = NewId(), kind = "text", text = text };
        ToFront(item);
    }

    static void AddImage(BitmapSource img)
    {
        try
        {
            int w = img.PixelWidth, h = img.PixelHeight;
            if ((long)w * h > MAX_PIXELS) return;
            var png = Encode(new PngBitmapEncoder(), img);
            var hash = Convert.ToHexString(SHA1.HashData(png)).ToLowerInvariant();
            Clip item;
            lock (gate) item = clips.FirstOrDefault(c => c.kind == "image" && c.hash == hash);
            if (item == null)
            {
                double k = Math.Min(1, Math.Min(144.0 / h, 288.0 / w));
                BitmapSource small = k < 1 ? new TransformedBitmap(img, new ScaleTransform(k, k)) : img;
                var jpg = Encode(new JpegBitmapEncoder { QualityLevel = 72 }, new FormatConvertedBitmap(small, PixelFormats.Bgr24, null, 0));
                item = new Clip { id = NewId(), kind = "image", w = w, h = h, bytes = png.Length, hash = hash, thumb = "data:image/jpeg;base64," + Convert.ToBase64String(jpg) };
                PutPic(item.id, png);
            }
            ToFront(item);
        }
        catch { /* an image this cannot encode is not kept */ }
    }

    static byte[] Encode(BitmapEncoder enc, BitmapSource src)
    {
        enc.Frames.Add(BitmapFrame.Create(src));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    static Clip Find(Args a)
    {
        var id = a.Str("id");
        lock (gate) return clips.FirstOrDefault(c => c.id == id) ?? throw new Bad("That item is no longer in the history");
    }

    static readonly Regex LeadBlank = new(@"^(\s*\n)+"), BlankLines = new(@"\n[ \t]*(?=\n)");
    static JsonObject View(Clip c) => c.kind == "image"
        ? new JsonObject { ["id"] = c.id, ["kind"] = c.kind, ["at"] = c.at, ["pinned"] = c.pinned, ["w"] = c.w, ["h"] = c.h, ["bytes"] = c.bytes, ["thumb"] = c.thumb }
        : new JsonObject
        {
            ["id"] = c.id, ["kind"] = c.kind, ["at"] = c.at, ["pinned"] = c.pinned, ["len"] = c.text.Length, ["lines"] = c.text.Split('\n').Length,
            ["preview"] = Slice(BlankLines.Replace(LeadBlank.Replace(c.text, ""), ""), 600),
        };
    static string Slice(string s, int n) => s.Length <= n ? s : s[..n];

    // ----------------------------------------------------------------------- text shortcuts
    static bool Same(string a, string b) => a.ToUpperInvariant() == b.ToUpperInvariant();
    static bool Alnum(char ch) => char.IsLetter(ch) || char.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.DecimalDigitNumber;
    // Whether typing b would set off a before b is complete (the helper's rule: a shortcut that
    // starts with a letter or digit does not fire at the end of a longer word).
    static bool FiresInside(string a, string b)
    {
        for (int i = 0; i + a.Length < b.Length; i++)
            if (Same(b.Substring(i, a.Length), a) && !(i > 0 && a.Length > 0 && Alnum(a[0]) && Alnum(b[i - 1]))) return true;
        return false;
    }

    static (string trigger, string text) CheckShortcut(string id, string trigger, string text)
    {
        trigger = (trigger ?? "").Trim();
        text = Regex.Replace(Regex.Replace(text ?? "", "\r\n?", "\n"), "[\u0000-\u0008\u000b-\u001f\u007f]", "");
        if (Regex.IsMatch(trigger, @"\s")) throw new Bad("A shortcut cannot contain spaces.");
        if (trigger.Length < 2) throw new Bad("Use at least 2 characters, so that a single key never sets it off.");
        if (trigger.Length > MAX_TRIGGER) throw new Bad($"Keep the shortcut to {MAX_TRIGGER} characters or fewer.");
        if (text.Trim().Length == 0) throw new Bad("Enter the text this shortcut should become.");
        if (text.Length > MAX_TEXT) throw new Bad($"That text is {text.Length} characters long. The limit is {MAX_TEXT}.");
        foreach (var o in shortcuts)
        {
            if (o.id == id) continue;
            if (Same(o.trigger, trigger)) throw new Bad($"You already have a shortcut called “{o.trigger}”.");
            if (FiresInside(o.trigger, trigger)) throw new Bad($"“{trigger}” could never be typed in full: “{o.trigger}” is part of it and would be replaced first.");
            if (FiresInside(trigger, o.trigger)) throw new Bad($"“{o.trigger}” would stop working: it contains “{trigger}”, which would be replaced first.");
        }
        return (trigger, text);
    }

    static JsonObject ShortcutList()
    {
        lock (gate)
            return new JsonObject
            {
                ["on"] = on, ["saved"] = canSave, ["agent"] = Agent.Status(),
                ["items"] = new JsonArray(shortcuts.Select(s => (JsonNode)new JsonObject { ["id"] = s.id, ["trigger"] = s.trigger, ["text"] = s.text }).ToArray()),
            };
    }

    // A string argument as String(x ?? '') would give it.
    static string Text(Args a, string k) => a[k] switch
    {
        null => "",
        JsonValue v when v.TryGetValue(out string s) => s,
        JsonValue v when v.TryGetValue(out double d) => d.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        JsonValue v when v.TryGetValue(out bool b) => b ? "true" : "false",
        var n => n.ToJsonString(),
    };

    // ------------------------------------------------------------------------- handlers
    public static void Register()
    {
        // Answers { same: true } when nothing changed since the list the caller already has (its ver).
        Api.Sync("clip.list", a =>
        {
            Load();
            lock (gate)
            {
                var head = new JsonObject { ["ver"] = ver, ["rec"] = rec, ["saved"] = canSave, ["agent"] = Agent.Status(), ["total"] = clips.Count };
                if (a.Num("ver") == ver) { head["same"] = true; return head; }
                var find = (a.Str("q") ?? "").Trim().ToLowerInvariant();
                bool pinnedOnly = a.Truthy("pinned");
                var list = clips.Where(c => (!pinnedOnly || c.pinned) && (find.Length == 0 || (c.kind == "text" && c.text.ToLowerInvariant().Contains(find, StringComparison.Ordinal)))).ToList();
                head["items"] = new JsonArray(list.Where(c => c.pinned).Concat(list.Where(c => !c.pinned)).Select(c => (JsonNode)View(c)).ToArray());
                return head;
            }
        });

        Api.Sync("clip.text", a => { Load(); var c = Find(a); return c.kind == "text" ? c.text : throw new Bad("That item is a picture"); });

        // Puts an item back on the Windows clipboard, ready to paste.
        Api.On("clip.copy", async a =>
        {
            Load();
            var c = Find(a);
            if (c.kind == "text")
                await Application.Current.Dispatcher.InvokeAsync(() => Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, c.text), true));
            else
            {
                var png = await Task.Run(() => GetPic(c.id)) ?? throw new Bad("That picture could not be read back");
                await Application.Current.Dispatcher.InvokeAsync(() =>
                    Clipboard.SetImage(BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad)));
            }
            if (!c.pinned) ToFront(c);
            return true;
        });

        Api.Sync("clip.pin", a =>
        {
            Load();
            var c = Find(a);
            bool pin = a.Truthy("on");
            lock (gate)
            {
                if (pin && !c.pinned && clips.Count(x => x.pinned) >= MAX_PINNED) throw new Bad($"You can pin up to {MAX_PINNED} items. Unpin one first.");
                c.pinned = pin;
            }
            Changed(true);
            return true;
        });

        Api.Sync("clip.remove", a =>
        {
            Load();
            var c = Find(a);
            lock (gate) { clips.Remove(c); DropPic(c); }
            Changed(true);
            return true;
        });

        // Empties the history. Pinned items stay.
        Api.Sync("clip.clear", _ =>
        {
            Load();
            lock (gate) { foreach (var c in clips.Where(c => !c.pinned)) DropPic(c); clips = clips.Where(c => c.pinned).ToList(); }
            Changed(true);
            return true;
        });

        Api.Sync("clip.record", a =>
        {
            Load();
            lock (gate) rec = a.Truthy("on");
            Changed(true); Sync();
            return rec;
        });

        Api.Sync("snip.list", _ => { Load(); return ShortcutList(); });

        Api.Sync("snip.save", a =>
        {
            Load();
            var id = a.Str("id");
            lock (gate)
            {
                Snip cur = null;
                if (!string.IsNullOrEmpty(id)) cur = shortcuts.FirstOrDefault(s => s.id == id) ?? throw new Bad("That shortcut no longer exists");
                if (cur == null && shortcuts.Count >= MAX_SHORTCUTS) throw new Bad($"You can have up to {MAX_SHORTCUTS} shortcuts.");
                var (trigger, text) = CheckShortcut(id, a.Has("trigger") ? Text(a, "trigger") : "", a.Has("text") ? Text(a, "text") : "");
                if (cur != null) { cur.trigger = trigger; cur.text = text; }
                else shortcuts.Add(new Snip { id = NewId(), trigger = trigger, text = text });
            }
            Changed(true); Sync();
            return ShortcutList();
        });

        Api.Sync("snip.remove", a =>
        {
            Load();
            var id = a.Str("id");
            lock (gate) shortcuts = shortcuts.Where(s => s.id != id).ToList();
            Changed(true); Sync();
            return ShortcutList();
        });

        Api.Sync("snip.enable", a =>
        {
            Load();
            lock (gate) on = a.Truthy("on");
            Changed(true); Sync();
            return ShortcutList();
        });

        // The page says when its shortcut editor opens and closes.
        Api.Sync("snip.editing", a => { lock (gate) { editing = a.Truthy("on"); Pause(); } return true; });

        Api.Sync("helper.retry", _ => { Agent.Retry(); return Agent.Status(); });
    }
}
