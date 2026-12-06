'use strict';
/* Connected devices page and the data-usage section of the Network page. */

const DEVICE_TYPES = { HIDClass: 'Input device', Mouse: 'Mouse', Keyboard: 'Keyboard', WPD: 'Phone or media device', USB: 'USB device', USBDevice: 'USB device',
  Bluetooth: 'Bluetooth radio', Camera: 'Camera', DiskDrive: 'Drive', Monitor: 'Display', AudioEndpoint: 'Audio', Net: 'Network adapter', Image: 'Camera' };
const deviceType = (d) => (d.jack ? 'Headphone jack' : /mouse/i.test(d.name) ? 'Mouse' : /keyboard/i.test(d.name) ? 'Keyboard' : /receiver|dongle/i.test(d.name) ? 'Wireless receiver' : DEVICE_TYPES[d.cls] || d.cls || 'Device');

// What a three- or four-finger gesture can do, numbered the way Windows stores them.
const PAD_SWIPES = [[0, 'Nothing'], [1, 'Switch apps and show desktop'], [2, 'Switch desktops and show desktop'], [3, 'Change audio and volume']];
const PAD_TAPS = [[0, 'Nothing'], [1, 'Open search'], [2, 'Open notification centre'], [3, 'Play or pause'], [4, 'Middle mouse button']];
// Keys on the desk model as [row, index]; a setting lights the keys it is about while you point at it.
const KEYS = { prtsc: [0, 14], num: [1, 14], caps: [3, 0], shiftL: [4, 0], shiftR: [4, 11], ctrlL: [5, 0], win: [5, 2], altL: [5, 3], altR: [5, 5], ctrlR: [5, 6] };
const LOCKS = [['CapsLock', 'Caps Lock'], ['NumLock', 'Num Lock'], ['ScrollLock', 'Scroll Lock']];

function devicesPage(root) {
  let sel = 'touchpad', input = null, inputErr = null, found = null, foundErr = null, legion = null, sys = null, items = [], lastLines = 3;
  const locks = {};
  const desk = buildDesk({ onPick: (id) => select(id) });
  const chips = h('div', { class: 'kl-chips dv-chips' });
  const panel = h('div', { class: 'card span12 dv-panel' });
  const lists = h('div', {});
  root.append(
    h('div', { class: 'toolbar' }, h('button', { class: 'btn', onclick: () => { loadInput(); loadLists(); } }, 'Refresh'), h('span', { class: 'grow' }),
      h('button', { class: 'btn', onclick: () => act('tools.open', { id: 'bluetooth' }) }, 'Bluetooth settings'),
      h('button', { class: 'btn', onclick: () => act('tools.open', { id: 'devmgmt' }) }, 'Device Manager')),
    desk.el, chips, h('div', { class: 'grid' }, panel), lists);

  const spotFor = (port) => DESK_SPOTS.find((s) => s.id === (state.settings.portSpots || {})[port]) || null;
  const win = (id, label) => h('button', { class: 'btn sm', onclick: () => act('tools.open', { id }) }, label);
  const kv = (pairs) => h('dl', { class: 'kv' }, pairs.filter(([, v]) => v != null && v !== '').flatMap(([k, v]) => [h('dt', {}, k), h('dd', {}, v)]));
  const head = (color, sub, title, ...right) => h('div', { class: 'dv-head', style: `--pc:${color}` },
    h('div', {}, h('div', { class: 'insp-sub' }, sub), h('h2', { class: 'insp-title' }, title)), h('div', { class: 'row' }, right));
  const group = (title, ...rows) => h('section', { class: 'set-group' }, h('h4', {}, title), rows);

  // ---- one row per setting; each writes straight to Windows and puts itself back if Windows refuses ----
  const send = (what, value) => act('dev.setInput', { what, value });
  // pad: gesture to act out on the model's touchpad. keys: keys to light on its keyboard.
  const hover = (o) => {
    const on = o.pad ? () => desk.demoPad(o.pad) : o.keys ? () => desk.demoKeys(o.keys) : null;
    const off = () => { desk.demoPad(null); desk.demoKeys(null); };
    return on ? { onmouseenter: on, onmouseleave: off, onfocusin: on, onfocusout: off } : {};
  };
  const redraw = (what) => { drawPanel(); const again = what && panel.querySelector(`[data-what="${what}"]`); if (again) again.focus(); };
  const check = (label, obj, key, what, o = {}) => {
    const box = h('input', { type: 'checkbox', checked: !!obj[key], disabled: o.off, 'data-what': what, onchange: async () => {
      const v = box.checked; box.disabled = true;
      if (await send(what, v ? 1 : 0)) { obj[key] = v; if (o.then) o.then(v); } else box.checked = !v;
      box.disabled = !!o.off; if (o.redraw) redraw(what);
    } });
    return h('label', { class: 'chk set-row' + (o.off ? ' off' : ''), ...hover(o) }, box, h('span', { class: 'set-lab' }, label, o.note ? h('small', {}, o.note) : null));
  };
  // to/from convert between the slider's steps and the value Windows stores
  const range = (label, obj, key, what, min, max, fmt, o = {}) => {
    const to = o.to || ((s) => s), from = o.from || ((v) => v);
    const cur = Math.max(min, Math.min(max, from(obj[key])));
    const val = h('span', { class: 'set-val' }, o.lead, fmt(cur)); let t;
    const inp = h('input', { type: 'range', min, max, step: 1, value: cur, disabled: o.off, 'aria-label': label, 'data-what': what, oninput: () => {
      const s = Number(inp.value); val.lastChild.textContent = fmt(s); if (o.live) o.live(to(s));
      clearTimeout(t); t = setTimeout(async () => { if (await send(what, to(s))) { obj[key] = to(s); if (o.then) o.then(to(s)); } }, 250);
    } });
    return h('div', { class: 'set-row' + (o.off ? ' off' : ''), ...hover(o) }, h('span', { class: 'set-lab' }, label), inp, val);
  };
  const choose = (label, obj, key, what, options, o = {}) => {
    const known = options.some(([v]) => v === obj[key]);
    const s = h('select', { disabled: o.off, 'aria-label': label, 'data-what': what, onchange: async () => {
      const v = Number(s.value);
      if (await send(what, v)) obj[key] = v; else s.value = String(obj[key]);
    } }, options.map(([v, text]) => h('option', { value: String(v), selected: v === obj[key] }, text)),
      known ? null : h('option', { value: String(obj[key]), selected: true, disabled: true }, o.other || 'Custom, set in Windows'));
    return h('div', { class: 'set-row' + (o.off ? ' off' : ''), ...hover(o) }, h('span', { class: 'set-lab' }, label), s);
  };
  const either = (label, options, cur, onPick, o = {}) => h('div', { class: 'set-row', ...hover(o) }, h('span', { class: 'set-lab' }, label, o.note ? h('small', {}, o.note) : null), seg(options, cur, onPick));
  // A switch that lives in Lenovo's firmware rather than in Windows.
  const firmware = (label, method, key, o = {}) => {
    const note = (text) => h('span', { class: 'set-lab' }, label, h('small', {}, text));
    if (!state.admin) return h('div', { class: 'set-row' }, note('A Lenovo firmware switch. Needs administrator rights.'), h('button', { class: 'btn sm', onclick: () => act('app.relaunchAdmin') }, 'Restart as admin'));
    if (legion === null) return h('div', { class: 'set-row off' }, note('Reading Lenovo firmware…'));
    if (!legion || legion[key] == null) return null;
    return h('div', { class: 'set-row', ...hover(o) }, note('A Lenovo firmware switch, shown as the raw flag.'),
      seg([[0, 'Off'], [1, 'On']], legion[key], async (v) => { if (!(await act('legion.set', { method, value: v }, `${label} updated`))) return false; legion[key] = v; }));
  };

  // ---- touchpad ---------------------------------------------------------------
  function padPanel() {
    const p = input.pad;
    if (!p.present) return [head('var(--accent)', 'Built in', 'Touchpad', win('touchpad', 'Touchpad settings in Windows')),
      h('div', { class: 'dv-note', style: 'margin-top:0' }, 'Windows did not report a precision touchpad to this app. Reading and changing its settings from here needs Windows 11 version 24H2 or later.')];
    const off = !p.on, active = () => { p.active = p.on && (p.withMouse || !p.mouse); desk.setPad(p); };
    const lock = firmware('Touchpad lock', 'SetTPStatus', 'touchpad');
    return [
      head('var(--accent)', `Built in. A precision touchpad that tracks ${p.contacts || 'several'} fingers`, 'Touchpad',
        h('span', { class: 'pill ' + (!p.on ? '' : p.active ? 'ok' : 'warn') }, !p.on ? 'Off' : p.active ? 'On' : 'Paused while a mouse is connected'), win('touchpad', 'Advanced gestures in Windows')),
      h('div', { class: 'set-groups' },
        group('Touchpad',
          check('Touchpad on', p, 'on', 'padOn', { then: active, redraw: true }),
          check('Leave it on when a mouse is connected', p, 'withMouse', 'padWithMouse', { off, then: active, redraw: true }),
          range('Cursor speed', p, 'speed', 'padSpeed', 1, 10, (s) => `${s} of 10`, { off, to: (s) => s * 2, from: (v) => Math.round(v / 2), pad: 'speed' }),
          choose('Sensitivity', p, 'sens', 'padSens', [[0, 'Most sensitive'], [1, 'High'], [2, 'Medium'], [3, 'Low']], { off, other: 'Lowest' })),
        group('Taps',
          check('Tap with one finger to click', p, 'tap', 'padTap', { off, pad: 'tap' }),
          check('Tap with two fingers to right-click', p, 'twoTap', 'padTwoTap', { off, pad: 'twoTap' }),
          check('Tap twice and drag to select', p, 'tapDrag', 'padTapDrag', { off, pad: 'tapDrag' }),
          check('Press the lower right corner to right-click', p, 'corner', 'padCorner', { off, pad: 'corner' })),
        group('Scroll and zoom',
          check('Drag two fingers to scroll', p, 'pan', 'padPan', { off, pad: 'pan' }),
          choose('Scrolling direction', p, 'reverse', 'padReverse', [[0, 'Down motion scrolls up'], [1, 'Down motion scrolls down']], { off, pad: 'panUp' }),
          check('Pinch to zoom', p, 'zoom', 'padZoom', { off, pad: 'zoom' })),
        group('Three-finger gestures',
          choose('Swipes', p, 'swipe3', 'padSwipe3', PAD_SWIPES, { off, pad: 'swipe3' }),
          choose('Taps', p, 'tap3', 'padTap3', PAD_TAPS, { off, pad: 'tap3' })),
        group('Four-finger gestures',
          choose('Swipes', p, 'swipe4', 'padSwipe4', PAD_SWIPES, { off, pad: 'swipe4' }),
          choose('Taps', p, 'tap4', 'padTap4', PAD_TAPS, { off, pad: 'tap4' })),
        p.canHaptic || p.canForce ? group('Click feel',
          p.canHaptic ? check('Vibrate on click', p, 'haptic', 'padHaptic', { off }) : null,
          p.canHaptic ? range('Vibration strength', p, 'hapticLevel', 'padHapticLevel', 0, 4, (s) => `${s * 25}%`, { off, to: (s) => s * 25, from: (v) => Math.round(v / 25) }) : null,
          p.canForce ? range('Press needed to click', p, 'force', 'padForce', 0, 4, (s) => ['Lightest', 'Light', 'Medium', 'Firm', 'Firmest'][s], { off, to: (s) => s * 25, from: (v) => Math.round(v / 25) }) : null) : null,
        lock ? group('Lock', lock) : null),
    ];
  }
  // TOUCHPAD panel reads p.reverse as a boolean; the select needs the number Windows takes.
  const padNumbers = (p) => { p.reverse = p.reverse ? 1 : 0; return p; };

  // ---- keyboard ---------------------------------------------------------------
  function keysPanel() {
    const k = input.keys, caret = h('i', { class: 'caret' });
    const blink = (ms) => { caret.style.animation = ms < 0 ? 'none' : `caret ${ms * 2}ms linear infinite`; };
    blink(k.blink);
    return [
      head('var(--accent)', 'Built in. These settings also apply to any keyboard you plug in', 'Keyboard',
        LOCKS.map(([id, label]) => h('span', { class: 'pill' + (locks[id] ? ' ok' : ''), 'data-lock': id, title: `Lights up while ${label} is on` }, label))),
      h('div', { class: 'set-groups' },
        group('Typing',
          range('Key repeat speed', k, 'repeat', 'repeat', 0, 31, (s) => `${Math.round(2.5 + s * 27.5 / 31)} a second`),
          range('Wait before a held key repeats', k, 'delay', 'delay', 0, 3, (s) => ['250 ms', '500 ms', '750 ms', '1 second'][s]),
          h('div', { class: 'set-row' }, h('input', { type: 'text', class: 'set-try', placeholder: 'Hold a key down here to try the two above', 'aria-label': 'Try the repeat settings' })),
          range('Text cursor blink', k, 'blink', 'blink', 0, 11, (s) => (s ? `${1300 - s * 100} ms` : 'Steady'),
            { to: (s) => (s ? 1300 - s * 100 : -1), from: (v) => (v < 0 ? 0 : Math.round((1300 - v) / 100)), live: blink, lead: caret })),
        group('Keys',
          check('Print Screen opens the Snipping Tool', k, 'prtsc', 'prtsc', { keys: [KEYS.prtsc], note: 'Windows may want a restart before this changes' }),
          check('Underline the shortcut letters in menus', k, 'cues', 'cues', { keys: [KEYS.altL, KEYS.altR] }),
          check('Num Lock on when I sign in', k, 'numlock', 'numlock', { keys: [KEYS.num] }),
          firmware('Windows key lock', 'SetWinKeyStatus', 'winKey', { keys: [KEYS.win] })),
        group('Accessibility',
          check('Sticky keys', k, 'sticky', 'sticky', { keys: [KEYS.shiftL, KEYS.shiftR, KEYS.ctrlL, KEYS.ctrlR, KEYS.altL, KEYS.altR, KEYS.win], note: 'Press Shift, Ctrl, Alt or Win one at a time instead of holding them' }),
          check('Pressing Shift five times turns Sticky keys on', k, 'stickyKey', 'stickyKey', { keys: [KEYS.shiftL, KEYS.shiftR] }),
          check('Filter keys', k, 'filter', 'filter', { note: 'Ignore brief or repeated key presses' }),
          check('Holding right Shift for 8 seconds turns Filter keys on', k, 'filterKey', 'filterKey', { keys: [KEYS.shiftR] }),
          check('Toggle keys', k, 'toggle', 'toggle', { keys: [KEYS.caps, KEYS.num], note: 'Beep when Caps, Num or Scroll Lock changes' }),
          check('Holding Num Lock for 5 seconds turns Toggle keys on', k, 'toggleKey', 'toggleKey', { keys: [KEYS.num] })),
        group('Layouts',
          h('ul', { class: 'set-list' }, k.layouts.length ? k.layouts.map((l) => h('li', {}, l.lang || l.layout, l.layout ? h('span', { class: 'dim' }, `  ${l.layout} layout`) : null)) : h('li', { class: 'dim' }, 'Windows did not list any')),
          h('div', { class: 'dv-more', style: 'margin-top:0' }, win('language', 'Languages and layouts'), win('typing', 'Autocorrect and suggestions')))),
      h('div', { class: 'dv-more' }, h('button', { class: 'btn sm', onclick: () => go('lighting') }, 'Keyboard lighting'), win('osk', 'On-screen keyboard'), win('kbaccess', 'More accessibility options in Windows')),
    ];
  }

  // ---- mouse and pointer ------------------------------------------------------
  function mouseGroups() {
    const m = input.mouse, page = m.lines < 0;
    return [h('div', { class: 'set-groups' },
      group('Pointer',
        range('Pointer speed', m, 'speed', 'speed', 1, 20, (s) => `${s} of 20`),
        check('Enhance pointer precision', m, 'accel', 'accel', { note: 'Acceleration: a quick flick travels further than a slow one' }),
        either('Main button', [[0, 'Left'], [1, 'Right']], m.swap ? 1 : 0, async (v) => { if (!(await send('swap', v))) return false; m.swap = !!v; }),
        check('Hide the pointer while I type', m, 'vanish', 'vanish'),
        check('Show where the pointer is when I press Ctrl', m, 'sonar', 'sonar', { keys: [KEYS.ctrlL, KEYS.ctrlR] }),
        check('Jump to the default button in dialogs', m, 'snap', 'snap'),
        range('Pointer trail', m, 'trails', 'trails', 0, 6, (s) => (s ? `Length ${s}` : 'Off'), { to: (s) => (s ? s + 1 : 0), from: (v) => (v > 1 ? v - 1 : 0) })),
      group('Wheel',
        either('One notch scrolls', [[0, 'A few lines'], [1, 'A whole screen']], page ? 1 : 0, async (v) => { const lines = v ? -1 : lastLines; if (!(await send('lines', lines))) return false; m.lines = lines; redraw(); }),
        range('Lines per notch', m, 'lines', 'lines', 1, Math.max(20, m.lines), (s) => `${s} line${s === 1 ? '' : 's'}`, { off: page, then: (v) => { lastLines = v; } }),
        range('Tilting the wheel moves', m, 'chars', 'chars', 1, Math.max(20, m.chars), (s) => `${s} character${s === 1 ? '' : 's'}`),
        check('Scroll the window under the pointer, even if it is not the active one', m, 'hover', 'hover')),
      group('Clicks',
        range('Double-click speed', m, 'dbl', 'dbl', 0, 14, (s) => `${900 - s * 50} ms`, { to: (s) => 900 - s * 50, from: (v) => Math.round((900 - v) / 50) }),
        check('ClickLock', m, 'clickLock', 'clickLock', { note: 'Hold a button for a moment and it stays down, so you can drag without holding' }))),
      h('div', { class: 'dv-more' }, win('mouse', 'Scrolling direction in Windows'), win('pointer', 'Pointer size and colour'), win('mouseprops', 'Pointer schemes')),
      h('div', { class: 'dv-note' }, 'A mouse keeps its DPI inside itself and only tells its maker’s own software, so it cannot be read or changed here. Use the DPI button on the mouse or the maker’s software; pointer speed is the Windows-side equivalent.')];
  }
  const settingsFor = (make) => (inputErr ? [h('div', { class: 'dv-note' }, `Could not read the settings from Windows: ${inputErr}`)] : !input ? [loading('Reading settings from Windows…')] : make());

  // ---- a plugged-in, paired or built-in device --------------------------------
  function devicePanel(it) {
    const d = it.data, type = DESK_KINDS[it.kind].type;
    const extra = it.kind === 'mouse' ? settingsFor(mouseGroups)
      : it.kind === 'keyboard' ? [h('div', { class: 'dv-more', style: 'margin-top:0' }, h('span', { class: 'dim' }, 'Typing settings are shared by every keyboard.'), h('button', { class: 'btn sm', onclick: () => select('keyboard') }, 'Keyboard settings'))] : [];
    if (it.conn === 'bt') return [
      head('var(--c-bt)', it.live ? 'Bluetooth, connected' : 'Bluetooth, paired but not connected', it.name, win('bluetooth', 'Bluetooth settings')),
      kv([['Type', type], ['Address', d.mac]]),
      it.live ? null : h('div', { class: 'dv-note', style: 'margin:0 0 16px' }, 'It is remembered but not in use right now. Connecting it and removing the pairing both happen in Windows’ Bluetooth settings.'),
      ...extra];
    if (it.conn === 'display') return [head('var(--text)', 'External display', it.name, win('display', 'Display settings')), kv([['Type', type]])];
    if (it.conn === 'jack') return [
      head('var(--c-jack)', 'Plugged into the headphone jack', it.name, win('sound', 'Sound settings')),
      kv([...d.outs.map((j) => ['Output', j.name]), ...d.mics.map((j) => ['Microphone', j.name])]),
      h('div', { class: 'dv-note', style: 'margin:0 0 16px' }, 'The jack is analog, so Windows only knows that something is plugged in, not its make or model.')];
    const spot = spotFor(d.port), named = (state.settings.portNames || {})[d.port];
    return [
      head('var(--c-usb)', spot ? `Plugged into ${spot.long}` : 'Plugged in over USB', it.name, h('span', { class: 'pill ' + (d.ok ? 'ok' : 'bad') }, d.ok ? 'Working' : 'Problem'), win('usb', 'USB settings')),
      kv([['Type', type], ['Windows calls it', d.port ? `Port ${d.port}${named ? `, which you named ${named}` : ''}` : null], ['Maker', /^\(/.test(d.maker) ? `ID ${d.vid}:${d.pid}` : d.maker],
        ['Status', d.ok ? null : 'Windows reports a problem with it. Device Manager has the details.']]),
      d.port ? h('section', { class: 'set-group', style: 'margin-bottom:18px' }, h('h4', {}, 'Which port is it in?'),
        h('div', { class: 'kl-chips' }, DESK_SPOTS.map((s) => h('button', { class: 'kchip' + (spot === s ? ' on' : ''), 'aria-pressed': String(spot === s),
          onmouseenter: () => desk.hotSpot(s.id), onmouseleave: () => desk.hotSpot(null), onfocus: () => desk.hotSpot(s.id), onblur: () => desk.hotSpot(null),
          onclick: () => setSpot(d.port, spot === s ? null : s.id) }, s.label))),
        h('div', { class: 'dv-note', style: 'margin-top:8px' }, spot ? `Anything plugged into Windows port ${d.port} from now on is drawn at ${spot.long}. Pick it again to clear it.`
          : `Windows only knows this as port ${d.port}, not where that is on the case. Point at a choice to see the port light up on the desk, then pick the one this is plugged into. It is remembered for that port.`)) : null,
      ...extra];
  }
  function builtInPanel(kind) {
    const others = found ? found.other : [], names = (cls) => others.filter((o) => cls.includes(o.cls) && !o.ext && !o.jack).map((o) => o.name);
    const waiting = found ? null : h('div', { class: 'dv-note', style: 'margin-top:0' }, foundErr ? `Could not list devices: ${foundErr}` : 'Still looking for devices…');
    if (kind === 'camera') return [head('var(--accent)', 'Built in', names(['Camera', 'Image'])[0] || 'Camera', win('camera', 'Camera settings')), waiting,
      h('div', { class: 'dv-note', style: 'margin-top:0' }, 'The small switch on the right side of the case cuts the camera off; apps then see no camera at all.')];
    if (kind === 'audio') return [head('var(--accent)', 'Built in', 'Speakers and microphone', win('sound', 'Sound settings')), waiting,
      found ? kv(names(['AudioEndpoint']).map((n) => [/mic/i.test(n) ? 'Input' : 'Output', n])) : null];
    if (sys === null) { sys = false; api('sys.info').then((d) => { sys = d; }, () => { sys = {}; }).then(() => { if (sel === 'display') drawPanel(); }); }
    const g = sys && (sys.gpus || []).find((x) => x.w);
    return [head('var(--accent)', 'Built in', names(['Monitor'])[0] || 'Display', win('display', 'Display settings')), waiting,
      kv([['Resolution', g ? `${g.w} × ${g.h}` : sys === false ? 'Reading…' : null], ['Refresh rate', g ? `${g.hz} Hz` : null], ['Driven by', g ? g.name : null]])];
  }

  // ---- what is picked -----------------------------------------------------------
  function drawPanel() {
    let it = items.find((x) => x.id === sel);
    if (!it && sel.includes(':')) { sel = 'touchpad'; desk.select(sel); drawChips(); }   // the device it showed has gone
    const kids = it ? devicePanel(it)
      : sel === 'display' || sel === 'camera' || sel === 'audio' ? builtInPanel(sel)
        : sel === 'pointer' ? [head('var(--accent)', 'Applies to every mouse and to the touchpad pointer', 'Mouse and pointer'), ...settingsFor(mouseGroups)]
          : sel === 'keyboard' ? (input ? keysPanel() : [head('var(--accent)', 'Built in', 'Keyboard'), ...settingsFor(() => [])])
            : (input ? padPanel() : [head('var(--accent)', 'Built in', 'Touchpad'), ...settingsFor(() => [])]);
    panel.replaceChildren(...kids.flat());
  }
  // Redraw unless the user is in the middle of changing something in the panel.
  const softDraw = () => { if (!panel.contains(document.activeElement)) drawPanel(); };
  function drawChips() {
    const chip = (id, label, dot) => h('button', { class: 'kchip' + (id === sel ? ' on' : ''), 'aria-pressed': String(id === sel), onclick: () => select(id) }, dot ? h('i', { class: 'dot ' + dot }) : null, label);
    chips.replaceChildren(h('span', { class: 'sub', style: 'margin:0 4px 0 0' }, 'Show'), chip('touchpad', 'Touchpad'), chip('keyboard', 'Keyboard'),
      items.some((x) => x.kind === 'mouse') ? null : chip('pointer', 'Mouse and pointer'),
      ...items.map((it) => chip(it.id, it.name, it.conn + (it.live === false ? ' idle' : ''))),
      chip('display', 'Display'), chip('camera', 'Camera'), chip('audio', 'Speakers and microphone'));
  }
  function select(id) {
    sel = id; desk.select(id); desk.demoPad(null); desk.demoKeys(null); drawChips(); drawPanel();
  }
  async function setSpot(port, id) {
    const next = { ...(state.settings.portSpots || {}) };
    if (id) next[port] = id; else delete next[port];
    try { state.settings = await api('app.saveSettings', { portSpots: next }); } catch (e) { return toast(e.message, true); }
    items = buildItems(); desk.hotSpot(null); desk.set(items, state.settings.portSpots); drawPanel(); drawLists();
  }

  // Caps, Num and Scroll Lock as they are right now, read off whatever key or pointer event comes by.
  const onLock = (e) => {
    if (!panel.isConnected) return ['keydown', 'keyup', 'pointermove'].forEach((t) => window.removeEventListener(t, onLock));
    if (!e.getModifierState || LOCKS.every(([id]) => locks[id] === e.getModifierState(id))) return;
    for (const [id] of LOCKS) locks[id] = e.getModifierState(id);
    panel.querySelectorAll('[data-lock]').forEach((el) => el.classList.toggle('ok', !!locks[el.dataset.lock]));
  };
  ['keydown', 'keyup', 'pointermove'].forEach((t) => window.addEventListener(t, onLock));

  // ---- device lists -------------------------------------------------------------
  function buildItems() {
    const out = [];
    for (const u of found.usb.filter((x) => !x.builtIn)) {
      const kind = deskKind(u, 'usb'), spot = spotFor(u.port);
      out.push({ id: 'usb:' + u.id, conn: 'usb', kind, name: u.name, port: u.port, ok: u.ok, data: u,
        wireless: /wireless|2\.4 ?g/i.test(u.name) && !DESK_KINDS[kind].plug,   // a wireless mouse or keyboard shows up as its receiver
        tip: `${u.name}. ${DESK_KINDS[kind].type}, ${spot ? spot.label : u.port ? `USB port ${u.port}` : 'USB'}${u.ok ? '' : ', has a problem'}` });
    }
    for (const b of found.bt) {
      const kind = deskKind(b, 'bt');
      out.push({ id: 'bt:' + b.mac, conn: 'bt', kind, name: b.name, live: !!b.connected, data: b, tip: `${b.name}. ${DESK_KINDS[kind].type}, Bluetooth, ${b.connected ? 'connected' : 'paired but not connected'}` });
    }
    // Whatever is in the headphone jack, named by what the driver says the output is.
    const jack = found.jack || [], outs = jack.filter((j) => j.out), mics = jack.filter((j) => !j.out);
    if (jack.length) {
      const ff = outs.length ? outs[0].ff : 4;   // form factor: 1 speakers, 2 line level, 3 headphones, 4 microphone, 5 headset
      const [name, kind] = ff === 5 ? ['Wired headset', 'headset'] : ff === 1 ? ['Wired speakers', 'speaker'] : ff === 2 ? ['Line out', 'audio'] : ff === 4 ? ['Wired microphone', 'audio'] : ['Wired headphones', 'headset'];
      out.push({ id: 'jack', conn: 'jack', kind, name, data: { outs, mics }, tip: `${name}. Headphone jack` });
    }
    found.other.filter((o) => o.cls === 'Monitor' && o.ext).forEach((o, i) => out.push({ id: 'mon:' + i, conn: 'display', kind: 'monitor', name: o.name, data: o, tip: `${o.name}. External display` }));
    return out;
  }
  const portCell = (d) => {
    if (!d.port) return h('span', { class: 'dim' }, '–');
    const names = state.settings.portNames || {};
    const cell = h('span', { class: 'row', style: 'flex-wrap:nowrap' });
    const fallback = () => { const s = spotFor(d.port); return s ? s.label : `Port ${d.port}`; };
    const show = () => cell.replaceChildren(h('span', {}, names[d.port] || fallback()), h('button', { class: 'btn sm', onclick: edit }, names[d.port] ? 'Rename' : 'Name this port'));
    const save = async (v) => {
      const next = { ...(state.settings.portNames || {}) }; v = v.trim().slice(0, 40);
      if (v) next[d.port] = v; else delete next[d.port];
      try { state.settings = await api('app.saveSettings', { portNames: next }); names[d.port] = v; if (!v) delete names[d.port]; } catch (e) { toast(e.message, true); }
      show();
    };
    function edit() {
      const inp = h('input', { type: 'text', value: names[d.port] || '', placeholder: 'e.g. Left USB-C', style: 'width:150px;padding:3px 8px',
        onkeydown: (e) => { if (e.key === 'Enter') save(inp.value); if (e.key === 'Escape') show(); } });
      cell.replaceChildren(inp, h('button', { class: 'btn sm', onclick: () => save(inp.value) }, 'Save')); inp.focus();
    }
    show();
    return cell;
  };
  function drawLists() {
    if (!found) return lists.replaceChildren(foundErr ? h('div', { class: 'empty' }, `Could not list devices: ${foundErr}`) : loading('Looking for connected devices… this takes about ten seconds'));
    const d = found, plugged = d.usb.filter((u) => !u.builtIn), builtIn = d.usb.filter((u) => u.builtIn);
    const usbT = makeTable([
      { t: 'Device', v: (r) => r.name }, { t: 'Type', v: (r) => deviceType(r) }, { t: 'Port', v: (r) => r.port || '', r: portCell },
      { t: 'Maker', v: (r) => r.maker, r: (r) => h('span', { class: 'dim' }, /^\(/.test(r.maker) ? `ID ${r.vid}:${r.pid}` : r.maker) },
      { t: 'Status', v: (r) => (r.ok ? 1 : 0), r: (r) => h('span', { class: 'pill ' + (r.ok ? 'ok' : 'bad') }, r.ok ? 'Working' : 'Problem') },
    ], { empty: 'Nothing is plugged into the USB ports' });
    usbT.set(plugged);
    const btT = makeTable([
      { t: 'Device', v: (r) => r.name }, { t: 'Status', v: (r) => (r.connected ? 0 : 1), r: (r) => h('span', { class: 'pill ' + (r.connected ? 'ok' : '') }, r.connected ? 'Connected' : 'Paired, not connected') },
      { t: 'Address', v: (r) => r.mac, r: (r) => h('span', { class: 'dim' }, r.mac) },
    ], { sort: 1, empty: 'No Bluetooth devices are paired' });
    btT.set(d.bt);
    const inT = makeTable([{ t: 'Device', v: (r) => r.name }, { t: 'Type', v: (r) => deviceType(r) }], { sort: 1, empty: 'Nothing found' });
    inT.set([...builtIn, ...d.other]);
    const connected = d.bt.filter((b) => b.connected).length;
    lists.replaceChildren(
      h('h2', {}, `Plugged in (${plugged.length})`),
      h('div', { class: 'sub', style: 'margin:-4px 0 10px' }, 'Windows numbers the USB ports but does not know where they sit on the case. Pick a device on the desk and say which port it is in, or give the port a name of your own here.'), usbT.el,
      h('h2', {}, `Bluetooth (${connected} connected, ${d.bt.length} paired)`), btT.el,
      h('h2', {}, 'Built in, displays and audio'), inT.el);
  }

  async function loadInput() {
    try { input = await api('dev.input'); padNumbers(input.pad); inputErr = null; if (input.mouse.lines > 0) lastLines = input.mouse.lines; desk.setPad(input.pad); }
    catch (e) { inputErr = e.message; }
    drawPanel();
  }
  async function loadLists() {
    desk.busy('Looking for connected devices, about ten seconds');
    try { found = await api('dev.list'); foundErr = null; items = buildItems(); desk.set(items, state.settings.portSpots); }
    catch (e) { foundErr = e.message; }
    desk.busy(''); drawChips(); drawLists(); softDraw();
  }
  desk.select(sel); drawChips(); drawPanel(); drawLists();
  loadInput(); loadLists();
  if (state.admin) api('legion.status').then((l) => { legion = l; softDraw(); }, () => { legion = false; softDraw(); });
}

// ---- data usage (used by the Network page) ----
function usageSection() {
  const body = h('div', { class: 'card span12' }, h('h3', {}, 'Data usage'), loading('Reading usage history from Windows…'));
  const tot = (list) => list.reduce((a, d) => ({ rx: a.rx + d.rx, tx: a.tx + d.tx }), { rx: 0, tx: 0 });
  const figure = (label, t) => h('div', {}, h('div', { class: 'sub', style: 'margin:0' }, label), h('div', { class: 'big', style: 'font-size:26px' }, fmtBytes(t.rx + t.tx)),
    h('div', { class: 'sub' }, `${fmtBytes(t.rx)} down, ${fmtBytes(t.tx)} up`));
  api('net.usage', { days: 30 }).then((u) => {
    const days = u.days, max = Math.max(1, ...days.map((d) => d.rx + d.tx));
    const nice = (s) => new Date(s + 'T00:00:00').toLocaleDateString(undefined, { day: 'numeric', month: 'short' });
    const bars = h('div', { class: 'usage-bars' }, days.map((d) => h('div', { title: `${nice(d.date)}: ${fmtBytes(d.rx)} down, ${fmtBytes(d.tx)} up` },
      h('i', { class: 'up', style: `height:${(d.tx / max) * 100}%` }), h('i', { class: 'down', style: `height:${(d.rx / max) * 100}%` }))));
    const netT = makeTable([
      { t: 'Network', v: (r) => r.name }, { t: 'Downloaded', num: true, v: (r) => r.rx, r: (r) => fmtBytes(r.rx) }, { t: 'Uploaded', num: true, v: (r) => r.tx, r: (r) => fmtBytes(r.tx) },
      { t: 'Total', num: true, v: (r) => r.rx + r.tx, r: (r) => fmtBytes(r.rx + r.tx) },
    ], { sort: 3, dir: -1, empty: 'No usage recorded' });
    netT.set(u.nets); netT.el.style.maxHeight = '220px';
    body.replaceChildren(
      h('h3', {}, 'Data usage', h('button', { class: 'btn sm', onclick: () => act('tools.open', { id: 'datausage' }) }, 'Per-app usage in Windows')),
      h('div', { class: 'usage-figs' }, figure('Today', tot(days.slice(-1))), figure('Last 7 days', tot(days.slice(-7))), figure('Last 30 days', tot(days))),
      bars, h('div', { class: 'row between sub', style: 'margin-bottom:14px' }, h('span', {}, nice(days[0].date)),
        h('span', {}, h('i', { class: 'key down' }), 'Downloaded  ', h('i', { class: 'key up' }), 'Uploaded'), h('span', {}, 'Today')),
      netT.el);
  }, (e) => body.replaceChildren(h('h3', {}, 'Data usage'), h('div', { class: 'sub' }, `Usage history is not available: ${e.message}`)));
  return h('div', { class: 'grid', style: 'margin-top:12px' }, body);
}
