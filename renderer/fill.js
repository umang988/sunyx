'use strict';
/* The picker the fill shortcut opens (src/fill.js). It lists saved logins, those that match the
   window the shortcut was pressed in first, and asks the main process to type the chosen one
   into that window. No password ever reaches this page. */

const api = (name, args) => window.lh.call(name, args);
function h(tag, attrs, ...kids) {
  const e = document.createElement(tag);
  for (const [k, v] of Object.entries(attrs || {})) {
    if (v == null || v === false) continue;
    if (k.startsWith('on')) e.addEventListener(k.slice(2), v);
    else if (k === 'class') e.className = v;
    else if (k in e) e[k] = v;
    else e.setAttribute(k, v === true ? '' : v);
  }
  e.append(...kids.flat(Infinity).filter((k) => k != null && k !== false));
  return e;
}
const svg = (paths) => { const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); s.setAttribute('viewBox', '0 0 24 24'); s.innerHTML = paths; return s; };
const KEY_ICON = '<circle cx="7.5" cy="15.5" r="4.5"/><path d="M10.7 12.3 20 3"/><path d="m15.5 7.5 3 3"/><path d="m18 5 2.5 2.5"/>';
function avatar(it) {
  const k = String(it.site || it.name || '?').toLowerCase();
  let hue = 0; for (const ch of k) hue = (hue * 31 + ch.charCodeAt(0)) % 360;
  return h('span', { class: 'v-av', style: `background:hsl(${hue} 42% 34%)` }, (k.match(/[a-z0-9]/) || ['?'])[0].toUpperCase());
}

const root = document.getElementById('fill');
let st = null, query = '', sel = 0, shown = [], turn = 0, focusEl = null;
const footErr = h('div', { class: 'v-err f-err', role: 'alert' });

window.lh.on('fill.open', open);
window.lh.on('fill.close', () => { turn++; st = null; root.replaceChildren(); });
addEventListener('focus', () => { if (focusEl && focusEl.isConnected) focusEl.focus(); });
addEventListener('keydown', (e) => {
  if (e.key === 'Escape') { e.preventDefault(); close(); return; }
  if (!st || st.locked || !shown.length) return;
  if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
    e.preventDefault();
    sel = Math.max(0, Math.min(shown.length - 1, sel + (e.key === 'ArrowDown' ? 1 : -1)));
    drawList();
  } else if (e.key === 'Enter' && !e.isComposing && !(e.target instanceof HTMLButtonElement)) {
    // (Enter on a focused button presses that button instead.)
    e.preventDefault();
    fill(e.shiftKey ? 'both' : 'password');
  }
});
open();

async function open() {
  const mine = ++turn;
  let s;
  try { s = await api('fill.state'); } catch (e) { s = { error: e.message }; }
  if (mine !== turn) return;
  st = s; query = ''; sel = 0;
  draw();
}
const close = () => api('fill.cancel').catch(() => {});

let list, foot, searchBox, sectionNote;
function draw() {
  footErr.textContent = '';
  const head = h('header', {},
    h('span', { class: 'f-icon' }, svg(KEY_ICON)), h('b', {}, 'Fill a password'),
    h('button', { class: 'f-x', title: 'Close (Esc)', 'aria-label': 'Close', onclick: close }, '✕'));
  const into = st && st.target ? h('div', { class: 'f-into' },
    h('span', { class: 'dim' }, 'Into'), h('span', { class: 'f-title', title: st.target.title }, st.target.title || 'a window without a title'),
    st.target.app ? h('span', { class: 'pill' }, st.target.app) : null) : null;
  let body = null;
  focusEl = null;
  if (!st) body = null;
  else if (st.error) body = h('div', { class: 'f-msg' }, h('p', {}, st.error));
  else if (!st.exists) body = h('div', { class: 'f-msg' }, h('p', {}, 'You have not set up Passwords yet.'), h('button', { class: 'btn primary', onclick: () => api('fill.openApp') }, 'Open Passwords'));
  else if (st.locked) body = unlockForm();
  else body = listView();
  root.replaceChildren(head, into, body);
  if (focusEl) requestAnimationFrame(() => focusEl.focus());
}

function unlockForm() {
  const pw = h('input', { type: 'password', class: 'v-in', placeholder: 'Master password', 'aria-label': 'Master password', autocomplete: 'off' });
  const err = h('div', { class: 'v-err', role: 'alert' });
  const btn = h('button', { class: 'btn primary', type: 'submit' }, 'Unlock');
  focusEl = pw;
  return h('form', { class: 'f-unlock', oninput: () => { err.textContent = ''; }, onsubmit: async (e) => {
    e.preventDefault();
    if (btn.disabled || !pw.value) return;
    btn.disabled = true; btn.replaceChildren(h('span', { class: 'spin' }), 'Unlocking');
    try { await api('fill.unlock', { password: pw.value }); open(); }
    catch (e2) { err.textContent = e2.message; btn.disabled = false; btn.textContent = 'Unlock'; pw.select(); pw.focus(); }
  } }, h('p', {}, 'Passwords are locked. Unlock them to fill this box.'), pw, err, h('div', { class: 'row' }, btn));
}

function listView() {
  searchBox = h('input', { type: 'text', class: 'v-in', placeholder: `Search ${st.entries.length} saved passwords…`, 'aria-label': 'Search', value: query, autocomplete: 'off',
    oninput: () => { query = searchBox.value.trim().toLowerCase(); sel = 0; drawList(); } });
  searchBox.spellcheck = false;
  sectionNote = h('div', { class: 'f-section' });
  list = h('div', { class: 'f-list', role: 'listbox', 'aria-label': 'Saved passwords' });
  foot = h('footer', {});
  focusEl = searchBox;
  drawList();
  return h('div', { class: 'f-body' }, h('div', { class: 'f-search' }, searchBox), sectionNote, list, foot);
}

function drawList() {
  const all = st.entries;
  const suggested = all.filter((it) => it.match > 0);
  let note;
  if (query) { shown = all.filter((it) => `${it.name} ${it.url} ${it.username}`.toLowerCase().includes(query)); note = shown.length ? 'Results' : 'Nothing matches'; }
  else if (suggested.length) { shown = suggested; note = 'Suggested for this window'; }
  else { shown = all; note = all.length ? 'Nothing saved matches this window. All passwords:' : 'No passwords saved yet'; }
  sel = Math.min(sel, Math.max(0, shown.length - 1));
  sectionNote.textContent = note;
  list.replaceChildren(...shown.map((it, i) => h('button', {
    class: 'f-row' + (i === sel ? ' on' : ''), role: 'option', 'aria-selected': String(i === sel), tabIndex: -1,
    onclick: () => { sel = i; drawList(); searchBox.focus(); }, ondblclick: () => { sel = i; fill('password'); },
  }, avatar(it), h('span', { class: 'f-text' }, h('b', {}, it.name), h('small', {}, it.username || it.host || 'No username')))));
  if (!query && suggested.length && suggested.length < all.length) list.append(h('div', { class: 'f-more' }, `Type to search all ${all.length} passwords`));
  const cur = list.querySelector('.f-row.on');
  if (cur) cur.scrollIntoView({ block: 'nearest' });

  const it = shown[sel];
  const btn = (mode, label, hint, primary, ok, tip) => h('button', { class: 'btn' + (primary ? ' primary' : ''), disabled: !it || !ok, title: tip, onclick: () => fill(mode) },
    label, hint ? h('kbd', {}, hint) : null);
  foot.replaceChildren(
    h('div', { class: 'f-hint' }, it ? 'Type into the box you were in:' : ' '),
    h('div', { class: 'row' },
      btn('password', 'Password', 'Enter', true, it && it.hasPassword, 'Types the password'),
      btn('username', 'Username', null, false, it && it.username, 'Types the username'),
      btn('both', 'Both', 'Shift+Enter', false, it && it.username && it.hasPassword, 'Types the username, presses Tab, then types the password')),
    footErr);
}

async function fill(mode) {
  const it = shown[sel];
  if (!it) return;
  if (mode !== 'username' && !it.hasPassword) { footErr.textContent = 'No password is saved for this entry.'; return; }
  if (mode !== 'password' && !it.username) { footErr.textContent = 'No username is saved for this entry.'; return; }
  try { await api('fill.pick', { id: it.id, mode }); }
  catch (e) { footErr.textContent = e.message; }
}
