using System.IO;
using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;

namespace Sunyx.Remote;

// One phone's WebSocket. The first message must be { t: "auth", token } within ten seconds. Then:
//   phone -> laptop   { t: "call", id, name, args }      a control (Controls.cs), answered { t: "reply", id, ok, data | error }
//                     { t: "screen", on, q, mon }        start or stop the screen, at a quality, of a display
//                     { t: "ack" }                       the last frame is drawn: the next one may come
//                     { t: "mm" | "md" | "mu" | "click" | "rel" | "wheel" | "text" | "key", ... }   input (Desk.cs)
//   laptop -> phone   { t: "hello", ... }  after auth
//                     { t: "f", w, h, cx, cy, desk }  then the frame itself as one binary JPEG message
// A frame is only sent once the phone has drawn the last one, so a slow network gets fewer frames rather than
// a growing delay.
sealed class Session
{
    public static readonly ConcurrentDictionary<Session, byte> All = new();

    readonly WebSocket ws;
    readonly SemaphoreSlim sendLock = new(1, 1), acked = new(0, 1);
    public readonly IPAddress From;
    public Device Device { get; private set; }
    public DateTime Since { get; } = DateTime.UtcNow;
    public bool Watching => stream != null;

    CancellationTokenSource stream;
    volatile int quality = 1, monitor;

    public Session(WebSocket ws, IPAddress from) { this.ws = ws; From = from; }

    public async Task Run(CancellationToken stop)
    {
        try
        {
            var first = await Receive(stop, 10000);
            Device = first?["t"]?.ToString() == "auth" ? Store.Check(first["token"]?.ToString()) : null;
            if (Device == null)
            {
                await SendJson(new JsonObject { ["t"] = "denied", ["error"] = "This phone is not paired with the laptop any more." }, stop);
                await ws.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, "not paired", stop);
                return;
            }
            Log.Write($"connected: {Device.Name} from {From}");
            All[this] = 0;
            await SendJson(Hello(), stop);
            while (ws.State == WebSocketState.Open && !stop.IsCancellationRequested)
            {
                var m = await Receive(stop, -1);
                if (m == null) break;
                Handle(m, stop);
            }
        }
        finally
        {
            stream?.Cancel();
            All.TryRemove(this, out _);
            if (Device != null) Log.Write($"disconnected: {Device.Name}");
        }
    }

    // The device was forgotten in Sunyx: end its connection now.
    public void Kick()
    {
        try { stream?.Cancel(); ws.Abort(); } catch { /* already closed */ }
    }

    JsonObject Hello() => new()
    {
        ["t"] = "hello", ["name"] = Store.Name, ["id"] = Store.Id, ["version"] = Program.Version, ["test"] = Agent.Test,
        ["device"] = Device.Name, ["monitors"] = Desk.MonitorList(),
    };

    void Handle(JsonObject m, CancellationToken stop)
    {
        switch (m["t"]?.ToString())
        {
            case "call": _ = Call(m, stop); break;
            case "ack": if (acked.CurrentCount == 0) { try { acked.Release(); } catch (SemaphoreFullException) { } } break;
            case "screen":
                if (m["q"] is JsonNode q) quality = q.ToString() switch { "sharp" => 2, "fast" => 0, _ => 1 };
                if (m["mon"] is JsonNode mon && int.TryParse(mon.ToString(), out var mi)) monitor = Math.Clamp(mi, 0, 8);
                bool on = m["on"]?.GetValueKind() == System.Text.Json.JsonValueKind.True;
                if (on && stream == null) { stream = CancellationTokenSource.CreateLinkedTokenSource(stop); _ = Stream(stream.Token); }
                else if (!on && stream != null) { stream.Cancel(); stream = null; }
                else if (on) force = true;   // new quality or display: send a full frame now
                break;
            default: Desk.Input(m, monitor); break;
        }
    }

    async Task Call(JsonObject m, CancellationToken stop)
    {
        var id = m["id"]?.DeepClone();
        JsonObject reply;
        try
        {
            var data = await Controls.Call(m["name"]?.ToString(), m["args"] as JsonObject ?? new JsonObject(), this);
            reply = new JsonObject { ["t"] = "reply", ["id"] = id, ["ok"] = true, ["data"] = data };
        }
        catch (Exception e)
        {
            while (e is AggregateException && e.InnerException != null) e = e.InnerException;
            var msg = e is UserError ? e.Message : $"Could not do that: {e.Message}";
            if (e is not UserError) Log.Write($"call {m["name"]}: {e}");
            reply = new JsonObject { ["t"] = "reply", ["id"] = id, ["ok"] = false, ["error"] = msg };
        }
        try { await SendJson(reply, stop); } catch { /* gone */ }
    }

    volatile bool force;

    async Task Stream(CancellationToken ct)
    {
        ulong last = 0;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                long t0 = Environment.TickCount64;
                bool f = force; force = false;
                var frame = await Desk.Grab(quality, monitor, f ? 0 : last);
                if (frame.Jpeg == null) { await Task.Delay(40, ct); continue; }   // nothing changed on screen
                last = frame.Hash;
                while (acked.CurrentCount > 0) await acked.WaitAsync(ct);    // a stale ack
                await SendJson(new JsonObject { ["t"] = "f", ["w"] = frame.W, ["h"] = frame.H, ["sw"] = frame.ScreenW, ["sh"] = frame.ScreenH, ["cx"] = frame.CursorX, ["cy"] = frame.CursorY, ["desk"] = frame.Desk }, ct);
                await SendBinary(frame.Jpeg, ct);
                // Wait for the phone to draw it, at most three seconds (then send anyway, in case an ack was lost).
                await acked.WaitAsync(3000, ct);
                int wait = 33 - (int)(Environment.TickCount64 - t0);   // at most 30 frames a second
                if (wait > 0) await Task.Delay(wait, ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        catch (Exception e) { Log.Write("stream: " + e); }
    }

    async Task<JsonObject> Receive(CancellationToken stop, int timeout)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(stop);
        if (timeout > 0) cts.CancelAfter(timeout);
        var buf = new byte[4096];
        using var ms = new MemoryStream();
        while (true)
        {
            WebSocketReceiveResult r;
            try { r = await ws.ReceiveAsync(buf, cts.Token); }
            catch (OperationCanceledException) { return null; }
            if (r.MessageType == WebSocketMessageType.Close) return null;
            ms.Write(buf, 0, r.Count);
            if (ms.Length > 65536) return null;
            if (r.EndOfMessage) break;
        }
        try { return JsonNode.Parse(Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length)) as JsonObject; }
        catch { return new JsonObject(); }
    }

    async Task SendJson(JsonObject o, CancellationToken ct)
    {
        var b = Encoding.UTF8.GetBytes(o.ToJsonString());
        await sendLock.WaitAsync(ct);
        try { await ws.SendAsync(b, WebSocketMessageType.Text, true, ct); }
        finally { sendLock.Release(); }
    }

    async Task SendBinary(byte[] b, CancellationToken ct)
    {
        await sendLock.WaitAsync(ct);
        try { await ws.SendAsync(b, WebSocketMessageType.Binary, true, ct); }
        finally { sendLock.Release(); }
    }
}
