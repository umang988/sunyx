package app.sunyx.remote;

import android.app.Activity;
import android.content.SharedPreferences;
import android.content.pm.ActivityInfo;
import android.graphics.Bitmap;
import android.graphics.Color;
import android.graphics.Insets;
import android.net.Uri;
import android.net.http.SslError;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.view.HapticFeedbackConstants;
import android.view.WindowInsets;
import android.view.WindowInsetsController;
import android.view.WindowManager;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.InputConnection;
import android.webkit.JavascriptInterface;
import android.webkit.SslErrorHandler;
import android.webkit.WebChromeClient;
import android.webkit.WebResourceError;
import android.webkit.WebResourceRequest;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.FrameLayout;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.Inet4Address;
import java.net.InetAddress;
import java.net.InterfaceAddress;
import java.net.NetworkInterface;
import java.net.SocketTimeoutException;
import java.net.URL;
import java.net.URLEncoder;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.cert.CertificateException;
import java.security.cert.X509Certificate;
import java.util.ArrayList;
import java.util.Collections;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

import javax.net.ssl.HttpsURLConnection;
import javax.net.ssl.SSLContext;
import javax.net.ssl.TrustManager;
import javax.net.ssl.X509TrustManager;

/*
 * Sunyx Remote for Android. One screen, a WebView:
 *   - the laptop list (assets/home.html): saved laptops, wake, search the Wi-Fi, pair with a code;
 *   - a laptop's own page, served by Sunyx Remote on the laptop over HTTPS (remote/web on the laptop).
 * The laptop's certificate is its own, so no certificate authority vouches for it. Instead the app remembers its
 * fingerprint when it pairs and accepts that certificate only, for that laptop, both here (onReceivedSslError)
 * and in its own requests (Pinned).
 * The bridge (window.SunyxApp) gives the list page the saved laptops; the laptop's page gets only home,
 * immersive and haptic.
 */
public class MainActivity extends Activity {
    static final String HOME = "file:///android_asset/home.html";
    static final int DISCOVERY_PORT = 47861;

    WebView web;
    FrameLayout frame;
    SharedPreferences prefs;
    final Handler ui = new Handler(Looper.getMainLooper());
    final ExecutorService io = Executors.newCachedThreadPool();
    volatile boolean onHome = true;
    // The laptop page being shown, and the certificate it must have.
    volatile String pinHost, pinFp;
    volatile int pinPort;
    // The laptop's screen is showing (full screen, sideways), and how much of it the phone keyboard covers (CSS px).
    boolean full;
    int keyboardShown = 0;

    @Override
    protected void onCreate(Bundle state) {
        super.onCreate(state);
        prefs = getSharedPreferences("sunyx", MODE_PRIVATE);
        getWindow().setStatusBarColor(Color.TRANSPARENT);
        getWindow().setNavigationBarColor(Color.TRANSPARENT);
        getWindow().setDecorFitsSystemWindows(false);   // edge to edge on every version, as Android 15 does anyway
        web = new WebView(this) {
            // In landscape the keyboard would otherwise take the whole screen with a text box of its own.
            @Override
            public InputConnection onCreateInputConnection(EditorInfo out) {
                InputConnection c = super.onCreateInputConnection(out);
                out.imeOptions |= EditorInfo.IME_FLAG_NO_FULLSCREEN | EditorInfo.IME_FLAG_NO_EXTRACT_UI;
                return c;
            }
        };
        web.setBackgroundColor(Color.rgb(10, 12, 18));
        WebSettings s = web.getSettings();
        s.setJavaScriptEnabled(true);
        s.setDomStorageEnabled(true);
        s.setSupportZoom(false);
        s.setBuiltInZoomControls(false);
        s.setAllowFileAccess(false);
        s.setAllowContentAccess(false);
        s.setMixedContentMode(WebSettings.MIXED_CONTENT_NEVER_ALLOW);
        s.setTextZoom(100);
        s.setMediaPlaybackRequiresUserGesture(false);
        web.addJavascriptInterface(new Bridge(), "SunyxApp");
        web.setWebViewClient(new Client());
        web.setWebChromeClient(new WebChromeClient());
        frame = new FrameLayout(this);
        frame.setBackgroundColor(Color.rgb(10, 12, 18));
        frame.addView(web);
        setContentView(frame);
        // Drawn edge to edge: keep the page clear of the bars, the camera cut-out and the keyboard. On the laptop's
        // screen the keyboard covers the picture instead of shrinking it, and the page is told how much it covers.
        frame.setOnApplyWindowInsetsListener((v, insets) -> {
            int types = WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout();
            if (!full) types |= WindowInsets.Type.ime();
            Insets i = insets.getInsets(types);
            v.setPadding(i.left, i.top, i.right, i.bottom);
            tellKeyboard(full ? Math.max(0, insets.getInsets(WindowInsets.Type.ime()).bottom - i.bottom) : 0);
            return WindowInsets.CONSUMED;
        });
        web.loadUrl(HOME);
    }

    @Override protected void onPause() { super.onPause(); web.onPause(); }
    @Override protected void onResume() { super.onResume(); web.onResume(); }
    @Override protected void onDestroy() { web.destroy(); io.shutdownNow(); super.onDestroy(); }

    @Override
    @SuppressWarnings("deprecation")
    public void onBackPressed() {
        if (!onHome) { goHome(null); return; }
        web.evaluateJavascript("window.onBack ? window.onBack() : false", v -> { if (!"true".equals(v)) finish(); });
    }

    void goHome(String message) {
        onHome = true;
        pinHost = null; pinFp = null;
        immersive(false);
        web.loadUrl(message == null ? HOME : HOME + "?msg=" + Uri.encode(message));
    }

    // The laptop's screen: full screen and always sideways (either way round). Elsewhere the phone turns as it likes.
    void immersive(boolean on) {
        full = on;
        frame.requestApplyInsets();
        setRequestedOrientation(on ? ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE : ActivityInfo.SCREEN_ORIENTATION_UNSPECIFIED);
        WindowInsetsController c = getWindow().getInsetsController();
        if (c == null) return;
        if (on) {
            c.hide(WindowInsets.Type.systemBars());
            c.setSystemBarsBehavior(WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE);
        } else c.show(WindowInsets.Type.systemBars());
    }

    void tellKeyboard(int px) {
        int css = Math.round(px / getResources().getDisplayMetrics().density);
        if (css == keyboardShown) return;
        keyboardShown = css;
        web.evaluateJavascript("window.onKeyboard && window.onKeyboard(" + css + ")", null);
    }

    static int port(Uri u) { return u.getPort() == -1 ? 443 : u.getPort(); }

    class Client extends WebViewClient {
        @Override
        public void onPageStarted(WebView v, String url, Bitmap favicon) {
            onHome = url.startsWith("file:///android_asset/");
            if (onHome) getWindow().clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
            else getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
            keyboardShown = 0;   // what a new page assumes
        }

        @Override
        public void onPageFinished(WebView v, String url) {
            if (url.startsWith("file:///android_asset/")) v.clearHistory();
        }

        // Only the list and the pinned laptop open in here; nothing else.
        @Override
        public boolean shouldOverrideUrlLoading(WebView v, WebResourceRequest r) {
            Uri u = r.getUrl();
            if ("file".equals(u.getScheme()) && u.getPath() != null && u.getPath().startsWith("/android_asset/")) return false;
            return !("https".equals(u.getScheme()) && pinHost != null && pinHost.equalsIgnoreCase(u.getHost()) && port(u) == pinPort
                    && (u.getPath() == null || !u.getPath().endsWith(".apk")));
        }

        @Override
        public void onReceivedSslError(WebView v, SslErrorHandler h, SslError e) {
            try {
                X509Certificate c = e.getCertificate().getX509Certificate();
                Uri u = Uri.parse(e.getUrl());
                if (c != null && pinFp != null && pinHost != null && pinHost.equalsIgnoreCase(u.getHost()) && port(u) == pinPort
                        && pinFp.equals(sha256(c.getEncoded()))) {
                    h.proceed();
                    return;
                }
            } catch (Exception ignored) { }
            h.cancel();
            if (!onHome) ui.post(() -> goHome("This laptop's certificate is not the one it paired with, so it was not opened."));
        }

        @Override
        public void onReceivedError(WebView v, WebResourceRequest r, WebResourceError err) {
            if (r.isForMainFrame() && !onHome) ui.post(() -> goHome("Could not reach the laptop: " + err.getDescription()));
        }
    }

    // ---- the bridge
    class Bridge {
        // The list page only.
        @JavascriptInterface public String laptops() { return onHome ? prefs.getString("laptops", "[]") : "[]"; }

        @JavascriptInterface
        public String deviceName() {
            String m = Build.MODEL == null ? "Phone" : Build.MODEL;
            String b = Build.MANUFACTURER == null ? "" : Build.MANUFACTURER;
            if (!m.toLowerCase(Locale.ROOT).startsWith(b.toLowerCase(Locale.ROOT)) && b.length() > 0) m = Character.toUpperCase(b.charAt(0)) + b.substring(1) + " " + m;
            return m;
        }

        @JavascriptInterface public void discover(String cb) { if (onHome) io.execute(() -> reply(cb, discoverNow())); }
        @JavascriptInterface public void probe(String cb, String id) { if (onHome) io.execute(() -> reply(cb, probeNow(id))); }
        @JavascriptInterface public void lookup(String cb, String address) { if (onHome) io.execute(() -> reply(cb, lookupNow(address))); }
        @JavascriptInterface public void pair(String cb, String json) { if (onHome) io.execute(() -> reply(cb, pairNow(json))); }
        @JavascriptInterface public void wake(String cb, String id) { if (onHome) io.execute(() -> reply(cb, wakeNow(id))); }
        @JavascriptInterface public void open(String id, String address) { if (onHome) ui.post(() -> openLaptop(id, address)); }
        @JavascriptInterface public void forget(String id) { if (onHome) edit(id, null); }
        @JavascriptInterface
        public void rename(String id, String name) {
            if (!onHome) return;
            JSONObject l = find(id);
            if (l == null) return;
            try { l.put("name", name == null ? "" : name.trim()); l.put("custom", true); } catch (JSONException ignored) { }
            edit(id, l);
        }
        @JavascriptInterface
        public void addAddress(String id, String address) {
            if (!onHome) return;
            JSONObject l = find(id);
            if (l == null || address == null || address.trim().isEmpty()) return;
            remember(l, address.trim());
            edit(id, l);
        }

        // The laptop's page too.
        @JavascriptInterface public void home() { ui.post(() -> goHome(null)); }
        @JavascriptInterface public void immersive(boolean on) { ui.post(() -> MainActivity.this.immersive(on)); }
        @JavascriptInterface public void haptic() { ui.post(() -> web.performHapticFeedback(HapticFeedbackConstants.CONTEXT_CLICK)); }
    }

    void reply(String cb, Object data) {
        String js = "window.__cb(" + JSONObject.quote(cb) + "," + (data == null ? "null" : data.toString()) + ")";
        ui.post(() -> { if (onHome) web.evaluateJavascript(js, null); });
    }

    // ---- saved laptops: [{ id, name, fp, port, token, addrs: [...], macs: [{ mac, kind }], bcast: [...] }]
    synchronized JSONArray saved() {
        try { return new JSONArray(prefs.getString("laptops", "[]")); } catch (JSONException e) { return new JSONArray(); }
    }

    synchronized JSONObject find(String id) {
        JSONArray a = saved();
        for (int i = 0; i < a.length(); i++) { JSONObject l = a.optJSONObject(i); if (l != null && l.optString("id").equals(id)) return l; }
        return null;
    }

    // Replaces (or with null removes) a saved laptop; a new one goes first.
    synchronized void edit(String id, JSONObject with) {
        JSONArray a = saved(), out = new JSONArray();
        boolean done = false;
        for (int i = 0; i < a.length(); i++) {
            JSONObject l = a.optJSONObject(i);
            if (l == null) continue;
            if (l.optString("id").equals(id)) { if (with != null && !done) { out.put(with); done = true; } }
            else out.put(l);
        }
        if (with != null && !done) {
            JSONArray first = new JSONArray();
            first.put(with);
            for (int i = 0; i < out.length(); i++) first.put(out.opt(i));
            out = first;
        }
        prefs.edit().putString("laptops", out.toString()).apply();
    }

    // The address that worked last goes first.
    static void remember(JSONObject l, String address) {
        JSONArray old = l.optJSONArray("addrs"), now = new JSONArray();
        now.put(address);
        if (old != null) for (int i = 0; i < old.length() && now.length() < 6; i++) if (!address.equals(old.optString(i))) now.put(old.optString(i));
        try { l.put("addrs", now); } catch (JSONException ignored) { }
    }

    void openLaptop(String id, String address) {
        JSONObject l = find(id);
        if (l == null) return;
        String addr = address != null && !address.isEmpty() ? address : l.optJSONArray("addrs") != null ? l.optJSONArray("addrs").optString(0) : null;
        if (addr == null) return;
        int port = l.optInt("port", 47860);
        pinHost = addr; pinPort = port; pinFp = l.optString("fp");
        onHome = false;
        try {
            web.loadUrl("https://" + addr + ":" + port + "/#t=" + URLEncoder.encode(l.optString("token"), "UTF-8"));
        } catch (Exception e) { goHome("Could not open the laptop: " + e.getMessage()); }
    }

    // ---- finding laptops on this network
    JSONArray discoverNow() {
        JSONArray found = new JSONArray();
        Set<String> seen = new HashSet<>();
        try (DatagramSocket s = new DatagramSocket()) {
            s.setBroadcast(true);
            s.setSoTimeout(250);
            byte[] q = "{\"q\":\"sunyx\"}".getBytes(StandardCharsets.UTF_8);
            List<InetAddress> targets = broadcasts();
            byte[] buf = new byte[4096];
            for (int round = 0; round < 3; round++) {
                for (InetAddress t : targets) { try { s.send(new DatagramPacket(q, q.length, t, DISCOVERY_PORT)); } catch (Exception ignored) { } }
                long until = System.currentTimeMillis() + 450;
                while (System.currentTimeMillis() < until) {
                    DatagramPacket p = new DatagramPacket(buf, buf.length);
                    try { s.receive(p); } catch (SocketTimeoutException e) { continue; }
                    try {
                        JSONObject o = new JSONObject(new String(p.getData(), 0, p.getLength(), StandardCharsets.UTF_8));
                        if (o.optInt("sunyx") != 1 || !seen.add(o.optString("id"))) continue;
                        String addr = p.getAddress().getHostAddress();
                        o.put("addr", addr);
                        found.put(o);
                        refresh(o, addr);
                    } catch (JSONException ignored) { }
                }
            }
        } catch (Exception e) { /* no network */ }
        return found;
    }

    // A saved laptop seen again: its address and wake details may have changed. Only with the same certificate.
    void refresh(JSONObject o, String addr) {
        JSONObject l = find(o.optString("id"));
        if (l == null || !l.optString("fp").equals(o.optString("fp"))) return;
        try {
            remember(l, addr);
            if (o.has("port")) l.put("port", o.optInt("port"));
            if (o.optJSONArray("macs") != null && o.optJSONArray("macs").length() > 0) l.put("macs", o.optJSONArray("macs"));
            if (o.optJSONArray("bcast") != null && o.optJSONArray("bcast").length() > 0) l.put("bcast", o.optJSONArray("bcast"));
            if (!l.has("custom")) l.put("name", o.optString("name", l.optString("name")));
        } catch (JSONException ignored) { }
        edit(l.optString("id"), l);
    }

    static List<InetAddress> broadcasts() {
        List<InetAddress> list = new ArrayList<>();
        try {
            for (NetworkInterface n : Collections.list(NetworkInterface.getNetworkInterfaces())) {
                if (!n.isUp() || n.isLoopback()) continue;
                for (InterfaceAddress a : n.getInterfaceAddresses()) {
                    if (a.getBroadcast() != null && a.getAddress() instanceof Inet4Address && !list.contains(a.getBroadcast())) list.add(a.getBroadcast());
                }
            }
        } catch (Exception ignored) { }
        try { list.add(InetAddress.getByName("255.255.255.255")); } catch (Exception ignored) { }
        return list;
    }

    // ---- talking to a laptop
    // Is it on? Tries its addresses, newest first, and moves the one that answers to the front.
    JSONObject probeNow(String id) {
        JSONObject r = new JSONObject(), l = find(id);
        try {
            r.put("id", id);
            r.put("online", false);
            if (l == null) return r;
            JSONArray addrs = l.optJSONArray("addrs");
            for (int i = 0; addrs != null && i < addrs.length(); i++) {
                String a = addrs.optString(i);
                try {
                    JSONObject hello = new JSONObject(get(a, l.optInt("port", 47860), "/api/hello", l.optString("fp"), null, 1800));
                    if (!id.equals(hello.optString("id"))) continue;
                    r.put("online", true);
                    r.put("addr", a);
                    if (i > 0) { remember(l, a); edit(id, l); }
                    return r;
                } catch (Exception ignored) { }
            }
        } catch (JSONException ignored) { }
        return r;
    }

    // A laptop typed in by address (host or host:port), for networks without broadcast (Tailscale, for example).
    // Its certificate is taken as it is now; pairing then needs the code the laptop shows.
    JSONObject lookupNow(String address) {
        JSONObject r = new JSONObject();
        try {
            String host = address.trim();
            int port = 47860;
            int colon = host.lastIndexOf(':');
            if (colon > 0 && host.indexOf(':') == colon) { port = Integer.parseInt(host.substring(colon + 1)); host = host.substring(0, colon); }
            String[] fp = new String[1];
            JSONObject hello = new JSONObject(get(host, port, "/api/hello", null, fp, 4000));
            if (hello.optInt("sunyx") != 1) throw new Exception("That is not a laptop running Sunyx Remote.");
            hello.put("addr", host);
            hello.put("port", port);
            hello.put("fp", fp[0]);
            hello.put("ok", true);
            return hello;
        } catch (Exception e) {
            try { r.put("ok", false); r.put("error", "Could not reach it: " + e.getMessage()); } catch (JSONException ignored) { }
            return r;
        }
    }

    // { addr, port, fp, code, name } -> saved, then { ok, id } or { ok: false, error }
    JSONObject pairNow(String json) {
        JSONObject r = new JSONObject();
        try {
            JSONObject a = new JSONObject(json);
            String addr = a.getString("addr"), fp = a.getString("fp");
            int port = a.optInt("port", 47860);
            JSONObject body = new JSONObject().put("code", a.optString("code")).put("name", a.optString("name"));
            HttpsURLConnection c = Pinned.open(addr, port, "/api/pair", fp, null, 6000);
            c.setRequestMethod("POST");
            c.setDoOutput(true);
            c.setRequestProperty("Content-Type", "application/json");
            try (OutputStream o = c.getOutputStream()) { o.write(body.toString().getBytes(StandardCharsets.UTF_8)); }
            int status = c.getResponseCode();
            JSONObject res = new JSONObject(read(status >= 400 ? c.getErrorStream() : c.getInputStream()));
            if (status != 200) return r.put("ok", false).put("error", res.optString("error", "Pairing failed"));
            JSONObject lap = res.getJSONObject("laptop");
            if (!fp.equals(lap.optString("fp"))) return r.put("ok", false).put("error", "The laptop's certificate changed while pairing.");
            JSONObject l = new JSONObject()
                    .put("id", lap.getString("id")).put("name", lap.optString("name", "Laptop")).put("fp", fp)
                    .put("port", lap.optInt("port", port)).put("token", res.getString("token")).put("device", res.optString("device"))
                    .put("macs", lap.optJSONArray("macs") == null ? new JSONArray() : lap.optJSONArray("macs"))
                    .put("bcast", lap.optJSONArray("bcast") == null ? new JSONArray() : lap.optJSONArray("bcast"))
                    .put("added", System.currentTimeMillis());
            JSONObject old = find(l.getString("id"));
            if (old != null && old.optJSONArray("addrs") != null) l.put("addrs", old.optJSONArray("addrs"));
            remember(l, addr);
            edit(l.getString("id"), l);
            return r.put("ok", true).put("id", l.getString("id"));
        } catch (Exception e) {
            try { r.put("ok", false).put("error", "Could not pair: " + e.getMessage()); } catch (JSONException ignored) { }
            return r;
        }
    }

    String get(String host, int port, String path, String fp, String[] seenFp, int timeout) throws Exception {
        HttpsURLConnection c = Pinned.open(host, port, path, fp, seenFp, timeout);
        int status = c.getResponseCode();
        if (status != 200) throw new Exception("HTTP " + status);
        return read(c.getInputStream());
    }

    static String read(InputStream in) throws Exception {
        if (in == null) return "{}";
        try (InputStream i = in) {
            ByteArrayOutputStream b = new ByteArrayOutputStream();
            byte[] buf = new byte[8192];
            int n;
            while ((n = i.read(buf)) > 0 && b.size() < 1 << 20) b.write(buf, 0, n);
            return b.toString("UTF-8");
        }
    }

    // ---- waking: the "magic packet" (six 0xFF, then the card's address 16 times) to every network the laptop was
    // seen on and to this one, on ports 9 and 7. Only a wired card can start a laptop that is shut down.
    JSONObject wakeNow(String id) {
        JSONObject r = new JSONObject(), l = find(id);
        try {
            if (l == null) return r.put("ok", false).put("error", "Unknown laptop");
            JSONArray macs = l.optJSONArray("macs");
            if (macs == null || macs.length() == 0) return r.put("ok", false).put("error", "This laptop has not told the app its network cards yet. Pair it again.");
            List<InetAddress> targets = broadcasts();
            JSONArray bc = l.optJSONArray("bcast");
            for (int i = 0; bc != null && i < bc.length(); i++) {
                try { InetAddress a = InetAddress.getByName(bc.optString(i)); if (!targets.contains(a)) targets.add(a); } catch (Exception ignored) { }
            }
            JSONArray addrs = l.optJSONArray("addrs");
            if (addrs != null && addrs.length() > 0) { try { targets.add(InetAddress.getByName(addrs.optString(0))); } catch (Exception ignored) { } }
            int sent = 0;
            try (DatagramSocket s = new DatagramSocket()) {
                s.setBroadcast(true);
                for (int round = 0; round < 3; round++) {
                    for (int m = 0; m < macs.length(); m++) {
                        byte[] p = magic(macs.optJSONObject(m) != null ? macs.optJSONObject(m).optString("mac") : macs.optString(m));
                        if (p == null) continue;
                        for (InetAddress t : targets) for (int port : new int[]{9, 7}) {
                            try { s.send(new DatagramPacket(p, p.length, t, port)); sent++; } catch (Exception ignored) { }
                        }
                    }
                    Thread.sleep(150);
                }
            }
            return r.put("ok", sent > 0).put("sent", sent).put("error", sent > 0 ? null : "Could not send on this network");
        } catch (Exception e) {
            try { r.put("ok", false).put("error", e.getMessage()); } catch (JSONException ignored) { }
            return r;
        }
    }

    static byte[] magic(String mac) {
        if (mac == null) return null;
        String hex = mac.replaceAll("[^0-9A-Fa-f]", "");
        if (hex.length() != 12) return null;
        byte[] m = new byte[6];
        for (int i = 0; i < 6; i++) m[i] = (byte) Integer.parseInt(hex.substring(i * 2, i * 2 + 2), 16);
        byte[] p = new byte[102];
        for (int i = 0; i < 6; i++) p[i] = (byte) 0xFF;
        for (int i = 0; i < 16; i++) System.arraycopy(m, 0, p, 6 + i * 6, 6);
        return p;
    }

    static String sha256(byte[] b) throws Exception {
        byte[] d = MessageDigest.getInstance("SHA-256").digest(b);
        StringBuilder s = new StringBuilder();
        for (byte x : d) s.append(String.format(Locale.ROOT, "%02x", x));
        return s.toString();
    }

    // HTTPS to a laptop: its own certificate, checked by fingerprint rather than by a certificate authority.
    static final class Pinned {
        static HttpsURLConnection open(String host, int port, String path, String fp, String[] seenFp, int timeout) throws Exception {
            HttpsURLConnection c = (HttpsURLConnection) new URL("https", host, port, path).openConnection();
            SSLContext ctx = SSLContext.getInstance("TLS");
            ctx.init(null, new TrustManager[]{new X509TrustManager() {
                @Override public void checkClientTrusted(X509Certificate[] chain, String auth) throws CertificateException { throw new CertificateException(); }
                @Override public void checkServerTrusted(X509Certificate[] chain, String auth) throws CertificateException {
                    if (chain == null || chain.length == 0) throw new CertificateException("no certificate");
                    String got;
                    try { got = sha256(chain[0].getEncoded()); } catch (Exception e) { throw new CertificateException(e); }
                    if (seenFp != null) seenFp[0] = got;
                    if (fp != null && !fp.equals(got)) throw new CertificateException("not the certificate this laptop paired with");
                }
                @Override public X509Certificate[] getAcceptedIssuers() { return new X509Certificate[0]; }
            }}, null);
            c.setSSLSocketFactory(ctx.getSocketFactory());
            c.setHostnameVerifier((h, session) -> true);   // the certificate itself was checked above
            c.setConnectTimeout(timeout);
            c.setReadTimeout(timeout + 2000);
            c.setUseCaches(false);
            return c;
        }
    }
}
