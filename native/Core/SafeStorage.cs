using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace LegionHub.Core;

// Electron's safeStorage, file for file: what the Electron app encrypted opens here and the other way
// round. Chromium keeps a random AES-256 key in "Local State" beside the data, itself encrypted with
// Windows DPAPI (so only this Windows account can use it), and writes each secret as
// "v10" + 12-byte nonce + AES-GCM ciphertext + 16-byte tag.
static class SafeStorage
{
    static readonly object gate = new();
    static byte[] key;
    static bool tried;

    public static bool Available { get { lock (gate) return Key() != null; } }

    public static byte[] Encrypt(string text)
    {
        byte[] k;
        lock (gate) k = Key() ?? throw new InvalidOperationException("Encryption is not available");
        var plain = Encoding.UTF8.GetBytes(text);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var outp = new byte[3 + 12 + plain.Length + 16];
        "v10"u8.CopyTo(outp);
        nonce.CopyTo(outp, 3);
        using var gcm = new AesGcm(k, 16);
        gcm.Encrypt(nonce, plain, outp.AsSpan(15, plain.Length), outp.AsSpan(15 + plain.Length, 16));
        CryptographicOperations.ZeroMemory(plain);
        return outp;
    }

    public static string Decrypt(byte[] data)
    {
        byte[] k;
        lock (gate) k = Key() ?? throw new InvalidOperationException("Encryption is not available");
        if (data.Length < 3 + 12 + 16 || !data.AsSpan(0, 3).SequenceEqual("v10"u8)) throw new CryptographicException("Not encrypted by safeStorage");
        int n = data.Length - 15 - 16;
        var plain = new byte[n];
        using var gcm = new AesGcm(k, 16);
        gcm.Decrypt(data.AsSpan(3, 12), data.AsSpan(15, n), data.AsSpan(15 + n, 16), plain);
        try { return Encoding.UTF8.GetString(plain); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    // The key from Local State, made (as Chromium makes it) when there is none yet.
    static byte[] Key()
    {
        if (key != null || tried) return key;
        tried = true;
        var file = Path.Combine(Paths.Data, "Local State");
        JsonObject state = null;
        try { state = JsonNode.Parse(File.ReadAllText(file)) as JsonObject; } catch { /* none yet */ }
        try
        {
            if (state?["os_crypt"]?["encrypted_key"]?.GetValue<string>() is { } b64)
            {
                var blob = Convert.FromBase64String(b64);
                if (blob.Length > 5 && blob.AsSpan(0, 5).SequenceEqual("DPAPI"u8))
                    return key = Unprotect(blob[5..]);
                return null;   // a key this cannot read: leave it alone rather than replace it
            }
            if (state == null && File.Exists(file)) return null;   // unreadable Local State: do not overwrite it
            var fresh = RandomNumberGenerator.GetBytes(32);
            state ??= new JsonObject();
            if (state["os_crypt"] is not JsonObject oc) state["os_crypt"] = oc = new JsonObject();
            oc["encrypted_key"] = Convert.ToBase64String([.. "DPAPI"u8, .. Protect(fresh)]);
            Directory.CreateDirectory(Paths.Data);
            File.WriteAllText(file + ".tmp", state.ToJsonString());
            File.Move(file + ".tmp", file, true);
            return key = fresh;
        }
        catch { return null; }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Blob { public int Size; public IntPtr Data; }
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptProtectData(ref Blob input, string description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);

    const int UI_FORBIDDEN = 1;

    static byte[] Protect(byte[] data) => Dpapi(data, true);
    static byte[] Unprotect(byte[] data) => Dpapi(data, false);

    static unsafe byte[] Dpapi(byte[] data, bool protect)
    {
        fixed (byte* p = data)
        {
            var input = new Blob { Size = data.Length, Data = (IntPtr)p };
            bool ok = protect
                ? CryptProtectData(ref input, "", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UI_FORBIDDEN, out var output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UI_FORBIDDEN, out output);
            if (!ok) throw new CryptographicException(Marshal.GetLastWin32Error());
            try
            {
                var r = new byte[output.Size];
                Marshal.Copy(output.Data, r, 0, output.Size);
                return r;
            }
            finally
            {
                new Span<byte>((void*)output.Data, output.Size).Clear();
                LocalFree(output.Data);
            }
        }
    }
}
