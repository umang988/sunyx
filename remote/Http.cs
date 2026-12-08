using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Reflection;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Sunyx.Remote;

// A small HTTPS server: the phone page's files, two JSON calls, and the WebSocket (/ws) that everything
// else goes over. Every connection is TLS with the laptop's own certificate (Store).
//   GET  /            the page (web/index.html), and its other files
//   GET  /app.apk     the Android app, to install it from the phone's browser
//   GET  /api/hello   who this laptop is (no secrets)
//   POST /api/pair    { code, name } -> { token, device, laptop }: a new device for the code Sunyx shows
//   GET  /ws          the WebSocket of a paired device (Session.cs)
sealed class Server
{
    static readonly Assembly Me = typeof(Server).Assembly;
    readonly int port;
    public Server(int port) { this.port = port; }

    public async Task Run(CancellationToken ct)
    {
        var l = new TcpListener(IPAddress.IPv6Any, port);
        l.Server.DualMode = true;
        l.Start(64);
        Log.Write($"listening on {port}");
        using var onStop = ct.Register(() => l.Stop());
        while (!ct.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await l.AcceptTcpClientAsync(ct); }
            catch (Exception) when (ct.IsCancellationRequested) { break; }
            catch (SocketException) { continue; }
            _ = Task.Run(() => Handle(c, ct));
        }
    }

    async Task Handle(TcpClient c, CancellationToken stop)
    {
        using (c)
        {
            var remote = (c.Client.RemoteEndPoint as IPEndPoint)?.Address;
            if (remote?.IsIPv4MappedToIPv6 == true) remote = remote.MapToIPv4();
            c.NoDelay = true;
            try
            {
                using var ssl = new SslStream(c.GetStream(), false);
                using (var hs = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    hs.CancelAfter(10000);
                    await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                    {
                        ServerCertificate = Store.Cert,
                        EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                        ClientCertificateRequired = false,
                    }, hs.Token);
                }
                var reader = new Reader(ssl);
                while (!stop.IsCancellationRequested)
                {
                    var req = await reader.Next(stop);
                    if (req == null) return;
                    if (req.Path == "/ws" && req.Header("upgrade")?.Equals("websocket", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        await Upgrade(ssl, req, remote, stop);
                        return;
                    }
                    bool keep = await Route(ssl, req, remote);
                    if (!keep || req.Header("connection")?.Equals("close", StringComparison.OrdinalIgnoreCase) == true) return;
                }
            }
            catch (Exception e) when (e is IOException or AuthenticationException or OperationCanceledException or SocketException or WebSocketException or ObjectDisposedException) { }
            catch (Exception e) { Log.Write($"connection from {remote}: {e}"); }
        }
    }

    async Task<bool> Route(Stream s, Request req, IPAddress remote)
    {
        if (req.Method == "GET" && req.Path == "/api/hello")
        {
            var o = Discovery.Hello(false);
            o["app"] = Me.GetManifestResourceInfo("app.apk") != null;
            await Json(s, 200, o);
            return true;
        }
        if (req.Method == "POST" && req.Path == "/api/pair")
        {
            JsonObject a;
            try { a = JsonNode.Parse(req.Body) as JsonObject; } catch { a = null; }
            if (a == null) { await Json(s, 400, new JsonObject { ["error"] = "Bad request" }); return false; }
            try
            {
                var (d, token) = Store.Pair(a["code"]?.ToString(), a["name"]?.ToString());
                Log.Write($"pair from {remote}: ok");
                var laptop = Discovery.Hello(true);
                await Json(s, 200, new JsonObject { ["token"] = token, ["device"] = d.Id, ["laptop"] = laptop });
            }
            catch (UserError e)
            {
                Log.Write($"pair from {remote}: {e.Message}");
                await Json(s, 403, new JsonObject { ["error"] = e.Message });
            }
            return true;
        }
        if (req.Method == "GET" && req.Path == "/app.apk")
        {
            using var apk = Me.GetManifestResourceStream("app.apk");
            if (apk == null) { await Plain(s, 404, "The app is not in this build."); return true; }
            await Head(s, 200, "application/vnd.android.package-archive", apk.Length, "Content-Disposition: attachment; filename=\"SunyxRemote.apk\"\r\n");
            await apk.CopyToAsync(s);
            await s.FlushAsync();
            return true;
        }
        if (req.Method is "GET" or "HEAD")
        {
            var path = req.Path == "/" ? "index.html" : req.Path.TrimStart('/');
            using var f = path.Contains("..") || path.Contains('\\') ? null : Me.GetManifestResourceStream("web/" + path);
            if (f == null) { await Plain(s, 404, "Not found"); return true; }
            var extra = path.EndsWith(".html")
                ? "Content-Security-Policy: default-src 'self'; img-src 'self' blob: data:; connect-src 'self'; frame-ancestors 'none'\r\nX-Frame-Options: DENY\r\n"
                : "";
            await Head(s, 200, Mime(path), f.Length, extra);
            if (req.Method == "GET") await f.CopyToAsync(s);
            await s.FlushAsync();
            return true;
        }
        await Plain(s, 405, "Method not allowed");
        return false;
    }

    // The WebSocket handshake (RFC 6455), then the session runs on the same TLS stream.
    static async Task Upgrade(SslStream ssl, Request req, IPAddress remote, CancellationToken stop)
    {
        var key = req.Header("sec-websocket-key");
        if (string.IsNullOrEmpty(key) || req.Header("sec-websocket-version") != "13") { await Plain(ssl, 400, "Bad WebSocket request"); return; }
        var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key.Trim() + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
        await ssl.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"), stop);
        await ssl.FlushAsync(stop);
        using var ws = WebSocket.CreateFromStream(ssl, new WebSocketCreationOptions { IsServer = true, KeepAliveInterval = TimeSpan.FromSeconds(15) });
        await new Session(ws, remote).Run(stop);
    }

    static Task Json(Stream s, int status, JsonObject o)
    {
        var b = Encoding.UTF8.GetBytes(o.ToJsonString());
        return Send(s, status, "application/json; charset=utf-8", b);
    }

    static Task Plain(Stream s, int status, string text) => Send(s, status, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(text));

    static async Task Send(Stream s, int status, string type, byte[] body)
    {
        await Head(s, status, type, body.Length, "");
        await s.WriteAsync(body);
        await s.FlushAsync();
    }

    static Task Head(Stream s, int status, string type, long length, string extra)
    {
        var reason = status switch { 200 => "OK", 400 => "Bad Request", 403 => "Forbidden", 404 => "Not Found", 405 => "Method Not Allowed", _ => "Error" };
        var h = $"HTTP/1.1 {status} {reason}\r\nContent-Type: {type}\r\nContent-Length: {length}\r\nCache-Control: no-store\r\n" +
                $"X-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\n{extra}\r\n";
        return s.WriteAsync(Encoding.ASCII.GetBytes(h)).AsTask();
    }

    static string Mime(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".html" => "text/html; charset=utf-8",
        ".js" => "text/javascript; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".png" => "image/png",
        ".svg" => "image/svg+xml",
        ".json" => "application/json",
        ".ttf" => "font/ttf",
        _ => "application/octet-stream",
    };
}

sealed class Request
{
    public string Method, Path;
    public Dictionary<string, string> Headers = new(StringComparer.OrdinalIgnoreCase);
    public string Body = "";
    public string Header(string k) => Headers.TryGetValue(k, out var v) ? v : null;
}

// Reads one HTTP/1.1 request at a time from a stream: headers up to 16 KB, a body up to 64 KB.
sealed class Reader
{
    readonly Stream s;
    byte[] buf = new byte[8192];
    int len;
    public Reader(Stream s) { this.s = s; }

    public async Task<Request> Next(CancellationToken ct)
    {
        int end;
        while ((end = Find()) < 0)
        {
            if (len >= 16384) return null;
            if (len == buf.Length) Array.Resize(ref buf, buf.Length * 2);
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
            idle.CancelAfter(len == 0 ? 120000 : 15000);   // an idle kept-alive connection, or a slow request
            int n = await s.ReadAsync(buf.AsMemory(len), idle.Token);
            if (n == 0) return null;
            len += n;
        }
        var lines = Encoding.ASCII.GetString(buf, 0, end).Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length < 3) return null;
        var r = new Request { Method = first[0], Path = Uri.UnescapeDataString(first[1].Split('?')[0]) };
        foreach (var line in lines.Skip(1))
        {
            int c = line.IndexOf(':');
            if (c > 0) r.Headers[line[..c].Trim()] = line[(c + 1)..].Trim();
        }
        int start = end + 4;
        int bodyLen = int.TryParse(r.Header("content-length"), out var cl) ? cl : 0;
        if (bodyLen < 0 || bodyLen > 65536) return null;
        while (len - start < bodyLen)
        {
            if (len == buf.Length) Array.Resize(ref buf, buf.Length * 2);
            int n = await s.ReadAsync(buf.AsMemory(len), ct);
            if (n == 0) return null;
            len += n;
        }
        r.Body = Encoding.UTF8.GetString(buf, start, bodyLen);
        int used = start + bodyLen;
        Buffer.BlockCopy(buf, used, buf, 0, len - used);
        len -= used;
        return r;
    }

    int Find()
    {
        for (int i = 3; i < len; i++)
            if (buf[i] == '\n' && buf[i - 1] == '\r' && buf[i - 2] == '\n' && buf[i - 3] == '\r') return i - 3;
        return -1;
    }
}
