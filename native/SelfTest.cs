using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using Sunyx.Core;

namespace Sunyx;

// --selftest --profile <dir>: checks, without any window, that this app reads and writes the
// Electron app's encrypted files the same way, using test files in <dir> (see the compat scripts
// used with it). Writes selftest.txt in <dir>, then exits. Never point --profile at real data.
static class SelfTest
{
    public static async Task Run()
    {
        var log = new List<string>();
        void Log(string s) => log.Add(s);
        async Task<string> Call(string name, JsonObject args)
        {
            try { return Api.Api.Json(await Api.Api.Call(name, args ?? new JsonObject())); }
            catch (Exception e) { return "ERR " + e.Message; }
        }
        var dir = Paths.Data;
        try
        {
            Log("scrypt RFC 7914 vectors: " + (Scrypt.SelfTest() ? "ok" : "WRONG"));
            Log("NFKC: " + (Unicode.Nfkc("Pässwörd-ﬁ") == "Pässwörd-fi" ? "ok" : "WRONG " + Unicode.Nfkc("Pässwörd-ﬁ")));
            Log("upgrade folders: " + UpgradeCheck(Path.Combine(dir, "upgrade-test")));

            var eb = Path.Combine(dir, "electron.bin");
            Log("safeStorage available: " + SafeStorage.Available);
            Log("electron.bin: " + (File.Exists(eb) ? SafeStorage.Decrypt(File.ReadAllBytes(eb)) : "(none)"));
            File.WriteAllBytes(Path.Combine(dir, "native.bin"), SafeStorage.Encrypt("from native: wörld ✓"));
            Log("native.bin written");

            Log("clip.list: " + await Call("clip.list", null));
            Log("snip.list: " + await Call("snip.list", null));

            const string PASSWORD = "Pässwörd-ﬁ-test 123";
            Log("vault.status: " + await Call("vault.status", null));
            Log("vault.unlock wrong: " + await Call("vault.unlock", new JsonObject { ["password"] = "nope nope" }));
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Log("vault.unlock: " + await Call("vault.unlock", new JsonObject { ["password"] = PASSWORD }) + $" ({sw.ElapsedMilliseconds} ms)");
            var list = await Call("vault.list", null);
            Log("vault.list: " + list);
            foreach (var it in (JsonNode.Parse(list) as JsonArray ?? []).OfType<JsonObject>())
                if (it["hasPassword"]?.GetValue<bool>() == true)
                    Log($"  reveal {it["name"]}: " + await Call("vault.reveal", new JsonObject { ["id"] = it["id"]!.GetValue<string>() }));
            Log("vault.save: " + await Call("vault.save", new JsonObject { ["kind"] = "login", ["name"] = "Native entry", ["url"] = "native.example.org", ["username"] = "nat", ["password"] = "Native-Pässword-42" }));
            Log("vault.rate: " + await Call("vault.rate", new JsonObject { ["password"] = "Password@123" }) + " " + await Call("vault.rate", new JsonObject { ["password"] = "x9#Kd!2mQz-very-long-Ü" }));
            Log("vault.generate: " + await Call("vault.generate", new JsonObject { ["length"] = 24, ["symbols"] = false }));
            Log("vault.lock: " + await Call("vault.lock", new JsonObject { ["reason"] = "test" }));
            Log("vault.list locked: " + await Call("vault.list", null));
        }
        catch (Exception e) { Log("FAILED: " + e); }
        File.WriteAllLines(Path.Combine(dir, "selftest.txt"), log, new UTF8Encoding(false));
        App.Quit();
    }

    // Upgrade.Move and Upgrade.Cache, the moves from the app's old folder names, on scratch folders under root.
    static string UpgradeCheck(string root)
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
        var bad = new List<string>();
        string Dir(string name, string mark)
        {
            var d = Path.Combine(root, name);
            Directory.CreateDirectory(d);
            if (mark != null) File.WriteAllText(Path.Combine(d, "Local State"), mark);
            return d;
        }
        string At(string name) => Path.Combine(root, name);
        bool Has(string d, string mark) => File.Exists(Path.Combine(d, "Local State")) && File.ReadAllText(Path.Combine(d, "Local State")) == mark;

        // Nothing new yet: the old folder moves.
        var o = Dir("a-old", "a");
        if (Upgrade.Move(o, At("a-new"), true) != At("a-new") || !Has(At("a-new"), "a") || Directory.Exists(o)) bad.Add("move");
        // An empty new folder: the old one takes its place.
        o = Dir("b-old", "b"); var n = Dir("b-new", null);
        if (Upgrade.Move(o, n, true) != n || !Has(n, "b") || Directory.Exists(o)) bad.Add("empty new");
        // A new folder with files: it is used, and the old one is left alone.
        o = Dir("c-old", "c-old"); n = Dir("c-new", "c-new");
        if (Upgrade.Move(o, n, true) != n || !Has(n, "c-new") || !Has(o, "c-old")) bad.Add("filled new");
        // Not the owner: the old folder is used where it is.
        o = Dir("d-old", "d");
        if (Upgrade.Move(o, At("d-new"), false) != o || Directory.Exists(At("d-new")) || !Has(o, "d")) bad.Add("not owner");
        // Nothing old: the new folder.
        if (Upgrade.Move(At("e-old"), At("e-new"), true) != At("e-new") || Directory.Exists(At("e-new"))) bad.Add("nothing old");
        // A file in use: the files are wherever the answer says, all together.
        o = Dir("f-old", "f");
        string inUse;
        using (new FileStream(Path.Combine(o, "Local State"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var got = Upgrade.Move(o, At("f-new"), true);
            inUse = got == o ? "kept" : "moved";
            if (!Has(got, "f") || Directory.Exists(got == o ? At("f-new") : o)) bad.Add("in use");
        }

        // The cache: moved when there is no new one, removed when there is.
        o = Dir("g-old", null); Dir(Path.Combine("g-old", "WebView2"), "g");
        Upgrade.Cache(o, At("g-new"));
        if (Directory.Exists(o) || !Has(Path.Combine(At("g-new"), "WebView2"), "g")) bad.Add("cache move");
        o = Dir("h-old", null); Dir(Path.Combine("h-old", "WebView2"), "h-old"); n = Dir("h-new", null);
        Upgrade.Cache(o, n);
        if (Directory.Exists(o) || !Directory.Exists(n)) bad.Add("cache remove");
        // Anything in the old cache folder that is not the page engine's own stays.
        o = Dir("i-old", "keep"); Dir(Path.Combine("i-old", "WebView2"), "i"); n = Dir("i-new", null);
        Upgrade.Cache(o, n);
        if (!Has(o, "keep") || Directory.Exists(Path.Combine(o, "WebView2"))) bad.Add("cache keep");

        Directory.Delete(root, true);
        return (bad.Count == 0 ? "ok" : "WRONG " + string.Join(", ", bad)) + $" (a folder with a file in use is {inUse})";
    }
}
