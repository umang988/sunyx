using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using LegionHub.Core;

namespace LegionHub;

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
}
