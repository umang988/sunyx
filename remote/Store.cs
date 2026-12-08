using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Sunyx.Remote;

// A phone (or browser) allowed in. Only a hash of its token is kept: the token itself stays on the phone.
sealed class Device
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string Hash { get; set; }
    public long Added { get; set; }
    public long Seen { get; set; }
}

// What the agent keeps, in %ProgramData%\SunyxRemote (only SYSTEM and administrators can open it):
//   remote.json   this laptop's id and the paired devices
//   cert.pfx      the HTTPS certificate. It is made here, so no browser trusts it: the phone app instead
//                 remembers its fingerprint when it pairs, and accepts only that certificate afterwards.
static class Store
{
    static readonly object gate = new();
    public static string Dir { get; private set; }
    public static string Id { get; private set; }
    public static string Name => Environment.MachineName;
    public static X509Certificate2 Cert { get; private set; }
    public static string Fingerprint { get; private set; }   // SHA-256 of the certificate, lowercase hex
    static List<Device> devices = new();
    static long savedSeen;

    static string ConfigFile => Path.Combine(Dir, "remote.json");
    static string CertFile => Path.Combine(Dir, "cert.pfx");

    public static string DefaultDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SunyxRemote");

    public static void Init(string dir, bool locked)
    {
        Dir = dir;
        if (locked) LockedFolder(dir); else Directory.CreateDirectory(dir);
        Log.File = Path.Combine(dir, "remote.log");
        Load();
        LoadCert();
    }

    // ProgramData lets every user create files by default; this folder is for SYSTEM and administrators only.
    static void LockedFolder(string dir)
    {
        var sec = new DirectorySecurity();
        sec.SetAccessRuleProtection(true, false);
        foreach (var sid in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
            sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid, null), FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        var di = new DirectoryInfo(dir);
        if (!di.Exists) di.Create(sec); else di.SetAccessControl(sec);
    }

    static void Load()
    {
        lock (gate)
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(ConfigFile)) is JsonObject o)
                {
                    Id = o["id"]?.GetValue<string>();
                    devices = o["devices"]?.Deserialize<List<Device>>() ?? new();
                }
            }
            catch (FileNotFoundException) { }
            catch (Exception e) { Log.Write("remote.json unreadable, starting empty: " + e.Message); }
            if (string.IsNullOrEmpty(Id)) { Id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)); Save(); }
        }
    }

    static void Save()
    {
        lock (gate)
        {
            var o = new JsonObject { ["id"] = Id, ["devices"] = JsonSerializer.SerializeToNode(devices) };
            var tmp = ConfigFile + ".tmp";
            File.WriteAllText(tmp, o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, ConfigFile, true);
        }
    }

    static void LoadCert()
    {
        byte[] pfx = null;
        try { pfx = File.ReadAllBytes(CertFile); } catch (FileNotFoundException) { }
        if (pfx == null)
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var req = new CertificateRequest($"CN=Sunyx Remote ({Name})", key, HashAlgorithmName.SHA256);
            req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));
            using var made = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(20));
            pfx = made.Export(X509ContentType.Pfx);
            File.WriteAllBytes(CertFile, pfx);
        }
        // Loaded with a stored key: Windows' TLS cannot use a key that only lives in memory.
        Cert = X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.DefaultKeySet);
        Fingerprint = Convert.ToHexStringLower(SHA256.HashData(Cert.RawData));
    }

    public static List<Device> Devices { get { lock (gate) return devices.Select(d => new Device { Id = d.Id, Name = d.Name, Added = d.Added, Seen = d.Seen }).ToList(); } }

    static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    // The device a token belongs to, or null.
    public static Device Check(string token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 200) return null;
        var h = Encoding.ASCII.GetBytes(Hash(token));
        lock (gate)
        {
            var d = devices.FirstOrDefault(x => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(x.Hash ?? ""), h));
            if (d == null) return null;
            d.Seen = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (d.Seen - savedSeen > 60_000) { savedSeen = d.Seen; try { Save(); } catch { /* next time */ } }
            return new Device { Id = d.Id, Name = d.Name };
        }
    }

    public static bool Forget(string id)
    {
        lock (gate)
        {
            int n = devices.RemoveAll(d => d.Id == id);
            if (n > 0) Save();
            return n > 0;
        }
    }

    // ---- pairing: Sunyx shows a six-digit code for five minutes; the phone sends it once.
    static string code;
    static long codeUntil;
    static int codeTries, failures;
    static long failWindow, lockedUntil;

    public static (string code, long until) StartPairing()
    {
        lock (gate)
        {
            code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
            codeUntil = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeMilliseconds();
            codeTries = 0;
            return (code, codeUntil);
        }
    }

    public static void StopPairing() { lock (gate) code = null; }

    public static (string code, long until)? Pairing
    {
        get
        {
            lock (gate)
            {
                if (code == null || DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() > codeUntil) return null;
                return (code, codeUntil);
            }
        }
    }

    // A new device for the right code. Five wrong tries end the code; ten failures in ten minutes stop all
    // pairing for ten minutes, so a code cannot be guessed.
    public static (Device device, string token) Pair(string tryCode, string name)
    {
        lock (gate)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (now < lockedUntil) throw new UserError("Too many wrong codes. Wait ten minutes, then make a new code in Sunyx.");
            if (code == null || now > codeUntil) throw new UserError("No pairing code is active. In Sunyx on the laptop, open Remote control and press Pair a phone.");
            tryCode = (tryCode ?? "").Trim();
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(tryCode.PadRight(6)), Encoding.ASCII.GetBytes(code)))
            {
                if (now - failWindow > 600_000) { failWindow = now; failures = 0; }
                if (++failures >= 10) { lockedUntil = now + 600_000; code = null; }
                if (++codeTries >= 5) code = null;
                throw new UserError(code == null ? "Wrong code. That code no longer works: make a new one in Sunyx." : "Wrong code.");
            }
            code = null;
            var token = Base64Url(RandomNumberGenerator.GetBytes(32));
            name = string.Concat((name ?? "").Where(c => !char.IsControl(c))).Trim();
            if (name.Length == 0) name = "Phone";
            if (name.Length > 40) name = name[..40];
            var d = new Device { Id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6)), Name = name, Hash = Hash(token), Added = now, Seen = now };
            devices.Add(d);
            Save();
            Log.Write($"paired {d.Name} ({d.Id})");
            return (new Device { Id = d.Id, Name = d.Name }, token);
        }
    }

    static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

// A refusal the phone shows as it is worded.
sealed class UserError : Exception { public UserError(string m) : base(m) { } }
