'use strict';
/* Sunyx UI. All text coming from the system is inserted via textContent (h()), never innerHTML. */

// ------------------------------------------------------------------ helpers
const $ = (s) => document.querySelector(s);
function h(tag, attrs, ...kids) {
  const e = document.createElement(tag);
  for (const [k, v] of Object.entries(attrs || {})) {
    if (v == null || v === false) continue;
    if (k.startsWith('on')) e.addEventListener(k.slice(2), v);
    else if (k === 'class') e.className = v;
    else if (k === 'style') e.style.cssText = v;
    else if (k in e) e[k] = v;
    else e.setAttribute(k, v === true ? '' : v);
  }
  e.append(...kids.flat(Infinity).filter((k) => k != null && k !== false));
  return e;
}
// The browser's own append()/replaceChildren() print null as the text "null". Pages hand them
// `condition ? element : null` just as they do to h(), so make them skip empty values the same way.
for (const method of ['append', 'prepend', 'replaceChildren']) {
  const native = Element.prototype[method];
  Element.prototype[method] = function (...kids) { return native.apply(this, kids.filter((k) => k != null && k !== false)); };
}
const fmtBytes = (b, d = 1) => {
  if (b == null || isNaN(b)) return '–';
  const u = ['B', 'KB', 'MB', 'GB', 'TB']; let i = 0; b = Number(b);
  while (b >= 1024 && i < u.length - 1) { b /= 1024; i++; }
  return `${b.toFixed(i ? d : 0)} ${u[i]}`;
};
const fmtDur = (s) => { s = Math.floor(s); const d = Math.floor(s / 86400), hh = Math.floor((s % 86400) / 3600), m = Math.floor((s % 3600) / 60); return d ? `${d}d ${hh}h` : hh ? `${hh}h ${m}m` : `${m}m`; };
const pct = (v) => `${Math.round(v * 100)}%`;

function toast(msg, err) {
  const t = h('div', { class: 'toast' + (err ? ' err' : '') }, msg);
  $('#toasts').append(t);
  setTimeout(() => t.remove(), err ? 7000 : 3500);
}
const api = (name, args) => window.lh.call(name, args);
// Runs an action, shows a toast for success/failure, returns true on success.
async function act(name, args, okMsg) {
  try { await api(name, args); if (okMsg) toast(okMsg); return true; }
  catch (e) {
    const denied = /access|denied|privilege|elevat|administrator/i.test(e.message);
    toast(e.message + (denied && !state.admin ? ' — restart as administrator to do this.' : ''), true);
    return false;
  }
}

const state = { admin: false, settings: {}, page: null, onBattery: false };
let timers = [];
let navToken = 0;
// Changes the app reports by itself (lh.on): the brightness keys, Fn+Q and the Windows power mode. The page on show
// sets a handler for each in `pushed`; power.watch asks the app to start listening (it stops when the window hides).
const PUSHED = ['power.brightness', 'legion.fanMode', 'power.overlay'];
let pushed = {};
if (window.lh && lh.on) for (const ev of PUSHED) lh.on(ev, (d) => { const fn = pushed[ev]; if (fn) fn(d); });
function hearPushed(fn) { for (const ev of PUSHED) pushed[ev] = (d) => fn(ev, d); api('power.watch').catch(() => {}); }
function every(ms, fn) {
  const token = navToken; let busy = false;
  const runOnce = async () => {
    if (busy || document.hidden || token !== navToken) return;
    busy = true;
    try { await fn(); } catch (e) { console.warn(e); }
    busy = false;
  };
  runOnce();
  timers.push(setInterval(runOnce, ms));
}

function spark(canvas, series, max) {
  const dpr = window.devicePixelRatio || 1, w = canvas.clientWidth, ht = canvas.clientHeight;
  if (!w) return;
  canvas.width = w * dpr; canvas.height = ht * dpr;
  const c = canvas.getContext('2d'); c.scale(dpr, dpr);
  const m = max || Math.max(1, ...series.flatMap((s) => s.data)) * 1.15;
  const N = 60;
  for (const s of series) {
    if (s.data.length < 2) continue;
    c.beginPath();
    s.data.forEach((v, i) => { const x = w - (s.data.length - 1 - i) * (w / (N - 1)), y = ht - 2 - (Math.min(v, m) / m) * (ht - 6); i ? c.lineTo(x, y) : c.moveTo(x, y); });
    c.strokeStyle = s.color; c.lineWidth = 1.8; c.lineJoin = 'round'; c.stroke();
    c.lineTo(w, ht); c.lineTo(w - (s.data.length - 1) * (w / (N - 1)), ht); c.closePath();
    c.globalAlpha = 0.13; c.fillStyle = s.color; c.fill(); c.globalAlpha = 1;
  }
}
const push = (a, v) => { a.push(v); if (a.length > 60) a.shift(); };

function makeTable(cols, opts = {}) {
  let rows = [], sortI = opts.sort ?? 0, dir = opts.dir ?? 1, filter = '';
  const tbody = h('tbody');
  const ths = cols.map((c, i) => h('th', { class: c.num ? 'num' : '', onclick: () => { if (!c.v) return; if (sortI === i) dir = -dir; else { sortI = i; dir = c.num ? -1 : 1; } render(); } }, c.t));
  const el = h('div', { class: 'tablewrap' }, h('table', {}, h('thead', {}, h('tr', {}, ths)), tbody));
  function render() {
    let rs = rows;
    if (filter) { const f = filter.toLowerCase(); rs = rs.filter((r) => opts.text(r).toLowerCase().includes(f)); }
    const c = cols[sortI];
    if (c && c.v) rs = [...rs].sort((a, b) => { const x = c.v(a), y = c.v(b); return (typeof x === 'string' ? x.localeCompare(String(y), undefined, { sensitivity: 'base' }) : (x > y ? 1 : x < y ? -1 : 0)) * dir; });
    ths.forEach((th, i) => { th.dataset.sort = i === sortI ? (dir > 0 ? 'asc' : 'desc') : ''; });
    if (!rs.length) tbody.replaceChildren(h('tr', {}, h('td', { colSpan: cols.length, class: 'empty' }, opts.empty || 'Nothing to show')));
    // A row the backend tagged as sensitive (r.risk) carries its colour: see "risk" below.
    else tbody.replaceChildren(...rs.slice(0, 1500).map((r) => h('tr', { class: r.risk ? `risk-${r.risk}` : null }, cols.map((c2) => { const v = c2.r ? c2.r(r) : c2.v(r); return h('td', { class: c2.num ? 'num' : '', title: c2.tip ? c2.tip(r) : typeof v === 'string' ? v : null }, v ?? ''); }))));
    if (opts.onCount) opts.onCount(rs.length);
  }
  return { el, set(r) { rows = r; render(); }, filter(f) { filter = f; render(); }, get rows() { return rows; } };
}
const loading = (txt) => h('div', { class: 'empty' }, h('span', { class: 'spin' }), txt || 'Loading…');
const searchBox = (table, ph) => h('input', { type: 'text', placeholder: ph || 'Search…', oninput: (e) => table.filter(e.target.value) });
const adminNote = (what) => state.admin ? null : h('div', { class: 'note' }, h('span', {}, `${what} needs administrator rights.`), h('button', { class: 'btn sm', onclick: () => act('app.relaunchAdmin') }, 'Restart as admin'));
function seg(options, current, onPick) {
  const el = h('div', { class: 'seg' });
  const draw = (cur) => el.replaceChildren(...options.map(([val, label]) => h('button', { type: 'button', class: val === cur ? 'on' : '', onclick: async () => { if (await onPick(val) !== false) draw(val); } }, label)));
  draw(current); el.set = draw;
  return el;
}

// -------------------------------------------------------------------- risk
// What is sensitive is decided in the backend (src/guard.js), which tags the rows it lists:
//   risk 'protected'  red and locked: the action is not offered at all
//   risk 'caution'    amber: allowed after a warning that shows `why`
// The UI shows that verdict and collects the confirmation. Only a call made right after
// one carries ack: true, and without it the backend refuses anything sensitive.
const svgIcon = (paths) => { const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); s.setAttribute('viewBox', '0 0 24 24'); s.innerHTML = paths; return s; };
const RISK = {
  protected: { label: 'Protected', cls: 'bad', icon: '<rect x="5" y="11" width="14" height="9" rx="2"/><path d="M8 11V8a4 4 0 0 1 8 0v3"/>' },
  caution: { label: 'Sensitive', cls: 'warn', icon: '<path d="M12 4 2.5 20h19z"/><path d="M12 10.5v4M12 17.3v.2"/>' },
};

// A question in a modal dialog; resolves true when the user confirms. Focus starts on
// Cancel and Esc cancels. With cancel: null it is a notice with a single button.
function ask({ title, text, why, risk, ok = 'Continue', cancel = 'Cancel' }) {
  return new Promise((resolve) => {
    const d = h('dialog', { class: 'ask ' + (risk || '') },
      h('h2', {}, risk ? svgIcon(RISK[risk].icon) : null, title),
      text ? h('p', {}, text) : null,
      why ? h('p', { class: 'why' }, why) : null,
      h('div', { class: 'row' },
        cancel ? h('button', { class: 'btn', onclick: () => d.close() }, cancel) : null,
        h('button', { class: 'btn ' + (risk === 'caution' ? 'warn' : 'primary'), onclick: () => d.close('ok') }, ok)));
    d.addEventListener('close', () => { d.remove(); resolve(d.returnValue === 'ok'); });
    document.body.append(d); d.showModal();
  });
}
const explain = (r, name) => ask({ title: `${name} is ${RISK[r.risk].label.toLowerCase()}`, why: r.why, risk: r.risk, ok: 'OK', cancel: null });
// Confirms a change to row r: a protected row only explains itself, a sensitive one warns first.
async function sure(r, name, q) {
  if (r.risk === 'protected') { await explain(r, name); return false; }
  return ask({ ...q, why: r.why, risk: r.risk });
}
// The coloured tag beside a name. Clicking it says why.
const riskTag = (r, name) => (r.risk ? h('button', { class: `pill risk ${RISK[r.risk].cls}`, title: r.why, onclick: () => explain(r, name) }, svgIcon(RISK[r.risk].icon), RISK[r.risk].label) : null);
// A name cell: the name shortens when the column is tight, the tag always stays readable.
const named = (r, name, ...kids) => h('span', { class: 'named' }, h('span', {}, ...kids), riskTag(r, name));
// One line above a list saying what the colours mean there.
const riskLegend = (locked, asks) => h('div', { class: 'legend' },
  locked ? h('span', {}, h('i', { class: 'bad' }), h('b', {}, 'Protected'), ` ${locked}`) : null,
  h('span', {}, h('i', { class: 'warn' }), h('b', {}, 'Sensitive'), ` ${asks}`));

// ---------------------------------------------------------------- dashboard
const hist = { cpu: [], mem: [], gpu: [], rx: [], tx: [] };
let lastNet = null;
const FAN_MODES = { 1: 'Quiet', 2: 'Balanced', 3: 'Performance', 224: 'Extreme', 255: 'Custom' };

function dashboard(root) {
  const el = {};
  const card = (key, title, cls, ...body) => (el[key] = h('div', { class: 'card ' + (cls || '') }, h('h3', {}, title), ...body));
  const big = (k) => (el[k] = h('div', { class: 'big' }, '–'));
  const sub = (k) => (el[k] = h('div', { class: 'sub' }, ' '));
  const cv = (k) => (el[k] = h('canvas', { class: 'spark' }));
  const lap = buildLaptop();
  root.append(lap.el);
  api('sys.info').then((d) => lap.update('info', d), () => {});
  api('net.info').then((d) => lap.update('net', d), () => {});
  api('power.batteryHealth').then((d) => lap.update('health', d), () => {});
  api('power.state').then((d) => lap.update('power', d), () => {});
  every(6000, async () => lap.update('overlay', await api('power.overlay')));
  hearPushed((ev, d) => {
    if (ev === 'legion.fanMode') lap.merge('legion', { fanMode: d.mode });
    else if (ev === 'power.overlay') lap.update('overlay', d);
  });
  root.append(h('div', { class: 'grid' },
    card('cCpu', 'Processor', '', big('cpu'), sub('cpuSub'), cv('cpuCv'), (el.cores = h('div', { class: 'cores' }))),
    card('cMem', 'Memory', '', big('mem'), sub('memSub'), cv('memCv')),
    card('cGpu', 'Graphics', '', big('gpu'), sub('gpuSub'), cv('gpuCv')),
    card('cBat', 'Battery', '', big('bat'), sub('batSub'), (el.batBar = h('div', { class: 'bar' }, h('i'))), sub('batSub2')),
    card('cNet', 'Network', '', big('net'), sub('netSub'), cv('netCv')),
    card('cThermal', 'Thermals & fans', '', (el.thermal = h('div', {}, h('div', { class: 'sub' }, state.admin ? 'Reading sensors…' : 'CPU/GPU temperature, fan speed and Legion performance mode need administrator rights.')))),
    card('cDisk', 'Storage', 'span6', (el.disks = h('div', {}, loading()))),
    card('cQuick', 'Quick actions', 'span6', h('div', { class: 'row' },
      ...[['lock', 'Lock'], ['screenoff', 'Screen off'], ['sleep', 'Sleep']].map(([a, l]) => h('button', { class: 'btn', onclick: () => act('power.session', { action: a }) }, l)),
      h('button', { class: 'btn', onclick: () => act('tools.open', { id: 'taskmgr' }) }, 'Task Manager'),
      h('button', { class: 'btn', onclick: () => go('storage') }, 'Clean junk'),
      h('button', { class: 'btn', onclick: () => go('apps') }, 'Check updates')),
      (el.quickSub = h('div', { class: 'sub', style: 'margin-top:12px' }, '')))));
  if (!state.admin) el.thermal.append(h('button', { class: 'btn sm', style: 'margin-top:10px', onclick: () => act('app.relaunchAdmin') }, 'Restart as admin'));

  every(1500, async () => {
    const d = await api('sys.live');
    lap.update('live', d);
    push(hist.cpu, d.cpu * 100); push(hist.mem, (1 - d.memFree / d.memTotal) * 100);
    el.cpu.replaceChildren(pct(d.cpu));
    el.cpuSub.textContent = `${d.cores.length} threads · ${(d.speed / 1000).toFixed(2)} GHz · up ${fmtDur(d.uptime)}`;
    if (el.cores.children.length !== d.cores.length) el.cores.replaceChildren(...d.cores.map(() => h('i')));
    d.cores.forEach((v, i) => { el.cores.children[i].style.height = `${Math.max(6, v * 100)}%`; });
    el.mem.replaceChildren(fmtBytes(d.memTotal - d.memFree), h('small', {}, `/ ${fmtBytes(d.memTotal, 0)}`));
    el.memSub.textContent = `${pct(1 - d.memFree / d.memTotal)} in use · ${fmtBytes(d.memFree)} free`;
    spark(el.cpuCv, [{ data: hist.cpu, color: '#ff3d6e' }], 100);
    spark(el.memCv, [{ data: hist.mem, color: '#ffbe28' }], 100);
  });

  let gpuOnce = false;
  const pollGpu = async () => {
    try {
      const g = await api('sys.gpu');
      lap.update('gpu', g);
      push(hist.gpu, g.util || 0);
      el.gpu.replaceChildren(`${g.util ?? 0}%`, h('small', {}, g.temp != null ? `${Math.round(g.temp)}°C` : ''));
      el.gpuSub.textContent = `${g.name.replace(/NVIDIA |GeForce /g, '')} · ${fmtBytes(g.memUsed * 1048576)} / ${fmtBytes(g.memTotal * 1048576, 0)}${g.power != null ? ` · ${g.power.toFixed(0)} W` : ''}`;
      spark(el.gpuCv, [{ data: hist.gpu, color: '#28f08c' }], 100);
    } catch { el.gpu.replaceChildren('–'); el.gpuSub.textContent = 'NVIDIA GPU not available (nvidia-smi failed)'; }
  };
  every(3000, async () => {
    // Querying the dGPU keeps it awake, so on battery we only sample once unless asked.
    if (state.onBattery && gpuOnce) {
      if (!el.gpuPause) { el.gpuPause = h('button', { class: 'btn sm', onclick: pollGpu }, 'Refresh'); el.cGpu.querySelector('h3').append(el.gpuPause); el.gpuSub.textContent += ' · paused on battery'; }
      return;
    }
    if (el.gpuPause) { el.gpuPause.remove(); el.gpuPause = null; }
    gpuOnce = true; await pollGpu();
  });

  every(5000, async () => {
    const d = await api('sys.slow');
    lap.update('slow', d);
    const b = d.battery;
    if (b) {
      const charging = !!d.ac; state.onBattery = !charging;
      const rate = charging ? d.charge : d.discharge;
      el.bat.replaceChildren(`${b.pct}%`, h('small', {}, charging ? (rate > 0 ? 'charging' : 'plugged in') : 'on battery'));
      let eta = '';
      if (!charging && d.discharge > 0 && d.remaining) eta = ` · ~${fmtDur((d.remaining / d.discharge) * 3600)} left`;
      else if (charging && d.charge > 0 && d.full && d.remaining) eta = ` · full in ~${fmtDur(((d.full - d.remaining) / d.charge) * 3600)}`;
      el.batSub.textContent = (rate > 0 ? `${(rate / 1000).toFixed(1)} W ${charging ? 'in' : 'draw'}` : 'Idle') + eta;
      const bar = el.batBar.firstChild; bar.style.width = `${b.pct}%`; bar.className = b.pct <= 20 ? 'bad' : b.pct <= 40 ? 'warn' : ''; bar.style.background = b.pct > 40 ? 'var(--ok)' : '';
      if (d.full) el.batSub2.textContent = `Full charge capacity ${(d.full / 1000).toFixed(1)} Wh`;
    } else { el.bat.replaceChildren('–'); el.batSub.textContent = 'No battery detected'; }

    const tot = (d.net || []).reduce((a, n) => ({ rx: a.rx + n.rx, tx: a.tx + n.tx }), { rx: 0, tx: 0 });
    if (lastNet && d.time > lastNet.time) {
      const dt = (d.time - lastNet.time) / 1000, rx = Math.max(0, (tot.rx - lastNet.rx) / dt), tx = Math.max(0, (tot.tx - lastNet.tx) / dt);
      push(hist.rx, rx); push(hist.tx, tx);
      el.net.replaceChildren(`↓ ${fmtBytes(rx)}/s`);
      el.netSub.textContent = `↑ ${fmtBytes(tx)}/s`;
      spark(el.netCv, [{ data: hist.rx, color: '#28beff' }, { data: hist.tx, color: '#9a6bff' }]);
    }
    lastNet = { ...tot, time: d.time };

    el.disks.replaceChildren(...(d.drives || []).map((v) => {
      const used = 1 - v.free / v.size;
      return h('div', { style: 'margin-bottom:10px' },
        h('div', { class: 'row between' }, h('span', {}, `${v.d} ${v.label || ''}`), h('span', { class: 'dim' }, `${fmtBytes(v.free)} free of ${fmtBytes(v.size, 0)}`)),
        h('div', { class: 'bar' }, h('i', { class: used > 0.9 ? 'bad' : used > 0.75 ? 'warn' : '', style: `width:${used * 100}%` })));
    }));
  });

  if (state.admin) every(5000, async () => {
    const l = await api('legion.status');
    lap.update('legion', l);
    const fans = (l.fans || []).filter((f) => f != null);
    el.thermal.replaceChildren(
      h('div', { class: 'big' }, l.cpuTemp != null ? `${l.cpuTemp}°` : '–', h('small', {}, 'CPU'), '  ', l.gpuTemp != null ? `${l.gpuTemp}°` : '–', h('small', {}, 'GPU')),
      h('div', { class: 'sub' }, fans.length ? `Fans ${fans.map((f) => `${f} RPM`).join(' · ')}` : 'Fan speed not reported'),
      h('div', { class: 'sub' }, `Mode: ${FAN_MODES[l.fanMode] || (l.fanMode != null ? `#${l.fanMode}` : 'unknown')}`));
  });
}

// ------------------------------------------------------------------- power
// The modes, the screen brightness and the session keys are on the deck (power.js). The cards under it hold the rest.
async function power(root) {
  const deck = buildPowerDeck();
  const cards = h('div', {}, loading());
  root.append(adminNote('Changing the thermal mode'), deck.el, cards);
  every(5000, async () => deck.update('slow', await api('sys.slow')));
  every(6000, async () => deck.update('overlay', await api('power.overlay')));
  hearPushed(deck.pushed);

  // Legion firmware switches. One reading feeds both the deck and this card.
  const legionBody = h('div', {}, state.admin ? loading('Reading Legion firmware…')
    : h('div', { class: 'sub' }, 'Display OverDrive, the Windows key lock and the touchpad lock are set through Lenovo firmware, which needs administrator rights.'));
  let drawn = '';
  const loadLegion = async () => {
    let l;
    try { l = await api('legion.status'); }
    catch (e) {
      deck.update('legion', { error: e.message }); drawn = '';
      legionBody.replaceChildren(h('div', { class: 'sub' }, `Legion firmware interface unavailable: ${e.message}`));
      return;
    }
    deck.update('legion', l);
    const sig = JSON.stringify([l.od, l.winKey, l.touchpad, l.igpu, l.gsync]);
    if (sig === drawn) return;   // nothing changed: leave the switches alone, one may be about to be clicked
    drawn = sig;
    // Giving `why` marks a switch as sensitive: it is tagged and asks before it changes.
    const toggle = (label, method, cur, hint, why) => cur == null ? null : h('div', { class: 'row between', style: 'margin-bottom:10px' },
      h('span', { class: 'named' }, h('span', {}, label, h('span', { class: 'dim' }, hint ? `  ${hint}` : '')), why ? riskTag({ risk: 'caution', why }, label) : null),
      seg([[0, 'Off'], [1, 'On']], cur, async (v) => {
        if (why && !await ask({ title: `Change ${label.toLowerCase()}?`, why, risk: 'caution', ok: 'Change' })) return false;
        if (!await act('legion.set', { method, value: v }, `${label} updated`)) return false;
        setTimeout(loadLegion, 600);
      }));
    const switches = [
      toggle('Display OverDrive', 'SetODStatus', l.od),
      toggle('Windows key lock', 'SetWinKeyStatus', l.winKey, '(raw firmware flag)'),
      toggle('Touchpad lock', 'SetTPStatus', l.touchpad, '(raw firmware flag)', 'The built-in touchpad can stop responding. Have a mouse connected, or be ready to switch this back with the keyboard (Tab and Space).'),
    ].filter(Boolean);
    const flags = [l.igpu != null ? `GPU mode flag ${l.igpu}` : '', l.gsync != null ? `G-Sync flag ${l.gsync}` : ''].filter(Boolean);
    legionBody.replaceChildren(...(switches.length ? switches : [h('div', { class: 'sub' }, 'This laptop does not offer these switches.')]),
      flags.length ? h('div', { class: 'sub' }, flags.join(' · ')) : null);
  };
  if (state.admin) every(5000, loadLegion);

  let [st, health] = await Promise.all([api('power.state'), api('power.batteryHealth').catch(() => null)]);
  deck.update('power', st); deck.update('health', health);

  // Power plans
  const refreshPlans = async () => { st = await api('power.state'); deck.update('power', st); planBox.replaceChildren(...planButtons(st.plans)); };
  const planButtons = (plans) => plans.map((p) => h('button', { class: 'btn' + (p.active ? ' primary' : ''), onclick: async () => { if (await act('power.setPlan', { guid: p.guid }, `Power plan: ${p.name}`)) refreshPlans(); } }, p.name));
  const planBox = h('div', { class: 'row' }, planButtons(st.plans));

  // Screen and sleep timers
  const mins = [1, 2, 3, 5, 10, 15, 20, 30, 45, 60, 120, 180, 0];
  const tsel = (what, source, cur) => {
    const opts = [...new Set([...mins, Math.round(cur ?? 0)])].sort((a, b) => (a === 0) - (b === 0) || a - b);
    return h('select', { onchange: async (e) => {
      const minutes = Number(e.target.value);
      if (!await act('power.setTimeout', { what, source, minutes }, 'Timeout updated')) return;
      if (st[what]) { st[what][source] = minutes; deck.update('power', st); }   // the deck quotes these beside the brightness
    } }, opts.map((m) => h('option', { value: String(m), selected: m === Math.round(cur ?? -1) }, m === 0 ? 'Never' : m >= 60 ? `${m / 60} h` : `${m} min`)));
  };

  // Battery health
  const wear = health && health.design ? health.full / health.design : null;

  cards.replaceChildren(h('div', { class: 'grid' },
    h('div', { class: 'card span6' }, h('h3', {}, 'Legion switches'), legionBody),
    h('div', { class: 'card span6' }, h('h3', {}, 'Power plan'), planBox,
      h('div', { class: 'sub', style: 'margin-top:10px' }, 'A plan is the full set of Windows power settings. The power mode on the deck works on top of the plan.')),
    h('div', { class: 'card span6' }, h('h3', {}, 'Screen and sleep timers'),
      h('div', { class: 'kv', style: 'grid-template-columns:1fr max-content max-content;align-items:center' },
        h('span', {}), h('span', { class: 'dim' }, 'Plugged in'), h('span', { class: 'dim' }, 'On battery'),
        h('span', {}, 'Turn screen off after'), tsel('screen', 'ac', st.screen?.ac), tsel('screen', 'dc', st.screen?.dc),
        h('span', {}, 'Sleep after'), tsel('sleep', 'ac', st.sleep?.ac), tsel('sleep', 'dc', st.sleep?.dc))),
    h('div', { class: 'card span6' }, h('h3', {}, 'Battery health', h('button', { class: 'btn sm', onclick: () => act('power.batteryReport', {}, 'Opening battery report…') }, 'Full report')),
      health ? [
        h('div', { class: 'big' }, wear != null ? pct(Math.min(1, wear)) : '–', h('small', {}, 'of original capacity')),
        h('div', { class: 'bar' }, h('i', { class: wear < 0.6 ? 'bad' : wear < 0.8 ? 'warn' : '', style: `width:${Math.min(100, (wear || 0) * 100)}%;${wear >= 0.8 ? 'background:var(--ok)' : ''}` })),
        h('div', { class: 'sub' }, `${(health.full / 1000).toFixed(1)} Wh now · ${(health.design / 1000).toFixed(1)} Wh design${health.cycles ? ` · ${health.cycles} cycles` : ''}${health.chem ? ` · ${health.chem}` : ''}`),
      ] : h('div', { class: 'sub' }, 'No battery information available.'))));
}

// --------------------------------------------------------------- processes
function processes(root) {
  let grouped = true, raw = [];
  const count = h('span', { class: 'dim' });
  const kill = async (r) => {
    if (await sure(r, r.n, { title: `End ${r.n}${r.ids.length > 1 ? ` (${r.ids.length} processes)` : ''}?`, text: 'Unsaved data in it will be lost.', ok: 'End' })
      && await act('proc.kill', { ids: r.ids, ack: true }, `Ended ${r.n}`)) refresh();
  };
  const table = makeTable([
    { t: 'Name', v: (r) => r.n, r: (r) => named(r, r.n, r.n, r.ids.length > 1 ? h('span', { class: 'dim' }, `  ×${r.ids.length}`) : null), tip: (r) => r.n },
    { t: 'CPU', num: true, v: (r) => r.pct, r: (r) => `${r.pct.toFixed(1)}%` },
    { t: 'Memory', num: true, v: (r) => r.ws, r: (r) => fmtBytes(r.ws) },
    { t: 'PID', num: true, v: (r) => r.ids[0], r: (r) => r.ids.length > 1 ? '' : String(r.ids[0]) },
    { t: 'Window / path', v: (r) => r.t || r.p || '', r: (r) => h('span', { class: r.t ? '' : 'dim' }, r.t || r.p || '') },
    { t: '', r: (r) => h('span', { class: 'row', style: 'justify-content:flex-end;flex-wrap:nowrap' }, r.p ? h('button', { class: 'btn sm', onclick: () => act('shell.reveal', { file: r.p }) }, 'Locate') : null,
      r.risk === 'protected' ? null : h('button', { class: 'btn sm ' + (r.risk ? 'warn' : 'danger'), onclick: () => kill(r) }, 'End')) },
  ], { sort: 2, dir: -1, text: (r) => `${r.n} ${r.t || ''} ${r.p || ''}`, onCount: (n) => { count.textContent = `${n} shown`; } });
  const show = () => {
    if (!grouped) return table.set(raw.map((p) => ({ ...p, ws: p.ws || 0, ids: [p.id] })));
    const m = new Map();
    for (const p of raw) {
      const g = m.get(p.n) || { n: p.n, pct: 0, ws: 0, ids: [], p: p.p, t: '' }; g.pct += p.pct; g.ws += p.ws || 0; g.ids.push(p.id); g.t = g.t || p.t; g.p = g.p || p.p; m.set(p.n, g);
      // A group is as sensitive as its most sensitive process.
      if (p.risk && g.risk !== 'protected' && (p.risk === 'protected' || !g.risk)) { g.risk = p.risk; g.why = p.why; }
    }
    table.set([...m.values()]);
  };
  const refresh = async () => { raw = await api('proc.list'); show(); };
  root.append(h('div', { class: 'toolbar' }, searchBox(table, 'Search processes…'),
    h('label', { class: 'chk' }, h('input', { type: 'checkbox', checked: true, onchange: (e) => { grouped = e.target.checked; show(); } }), 'Group by app'),
    h('span', { class: 'grow' }), count),
    riskLegend('Windows cannot run without it, so it cannot be ended here.', 'ending it has side effects, so you are asked first.'), table.el);
  every(3000, refresh);
}

// ----------------------------------------------------------------- startup
async function startup(root) {
  const where = { 'HKCU-Run': 'Registry · you', 'HKLM-Run': 'Registry · all users', 'HKLM-Run32': 'Registry · all users (32-bit)', 'HKCU-Folder': 'Startup folder · you', 'HKLM-Folder': 'Startup folder · all users' };
  const table = makeTable([
    { t: 'Name', v: (r) => r.name, r: (r) => named(r, r.name, r.name), tip: (r) => r.name },
    { t: 'Status', v: (r) => (r.enabled ? 1 : 0), r: (r) => h('span', { class: 'pill ' + (r.enabled ? 'ok' : '') }, r.enabled ? 'Enabled' : 'Disabled') },
    { t: 'Location', v: (r) => where[r.key] },
    { t: 'Command', v: (r) => r.cmd, r: (r) => h('span', { class: 'dim' }, r.cmd) },
    { t: '', r: (r) => h('button', { class: 'btn sm' + (r.enabled && r.risk ? ' warn' : ''), onclick: async () => {
      if (r.enabled && r.risk && !await sure(r, r.name, { title: `Stop ${r.name} from starting with Windows?`, text: 'You can turn it back on here at any time.', ok: 'Disable' })) return;
      if (await act('startup.toggle', { key: r.key, name: r.name, enabled: !r.enabled }, `${r.name} ${r.enabled ? 'disabled' : 'enabled'}`)) load();
    } }, r.enabled ? 'Disable' : 'Enable') },
  ], { text: (r) => `${r.name} ${r.cmd}`, empty: 'No startup entries found' });
  const load = async () => table.set(await api('startup.list'));
  root.append(h('div', { class: 'toolbar' }, searchBox(table, 'Search startup apps…'), h('span', { class: 'grow' }),
    h('span', { class: 'dim' }, 'Disabling is reversible — same switch Task Manager uses.'),
    h('button', { class: 'btn', onclick: () => act('tools.open', { id: 'tasksched' }) }, 'Task Scheduler')),
    state.admin ? null : h('div', { class: 'sub', style: 'margin-bottom:10px' }, 'Entries marked “all users” need administrator rights to change.'),
    riskLegend(null, 'a helper for Windows Security or built-in hardware; you are asked before it is disabled.'), table.el);
  await load();
}

// ----------------------------------------------------------------- storage
const JUNK = {
  userTemp: ['Your temp files', 'Older than 24 hours'], winTemp: ['Windows temp files', 'Older than 24 hours · admin'],
  wuCache: ['Windows Update download cache', 'Already-installed update files · admin'], crash: ['Crash dumps', 'App and system crash dumps'],
  thumbs: ['Thumbnail & icon cache', 'Rebuilt automatically'], edge: ['Microsoft Edge cache', 'Close Edge for a full clean'],
  chrome: ['Google Chrome cache', 'Close Chrome for a full clean'], recycle: ['Recycle Bin', 'Permanently deletes its contents'],
};
function storage(root) {
  const picked = new Set(['userTemp', 'crash', 'thumbs']);
  const junkBox = h('div', {}, loading('Scanning for junk…'));
  const total = h('b', {}, '');
  const cleanBtn = h('button', { class: 'btn primary', onclick: async () => {
    if (!picked.size) return toast('Select at least one category', true);
    const risky = last.filter((x) => picked.has(x.id) && x.risk);
    if (risky.length && !await ask({ title: 'Clean the selected items?', text: `This includes: ${risky.map((x) => JUNK[x.id][0]).join(', ')}.`, why: risky.map((x) => x.why).join(' '), risk: 'caution', ok: 'Clean' })) return;
    cleanBtn.disabled = true; cleanBtn.textContent = 'Cleaning…';
    try {
      const before = last.filter((x) => picked.has(x.id)).reduce((a, x) => a + x.bytes, 0);
      draw(await api('storage.junkClean', { ids: [...picked], ack: risky.length > 0 }));
      const after = last.filter((x) => picked.has(x.id)).reduce((a, x) => a + x.bytes, 0);
      toast(`Freed ${fmtBytes(Math.max(0, before - after))}` + (after > 0 ? ` · ${fmtBytes(after)} in use or protected` : ''));
    } catch (e) { toast(e.message, true); }
    cleanBtn.disabled = false; cleanBtn.textContent = 'Clean selected';
  } }, 'Clean selected');
  let last = [];
  const sumPicked = () => { total.textContent = fmtBytes(last.filter((x) => picked.has(x.id)).reduce((a, x) => a + x.bytes, 0)); };
  const draw = (list) => {
    last = list;
    junkBox.replaceChildren(...list.map((x) => h('label', { class: 'chk', style: 'padding:7px 0;border-top:1px solid #21252e' },
      h('input', { type: 'checkbox', checked: picked.has(x.id), onchange: (e) => { e.target.checked ? picked.add(x.id) : picked.delete(x.id); sumPicked(); } }),
      h('span', { class: 'named', style: 'flex:1' }, h('span', {}, JUNK[x.id][0], h('span', { class: 'dim' }, `  ${JUNK[x.id][1]}`)), riskTag(x, JUNK[x.id][0])),
      h('span', { class: 'num' }, fmtBytes(x.bytes), h('span', { class: 'dim' }, `  ${x.count} items`)))));
    sumPicked();
  };
  api('storage.junkScan').then(draw, (e) => junkBox.replaceChildren(h('div', { class: 'sub' }, e.message)));

  // Large files / folder sizes
  let dir = null, mode = 'files';
  const dirLabel = h('span', { class: 'dim' }, 'No folder selected');
  const out = h('div', {}, h('div', { class: 'empty' }, 'Pick a folder to find what is taking up space.'));
  const legend = riskLegend('a system file Windows needs; it cannot be deleted here.', 'deleting it can break an app or lose data, so you are asked first.');
  const baseName = (p) => p.split('\\').pop();
  const scan = async () => {
    if (!dir) return;
    out.replaceChildren(loading('Scanning… large folders can take a few minutes'));
    try {
      if (mode === 'files') {
        const t = makeTable([
          { t: 'File', v: (r) => r.p, r: (r) => named(r, baseName(r.p), r.p), tip: (r) => r.p }, { t: 'Size', num: true, v: (r) => r.s, r: (r) => fmtBytes(r.s) }, { t: 'Modified', v: (r) => r.m },
          { t: '', r: (r) => h('span', { class: 'row', style: 'justify-content:flex-end;flex-wrap:nowrap' }, h('button', { class: 'btn sm', onclick: () => act('shell.reveal', { file: r.p }) }, 'Locate'),
            r.risk === 'protected' ? null : h('button', { class: 'btn sm ' + (r.risk ? 'warn' : 'danger'), onclick: async () => {
              if (await sure(r, baseName(r.p), { title: 'Move to the Recycle Bin?', text: r.p, ok: 'Recycle' }) && await act('shell.trash', { file: r.p, ack: true }, 'Moved to Recycle Bin')) t.set(t.rows.filter((x) => x !== r));
            } }, 'Recycle')) },
        ], { sort: 1, dir: -1, empty: 'No files over 100 MB here' });
        t.set(await api('storage.largeFiles', { dir, minMb: 100 })); out.replaceChildren(legend, t.el);
      } else {
        const t = makeTable([
          { t: 'Folder', v: (r) => r.n, r: (r) => named(r, r.n, r.n), tip: (r) => r.p }, { t: 'Size', num: true, v: (r) => r.s, r: (r) => fmtBytes(r.s) }, { t: 'Files', num: true, v: (r) => r.c, r: (r) => String(r.c) },
          { t: '', r: (r) => h('span', { class: 'row', style: 'justify-content:flex-end;flex-wrap:nowrap' }, h('button', { class: 'btn sm', onclick: () => { dir = r.p; dirLabel.textContent = dir; scan(); } }, 'Open'), h('button', { class: 'btn sm', onclick: () => act('shell.reveal', { file: r.p }) }, 'Locate')) },
        ], { sort: 1, dir: -1, empty: 'No sub-folders' });
        t.set(await api('storage.folderSizes', { dir })); out.replaceChildren(legend, t.el);
      }
    } catch (e) { out.replaceChildren(h('div', { class: 'empty' }, e.message)); }
  };
  root.append(
    h('div', { class: 'card span12', style: 'margin-bottom:14px' }, h('h3', {}, 'Junk cleaner', h('span', { class: 'row' }, h('span', {}, 'Selected: ', total), cleanBtn)), junkBox),
    h('div', { class: 'toolbar' }, h('b', {}, 'Space analyzer'),
      h('button', { class: 'btn', onclick: async () => { const d = await api('storage.pickFolder'); if (d) { dir = d; dirLabel.textContent = d; scan(); } } }, 'Choose folder…'),
      seg([['files', 'Largest files'], ['folders', 'Folder sizes']], mode, (v) => { mode = v; scan(); }), dirLabel, h('span', { class: 'grow' }),
      h('button', { class: 'btn', onclick: () => act('tools.open', { id: 'storage' }) }, 'Storage settings')),
    out);
}

// ----------------------------------------------------------------- network
async function network(root) {
  const bench = buildNetScene();
  const info = h('div', { class: 'grid' }, h('div', { class: 'card span12' }, loading()));
  const pingOut = h('span', { class: 'dim' }, '');
  const host = h('input', { type: 'text', value: '1.1.1.1', style: 'min-width:160px' });
  const pingBtn = h('button', { class: 'btn', onclick: async () => {
    pingBtn.disabled = true; pingOut.replaceChildren(h('span', { class: 'spin' }), 'Pinging…');
    try { const r = await api('net.ping', { host: host.value.trim() }); pingOut.textContent = `${r.times.join(' · ')} ms — avg ${r.avg.toFixed(0)} ms`; }
    catch (e) { pingOut.textContent = `Failed: ${e.message}`; }
    pingBtn.disabled = false;
  } }, 'Ping');
  const table = makeTable([
    { t: 'Process', v: (r) => r.proc }, { t: 'PID', num: true, v: (r) => r.pid, r: (r) => String(r.pid) },
    { t: 'Remote address', v: (r) => r.remote }, { t: 'Port', num: true, v: (r) => r.port, r: (r) => String(r.port) },
  ], { text: (r) => `${r.proc} ${r.remote} ${r.port}`, empty: 'No active connections' });
  root.append(bench.el, info,
    h('div', { class: 'toolbar', style: 'margin-top:14px' }, host, pingBtn, pingOut, h('span', { class: 'grow' }),
      h('button', { class: 'btn', onclick: () => act('net.flushDns', {}, 'DNS cache flushed') }, 'Flush DNS'),
      h('button', { class: 'btn', onclick: () => act('tools.open', { id: 'netconn' }) }, 'Adapters')),
    usageSection(),
    h('h2', {}, 'Active connections'), h('div', { class: 'toolbar' }, searchBox(table, 'Filter by app or address…')), table.el);
  // The bench above shows Wi-Fi and Ethernet; the cards list every connected adapter, VPNs and virtual ones included.
  let reading = false, settling = false;
  const loadInfo = async () => {
    if (reading) return;
    reading = true;
    try {
      const d = await api('net.info');
      bench.update('info', d);
      settling = d.adapters.some((a) => a.type !== 'other' && !a.ip); // a link that just came up has no address yet
      const cards = d.adapters.map((a) => h('div', { class: 'card span6' }, h('h3', {}, a.name, h('span', { class: 'pill ok' }, a.speed || 'Up')),
        h('dl', { class: 'kv' }, ...[['Adapter', a.desc], ['IPv4', a.ip], ['Gateway', a.gw], ['DNS', a.dns], ['MAC', a.mac]].flatMap(([k, v]) => [h('dt', {}, k), h('dd', {}, v || '–')]))));
      info.replaceChildren(...(cards.length ? cards : [h('div', { class: 'card span12' }, 'Nothing is connected. Join a Wi-Fi network or plug in an Ethernet cable.')]));
    } catch (e) { info.replaceChildren(h('div', { class: 'card span12' }, e.message)); }
    reading = false;
  };
  loadInfo();
  // Every 3 s: live speed per adapter. The full read is slow, so it reruns only when a cable is
  // plugged in or pulled, Wi-Fi joins or drops, or every 30 s to keep the signal strength fresh.
  let prev = null, up = null, ticks = 0, retries = 0;
  every(3000, async () => {
    const s = await api('net.live');
    if (prev && s.time > prev.time) {
      const dt = (s.time - prev.time) / 1000, rates = {};
      for (const a of s.net) { const p = prev.by[a.n]; if (p) rates[a.n] = { rx: Math.max(0, (a.rx - p.rx) / dt), tx: Math.max(0, (a.tx - p.tx) / dt) }; }
      bench.update('rates', rates);
    }
    prev = { time: s.time, by: Object.fromEntries(s.net.map((a) => [a.n, a])) };
    const changed = up != null && s.up !== up;
    if (changed) retries = 4; // a few quick re-reads while the new link is still getting its address
    if (changed || (settling && retries-- > 0) || ++ticks % 10 === 0) loadInfo();
    up = s.up;
  });
  every(6000, async () => table.set(await api('net.connections')));
}

// -------------------------------------------------------------------- apps
let appIcons = new Map(); // lowercased app name -> PNG data URL
const loadAppIcons = async () => { try { appIcons = new Map(Object.entries(await api('apps.icons'))); } catch (e) { console.warn(e); } };
// Icon for an app name; winget shortens long names with "…", so fall back to a prefix match.
function appIcon(name) {
  const k = String(name || '').toLowerCase().replace(/…$/, '').trim();
  let src = appIcons.get(k);
  if (!src && k.length >= 4) for (const [n, d] of appIcons) if (n.startsWith(k) || k.startsWith(n)) { src = d; break; }
  if (src) return h('img', { class: 'appico', src, alt: '' });
  let hue = 0; for (const ch of k) hue = (hue * 31 + ch.charCodeAt(0)) % 360;
  return h('span', { class: 'appico', style: `background:hsl(${hue} 42% 34%)` }, (k.match(/[a-z0-9]/) || ['?'])[0].toUpperCase());
}
const appName = (r) => [appIcon(r.name), r.name];

function apps(root) {
  let tab = 'installed';
  const body = h('div');
  const showInstalled = async () => {
    const count = h('span', { class: 'dim' });
    const table = makeTable([
      { t: 'Name', v: (r) => r.name, r: (r) => named(r, r.name, appName(r)), tip: (r) => r.name }, { t: 'Version', v: (r) => r.ver }, { t: 'Publisher', v: (r) => r.pub },
      { t: 'Size', num: true, v: (r) => r.size || 0, r: (r) => (r.size ? fmtBytes(r.size) : '') },
      { t: 'Installed', v: (r) => r.date, r: (r) => (/^\d{8}$/.test(r.date) ? `${r.date.slice(0, 4)}-${r.date.slice(4, 6)}-${r.date.slice(6)}` : '') },
      { t: '', r: (r) => r.can && r.risk !== 'protected' ? h('button', { class: 'btn sm ' + (r.risk ? 'warn' : 'danger'), onclick: async () => {
        if (await sure(r, r.name, { title: `Uninstall ${r.name}?`, ok: 'Uninstall' })) act('apps.uninstall', { key: r.key, ack: true }, 'Uninstaller started');
      } }, 'Uninstall') : null },
    ], { text: (r) => `${r.name} ${r.pub}`, onCount: (n) => { count.textContent = `${n} apps`; } });
    body.replaceChildren(h('div', { class: 'toolbar' }, searchBox(table, 'Search installed apps…'), h('span', { class: 'grow' }), count,
      h('button', { class: 'btn', onclick: () => act('tools.open', { id: 'apps' }) }, 'Store apps (Settings)')),
      riskLegend('Windows or this PC’s start-up depends on it, so it cannot be uninstalled here.', 'a driver or shared runtime other things rely on; you are asked first.'), loading());
    const list = await api('apps.list');
    if (tab !== 'installed') return;
    body.lastChild.replaceWith(table.el); table.set(list);
    await loadAppIcons();
    if (table.el.isConnected) table.set(list);
  };
  const showUpdates = async () => {
    body.replaceChildren(loading('Asking winget for available updates…'));
    try {
      const [list] = await Promise.all([api('apps.updates'), loadAppIcons()]);
      if (tab !== 'updates') return;
      const table = makeTable([
        { t: 'App', v: (r) => r.name, r: appName, tip: (r) => r.name }, { t: 'Installed', v: (r) => r.ver }, { t: 'Available', v: (r) => r.avail, r: (r) => h('span', { class: 'pill ok' }, r.avail) }, { t: 'Package', v: (r) => r.id, r: (r) => h('span', { class: 'dim' }, r.id) },
        { t: '', r: (r) => h('button', { class: 'btn sm', onclick: async (e) => { const b = e.target; b.disabled = true; b.replaceChildren(h('span', { class: 'spin' }), 'Updating'); if (await act('apps.upgrade', { id: r.id }, `${r.name} updated`)) table.set(table.rows.filter((x) => x !== r)); else { b.disabled = false; b.textContent = 'Retry'; } } }, 'Update') },
      ], { empty: 'Everything is up to date' });
      table.set(list);
      body.replaceChildren(h('div', { class: 'toolbar' }, h('span', {}, `${list.length} update${list.length === 1 ? '' : 's'} available`), h('span', { class: 'grow' }),
        h('button', { class: 'btn', onclick: showUpdates }, 'Re-check'),
        h('button', { class: 'btn primary', disabled: !list.length, onclick: () => act('tools.maintain', { id: 'wingetall' }, 'Updating everything in a console window…') }, 'Update all'),
        h('button', { class: 'btn', onclick: () => act('tools.open', { id: 'update' }) }, 'Windows Update')), table.el);
    } catch (e) { body.replaceChildren(h('div', { class: 'empty' }, `winget failed: ${e.message}`)); }
  };
  root.append(h('div', { class: 'toolbar' }, seg([['installed', 'Installed'], ['updates', 'Updates']], tab, (v) => { tab = v; (v === 'installed' ? showInstalled : showUpdates)(); })), body);
  showInstalled();
}

// ---------------------------------------------------------------- services
async function services(root) {
  let only = 'all';
  const count = h('span', { class: 'dim' });
  // `asked` says the user has just confirmed this change in a dialog.
  const doIt = async (r, action, msg, asked) => { const done = await act('svc.control', { name: r.name, action, ack: !!asked }, msg); if (done) load(); return done; };
  const stop = async (r) => { if (await sure(r, r.disp, { title: `Stop ${r.disp}?`, ok: 'Stop' })) doIt(r, 'stop', `${r.disp} stopped`, true); };
  const restart = async (r) => { if (!r.risk || await sure(r, r.disp, { title: `Restart ${r.disp}?`, text: 'It is off for a moment while it restarts.', ok: 'Restart' })) doIt(r, 'restart', `${r.disp} restarted`, !!r.risk); };
  // Only moving a sensitive service away from Automatic can take something away, so only that asks.
  // The list keeps showing the old choice if the user backs out or Windows refuses.
  const setMode = async (r, sel) => {
    const to = sel.value, asks = !!r.risk && to !== 'Automatic', back = () => { sel.value = r.mode === 'Auto' ? 'Automatic' : r.mode; };
    if (asks && !await sure(r, r.disp, { title: `Set ${r.disp} to ${to}?`, text: to === 'Disabled' ? 'It will no longer start, not even when something needs it.' : 'It will only start when something asks for it.', ok: `Set to ${to}` })) return back();
    if (!await doIt(r, to, `${r.disp}: startup ${to}`, asks)) back();
  };
  const table = makeTable([
    { t: 'Service', v: (r) => r.disp, r: (r) => named(r, r.disp, r.disp), tip: (r) => r.desc || r.disp },
    { t: 'Status', v: (r) => r.state, r: (r) => h('span', { class: 'pill ' + (r.state === 'Running' ? 'ok' : '') }, r.state) },
    { t: 'Startup', v: (r) => r.mode, r: (r) => h('select', { disabled: r.risk === 'protected', title: r.risk === 'protected' ? r.why : null, onchange: (e) => setMode(r, e.target) }, ['Auto', 'Manual', 'Disabled'].map((m) => h('option', { value: m === 'Auto' ? 'Automatic' : m, selected: r.mode === m }, m))) },
    { t: 'Name', v: (r) => r.name, r: (r) => h('span', { class: 'dim' }, r.name) },
    { t: '', r: (r) => h('span', { class: 'row', style: 'justify-content:flex-end;flex-wrap:nowrap' }, r.state !== 'Running' ? h('button', { class: 'btn sm', onclick: () => doIt(r, 'start', `${r.disp} started`) }, 'Start')
      : r.risk === 'protected' ? null
      : [h('button', { class: 'btn sm', onclick: () => restart(r) }, 'Restart'), h('button', { class: 'btn sm ' + (r.risk ? 'warn' : 'danger'), onclick: () => stop(r) }, 'Stop')]) },
  ], { text: (r) => `${r.disp} ${r.name} ${r.desc || ''}`, onCount: (n) => { count.textContent = `${n} services`; } });
  let all = [];
  const show = () => table.set(only === 'all' ? all : all.filter((s) => (only === 'running') === (s.state === 'Running')));
  const load = async () => { all = await api('svc.list'); show(); };
  root.append(adminNote('Changing services'), h('div', { class: 'toolbar' }, searchBox(table, 'Search services…'),
    seg([['all', 'All'], ['running', 'Running'], ['stopped', 'Stopped']], only, (v) => { only = v; show(); }), h('span', { class: 'grow' }), count),
    riskLegend('Windows or its security depends on it, so it cannot be stopped or disabled here.', 'a feature or device depends on it; you are asked before it is stopped or turned down.'), table.el);
  await load();
}

// ------------------------------------------------------------------ system
async function system(root) {
  root.append(loading('Reading hardware information…'));
  const d = await api('sys.info');
  const kv = (pairs) => h('dl', { class: 'kv' }, ...pairs.filter(([, v]) => v != null && v !== '').flatMap(([k, v]) => [h('dt', {}, k), h('dd', {}, String(v))]));
  const ram = d.ram || [], total = ram.reduce((a, r) => a + Number(r.size || 0), 0);
  root.replaceChildren(h('div', { class: 'grid' },
    h('div', { class: 'card span6' }, h('h3', {}, 'Device'), kv([['Model', `${d.maker} ${d.family || d.model}`], ['Type', d.model], ['Computer name', d.name], ['User', d.user], ['Serial', d.serial], ['BIOS', `${d.bios} (${d.biosDate})`]])),
    h('div', { class: 'card span6' }, h('h3', {}, 'Windows'), kv([['Edition', d.os], ['Build', d.build], ['Architecture', d.arch], ['Installed', d.installed], ['Last boot', d.boot]])),
    h('div', { class: 'card span6' }, h('h3', {}, 'Processor'), kv([['CPU', d.cpu], ['Cores / threads', `${d.cores} / ${d.threads}`], ['Base speed', `${(d.maxMhz / 1000).toFixed(2)} GHz`]])),
    h('div', { class: 'card span6' }, h('h3', {}, 'Memory'), kv([['Total', fmtBytes(total, 0)], ...ram.map((r) => [r.slot || 'Slot', `${fmtBytes(r.size, 0)} · ${r.speed || '?'} MHz · ${r.maker} ${r.part}`])])),
    h('div', { class: 'card span6' }, h('h3', {}, 'Graphics'), ...(d.gpus || []).map((g) => kv([['GPU', g.name], ['Driver', g.driver], ['Mode', g.w ? `${g.w}×${g.h} @ ${g.hz} Hz` : 'Inactive']])).flatMap((x, i) => (i ? [h('div', { style: 'height:10px' }), x] : [x]))),
    h('div', { class: 'card span6' }, h('h3', {}, 'Drives'), ...(d.disks || []).map((k) => h('div', { class: 'row between', style: 'margin-bottom:8px' },
      h('span', {}, k.name, h('span', { class: 'dim' }, `  ${fmtBytes(k.size, 0)} · ${k.type} · ${k.bus}`)), h('span', { class: 'pill ' + (k.health === 'Healthy' ? 'ok' : 'bad') }, k.health || '?'))))));
}

// ------------------------------------------------------------------- tools
// The Tools & maintenance page is toolsPage, in tools.js.

// ---------------------------------------------------------------- settings
async function settingsPage(root) {
  const info = await api('app.info');
  const s = info.settings;
  const save = (patch) => api('app.saveSettings', patch).then((n) => { state.settings = n; });
  const chk = (label, key) => h('label', { class: 'chk', style: 'margin:8px 0' }, h('input', { type: 'checkbox', checked: s[key], onchange: (e) => save({ [key]: e.target.checked }) }), label);
  const num = (key) => h('input', { type: 'number', min: 5, max: 100, value: s[key], style: 'width:70px', onchange: (e) => save({ [key]: Math.max(5, Math.min(100, Number(e.target.value) || s[key])) }) });
  root.append(h('div', { class: 'grid' },
    h('div', { class: 'card span6' }, h('h3', {}, 'App'),
      h('label', { class: 'chk', style: 'margin:8px 0' }, h('input', { type: 'checkbox', checked: info.autostart, onchange: (e) => act('app.setAutostart', { on: e.target.checked }, e.target.checked ? 'Will start with Windows' : 'Removed from startup') }), 'Start with Windows'),
      chk('Start hidden in the tray when launched at login', 'startMinimized'), chk('Keep running in the tray when the window is closed', 'closeToTray'),
      h('div', { class: 'sub', style: 'margin-top:10px' }, `Sunyx ${info.version} · ${info.admin ? 'running as administrator' : 'running as standard user'}`)),
    h('div', { class: 'card span6' }, h('h3', {}, 'Battery alerts'),
      h('div', { class: 'row' }, chk('Warn when battery drops to', 'lowOn'), num('low'), '%'),
      h('div', { class: 'row' }, chk('Remind me to unplug at', 'highOn'), num('high'), '%'),
      h('div', { class: 'sub', style: 'margin-top:10px' }, 'Keeping the charge between 20% and 80% slows battery wear. For a hard charge limit use Conservation mode in Lenovo Vantage.'))));
}

// --------------------------------------------------------------------- nav
const ICON = {
  dashboard: '<rect x="3" y="3" width="7" height="9" rx="1.5"/><rect x="14" y="3" width="7" height="5" rx="1.5"/><rect x="14" y="12" width="7" height="9" rx="1.5"/><rect x="3" y="16" width="7" height="5" rx="1.5"/>',
  power: '<path d="M13 2 4 14h7l-1 8 9-12h-7z"/>',
  overlay: '<rect x="2.5" y="4" width="19" height="13" rx="2"/><path d="M8.5 21h7M12 17v4"/><path d="M13.5 7.5h5M13.5 10.5h3.5"/>',
  processes: '<path d="M4 6h16M4 12h16M4 18h10"/>',
  startup: '<path d="M12 3v9"/><path d="M6.3 7a8 8 0 1 0 11.4 0"/>',
  storage: '<ellipse cx="12" cy="6" rx="8" ry="3"/><path d="M4 6v6c0 1.7 3.6 3 8 3s8-1.3 8-3V6"/><path d="M4 12v6c0 1.7 3.6 3 8 3s8-1.3 8-3v-6"/>',
  devices: '<path d="M12 2v7"/><path d="M9 5.5 12 2l3 3.5"/><rect x="8" y="9" width="8" height="7" rx="1.5"/><path d="M12 16v6"/>',
  lighting: '<rect x="2" y="8" width="20" height="11" rx="2"/><path d="M6 12h.01M10 12h.01M14 12h.01M18 12h.01M7 15.5h10"/><path d="M12 2v2.5M6.5 3.5l1 2M17.5 3.5l-1 2"/>',
  clipboard: '<rect x="5" y="4" width="14" height="17" rx="2"/><path d="M9 4.5V3h6v1.5"/><path d="M9 11h6M9 15h4"/>',
  shortcuts: '<rect x="2.5" y="7" width="9" height="10" rx="2"/><path d="M5.5 14.5 7 10l1.5 4.5M6 13h2"/><path d="M14.5 12H22M19 9l3 3-3 3"/>',
  network: '<path d="M2 9a15 15 0 0 1 20 0"/><path d="M5.5 12.5a10 10 0 0 1 13 0"/><path d="M9 16a5 5 0 0 1 6 0"/><circle cx="12" cy="19.5" r=".8"/>',
  remote: RM_PHONE,
  apps: '<rect x="3" y="3" width="7" height="7" rx="1.5"/><rect x="14" y="3" width="7" height="7" rx="1.5"/><rect x="3" y="14" width="7" height="7" rx="1.5"/><rect x="14" y="14" width="7" height="7" rx="1.5"/>',
  services: '<circle cx="12" cy="12" r="3"/><path d="M12 2v3M12 19v3M2 12h3M19 12h3M4.9 4.9 7 7M17 17l2.1 2.1M19.1 4.9 17 7M7 17l-2.1 2.1"/>',
  passwords: '<circle cx="7.5" cy="15.5" r="4.5"/><path d="M10.7 12.3 20 3"/><path d="m15.5 7.5 3 3"/><path d="m18 5 2.5 2.5"/>',
  system: '<rect x="4" y="4" width="16" height="12" rx="2"/><path d="M2 20h20"/>',
  tools: '<path d="M14.5 6.5a4 4 0 0 0 5 5L11 20l-3 1-1-1 1-3z"/><path d="M14.5 6.5 18 3"/>',
  settings: '<path d="M4 7h10M18 7h2M4 17h2M10 17h10"/><circle cx="16" cy="7" r="2"/><circle cx="8" cy="17" r="2"/>',
};
const PAGES = {
  dashboard: ['Dashboard', dashboard], power: ['Power & performance', power], overlay: ['Game overlay', overlayPage], processes: ['Processes', processes], startup: ['Startup apps', startup],
  storage: ['Storage & cleanup', storage], network: ['Network', network], remote: ['Remote control', remotePage], devices: ['Connected devices', devicesPage], lighting: ['Keyboard lighting', lightingPage], clipboard: ['Clipboard', clipboardPage], shortcuts: ['Text shortcuts', shortcutsPage], apps: ['Apps & updates', apps], services: ['Services', services],
  passwords: ['Passwords', vaultPage], system: ['System info', system], tools: ['Tools & maintenance', toolsPage], settings: ['Settings', settingsPage],
};
async function go(id) {
  timers.forEach(clearInterval); timers = []; navToken++; pushed = {};
  state.page = id;
  document.querySelectorAll('#nav button').forEach((b) => b.classList.toggle('on', b.dataset.id === id));
  $('#title').textContent = PAGES[id][0];
  const root = $('#page'); root.replaceChildren(); root.scrollTop = 0;
  const token = navToken;
  try { await PAGES[id][1](root); }
  catch (e) { if (token === navToken) root.replaceChildren(h('div', { class: 'empty' }, `Could not load this page: ${e.message}`)); }
}

(async function init() {
  const nav = $('#nav');
  for (const [id, [title]] of Object.entries(PAGES)) {
    const b = h('button', { onclick: () => go(id) }); b.dataset.id = id;
    b.append(svgIcon(ICON[id]), title); nav.append(b);
  }
  try {
    const info = await api('app.info');
    state.admin = info.admin; state.settings = info.settings;
    $('#adminBox').append(h('span', { class: 'pill ' + (info.admin ? 'ok' : 'warn') }, info.admin ? 'Administrator' : 'Standard user'),
      info.admin ? null : h('button', { class: 'btn sm', onclick: () => act('app.relaunchAdmin') }, 'Restart as admin'));
  } catch (e) { toast(e.message, true); }
  api('sys.info').then((d) => { $('#model').textContent = d.family || d.model; }, () => {});
  go('dashboard');
})();
