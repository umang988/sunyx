'use strict';
/* Passwords page: the window onto the vault kept by src/vault.js.
   Secrets stay in the main process. This page holds names, websites and usernames for its
   list, asks for one password only when the user wants to see or edit it, and never copies
   anything itself: the main process writes to the clipboard and clears it again. */

const V_LOCK = '<rect x="5" y="11" width="14" height="9" rx="2"/><path d="M8 11V8a4 4 0 0 1 8 0v3"/>';
const V_NOTE = '<path d="M6 3h9l4 4v14H6z"/><path d="M15 3v4h4M9 12h7M9 16h5"/>';
const V_SHOWN_MS = 30000;          // a revealed password hides itself again
const V_STRENGTH = [['Very weak', 'bad'], ['Weak', 'bad'], ['Fair', 'warn'], ['Strong', 'ok'], ['Very strong', 'ok']];
let vaultOpen = false, vaultTouched = 0, vaultIds = 0;

// The main process locks the vault by itself (no activity, window closed, Windows locked or
// asleep) and says so here, so nothing decrypted stays on screen.
window.lh.on('vault.locked', (d) => {
  vaultOpen = false;
  if (state.page !== 'passwords') return;
  document.querySelectorAll('dialog[open]').forEach((x) => x.close());
  go('passwords');
  if (d && d.reason === 'idle') toast('Passwords locked after a while without activity');
});
// Unlocked from the fill picker while this page shows its lock screen: show the passwords.
window.lh.on('vault.unlocked', () => { if (!vaultOpen && state.page === 'passwords' && !document.querySelector('dialog[open]')) go('passwords'); });
// The fill picker's "Open Passwords" button.
window.lh.on('vault.show', () => go('passwords'));
// Activity on this page keeps the vault open. The timer itself runs in the main process.
for (const ev of ['pointerdown', 'pointermove', 'keydown', 'wheel']) {
  addEventListener(ev, () => {
    if (!vaultOpen || state.page !== 'passwords' || Date.now() - vaultTouched < 15000) return;
    vaultTouched = Date.now();
    api('vault.touch').catch(() => {});
  }, { capture: true, passive: true });
}

// A vault call. If the vault turns out to be locked, the page goes back to its lock screen.
async function vcall(name, args) {
  try { return await api(name, args); }
  catch (e) {
    if (/vault is locked/i.test(e.message) && vaultOpen) { vaultOpen = false; if (state.page === 'passwords') go('passwords'); }
    throw e;
  }
}
// The same for a button: a failure becomes a toast and the result is null.
async function vtry(name, args) {
  try { return await vcall(name, args); }
  catch (e) { toast(e.message, true); return null; }
}

// ---------------------------------------------------------------- controls
// h() leaves out attributes that are false, so spell-checking is switched off here.
function vInput(attrs) {
  const e = h(attrs.rows ? 'textarea' : 'input', { class: 'v-in', autocomplete: 'off', ...attrs });
  e.spellcheck = false;
  return e;
}
// A password box with a Show / Hide switch beside it.
function vSecret(attrs) {
  const input = vInput({ type: 'password', ...attrs });
  const set = (shown) => { input.type = shown ? 'text' : 'password'; input.classList.toggle('v-mono', shown); eye.textContent = shown ? 'Hide' : 'Show'; };
  const eye = h('button', { class: 'btn', type: 'button', onclick: () => set(input.type === 'password') }, 'Show');
  return { input, set, el: h('div', { class: 'v-pw' }, input, eye) };
}
const vField = (label, control, ...more) => {
  const id = `v-f${++vaultIds}`;
  (control.input || control).id = id;
  return h('div', { class: 'v-field' }, h('label', { for: id }, label), control.el || control, ...more);
};
// The strength line under a password box. The estimate comes from the main process.
function vMeter() {
  const fill = h('i'), label = h('span');
  let timer, turn = 0;
  return {
    el: h('div', { class: 'v-meter' }, h('div', { class: 'bar' }, fill), label),
    rate(pw) {
      clearTimeout(timer);
      const mine = ++turn;
      this.el.classList.toggle('on', !!pw);
      if (!pw) { fill.style.width = '0'; label.textContent = ''; return; }
      timer = setTimeout(async () => {
        const s = await api('vault.rate', { password: pw }).catch(() => null);
        if (s == null || mine !== turn) return;
        fill.style.width = `${(s + 1) * 20}%`; fill.className = V_STRENGTH[s][1];
        label.textContent = V_STRENGTH[s][0]; label.className = V_STRENGTH[s][1];
      }, 120);
    },
  };
}
// The coloured initial beside an entry. Notes carry a page glyph.
function vAvatar(it, big) {
  const cls = 'v-av' + (big ? ' big' : '');
  if (it.kind === 'note') return h('span', { class: cls + ' note' }, svgIcon(V_NOTE));
  const k = String(it.site || it.name || '?').toLowerCase();
  let hue = 0; for (const ch of k) hue = (hue * 31 + ch.charCodeAt(0)) % 360;
  return h('span', { class: cls, style: `background:hsl(${hue} 42% 34%)` }, (k.match(/[a-z0-9]/) || ['?'])[0].toUpperCase());
}
const vDate = (ms) => (ms ? new Date(ms).toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' }) : '');
const vCount = (n, one, many) => `${n} ${n === 1 ? one : many || one + 's'}`;

// A dialog around a form. `submit` returns what the dialog resolves with; if it throws, the
// message is shown and the dialog stays open. Cancel and Esc resolve with null.
function vDialog({ title, body, ok, wide, submit }) {
  return new Promise((resolve) => {
    let result = null;
    const err = h('div', { class: 'v-err', role: 'alert' });
    const okBtn = h('button', { class: 'btn primary', type: 'submit' }, ok);
    const d = h('dialog', { class: 'ask v-dialog' + (wide ? ' wide' : '') },
      h('form', { oninput: () => { err.textContent = ''; }, onsubmit: async (e) => {
        e.preventDefault();
        if (okBtn.disabled) return;
        err.textContent = ''; okBtn.disabled = true;
        try { result = await submit(); d.close(); }
        catch (e2) { err.textContent = e2.message; okBtn.disabled = false; }
      } }, h('h2', {}, title), body, err,
      h('div', { class: 'row' }, h('button', { class: 'btn', type: 'button', onclick: () => d.close() }, 'Cancel'), okBtn)));
    d.addEventListener('close', () => { d.remove(); resolve(result); });
    document.body.append(d); d.showModal();
  });
}

// ------------------------------------------------------------- the page
async function vaultPage(root) {
  const token = navToken;
  const st = await api('vault.status');
  if (token !== navToken) return;
  vaultOpen = st.unlocked;
  if (!st.exists) vaultWelcome(root);
  else if (!st.unlocked) vaultGate(root);
  else await vaultMain(root, st, () => token !== navToken);
}

// First run: choose a master password, or bring a backup.
function vaultWelcome(root) {
  const pw = vSecret({ placeholder: 'Master password', 'aria-label': 'Master password' });
  const again = vInput({ type: 'password', placeholder: 'Type it again', 'aria-label': 'Master password again' });
  const meter = vMeter(), err = h('div', { class: 'v-err', role: 'alert' });
  const btn = h('button', { class: 'btn primary', type: 'submit' }, 'Create vault');
  pw.input.addEventListener('input', () => meter.rate(pw.input.value));
  root.append(h('form', { class: 'card v-gate', oninput: () => { err.textContent = ''; }, onsubmit: async (e) => {
    e.preventDefault();
    if (btn.disabled) return;
    if (pw.input.value.length < 8) { err.textContent = 'Use at least 8 characters.'; return; }
    if (pw.input.value !== again.value) { err.textContent = 'The two passwords are not the same.'; return; }
    err.textContent = ''; btn.disabled = true; btn.replaceChildren(h('span', { class: 'spin' }), 'Creating');
    try { await api('vault.create', { password: pw.input.value }); go('passwords'); }
    catch (e2) { err.textContent = e2.message; btn.disabled = false; btn.textContent = 'Create vault'; }
  } },
    h('span', { class: 'v-badge' }, svgIcon(V_LOCK)),
    h('h2', {}, 'Keep your passwords here'),
    h('p', {}, 'Logins and private notes go into one encrypted file on this laptop. A master password opens it. Choose one you use nowhere else.'),
    pw.el, again, meter.el,
    h('p', { class: 'v-warn' }, 'There is no reset. If you forget the master password, nothing stored here can be recovered.'),
    err,
    h('div', { class: 'row between' }, btn, h('button', { class: 'v-link', type: 'button', onclick: async () => {
      const r = await vtry('vault.restore');
      if (r && !r.cancelled) { toast('Backup restored. Unlock it with its master password.'); go('passwords'); }
    } }, 'Restore from a backup file'))));
  pw.input.focus();
}

// Locked: ask for the master password.
function vaultGate(root) {
  const pw = vSecret({ placeholder: 'Master password', 'aria-label': 'Master password' });
  const err = h('div', { class: 'v-err', role: 'alert' });
  const btn = h('button', { class: 'btn primary', type: 'submit' }, 'Unlock');
  root.append(h('form', { class: 'card v-gate', oninput: () => { err.textContent = ''; }, onsubmit: async (e) => {
    e.preventDefault();
    if (btn.disabled || !pw.input.value) return;
    err.textContent = ''; btn.disabled = true; btn.replaceChildren(h('span', { class: 'spin' }), 'Unlocking');
    try { await api('vault.unlock', { password: pw.input.value }); go('passwords'); }
    catch (e2) { err.textContent = e2.message; btn.disabled = false; btn.textContent = 'Unlock'; pw.input.select(); pw.input.focus(); }
  } },
    h('span', { class: 'v-badge' }, svgIcon(V_LOCK)),
    h('h2', {}, 'Passwords are locked'),
    h('p', {}, 'Enter your master password to open the vault.'),
    pw.el, err, h('div', { class: 'row' }, btn)));
  pw.input.focus();
}

// Unlocked: the list on the left, one entry or the overview on the right.
async function vaultMain(root, st, stale) {
  let list = [], sel = null, query = '', filter = 'all', turn = 0, hideTimer = null;
  const listEl = h('div', { class: 'v-list' });
  const detail = h('div', { class: 'card v-detail' });
  const filters = h('span', {});
  const search = h('input', { type: 'text', placeholder: 'Search passwords and notes…', oninput: () => { query = search.value.trim().toLowerCase(); drawList(); } });
  root.append(
    h('div', { class: 'toolbar' }, search, filters, h('span', { class: 'grow' }),
      h('button', { class: 'btn', onclick: async () => { await vtry('vault.lock'); if (vaultOpen) go('passwords'); } }, 'Lock'),
      h('button', { class: 'btn primary', onclick: () => edit(null) }, 'Add')),
    h('div', { class: 'vault' }, listEl, detail));

  const atRisk = (it) => it.weak || it.reused > 0;
  const shown = () => list.filter((it) => (filter === 'all' || (filter === 'risk' ? atRisk(it) : it.kind === filter))
    && (!query || `${it.name} ${it.url} ${it.username}`.toLowerCase().includes(query)));
  const setFilter = (f) => { filter = f; drawFilters(); drawList(); };
  function drawFilters() {
    const risk = list.filter(atRisk).length;
    if (filter === 'risk' && !risk) filter = 'all';
    filters.replaceChildren(seg([['all', 'All'], ['login', 'Passwords'], ['note', 'Notes'], ...(risk ? [['risk', `At risk · ${risk}`]] : [])], filter, (v) => { filter = v; drawList(); }));
  }
  function drawList() {
    const rows = shown();
    if (!rows.length) {
      listEl.replaceChildren(h('div', { class: 'empty' }, !list.length ? 'Nothing stored yet. Add your first password, or import the ones your browser has saved.' : 'Nothing matches.'));
      return;
    }
    listEl.replaceChildren(...rows.map((it) => h('button', { class: 'v-row' + (it.id === sel ? ' on' : ''), onclick: () => pick(it.id) },
      vAvatar(it),
      h('span', { class: 'v-row-text' }, h('b', {}, it.name), h('small', {}, it.kind === 'note' ? 'Note' : it.username || it.host || 'No username')),
      it.weak ? h('span', { class: 'pill warn' }, 'Weak') : it.reused ? h('span', { class: 'pill warn' }, 'Reused') : null)));
  }
  const pick = (id) => { sel = id; drawList(); drawDetail(); };
  async function reload() {
    const got = await vcall('vault.list');
    if (stale()) return;
    list = got;
    if (!list.some((it) => it.id === sel)) sel = null;
    drawFilters(); drawList(); await drawDetail();
  }

  // ---- right side
  async function drawDetail() {
    const mine = ++turn;
    clearTimeout(hideTimer);
    if (!sel) { overview(); return; }
    let it;
    try { it = await vcall('vault.get', { id: sel }); } catch { return; }
    if (mine !== turn || stale()) return;
    const copy = (field, what) => h('button', { class: 'btn sm', onclick: async () => {
      const r = await vtry('vault.copy', { id: it.id, field });
      if (r) toast(r.clears ? `${what} copied. The clipboard is cleared in ${r.clears} seconds.` : `${what} copied`);
    } }, 'Copy');
    const line = (label, value, ...buttons) => h('div', { class: 'v-line' }, h('span', { class: 'dim' }, label), value, h('span', { class: 'row' }, buttons));
    const kids = [h('div', { class: 'v-head' }, vAvatar(it, true),
      h('div', { class: 'grow' }, h('h2', {}, it.name), h('div', { class: 'sub' }, it.kind === 'note' ? 'Note' : it.host && it.host !== it.name.toLowerCase().replace(/^www./, '') ? it.host : 'Password')),
      h('button', { class: 'btn', onclick: () => edit(it) }, 'Edit'),
      h('button', { class: 'btn danger', onclick: async () => {
        if (!await ask({ title: `Delete ${it.name}?`, text: it.kind === 'note' ? 'The note is removed from the vault. This cannot be undone.' : 'The saved password is removed from the vault. This cannot be undone.', ok: 'Delete' })) return;
        if (await vtry('vault.delete', { id: it.id })) { sel = null; toast(`${it.name} deleted`); reload(); }
      } }, 'Delete'))];

    if (it.kind === 'login') {
      const web = /^(https?:\/\/|[^:/\s]+\.[^:/\s]+)/i.test(it.url);
      if (it.url) kids.push(line('Website', h('span', { class: 'v-val' }, it.url), web ? h('button', { class: 'btn sm', onclick: () => vtry('vault.open', { id: it.id }) }, 'Open') : null, copy('url', 'Website')));
      kids.push(line('Username', h('span', { class: 'v-val' + (it.username ? '' : ' dim') }, it.username || 'None'), it.username ? copy('username', 'Username') : null));
      if (it.hasPassword) {
        const dots = '••••••••••••';
        const val = h('span', { class: 'v-val v-mono' }, dots);
        const hide = () => { clearTimeout(hideTimer); val.textContent = dots; eye.textContent = 'Show'; };
        const eye = h('button', { class: 'btn sm', onclick: async () => {
          if (eye.textContent === 'Hide') return hide();
          const r = await vtry('vault.reveal', { id: it.id });
          if (!r || mine !== turn) return;
          val.textContent = r.password; eye.textContent = 'Hide';
          clearTimeout(hideTimer); hideTimer = setTimeout(hide, V_SHOWN_MS);
        } }, 'Show');
        kids.push(line('Password', val, eye, copy('password', 'Password')));
        if (it.weak || it.reused) kids.push(h('div', { class: 'v-flag' },
          [it.weak ? 'This password is easy to guess.' : null, it.reused ? `It is also used for ${vCount(it.reused, 'other entry', 'other entries')}.` : null, 'Change it on the website, then save the new one here.'].filter(Boolean).join(' ')));
      } else kids.push(line('Password', h('span', { class: 'v-val dim' }, 'None saved')));
    }
    if (it.note) kids.push(h('div', { class: 'v-line top' }, h('span', { class: 'dim' }, 'Note'), h('span', { class: 'v-val v-note' }, it.note), h('span', { class: 'row' }, copy('note', 'Note'))));
    kids.push(h('div', { class: 'sub v-dates' }, [it.created ? `Added ${vDate(it.created)}` : null, it.updated && it.updated !== it.created ? `changed ${vDate(it.updated)}` : null].filter(Boolean).join(' · ')));
    detail.replaceChildren(...kids);
    detail.scrollTop = 0;
  }

  function overview() {
    const logins = list.filter((it) => it.kind === 'login').length, notes = list.length - logins;
    const weak = list.filter((it) => it.weak).length, reused = list.filter((it) => it.reused > 0).length;
    const stat = (n, label) => h('div', {}, h('div', { class: 'big' }, String(n)), h('div', { class: 'sub' }, label));
    const tile = (label, desc, fn) => h('button', { class: 'btn', onclick: fn }, label, h('small', {}, desc));
    const issue = (n, text) => (n ? h('div', { class: 'v-issue' }, h('span', { class: 'pill warn' }, String(n)), h('span', {}, text), h('button', { class: 'btn sm', onclick: () => setFilter('risk') }, 'Review')) : null);
    const mins = [...new Set([1, 2, 5, 10, 15, 30, 60, st.lockMin])].sort((a, b) => a - b);
    detail.replaceChildren(
      h('div', { class: 'v-stats' }, stat(logins, logins === 1 ? 'password' : 'passwords'), stat(notes, notes === 1 ? 'note' : 'notes')),
      h('h4', {}, 'Check-up'),
      !logins ? h('div', { class: 'sub' }, 'Nothing to check yet.')
        : !weak && !reused ? h('div', { class: 'v-fine' }, h('span', { class: 'pill ok' }, 'Good'), 'No weak or reused passwords.')
          : h('div', {}, issue(weak, weak === 1 ? 'password is easy to guess' : 'passwords are easy to guess'), issue(reused, reused === 1 ? 'password is used more than once' : 'passwords are used more than once')),
      h('h4', {}, 'Your vault'),
      h('div', { class: 'tiles' },
        tile('Import', 'From a browser or a backup', importFlow),
        tile('Back up', 'Save an encrypted copy', async () => { const r = await vtry('vault.backup'); if (r && !r.cancelled) toast('Backup saved. It opens with your master password.'); }),
        tile('Export', 'A readable CSV file', exportFlow),
        tile('Master password', 'Change it', changePassword)),
      h('div', { class: 'row v-auto' }, 'Lock after',
        h('select', { 'aria-label': 'Lock after', onchange: async (e) => {
          try { state.settings = await api('app.saveSettings', { vaultLockMin: Number(e.target.value) }); st.lockMin = state.settings.vaultLockMin; await api('vault.touch'); }
          catch (e2) { toast(e2.message, true); }
        } }, mins.map((m) => h('option', { value: String(m), selected: m === st.lockMin }, m >= 60 ? vCount(m / 60, 'hour') : vCount(m, 'minute')))),
        'without activity'),
      h('div', { class: 'sub' }, 'It also locks when this window is closed and when Windows locks or goes to sleep.'),
      fillSetting(),
      h('h4', {}, 'Where it is kept'),
      h('div', { class: 'row between' }, h('span', { class: 'v-val v-path' }, st.file), h('button', { class: 'btn sm', onclick: () => vtry('vault.showFile') }, 'Show in folder')),
      h('div', { class: 'sub' }, 'One encrypted file (AES-256) on this laptop. It is not synced anywhere, so keep a backup on another drive.'));
  }

  // ---- the fill shortcut
  function fillSetting() {
    const pick = h('select', { 'aria-label': 'Fill shortcut', disabled: true }, h('option', {}, '…'));
    const note = h('span', { class: 'pill warn', hidden: true }, 'Taken by another app');
    let current = '';
    const draw = (s) => {
      current = s.key;
      pick.replaceChildren(...[...s.keys, ''].map((k) => h('option', { value: k, selected: k === s.key }, k ? k.split('+').join(' + ') : 'Off')));
      pick.disabled = false; note.hidden = s.ok;
    };
    api('fill.keyStatus').then(draw, () => {});
    pick.addEventListener('change', async () => {
      const want = pick.value;
      try {
        const r = await api('fill.setKey', { key: want });
        if (!r.ok) { toast(`${want} is already used by another app. Pick another one.`, true); pick.value = current; return; }
        state.settings = await api('app.saveSettings', { vaultFillKey: want });
        current = want; note.hidden = true;
        toast(want ? `Fill shortcut: ${want}` : 'Fill shortcut turned off');
      } catch (e) { toast(e.message, true); pick.value = current; }
    });
    return h('div', {},
      h('h4', {}, 'Fill into apps and websites'),
      h('div', { class: 'row' }, 'Shortcut', pick, note),
      h('div', { class: 'sub' }, 'Click into a sign-in box in any app or website, press the shortcut, and pick the account. Sunyx types the password, the username or both into that box.'));
  }

  // ---- add / edit
  async function edit(it) {
    let current = '';
    if (it && it.kind === 'login' && it.hasPassword) {
      const r = await vtry('vault.reveal', { id: it.id });
      if (!r) return;
      current = r.password;
    }
    let kind = it ? it.kind : 'login';
    const name = vInput({ value: it ? it.name : '', maxLength: 200 });
    const url = vInput({ value: it ? it.url : '', placeholder: 'example.com', maxLength: 2000 });
    const user = vInput({ value: it ? it.username : '', placeholder: 'Email or username', maxLength: 500 });
    const pw = vSecret({ value: current, maxLength: 2000 });
    const note = vInput({ rows: 4, value: it ? it.note : '', maxLength: 20000 });
    const meter = vMeter();
    pw.input.addEventListener('input', () => meter.rate(pw.input.value));
    meter.rate(current);

    // generator: fills the password box and shows what it made
    const opts = { length: 20, symbols: true };
    const lenVal = h('span', { class: 'dim' }, String(opts.length));
    const make = async () => {
      const p = await vcall('vault.generate', opts).catch(() => null);
      if (p == null) return;
      pw.input.value = p; pw.set(true); meter.rate(p);
    };
    const genBox = h('div', { class: 'v-gen', hidden: true },
      h('span', { class: 'dim' }, 'Length'),
      h('input', { type: 'range', min: 8, max: 48, value: opts.length, 'aria-label': 'Password length', oninput: (e) => { opts.length = Number(e.target.value); lenVal.textContent = String(opts.length); make(); } }), lenVal,
      h('label', { class: 'chk' }, h('input', { type: 'checkbox', checked: true, onchange: (e) => { opts.symbols = e.target.checked; make(); } }), 'Symbols'),
      h('button', { class: 'btn sm', type: 'button', onclick: make }, 'Another'));
    pw.el.append(h('button', { class: 'btn', type: 'button', onclick: () => { genBox.hidden = false; make(); } }, 'Generate'));

    const loginOnly = h('div', { class: 'v-fields' }, vField('Website', url), vField('Username', user), vField('Password', pw, meter.el, genBox));
    const nameField = vField('Name', name);
    const apply = () => { loginOnly.hidden = kind === 'note'; name.placeholder = kind === 'note' ? 'What this note is about' : 'Shown in the list, e.g. Gmail'; note.rows = kind === 'note' ? 8 : 3; };
    apply();
    if (!it || !it.name) name.autofocus = true;

    const id = await vDialog({
      title: it ? `Edit ${it.name}` : 'Add to your vault', ok: 'Save', wide: true,
      body: h('div', { class: 'v-fields' },
        it ? null : h('div', {}, seg([['login', 'Password'], ['note', 'Note']], kind, (v) => { kind = v; apply(); })),
        nameField, loginOnly, vField('Note', note)),
      submit: async () => {
        if (kind === 'note' && !name.value.trim()) throw new Error('Give the note a name.');
        if (kind === 'login' && !name.value.trim() && !url.value.trim()) throw new Error('Enter a name or a website.');
        return (await vcall('vault.save', { id: it ? it.id : null, kind, name: name.value, url: url.value, username: user.value, password: pw.input.value, note: note.value })).id;
      },
    });
    if (!id || stale()) return;
    sel = id;
    toast(it ? 'Saved' : 'Added to your vault');
    await reload();
  }

  // ---- moving entries in and out
  async function importFlow() {
    if (!await ask({ title: 'Import passwords', text: 'Choose a CSV file exported from a browser or another password manager, or a vault backup. To bring your Google passwords over, open passwords.google.com (or Google Password Manager in Chrome), go to its Settings and choose Export passwords.', ok: 'Choose file' })) return;
    let r = await vtry('vault.import');
    if (!r || r.cancelled) return;
    if (r.needPassword) {
      const pw = vSecret({ placeholder: 'Master password of the backup', 'aria-label': 'Master password of the backup', autofocus: true });
      r = await vDialog({ title: 'Open the backup', ok: 'Import', body: h('div', { class: 'v-fields' }, h('p', {}, `${r.file} was saved with a different master password. Enter it to add its entries to your vault.`), pw.el),
        submit: () => vcall('vault.importBackup', { password: pw.input.value }) });
      if (!r) return;
    }
    toast(r.added ? `${vCount(r.added, 'entry', 'entries')} added${r.skipped ? `, ${r.skipped} already here` : ''}` : 'Nothing new: everything in that file is already here');
    if (stale()) return;
    await reload();
    if (r.csv && await ask({ title: 'Delete the export file?', text: `${r.file} is still on this PC.`, why: 'It holds every password as readable text. Deleting removes it for good, without the Recycle Bin.', risk: 'caution', ok: 'Delete the file', cancel: 'Keep it' })) {
      if (await vtry('vault.deleteImported')) toast('Export file deleted');
    }
  }
  async function exportFlow() {
    if (!await ask({ title: 'Export as readable text?', text: 'This writes every entry to a CSV file that other password managers can read.', why: 'The file is not protected: anyone who can open it can read all your passwords. For a safe copy use Back up instead.', risk: 'caution', ok: 'Export' })) return;
    const r = await vtry('vault.exportCsv');
    if (r && !r.cancelled) toast(`${vCount(r.count, 'entry', 'entries')} exported. Delete the file when you are done with it.`);
  }
  async function changePassword() {
    const cur = vSecret({ autofocus: true }), next = vSecret({}), again = vInput({ type: 'password' });
    const meter = vMeter();
    next.input.addEventListener('input', () => meter.rate(next.input.value));
    const done = await vDialog({
      title: 'Change master password', ok: 'Change',
      body: h('div', { class: 'v-fields' }, vField('Current master password', cur), vField('New master password', next, meter.el), vField('New master password again', again),
        h('p', {}, 'Backups you saved before keep opening with the old password.')),
      submit: async () => {
        if (next.input.value.length < 8) throw new Error('Use at least 8 characters.');
        if (next.input.value !== again.value) throw new Error('The two new passwords are not the same.');
        return vcall('vault.changePassword', { current: cur.input.value, next: next.input.value });
      },
    });
    if (done) toast('Master password changed');
  }

  listEl.append(loading());
  await reload();
}
