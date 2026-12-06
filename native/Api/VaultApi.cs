using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using Sunyx.Core;

namespace Sunyx.Api;

// The password vault behind the Passwords page (vault.* from src/vault.js): logins and private notes
// in one encrypted file, the same file the Electron app uses.
//
// What is kept where:
//   <data>/vault.json   AES-256-GCM ciphertext, plus the scrypt settings and salt that turn the
//                       master password into the key. Nothing in it is readable.
//   this process        the key and the decrypted entries, only while the vault is unlocked.
//   the page            names, websites and usernames for its list. A password goes there only when
//                       the user asks to see or edit that one entry; copying goes from here
//                       straight to the clipboard.
// The master password is stored nowhere, so a forgotten one cannot be recovered.
static class VaultApi
{
    // Written inside every vault file and backup, and authenticated with its data (Aad), so it keeps the
    // value it had when the app was called Legion Hub: changing it would leave existing vaults unreadable.
    const string FORMAT = "legion-hub-vault";
    // scrypt at 128 MB per guess: about half a second here, and expensive to try in bulk.
    const int KDF_N = 1 << 17, KDF_R = 8, KDF_P = 1;
    public const int CLIP_SECONDS = 30;
    const long MAX_IMPORT = 20 * 1024 * 1024;
    static readonly Dictionary<string, int> LIMITS = new() { ["name"] = 200, ["url"] = 2000, ["username"] = 500, ["password"] = 2000, ["note"] = 20000 };

    sealed record Kdf(string name, int N, int r, int p, string salt);

    public sealed class Entry
    {
        public string id, kind, name, url, username, password, note;
        public double created, updated;
        public Entry With(string newId, double c, double u) => new() { id = newId, kind = kind, name = name, url = url, username = username, password = password, note = note, created = c, updated = u };
    }

    static string Today() => DateTime.UtcNow.ToString("yyyy-MM-dd");
    static double Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    // ------------------------------------------------------------------- crypto
    static byte[] DeriveKey(string password, Kdf kdf)
    {
        var secret = Encoding.UTF8.GetBytes(Unicode.Nfkc(password));
        try { return Scrypt.Derive(secret, Convert.FromBase64String(kdf.salt), kdf.N, kdf.r, kdf.p, 32); }
        finally { CryptographicOperations.ZeroMemory(secret); }
    }

    // The key settings are authenticated with the data, so they cannot be swapped under it.
    static byte[] Aad(Kdf k) => Encoding.UTF8.GetBytes(string.Join("|", FORMAT, 1, k.name, k.N, k.r, k.p, k.salt));

    static JsonObject Seal(byte[] key, Kdf kdf, List<Entry> list)
    {
        var iv = RandomNumberGenerator.GetBytes(12);
        var plain = Encoding.UTF8.GetBytes(new JsonObject { ["items"] = new JsonArray(list.Select(e => (JsonNode)Stored(e)).ToArray()) }.ToJsonString());
        var data = new byte[plain.Length];
        var tag = new byte[16];
        using (var g = new AesGcm(key, 16)) g.Encrypt(iv, plain, data, tag, Aad(kdf));
        CryptographicOperations.ZeroMemory(plain);
        return new JsonObject
        {
            ["format"] = FORMAT, ["v"] = 1,
            ["kdf"] = new JsonObject { ["name"] = kdf.name, ["N"] = kdf.N, ["r"] = kdf.r, ["p"] = kdf.p, ["salt"] = kdf.salt },
            ["cipher"] = "aes-256-gcm", ["iv"] = Convert.ToBase64String(iv), ["tag"] = Convert.ToBase64String(tag), ["data"] = Convert.ToBase64String(data),
        };
    }

    static JsonObject Stored(Entry e) => new()
    {
        ["id"] = e.id, ["kind"] = e.kind, ["name"] = e.name, ["url"] = e.url, ["username"] = e.username, ["password"] = e.password, ["note"] = e.note,
        ["created"] = e.created, ["updated"] = e.updated,
    };

    // The entries, or null when the key is wrong or the file was changed.
    static JsonArray Unseal(byte[] key, Sealed obj)
    {
        byte[] plain = null;
        try
        {
            var data = Convert.FromBase64String(obj.data);
            plain = new byte[data.Length];
            using (var g = new AesGcm(key, 16)) g.Decrypt(Convert.FromBase64String(obj.iv), data, Convert.FromBase64String(obj.tag), plain, Aad(obj.kdf));
            return JsonNode.Parse(Encoding.UTF8.GetString(plain))?["items"] as JsonArray;
        }
        catch { return null; }
        finally { if (plain != null) CryptographicOperations.ZeroMemory(plain); }
    }

    sealed record Sealed(Kdf kdf, string iv, string tag, string data);

    // A vault file read from disk is checked before any work is spent on it: a file from elsewhere
    // must not be able to ask for gigabytes of memory.
    static Sealed Checked(JsonNode node)
    {
        try
        {
            if (node is not JsonObject o || Str(o["format"]) != FORMAT || !IsInt(o["v"], out var v) || v != 1 || Str(o["cipher"]) != "aes-256-gcm") return null;
            if (o["kdf"] is not JsonObject k || Str(k["name"]) != "scrypt") return null;
            if (!IsInt(k["N"], out var N) || N <= 1 || (N & (N - 1)) != 0 || N < 1 << 14 || N > 1 << 20) return null;
            if (!IsInt(k["r"], out var r) || r < 1 || r > 16 || !IsInt(k["p"], out var p) || p < 1 || p > 4) return null;
            string salt = Str(k["salt"]), iv = Str(o["iv"]), tag = Str(o["tag"]), data = Str(o["data"]);
            if (salt == null || B64Len(salt) < 16 || iv == null || B64Len(iv) != 12 || tag == null || B64Len(tag) != 16 || data == null) return null;
            return new Sealed(new Kdf("scrypt", (int)N, (int)r, (int)p, salt), iv, tag, data);
        }
        catch { return null; }
    }

    static string Str(JsonNode n) => n is JsonValue v && v.TryGetValue(out string s) ? s : null;
    static bool IsInt(JsonNode n, out long x)
    {
        x = 0;
        if (n is not JsonValue v || !v.TryGetValue(out double d) || d != Math.Floor(d) || Math.Abs(d) > 1e15) return false;
        x = (long)d;
        return true;
    }
    // Buffer.from(s, 'base64').length, which skips what is not base64.
    static int B64Len(string s)
    {
        var clean = Regex.Replace(s.Replace('-', '+').Replace('_', '/'), "[^A-Za-z0-9+/]", "");
        return clean.Length * 3 / 4;
    }

    // ----------------------------------------------------------------- entries
    // One entry with every field a string. kind is 'login' or 'note'. What the page sends is held to
    // LIMITS (strict); what is already stored or imported is never cut short.
    static Entry Tidy(JsonObject a, bool strict)
    {
        var kind = Str(a?["kind"]) == "note" ? "note" : "login";
        string Field(string k)
        {
            var s = a == null || a[k] == null ? "" : Args.String(a[k]);
            if (strict && s.Length > LIMITS[k]) throw new Bad($"The {(k == "url" ? "website" : k)} is too long");
            return s;
        }
        var it = new Entry { kind = kind, name = Field("name").Trim(), url = "", username = "", password = "", note = Field("note") };
        if (kind == "login") { it.url = Field("url").Trim(); it.username = Field("username"); it.password = Field("password"); }
        if (it.name.Length == 0) it.name = HostOf(it.url);
        return it;
    }
    static string SameEntry(Entry it) => string.Join("\u0000", it.kind, it.name, it.url, it.username, it.password, it.note);

    static readonly Regex HOST = new(@"^(?:[a-z][a-z0-9+.-]*://)?(?:[^@/]*@)?([^/:?#]+)", RegexOptions.IgnoreCase);
    public static string HostOf(string url)
    {
        var m = HOST.Match((url ?? "").Trim());
        return m.Success ? Regex.Replace(m.Groups[1].Value.ToLowerInvariant(), @"^www\.", "") : "";
    }
    // The part of a host people know a site by: "accounts.google.com" -> "google".
    public static string BrandOf(string host)
    {
        var p = host.Split('.').Where(x => x.Length > 0).ToArray();
        if (p.Length < 2) return host;
        bool twoPart = p.Length > 2 && p[^1].Length == 2 && new[] { "co", "com", "org", "net", "gov", "ac", "edu" }.Contains(p[^2]);
        return p[p.Length - (twoPart ? 3 : 2)];
    }

    // --------------------------------------------------------------- strength
    static readonly HashSet<string> COMMON = ("password passwort qwerty qwertyuiop asdfgh asdfghjkl zxcvbnm abc iloveyou admin administrator welcome letmein monkey dragon football "
        + "cricket baseball sunshine princess master login starwars superman batman trustno india krishna computer whatever freedom secret changeme default "
        + "test guest hello shadow michael jordan hunter killer pokemon samsung google lenovo legion internet mother father family love").Split(' ').ToHashSet();

    // A rough estimate, 0 (very weak) to 4 (very strong): length times variety, where repeated and
    // straight-run characters ("aaaa", "1234") count for little and well-known words for nothing.
    public static int Rate(string pw)
    {
        pw ??= "";
        if (pw.Length == 0) return 0;
        var core = Regex.Replace(pw.ToLowerInvariant(), "^[^a-z]+|[^a-z]+$", "");
        core = Regex.Replace(core, "[@4]", "a").Replace("0", "o");
        core = Regex.Replace(core, "[1!]", "i").Replace("3", "e");
        core = Regex.Replace(core, "[$5]", "s");
        int pool = 0;
        if (Regex.IsMatch(pw, "[a-z]")) pool += 26;
        if (Regex.IsMatch(pw, "[A-Z]")) pool += 26;
        if (Regex.IsMatch(pw, "[0-9]")) pool += 10;
        if (Regex.IsMatch(pw, "[^A-Za-z0-9]")) pool += 33;
        double chars = 0;
        for (int i = 0; i < pw.Length; i++)
        {
            int step = i > 0 ? pw[i] - pw[i - 1] : 9;
            chars += step >= -1 && step <= 1 ? 0.25 : 1;
        }
        double bits = chars * Math.Log2(pool);
        int score = bits < 28 ? 0 : bits < 48 ? 1 : bits < 66 ? 2 : bits < 90 ? 3 : 4;
        if (!COMMON.Contains(core)) return score;
        int extra = pw.Length - core.Length;        // "Password@123": only what surrounds the word counts
        return Math.Min(score, extra <= 4 ? 0 : extra <= 8 ? 1 : 2);
    }

    // ---------------------------------------------------------------- generator
    // Look-alikes (l I 1 O 0) are left out so a password can be read off the screen and typed.
    static readonly (string k, string chars)[] GEN = [("lower", "abcdefghijkmnopqrstuvwxyz"), ("upper", "ABCDEFGHJKLMNPQRSTUVWXYZ"), ("digits", "23456789"), ("symbols", "!@#$%^&*-_=+?")];
    static string Generate(Args a)
    {
        double len = Math.Floor(a.Num("length") + 0.5);
        int n = (int)Math.Max(8, Math.Min(64, double.IsNaN(len) || len == 0 ? 20 : len));
        var sets = GEN.Where(g => !(a[g.k] is JsonValue v && v.TryGetValue(out bool b) && !b)).Select(g => g.chars).ToList();
        if (sets.Count == 0) sets = [GEN[0].chars, GEN[1].chars, GEN[2].chars];
        var all = string.Concat(sets);
        char Pick(string s) => s[RandomNumberGenerator.GetInt32(s.Length)];
        var o = sets.Select(Pick).ToList();                  // at least one of each kind asked for
        while (o.Count < n) o.Add(Pick(all));
        for (int i = o.Count - 1; i > 0; i--) { int j = RandomNumberGenerator.GetInt32(i + 1); (o[i], o[j]) = (o[j], o[i]); }
        return new string(o.ToArray());
    }

    // --------------------------------------------------------------------- csv
    static List<List<string>> ParseCsv(string text)
    {
        var rows = new List<List<string>>(); var row = new List<string>(); var cell = new StringBuilder(); bool quoted = false;
        if (text.StartsWith('﻿')) text = text[1..];
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (quoted)
            {
                if (ch != '"') cell.Append(ch);
                else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else quoted = false;
            }
            else if (ch == '"') quoted = true;
            else if (ch == ',') { row.Add(cell.ToString()); cell.Clear(); }
            else if (ch == '\n' || ch == '\r')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(cell.ToString()); cell.Clear(); rows.Add(row); row = new();
            }
            else cell.Append(ch);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
        return rows.Where(r => r.Any(c => c.Length > 0)).ToList();
    }
    // Column names used by Chrome, Edge, Firefox, Bitwarden, LastPass and 1Password exports.
    static readonly (string k, string[] names)[] COLUMNS =
    [
        ("name", ["name", "title", "account"]), ("url", ["url", "website", "login_uri", "uri", "web site"]),
        ("username", ["username", "login_username", "user", "login", "email"]), ("password", ["password", "login_password"]), ("note", ["note", "notes", "extra", "comments"]),
    ];
    static List<JsonObject> EntriesFromCsv(string text)
    {
        var rows = ParseCsv(text);
        var head = (rows.Count > 0 ? rows[0] : []).Select(c => c.Trim().ToLowerInvariant()).ToList();
        if (rows.Count > 0) rows.RemoveAt(0);
        var col = COLUMNS.ToDictionary(c => c.k, c => head.FindIndex(h => c.names.Contains(h)));
        if (col["password"] < 0) throw new Bad("That file has no \"password\" column, so it does not look like a password export");
        var o = new List<JsonObject>();
        foreach (var r in rows)
        {
            string Get(string k) => col[k] >= 0 && col[k] < r.Count ? r[col[k]] : "";
            var raw = new JsonObject
            {
                ["kind"] = Get("password").Length > 0 || Get("url").Length > 0 || Get("username").Length > 0 ? "login" : "note",
                ["name"] = Get("name"), ["url"] = Get("url"), ["username"] = Get("username"), ["password"] = Get("password"), ["note"] = Get("note"),
            };
            var it = Tidy(raw, false);
            if (it.name.ToLowerInvariant() == "www." + HostOf(it.url)) raw["name"] = it.name[4..];
            else raw["name"] = it.name;
            if (Str(raw["name"]).Length > 0) o.Add(raw);
        }
        return o;
    }
    static string CsvCell(string s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";
    static string ToCsv(IEnumerable<Entry> items) =>
        string.Join("\r\n", new[] { "name,url,username,password,note" }.Concat(items.Select(it => string.Join(",", new[] { it.name, it.url, it.username, it.password, it.note }.Select(CsvCell))))) + "\r\n";

    // ------------------------------------------------------------------ state
    static readonly object gate = new();
    static byte[] key;              // while unlocked
    static Kdf kdf;                 // the key settings of the file on disk
    static List<Entry> items = new();
    static Timer idle;
    static int working;             // a key is being derived
    static string importedCsv;      // the export file just imported, so the page can offer to delete it
    static Sealed pendingBackup;    // a backup picked for import that needs its own password
    public static event Action Locked, Unlocked;   // FillApi listens

    static string File_ => Path.Combine(Paths.Data, "vault.json");
    public static bool Exists => File.Exists(File_);
    public static bool IsOpen { get { lock (gate) return key != null; } }

    // ---- lock state
    public static bool Lock(string reason)
    {
        lock (gate)
        {
            if (key == null) return false;
            CryptographicOperations.ZeroMemory(key);
            key = null; kdf = null; items = new(); importedCsv = null; pendingBackup = null;
            idle?.Dispose(); idle = null;
        }
        Api.Send("vault.locked", new JsonObject { ["reason"] = reason ?? "manual" });
        try { Locked?.Invoke(); } catch { /* a listener's problem */ }
        return true;
    }
    static void Opened() { Touch(); Api.Send("vault.unlocked", new JsonObject()); try { Unlocked?.Invoke(); } catch { /* a listener's problem */ } }
    static int LockMinutes()
    {
        var v = Args.Number(Settings.All["vaultLockMin"]);
        return (int)Math.Max(1, Math.Min(240, double.IsNaN(v) || v == 0 ? 5 : v));
    }
    static void Touch()
    {
        lock (gate)
        {
            idle?.Dispose(); idle = null;
            if (key != null) idle = new Timer(_ => Lock("idle"), null, LockMinutes() * 60000, Timeout.Infinite);
        }
    }
    // Every handler that reads or changes entries starts here.
    static void Need() { lock (gate) if (key == null) throw new Bad("The vault is locked"); Touch(); }
    static Entry Find(string id) { lock (gate) return items.FirstOrDefault(it => it.id == id) ?? throw new Bad("That entry no longer exists"); }

    // ---- disk
    static Sealed ReadVault(string f)
    {
        try { return Checked(JsonNode.Parse(File.ReadAllText(f, Encoding.UTF8))); } catch { return null; }
    }

    // Writes beside the vault, reads the result back with the key, and only then lets it replace the
    // vault. The version it replaces stays as vault.json.bak.
    static void Write(byte[] withKey, Kdf withKdf, List<Entry> next)
    {
        string f = File_, tmp = f + ".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(f));
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var bytes = Encoding.UTF8.GetBytes(Seal(withKey, withKdf, next).ToJsonString());
            fs.Write(bytes);
            fs.Flush(true);
        }
        var back = ReadVault(tmp);
        if (back == null || Unseal(withKey, back) == null) { File.Delete(tmp); throw new Bad("The vault could not be saved. Nothing was changed."); }
        if (File.Exists(f)) File.Copy(f, f + ".bak", true);
        File.Move(tmp, f, true);
    }
    // Memory changes only after the disk has.
    static void Commit(List<Entry> next) { lock (gate) { Write(key, kdf, next); items = next; } }

    static string NewPassword(Args a, string k)
    {
        var p = a.Str(k);
        if (p == null || p.Length < 8) throw new Bad("Use at least 8 characters for the master password");
        if (p.Length > 512) throw new Bad("That master password is too long");
        return p;
    }
    static string Password(Args a, string k) => a[k] == null ? "" : Args.String(a[k]);

    static async Task<byte[]> Derive(string password, Kdf withKdf)
    {
        if (Interlocked.Exchange(ref working, 1) == 1) throw new Bad("Still working on the last request");
        try { return await Task.Run(() => DeriveKey(password, withKdf)); }
        finally { Volatile.Write(ref working, 0); }
    }

    // ---- list
    static Func<Entry, (bool weak, int reused)> FlagsFor(List<Entry> list)
    {
        var uses = new Dictionary<string, int>();
        foreach (var it in list) if (it.kind == "login" && it.password.Length > 0) uses[it.password] = uses.GetValueOrDefault(it.password) + 1;
        return it =>
        {
            bool login = it.kind == "login" && it.password.Length > 0;
            return (login && Rate(it.password) <= 1, login ? uses[it.password] - 1 : 0);
        };
    }
    public static JsonObject Outline(Entry it, Func<Entry, (bool weak, int reused)> flags)
    {
        var host = HostOf(it.url);
        var brand = BrandOf(host);
        var (weak, reused) = flags(it);
        return new JsonObject
        {
            ["id"] = it.id, ["kind"] = it.kind, ["name"] = it.name, ["url"] = it.url, ["host"] = host, ["site"] = brand.Length > 0 ? brand : it.name,
            ["username"] = it.username, ["hasPassword"] = it.password.Length > 0, ["hasNote"] = it.note.Length > 0,
            ["created"] = it.created, ["updated"] = it.updated, ["weak"] = weak, ["reused"] = reused,
        };
    }
    static int ByName(string a, string b) => string.Compare(a, b, StringComparison.OrdinalIgnoreCase);

    // Adds entries that are not already here, as from an import. Returns how many were new.
    static JsonObject Merge(IList<JsonNode> list)
    {
        lock (gate)
        {
            var have = items.Select(SameEntry).ToHashSet();
            double now = Now();
            var fresh = new List<Entry>();
            foreach (var raw in list)
            {
                var it = Tidy(raw as JsonObject, false);
                if (it.name.Length == 0 || have.Contains(SameEntry(it))) continue;
                have.Add(SameEntry(it));
                double c = Args.Number(raw?["created"]), u = Args.Number(raw?["updated"]);
                fresh.Add(it.With(Guid.NewGuid().ToString(), double.IsNaN(c) || c == 0 ? now : c, double.IsNaN(u) || u == 0 ? now : u));
            }
            if (fresh.Count > 0) Commit([.. items, .. fresh]);
            return new JsonObject { ["added"] = fresh.Count, ["skipped"] = list.Count - fresh.Count };
        }
    }

    // ---- clipboard: a copied password is taken off again after CLIP_SECONDS, if it is still there
    static readonly byte[] clipKey = RandomNumberGenerator.GetBytes(32);
    static string Mark(string text) => Convert.ToHexString(HMACSHA256.HashData(clipKey, Encoding.UTF8.GetBytes(text ?? "")));
    static string clipMark;
    static Timer clipTimer;

    public static void ClearCopied()
    {
        clipTimer?.Dispose(); clipTimer = null;
        var m = clipMark;
        clipMark = null;
        if (m == null) return;
        try
        {
            Application.Current?.Dispatcher.Invoke(() =>
            {
                try { if (Clipboard.ContainsText() && Mark(Clipboard.GetText()) == m) Clipboard.Clear(); } catch { /* clipboard busy */ }
            });
        }
        catch { /* the app is closing */ }
    }

    // Puts text on the clipboard marked "do not keep": Windows then leaves it out of the clipboard
    // history (Win+V) and does not sync it to other devices, and Sunyx's own history skips it.
    static async Task CopySecret(string text)
    {
        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            var d = new DataObject();
            d.SetData(DataFormats.UnicodeText, text);
            foreach (var mark in new[] { "ExcludeClipboardContentFromMonitorProcessing", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard" })
                d.SetData(mark, new MemoryStream(new byte[4]));
            Clipboard.SetDataObject(d, true);
        });
        clipTimer?.Dispose();
        clipMark = Mark(text);
        clipTimer = new Timer(_ => ClearCopied(), null, CLIP_SECONDS * 1000, Timeout.Infinite);
    }

    // ---- file dialogs, on the window's thread
    static Task<string> PickFile(string title, string filter) => Application.Current.Dispatcher.InvokeAsync(() =>
    {
        var d = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
        return d.ShowDialog(Application.Current.MainWindow) == true ? d.FileName : null;
    }).Task;
    static Task<string> SaveAs(string title, string name, string ext) => Application.Current.Dispatcher.InvokeAsync(() =>
    {
        var d = new Microsoft.Win32.SaveFileDialog
        {
            Title = title, FileName = name, DefaultExt = ext, AddExtension = true, Filter = $"{ext.ToUpperInvariant()}|*.{ext}",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        return d.ShowDialog(Application.Current.MainWindow) == true ? d.FileName : null;
    }).Task;
    // Backups made before 2026-12-06 end in .lhvault; they are the same file, so both open.
    const string VAULT_FILES = "Sunyx vault backup|*.sunyxvault;*.lhvault;*.json";

    static List<Entry> Fresh(JsonArray got) => got.OfType<JsonObject>().Where(it => Str(it["id"]) != null).Select(it =>
    {
        double c = Args.Number(it["created"]), u = Args.Number(it["updated"]);
        return Tidy(it, false).With(Str(it["id"]), double.IsNaN(c) ? 0 : c, double.IsNaN(u) ? 0 : u);
    }).ToList();

    // -------------------------------------------------------------- for FillApi
    public static List<JsonObject> Logins()
    {
        Need();
        lock (gate)
        {
            var flags = FlagsFor(items);
            return items.Where(it => it.kind == "login" && (it.password.Length > 0 || it.username.Length > 0)).Select(it => Outline(it, flags)).ToList();
        }
    }
    public static (string username, string password) Secret(string id) { Need(); var it = Find(id); return (it.username, it.password); }
    public static Task<object> Unlock(string password) => Api.Call("vault.unlock", new JsonObject { ["password"] = password });

    // ---------------------------------------------------------------- handlers
    public static void Register()
    {
        Api.Sync("vault.status", _ => new JsonObject { ["exists"] = Exists, ["unlocked"] = IsOpen, ["file"] = File_, ["lockMin"] = LockMinutes(), ["clipSeconds"] = CLIP_SECONDS });

        Api.On("vault.create", async a =>
        {
            if (Exists) throw new Bad("A vault already exists");
            var password = NewPassword(a, "password");
            var k = new Kdf("scrypt", KDF_N, KDF_R, KDF_P, Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)));
            var derived = await Derive(password, k);
            if (Exists) { CryptographicOperations.ZeroMemory(derived); throw new Bad("A vault already exists"); }
            Write(derived, k, []);
            lock (gate) { key = derived; kdf = k; items = new(); }
            Opened();
            return true;
        });

        Api.On("vault.unlock", async a =>
        {
            var password = Password(a, "password");
            Kdf have;
            lock (gate) have = key != null ? kdf : null;
            if (have != null)
            {
                // Already open (from the fill picker, say): the password must still be the right one.
                var check = await Derive(password, have);
                bool right;
                lock (gate) right = key != null && CryptographicOperations.FixedTimeEquals(check, key);
                CryptographicOperations.ZeroMemory(check);
                if (!IsOpen) throw new Bad("The vault was locked meanwhile. Try again.");
                if (!right) throw new Bad("Wrong master password");
                Touch();
                return true;
            }
            if (!Exists) throw new Bad("There is no vault yet");
            var obj = ReadVault(File_) ?? throw new Bad("The vault file is damaged. A copy of its previous version is beside it as vault.json.bak.");
            var derived = await Derive(password, obj.kdf);
            var got = Unseal(derived, obj);
            if (got == null) { CryptographicOperations.ZeroMemory(derived); throw new Bad("Wrong master password"); }
            lock (gate) { key = derived; kdf = obj.kdf; items = Fresh(got); }
            Opened();
            return true;
        });

        Api.Sync("vault.lock", a => Lock(a.Str("reason")));
        Api.Sync("vault.touch", _ => { Touch(); return IsOpen; });

        Api.Sync("vault.list", _ =>
        {
            Need();
            lock (gate)
            {
                var flags = FlagsFor(items);
                var list = items.Select(it => Outline(it, flags)).ToList();
                list.Sort((x, y) => ByName(Str(x["name"]), Str(y["name"])));
                return new JsonArray(list.Select(o => (JsonNode)o).ToArray());
            }
        });

        // One entry for the detail view: everything except the password itself.
        Api.Sync("vault.get", a =>
        {
            Need();
            var it = Find(a.Str("id"));
            JsonObject o;
            lock (gate) o = Outline(it, FlagsFor(items));
            o["note"] = it.note;
            return o;
        });
        Api.Sync("vault.reveal", a => { Need(); return new JsonObject { ["password"] = Find(a.Str("id")).password }; });

        Api.Sync("vault.save", a =>
        {
            Need();
            var it = Tidy(a.Raw, true);
            if (it.name.Length == 0) throw new Bad(it.kind == "note" ? "Give the note a name" : "Enter a name or a website");
            double now = Now();
            var id = a.Str("id");
            if (!string.IsNullOrEmpty(id))
            {
                var old = Find(id);
                lock (gate) Commit(items.Select(x => x == old ? it.With(old.id, old.created, now) : x).ToList());
                return new JsonObject { ["id"] = old.id };
            }
            var nid = Guid.NewGuid().ToString();
            lock (gate) Commit([.. items, it.With(nid, now, now)]);
            return new JsonObject { ["id"] = nid };
        });

        Api.Sync("vault.delete", a =>
        {
            Need();
            var old = Find(a.Str("id"));
            lock (gate) Commit(items.Where(x => x != old).ToList());
            return true;
        });

        Api.On("vault.copy", async a =>
        {
            Need();
            var it = Find(a.Str("id"));
            var field = a.Str("field");
            string value = field switch { "password" => it.password, "username" => it.username, "url" => it.url, "note" => it.note, _ => throw new Bad("Unknown field") };
            if (string.IsNullOrEmpty(value)) throw new Bad("Nothing to copy");
            bool secret = field == "password" || (field == "note" && it.kind == "note");
            if (secret) await CopySecret(value);
            else
            {
                clipTimer?.Dispose(); clipTimer = null; clipMark = null;
                await Application.Current.Dispatcher.InvokeAsync(() => Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, value), true));
            }
            return new JsonObject { ["clears"] = secret ? CLIP_SECONDS : 0 };
        });

        Api.Sync("vault.open", a =>
        {
            Need();
            var u = Find(a.Str("id")).url;
            if (string.IsNullOrEmpty(u)) throw new Bad("No website is saved for this entry");
            if (!Regex.IsMatch(u, "^[a-z][a-z0-9+.-]*:", RegexOptions.IgnoreCase)) u = "https://" + u;
            if (!Uri.TryCreate(u, UriKind.Absolute, out var parsed) || (parsed.Scheme != "http" && parsed.Scheme != "https")) throw new Bad("Only web addresses can be opened");
            Process.Start(new ProcessStartInfo(parsed.AbsoluteUri) { UseShellExecute = true })?.Dispose();
            return true;
        });

        Api.Sync("vault.rate", a => Rate(Password(a, "password")));
        Api.Sync("vault.generate", Generate);

        Api.On("vault.changePassword", async a =>
        {
            Need();
            var next = NewPassword(a, "next");
            Kdf have;
            lock (gate) have = kdf;
            var check = await Derive(Password(a, "current"), have);
            bool right;
            lock (gate) right = key != null && CryptographicOperations.FixedTimeEquals(check, key);
            CryptographicOperations.ZeroMemory(check);
            if (!IsOpen) throw new Bad("The vault is locked");
            if (!right) throw new Bad("The current master password is wrong");
            var k = new Kdf("scrypt", KDF_N, KDF_R, KDF_P, Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)));
            var derived = await Derive(next, k);
            lock (gate)
            {
                if (key == null) { CryptographicOperations.ZeroMemory(derived); throw new Bad("The vault is locked"); }
                Write(derived, k, items);
                try { File.Delete(File_ + ".bak"); } catch { /* not there */ }   // that copy still opens with the old password
                CryptographicOperations.ZeroMemory(key); key = derived; kdf = k;
            }
            return true;
        });

        // ---- moving entries in and out
        Api.On("vault.import", async a =>
        {
            Need();
            var f = await PickFile("Import passwords", "Password export or vault backup|*.csv;*.sunyxvault;*.lhvault;*.json");
            if (f == null) return new JsonObject { ["cancelled"] = true };
            Need();
            if (new FileInfo(f).Length > MAX_IMPORT) throw new Bad("That file is too large to be a password export");
            var text = File.ReadAllText(f, Encoding.UTF8);
            JsonNode obj = null;
            try { obj = JsonNode.Parse(text); } catch { /* not JSON, so a CSV */ }
            if (obj is JsonObject jo && Str(jo["format"]) == FORMAT)
            {
                var backup = Checked(obj) ?? throw new Bad("That backup file is damaged");
                JsonArray got = null;
                lock (gate)
                {
                    bool mine = kdf != null && backup.kdf.salt == kdf.salt && backup.kdf.N == kdf.N && backup.kdf.r == kdf.r && backup.kdf.p == kdf.p;
                    if (mine) got = Unseal(key, backup);
                }
                if (got != null) { var m = Merge(got.ToList()); m["file"] = Path.GetFileName(f); return m; }
                lock (gate) pendingBackup = backup;
                return new JsonObject { ["needPassword"] = true, ["file"] = Path.GetFileName(f) };
            }
            var list = EntriesFromCsv(text);
            if (list.Count == 0) throw new Bad("No entries were found in that file");
            var r = Merge(list.Cast<JsonNode>().ToList());
            lock (gate) importedCsv = f;
            r["file"] = Path.GetFileName(f); r["csv"] = true;
            return r;
        });

        Api.On("vault.importBackup", async a =>
        {
            Need();
            Sealed backup;
            lock (gate) backup = pendingBackup ?? throw new Bad("Choose the backup file again");
            var derived = await Derive(Password(a, "password"), backup.kdf);
            var got = Unseal(derived, backup);
            CryptographicOperations.ZeroMemory(derived);
            if (got == null) throw new Bad("Wrong master password for that backup");
            Need();
            lock (gate) pendingBackup = null;
            return Merge(got.ToList());
        });

        // Removes the plain-text export that was just imported. The path is the one remembered here,
        // never one handed in by the page.
        Api.Sync("vault.deleteImported", _ =>
        {
            Need();
            string f;
            lock (gate) { f = importedCsv ?? throw new Bad("There is no imported file to delete"); importedCsv = null; }
            File.Delete(f);
            return true;
        });

        Api.On("vault.exportCsv", async _ =>
        {
            Need();
            var f = await SaveAs("Export passwords as readable text", $"Sunyx passwords {Today()}.csv", "csv");
            if (f == null) return new JsonObject { ["cancelled"] = true };
            Need();
            int count;
            lock (gate) { File.WriteAllText(f, "﻿" + ToCsv(items), new UTF8Encoding(false)); count = items.Count; }
            return new JsonObject { ["file"] = f, ["count"] = count };
        });

        Api.On("vault.backup", async _ =>
        {
            Need();
            var f = await SaveAs("Save an encrypted backup", $"Sunyx vault {Today()}.sunyxvault", "sunyxvault");
            if (f == null) return new JsonObject { ["cancelled"] = true };
            if (string.Equals(Path.GetFullPath(f), Path.GetFullPath(File_), StringComparison.OrdinalIgnoreCase)) throw new Bad("Choose a different place: that is the vault itself");
            File.Copy(File_, f, true);
            return new JsonObject { ["file"] = f };
        });

        // First run on a new PC: put a backup in place as the vault. It opens with its own password.
        Api.On("vault.restore", async _ =>
        {
            if (Exists) throw new Bad("A vault already exists. Unlock it and use Import to add a backup to it.");
            var f = await PickFile("Restore a vault backup", VAULT_FILES);
            if (f == null) return new JsonObject { ["cancelled"] = true };
            if (new FileInfo(f).Length > MAX_IMPORT || ReadVault(f) == null) throw new Bad("That file is not a Sunyx vault backup");
            if (Exists) throw new Bad("A vault already exists");
            Directory.CreateDirectory(Path.GetDirectoryName(File_));
            File.Copy(f, File_);
            return new JsonObject { ["file"] = Path.GetFileName(f) };
        });

        Api.Sync("vault.showFile", _ =>
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{File_}\"") { UseShellExecute = true })?.Dispose();
            return true;
        });
    }
}
