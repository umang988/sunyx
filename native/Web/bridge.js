// window.lh, as preload.js gives it to the page in the Electron app, carried over the WebView2
// message channel to Api.cs. Runs before the page's own scripts.
(() => {
  const wv = window.chrome && window.chrome.webview;
  if (!wv) return;
  let seq = 0;
  const waiting = new Map();
  const listeners = [];
  wv.addEventListener('message', (e) => {
    const m = e.data;
    if (!m) return;
    if (m.id != null) {
      const w = waiting.get(m.id);
      if (!w) return;
      waiting.delete(m.id);
      if (m.ok) w.resolve(m.data); else w.reject(new Error(m.error));
    } else if (m.ev) {
      // Notices the app sends by itself, e.g. 'vault.locked'.
      for (const [name, fn] of listeners) if (name === m.ev) { try { fn(m.data); } catch (err) { console.error(err); } }
    }
  });
  Object.defineProperty(window, 'lh', {
    value: Object.freeze({
      call: (name, args) => new Promise((resolve, reject) => {
        const id = ++seq;
        waiting.set(id, { resolve, reject });
        wv.postMessage({ id, name, args: args == null ? {} : args });
      }),
      on: (name, fn) => { listeners.push([name, fn]); },
    }),
  });
})();
