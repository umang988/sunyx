'use strict';
/* Clipboard history and text shortcuts. Uses the helpers from app.js (h, api, act, ask, toast, every, makeTable). */

// "now", "4 min", "14:32", "Tue", "3 Mar": short enough for the margin of the history.
function clipWhen(ms) {
  const s = (Date.now() - ms) / 1000, d = new Date(ms);
  if (s < 45) return 'now';
  if (s < 3570) return `${Math.round(s / 60)} min`;
  if (d.toDateString() === new Date().toDateString()) return d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
  return d.toLocaleDateString([], s < 6 * 86400 ? { weekday: 'short' } : { day: 'numeric', month: 'short' });
}
const plural = (n, word) => `${n.toLocaleString()} ${word}${n === 1 ? '' : 's'}`;
// A shortcut drawn as the keys you press for it.
const keycaps = (s) => h('span', { class: 'caps', 'aria-label': s }, [...s].map((c) => h('kbd', { 'aria-hidden': 'true' }, c)));
// What to tell the user when the background helper is not doing its job, or null.
function helperTrouble(agent, what, again, needsHook) {
  const why = agent.state === 'failed' ? agent.error : needsHook && agent.state === 'on' ? agent.hookError : '';
  if (!why) return null;
  return h('div', { class: 'note' }, h('span', {}, `${what} is not working: ${why}`),
    h('button', { class: 'btn sm', onclick: async () => { await act('helper.retry'); again(); } }, 'Try again'));
}

// The editor for one shortcut, new or existing. Resolves true once it is saved.
function shortcutDialog(cur = {}) {
  return new Promise((resolve) => {
    const trig = h('input', { type: 'text', value: cur.trigger || '', maxLength: 32, autocomplete: 'off', placeholder: 'email1' });
    const body = h('textarea', { rows: 5, maxLength: 4000, placeholder: 'you@example.com' });
    body.value = cur.text || '';
    trig.spellcheck = body.spellcheck = false;   // h() skips false, and these are not prose
    const err = h('p', { class: 'form-err', role: 'alert' });
    const saveBtn = h('button', { class: 'btn primary', onclick: async () => {
      saveBtn.disabled = true;
      try { await api('snip.save', { id: cur.id, trigger: trig.value, text: body.value }); d.close('ok'); }
      catch (e) { err.textContent = e.message; saveBtn.disabled = false; }
    } }, 'Save shortcut');
    trig.addEventListener('keydown', (e) => { if (e.key === 'Enter') { e.preventDefault(); body.focus(); } });
    body.addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.ctrlKey) saveBtn.click(); });
    const d = h('dialog', { class: 'ask form' },
      h('h2', {}, cur.id ? 'Edit shortcut' : 'New shortcut'),
      h('label', {}, h('span', {}, 'You type'), trig),
      h('p', { class: 'hint' }, 'No spaces. Pick something you would never type by accident: email1 is safe, mail is not.'),
      h('label', {}, h('span', {}, 'It becomes'), body),
      h('p', { class: 'hint' }, 'Line breaks are typed as Shift+Enter, so a chat app does not send the message halfway.'),
      err,
      h('div', { class: 'row' }, h('button', { class: 'btn', onclick: () => d.close() }, 'Cancel'), saveBtn));
    d.addEventListener('close', () => { api('snip.editing', { on: false }).catch(() => {}); d.remove(); resolve(d.returnValue === 'ok'); });
    document.body.append(d); d.showModal();
    api('snip.editing', { on: true }).catch(() => {});
    (cur.trigger ? body : trig).focus();
  });
}

// --------------------------------------------------------------- clipboard
function clipboardPage(root) {
  let q = '', only = 'all', seen = 0, asked = 0, last = null;
  const list = h('div', { class: 'clips' });
  const trouble = h('div');
  const rec = h('input', { type: 'checkbox', checked: true, onchange: async () => {
    if (!await act('clip.record', { on: rec.checked }, rec.checked ? 'Recording what you copy' : 'Recording paused')) rec.checked = !rec.checked;
    refresh(true);
  } });
  const clearBtn = h('button', { class: 'btn', onclick: async () => {
    if (await ask({ title: 'Clear the clipboard history?', text: 'Everything you have not pinned is removed from Sunyx. What is on the Windows clipboard right now stays there.', ok: 'Clear history' })
      && await act('clip.clear', {}, 'History cleared')) refresh(true);
  } }, 'Clear history');
  const foot = h('div', { class: 'sub clip-foot' });

  const copy = async (c) => { if (await act('clip.copy', { id: c.id }, c.kind === 'image' ? 'Picture copied. Paste it anywhere.' : 'Copied. Paste it anywhere.')) refresh(true); };
  const row = (c) => {
    const body = c.kind === 'image'
      ? h('span', { class: 'clip-pic' }, h('img', { src: c.thumb, alt: 'Copied picture' }), h('span', { class: 'clip-meta' }, `Picture, ${c.w} × ${c.h}, ${fmtBytes(c.bytes)}`))
      : [h('span', { class: 'clip-text' }, c.preview), c.len > 160 || c.lines > 3 ? h('span', { class: 'clip-meta' }, `${c.lines > 1 ? `${plural(c.lines, 'line')}, ` : ''}${plural(c.len, 'character')}`) : null];
    return h('div', { class: 'clip' + (c.pinned ? ' pinned' : '') },
      h('span', { class: 'clip-when', title: new Date(c.at).toLocaleString() }, c.pinned ? 'Pinned' : clipWhen(c.at)),
      h('button', { class: 'clip-body', title: 'Copy', onclick: () => copy(c) }, body),
      h('span', { class: 'clip-acts' },
        h('button', { class: 'btn sm', onclick: () => copy(c) }, 'Copy'),
        h('button', { class: 'btn sm', onclick: async () => { if (await act('clip.pin', { id: c.id, on: !c.pinned }, c.pinned ? 'Unpinned' : 'Pinned. It stays when the history is cleared.')) refresh(true); } }, c.pinned ? 'Unpin' : 'Pin'),
        c.kind === 'text' && c.len <= 4000 ? h('button', { class: 'btn sm', title: 'Type a short word to get this text', onclick: async () => {
          try { if (await shortcutDialog({ text: await api('clip.text', { id: c.id }) })) toast('Shortcut saved'); } catch (e) { toast(e.message, true); }
        } }, 'Make shortcut') : null,
        h('button', { class: 'btn sm danger', onclick: async () => { if (await act('clip.remove', { id: c.id })) refresh(true); } }, 'Delete')));
  };
  const draw = (r) => {
    last = r; rec.checked = r.rec;
    clearBtn.disabled = !r.total;
    trouble.replaceChildren(r.rec ? helperTrouble(r.agent, 'Watching the clipboard', () => refresh(true)) : null);
    const empty = q.trim() ? `Nothing you copied contains “${q.trim()}”. Pictures are not searched.`
      : only === 'pinned' ? 'Nothing is pinned. Pin an item to keep it when the history is cleared.'
      : !r.rec ? 'Recording is off, so nothing is being added.'
      : 'Nothing here yet. Copy some text or a picture in any app and it shows up in this list.';
    list.replaceChildren(...(r.items.length ? r.items.map(row) : [h('div', { class: 'empty' }, empty)]));
    foot.textContent = (r.saved ? 'The history stays on this PC, saved in a form only your Windows account can read.' : 'The history is kept only until Sunyx quits.')
      + ' Passwords copied from a password manager are left out. The newest 200 texts and 20 pictures are kept; pinned items stay until you delete them.';
  };
  // force: ask for the list even if the app says nothing changed (the search or filter did).
  async function refresh(force) {
    const mine = ++asked;
    const r = await api('clip.list', { q, pinned: only === 'pinned', ver: force ? 0 : seen });
    if (mine !== asked) return;
    seen = r.ver;
    if (!r.same) draw(r);
    else if (last) {   // only the clock moved on
      const rows = last.items.filter((x) => !x.pinned);
      list.querySelectorAll('.clip:not(.pinned) .clip-when').forEach((el, i) => { if (rows[i]) el.textContent = clipWhen(rows[i].at); });
    }
  }
  root.append(
    h('div', { class: 'toolbar' },
      h('input', { type: 'text', placeholder: 'Search what you copied…', oninput: (e) => { q = e.target.value; refresh(true); } }),
      seg([['all', 'All'], ['pinned', 'Pinned']], only, (v) => { only = v; refresh(true); }),
      h('span', { class: 'grow' }),
      h('label', { class: 'chk' }, rec, 'Record what I copy'), clearBtn),
    trouble, list, foot);
  every(1000, () => refresh(false));
}

// ---------------------------------------------------------- text shortcuts
function shortcutsPage(root) {
  let shown = '', cur = null;
  const status = h('span', { class: 'pill' });
  const trouble = h('div');
  const onOff = seg([[false, 'Off'], [true, 'On']], true, async (v) => { try { draw(await api('snip.enable', { on: v })); } catch (e) { toast(e.message, true); return false; } });
  const edit = async (r) => { if (await shortcutDialog(r)) { toast('Shortcut saved'); load(); } };
  const table = makeTable([
    { t: 'You type', v: (r) => r.trigger, r: (r) => keycaps(r.trigger), tip: (r) => r.trigger },
    { t: 'It becomes', v: (r) => r.text, r: (r) => h('span', { class: 'snip-text' }, r.text.replace(/\n/g, ' ↵ ')), tip: (r) => r.text },
    { t: '', r: (r) => h('span', { class: 'row', style: 'justify-content:flex-end;flex-wrap:nowrap' },
      h('button', { class: 'btn sm', onclick: () => edit(r) }, 'Edit'),
      h('button', { class: 'btn sm danger', onclick: async () => {
        if (await ask({ title: `Delete the shortcut “${r.trigger}”?`, text: 'Typing it will no longer be replaced.', ok: 'Delete shortcut' }) && await act('snip.remove', { id: r.id }, 'Shortcut deleted')) load();
      } }, 'Delete')) },
  ], { text: (r) => `${r.trigger} ${r.text}`, empty: 'No shortcuts yet. Add one: for example email1 for your email address.' });
  table.el.classList.add('snips');
  // Shown until the first shortcut exists: the most common one, set up in one step.
  const email = h('input', { type: 'text', inputMode: 'email', autocomplete: 'email', placeholder: 'you@example.com', 'aria-label': 'Your email address',
    onkeydown: (e) => { if (e.key === 'Enter') addEmail(); } });
  email.spellcheck = false;
  const addEmail = async () => {
    try { draw(await api('snip.save', { trigger: 'email1', text: email.value.trim() })); toast('Saved. Type email1 in any app to get your address.'); }
    catch (e) { toast(e.message, true); }
  };
  const starter = h('div', { class: 'card snip-start' }, h('h3', {}, 'Start with your email address'),
    h('p', {}, 'Save it here, then type email1 anywhere and it turns into your address.'),
    h('div', { class: 'row' }, email, h('button', { class: 'btn primary', onclick: addEmail }, 'Save as email1')));
  const start = h('div');
  const tryBox = h('input', { type: 'text', autocomplete: 'off', placeholder: 'Type a shortcut. It changes as soon as you finish it.' });
  tryBox.spellcheck = false;

  function draw(r) {
    cur = r;
    const key = JSON.stringify(r);
    if (key === shown) return;
    shown = key;
    onOff.set(r.on);
    table.set(r.items);
    start.replaceChildren(r.items.length ? null : starter);
    table.el.hidden = !r.items.length;   // the starter says it better than an empty table
    const a = r.agent, live = r.on && r.items.length > 0;
    const [label, cls] = !r.on ? ['Off', ''] : !r.items.length ? ['Nothing to replace yet', '']
      : a.state === 'on' && a.hook ? ['Working in every app', 'ok'] : a.state === 'failed' || a.hookError ? ['Not working', 'bad'] : ['Starting…', ''];
    status.className = 'pill ' + cls; status.textContent = label;
    trouble.replaceChildren(live ? helperTrouble(a, 'Replacing shortcuts', load, true) : null);
  }
  async function load() { draw(await api('snip.list')); }

  root.append(
    h('div', { class: 'toolbar' }, searchBox(table, 'Search shortcuts…'), h('span', { class: 'grow' }), status, onOff,
      h('button', { class: 'btn primary', onclick: () => edit({}) }, 'New shortcut')),
    trouble, start, table.el,
    h('div', { class: 'card snip-try' }, h('h3', {}, 'Try one here'), tryBox),
    h('div', { class: 'sub clip-foot' },
      'A shortcut is replaced the moment its last letter is typed, in any app. One that starts with a letter or digit is left alone at the end of a longer word, so email1 does nothing inside myemail1. ',
      'To notice shortcuts, Sunyx watches the keys you press and remembers only the last few characters; nothing typed is saved or sent anywhere.',
      state.admin ? null : ' Apps that run as administrator are out of reach unless Sunyx runs as administrator too.'));
  every(2000, load);
}
