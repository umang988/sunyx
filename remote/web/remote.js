'use strict';
/* Sunyx Remote: the page a paired phone shows, served by the laptop over HTTPS (remote/Http.cs).
   Everything goes over one WebSocket (remote/Session.cs). In the Android app (phone/) the page opens with the
   phone's token in the address fragment (#t=...), and window.SunyxApp is there for going back and full screen.
   In a plain browser the page pairs itself with the code Sunyx shows. Text from the laptop goes in via
   textContent (h()), never innerHTML. */

// ------------------------------------------------------------------ helpers
const $ = (s, r = document) => r.querySelector(s);
// append() and replaceChildren() take lists and skip empty values here, as h() does (and as in Sunyx's app.js).
for (const method of ['append', 'prepend', 'replaceChildren']) {
  const native = Element.prototype[method];
  Element.prototype[method] = function (...kids) { return native.apply(this, kids.flat(Infinity).filter((k) => k != null && k !== false)); };
}
function h(tag, attrs, ...kids) {
  const e = document.createElement(tag);
  for (const [k, v] of Object.entries(attrs || {})) {
    if (v == null || v === false) continue;
    if (k.startsWith('on')) e.addEventListener(k.slice(2), v);
    else if (k === 'class') e.className = v;
    else if (k in e) e[k] = v;
    else e.setAttribute(k, v === true ? '' : v);
  }
  e.append(...kids.flat(Infinity).filter((x) => x != null && x !== false));
  return e;
}
const ICON = {
  back: '<path d="M15 5l-7 7 7 7"/>',
  sliders: '<path d="M4 7h10M18 7h2M4 17h2M10 17h10"/><circle cx="16" cy="7" r="2"/><circle cx="8" cy="17" r="2"/>',
  screen: '<rect x="3" y="4" width="18" height="12" rx="2"/><path d="M8 20h8M12 16v4"/>',
  keyboard: '<rect x="2.5" y="6" width="19" height="12" rx="2"/><path d="M6 10h.01M10 10h.01M14 10h.01M18 10h.01M7 14h10"/>',
  keys: '<path d="M9 6a3 3 0 1 0-3 3h12a3 3 0 1 0-3-3v12a3 3 0 1 0 3-3H6a3 3 0 1 0 3 3z"/>',
  touch: '<path d="M9 11V5.5a1.5 1.5 0 0 1 3 0V11m0-1.5a1.5 1.5 0 0 1 3 0V11m0-.5a1.5 1.5 0 0 1 3 0V15a6 6 0 0 1-6 6h-1a6 6 0 0 1-5-2.7L3.6 15a1.5 1.5 0 0 1 2.5-1.7L9 16"/>',
  pad: '<rect x="4" y="3" width="16" height="18" rx="3"/><path d="M4 15h16M12 15v6"/>',
  tune: '<circle cx="12" cy="12" r="3"/><path d="M12 2v3M12 19v3M2 12h3M19 12h3M4.9 4.9 7 7M17 17l2.1 2.1M19.1 4.9 17 7M7 17l-2.1 2.1"/>',
  close: '<path d="M6 6l12 12M18 6 6 18"/>',
  fit: '<path d="M4 9V4h5M20 9V4h-5M4 15v5h5M20 15v5h-5"/>',
  hide: '<path d="M9 6l6 6-6 6"/>',
  more: '<circle cx="5.5" cy="12" r="1.2"/><circle cx="12" cy="12" r="1.2"/><circle cx="18.5" cy="12" r="1.2"/>',
  lock: '<rect x="5" y="11" width="14" height="9" rx="2"/><path d="M8 11V8a4 4 0 0 1 8 0v3"/>',
  moon: '<path d="M20 14.5A8 8 0 1 1 9.5 4a6.5 6.5 0 0 0 10.5 10.5z"/>',
  screenoff: '<rect x="3" y="4" width="18" height="12" rx="2"/><path d="M8 20h8M12 16v4M9.5 7.5l5 5M14.5 7.5l-5 5"/>',
  power: '<path d="M12 3v9"/><path d="M6.3 7a8 8 0 1 0 11.4 0"/>',
  restart: '<path d="M20 12a8 8 0 1 1-2.3-5.6"/><path d="M20 4v4.5h-4.5"/>',
  hibernate: '<path d="M12 3v18M4.2 7.5l15.6 9M4.2 16.5l15.6-9"/>',
  signout: '<path d="M14 4h4a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2h-4"/><path d="M10 16l-4-4 4-4M6 12h10"/>',
  prev: '<path d="M18 6 9 12l9 6zM6 6v12"/>',
  play: '<path d="M6 5v14l7-7zM16 6v12M20 6v12"/>',
  next: '<path d="M6 6l9 6-9 6zM18 6v12"/>',
  voldown: '<path d="M4 9v6h4l5 4V5L8 9z"/><path d="M17 12h4"/>',
  mute: '<path d="M4 9v6h4l5 4V5L8 9z"/><path d="M17 9.5l4 5M21 9.5l-4 5"/>',
  volup: '<path d="M4 9v6h4l5 4V5L8 9z"/><path d="M17 12h4M19 10v4"/>',
};
const icon = (name) => { const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); s.setAttribute('viewBox', '0 0 24 24'); s.innerHTML = ICON[name]; return s; };
const app = window.SunyxApp || null;   // the Android app's bridge, when the page is shown there
const haptic = () => { try { if (app) app.haptic(); else if (navigator.vibrate) navigator.vibrate(12); } catch { /* no vibration */ } };
const pref = (k, def) => localStorage.getItem('sunyx.remote.' + k) ?? def;
const setPref = (k, v) => localStorage.setItem('sunyx.remote.' + k, v);

function toast(msg, err) {
  const t = h('div', { class: 'toast' + (err ? ' err' : '') }, msg);
  $('#toasts').append(t);
  setTimeout(() => t.remove(), err ? 6000 : 3000);
}

// A question in a dialog at the bottom of the screen; resolves true when confirmed.
function ask(title, text, ok, danger) {
  return new Promise((resolve) => {
    const done = (v) => { veil.remove(); resolve(v); };
    const veil = h('div', { class: 'veil', onclick: (e) => { if (e.target === veil) done(false); } },
      h('div', { class: 'dialog', role: 'dialog', 'aria-modal': 'true' }, h('h2', {}, title), h('p', {}, text),
        h('div', { class: 'btns' }, h('button', { class: 'btn', onclick: () => done(false) }, 'Cancel'),
          h('button', { class: 'btn ' + (danger ? 'danger' : 'primary'), onclick: () => done(true) }, ok))));
    document.body.append(veil);
  });
}

// ------------------------------------------------------------------ the phone's token
const TOKEN = 'sunyx.remote.token';
(function takeToken() {
  const m = /(?:^#|&)t=([^&]+)/.exec(location.hash);
  if (!m) return;
  const t = decodeURIComponent(m[1]);
  sessionStorage.setItem(TOKEN, t);
  if (!app) localStorage.setItem(TOKEN, t);
  history.replaceState(null, '', location.pathname);
})();
const token = () => sessionStorage.getItem(TOKEN) || (app ? null : localStorage.getItem(TOKEN));
const dropToken = () => { sessionStorage.removeItem(TOKEN); localStorage.removeItem(TOKEN); };

// ------------------------------------------------------------------ connection
const conn = { ws: null, seq: 0, waiting: new Map(), hello: null, tries: 0, meta: null, denied: false, onFrame: null, onLive: null };

function connect() {
  const ws = new WebSocket(`wss://${location.host}/ws`);
  conn.ws = ws;
  ws.binaryType = 'blob';
  ws.onopen = () => ws.send(JSON.stringify({ t: 'auth', token: token() }));
  ws.onmessage = (e) => {
    if (typeof e.data !== 'string') {
      const meta = conn.meta; conn.meta = null;
      if (meta && conn.onFrame) conn.onFrame(meta, e.data); else send({ t: 'ack' });
      return;
    }
    let m;
    try { m = JSON.parse(e.data); } catch { return; }
    if (m.t === 'hello') { conn.hello = m; conn.tries = 0; main(); if (conn.onLive) conn.onLive(true); }
    else if (m.t === 'reply') {
      const w = conn.waiting.get(m.id);
      if (w) { conn.waiting.delete(m.id); if (m.ok) w.resolve(m.data); else w.reject(new Error(m.error)); }
    } else if (m.t === 'f') conn.meta = m;
    else if (m.t === 'denied') { conn.denied = true; dropToken(); pairPage(m.error); }
  };
  ws.onclose = () => {
    for (const w of conn.waiting.values()) w.reject(new Error('The connection to the laptop was lost'));
    conn.waiting.clear();
    if (conn.onLive) conn.onLive(false);
    if (conn.denied || conn.ws !== ws) return;
    if (!conn.hello) splash(conn.tries > 1 ? 'Cannot reach the laptop. Trying again…' : 'Connecting…');
    setTimeout(connect, Math.min(10000, 700 * 2 ** conn.tries++));
  };
}
const send = (o) => { if (conn.ws && conn.ws.readyState === 1) conn.ws.send(JSON.stringify(o)); };
function call(name, args = {}) {
  return new Promise((resolve, reject) => {
    if (!conn.ws || conn.ws.readyState !== 1) { reject(new Error('Not connected to the laptop')); return; }
    const id = ++conn.seq;
    conn.waiting.set(id, { resolve, reject });
    send({ t: 'call', id, name, args });
    setTimeout(() => { if (conn.waiting.delete(id)) reject(new Error('The laptop did not answer')); }, 15000);
  });
}
async function act(name, args, okMsg) {
  try { await call(name, args); if (okMsg) toast(conn.hello?.test ? okMsg + ' (test copy: not really done)' : okMsg); return true; }
  catch (e) { toast(e.message, true); return false; }
}

function splash(text) {
  if (ui.built) return;
  $('#app').replaceChildren(h('div', { class: 'splash' }, h('span', { class: 'logo' }), h('span', { class: 'spin' }), text ? h('div', { class: 'foot' }, text) : null,
    app ? h('button', { class: 'btn', style: 'padding:8px 18px;min-height:0', onclick: () => app.home() }, 'Back to laptops') : null));
}

// ------------------------------------------------------------------ the main page
const ui = { built: false, view: null };

function deskText(s) {
  if (!s) return '';
  if (s.desk === 'Test') return 'Test copy';
  if (s.desk === 'Winlogon') return s.user ? 'Locked' : 'At the sign-in screen';
  if (s.desk === 'Screen-saver') return 'Screen saver';
  return s.user ? `Signed in as ${s.user.split('\\').pop()}` : 'Connected';
}

function main() {
  if (ui.built) { ui.resume(); return; }
  ui.built = true;
  const status = h('small', {}, 'Connected');
  const dot = h('span', { class: 'dot on', title: 'Connected' });
  const top = h('header', { class: 'top' },
    app ? h('button', { class: 'icon', 'aria-label': 'Back to laptops', onclick: () => app.home() }, icon('back')) : h('span', { class: 'logo', style: 'width:34px;height:34px' }),
    h('div', { class: 'who' }, h('b', {}, conn.hello.name), status), dot);
  const view = h('main');
  const tabBtn = (id, label, ic) => h('button', { 'data-v': id, onclick: () => show(id) }, icon(ic), label);
  const tabs = h('nav', { class: 'tabs' }, tabBtn('controls', 'Controls', 'sliders'), tabBtn('screen', 'Screen', 'screen'));
  $('#app').replaceChildren(top, view, tabs);

  const controls = Controls((s) => { status.textContent = deskText(s); });
  const screen = Screen(() => show('controls'));
  window.onKeyboard = (px) => screen.keyboard(px);   // from the app
  function show(id) {
    if (ui.view === id) return;
    ui.view = id;
    setPref('view', id);
    tabs.querySelectorAll('button').forEach((b) => b.classList.toggle('on', b.dataset.v === id));
    controls.stop(); screen.stop();
    const full = id === 'screen';
    top.hidden = full; tabs.hidden = full;
    document.body.classList.toggle('full', full);
    try { if (app) app.immersive(full); } catch { /* older app */ }
    if (!app) sideways(full);
    view.replaceChildren(full ? screen.el : controls.el);
    (full ? screen : controls).start();
  }
  // In a phone's browser the screen turns sideways only in full screen, and full screen needs a tap: the Screen tab is one.
  function sideways(on) {
    try {
      if (on && !document.fullscreenElement && document.documentElement.requestFullscreen)
        document.documentElement.requestFullscreen({ navigationUI: 'hide' }).then(() => window.screen.orientation?.lock?.('landscape')).catch(() => {});
      else if (!on && document.fullscreenElement) { window.screen.orientation?.unlock?.(); document.exitFullscreen().catch(() => {}); }
    } catch { /* not offered by this browser */ }
  }
  conn.onLive = (on) => {
    dot.className = 'dot ' + (on ? 'on' : 'off');
    dot.title = on ? 'Connected' : 'Reconnecting';
    if (!on) status.textContent = 'Reconnecting…';
  };
  ui.resume = () => { const v = ui.view; ui.view = null; show(v || 'controls'); };
  document.addEventListener('visibilitychange', () => {
    if (document.hidden) { controls.stop(); screen.stop(); }
    else if (ui.view) ui.resume();
  });
  show(pref('view', 'controls') === 'screen' ? 'screen' : 'controls');
}

// ------------------------------------------------------------------ controls
function seg(options, onPick) {
  const el = h('div', { class: 'seg', role: 'radiogroup' });
  let cur = null;
  const draw = () => el.replaceChildren(...options.map(([v, label]) => h('button', {
    class: v === cur ? 'on' : '', role: 'radio', 'aria-checked': String(v === cur),
    onclick: async () => {
      if (v === cur) return;
      const was = cur; cur = v; draw(); el.classList.add('busy'); haptic();
      if (await onPick(v) === false) { cur = was; draw(); }
      el.classList.remove('busy');
    },
  }, label)));
  draw();
  el.set = (v) => { if (!el.classList.contains('busy') && v !== cur) { cur = v; draw(); } };
  return el;
}

function tile(label, color) {
  const v = h('div', { class: 'v' }, '–'), s = h('div', { class: 's' }, ' '), k2 = h('span');
  const bar = h('i', { style: `background:${color}` });
  const el = h('div', { class: 'tile' }, h('div', { class: 'k' }, h('span', {}, label), k2), v, s, h('div', { class: 'bar' }, bar));
  return {
    el,
    set(value, unit, sub, frac, right) {
      v.replaceChildren(value, unit ? h('small', {}, unit) : null);
      s.textContent = sub || ' ';
      k2.textContent = right || '';
      bar.style.width = frac == null ? '0' : `${Math.round(Math.max(0, Math.min(1, frac)) * 100)}%`;
    },
  };
}

function Controls(onDesk) {
  const t = { cpu: tile('Processor', 'var(--c-cpu)'), gpu: tile('Graphics', 'var(--c-gpu)'), ram: tile('Memory', 'var(--c-ram)'), bat: tile('Battery', 'var(--c-bat)') };
  const fan = seg([[1, 'Quiet'], [2, 'Balanced'], [3, 'Performance']], (v) => act('fanMode', { mode: v }));
  const pm = seg([['efficiency', 'Efficiency'], ['balanced', 'Balanced'], ['performance', 'Performance']], (v) => act('powerMode', { mode: v }));
  const out = h('output', {}, '–');
  let brightBusy = false;
  const bright = h('input', {
    type: 'range', min: 0, max: 100, step: 5, 'aria-label': 'Screen brightness',
    oninput: () => { brightBusy = true; out.textContent = `${bright.value}%`; },
    onchange: async () => { await act('brightness', { level: Number(bright.value) }); brightBusy = false; },
  });
  const mbtn = (ic, key, label) => h('button', { class: 'btn', 'aria-label': label, onclick: () => { haptic(); act('media', { key }); } }, icon(ic));
  const pbtn = (ic, label, action, ask_) => h('button', {
    class: 'btn' + (ask_ ? ' danger' : ''),
    onclick: async () => {
      haptic();
      if (ask_ && !await ask(ask_[0], ask_[1], label, true)) return;
      if (await act('power', { action, sure: !!ask_ }, ask_ ? ask_[2] : `${label}: done`) && action === 'shutdown')
        toast(app ? 'To start it again, use Wake in the laptop list.' : 'To start it again, use Wake in the Sunyx Remote app.');
    },
  }, icon(ic), label);
  const warnOff = 'Every app on the laptop is closed. Unsaved work in them may be lost.';
  const note = conn.hello.test ? h('div', { class: 'note' }, 'This is a test copy of Sunyx Remote: it shows a test screen, and nothing you press here changes the laptop.') : null;
  const fanCard = h('div', { class: 'card' }, h('h3', {}, 'Thermal mode', h('span', {}, 'Fn+Q')), fan);
  const el = h('div', { class: 'page' }, note,
    h('div', { class: 'tiles' }, t.cpu.el, t.gpu.el, t.ram.el, t.bat.el),
    fanCard,
    h('div', { class: 'card' }, h('h3', {}, 'Windows power mode'), pm),
    h('div', { class: 'card' }, h('h3', {}, 'Screen brightness'), h('div', { class: 'range' }, bright, out)),
    h('div', { class: 'card' }, h('h3', {}, 'Media and volume'),
      h('div', { class: 'btns six' }, mbtn('prev', 'MediaPrev', 'Previous'), mbtn('play', 'MediaPlay', 'Play or pause'), mbtn('next', 'MediaNext', 'Next'),
        mbtn('voldown', 'VolumeDown', 'Volume down'), mbtn('mute', 'VolumeMute', 'Mute'), mbtn('volup', 'VolumeUp', 'Volume up'))),
    h('div', { class: 'card' }, h('h3', {}, 'Laptop'),
      h('div', { class: 'btns' }, pbtn('lock', 'Lock', 'lock'), pbtn('screenoff', 'Screen off', 'screenoff'), pbtn('moon', 'Sleep', 'sleep'),
        pbtn('hibernate', 'Hibernate', 'hibernate', ['Hibernate the laptop?', 'It saves everything and turns off. Waking it from the phone needs a wired connection.', 'Hibernating']),
        pbtn('restart', 'Restart', 'restart', ['Restart the laptop?', warnOff, 'Restarting']),
        pbtn('power', 'Shut down', 'shutdown', ['Shut down the laptop?', warnOff, 'Shutting down']))),
    h('div', { class: 'btns', style: 'grid-template-columns:1fr' },
      pbtn('signout', 'Sign out', 'signout', ['Sign out of Windows?', warnOff, 'Signing out'])),
    h('div', { class: 'foot' }, `Sunyx Remote ${conn.hello.version}`));

  const gb = (b) => `${(b / 1073741824).toFixed(1)}`;
  async function stats() {
    const s = await call('stats');
    onDesk(s);
    const cpuSub = [s.cpuTemp ? `${s.cpuTemp}°C` : null, s.fans && s.fans.length ? `fans ${s.fans.join(' / ')} rpm` : null].filter(Boolean).join(' · ');
    t.cpu.set(s.cpu != null ? Math.round(s.cpu * 100) : '–', '%', cpuSub, s.cpu);
    if (s.gpu) t.gpu.set(s.gpu.util ?? '–', '%', [s.gpu.temp ?? s.gpuTemp ? `${s.gpu.temp ?? s.gpuTemp}°C` : null, s.gpu.power != null ? `${s.gpu.power} W` : null].filter(Boolean).join(' · ') || s.gpu.name, s.gpu.util != null ? s.gpu.util / 100 : null);
    else t.gpu.set(s.gpuTemp ? s.gpuTemp : '–', s.gpuTemp ? '°C' : '', 'Resting or not readable', null);
    if (s.memTotal) { const used = s.memTotal - s.memFree; t.ram.set(gb(used), 'GB', `of ${gb(s.memTotal)} GB`, used / s.memTotal); }
    const b = s.battery;
    if (b) {
      const sub = b.ac ? (b.charge > 0 ? `Charging · ${(b.charge / 1000).toFixed(0)} W` : 'Plugged in') : b.discharge > 0 ? `On battery · ${(b.discharge / 1000).toFixed(0)} W` : 'On battery';
      t.bat.set(b.pct ?? '–', '%', sub, b.pct != null ? b.pct / 100 : null);
    } else t.bat.set('–', '', 'No battery reading', null);
    if (s.fanMode != null) fan.set(s.fanMode);
    fanCard.hidden = s.fanMode == null && s.cpuTemp == null;
  }
  async function state() {
    const s = await call('state');
    if (s.fanMode != null) fan.set(s.fanMode);
    if (s.powerMode) pm.set(s.onBattery ? s.powerMode.dc : s.powerMode.ac);
    if (s.brightness != null && !brightBusy) { bright.value = s.brightness; out.textContent = `${s.brightness}%`; }
  }
  let timer = null, n = 0;
  const tick = () => { stats().catch(() => {}); if (n++ % 4 === 0) state().catch(() => {}); };
  return {
    el,
    start() { if (timer) return; n = 0; tick(); timer = setInterval(tick, 2500); },
    stop() { clearInterval(timer); timer = null; },
  };
}

// ------------------------------------------------------------------ screen
// Touch mode: tap clicks where you tap, hold then let go right-clicks, hold then move drags, one finger moves
// the view when zoomed in (and drags otherwise), two fingers scroll, pinch zooms, a two-finger tap right-clicks.
// Trackpad mode: the phone is a touchpad for the laptop's pointer (tap clicks, tap then hold-and-move drags).
function Screen(onClose) {
  const canvas = h('canvas', { width: 16, height: 10 });
  const ctx = canvas.getContext('2d', { alpha: false });
  const wait = h('div', { class: 'wait' }, h('span', { class: 'spin' }), h('div', {}, 'Waiting for the screen…'));
  const badge = h('div', { class: 'badge' });
  const kb = h('textarea', { class: 'kb', autocapitalize: 'off', autocomplete: 'off', spellcheck: false, 'aria-label': 'Type on the laptop', enterKeyHint: 'enter' });
  kb.setAttribute('autocorrect', 'off');
  const st = { fw: 0, fh: 0, sw: 0, sh: 0, z: 1, px: 0, py: 0, cx: -1, cy: -1, mode: pref('mode', 'touch'), q: pref('q', 'balanced'), mon: 0, on: false, got: false };
  const mods = new Set();
  // How much of the view the phone keyboard covers (the app reports it). It covers the picture without changing it.
  let kbH = 0;
  const tall = matchMedia('(orientation: landscape) and (min-height: 350px)');   // the toolbar stands at the side (remote.css)

  // ---- toolbar
  // pointerdown is cancelled so a press here does not take the focus from the typing box (the phone keyboard stays up)
  const tb = (ic, label, fn) => h('button', { class: 'icon', 'aria-label': label, title: label, onpointerdown: (e) => e.preventDefault(), onclick: (e) => { e.stopPropagation(); haptic(); fn(); } }, icon(ic));
  const modeBtn = tb(st.mode === 'pad' ? 'pad' : 'touch', 'Touch or trackpad', () => {
    st.mode = st.mode === 'touch' ? 'pad' : 'touch'; setPref('mode', st.mode);
    modeBtn.replaceChildren(icon(st.mode === 'pad' ? 'pad' : 'touch'));
    toast(st.mode === 'pad' ? 'Trackpad mode' : 'Touch mode');
  });
  const kbBtn = tb('keyboard', 'Keyboard', () => { if (document.activeElement === kb) kb.blur(); else { resetKb(); kb.focus(); } });
  const keysBtn = tb('keys', 'Special keys', () => { keysWanted = !keysWanted; drawBar(); });
  const menuBtn = tb('tune', 'Quality and display', () => { menu.hidden = !menu.hidden; if (!menu.hidden) drawMenu(); });
  // The toggle at the screen's edge hides the toolbar and the special keys together, leaving only itself.
  let barOpen = pref('bar', 'open') !== 'closed', keysWanted = false;
  const grip = tb('hide', 'Show or hide the toolbar', () => { barOpen = !barOpen; setPref('bar', barOpen ? 'open' : 'closed'); drawBar(); });
  grip.classList.add('grip');
  const tools = h('div', { class: 'tools' }, tb('close', 'Back to controls', () => onClose()), modeBtn, kbBtn, keysBtn, menuBtn, tb('fit', 'Fit to screen', () => { st.z = 1; st.px = st.py = 0; layout(); }), grip);
  function drawBar() {
    tools.classList.toggle('closed', !barOpen);
    grip.replaceChildren(icon(barOpen ? 'hide' : 'more'));
    grip.setAttribute('aria-expanded', String(barOpen));
    sheet.hidden = !(barOpen && keysWanted);
    keysBtn.classList.toggle('on', keysWanted);
    if (!barOpen) menu.hidden = true;
    layout();
  }
  let dimTimer = null;
  const wake = () => { tools.classList.remove('dim'); clearTimeout(dimTimer); dimTimer = setTimeout(() => tools.classList.add('dim'), 3500); };

  // ---- quality and display menu
  const menu = h('div', { class: 'menu', hidden: true, onclick: (e) => e.stopPropagation() });
  function drawMenu() {
    const q = seg([['fast', 'Fast'], ['balanced', 'Balanced'], ['sharp', 'Sharp']], (v) => { st.q = v; setPref('q', v); stream(true); return true; });
    q.set(st.q);
    const mons = conn.hello.monitors || [];
    const m = mons.length > 1 ? seg(mons.map((x, i) => [i, `${i + 1}: ${x.w}×${x.h}`]), (v) => { st.mon = v; st.got = false; stream(true); return true; }) : null;
    if (m) m.set(st.mon);
    menu.replaceChildren(h('h4', {}, 'Picture'), q, m ? h('h4', {}, 'Display') : null, m,
      h('h4', {}, 'Fast uses less data; Sharp is clearest on a quick Wi-Fi.'));
  }

  // ---- special keys
  const K = (label, fn, cls) => h('button', { class: 'key' + (cls ? ' ' + cls : ''), onpointerdown: (e) => e.preventDefault(), onclick: (e) => { e.stopPropagation(); haptic(); fn(e.currentTarget); } }, label);
  const key = (k, m) => send({ t: 'key', k, mods: [...new Set([...(m || []), ...mods])] });
  const stick = (name, label) => K(label, (b) => { if (mods.has(name)) mods.delete(name); else mods.add(name); b.classList.toggle('on', mods.has(name)); });
  const clearMods = () => { mods.clear(); sheet.querySelectorAll('.key.on').forEach((b) => b.classList.remove('on')); };
  const press = (k, m) => () => { key(k, m); clearMods(); };
  const sheet = h('div', { class: 'sheet', hidden: true, onclick: (e) => e.stopPropagation() },
    h('div', { class: 'row' }, K('Esc', press('Escape')), K('Tab', press('Tab')), stick('ctrl', 'Ctrl'), stick('alt', 'Alt'), stick('shift', 'Shift'), stick('win', 'Win'),
      K('Del', press('Delete')), K('⌫', press('Backspace')), K('Enter', press('Enter'))),
    h('div', { class: 'row' }, K('←', press('Left')), K('↑', press('Up')), K('↓', press('Down')), K('→', press('Right')),
      K('Home', press('Home')), K('End', press('End')), K('PgUp', press('PageUp')), K('PgDn', press('PageDown'))),
    h('div', { class: 'row' }, K('Start', press('Win')), K('Alt+Tab', press('Tab', ['alt'])), K('Desktop', press('D', ['win'])), K('Copy', press('C', ['ctrl'])),
      K('Paste', press('V', ['ctrl'])), K('Undo', press('Z', ['ctrl'])), K('Select all', press('A', ['ctrl'])), K('Task Manager', press('Escape', ['ctrl', 'shift'])),
      K('Close app', press('F4', ['alt']))),
    h('div', { class: 'row' }, ...Array.from({ length: 12 }, (_, i) => K(`F${i + 1}`, press(`F${i + 1}`)))));

  // ---- typing: the hidden box keeps some text; what changes in it is sent (so word suggestions work too)
  const BASE = '⁣⁣⁣⁣';
  let kbPrev = BASE, composing = false;
  function resetKb() { kb.value = BASE; kbPrev = BASE; try { kb.setSelectionRange(BASE.length, BASE.length); } catch { /* not focused */ } }
  kb.addEventListener('compositionstart', () => { composing = true; });
  kb.addEventListener('compositionend', () => { composing = false; });
  kb.addEventListener('input', () => {
    const cur = kb.value;
    let p = 0;
    while (p < cur.length && p < kbPrev.length && cur[p] === kbPrev[p]) p++;
    const removed = kbPrev.length - p, added = cur.slice(p).replace(/⁣/g, '');
    for (let i = 0; i < Math.min(removed, 50); i++) send({ t: 'key', k: 'Backspace' });
    if (added) {
      if (mods.size && added.length === 1 && /[a-z0-9]/i.test(added)) { key(added.toUpperCase()); clearMods(); }
      else send({ t: 'text', s: added });
    }
    kbPrev = cur;
    if (!composing && (cur.length < 2 || cur.length > 60 || /\n/.test(cur))) resetKb();
  });
  kb.addEventListener('keydown', (e) => {
    // A hardware keyboard, or keys the soft keyboard reports itself
    const map = { Enter: 'Enter', Backspace: 'Backspace', Tab: 'Tab', Escape: 'Escape', ArrowLeft: 'Left', ArrowRight: 'Right', ArrowUp: 'Up', ArrowDown: 'Down', Delete: 'Delete' };
    if (e.key === 'Backspace' && kb.value.length > 1) return;   // the input event sends it
    if (map[e.key] && e.key !== 'Backspace' && e.key !== 'Enter') { e.preventDefault(); key(map[e.key]); }
    else if (e.key === 'Backspace') { e.preventDefault(); key('Backspace'); resetKb(); }
  });

  // ---- drawing frames
  const stage = h('div', { class: 'screen' }, canvas, wait, badge, tools, menu, sheet, kb);
  conn.onFrame = (meta, blob) => {
    createImageBitmap(blob).then((bmp) => {
      if (canvas.width !== bmp.width || canvas.height !== bmp.height) { canvas.width = bmp.width; canvas.height = bmp.height; }
      ctx.drawImage(bmp, 0, 0);
      bmp.close();
      send({ t: 'ack' });
      const resized = meta.sw !== st.sw || meta.sh !== st.sh;
      st.fw = meta.w; st.fh = meta.h; st.sw = meta.sw; st.sh = meta.sh; st.cx = meta.cx; st.cy = meta.cy;
      badge.textContent = meta.desk === 'Winlogon' ? 'Sign-in or lock screen' : meta.desk === 'Test' ? 'Test screen' : '';
      if (!st.got || resized) { st.got = true; wait.hidden = true; layout(); }
      else if (st.mode === 'pad' && (st.z > 1 || kbH)) follow();
    }).catch(() => send({ t: 'ack' }));
  };

  // ---- where the picture sits: fitted, then zoomed and moved
  let base = { w: 1, h: 1 }, box = { w: 1, h: 1, l: 0, t: 0 };
  function layout() {
    const r = stage.getBoundingClientRect();
    // In landscape the toolbar stands at the right edge: the picture goes beside it, not under it. The space stays
    // kept while the keyboard is up and the toolbar is a row, so the picture does not move.
    const side = barOpen && tall.matches ? grip.offsetWidth + 26 : 0;
    box = { w: r.width - side, h: r.height - (sheet.hidden ? 0 : sheet.offsetHeight), l: r.left, t: r.top };
    if (!st.fw) return;
    const a = st.fw / st.fh;
    base = box.w / box.h > a ? { w: box.h * a, h: box.h } : { w: box.w, h: box.w / a };
    clamp();
    const w = base.w * st.z, hgt = base.h * st.z;
    Object.assign(canvas.style, { width: `${w}px`, height: `${hgt}px`, left: `${(box.w - w) / 2 + st.px}px`, top: `${(box.h - hgt) / 2 + st.py}px` });
  }
  function clamp() {
    st.z = Math.max(1, Math.min(6, st.z));
    const mx = Math.max(0, (base.w * st.z - box.w) / 2), my = Math.max(0, (base.h * st.z - box.h) / 2);
    // With the keyboard up the picture may also slide up far enough to show its bottom edge above the keyboard.
    const low = Math.min(-my, (box.h - base.h * st.z) / 2 - kbH);
    st.px = Math.max(-mx, Math.min(mx, st.px)); st.py = Math.max(low, Math.min(my, st.py));
  }
  // A point on the phone's screen as 0..1 across the laptop's display.
  function toScreen(x, y) {
    const w = base.w * st.z, hgt = base.h * st.z;
    const l = box.l + (box.w - w) / 2 + st.px, t = box.t + (box.h - hgt) / 2 + st.py;
    return { x: Math.max(0, Math.min(1, (x - l) / w)), y: Math.max(0, Math.min(1, (y - t) / hgt)) };
  }
  // Trackpad mode, zoomed in or with the keyboard up: keep the pointer in view.
  function follow() {
    if (st.cx < 0) return;
    const w = base.w * st.z, hgt = base.h * st.z, bottom = box.h - kbH;
    const px = (box.w - w) / 2 + st.px + st.cx * w, py = (box.h - hgt) / 2 + st.py + st.cy * hgt, m = 50;
    let moved = false;
    if (px < m) { st.px += m - px; moved = true; } else if (px > box.w - m) { st.px -= px - (box.w - m); moved = true; }
    if (py < m) { st.py += m - py; moved = true; } else if (py > bottom - m) { st.py -= py - (bottom - m); moved = true; }
    if (moved) layout();
  }
  // The keyboard came up: the picture stays as it is, unless the laptop's pointer (where you clicked to type) would
  // be under the keyboard; then it slides up just enough to show it. It slides back when the keyboard goes.
  function keyboard(h) {
    const was = kbH;
    kbH = Math.max(0, Math.round(Number(h)) || 0);
    document.documentElement.style.setProperty('--kb', `${kbH}px`);
    stage.classList.toggle('kbup', kbH > 0);
    layout();
    if (kbH > was && st.cy >= 0 && st.fw) {
      const hgt = base.h * st.z, py = (box.h - hgt) / 2 + st.py + st.cy * hgt, bottom = box.h - kbH - 40;
      if (py > bottom) { st.py -= py - bottom; layout(); }
    }
  }

  // ---- gestures
  const pts = new Map();
  let g = null, pendingClick = null, lastTapUp = 0, wheelAcc = 0, moveQ = null;
  const flushMove = () => {   // pointer moves go out at most once a frame
    if (!moveQ) return;
    const q = moveQ; moveQ = null;
    if (q.rel) send({ t: 'rel', dx: Math.round(q.dx), dy: Math.round(q.dy) });
    else send({ t: 'mm', x: q.x, y: q.y });
  };
  const queueAbs = (p) => { if (!moveQ) requestAnimationFrame(flushMove); moveQ = { x: p.x, y: p.y }; };
  const queueRel = (dx, dy) => {
    if (!moveQ) { requestAnimationFrame(flushMove); moveQ = { rel: true, dx: 0, dy: 0 }; }
    if (!moveQ.rel) { flushMove(); requestAnimationFrame(flushMove); moveQ = { rel: true, dx: 0, dy: 0 }; }
    moveQ.dx += dx; moveQ.dy += dy;
  };
  const two = () => { const [a, b] = [...pts.values()]; return { d: Math.hypot(a.x - b.x, a.y - b.y), x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 }; };
  // laptop pixels per phone pixel at the current zoom
  const scale = () => (st.sw && base.w ? st.sw / (base.w * st.z) : 1);

  stage.addEventListener('pointerdown', (e) => {
    if (e.target.closest('.tools,.menu,.sheet')) return;
    e.preventDefault();   // keeps the phone keyboard up while tapping on the picture
    stage.setPointerCapture(e.pointerId);
    wake(); menu.hidden = true;
    pts.set(e.pointerId, { x: e.clientX, y: e.clientY });
    if (pts.size === 1) {
      const armed = st.mode === 'pad' && pendingClick && e.timeStamp - lastTapUp < 260;
      if (armed) { clearTimeout(pendingClick); pendingClick = null; }
      g = { n: 1, x0: e.clientX, y0: e.clientY, lx: e.clientX, ly: e.clientY, lt: e.timeStamp, t0: e.timeStamp, kind: null, held: false, armed };
      g.timer = setTimeout(() => { if (g && g.n === 1 && !g.kind) { g.held = true; haptic(); } }, 480);
    } else if (pts.size === 2) {
      if (g) { clearTimeout(g.timer); if (g.kind === 'drag') send({ t: 'mu', b: 0 }); }
      const t2 = two();
      g = { n: 2, d0: t2.d, x0: t2.x, y0: t2.y, lx: t2.x, ly: t2.y, z0: st.z, px0: st.px, py0: st.py, t0: e.timeStamp, kind: null };
      wheelAcc = 0;
    }
  });
  stage.addEventListener('pointermove', (e) => {
    const p = pts.get(e.pointerId);
    if (!p || !g) return;
    p.x = e.clientX; p.y = e.clientY;
    if (g.n === 1 && pts.size === 1) {
      const dx = e.clientX - g.lx, dy = e.clientY - g.ly;
      if (!g.kind && Math.hypot(e.clientX - g.x0, e.clientY - g.y0) > 9) {
        clearTimeout(g.timer);
        if (st.mode === 'pad') g.kind = g.armed ? 'paddrag' : 'pad';
        else g.kind = g.held || st.z <= 1.01 ? 'drag' : 'pan';
        if (g.kind === 'drag') { send({ t: 'mm', ...toScreen(g.x0, g.y0) }); send({ t: 'md', b: 0 }); }
        if (g.kind === 'paddrag') send({ t: 'md', b: 0 });
      }
      if (g.kind === 'drag') queueAbs(toScreen(e.clientX, e.clientY));
      else if (g.kind === 'pan') { st.px += dx; st.py += dy; layout(); }
      else if (g.kind === 'pad' || g.kind === 'paddrag') {
        const dt = Math.max(1, e.timeStamp - g.lt), v = Math.hypot(dx, dy) / dt;   // px per ms
        const f = scale() * 1.4 * (1 + Math.min(2.2, v * 1.1));
        queueRel(dx * f, dy * f);
      }
      g.lx = e.clientX; g.ly = e.clientY; g.lt = e.timeStamp;
    } else if (g.n === 2 && pts.size === 2) {
      const t2 = two();
      if (!g.kind && (Math.abs(t2.d - g.d0) > 24 || Math.hypot(t2.x - g.x0, t2.y - g.y0) > 14))
        g.kind = Math.abs(t2.d - g.d0) > Math.hypot(t2.x - g.x0, t2.y - g.y0) ? 'pinch' : 'scroll';
      if (g.kind === 'pinch') {
        // keep the point that was under the fingers under them while zooming
        const w0 = base.w * g.z0, h0 = base.h * g.z0;
        const cx = (g.x0 - box.l - ((box.w - w0) / 2 + g.px0)) / w0, cy = (g.y0 - box.t - ((box.h - h0) / 2 + g.py0)) / h0;
        st.z = Math.max(1, Math.min(6, g.z0 * t2.d / g.d0));
        const w = base.w * st.z, hgt = base.h * st.z;
        st.px = t2.x - box.l - cx * w - (box.w - w) / 2;
        st.py = t2.y - box.t - cy * hgt - (box.h - hgt) / 2;
        layout();
      } else if (g.kind === 'scroll') {
        wheelAcc += (t2.y - g.ly) * 3;
        if (Math.abs(wheelAcc) >= 40) { send({ t: 'wheel', dy: Math.round(wheelAcc) }); wheelAcc = 0; }
      }
      g.lx = t2.x; g.ly = t2.y;
    }
  });
  const end = (e) => {
    if (!pts.has(e.pointerId)) return;
    pts.delete(e.pointerId);
    if (!g) return;
    if (g.n === 1 && pts.size === 0) {
      clearTimeout(g.timer);
      if (g.kind === 'drag') { flushMove(); send({ t: 'mm', ...toScreen(e.clientX, e.clientY) }); send({ t: 'mu', b: 0 }); }
      else if (g.kind === 'paddrag') { flushMove(); send({ t: 'mu', b: 0 }); }
      else if (!g.kind) {
        if (st.mode === 'touch') send({ t: 'click', b: g.held ? 1 : 0, ...toScreen(g.x0, g.y0) });
        else if (g.held) send({ t: 'click', b: 1 });
        else if (g.armed) send({ t: 'click', b: 0, n: 2 });
        else { lastTapUp = e.timeStamp; pendingClick = setTimeout(() => { pendingClick = null; send({ t: 'click', b: 0 }); }, 250); }
      }
      g = null;
    } else if (g.n === 2 && pts.size === 0) {
      if (!g.kind && e.timeStamp - g.t0 < 350) { haptic(); send(st.mode === 'touch' ? { t: 'click', b: 1, ...toScreen(g.x0, g.y0) } : { t: 'click', b: 1 }); }
      if (g.kind === 'scroll' && Math.abs(wheelAcc) >= 10) send({ t: 'wheel', dy: Math.round(wheelAcc) });
      g = null;
    } else if (pts.size === 0) g = null;
  };
  stage.addEventListener('pointerup', end);
  stage.addEventListener('pointercancel', end);
  stage.addEventListener('click', () => { menu.hidden = true; });
  new ResizeObserver(() => layout()).observe(stage);
  drawBar();

  // Asked again while streaming, the laptop sends a whole new frame at the new quality or display.
  function stream() { send({ t: 'screen', on: true, q: st.q, mon: st.mon }); }
  return {
    el: stage,
    keyboard,
    start() { st.on = true; wait.hidden = st.got; resetKb(); stream(); wake(); layout(); },
    stop() { if (!st.on) return; st.on = false; send({ t: 'screen', on: false }); kb.blur(); },
  };
}

// ------------------------------------------------------------------ pairing in a browser
async function pairPage(why) {
  ui.built = false;
  conn.ws = null;
  if (app) {
    $('#app').replaceChildren(h('div', { class: 'pair' }, h('span', { class: 'logo' }), h('h1', {}, 'Not paired'),
      h('p', {}, why || 'This phone is not paired with the laptop.'),
      h('button', { class: 'btn primary', onclick: () => app.home() }, 'Back to laptops')));
    return;
  }
  let hello = {};
  try { hello = await (await fetch('/api/hello')).json(); } catch { /* shown without the name */ }
  const code = h('input', { class: 'code', inputMode: 'numeric', autocomplete: 'one-time-code', maxLength: 6, placeholder: '000000', 'aria-label': 'Pairing code' });
  const name = h('input', { type: 'text', value: pref('name', 'Phone browser'), maxLength: 40, 'aria-label': 'Name for this device' });
  const err = h('div', { class: 'err' }, why || '');
  const go = h('button', { class: 'btn primary', onclick: async () => {
    err.textContent = '';
    if (!/^\d{6}$/.test(code.value.trim())) { err.textContent = 'The code has six digits.'; return; }
    go.setAttribute('aria-disabled', 'true');
    try {
      const r = await fetch('/api/pair', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ code: code.value.trim(), name: name.value }) });
      const d = await r.json();
      if (!r.ok) throw new Error(d.error || 'Pairing failed');
      setPref('name', name.value);
      localStorage.setItem(TOKEN, d.token);
      conn.denied = false; conn.tries = 0;
      splash('Connecting…');
      connect();
    } catch (e) { err.textContent = e.message; }
    go.removeAttribute('aria-disabled');
  } }, 'Pair');
  $('#app').replaceChildren(h('div', { class: 'pair' },
    h('span', { class: 'logo' }),
    h('h1', {}, hello.name ? `Pair with ${hello.name}` : 'Pair with the laptop'),
    h('p', {}, 'In Sunyx on the laptop, open Remote control and press Pair a phone. Type the six-digit code it shows.'),
    h('label', {}, 'Code', code), h('label', {}, 'Name for this device', name), err, go,
    hello.app ? h('p', {}, 'For waking the laptop up and a steadier connection, ', h('a', { href: '/app.apk', download: 'SunyxRemote.apk' }, 'get the Android app'), '.') : null));
  code.focus();
}

// ------------------------------------------------------------------ start
if (token()) { splash('Connecting…'); connect(); }
else pairPage();
