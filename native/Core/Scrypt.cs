using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace LegionHub.Core;

// scrypt (RFC 7914), which the password vault derives its key with. .NET has no scrypt of its own;
// this gives the same bytes as Node's crypto.scrypt, so a vault made by the Electron app opens here.
// The big table (128 * r * N bytes: 128 MB for the vault's settings) is native memory, wiped and
// handed back to Windows as soon as the key is made.
static unsafe class Scrypt
{
    public static byte[] Derive(byte[] password, byte[] salt, int N, int r, int p, int dkLen)
    {
        if (N < 2 || (N & (N - 1)) != 0) throw new ArgumentException("N must be a power of 2");
        int blockWords = 32 * r;                                   // one block is 128 * r bytes
        var b = Rfc2898DeriveBytes.Pbkdf2(password, salt, 1, HashAlgorithmName.SHA256, p * 128 * r);
        nuint vBytes = (nuint)N * (nuint)blockWords * 4;
        uint* v = (uint*)NativeMemory.Alloc(vBytes);
        uint* x = (uint*)NativeMemory.Alloc((nuint)blockWords * 4 * 2);
        try
        {
            fixed (byte* pb = b)
            {
                for (int i = 0; i < p; i++) RoMix((uint*)(pb + i * 128 * r), r, N, v, x);
            }
            return Rfc2898DeriveBytes.Pbkdf2(password, b, 1, HashAlgorithmName.SHA256, dkLen);
        }
        finally
        {
            NativeMemory.Clear(v, vBytes);
            NativeMemory.Free(v);
            NativeMemory.Clear(x, (nuint)blockWords * 4 * 2);
            NativeMemory.Free(x);
            CryptographicOperations.ZeroMemory(b);
        }
    }

    // The words of a block are little-endian, as this PC's are, so the bytes are used as they are.
    static void RoMix(uint* block, int r, int N, uint* v, uint* scratch)
    {
        int words = 32 * r;
        uint* x = scratch, y = scratch + words;
        Buffer.MemoryCopy(block, x, words * 4, words * 4);
        for (int i = 0; i < N; i++)
        {
            Buffer.MemoryCopy(x, v + (nint)i * words, words * 4, words * 4);
            BlockMix(x, y, r);
        }
        for (int i = 0; i < N; i++)
        {
            uint j = x[(2 * r - 1) * 16] & (uint)(N - 1);
            uint* vj = v + (nint)j * words;
            for (int k = 0; k < words; k++) x[k] ^= vj[k];
            BlockMix(x, y, r);
        }
        Buffer.MemoryCopy(x, block, words * 4, words * 4);
    }

    // b is replaced by its mix; y is scratch of the same size.
    static void BlockMix(uint* b, uint* y, int r)
    {
        uint* t = stackalloc uint[16];
        Buffer.MemoryCopy(b + (2 * r - 1) * 16, t, 64, 64);
        for (int i = 0; i < 2 * r; i++)
        {
            uint* bi = b + i * 16;
            for (int k = 0; k < 16; k++) t[k] ^= bi[k];
            Salsa8(t);
            // Even blocks to the first half, odd ones to the second.
            uint* dst = y + ((i & 1) * r + (i >> 1)) * 16;
            Buffer.MemoryCopy(t, dst, 64, 64);
        }
        Buffer.MemoryCopy(y, b, 2 * r * 64, 2 * r * 64);
    }

    static uint R(uint a, int n) => (a << n) | (a >> (32 - n));

    static void Salsa8(uint* B)
    {
        uint x0 = B[0], x1 = B[1], x2 = B[2], x3 = B[3], x4 = B[4], x5 = B[5], x6 = B[6], x7 = B[7],
             x8 = B[8], x9 = B[9], x10 = B[10], x11 = B[11], x12 = B[12], x13 = B[13], x14 = B[14], x15 = B[15];
        for (int i = 0; i < 8; i += 2)
        {
            x4 ^= R(x0 + x12, 7); x8 ^= R(x4 + x0, 9); x12 ^= R(x8 + x4, 13); x0 ^= R(x12 + x8, 18);
            x9 ^= R(x5 + x1, 7); x13 ^= R(x9 + x5, 9); x1 ^= R(x13 + x9, 13); x5 ^= R(x1 + x13, 18);
            x14 ^= R(x10 + x6, 7); x2 ^= R(x14 + x10, 9); x6 ^= R(x2 + x14, 13); x10 ^= R(x6 + x2, 18);
            x3 ^= R(x15 + x11, 7); x7 ^= R(x3 + x15, 9); x11 ^= R(x7 + x3, 13); x15 ^= R(x11 + x7, 18);
            x1 ^= R(x0 + x3, 7); x2 ^= R(x1 + x0, 9); x3 ^= R(x2 + x1, 13); x0 ^= R(x3 + x2, 18);
            x6 ^= R(x5 + x4, 7); x7 ^= R(x6 + x5, 9); x4 ^= R(x7 + x6, 13); x5 ^= R(x4 + x7, 18);
            x11 ^= R(x10 + x9, 7); x8 ^= R(x11 + x10, 9); x9 ^= R(x8 + x11, 13); x10 ^= R(x9 + x8, 18);
            x12 ^= R(x15 + x14, 7); x13 ^= R(x12 + x15, 9); x14 ^= R(x13 + x12, 13); x15 ^= R(x14 + x13, 18);
        }
        B[0] += x0; B[1] += x1; B[2] += x2; B[3] += x3; B[4] += x4; B[5] += x5; B[6] += x6; B[7] += x7;
        B[8] += x8; B[9] += x9; B[10] += x10; B[11] += x11; B[12] += x12; B[13] += x13; B[14] += x14; B[15] += x15;
    }

    // The RFC 7914 test vectors; true when this gives the published bytes.
    public static bool SelfTest()
    {
        var a = Derive([], [], 16, 1, 1, 64);
        var b = Derive("password"u8.ToArray(), "NaCl"u8.ToArray(), 1024, 8, 16, 64);
        return Convert.ToHexString(a).Equals("77D6576238657B203B19CA42C18A0497F16B4844E3074AE8DFDFFA3FEDE21442FCD0069DED0948F8326A753A0FC81F17E8D3E0FB2E0D3628CF35E20C38D18906", StringComparison.Ordinal)
            && Convert.ToHexString(b).Equals("FDBABE1C9D3472007856E7190D01E9FE7C6AD7CBC8237830E77376634B3731622EAF30D92E22A3886FF109279D9830DAC727AFB94A83EE6D8360CBDFA2CC0640", StringComparison.Ordinal);
    }
}

// Unicode normalization through Windows itself, which does not depend on the culture data this app
// leaves out (InvariantGlobalization).
static class Unicode
{
    [DllImport("normaliz.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern int NormalizeString(int form, string src, int srcLength, char[] dst, int dstLength);

    public static string Nfkc(string s)
    {
        if (string.IsNullOrEmpty(s)) return s ?? "";
        bool ascii = true;
        foreach (char c in s) if (c > 0x7F) { ascii = false; break; }
        if (ascii) return s;                                       // nothing to change
        int size = NormalizeString(5 /* NormalizationKC */, s, s.Length, null, 0);
        for (int tries = 0; tries < 10; tries++)
        {
            if (size <= 0) throw new InvalidOperationException("Windows could not normalize the text");
            var buf = new char[size];
            int n = NormalizeString(5, s, s.Length, buf, buf.Length);
            if (n > 0) return new string(buf, 0, n);
            if (Marshal.GetLastWin32Error() != 122 /* ERROR_INSUFFICIENT_BUFFER */) throw new InvalidOperationException("Windows could not normalize the text");
            size = -n;
        }
        throw new InvalidOperationException("Windows could not normalize the text");
    }
}
