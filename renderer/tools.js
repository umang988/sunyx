'use strict';
/* Tools & maintenance.
   On top, the service bay: the laptop stands on a bench wired to eight check
   modules. Each module, and the lead from it, takes the colour of what its
   check found: green fine, amber worth a look, red needs you, blue while it is
   still checking, grey when it cannot tell. A beam sweeps the bench while
   checks run. Point at a module to read what it found, and fix it from the
   readout under the bench.
   Below the bench, the toolbox: Debloat, Privacy, Tweaks, Repair, Diagnostics,
   Drivers and Windows' own tools.
   What is safe is decided in the backend (native/Api/Tune*.cs, Guard.cs); this
   page shows that verdict and asks before anything changes. */

// The plate, and where the laptop (460 x 300, drawn at S) and the modules stand on it.
const TB_BAY = { W: 980, H: 440, LX: 348, LY: 150, S: 0.62, MW: 172, MH: 82 };
const TB_GHOST_WHY = 'Windows Security forgets the antivirus and firewall entries whose files are gone. Microsoft Defender then switches itself on, unless a policy keeps it off. If that program is in fact still installed, it registers itself again the next time it runs.';
const TB_EXPLORER_WHY = 'The taskbar and desktop disappear for a few seconds, and open File Explorer windows close.';

const TB_ICON = {
  restore: '<path d="M3.5 12a8.5 8.5 0 1 0 2.6-6.1"/><path d="M3 4v4.5h4.5"/><path d="M12 8v4.5l3 2"/>',
  av: '<path d="M12 3 4.5 6v5.5c0 4.6 3.2 8.4 7.5 9.5 4.3-1.1 7.5-4.9 7.5-9.5V6z"/><path d="m8.8 12.2 2.3 2.3 4.3-4.6"/>',
  update: '<path d="M20 12a8 8 0 0 1-14.6 4.5"/><path d="M4 12a8 8 0 0 1 14.6-4.5"/><path d="M19 3.5v4h-4M5 20.5v-4h4"/>',
  crash: '<path d="M3 12h4l2.5-6 4 12 2.5-6H21"/>',
  drive: '<rect x="3" y="7" width="18" height="10" rx="2"/><path d="M7 12h.01M11 12h6"/>',
  apps: '<rect x="3.5" y="3.5" width="7" height="7" rx="1.5"/><rect x="13.5" y="3.5" width="7" height="7" rx="1.5"/><rect x="3.5" y="13.5" width="7" height="7" rx="1.5"/><path d="m14.5 14.5 5 5M19.5 14.5l-5 5"/>',
  privacy: '<path d="M2.5 12s3.5-6.5 9.5-6.5S21.5 12 21.5 12 18 18.5 12 18.5 2.5 12 2.5 12z"/><circle cx="12" cy="12" r="3"/><path d="M4 20 20 4"/>',
  drivers: '<rect x="6" y="6" width="12" height="12" rx="2"/><path d="M9 2.5V6M15 2.5V6M9 18v3.5M15 18v3.5M2.5 9H6M2.5 15H6M18 9h3.5M18 15h3.5"/>',
  tweaks: '<path d="M4 7h10M18 7h2M4 17h2M10 17h10"/><circle cx="16" cy="7" r="2"/><circle cx="8" cy="17" r="2"/>',
  repair: '<path d="M14.5 6.5a4 4 0 0 0 5 5L11 20l-3 1-1-1 1-3z"/><path d="M14.5 6.5 18 3"/>',
  window: '<rect x="3" y="4" width="18" height="16" rx="2"/><path d="M3 9h18M6.5 6.5h.01M9 6.5h.01"/>',
  files: '<path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z"/><path d="M14 3v5h5"/><path d="m9 14 2 2 4-4"/>',
  layers: '<path d="m12 3 9 5-9 5-9-5z"/><path d="m3 13 9 5 9-5"/>',
  gauge: '<path d="M4 18a8 8 0 1 1 16 0"/><path d="m12 18 4-6"/>',
  trash: '<path d="M4 7h16M10 11v6M14 11v6"/><path d="M6 7l1 13h10l1-13M9 7V4h6v3"/>',
  folder: '<path d="M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"/>',
  sound: '<path d="M4 9v6h4l5 4V5L8 9z"/><path d="M16.5 8.5a5 5 0 0 1 0 7M19 6a8.5 8.5 0 0 1 0 12"/>',
  image: '<rect x="3" y="4" width="18" height="16" rx="2"/><circle cx="9" cy="10" r="2"/><path d="m21 16-5-5-9 9"/>',
  bag: '<path d="M5 8h14l-1 12H6z"/><path d="M9 8V6a3 3 0 0 1 6 0v2"/>',
  globe: '<circle cx="12" cy="12" r="9"/><path d="M3 12h18M12 3a14 14 0 0 1 0 18M12 3a14 14 0 0 0 0 18"/>',
  wifi: '<path d="M2 9a15 15 0 0 1 20 0"/><path d="M5.5 12.5a10 10 0 0 1 13 0"/><path d="M9 16a5 5 0 0 1 6 0"/><circle cx="12" cy="19.5" r=".8"/>',
  clock: '<circle cx="12" cy="12" r="9"/><path d="M12 7v5l3 2"/>',
  battery: '<rect x="2.5" y="7" width="17" height="10" rx="2"/><path d="M22 10.5v3M6 10v4M9.5 10v4"/>',
  moon: '<path d="M20 14.5A8.5 8.5 0 1 1 9.5 4 6.6 6.6 0 0 0 20 14.5z"/>',
  bolt: '<path d="M13 2 4 14h7l-1 8 9-12h-7z"/>',
  key: '<circle cx="7.5" cy="15.5" r="4.5"/><path d="M10.7 12.3 20 3"/><path d="m15.5 7.5 3 3"/>',
};
const tbIcon = (name, cls) => { const s = svgIcon(TB_ICON[name] || TB_ICON.repair); if (cls) s.setAttribute('class', cls); return s; };

// ----------------------------------------------------------------- helpers
const tbDays = (iso) => (Date.now() - new Date(iso).getTime()) / 86400000;
const tbPlural = (n, one, many) => `${n} ${n === 1 ? one : many || one + 's'}`;
function tbAge(iso) {
  const d = tbDays(iso);
  if (d < 1 / 24) return 'Just now';
  if (d < 1) return `${Math.round(d * 24)} h`;
  return d < 60 ? tbPlural(Math.floor(d), 'day') : tbPlural(Math.round(d / 30.4), 'month');
}
function tbAgo(iso) { const d = Math.floor(tbDays(iso)); return d <= 0 ? 'today' : d === 1 ? 'yesterday' : d < 60 ? `${d} days ago` : `${Math.round(d / 30.4)} months ago`; }
const tbDate = (iso) => new Date(iso).toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' });
const tbClock = (iso) => new Date(iso).toLocaleTimeString(undefined, { hour: 'numeric', minute: '2-digit' });
function tbInitial(name) {
  const k = String(name || '?');
  let hue = 0; for (const ch of k.toLowerCase()) hue = (hue * 31 + ch.charCodeAt(0)) % 360;
  return h('span', { class: 'ico', style: `background:hsl(${hue} 42% 34%)` }, (k.match(/[a-z0-9]/i) || ['?'])[0].toUpperCase());
}
// A call whose answer is needed: the answer, or null after saying what went wrong (as act() does).
async function tbTry(name, args) {
  try { return await api(name, args); }
  catch (e) {
    const denied = /access|denied|privilege|elevat|administrator/i.test(e.message);
    toast(e.message + (denied && !state.admin ? ' — restart as administrator to do this.' : ''), true);
    return null;
  }
}
const tbNeedsAdmin = (what) => { toast(`${what} needs administrator rights — restart as administrator to do this.`, true); return false; };

// -------------------------------------------------------------------- data
// One visit's readings. load(key) answers from what was read, load(key, true) asks again.
// A call that fails is kept as { error } so each part can say why it is empty.
function tbData() {
  const D = {}, waiting = {}, subs = [];
  const calls = {
    status: () => api('tune.status'), restore: () => api('tune.restore'), av: () => api('tune.av'), update: () => api('tune.update'),
    crashes: () => api('tune.crashes'), slow: () => api('sys.slow'), apps: () => api('tune.apps'), tweaks: () => api('tune.tweaks'),
    drivers: (fresh) => api('tune.drivers', { fresh: !!fresh }), wake: () => api('tune.wake'), wifi: () => api('tune.wifi'), installed: () => api('apps.list'),
  };
  const tell = (key) => subs.forEach((f) => f(key));
  function load(key, fresh) {
    if (waiting[key]) return waiting[key];
    if (!fresh && key in D) return Promise.resolve(D[key]);
    const p = calls[key](fresh).catch((e) => ({ error: e.message })).then((v) => { D[key] = v; delete waiting[key]; tell(key); return v; });
    waiting[key] = p;
    tell(key);
    return p;
  }
  return { D, load, on: (f) => subs.push(f), touch: tell, busy: (key) => !!waiting[key] };
}

// ------------------------------------------------------------------ checks
// side 0 stands on the left of the laptop, 1 on the right; row counts from the back.
const TB_CHECKS = [
  { id: 'restore', side: 0, row: 0, label: 'Restore point', keys: ['status', 'restore'] },
  { id: 'av', side: 0, row: 1, label: 'Protection', keys: ['av'] },
  { id: 'update', side: 0, row: 2, label: 'Windows Update', keys: ['status', 'update'] },
  { id: 'crash', side: 0, row: 3, label: 'Stability', keys: ['crashes'] },
  { id: 'drive', side: 1, row: 0, label: 'Drive C:', keys: ['slow', 'status'] },
  { id: 'apps', side: 1, row: 1, label: 'Preinstalled apps', keys: ['apps'] },
  { id: 'privacy', side: 1, row: 2, label: 'Privacy & ads', keys: ['tweaks'] },
  { id: 'drivers', side: 1, row: 3, label: 'Driver store', keys: ['drivers'] },
];

// What one check found: st (ok, warn, bad, wait, none), the module's figure and note, and for the
// readout a title, rows ([name, value, class]) and actions ([label, fn, class]).
function tbCheck(id, D, x) {
  const wait = (title) => ({ st: 'wait', val: '…', note: 'checking', title: title || 'Checking…', rows: [] });
  const failed = (e) => ({ st: 'none', val: '?', note: 'could not check', title: 'Could not check', rows: [['Why', e, 'wide']] });
  const plain = (s) => s.replace(/^Windows /, '').split(' ')[0];
  switch (id) {
    case 'restore': {
      const s = D.status, r = D.restore;
      const make = ['Create restore point', () => act('tools.maintain', { id: 'restorepoint' }, 'Started in an administrator console'), 'primary'];
      const open = ['Open System Restore', () => act('tools.open', { id: 'sysrestore' })];
      if (!s) return wait();
      if (s.error) return failed(s.error);
      if (s.restoreOn === false) return { st: 'bad', val: 'Off', note: 'System Protection', title: 'No restore points are being made', rows: [
        ['System Protection', 'Off for every drive. Windows makes no restore points, so a bad driver or update cannot be rolled back.', 'wide warn']],
        acts: [['Turn it on', () => act('tools.open', { id: 'sysprops' }), 'primary']] };
      if (!state.admin) return { st: 'none', val: 'On', note: 'age needs admin', title: 'System Protection is on', rows: [
        ['Restore points', 'Windows lists them to administrators only. Use “Restart as admin” in the sidebar to see how old the last one is.', 'wide']], acts: [make, open] };
      if (!r) return wait('Reading restore points…');
      if (r.error) return failed(r.error);
      const last = r.list.length ? r.list[r.list.length - 1] : null, days = last ? tbDays(last.at) : null;
      return { st: last && days <= 14 ? 'ok' : 'warn', val: last ? tbAge(last.at) : 'None', note: last ? 'since the last one' : 'no restore points yet',
        title: last ? `Last restore point ${tbAgo(last.at)}` : 'No restore points yet', rows: [
          ['Last made', last ? `${tbDate(last.at)}${last.desc ? ` · ${last.desc}` : ''}` : '–', 'wide'], ['Kept', tbPlural(r.list.length, 'restore point')],
          ['Advice', days == null || days > 14 ? 'Make one before you change drivers, remove apps or try tweaks.' : 'Recent enough to go back to.', 'wide']], acts: [make, open] };
    }
    case 'av': {
      const all = D.av;
      if (!all) return wait();
      if (all.error) return failed(all.error);
      // all: the antivirus products, plus leftover firewall and antispyware entries (kind), see TuneApi.Antivirus
      const list = all.filter((a) => (a.kind || 'av') === 'av'), ghosts = all.filter((a) => a.ghost), live = list.filter((a) => !a.ghost && a.on);
      const active = live.find((a) => !a.defender) || live[0], def = list.find((a) => a.defender);
      const names = [...new Set(ghosts.map((a) => a.name))].join(' and ');
      const label = (a) => (a.kind === 'firewall' ? `${a.name} (firewall)` : a.kind === 'antispyware' ? `${a.name} (antispyware)` : a.name);
      const rows = all.map((a) => [label(a), a.ghost ? `Uninstalled, but still listed as ${a.on ? 'on' : 'off'}${a.stamp ? ` (last heard from ${tbDate(a.stamp)})` : ''}`
        : a.on ? (a.current ? 'On, up to date' : 'On, out of date') : a.policyOff ? 'Off, kept off by a policy on this PC' : 'Off', a.ghost ? 'wide warn' : 'wide']);
      const security = ['Open Windows Security', () => act('tools.open', { id: 'security' })];
      const fix = (primary) => (ghosts.length ? ['Remove the leftover entries', x.fixGhost, primary ? 'primary' : null] : null);
      if (!active && def && def.policyOff) return { st: ghosts.length ? 'warn' : 'none', val: 'Off', note: ghosts.length ? `${ghosts[0].name} left behind` : 'kept off by policy',
        title: ghosts.length ? `${names} left entries behind` : 'Microsoft Defender is kept off by a policy', rows: [
          ['Defender', 'A policy on this PC keeps Microsoft Defender off, so no antivirus scans files as they open.', 'wide'],
          ghosts.length ? ['Leftovers', `${names} was uninstalled, but Windows Security still lists it. Removing its entries does not switch Defender on while the policy is set.`, 'wide warn'] : null, ...rows],
        acts: [fix(true), security] };
      if (!active) return { st: 'bad', val: 'None', note: ghosts.length ? `${ghosts[0].name} left behind` : 'antivirus is off',
        title: 'No antivirus is running', rows: [
          ['What happened', ghosts.length ? `${names} was uninstalled, but Windows Security still lists it as switched on. While it does, Microsoft Defender stays off, so nothing is scanning this PC.`
            : 'Windows Security reports no antivirus switched on.', 'wide warn'], ...rows],
        acts: [fix(true), security] };
      const what = active.defender ? 'Microsoft Defender' : active.name;
      return { st: !active.current || ghosts.length ? 'warn' : 'ok', val: active.defender ? 'Defender' : plain(active.name), note: active.current ? 'on and up to date' : 'out of date',
        title: active.current ? `${what} is protecting this PC` : `${what} is out of date`, rows,
        acts: [fix(false), security, active.defender ? ['Quick scan', () => act('tools.maintain', { id: 'defender' }, 'Started in an administrator console')] : null] };
    }
    case 'update': {
      const s = D.status, u = D.update;
      if (!s) return wait();
      const reboot = s.reboot && s.reboot.length ? s.reboot : null;
      const open = ['Open Windows Update', () => act('tools.open', { id: 'update' }), 'primary'];
      if (!u && !reboot) return wait('Reading the update history…');
      const at = u && !u.error ? u.at : null, days = at ? tbDays(at) : null;
      return { st: reboot || (u && !u.error && (days == null || days > 45)) ? 'warn' : u && u.error ? 'none' : 'ok',
        val: reboot ? 'Restart' : at ? tbAge(at) : u && u.error ? '?' : 'Never', note: reboot ? 'to finish updating' : at ? 'since last update' : 'no update history',
        title: reboot ? 'A restart finishes installing updates' : at ? `Last update installed ${tbAgo(at)}` : 'No updates installed yet', rows: [
          ['Last installed', at ? `${tbDate(at)} · ${u.title}` : u && u.error ? u.error : '–', 'wide'],
          ['Restart pending', reboot ? reboot.join(' ') : 'No', reboot ? 'wide warn' : 'wide']],
        acts: [open, reboot ? ['Restart…', () => go('power')] : null] };
    }
    case 'crash': {
      const c = D.crashes;
      if (!c) return wait();
      if (c.error) return failed(c.error);
      const recent = c.incidents.filter((i) => tbDays(i.at) <= 30), blue = recent.filter((i) => i.kind !== 'power').length;
      const last = recent[0], app = c.apps[0];
      return { st: !recent.length ? 'ok' : blue || recent.length >= 3 ? 'bad' : 'warn', val: recent.length ? String(recent.length) : 'None',
        note: recent.length ? 'stops in 30 days' : 'crashes in 30 days',
        title: recent.length ? `${tbPlural(recent.length, 'unexpected stop')} in 30 days` : 'No crashes in 30 days', rows: [
          ['Blue screens', String(recent.filter((i) => i.kind === 'bugcheck').length)], ['Shut off', String(recent.filter((i) => i.kind === 'power').length)],
          ['Most recent', last ? `${tbDate(last.at)} · ${tbIncident(last).head}` : '–', 'wide'],
          ['App crashes', app ? `${app.app.replace(/\.exe$/i, '')} failed most often: ${app.hangs === app.count ? `stopped responding ${tbPlural(app.count, 'time')}` : app.hangs ? `${app.count} crashes and hangs` : `crashed ${tbPlural(app.count, 'time')}`}` : 'None in 30 days', 'wide']],
        acts: [['See the history', () => x.show('diag'), 'primary']] };
    }
    case 'drive': {
      const sl = D.slow;
      if (!sl) return wait();
      if (sl.error) return failed(sl.error);
      const c = (sl.drives || []).find((d) => /^c:/i.test(d.d)) || (sl.drives || [])[0];
      if (!c) return { st: 'none', val: '–', note: 'no drive found', title: 'No drive found', rows: [] };
      const free = c.free / c.size, hiber = D.status && D.status.hiber;
      return { st: free >= 0.15 ? 'ok' : free >= 0.07 ? 'warn' : 'bad', val: fmtBytes(c.free, 0), note: `free of ${fmtBytes(c.size, 0)}`, meter: 1 - free,
        title: free >= 0.15 ? `${pct(free)} of drive C: is free` : `Drive C: is ${pct(1 - free)} full`, rows: [
          ['Free', `${fmtBytes(c.free)} (${pct(free)})`], ['Used', fmtBytes(c.size - c.free)],
          hiber ? ['Hibernation file', `${fmtBytes(hiber)}, freed by turning hibernation off under Tweaks.`, 'wide'] : null],
        acts: [['Clean junk', () => go('storage'), 'primary'], hiber ? ['Hibernation…', () => x.show('tweaks')] : null] };
    }
    case 'apps': {
      const a = D.apps;
      if (!a) return wait();
      if (a.error) return failed(a.error);
      const bloat = a.list.filter((p) => p.kind === 'bloat'), opt = a.list.filter((p) => p.kind === 'optional');
      return { st: bloat.length ? 'warn' : 'ok', val: bloat.length ? String(bloat.length) : 'None', note: bloat.length ? 'safe to remove' : `${opt.length} optional`,
        title: bloat.length ? `${tbPlural(bloat.length, 'preinstalled app')} can go` : 'No unwanted apps found', rows: [
          ['Safe to remove', bloat.map((p) => p.title).join(', ') || 'None', 'wide'], ['Optional', `${tbPlural(opt.length, 'app')} you may not use`, 'wide']],
        acts: [['Review apps', () => x.show('apps'), 'primary']] };
    }
    case 'privacy': {
      const t = D.tweaks;
      if (!t) return wait();
      if (t.error) return failed(t.error);
      const mine = t.filter((w) => w.group === 'ads' || w.group === 'tracking'), on = mine.filter((w) => w.on).length;
      const part = (g) => { const l = t.filter((w) => w.group === g); return `${l.filter((w) => w.on).length} of ${l.length} on`; };
      return { st: mine.length && on / mine.length >= 0.8 ? 'ok' : 'warn', val: `${on}/${mine.length}`, note: 'protections on',
        title: on === mine.length ? 'Ads and tracking are turned down' : `${tbPlural(mine.length - on, 'privacy switch', 'privacy switches')} still off`, rows: [
          ['Ads & suggestions', part('ads')], ['Tracking & data', part('tracking')]],
        acts: [['Review', () => x.show('privacy'), 'primary']] };
    }
    case 'drivers': {
      const d = D.drivers;
      if (!d) return wait('Reading the driver store…');
      if (d.error) return failed(d.error);
      return { st: d.reclaim >= 1073741824 ? 'warn' : 'ok', val: d.reclaim ? fmtBytes(d.reclaim, 1) : 'None', note: d.old ? `in ${tbPlural(d.old, 'old package')}` : 'old drivers kept',
        title: d.old ? `${fmtBytes(d.reclaim)} of old drivers` : 'No old drivers kept', rows: [
          ['Driver store', `${fmtBytes(d.total)} in ${d.list.length} packages`], ['Old versions', d.old ? `${d.old}, ${fmtBytes(d.reclaim)}` : 'None']],
        acts: [['Review drivers', () => x.show('drivers'), 'primary']] };
    }
  }
  return wait();
}

// ---------------------------------------------------------------- the bay
function tbBuildBay(data, x) {
  const { W, H, LX, LY, S, MW, MH } = TB_BAY;
  const HINT = 'Point at a module to see what it found, or drag the background to look around.';
  const parts = {}, mods = [];
  let active = null, drag = null, found = {};
  const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
  const hot = (el, id) => {
    el.dataset.part = id; parts[id] = el; el.tabIndex = 0;
    el.addEventListener('mouseover', (e) => { if (e.target.closest('[data-part]') === el) pick(id); });
    el.addEventListener('focusin', () => pick(id));
    return el;
  };
  const box = (cls, t, ...top) => h('div', { class: `nbox ${cls}`, style: `--t:${t}px` }, h('i', { class: 'nb-base' }),
    h('i', { class: 'nb-side f' }), h('i', { class: 'nb-side b' }), h('i', { class: 'nb-side l' }), h('i', { class: 'nb-side r' }), h('div', { class: 'nb-top' }, top));

  // the laptop, whose screen sums the check-up up
  const C = laptopChassis();
  const scr = { word: h('div', { class: 'tb-scr-word' }, 'Checking…'), line: h('div', { class: 'tb-scr-line' }, ''), dots: h('div', { class: 'tb-scr-dots' }, TB_CHECKS.map(() => h('i'))) };
  C.screen.append(h('div', { class: 'tb-scr' }, h('div', { class: 'tb-scr-cap' }, 'Check-up'), scr.word, scr.line, scr.dots));
  hot(C.model, 'laptop');

  // the modules, and a lead from each into the side of the laptop
  const NS = 'http://www.w3.org/2000/svg';
  const leads = document.createElementNS(NS, 'svg');
  leads.setAttribute('class', 'tb-leads'); leads.setAttribute('viewBox', `0 0 ${W} ${H}`);
  const plugs = [];
  for (const c of TB_CHECKS) {
    const left = c.side === 0, mx = left ? 34 : W - 34 - MW, my = 28 + c.row * 98;
    const val = h('b', { class: 'tb-val' }, '…'), note = h('small', { class: 'tb-note' }, 'checking');
    const el = box('tb-mod', 12, h('span', { class: 'tb-label' }, c.label), h('i', { class: 'tb-led' }), tbIcon(c.id, 'tb-ico'), val, note);
    el.style.cssText += `;left:${mx}px;top:${my}px;width:${MW}px;height:${MH}px`;
    el.dataset.st = 'wait';
    hot(el, c.id);
    // the lead: from the module's inner edge to a port on the laptop's side
    const x1 = left ? mx + MW : mx, y1 = my + MH / 2, x2 = left ? LX - 1 : LX + 460 * S + 1, y2 = LY + 40 + c.row * 32, dir = left ? 1 : -1;
    const d = `M${x1} ${y1} C${x1 + dir * 74} ${y1} ${x2 - dir * 58} ${y2} ${x2} ${y2}`;
    const g = document.createElementNS(NS, 'g');
    for (const cls of ['shadow', 'lead', 'flow']) { const p = document.createElementNS(NS, 'path'); p.setAttribute('d', d); p.setAttribute('class', cls); g.append(p); }
    g.dataset.st = 'wait';
    leads.append(g);
    const plug = h('i', { class: 'tb-plug', style: `left:${left ? x2 - 9 : x2 - 1}px;top:${y2 - 4.5}px` });
    plug.dataset.st = 'wait';
    plugs.push(plug);
    mods.push({ c, el, val, note, g, plug });
  }

  const world = h('div', { class: 'tb scanning' }, h('i', { class: 'pd-floor' }), leads, h('i', { class: 'tb-beam' }), C.model, mods.map((m) => m.el), plugs);

  // ---- the view: same sums as the power deck, so the whole bench stays in the frame
  const HOME = { rx: 50, rz: -6, zoom: 1, px: 0, py: 0 }, view = { ...HOME };   // px, py: the right button's shift
  const PERSPECTIVE = 1700, EDGE = { side: 22, top: 16, bottom: 34 };
  const FRAME = [[22, 22, 0], [W - 22, 22, 0], [22, H - 12, 0], [W - 22, H - 12, 0], [LX, LY - 38, 177], [LX + 460 * S, LY - 38, 177]].map(([px, py, pz]) => [px - W / 2, py - H / 2, pz]);
  function fit() {
    const w = stage.clientWidth, ht = stage.clientHeight;
    if (!w || !ht) return;
    const r = Math.PI / 180, cz = Math.cos(view.rz * r), sz = Math.sin(view.rz * r), cx = Math.cos(view.rx * r), sx = Math.sin(view.rx * r);
    const pts = FRAME.map(([px, py, pz]) => { const y1 = px * sz + py * cz; return [px * cz - py * sz, y1 * cx - pz * sx, y1 * sx + pz * cx]; });
    const ox = w / 2, oy = ht * 0.3;
    const bounds = (s, mx, my) => {
      let l = 1e9, rt = -1e9, t = 1e9, b = -1e9;
      for (const [px, py, pz] of pts) {
        const f = PERSPECTIVE / (PERSPECTIVE - s * pz), sx2 = ox + (mx + s * px - ox) * f, sy2 = oy + (my + s * py - oy) * f;
        l = Math.min(l, sx2); rt = Math.max(rt, sx2); t = Math.min(t, sy2); b = Math.max(b, sy2);
      }
      return [l, rt, t, b];
    };
    const place = (s) => {
      let mx = w / 2, my = ht / 2, b;
      for (let i = 0; i < 4; i++) { b = bounds(s, mx, my); mx += w / 2 - (b[0] + b[1]) / 2; my += (EDGE.top + ht - EDGE.bottom) / 2 - (b[2] + b[3]) / 2; }
      b = bounds(s, mx, my);
      return { mx, my, ok: b[1] - b[0] <= w - 2 * EDGE.side && b[3] - b[2] <= ht - EDGE.top - EDGE.bottom };
    };
    let lo = 0.3, hi = 1.25;
    if (place(hi).ok) lo = hi;
    else for (let i = 0; i < 12; i++) { const mid = (lo + hi) / 2; if (place(mid).ok) lo = mid; else hi = mid; }
    const at = place(lo);
    world.style.setProperty('--zoom', (lo * view.zoom).toFixed(4));
    world.style.setProperty('--tx', (at.mx - w / 2 + view.px).toFixed(1) + 'px'); world.style.setProperty('--ty', (at.my - ht / 2 + view.py).toFixed(1) + 'px');
  }
  const setView = (v) => { Object.assign(view, v); world.style.setProperty('--rx', view.rx + 'deg'); world.style.setProperty('--rz', view.rz + 'deg'); fit(); };
  const stage = h('div', { class: 'tb-stage' }, world, h('div', { class: 'kl-info' }, HINT),
    h('div', { class: 'kl-views' }, h('button', { class: 'btn sm', onclick: () => x.recheck() }, 'Check again'), h('button', { class: 'btn sm', onclick: () => setView(HOME) }, 'Reset view')));
  stage.dataset.st = 'wait';
  setView({});
  lapWheelZoom(stage, () => view.zoom, (z) => setView({ zoom: z, px: view.px * z / view.zoom, py: view.py * z / view.zoom }), 0.6, 2.4);
  lapRightPan(stage, () => [view.px, view.py], (x, y) => setView({ px: x, py: y }), () => view.zoom);
  new ResizeObserver(() => { fit(); if (stage.clientWidth) requestAnimationFrame(() => stage.classList.add('live')); }).observe(stage);
  stage.addEventListener('pointerdown', (e) => {
    if (e.button !== 0 || e.target.closest('.kl-views')) return;
    drag = { x: e.clientX, y: e.clientY, moved: false, onPart: !!e.target.closest('[data-part]') };
    stage.setPointerCapture(e.pointerId);
  });
  stage.addEventListener('pointermove', (e) => {
    if (!drag) return;
    const dx = e.clientX - drag.x, dy = e.clientY - drag.y;
    if (!drag.moved && Math.abs(dx) + Math.abs(dy) < 5) return;
    drag.moved = true; drag.x = e.clientX; drag.y = e.clientY; stage.classList.add('grabbing');
    setView({ rz: clamp(view.rz + dx * 0.35, -70, 70), rx: clamp(view.rx - dy * 0.3, 14, 78) });
  });
  const endDrag = (e) => {
    const tap = drag && !drag.moved && !drag.onPart && e.type === 'pointerup';
    drag = null; stage.classList.remove('grabbing');
    if (tap) pick(null);
  };
  stage.addEventListener('pointerup', endDrag); stage.addEventListener('pointercancel', endDrag);

  // ---- the readout under the bench
  const title = h('h2', { class: 'insp-title' }, ''), sub = h('div', { class: 'insp-sub' }, ''), meter = h('div', { class: 'insp-meter' }, h('i'));
  const rows = h('dl', { class: 'pd-rows' }), acts = h('div', { class: 'tb-acts' });
  const read = h('div', { class: 'pd-read tb-read' }, h('div', {}, sub, title, meter, acts), rows);
  const COLOR = { ok: 'var(--ok)', warn: 'var(--warn)', bad: 'var(--bad)', wait: 'var(--accent)', none: 'var(--dim)' };

  function summary() {
    const done = mods.filter((m) => found[m.c.id].st !== 'wait'), bad = done.filter((m) => found[m.c.id].st === 'bad'), warn = done.filter((m) => found[m.c.id].st === 'warn');
    const n = bad.length + warn.length, checking = mods.length - done.length;
    return { bad: bad.length, n, checking, st: bad.length ? 'bad' : warn.length ? 'warn' : checking ? 'wait' : 'ok',
      word: n ? `${n} to look at` : checking ? 'Checking…' : 'All clear',
      line: checking ? `${done.length} of ${mods.length} checks done` : `${mods.length - n} of ${mods.length} checks fine` };
  }
  let shown = '';
  function render() {
    const m = active && active !== 'laptop' ? mods.find((q) => q.c.id === active) : null;
    let d;
    if (m) d = { sub: m.c.label, ...found[m.c.id] };
    else {
      const s = summary();
      d = { sub: 'Check-up', title: s.word, st: s.st, meter: null,
        rows: mods.map((q) => [q.c.label, found[q.c.id].st === 'wait' ? 'Checking…' : found[q.c.id].title, found[q.c.id].st === 'bad' || found[q.c.id].st === 'warn' ? 'warn' : null]) };
    }
    const sig = JSON.stringify([active, d.title, d.st, d.rows, d.meter, (d.acts || []).map((a) => a && a[0])]);
    if (sig === shown) return;
    shown = sig;
    sub.textContent = d.sub; title.textContent = d.title;
    read.style.setProperty('--pc', COLOR[d.st] || 'var(--dim)');
    meter.style.visibility = d.meter == null ? 'hidden' : 'visible';
    meter.firstChild.style.width = `${clamp(d.meter || 0, 0, 1) * 100}%`;
    rows.replaceChildren(...(d.rows || []).filter(Boolean).map(([k, v, cls]) => h('div', { class: cls || null }, h('dt', {}, k), h('dd', {}, String(v ?? '–')))));
    acts.replaceChildren(...(d.acts || []).filter(Boolean).map(([label, fn, cls]) => h('button', { class: 'btn' + (cls ? ` ${cls}` : ''), onclick: fn }, label)));
  }
  function pick(id) {
    if ((drag && drag.moved) || id === active) return;
    if (active && parts[active]) { parts[active].classList.remove('on'); mods.forEach((m) => m.g.classList.toggle('on', false)); }
    active = id;
    if (id && parts[id]) { parts[id].classList.add('on'); const m = mods.find((q) => q.c.id === id); if (m) m.g.classList.add('on'); }
    render();
  }

  function paint() {
    found = {};
    for (const m of mods) {
      let r;
      try { r = tbCheck(m.c.id, data.D, x); } catch (e) { console.warn(e); r = { st: 'none', val: '?', note: 'could not check', title: e.message, rows: [] }; }
      if (m.c.keys.some((k) => data.busy(k)) && r.st !== 'wait') r = { ...r, st: 'wait', note: 'checking again' };
      found[m.c.id] = r;
      m.el.dataset.st = m.g.dataset.st = m.plug.dataset.st = r.st;
      m.val.textContent = r.val; m.note.textContent = r.note || '';
    }
    const s = summary();
    world.classList.toggle('scanning', s.checking > 0);
    stage.dataset.st = s.st;
    scr.word.textContent = s.word; scr.line.textContent = s.line;
    [...scr.dots.children].forEach((dot, i) => { dot.dataset.st = found[mods[i].c.id].st; });
    render();
  }

  paint();
  return { el: h('div', { class: 'tb-bay' }, stage, read), paint };
}

// ----------------------------------------------------------------- tabs
const TB_TABS = [
  ['apps', 'Debloat', 'apps'], ['privacy', 'Privacy', 'privacy'], ['tweaks', 'Tweaks', 'tweaks'], ['repair', 'Repair', 'repair'],
  ['diag', 'Diagnostics', 'crash'], ['drivers', 'Drivers', 'drivers'], ['windows', 'Windows tools', 'window'],
];

function toolsPage(root) {
  const data = tbData();
  let tab = 'apps';
  const body = h('div', { class: 'tb-body' });
  const btns = {}, badges = {};
  const bar = h('div', { class: 'tb-tabbar', role: 'tablist' }, TB_TABS.map(([id, label, icon]) => {
    badges[id] = h('span', { class: 'badge', hidden: true });
    return (btns[id] = h('button', { class: 'tb-tab', role: 'tab', onclick: () => show(id, false) }, tbIcon(icon), label, badges[id]));
  }));
  const x = {
    show: (id) => show(id, true),
    recheck: () => { for (const k of ['status', 'av', 'update', 'crashes', 'slow', 'apps', 'tweaks', 'drivers', ...(state.admin ? ['restore'] : [])]) data.load(k, true); },
    fixGhost: async () => {
      const av = data.D.av && !data.D.av.error ? data.D.av : [], ghosts = av.filter((a) => a.ghost), kept = av.some((a) => a.defender && a.policyOff);
      if (!state.admin) return tbNeedsAdmin('Removing the leftover antivirus entries');
      const names = [...new Set(ghosts.map((a) => a.name))].join(' and ') || 'the leftover entries';
      if (!await ask({ title: `Remove ${names} from Windows Security?`, text: 'Its program files are already gone. Only its entries are left.', why: TB_GHOST_WHY, risk: 'caution', ok: 'Remove entries' })) return;
      if (await act('tune.fix', { id: 'ghostav', ack: true }, kept ? 'Leftover entries removed. Defender stays off: a policy keeps it off.' : 'Leftover entries removed. Microsoft Defender should switch itself on within a minute.')) {
        for (const ms of [3000, 15000, 45000]) setTimeout(() => { if (root.isConnected) data.load('av', true); }, ms);
      }
    },
  };
  const bay = tbBuildBay(data, x);
  const views = { apps: tbAppsTab(data), privacy: tbTweakTab(data, [['ads', 'Ads & suggestions', 'Windows advertises apps, services and itself in many places. Each switch turns one of them off.'], ['tracking', 'Tracking & data', 'What Windows collects about you and sends to Microsoft.']], true),
    tweaks: tbTweakTab(data, [['explorer', 'File Explorer & taskbar', 'Settings Windows has no switch for, or hides away.'], ['system', 'System, updates & games', 'Things Windows decides for you unless told otherwise.']]),
    repair: tbRepairTab(data), diag: tbDiagTab(data), drivers: tbDriversTab(data), windows: tbWindowsTab() };

  function show(id, scroll) {
    tab = id;
    for (const [k, b] of Object.entries(btns)) { b.classList.toggle('on', k === id); b.setAttribute('aria-selected', String(k === id)); }
    views[id].open(body);
    if (scroll) bar.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }
  function badge() {
    const D = data.D, set = (id, text, cls) => { badges[id].textContent = text || ''; badges[id].className = 'badge' + (cls ? ` ${cls}` : ''); badges[id].hidden = !text; };
    const bloat = D.apps && !D.apps.error ? D.apps.list.filter((a) => a.kind === 'bloat').length : 0;
    set('apps', bloat ? String(bloat) : '', 'warn');
    const t = D.tweaks && !D.tweaks.error ? D.tweaks.filter((w) => w.group === 'ads' || w.group === 'tracking') : null;
    set('privacy', t ? `${t.filter((w) => w.on).length}/${t.length}` : '', t && t.filter((w) => w.on).length / t.length < 0.8 ? 'warn' : 'ok');
    const inc = D.crashes && !D.crashes.error ? D.crashes.incidents.filter((i) => tbDays(i.at) <= 30).length : 0;
    set('diag', inc ? String(inc) : '', 'warn');
    set('drivers', D.drivers && !D.drivers.error && D.drivers.reclaim > 0 ? fmtBytes(D.drivers.reclaim, 1) : '', '');
  }
  data.on((key) => { bay.paint(); badge(); if (views[tab].keys.includes(key)) views[tab].draw(); });

  root.append(bay.el, bar, body);
  show(tab, false);
  badge();
  for (const k of ['status', 'av', 'slow', 'tweaks', 'apps', 'crashes', 'update', 'drivers']) data.load(k);
  if (state.admin) data.load('restore');
}

// ---------------------------------------------------------------- debloat
// Programs installed the old way that came with the laptop or with Windows, matched by name in the Apps list.
const TB_DESKTOP_BLOAT = [
  [/^mcafee/i, 'The trial antivirus the laptop came with. While it is installed, Microsoft Defender stays off.'],
  [/^norton/i, 'A trial antivirus. While it is installed, Microsoft Defender stays off.'],
  [/^lenovo now$/i, 'Lenovo’s hub for offers and app suggestions.'],
  [/^lenovo ai now/i, 'Lenovo’s AI assistant.'],
  [/^wildtangent/i, 'A games store installed to advertise games.'],
  [/^(booking\.com|expressvpn|amazon alexa|dropbox (promotion|offer))/i, 'A promoted app installed with the laptop.'],
];
const TB_APP_GROUPS = [
  ['bloat', 'Safe to remove', 'Ads, trials and apps Microsoft has retired.'],
  ['optional', 'Remove if you do not use them', 'Each one works, but plenty of people never open it.'],
  ['other', 'Other Store apps', 'Installed from Microsoft Store, by you or with Windows.'],
  ['keep', 'Better kept', 'Something on this laptop depends on these. You are asked before one goes.'],
];

function tbAppsTab(data) {
  const pick = new Set();
  let seeded = false, everyone = false, box = null, busy = false;
  function draw() {
    if (!box) return;
    const a = data.D.apps;
    if (!a || data.busy('apps') && !a.list) return box.replaceChildren(loading('Listing Store apps…'));
    if (a.error) return box.replaceChildren(h('div', { class: 'empty' }, `Could not list the apps: ${a.error}`));
    if (!seeded) { a.list.filter((p) => p.kind === 'bloat').forEach((p) => pick.add(p.full)); seeded = true; }
    for (const f of [...pick]) if (!a.list.some((p) => p.full === f)) pick.delete(f);

    const btn = h('button', { class: 'btn primary', onclick: () => remove(btn) });
    const sync = () => { btn.textContent = pick.size ? `Remove ${tbPlural(pick.size, 'app')}` : 'Remove selected'; btn.disabled = !pick.size || busy; };
    const row = (p) => h('label', { class: 'tb-app' + (p.risk ? ` risk-${p.risk}` : '') },
      h('input', { type: 'checkbox', checked: pick.has(p.full), onchange: (e) => { if (e.target.checked) pick.add(p.full); else pick.delete(p.full); sync(); } }),
      p.icon ? h('img', { class: 'ico', src: p.icon, alt: '' }) : tbInitial(p.title),
      h('span', { class: 'tb-app-t' }, h('span', { class: 'named' }, h('b', {}, p.title), riskTag(p, p.title)), h('small', { title: p.what ? `${p.what}\n${p.id}` : p.id }, p.what || p.id)),
      h('span', { class: 'tb-app-v' }, p.ver));
    const group = ([kind, name, desc]) => {
      const list = a.list.filter((p) => p.kind === kind).sort((p, q) => p.title.localeCompare(q.title));
      if (!list.length) return kind === 'bloat' ? h('div', { class: 'card span6 tb-group' }, h('h3', {}, name), h('div', { class: 'tb-clean' }, tbIcon('av'), 'Nothing left here. This laptop is clean.')) : null;
      const all = list.every((p) => pick.has(p.full));
      return h('div', { class: `card span6 tb-group g-${kind}` },
        h('h3', {}, h('span', {}, name, h('span', { class: 'tb-count' }, String(list.length))),
          kind === 'keep' ? null : h('button', { class: 'btn sm', onclick: () => { for (const p of list) if (all) pick.delete(p.full); else pick.add(p.full); draw(); } }, all ? 'Clear' : 'Select all')),
        h('div', { class: 'sub' }, desc), h('div', { class: 'tb-apps' }, list.map(row)));
    };
    const desk = tbDesktopBloat(data);
    box.replaceChildren(
      h('div', { class: 'toolbar tb-sticky' }, btn,
        state.admin ? h('label', { class: 'chk' }, h('input', { type: 'checkbox', checked: everyone, onchange: (e) => { everyone = e.target.checked; } }), 'Also for new accounts and after big updates') : null,
        h('span', { class: 'grow' }), h('span', { class: 'dim' }, 'Removed apps can be installed again from Microsoft Store.'),
        h('button', { class: 'btn', onclick: () => data.load('apps', true) }, 'Refresh')),
      h('div', { class: 'grid' }, TB_APP_GROUPS.map(group), desk));
    sync();
  }
  async function remove(btn) {
    const a = data.D.apps, chosen = a.list.filter((p) => pick.has(p.full)), keep = chosen.filter((p) => p.risk);
    if (!chosen.length) return;
    if (!await ask({ title: `Remove ${tbPlural(chosen.length, 'app')}?`, text: `${chosen.map((p) => p.title).join(', ')}. You can install them again from Microsoft Store.`,
      why: keep.length ? keep.map((p) => `${p.title}: ${p.why}`).join(' ') : null, risk: keep.length ? 'caution' : null, ok: 'Remove' })) return;
    busy = true; btn.disabled = true; btn.replaceChildren(h('span', { class: 'spin' }), `Removing ${tbPlural(chosen.length, 'app')}…`);
    const res = await tbTry('tune.appRemove', { names: chosen.map((p) => p.full), everyone: everyone && state.admin, ack: true });
    busy = false;
    if (res) {
      const ok = res.filter((r) => r.ok), bad = res.filter((r) => !r.ok);
      for (const r of ok) pick.delete(r.f);
      if (ok.length) toast(`Removed ${tbPlural(ok.length, 'app')}`);
      if (bad.length) { const p = a.list.find((q) => q.full === bad[0].f); toast(`${p ? p.title : bad[0].f} was not removed: ${bad[0].err}`, true); }
    }
    data.load('apps', true);
  }
  // The desktop-program part: matched in the full Apps list, removed with the program's own uninstaller.
  function tbDesktopBloat() {
    const inst = data.D.installed;
    if (!inst) { data.load('installed'); return null; }
    if (inst.error) return null;
    const found = inst.map((r) => ({ r, m: TB_DESKTOP_BLOAT.find(([re]) => re.test(r.name)) })).filter((q) => q.m && q.r.can);
    if (!found.length) return null;
    return h('div', { class: 'card span12 tb-group' }, h('h3', {}, h('span', {}, 'Desktop programs', h('span', { class: 'tb-count' }, String(found.length)))),
      h('div', { class: 'sub' }, 'Installed the classic way, so each is removed by its own uninstaller.'),
      h('div', { class: 'tb-apps' }, found.map(({ r, m }) => h('div', { class: 'tb-app' }, h('span'), tbInitial(r.name),
        h('span', { class: 'tb-app-t' }, h('span', { class: 'named' }, h('b', {}, r.name), riskTag(r, r.name)), h('small', {}, m[1])),
        r.risk === 'protected' ? h('span') : h('button', { class: 'btn sm ' + (r.risk ? 'warn' : 'danger'), onclick: async () => {
          if (await sure(r, r.name, { title: `Uninstall ${r.name}?`, text: 'Its own uninstaller opens and may ask a few questions.', ok: 'Uninstall' })) {
            if (await act('apps.uninstall', { key: r.key, ack: true }, 'Uninstaller started')) setTimeout(() => data.load('installed', true), 20000);
          }
        } }, 'Uninstall')))));
  }
  return { keys: ['apps', 'installed'], draw, open: (b) => { box = b; draw(); } };
}

// ----------------------------------------------------------- privacy, tweaks
// bulk: whether each card offers to turn all its switches on, which suits privacy (on is always the
// safer choice) but not preferences such as where the taskbar icons sit.
function tbTweakTab(data, groups, bulk) {
  let box = null, explorer = false;
  function draw() {
    if (!box) return;
    const t = data.D.tweaks;
    if (!t) return box.replaceChildren(loading());
    if (t.error) return box.replaceChildren(h('div', { class: 'empty' }, `Could not read the settings: ${t.error}`));
    const hiber = data.D.status && data.D.status.hiber;
    const flip = async (w, sw) => {
      const to = !w.on;
      if (to && w.risk === 'caution' && !await ask({ title: `${w.title}?`, why: w.why, risk: 'caution', ok: 'Turn on' })) return;
      sw.disabled = true; sw.classList.add('busy');
      const r = await tbTry('tune.setTweak', { id: w.id, on: to, ack: true });
      if (r) {
        w.on = !!r.on;
        if (w.on !== to) toast(`Windows did not keep “${w.title}”.`, true);
        else if (w.after === 'explorer') explorer = true;
      }
      data.touch('tweaks');
    };
    const row = (w) => {
      const locked = w.admin && !state.admin;
      const sw = h('button', { class: 'tb-sw' + (w.on ? ' on' : ''), role: 'switch', disabled: locked, title: locked ? 'Needs administrator rights' : null, onclick: () => flip(w, sw) });
      sw.setAttribute('aria-checked', String(w.on)); sw.setAttribute('aria-label', w.title);
      const what = w.id === 'hibernate' && hiber ? `${w.what} Frees ${fmtBytes(hiber)}.` : w.what;
      return h('div', { class: 'tb-tw' + (w.on ? ' on' : '') + (locked ? ' locked' : '') },
        h('div', {}, h('span', { class: 'named' }, h('b', {}, w.title), riskTag(w, w.title)), h('small', {}, what),
          w.admin || w.after ? h('div', { class: 'tb-tags' }, w.admin ? h('span', { class: 'pill' + (locked ? ' warn' : '') }, 'Admin') : null,
            w.after === 'explorer' ? h('span', { class: 'pill' }, 'Shows after File Explorer restarts') : null) : null),
        sw);
    };
    const card = ([g, name, desc]) => {
      const list = t.filter((w) => w.group === g), on = list.filter((w) => w.on).length;
      const can = list.filter((w) => !w.on && !w.risk && !(w.admin && !state.admin));
      return h('div', { class: 'card span6 tb-group' },
        h('h3', {}, h('span', {}, name, h('span', { class: 'tb-count' }, `${on} of ${list.length} on`)),
          bulk && can.length ? h('button', { class: 'btn sm', onclick: async (e) => {
            const b = e.target; b.disabled = true;
            let changed = 0;
            for (const w of can) { const r = await tbTry('tune.setTweak', { id: w.id, on: true, ack: true }); if (!r) break; w.on = !!r.on; if (w.on) changed++; if (w.after === 'explorer') explorer = true; }
            if (changed) toast(`${tbPlural(changed, 'switch', 'switches')} turned on`);
            data.touch('tweaks');
          } }, `Turn ${can.length === list.length - on ? 'all' : can.length} on`) : null),
        h('div', { class: 'sub' }, desc), h('div', { class: 'tb-tws' }, list.map(row)));
    };
    const anyLocked = t.some((w) => groups.some(([g]) => g === w.group) && w.admin && !state.admin);
    box.replaceChildren(
      explorer ? h('div', { class: 'note tb-note' }, h('span', {}, 'Some changes show once File Explorer restarts.'),
        h('button', { class: 'btn sm', onclick: async () => {
          if (!await ask({ title: 'Restart File Explorer?', why: TB_EXPLORER_WHY, risk: 'caution', ok: 'Restart' })) return;
          if (await act('tune.fix', { id: 'explorer', ack: true }, 'File Explorer restarted')) { explorer = false; draw(); }
        } }, 'Restart File Explorer')) : null,
      anyLocked ? adminNote('Switches marked Admin change settings for the whole PC, which') : null,
      h('div', { class: 'grid' }, groups.map(card)),
      h('div', { class: 'sub tb-foot' }, 'Turning a switch off puts back what Windows does by default. Mouse, keyboard and touchpad settings are on Connected devices.'));
  }
  return { keys: ['tweaks', 'status'], draw, open: (b) => { box = b; draw(); } };
}

// ------------------------------------------------------------------ repair
// m: an administrator console (tools.maintain) · fix: in the background (tune.fix) · open: a Windows tool · run: anything else
const TB_FIXES = [
  ['Repair Windows', 'Each opens an administrator console so you can watch it work. Windows asks for permission first.', '#28beff', [
    { m: 'sfc', icon: 'files', t: 'Repair system files', d: 'Checks every Windows file and replaces damaged ones. About 10 minutes.' },
    { m: 'dism', icon: 'layers', t: 'Repair the Windows image', d: 'Downloads clean copies of what sfc repairs from. Run it when sfc cannot fix something.' },
    { m: 'chkdsk', icon: 'drive', t: 'Check drive C:', d: 'Looks for file-system errors while Windows keeps running.' },
    { m: 'optimize', icon: 'gauge', t: 'Optimize drive C:', d: 'Tells the SSD which blocks are free (TRIM), which keeps it fast.' },
    { m: 'componentclean', icon: 'trash', t: 'Clean update leftovers', d: 'Removes old copies of Windows components that updates replaced.' },
  ]],
  ['Fix a problem', 'For the things that go wrong now and then.', '#8d9bff', [
    { fix: 'explorer', icon: 'folder', t: 'Restart File Explorer', d: 'When the taskbar, Start or desktop stops responding.', why: TB_EXPLORER_WHY, done: 'File Explorer restarted' },
    { fix: 'sound', icon: 'sound', admin: true, t: 'Restart the sound service', d: 'When sound stops, or a headset is not picked up.', why: 'Sound stops for a moment, and apps that are playing audio may need restarting.', done: 'Sound service restarted' },
    { fix: 'icons', icon: 'image', t: 'Rebuild the icon cache', d: 'When icons show blank or wrong pictures.', done: 'Icon cache rebuilt' },
    { fix: 'store', icon: 'bag', t: 'Reset Microsoft Store', d: 'When the Store will not open or downloads are stuck. It opens when done.', done: 'Resetting the Store…' },
    { run: () => act('net.flushDns', {}, 'DNS cache flushed'), icon: 'globe', t: 'Flush DNS', d: 'When websites stop loading after a network change.' },
    { m: 'netreset', icon: 'wifi', t: 'Reset the network', d: 'Resets Winsock and TCP/IP when nothing connects. Restart afterwards.',
      why: 'Network settings go back to how Windows set them up, and VPN or firewall apps may need reinstalling. The PC must restart to finish.' },
    { m: 'wureset', icon: 'update', t: 'Reset Windows Update', d: 'Clears its cache when updates fail again and again.',
      why: 'Windows Update starts over with an empty cache and downloads again. The update history in Settings starts empty; the old folders are kept, renamed .old.' },
    { m: 'timesync', icon: 'clock', t: 'Sync the clock', d: 'Sets the time from the internet when the clock is wrong.' },
  ]],
  ['Protection & backup', 'Before you change something big, make a way back.', '#28e08a', [
    { m: 'restorepoint', icon: 'restore', t: 'Create a restore point', d: 'A snapshot of system files and settings to go back to.' },
    { m: 'defender', icon: 'av', t: 'Quick virus scan', d: 'Microsoft Defender scans where malware usually hides.' },
    { open: 'sysrestore', icon: 'restore', t: 'System Restore', d: 'Go back to an earlier restore point.' },
    { open: 'security', icon: 'av', t: 'Windows Security', d: 'Virus protection, firewall and device security.' },
  ]],
  ['Reports', 'Detailed reports Windows can make but has no button for. Each opens in your browser.', '#9a6bff', [
    { run: () => act('power.batteryReport', {}, 'Opening the battery report…'), icon: 'battery', t: 'Battery report', d: 'Capacity, wear, and every charge and drain of the last days.' },
    { m: 'sleepstudy', icon: 'moon', t: 'Sleep study', d: 'What drained the battery while the laptop slept.' },
    { m: 'energy', icon: 'bolt', t: 'Energy report', d: 'Watches the PC for 60 seconds and lists what wastes power.' },
    { m: 'wlanreport', icon: 'wifi', t: 'Wi-Fi report', d: 'Every connection and drop of the last three days.' },
    { open: 'reliability', icon: 'crash', t: 'Reliability history', d: 'A timeline of crashes, failed updates and installs.' },
  ]],
];

function tbRepairTab() {
  function tile(f, color) {
    const badge = f.m ? 'Admin console' : f.fix ? (f.admin ? 'Needs admin' : 'Instant') : f.open ? 'Opens a Windows tool' : 'Instant';
    const go_ = async () => {
      if (f.admin && !state.admin) return tbNeedsAdmin(f.t);
      if (f.why && !await ask({ title: `${f.t}?`, text: f.d, why: f.why, risk: 'caution', ok: 'Go ahead' })) return;
      if (f.m) act('tools.maintain', { id: f.m }, 'Started in an administrator console');
      else if (f.fix) act('tune.fix', { id: f.fix, ack: true }, f.done || 'Done');
      else if (f.open) act('tools.open', { id: f.open });
      else f.run();
    };
    return h('button', { class: 'tb-fix' + (f.why ? ' warn' : ''), style: `--fc:${color}`, onclick: go_ },
      h('span', { class: 'chip' }, tbIcon(f.icon)), h('b', {}, f.t), h('small', {}, f.d),
      h('span', { class: 'badge' + (f.admin && !state.admin ? ' warn' : '') }, badge));
  }
  const el = h('div', {}, TB_FIXES.map(([name, desc, color, list]) => h('section', { class: 'tb-section' },
    h('h2', {}, name), h('div', { class: 'sub' }, desc), h('div', { class: 'tb-fixes' }, list.map((f) => tile(f, color))))));
  return { keys: [], draw: () => {}, open: (b) => b.replaceChildren(el) };
}

// ------------------------------------------------------------- diagnostics
// Stop codes seen most, with what usually causes them. Codes with 0x10000000 added are the same stop.
const TB_BUGCHECK = {
  0x0A: ['IRQL_NOT_LESS_OR_EQUAL', 'A driver used memory it should not have. Update drivers, starting with any installed just before.'],
  0x19: ['BAD_POOL_HEADER', 'A driver damaged system memory. Update drivers; run Memory Diagnostic if it repeats.'],
  0x1A: ['MEMORY_MANAGEMENT', 'Often failing memory or an unstable overclock or undervolt. Run Memory Diagnostic.'],
  0x1E: ['KMODE_EXCEPTION_NOT_HANDLED', 'A driver crashed. Update drivers, starting with any installed just before.'],
  0x24: ['NTFS_FILE_SYSTEM', 'A problem reading the drive’s file system. Run Check drive C: under Repair.'],
  0x3B: ['SYSTEM_SERVICE_EXCEPTION', 'A driver or system service crashed. Update the graphics driver first.'],
  0x50: ['PAGE_FAULT_IN_NONPAGED_AREA', 'A driver, or failing memory, read an invalid address. Update drivers and run Memory Diagnostic.'],
  0x7A: ['KERNEL_DATA_INPAGE_ERROR', 'Windows could not read back data from the drive or memory. Check the drive and run Memory Diagnostic.'],
  0x7E: ['SYSTEM_THREAD_EXCEPTION_NOT_HANDLED', 'A driver crashed. Update drivers, starting with any installed just before.'],
  0x7F: ['UNEXPECTED_KERNEL_MODE_TRAP', 'Usually hardware or overheating, sometimes a driver. Check temperatures and remove any overclock.'],
  0x9C: ['MACHINE_CHECK_EXCEPTION', 'The processor reported a hardware error. Update the BIOS and undo any overclock or undervolt.'],
  0x9F: ['DRIVER_POWER_STATE_FAILURE', 'A driver did not answer when the PC went to sleep or woke. Update the graphics, Wi-Fi and chipset drivers.'],
  0xA0: ['INTERNAL_POWER_ERROR', 'Power management failed, often around sleep or hibernation. Update the BIOS and chipset driver.'],
  0xBE: ['ATTEMPTED_WRITE_TO_READONLY_MEMORY', 'A driver wrote where it may not. Update drivers.'],
  0xC2: ['BAD_POOL_CALLER', 'A driver misused system memory. Update drivers.'],
  0xC5: ['DRIVER_CORRUPTED_EXPOOL', 'A driver damaged system memory. Update drivers.'],
  0xD1: ['DRIVER_IRQL_NOT_LESS_OR_EQUAL', 'A driver, often network or graphics, used memory it should not have. Update those drivers.'],
  0xEF: ['CRITICAL_PROCESS_DIED', 'A process Windows cannot run without stopped. Run Repair system files and Repair the Windows image.'],
  0xF4: ['CRITICAL_OBJECT_TERMINATION', 'A core process ended, often because the drive stopped responding. Check the drive.'],
  0xFC: ['ATTEMPTED_EXECUTE_OF_NOEXECUTE_MEMORY', 'A driver ran code from data memory. Update drivers.'],
  0x101: ['CLOCK_WATCHDOG_TIMEOUT', 'A processor core stopped responding. Update the BIOS and undo any overclock or undervolt.'],
  0x109: ['CRITICAL_STRUCTURE_CORRUPTION', 'Core Windows data was damaged, by a driver or failing memory.'],
  0x10E: ['VIDEO_MEMORY_MANAGEMENT_INTERNAL', 'The graphics driver failed. Reinstall it cleanly.'],
  0x113: ['VIDEO_DXGKRNL_FATAL_ERROR', 'The graphics system failed. Reinstall the graphics driver cleanly.'],
  0x116: ['VIDEO_TDR_FAILURE', 'The graphics driver stopped responding and could not recover. Reinstall it cleanly and watch GPU temperatures.'],
  0x117: ['VIDEO_TDR_TIMEOUT_DETECTED', 'The graphics driver stopped responding. Reinstall it cleanly and watch GPU temperatures.'],
  0x119: ['VIDEO_SCHEDULER_INTERNAL_ERROR', 'The graphics driver failed. Reinstall it cleanly.'],
  0x124: ['WHEA_UNCORRECTABLE_ERROR', 'The hardware reported an error it could not correct: processor, memory or a PCIe device. Update the BIOS and undo any overclock or undervolt.'],
  0x133: ['DPC_WATCHDOG_VIOLATION', 'A driver took too long, often storage or network. Update the SSD firmware and those drivers.'],
  0x139: ['KERNEL_SECURITY_CHECK_FAILURE', 'Windows found damaged data, from a driver or failing memory. Update drivers.'],
  0x13A: ['KERNEL_MODE_HEAP_CORRUPTION', 'A driver damaged memory. Update drivers, starting with graphics.'],
  0x144: ['BUGCODE_USB3_DRIVER', 'A USB device or its driver failed. Unplug hubs and docks to find which.'],
  0x154: ['UNEXPECTED_STORE_EXCEPTION', 'Memory compression failed, often the drive or memory. Check the drive.'],
};
function tbIncident(i) {
  if (i.kind === 'bugcheck') {
    const code = i.code & 0x10000000 ? i.code & 0x0FFFFFFF : i.code, b = TB_BUGCHECK[code], hex = '0x' + code.toString(16).toUpperCase().padStart(8, '0');
    return { tag: 'Blue screen', cls: 'bad', head: b ? `Stop code ${b[0]}` : `Stop code ${hex}`, text: b ? `${b[1]} (${hex})` : 'Windows stopped itself to prevent damage. Search for the stop code, or run Repair system files.' };
  }
  if (i.kind === 'hardware') return { tag: 'Hardware error', cls: 'bad', head: 'A fatal hardware error', text: 'The processor, memory or a PCIe device reported an error it could not correct. If it repeats, update the BIOS and run Memory Diagnostic.' };
  if (i.held) return { tag: 'Forced off', cls: 'warn', head: 'The power button was held down', text: 'It was switched off by holding the power button, usually because it had frozen.' };
  if (i.sleep) return { tag: 'Shut off', cls: 'warn', head: 'It stopped while going to sleep or waking', text: 'Often a driver failing at sleep. Update the graphics, Wi-Fi and chipset drivers and the BIOS.' };
  return { tag: 'Shut off', cls: 'warn', head: 'It turned off without shutting down', text: 'No error was recorded: the battery ran flat, the power was cut, or it froze and was switched off.' };
}

function tbDiagTab(data) {
  let box = null;
  const wifiKeys = {};
  function crashCard() {
    const c = data.D.crashes;
    const card = (...kids) => h('div', { class: 'card span8 tb-group' }, h('h3', {}, h('span', {}, 'Crashes and unexpected shutdowns', h('span', { class: 'tb-count' }, 'last 90 days'))), ...kids);
    if (!c) return card(loading('Reading the event log…'));
    if (c.error) return card(h('div', { class: 'sub' }, c.error));
    // the timeline: a column per day, taller the more often it stopped that day
    const DAYS = 90, today = new Date(); today.setHours(0, 0, 0, 0);
    const per = Array.from({ length: DAYS }, () => ({ n: 0, bad: false }));
    for (const i of c.incidents) {
      const d = new Date(i.at); d.setHours(0, 0, 0, 0);
      const k = DAYS - 1 - Math.round((today - d) / 86400000);
      if (k >= 0 && k < DAYS) { per[k].n++; per[k].bad = per[k].bad || i.kind !== 'power'; }
    }
    const line = h('div', { class: 'tb-timeline' }, per.map((p, k) => {
      const day = new Date(today.getTime() - (DAYS - 1 - k) * 86400000);
      return h('i', { class: p.n ? (p.bad ? 'bad' : 'warn') : '', style: p.n ? `height:${Math.min(100, 30 + p.n * 14)}%` : null, title: p.n ? `${tbDate(day.toISOString())}: ${tbPlural(p.n, 'stop')}` : null });
    }));
    const axis = h('div', { class: 'tb-tl-axis' }, h('span', {}, tbDate(new Date(today.getTime() - (DAYS - 1) * 86400000).toISOString())), h('span', {}, 'Today'));
    if (!c.incidents.length) return card(line, axis, h('div', { class: 'tb-clean' }, tbIcon('av'), 'No crashes or unexpected shutdowns in 90 days.'));
    // the list, a day at a time. Three or more stops of the same kind in a row are one line: a PC that
    // goes down again and again (a crash loop) reads as that, not as a page of identical entries.
    const days = new Map();
    for (const i of c.incidents) { const k = tbDate(i.at); if (!days.has(k)) days.set(k, []); days.get(k).push(i); }
    const runs = (list) => {
      const out = [];
      for (const i of list) { const e = tbIncident(i), last = out[out.length - 1]; if (last && last.e.head === e.head) last.all.push(i); else out.push({ e, all: [i] }); }
      return out.flatMap((r) => (r.all.length >= 3 ? [r] : r.all.map((i) => ({ e: r.e, all: [i] }))));
    };
    const line1 = ({ e, all }) => {
      const pill = h('span', { class: `pill ${e.cls}` }, e.tag);
      if (all.length === 1) {
        const i = all[0];
        return h('div', { class: 'tb-inc' }, h('time', {}, tbClock(i.at)),
          pill, h('p', {}, h('b', {}, e.head), h('small', {}, e.text)));
      }
      const times = all.map((i) => tbClock(i.at)).reverse();
      return h('div', { class: 'tb-inc' }, h('time', {}, `${times[0]} – ${times[times.length - 1]}`, h('small', {}, `${all.length} times`)),
        pill, h('p', {}, h('b', {}, `${e.head}, ${all.length} times`), h('small', {}, `${e.text} It came back on at ${times.join(', ')}.`)));
    };
    const list = h('div', { class: 'tb-incs' }, [...days].slice(0, 14).map(([day, list]) => h('div', { class: 'tb-inc-day' },
      h('div', { class: 'tb-inc-head' }, h('b', {}, day), h('span', { class: 'dim' }, list.length > 1 ? `${list.length} times` : '')),
      runs(list).map(line1))));
    return card(line, axis, h('div', { class: 'sub tb-why' }, 'Each time is when the PC came back on: Windows writes down what happened as it starts again.'), list);
  }
  function appCard() {
    const c = data.D.crashes;
    const card = (...kids) => h('div', { class: 'card span4 tb-group' }, h('h3', {}, h('span', {}, 'App crashes', h('span', { class: 'tb-count' }, 'last 30 days'))), ...kids);
    if (!c || c.error) return card(c ? h('div', { class: 'sub' }, c.error) : loading());
    if (!c.apps.length) return card(h('div', { class: 'tb-clean' }, tbIcon('av'), 'No app crashed in 30 days.'));
    const what = (a) => {
      const crashed = a.count - a.hangs, parts = [];
      if (crashed) parts.push(`crashed ${tbPlural(crashed, 'time')}`);
      if (a.hangs) parts.push(`stopped responding ${tbPlural(a.hangs, 'time')}`);
      const mod = a.module && !/^unknown$/i.test(a.module) && a.module.toLowerCase() !== a.app.toLowerCase() ? ` · in ${a.module}` : '';
      return `${parts.join(', ')} · last ${tbAgo(a.last)}${mod}`;
    };
    return card(h('div', { class: 'tb-lines' }, c.apps.map((a) => h('div', { class: 'tb-line' },
      h('div', {}, h('b', { title: a.app }, a.app.replace(/\.exe$/i, '')), h('small', {}, what(a))),
      h('span', { class: 'pill warn' }, String(a.count) + (c.appsCapped && a === c.apps[0] ? '+' : ''))))),
      c.appsCapped ? h('div', { class: 'sub tb-why' }, 'Counted from the latest 5,000 reports.') : null);
  }
  function wakeCard() {
    const w = data.D.wake;
    const card = (...kids) => h('div', { class: 'card span6 tb-group' }, h('h3', {}, h('span', {}, 'What wakes this PC')), ...kids);
    if (!w) { data.load('wake'); return card(loading()); }
    if (w.error) return card(h('div', { class: 'sub' }, w.error));
    const FROM = { sleep: 'Woke from sleep', hibernate: 'Woke from hibernation', faststart: 'Started (Fast Startup)' };
    const hist = h('div', { class: 'tb-lines' }, w.history.slice(0, 6).map((e) => h('div', { class: 'tb-line' },
      h('div', {}, h('b', {}, FROM[e.from] || 'Woke'), h('small', {}, `${tbDate(e.at)}, ${tbClock(e.at)} · ${/^unknown$/i.test(e.source) ? 'cause not recorded' : e.source}`)))));
    const dev = h('div', { class: 'tb-lines' }, w.devices.map((d) => {
      const sw = h('button', { class: 'tb-sw' + (d.armed ? ' on' : ''), role: 'switch', disabled: !state.admin, title: state.admin ? null : 'Needs administrator rights', onclick: async () => {
        sw.disabled = true; sw.classList.add('busy');
        if (await tbTry('tune.wakeSet', { name: d.name, on: !d.armed })) d.armed = !d.armed;
        data.touch('wake');
      } });
      sw.setAttribute('aria-checked', String(d.armed)); sw.setAttribute('aria-label', `${d.name} can wake the PC`);
      return h('div', { class: 'tb-line' }, h('div', {}, h('b', {}, d.name)), sw);
    }));
    return card(h('div', { class: 'sub' }, 'The last wake-ups, and the devices allowed to wake the PC from sleep. A mouse bumped in a bag is a common reason a laptop wakes by itself.'),
      w.history.length ? hist : h('div', { class: 'sub' }, 'No wake-ups recorded yet.'),
      h('h4', { class: 'tb-h4' }, 'Allowed to wake it'), w.devices.length ? dev : h('div', { class: 'sub' }, 'No device can wake this PC.'),
      w.timers && w.timers.length ? [h('h4', { class: 'tb-h4' }, 'Scheduled wake-ups'), h('div', { class: 'tb-lines' }, w.timers.map((t) => h('div', { class: 'tb-line' }, h('div', {}, h('b', {}, t.by), h('small', {}, t.at)))))] : null,
      state.admin ? null : h('div', { class: 'sub tb-why' }, 'Changing these needs administrator rights.'));
  }
  function wifiCard() {
    const w = data.D.wifi;
    const card = (...kids) => h('div', { class: 'card span6 tb-group' }, h('h3', {}, h('span', {}, 'Saved Wi-Fi networks', w && w.list ? h('span', { class: 'tb-count' }, String(w.list.length)) : null)), ...kids);
    if (!w) { data.load('wifi'); return card(loading()); }
    if (w.error) return card(h('div', { class: 'sub' }, w.error));
    const rows = w.list.map((name) => {
      const k = wifiKeys[name];
      return h('div', { class: 'tb-line' },
        h('div', {}, h('b', {}, name), k ? h('small', { class: 'tb-key' }, k.key == null ? 'Open network, no password' : k.key) : null),
        h('span', { class: 'row' },
          k && k.key ? h('button', { class: 'btn sm', onclick: () => { navigator.clipboard.writeText(k.key).then(() => toast('Password copied'), () => toast('Could not copy', true)); } }, 'Copy')
            : h('button', { class: 'btn sm', disabled: !state.admin, title: state.admin ? null : 'Needs administrator rights', onclick: async () => {
              const r = await tbTry('tune.wifiKey', { name });
              if (r) { wifiKeys[name] = r; draw(); }
            } }, 'Show password'),
          h('button', { class: 'btn sm danger', disabled: !state.admin, title: state.admin ? null : 'Needs administrator rights', onclick: async () => {
            if (!await ask({ title: `Forget ${name}?`, why: 'Windows stops joining this network by itself, and you need its password to join it again.', risk: 'caution', ok: 'Forget' })) return;
            if (await act('tune.wifiForget', { name, ack: true }, `${name} forgotten`)) data.load('wifi', true);
          } }, 'Forget')));
    });
    return card(h('div', { class: 'sub' }, 'Every network this laptop remembers. Show a password to give it to someone, or forget networks you no longer use.'),
      w.list.length ? h('div', { class: 'tb-lines' }, rows) : h('div', { class: 'sub' }, 'No saved networks.'),
      state.admin ? null : h('div', { class: 'sub tb-why' }, 'Windows shows saved passwords to administrators only.'));
  }
  function draw() {
    if (!box) return;
    box.replaceChildren(h('div', { class: 'grid' }, crashCard(), appCard(), wakeCard(), wifiCard()));
  }
  return { keys: ['crashes', 'wake', 'wifi'], draw, open: (b) => { box = b; draw(); } };
}

// ----------------------------------------------------------------- drivers
function tbDriversTab(data) {
  let box = null, only = 'old', busy = false;
  const STATUS = { inuse: ['In use', 'ok'], old: ['Older version', 'warn'], idle: ['Not in use', ''] };
  async function removeOne(r) {
    if (!state.admin) return tbNeedsAdmin('Removing a driver package');
    if (r.status === 'idle' && !await sure(r, r.name, { title: `Remove ${r.name} ${r.ver}?`, text: 'This is the only version of this driver Windows keeps.', ok: 'Remove' })) return;
    if (r.status === 'old' && !await ask({ title: `Remove ${r.name} ${r.ver}?`, text: 'A newer version of this driver stays installed.', ok: 'Remove' })) return;
    if (await act('tune.driverRemove', { inf: r.inf, ack: true }, `Removed ${r.name} ${r.ver}`)) data.load('drivers', true);
  }
  async function removeOld(list, btn) {
    if (!state.admin) return tbNeedsAdmin('Removing driver packages');
    const size = list.reduce((a, r) => a + r.size, 0);
    if (!await ask({ title: `Remove ${tbPlural(list.length, 'old driver package')}?`, text: `Frees ${fmtBytes(size)}. The newest version of each driver stays installed, and Windows refuses any package a device is still using.`, ok: 'Remove' })) return;
    busy = true; btn.disabled = true;
    let done = 0, failed = 0;
    for (const r of list) {
      btn.replaceChildren(h('span', { class: 'spin' }), `Removing ${done + failed + 1} of ${list.length}…`);
      try { await api('tune.driverRemove', { inf: r.inf, ack: true }); done++; } catch { failed++; }
    }
    busy = false;
    toast(`Removed ${tbPlural(done, 'package')}` + (failed ? `; Windows kept ${failed} that are still in use` : ''), !done);
    data.load('drivers', true);
  }
  const table = makeTable([
    { t: 'Driver', v: (r) => r.name, r: (r) => named(r, r.name, r.name, h('span', { class: 'dim' }, `  ${r.provider}`)), tip: (r) => `${r.name} (${r.inf})` },
    { t: 'Class', v: (r) => r.cls },
    { t: 'Version', v: (r) => r.ver },
    { t: 'Date', v: (r) => r.date },
    { t: 'Size', num: true, v: (r) => r.size, r: (r) => (r.size ? fmtBytes(r.size) : '–') },
    { t: 'Status', v: (r) => r.status, r: (r) => h('span', { class: `pill ${STATUS[r.status][1]}` }, STATUS[r.status][0]) },
    { t: '', r: (r) => (r.status === 'inuse' ? null : h('button', { class: 'btn sm ' + (r.status === 'idle' ? 'warn' : 'danger'), disabled: busy, onclick: () => removeOne(r) }, 'Remove')) },
  ], { sort: 4, dir: -1, text: (r) => `${r.name} ${r.provider} ${r.cls} ${r.inf}`, empty: 'Nothing to show' });
  function draw() {
    if (!box) return;
    const d = data.D.drivers;
    if (!d || (data.busy('drivers') && !d.list)) return box.replaceChildren(loading('Reading the driver store… this takes a few seconds'));
    if (d.error) return box.replaceChildren(h('div', { class: 'empty' }, `Could not read the driver store: ${d.error}`));
    const old = d.list.filter((r) => r.status === 'old');
    const shown = only === 'all' ? d.list : d.list.filter((r) => r.status === only);
    table.set(shown);
    const btn = h('button', { class: 'btn primary', disabled: !old.length || busy, onclick: () => removeOld(old, btn) }, old.length ? `Remove ${tbPlural(old.length, 'old version')} · ${fmtBytes(d.reclaim)}` : 'No old versions');
    box.replaceChildren(
      h('div', { class: 'tb-stats' },
        h('div', {}, h('div', { class: 'big' }, fmtBytes(d.total, 1)), h('div', { class: 'sub' }, `in ${d.list.length} driver packages`)),
        h('div', {}, h('div', { class: 'big' }, d.reclaim ? fmtBytes(d.reclaim, 1) : '0'), h('div', { class: 'sub' }, `in ${tbPlural(d.old, 'old version')}`)),
        h('div', {}, h('div', { class: 'big' }, String(d.list.filter((r) => r.status === 'inuse').length)), h('div', { class: 'sub' }, 'in use by devices')),
        h('div', { class: 'sub tb-stats-note' }, 'Windows keeps every driver it has ever installed, so updating the graphics driver leaves the old one behind. Old versions are safe to remove: the newest of each stays, and Windows refuses to remove anything a device is using.')),
      h('div', { class: 'toolbar' }, btn, seg([['old', 'Old versions'], ['idle', 'Not in use'], ['all', 'All']], only, (v) => { only = v; draw(); }),
        searchBox(table, 'Search drivers…'), h('span', { class: 'grow' }), h('button', { class: 'btn', onclick: () => data.load('drivers', true) }, 'Rescan')),
      d.admin ? null : adminNote('Removing driver packages'),
      riskLegend('a device is using it, so it cannot be removed.', 'nothing uses it now, but it may be for something you plug in now and then.'),
      table.el);
  }
  return { keys: ['drivers'], draw, open: (b) => { box = b; draw(); } };
}

// ----------------------------------------------------------- Windows tools
function tbWindowsTab() {
  // Tools in which one wrong click can stop Windows from starting. They are coloured and ask before they open.
  const ADVANCED = {
    regedit: 'A wrong edit or deletion in the registry can stop apps, or Windows itself, from starting. Change only what you can put back.',
    diskmgmt: 'Deleting or formatting a partition here erases everything on it, and that cannot be undone.',
    msconfig: 'Wrong boot options can keep Windows from starting normally.',
  };
  const open = (id, label, desc) => {
    const why = ADVANCED[id];
    return h('button', { class: 'btn' + (why ? ' warn' : ''), onclick: async () => { if (!why || await ask({ title: `Open ${label}?`, why, risk: 'caution', ok: 'Open' })) act('tools.open', { id }); } },
      label, desc ? h('small', {}, desc) : null);
  };
  const el = h('div', {},
    h('section', { class: 'tb-section' }, h('h2', {}, 'Windows tools'), h('div', { class: 'tiles' },
      open('taskmgr', 'Task Manager', 'Processes & performance'), open('devmgmt', 'Device Manager', 'Drivers & hardware'), open('diskmgmt', 'Disk Management', 'Partitions & volumes'),
      open('resmon', 'Resource Monitor', 'Detailed live usage'), open('reliability', 'Reliability history', 'Crashes & failures timeline'), open('eventvwr', 'Event Viewer', 'System logs'),
      open('msinfo', 'System Information', 'Full hardware report'), open('dxdiag', 'DirectX Diagnostics', 'Graphics & audio'), open('mdsched', 'Memory Diagnostic', 'Test RAM on restart'),
      open('cleanmgr', 'Disk Cleanup', 'Classic cleanup tool'), open('services', 'Services console', 'services.msc'), open('tasksched', 'Task Scheduler', 'Scheduled tasks'),
      open('firewall', 'Firewall rules', 'Advanced security'), open('features', 'Windows features', 'Hyper-V, WSL, .NET 3.5'), open('credman', 'Credential Manager', 'Saved sign-ins'),
      open('envvars', 'Environment variables', 'PATH and friends'), open('sysrestore', 'System Restore', 'Go back to a restore point'), open('sysprops', 'System Properties', 'Protection, remote, performance'),
      open('regedit', 'Registry Editor', 'Advanced'), open('msconfig', 'System Configuration', 'Boot options'), open('control', 'Control Panel', 'Classic settings'))),
    h('section', { class: 'tb-section' }, h('h2', {}, 'Classic settings'), h('div', { class: 'tiles' },
      open('classicsound', 'Sound devices', 'Playback, recording, levels'), open('controllers', 'Game controllers', 'Test and calibrate'), open('powercpl', 'Power options', 'Plans and lid actions'),
      open('mouseprops', 'Mouse properties', 'Pointers and buttons'), open('netconn', 'Network adapters', 'Adapter settings'), open('programs', 'Programs and Features', 'Classic uninstall list'))),
    h('section', { class: 'tb-section' }, h('h2', {}, 'Settings shortcuts'), h('div', { class: 'tiles' },
      open('update', 'Windows Update', ''), open('security', 'Windows Security', ''), open('display', 'Display', ''), open('sound', 'Sound', ''),
      open('bluetooth', 'Bluetooth & devices', ''), open('battery', 'Power & battery', ''), open('storage', 'Storage', ''), open('privacy', 'Privacy', ''))));
  return { keys: [], draw: () => {}, open: (b) => b.replaceChildren(el) };
}
