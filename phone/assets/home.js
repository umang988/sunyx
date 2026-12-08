'use strict';
/* The app's laptop list. The network work is done by the app itself (MainActivity.java, window.SunyxApp):
   finding laptops, checking whether they are on, pairing, waking. Answers come back through window.__cb.
   Opening a laptop shows that laptop's own page, which it serves itself. */

const $ = (s) => document.querySelector(s);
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
  power: '<path d="M12 3v9"/><path d="M6.3 7a8 8 0 1 0 11.4 0"/>',
  screen: '<rect x="3" y="4" width="18" height="12" rx="2"/><path d="M8 20h8M12 16v4"/>',
  more: '<circle cx="12" cy="5.5" r="1.2"/><circle cx="12" cy="12" r="1.2"/><circle cx="12" cy="18.5" r="1.2"/>',
  search: '<circle cx="11" cy="11" r="6.5"/><path d="m16 16 4.5 4.5"/>',
  plus: '<path d="M12 5v14M5 12h14"/>',
};
const icon = (n) => { const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); s.setAttribute('viewBox', '0 0 24 24'); s.innerHTML = ICON[n]; return s; };
const App = window.SunyxApp || null;
const haptic = () => { try { App && App.haptic(); } catch { /* none */ } };

// Calls into the app that answer later.
const waiting = new Map();
let seq = 0;
window.__cb = (id, data) => { const f = waiting.get(id); if (f) { waiting.delete(id); f(data); } };
const ask = (method, ...args) => new Promise((resolve) => {
  if (!App) { resolve(null); return; }
  const id = `c${++seq}`;
  waiting.set(id, resolve);
  App[method](id, ...args);
});

function toast(msg, err) {
  const t = h('div', { class: 'toast' + (err ? ' err' : '') }, msg);
  $('#toasts').append(t);
  setTimeout(() => t.remove(), err ? 6500 : 3500);
}

// A dialog at the bottom; close() removes it. Back closes it too (window.onBack).
function dialog(...kids) {
  const veil = h('div', { class: 'veil', onclick: (e) => { if (e.target === veil) veil.remove(); } }, h('div', { class: 'dialog', role: 'dialog', 'aria-modal': 'true' }, ...kids));
  document.body.append(veil);
  return { close: () => veil.remove(), el: veil };
}
window.onBack = () => { const v = document.querySelector('.veil'); if (v) { v.remove(); return true; } return false; };

// ------------------------------------------------------------------ state
let laptops = [];
const status = new Map();   // id -> { online, addr, checked, waking (until, ms) }
let found = null, searching = false;
const load = () => { try { laptops = JSON.parse(App ? App.laptops() : '[]'); } catch { laptops = []; } };

function render() {
  const known = new Set(laptops.map((l) => l.id));
  $('#list').replaceChildren(
    h('h2', {}, 'Laptops'),
    laptops.length ? laptops.map(card) : h('div', { class: 'card empty' }, 'No laptop yet. Search this Wi-Fi to add one.'),
    h('h2', {}, 'Add a laptop', searching ? h('span', { class: 'spin' }) : null),
    found && found.length ? found.map((f) => h('div', { class: 'card found' },
      h('div', {}, h('b', {}, f.name), h('small', {}, known.has(f.id) ? `${f.addr} · already added` : f.addr)),
      h('button', { class: 'btn small' + (known.has(f.id) ? '' : ' primary'), onclick: () => pairDialog(f) }, known.has(f.id) ? 'Pair again' : 'Pair'))) : null,
    h('div', { class: 'row' },
      h('button', { class: 'btn', 'aria-disabled': String(searching), onclick: search }, icon('search'), 'Search this Wi-Fi'),
      h('button', { class: 'btn', onclick: byAddress }, icon('plus'), 'By address')),
    h('p', { class: 'help' }, 'On the laptop, open ', h('b', {}, 'Sunyx'), ', open ', h('b', {}, 'Remote control'), ' and turn it on. Press ',
      h('b', {}, 'Pair a phone'), ' there, then type the code it shows here.'),
    h('p', { class: 'help' }, h('b', {}, 'Wake'), ' starts the laptop from sleep, or from shut down when it has a network cable plugged in (and its charger). The phone has to be on the same network as the laptop, or the router has to pass it on.'));
}

function card(l) {
  const s = status.get(l.id) || {};
  const waking = s.waking && Date.now() < s.waking && !s.online;
  const dot = s.online ? 'on' : waking ? 'wake' : s.checked ? 'off' : '';
  const text = s.online ? `On · ${s.addr}` : waking ? 'Waking up…' : s.checked ? 'Off, asleep or not on this network' : 'Checking…';
  const canWake = (l.macs || []).length > 0;
  return h('div', { class: 'card lap' },
    h('div', { class: 'head' },
      h('div', {}, h('b', {}, l.name || 'Laptop'), h('small', {}, h('span', { class: 'dot ' + dot }), text)),
      h('button', { class: 'icon', 'aria-label': `More for ${l.name}`, onclick: () => more(l) }, icon('more'))),
    h('div', { class: 'row' },
      h('button', { class: 'btn' + (s.online ? ' primary' : ''), onclick: () => { haptic(); App.open(l.id, s.addr || ''); } }, icon('screen'), 'Open'),
      h('button', { class: 'btn' + (s.checked && !s.online && canWake ? ' primary' : ''), 'aria-disabled': String(!canWake || waking), onclick: () => wake(l) }, icon('power'), 'Wake')));
}

// ------------------------------------------------------------------ actions
async function check(only) {
  await Promise.all(laptops.filter((l) => !only || l.id === only).map(async (l) => {
    const r = await ask('probe', l.id);
    if (!r) return;
    const s = status.get(l.id) || {};
    const was = s.online;
    Object.assign(s, { online: r.online, addr: r.addr, checked: true });
    status.set(l.id, s);
    if (r.online && !was && s.waking) { haptic(); toast(`${l.name} is awake.`); s.waking = 0; }
  }));
  load();
  render();
}

async function search() {
  if (searching) return;
  searching = true; render();
  found = (await ask('discover')) || [];
  searching = false;
  load();
  if (!found.length) toast('No laptop answered. Check that remote control is on in Sunyx, and that this phone is on the same Wi-Fi.', true);
  render();
  check();
}

async function wake(l) {
  haptic();
  const r = await ask('wake', l.id);
  if (!r || !r.ok) { toast((r && r.error) || 'Could not send the wake-up.', true); return; }
  const s = status.get(l.id) || {};
  s.waking = Date.now() + 120000;
  status.set(l.id, s);
  toast('Wake-up sent. A laptop that was shut down takes about half a minute to start.');
  render();
  const poll = setInterval(async () => {
    const st = status.get(l.id);
    if (!st || st.online || Date.now() > st.waking) {
      clearInterval(poll);
      if (st && !st.online) { st.waking = 0; toast(`${l.name} did not answer. It may need a network cable, or wake-on-LAN turned on in Sunyx.`, true); render(); }
      return;
    }
    await check(l.id);
  }, 4000);
}

function pairDialog(f) {
  const code = h('input', { class: 'code', inputMode: 'numeric', maxLength: 6, placeholder: '000000', autocomplete: 'one-time-code', 'aria-label': 'Pairing code' });
  const name = h('input', { type: 'text', maxLength: 40, value: App ? App.deviceName() : 'Phone', 'aria-label': 'Name for this phone' });
  const err = h('div', { class: 'err' });
  const go = h('button', { class: 'btn primary', onclick: async () => {
    err.textContent = '';
    if (!/^\d{6}$/.test(code.value.trim())) { err.textContent = 'The code has six digits.'; return; }
    go.setAttribute('aria-disabled', 'true');
    const r = await ask('pair', JSON.stringify({ addr: f.addr, port: f.port, fp: f.fp, code: code.value.trim(), name: name.value }));
    go.removeAttribute('aria-disabled');
    if (!r || !r.ok) { err.textContent = (r && r.error) || 'Could not pair.'; return; }
    d.close();
    haptic();
    toast(`Paired with ${f.name}.`);
    load();
    status.set(r.id, { online: true, addr: f.addr, checked: true });
    found = (found || []).filter((x) => x.id !== r.id);
    render();
    App.open(r.id, f.addr);
  } }, 'Pair');
  const d = dialog(h('h3', {}, `Pair with ${f.name}`),
    h('p', {}, 'On the laptop, in Sunyx, open Remote control and press Pair a phone. Type the six-digit code it shows.'),
    code, h('p', {}, 'Name for this phone, as the laptop lists it'), name, err,
    h('div', { class: 'row' }, h('button', { class: 'btn', onclick: () => d.close() }, 'Cancel'), go));
  code.focus();
}

function byAddress() {
  const addr = h('input', { type: 'text', placeholder: '192.168.1.20', autocapitalize: 'off', spellcheck: false, 'aria-label': 'Address' });
  const err = h('div', { class: 'err' });
  const go = h('button', { class: 'btn primary', onclick: async () => {
    err.textContent = '';
    if (!addr.value.trim()) return;
    go.setAttribute('aria-disabled', 'true');
    const r = await ask('lookup', addr.value.trim());
    go.removeAttribute('aria-disabled');
    if (!r || !r.ok) { err.textContent = (r && r.error) || 'Could not reach it.'; return; }
    d.close();
    pairDialog(r);
  } }, 'Next');
  const d = dialog(h('h3', {}, 'Add by address'),
    h('p', {}, 'The laptop\'s address on this network, or its Tailscale name to reach it from anywhere. Sunyx shows its addresses on its Remote control page.'),
    addr, err, h('div', { class: 'row' }, h('button', { class: 'btn', onclick: () => d.close() }, 'Cancel'), go));
  addr.focus();
}

function more(l) {
  const d = dialog(h('h3', {}, l.name),
    h('p', {}, `Addresses: ${(l.addrs || []).join(', ') || 'none yet'}`),
    h('button', { class: 'btn', onclick: () => { d.close(); rename(l); } }, 'Rename'),
    h('button', { class: 'btn', onclick: () => { d.close(); addAddress(l); } }, 'Add an address'),
    h('button', { class: 'btn', onclick: () => {
      d.close();
      const c = dialog(h('h3', {}, `Forget ${l.name}?`), h('p', {}, 'This phone stops being paired with it. To remove the phone on the laptop too, use Sunyx\'s Remote control page.'),
        h('div', { class: 'row' }, h('button', { class: 'btn', onclick: () => c.close() }, 'Cancel'),
          h('button', { class: 'btn primary', onclick: () => { App.forget(l.id); c.close(); load(); status.delete(l.id); render(); } }, 'Forget')));
    } }, 'Forget this laptop'));
}

function rename(l) {
  const name = h('input', { type: 'text', maxLength: 40, value: l.name || '', 'aria-label': 'Name' });
  const d = dialog(h('h3', {}, 'Rename'), name, h('div', { class: 'row' }, h('button', { class: 'btn', onclick: () => d.close() }, 'Cancel'),
    h('button', { class: 'btn primary', onclick: () => { App.rename(l.id, name.value); d.close(); load(); render(); } }, 'Save')));
  name.focus();
}

function addAddress(l) {
  const a = h('input', { type: 'text', placeholder: 'laptop.tailnet.ts.net', autocapitalize: 'off', spellcheck: false, 'aria-label': 'Address' });
  const d = dialog(h('h3', {}, 'Add an address'), h('p', {}, 'Another way to reach this laptop, such as its Tailscale name. The app tries each address, the last one that worked first.'),
    a, h('div', { class: 'row' }, h('button', { class: 'btn', onclick: () => d.close() }, 'Cancel'),
      h('button', { class: 'btn primary', onclick: () => { App.addAddress(l.id, a.value); d.close(); load(); check(l.id); } }, 'Add')));
  a.focus();
}

// ------------------------------------------------------------------ start
const msg = new URLSearchParams(location.search).get('msg');
if (msg) { toast(msg, true); history.replaceState(null, '', location.pathname); }
load();
render();
if (laptops.length) check(); else search();
setInterval(() => { if (!document.hidden) check(); }, 10000);
document.addEventListener('visibilitychange', () => { if (!document.hidden) { load(); check(); } });
