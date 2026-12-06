'use strict';
/* The power deck: Power & performance as a bench of things you move.
   Energy runs along the left: the charger, its lead into the laptop, and the
   battery pulled out beside it. The sliders stand on the right: thermal mode
   between the two fans it drives, then the Windows power mode and the screen
   brightness. The session keys run along the front; the three that close your
   apps each sit under a guard in their own colour, which you lift before holding
   the key down.
   The laptop answers: its power light takes the colour of the mode, its screen
   follows the brightness, and it acts out a session key while you point at it.
   Drag the background to look around; point at a part to read about it. */

// Plate size, and where the back-left corner of the laptop (460 x 300, drawn at 70%) sits on it.
const DECK = { W: 980, H: 470, LX: 250, LY: 70 };
const THERMAL_STOPS = [[1, 'Quiet'], [2, 'Balanced'], [3, 'Performance']];
const WIN_STOPS = [['efficiency', 'Efficiency'], ['balanced', 'Balanced'], ['performance', 'Performance']];
const THERMAL_SAYS = {
  1: 'Fans stay low and the processor is held back. The coolest and quietest setting.',
  2: 'Fans and speed follow what you are doing. The everyday setting.',
  3: 'Full speed, with the fans running fast. Works best plugged in.',
  224: 'Every limit lifted. It is set from Lenovo software, not from here.',
  255: 'Your own fan and power limits, set from Lenovo software.',
};
const WIN_SAYS = {
  efficiency: 'Holds back speed and background work to save energy. Longest battery life.',
  balanced: 'Windows weighs speed against energy use by itself.',
  performance: 'Favours speed over energy use. Shorter battery life.',
};
const LIGHT_NAMES = { '#3aa0ff': 'Blue', '#ffffff': 'White', '#ff3b3b': 'Red', '#c04dff': 'Purple' };

// closes: Windows closes every open app, so the key sits under a guard. The backend (src/guard.js) asks for the same confirmation.
// tint: the colour of that key, its guard and its ring, so the three are told apart at a glance. cover: that colour in words.
const SESSION_KEYS = [
  { id: 'lock', label: 'Lock', icon: '<rect x="5" y="11" width="14" height="9" rx="2"/><path d="M8 11V8a4 4 0 0 1 8 0v3"/>',
    what: 'Shows the sign-in screen. Everything keeps running behind it.', apps: 'Stay open and keep working', uses: 'The same as now', back: 'As soon as you sign in' },
  { id: 'screenoff', label: 'Screen off', icon: '<rect x="3" y="5" width="18" height="12" rx="2"/><path d="M9 21h6M5 3l14 16"/>',
    what: 'Turns the display off. Move the mouse or press a key to bring it back.', apps: 'Stay open and keep working', uses: 'A little less', back: 'Straight away' },
  { id: 'sleep', label: 'Sleep', icon: '<path d="M20 14.5A8.5 8.5 0 1 1 9.5 4 6.6 6.6 0 0 0 20 14.5z"/>',
    what: 'Pauses the laptop and keeps your work in memory.', apps: 'Stay open, paused', uses: 'A trickle from the battery', back: 'In a second or two' },
  { id: 'hibernate', label: 'Hibernate', icon: '<path d="M12 3v8M8.5 7.5 12 11l3.5-3.5"/><rect x="4" y="15" width="16" height="5.5" rx="1.5"/><path d="M7.5 17.8h.01"/>',
    what: 'Saves your work to the drive, then powers off completely.', apps: 'Stay open, saved to the drive', uses: 'None', back: 'About as long as starting up' },
  { id: 'signout', label: 'Sign out', closes: true, tint: '#b08cff', cover: 'violet', doing: 'Signing out…', icon: '<path d="M10 4H6a1 1 0 0 0-1 1v14a1 1 0 0 0 1 1h4"/><path d="M14.5 8l4 4-4 4M18.5 12H9.5"/>',
    what: 'Closes your apps and goes back to the sign-in screen. The laptop stays on.', back: 'When you sign in again' },
  { id: 'restart', label: 'Restart', closes: true, tint: '#ff8b3d', cover: 'orange', doing: 'Restarting…', icon: '<path d="M20 12a8 8 0 1 1-2.6-5.9"/><path d="M20 3.5v5h-5"/>',
    what: 'Closes everything, then starts Windows again.', back: 'In about a minute' },
  { id: 'shutdown', label: 'Shut down', closes: true, tint: '#ff4d6a', cover: 'red', doing: 'Shutting down…', icon: '<path d="M12 3v9"/><path d="M6.3 7a8 8 0 1 0 11.4 0"/>',
    what: 'Closes everything and powers off.', back: 'When you press the power button' },
];
const CLOSES_APPS = 'Every open app is closed. Anything you have not saved is lost.';
// What the laptop's screen shows while it acts out a key: [drawing, word]. The other keys turn the screen off.
const SESSION_SCREEN = {
  lock: ['<rect x="5" y="11" width="14" height="9" rx="2"/><path d="M8 11V8a4 4 0 0 1 8 0v3"/>', 'Locked'],
  signout: ['<circle cx="12" cy="8.5" r="4"/><path d="M4.5 20c1.4-3.8 4.2-5.6 7.5-5.6s6.1 1.8 7.5 5.6"/>', 'Signed out'],
  restart: ['<path d="M21 12a9 9 0 1 1-9-9"/>', 'Restarting'],
};
const HOLD_MS = 1100;   // how long a guarded key is held before it acts

function buildPowerDeck() {
  const HINT = 'Drag a slider, press a key, or drag the background to look around.';
  const D = { power: null, overlay: null, slow: null, legion: null, health: null };
  const fresh = { thermal: 0, win: 0, bright: 0 };   // until then, a reading that was already under way must not undo a change just made
  const parts = {};
  let active = null, drag = null;
  let peek = null;   // a slider stop being pointed at or dragged over: { part, value, live }
  const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
  const watts = (mw) => `${(mw / 1000).toFixed(mw >= 10000 ? 0 : 1)} W`;
  const winName = (w) => (WIN_STOPS.find(([v]) => v === w) || [0, w])[1];

  // a part answers to the pointer and to the keyboard
  const hot = (el, id, focusable) => {
    el.dataset.part = id; parts[id] = el;
    if (focusable) el.tabIndex = 0;
    el.addEventListener('mouseover', (e) => { if (e.target.closest('[data-part]') === el) pick(id); });
    el.addEventListener('focusin', () => pick(id));
    return el;
  };
  // a box: the top face carries the detail, four walls hang down from it (styles: .nbox in styles.css)
  const box = (cls, t, ...top) => h('div', { class: `nbox ${cls}`, style: `--t:${t}px` }, h('i', { class: 'nb-base' }),
    h('i', { class: 'nb-side f' }), h('i', { class: 'nb-side b' }), h('i', { class: 'nb-side l' }), h('i', { class: 'nb-side r' }), h('div', { class: 'nb-top' }, top));
  const tag = (cls, name) => { const small = h('small', {}, ''); return { el: h('span', { class: 'nw-tag ' + cls }, name, small), small }; };
  const note = () => h('small', {}, '');

  // ---- a slider ---------------------------------------------------------------
  // With stops ([value, name] each) the cap clicks into places and onSet(value) answers whether the change took.
  // Without, it is continuous and onSet(0..1, released) is told as it moves. It starts locked, until there is a reading.
  function fader(o) {
    const stops = o.stops || [], n = stops.length;
    let t = 0.5, at = -1, locked = true, grab = null, busy = false;
    const ends = [h('i', { class: 'pf-end' }), h('i', { class: 'pf-end b' })];
    const legs = stops.map(([value, text], i) => h('span', { class: 'pf-leg' + (i === 0 ? ' s' : i === n - 1 ? ' e' : ''), style: `left:${(i / (n - 1)) * 100}%`,
      onclick: () => (locked ? o.onLocked && o.onLocked() : commit(i)),
      onmouseenter: () => { if (!locked && !grab) o.onPeek(value, false); }, onmouseleave: () => { if (!grab && !busy) o.onPeek(null); } }, text));
    const cap = h('div', { class: 'pf-cap' }, [3, 6, 9].map((z) => h('i', { class: 'sl', style: `transform:translateZ(${z}px)` })), h('i', { class: 'sl top', style: 'transform:translateZ(12px)' }));
    const el = h('div', { class: 'pd-fader locked', tabIndex: 0, role: 'slider', ariaLabel: o.label }, ends, h('i', { class: 'pf-slot' }), h('i', { class: 'pf-fill' }),
      stops.map((s, i) => h('i', { class: 'pf-dot', style: `left:${(i / (n - 1)) * 100}%` })), cap, legs);

    const show = (v) => { t = clamp(v, 0, 1); el.style.setProperty('--t', t.toFixed(4)); if (!n) el.setAttribute('aria-valuetext', `${Math.round(t * 100)}%`); };
    const mark = (i) => {
      at = i; legs.forEach((l, j) => l.classList.toggle('at', j === i));
      if (i >= 0) { show(i / (n - 1)); el.setAttribute('aria-valuetext', stops[i][1]); }
    };
    const near = () => Math.round(t * (n - 1));
    // How far along the slot the pointer is, 0 to 1, measured on screen between the slot's two ends, so it holds at any viewing angle.
    const along = (e) => {
      const a = ends[0].getBoundingClientRect(), b = ends[1].getBoundingClientRect(), vx = b.left - a.left, vy = b.top - a.top;
      return ((e.clientX - a.left) * vx + (e.clientY - a.top) * vy) / (vx * vx + vy * vy || 1);
    };
    async function commit(i) {
      if (busy) return;
      const was = at, wasT = t;
      mark(i);
      if (i === was) return;
      busy = true;
      const ok = await o.onSet(stops[i][0]);
      busy = false;
      if (!ok) { mark(was); if (was < 0) show(wasT); }
    }
    const feel = () => (n ? o.onPeek(stops[near()][0], true) : o.onSet(t, false));
    el.addEventListener('pointerdown', (e) => {
      if (e.button !== 0) return;
      e.stopPropagation();   // the deck does not turn while a slider is held
      if (locked || busy || e.target.closest('.pf-leg')) return;
      el.setPointerCapture(e.pointerId); el.classList.add('held');
      const p = along(e), onCap = !!e.target.closest('.pf-cap');
      grab = { off: onCap ? p - t : 0 };
      if (!onCap) show(p);
      feel();
    });
    el.addEventListener('pointermove', (e) => { if (grab) { show(along(e) - grab.off); feel(); } });
    const drop = () => {
      if (!grab) return;
      grab = null; el.classList.remove('held');
      if (n) commit(near()).then(() => o.onPeek(null)); else o.onSet(t, true);
    };
    el.addEventListener('pointerup', drop); el.addEventListener('pointercancel', drop);
    el.addEventListener('click', (e) => { if (locked && o.onLocked && !e.target.closest('.pf-leg')) o.onLocked(); });
    el.addEventListener('keydown', (e) => {
      const d = { ArrowRight: 1, ArrowUp: 1, ArrowLeft: -1, ArrowDown: -1 }[e.key];
      if (!d && e.key !== 'Home' && e.key !== 'End') return;
      e.preventDefault();
      if (locked) { if (o.onLocked) o.onLocked(); return; }
      if (n) commit(e.key === 'Home' ? 0 : e.key === 'End' ? n - 1 : clamp((at < 0 ? near() : at) + d, 0, n - 1));
      else { show(e.key === 'Home' ? 0 : e.key === 'End' ? 1 : t + d * 0.05); o.onSet(t, true); }
    });
    show(t);
    return { el,
      lock(on) { if (on === locked) return; locked = on; el.classList.toggle('locked', on); el.setAttribute('aria-disabled', String(on)); if (on) { mark(-1); show(0.5); } },
      // follow the machine: to a stop (or, on a continuous one, a position), or parked between stops when the mode is none of them
      to(v) { if (grab || busy || locked) return; if (n) mark(v); else show(v); },
      park(v) { if (grab || busy || locked) return; mark(-1); show(v); } };
  }
  const peekAt = (part) => (value, live) => { peek = value == null ? null : { part, value, live: !!live }; if (peek) pick(part); paint(); };

  // ---- energy: charger, lead and battery ---------------------------------------
  const charger = hot(box('pd-charger', 22, lapSvg('0 0 24 24', 'pd-bolt', '<path d="M13 2 4 14h7l-1 8 9-12h-7z"/>'), h('i', { class: 'pd-led' })), 'charger', true);
  const battery = hot(box('pd-batt', 24, h('i', { class: 'pb-charge' }), h('i', { class: 'pb-worn' }), h('i', { class: 'pb-cells' })), 'battery', true);
  const chargerTag = tag('pt-charger', 'Charger'), batteryTag = tag('pt-batt', 'Battery');
  const MAINS = 'M46 113C10 113 -6 150 -80 154', DC = 'M142 113C196 113 186 145 238 145', DC_OUT = 'M142 113C190 113 172 145 213 145', BAT = 'M216 257C234 257 232 246 250 246';
  const cables = lapSvg(`0 0 ${DECK.W} ${DECK.H}`, 'pd-cables', `
    <defs><linearGradient id="pd-mains" gradientUnits="userSpaceOnUse" x1="-80" y1="0" x2="46" y2="0"><stop offset="0" stop-color="#59627a" stop-opacity="0"/><stop offset="1" stop-color="#59627a"/></linearGradient></defs>
    <path class="mains" stroke="url(#pd-mains)" d="${MAINS}"/>
    <g class="when-ac"><path class="shadow" d="${DC}"/><path class="lead dc" d="${DC}"/><path class="flow ac" data-k="dc" pathLength="100" d="${DC}"/></g>
    <g class="when-dc"><path class="shadow" d="${DC_OUT}"/><path class="lead dc" d="${DC_OUT}"/></g>
    <path class="lead bat" d="${BAT}"/>
    <path class="flow bat" data-k="batOut" pathLength="100" d="${BAT}"/><path class="flow bat rev" data-k="batIn" pathLength="100" d="${BAT}"/>`);
  const flows = {};
  cables.querySelectorAll('[data-k]').forEach((p) => { flows[p.dataset.k] = p; });

  // ---- the laptop: its screen says the mode and the charge ---------------------
  const C = laptopChassis();
  const scr = { cap: h('div', { class: 'pd-scr-cap' }, ''), word: h('div', { class: 'pd-scr-word' }, '–'), line: h('div', { class: 'pd-scr-line' }, ''),
    fill: h('i'), val: h('span', { class: 'scr-val' }, '–'), over: h('div', { class: 'pd-scr-over' }) };
  C.screen.append(h('div', { class: 'pd-scr' }, scr.cap, scr.word, scr.line,
    h('div', { class: 'scr-row c-bat' }, h('span', {}, 'Battery'), h('div', { class: 'scr-bar' }, scr.fill), scr.val)), scr.over);
  hot(C.lid, 'laptop', true);

  // ---- thermal mode, between the fans it drives ---------------------------------
  const fan = (side) => h('div', { class: `pd-fan ${side}` }, h('i', { class: 'ring', style: 'transform:translateZ(3px)' }), h('i', { class: 'ring top', style: 'transform:translateZ(6px)' }), h('i', { class: 'blades' }), h('b'));
  const fans = [fan('a'), fan('b')];
  const lcd = { cpu: h('b', {}, '–'), gpu: h('b', {}, '–') };
  const askAdmin = async () => {
    pick('thermal');
    if (state.admin) return;
    if (await ask({ title: 'Restart Sunyx as administrator?', text: 'Thermal mode is set through Lenovo firmware, and Windows opens that to administrators only.', ok: 'Restart as admin' })) act('app.relaunchAdmin');
  };
  async function setThermal(v) {
    if (!await act('legion.set', { method: 'SetSmartFanMode', value: v }, `Thermal mode: ${FAN_MODES[v]}`)) return false;
    fresh.thermal = performance.now() + 4000;
    D.legion = { ...D.legion, fanMode: v };
    return true;
  }
  const thermal = fader({ label: 'Thermal mode', stops: THERMAL_STOPS, onSet: setThermal, onPeek: peekAt('thermal'), onLocked: askAdmin });
  const legionNote = note();
  const legionBox = hot(box('pd-legion locked', 16, fans[0], h('div', { class: 'pd-lcd' }, h('span', { class: 'c-cpu' }, 'CPU', lcd.cpu), h('span', { class: 'c-gpu' }, 'GPU', lcd.gpu)), fans[1],
    h('span', { class: 'pd-legend' }, 'Thermal mode', legionNote), thermal.el), 'thermal');

  // ---- Windows power mode and screen brightness ---------------------------------
  const source = () => (D.slow ? (D.slow.ac === false ? 'dc' : 'ac') : state.onBattery ? 'dc' : 'ac');
  async function setWin(v) {
    if (!await act('power.setOverlay', { mode: v }, `Windows power mode: ${winName(v)}`)) return false;
    fresh.win = performance.now() + 4000;
    D.overlay = { ...(D.overlay || (D.power && D.power.overlay) || {}), [source()]: v };
    return true;
  }
  let brightTimer = null, brightSent = null;
  function setBright(t, released) {
    const level = Math.round(t * 100);
    if (D.power) D.power.brightness = level;
    fresh.bright = performance.now() + 1500;
    clearTimeout(brightTimer);
    brightTimer = setTimeout(() => { if (level !== brightSent) { brightSent = level; act('power.setBrightness', { level }); } }, released ? 0 : 120);
    paint();
  }
  const winmode = fader({ label: 'Windows power mode', stops: WIN_STOPS, onSet: setWin, onPeek: peekAt('winmode') });
  const bright = fader({ label: 'Screen brightness', onSet: setBright });
  const winNote = note(), brightNote = note();
  const windows = box('pd-win', 16,
    hot(h('div', { class: 'pd-row' }, h('span', { class: 'pd-legend' }, 'Windows power mode', winNote), winmode.el), 'winmode'),
    hot(h('div', { class: 'pd-row b' }, h('span', { class: 'pd-legend' }, 'Screen brightness', brightNote), bright.el), 'bright'));

  // ---- session keys -----------------------------------------------------------------
  let over = null;      // the key under the pointer
  let armed = null;     // the guarded key whose cover is up
  let hold = null;      // { k, raf }: a guarded key being held down
  let going = null;     // the guarded key that has just been carried out
  let armTimer = null;
  // The laptop acts out the key in hand: the one carried out, held, uncovered, or just pointed at.
  function setAct() {
    const k = going || (hold && hold.k) || armed || over;
    if (!k) { delete world.dataset.act; return; }
    world.dataset.act = k.id;
    const show = SESSION_SCREEN[k.id];
    if (show) scr.over.replaceChildren(lapSvg('0 0 24 24', '', show[0]), h('span', {}, show[1]));
  }
  const coverSoon = () => { clearTimeout(armTimer); armTimer = setTimeout(disarm, 8000); };   // a cover left up comes back down by itself
  function arm(k) {
    if (armed && armed !== k) disarm();
    armed = k; k.el.classList.add('armed'); coverSoon();
    pick('s-' + k.id); setAct(); render();
  }
  function disarm() {
    cancelHold(); clearTimeout(armTimer);
    if (armed) armed.el.classList.remove('armed');
    armed = null; setAct(); render();
  }
  function startHold(k) {
    if (hold || going) return;
    clearTimeout(armTimer);
    const t0 = performance.now();
    k.el.classList.add('down');
    const tick = (now) => {
      const p = Math.min(1, (now - t0) / HOLD_MS);
      k.el.style.setProperty('--p', p.toFixed(3));
      if (p < 1) { hold.raf = requestAnimationFrame(tick); return; }
      hold = null; carryOut(k);
    };
    hold = { k, raf: requestAnimationFrame(tick) };
    setAct(); render();
  }
  function cancelHold() {
    if (!hold) return;
    cancelAnimationFrame(hold.raf);
    hold.k.el.classList.remove('down'); hold.k.el.style.setProperty('--p', '0');
    hold = null;
    if (armed) coverSoon();
    setAct(); render();
  }
  // Held to the end with the cover up: that is the confirmation, so this call carries ack.
  async function carryOut(k) {
    k.el.classList.remove('down'); k.el.style.setProperty('--p', '0');
    going = k; setAct(); render();
    const ok = await act('power.session', { action: k.id, ack: true });
    const settle = () => { if (going === k) { going = null; disarm(); } };
    if (ok) setTimeout(settle, 20000); else settle();   // Windows may be held up by an app asking to save
  }
  async function press(k) {
    if (k.busy) return;
    k.busy = true; k.el.classList.add('down');
    setTimeout(() => k.el.classList.remove('down'), 170);
    await act('power.session', { action: k.id });
    setTimeout(() => { k.busy = false; }, 1200);
  }
  const keys = SESSION_KEYS.map((def, i) => {
    const el = h('div', { class: 'pd-key' + (def.closes ? ' closes' : ''), tabIndex: 0, role: 'button', ariaLabel: def.closes ? `${def.label}, under a cover` : def.label,
      style: `left:${46 + i * 76 + (i > 3 ? 24 : 0)}px` + (def.tint ? `;--kc:${def.tint}` : '') },
      h('i', { class: 'pk-well' }),
      h('div', { class: 'pk-cap' }, [3, 6, 9].map((z) => h('i', { class: 'sl', style: `transform:translateZ(${z}px)` })),
        h('div', { class: 'sl top', style: 'transform:translateZ(12px)' }, lapSvg('0 0 24 24', 'pk-icon', def.icon), def.closes ? h('i', { class: 'pk-ring' }) : null)),
      h('span', { class: 'pk-label' }, def.label),
      def.closes ? h('div', { class: 'pk-guard' }) : null);
    const k = { ...def, el };
    el.addEventListener('pointerdown', (e) => {
      if (e.button !== 0) return;
      e.stopPropagation();   // the deck does not turn from a key
      if (k.closes && armed === k && !e.target.closest('.pk-guard')) startHold(k);
    });
    for (const ev of ['pointerup', 'pointerleave', 'pointercancel', 'blur']) el.addEventListener(ev, cancelHold);
    el.addEventListener('click', (e) => {
      if (!k.closes) return press(k);
      if (e.target.closest('.pk-guard')) return armed === k ? disarm() : arm(k);
      if (armed !== k) arm(k);
    });
    el.addEventListener('keydown', (e) => {
      if (e.key === 'Escape' && armed === k) return disarm();
      if (e.key !== 'Enter' && e.key !== ' ') return;
      e.preventDefault();
      if (e.repeat) return;
      if (!k.closes) press(k); else if (armed === k) startHold(k); else arm(k);
    });
    el.addEventListener('keyup', (e) => { if (e.key === 'Enter' || e.key === ' ') cancelHold(); });
    el.addEventListener('mouseenter', () => { over = k; setAct(); });
    el.addEventListener('mouseleave', () => { if (over === k) over = null; setAct(); });
    hot(el, 's-' + k.id);
    return k;
  });

  // ---- the plate, and the view of it ---------------------------------------------
  const world = h('div', { class: 'pd' }, h('i', { class: 'pd-floor' }), cables, charger, chargerTag.el, h('i', { class: 'pd-plug' }), battery, batteryTag.el,
    C.model, legionBox, windows, keys.map((k) => k.el));
  const HOME = { rx: 52, rz: -8, zoom: 1, px: 0, py: 0 }, view = { ...HOME };   // zoom: the wheel's factor on top of the fit; px, py: the right button's shift
  const PERSPECTIVE = 1700, EDGE = { side: 26, top: 18, bottom: 36 };   // same 1700 as the stylesheet; the bottom keeps clear of the hint
  // What has to stay in the frame, measured from the middle of the plate: the ground the things stand on, the top of the open lid, and a lifted cover.
  const FRAME = [[30, 40, 0], [950, 40, 0], [30, 456, 0], [950, 456, 0], [DECK.LX, DECK.LY - 43, 200], [DECK.LX + 322, DECK.LY - 43, 200], [40, 359, 88], [596, 359, 88]]
    .map(([x, y, z]) => [x - DECK.W / 2, y - DECK.H / 2, z]);
  // Works out where those points land on screen, the way the stylesheet moves the plate (shift, zoom, tilt, turn,
  // then perspective), and picks the largest zoom and the shift that keep them all inside.
  function fit() {
    const W = stage.clientWidth, H = stage.clientHeight;
    if (!W || !H) return;
    const r = Math.PI / 180, cz = Math.cos(view.rz * r), sz = Math.sin(view.rz * r), cx = Math.cos(view.rx * r), sx = Math.sin(view.rx * r);
    const pts = FRAME.map(([x, y, z]) => { const y1 = x * sz + y * cz; return [x * cz - y * sz, y1 * cx - z * sx, y1 * sx + z * cx]; });
    const ox = W / 2, oy = H * 0.3;
    const bounds = (s, mx, my) => {
      let l = 1e9, rt = -1e9, t = 1e9, b = -1e9;
      for (const [x, y, z] of pts) {
        const f = PERSPECTIVE / (PERSPECTIVE - s * z), px = ox + (mx + s * x - ox) * f, py = oy + (my + s * y - oy) * f;
        l = Math.min(l, px); rt = Math.max(rt, px); t = Math.min(t, py); b = Math.max(b, py);
      }
      return [l, rt, t, b];
    };
    const place = (s) => {
      let mx = W / 2, my = H / 2, b;
      for (let i = 0; i < 4; i++) { b = bounds(s, mx, my); mx += W / 2 - (b[0] + b[1]) / 2; my += (EDGE.top + H - EDGE.bottom) / 2 - (b[2] + b[3]) / 2; }
      b = bounds(s, mx, my);
      return { mx, my, ok: b[1] - b[0] <= W - 2 * EDGE.side && b[3] - b[2] <= H - EDGE.top - EDGE.bottom };
    };
    let lo = 0.3, hi = 1.2;
    if (place(hi).ok) lo = hi;
    else for (let i = 0; i < 12; i++) { const mid = (lo + hi) / 2; if (place(mid).ok) lo = mid; else hi = mid; }
    const at = place(lo);
    world.style.setProperty('--zoom', (lo * view.zoom).toFixed(4));
    world.style.setProperty('--tx', (at.mx - W / 2 + view.px).toFixed(1) + 'px'); world.style.setProperty('--ty', (at.my - H / 2 + view.py).toFixed(1) + 'px');
  }
  const setView = (v) => {
    Object.assign(view, v);
    world.style.setProperty('--rx', view.rx + 'deg'); world.style.setProperty('--rz', view.rz + 'deg');
    fit();
  };
  const stage = h('div', { class: 'pd-stage' }, world, h('div', { class: 'kl-info' }, HINT),
    h('div', { class: 'kl-views' }, h('button', { class: 'btn sm', onclick: () => setView(HOME) }, 'Reset view')));
  setView({});
  lapWheelZoom(stage, () => view.zoom, (z) => setView({ zoom: z, px: view.px * z / view.zoom, py: view.py * z / view.zoom }), 0.6, 2.6);
  lapRightPan(stage, () => [view.px, view.py], (x, y) => setView({ px: x, py: y }), () => view.zoom);
  // the first fit happens without the glide, later ones move smoothly
  new ResizeObserver(() => { fit(); if (stage.clientWidth) requestAnimationFrame(() => stage.classList.add('live')); }).observe(stage);

  // Drag the background to look around. A plain click on it puts any cover back down and returns to the overview.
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
    if (tap) { disarm(); pick(null); }
  };
  stage.addEventListener('pointerup', endDrag); stage.addEventListener('pointercancel', endDrag);

  // ---- the readout under the deck ---------------------------------------------------
  const title = h('h2', { class: 'insp-title' }, ''), sub = h('div', { class: 'insp-sub' }, ''), meter = h('div', { class: 'insp-meter' }, h('i')), rows = h('dl', { class: 'pd-rows' });
  const read = h('div', { class: 'pd-read' }, h('div', {}, sub, title, meter), rows);

  // ---- reading the data ----------------------------------------------------------------
  function status() {
    const { power, slow, legion } = D;
    const b = slow && slow.battery ? slow.battery : null, ac = !!slow && slow.ac !== false;
    const charge = ac && slow.charge > 0 ? slow.charge : 0, drain = slow && !ac && slow.discharge > 0 ? slow.discharge : 0;
    let eta = '';
    if (drain && slow.remaining) eta = `about ${fmtDur((slow.remaining / drain) * 3600)} left`;
    else if (charge && slow.full > slow.remaining) eta = `full in about ${fmtDur(((slow.full - slow.remaining) / charge) * 3600)}`;
    const ov = D.overlay || (power && power.overlay);
    return { known: !!slow, b, ac, charge, drain, eta, charged: b ? [`${b.pct}%`, eta].filter(Boolean).join(', ') : '',
      win: ov ? ov[source()] : null, fm: legion && legion.fanMode != null ? legion.fanMode : null, plan: power && (power.plans || []).find((p) => p.active) };
  }

  // ---- what each part says about itself ---------------------------------------------------
  // rows: [name, value, class]. 'wide' takes the full width, 'warn' is the amber of a caution.
  function describe(id) {
    const s = status(), { power, legion, health } = D;
    const temp = (v) => (legion && legion[v] != null ? `${legion[v]} °C` : '–');
    const rpm = ((legion && legion.fans) || []).filter((f) => f != null);
    const thermalName = (fm) => FAN_MODES[fm] || `Mode ${fm}`;
    const k = keys.find((x) => 's-' + x.id === id);
    if (k) return { sub: 'Session', color: k.tint || 'var(--accent)',
      title: going === k ? k.doing : hold && hold.k === k ? `Keep holding to ${k.label.toLowerCase()}` : k.label,
      rows: k.closes ? [['What happens', k.what, 'wide'], ['Your open apps', CLOSES_APPS, 'wide warn'],
        ['To do it', armed === k ? 'Press and hold the key until the ring closes. Let go to cancel.' : `Lift the ${k.cover} cover, then press and hold the key.`, 'wide'], ['Back in use', k.back, 'wide']]
        : [['What happens', k.what, 'wide'], ['Your open apps', k.apps], ['Power used', k.uses], ['Back in use', k.back]] };
    switch (id) {
      case 'thermal': {
        const fm = peek && peek.part === 'thermal' ? peek.value : s.fm;
        const locked = !state.admin ? 'Thermal mode is set through Lenovo firmware, and Windows opens that to administrators only. Use “Restart as admin” in the sidebar.'
          : legion && legion.error ? `The Legion firmware did not answer: ${legion.error}` : legion && s.fm == null ? 'This laptop does not let apps set a thermal mode.' : '';
        return { sub: 'Thermal mode', title: fm != null ? thermalName(fm) : locked ? 'Locked' : 'Reading…', color: fm != null ? MODE_LIGHT[fm] || '#ffffff' : 'var(--dim)', rows: [
          fm != null ? ['What it does', THERMAL_SAYS[fm] || 'Set from Lenovo software.', 'wide'] : locked ? ['Why', locked, 'wide'] : null,
          ['Processor', temp('cpuTemp')], ['Graphics', temp('gpuTemp')],
          ['Fans', rpm.length ? `${rpm.join(' and ')} RPM` : '–'], ['Power light', fm != null ? LIGHT_NAMES[MODE_LIGHT[fm]] || '–' : '–']] };
      }
      case 'winmode': {
        const w = peek && peek.part === 'winmode' ? peek.value : s.win;
        return { sub: 'Windows power mode', title: w ? winName(w) : 'Reading…', color: w ? WIN_LIGHT[w] || '#ffffff' : 'var(--dim)', rows: [
          ['What it does', w ? WIN_SAYS[w] : '–', 'wide'],
          ['Applies', s.ac || !s.known ? 'While plugged in. Windows keeps a separate choice for battery.' : 'While on battery. Windows keeps a separate choice for when it is plugged in.', 'wide'],
          ['Power plan', s.plan ? s.plan.name : '–']] };
      }
      case 'bright': {
        const br = power ? power.brightness : null;
        const mins = (m) => (m == null ? '–' : m === 0 ? 'never' : m >= 60 ? `${+(m / 60).toFixed(1)} h` : `${Math.round(m)} min`);
        const both = (t) => (t ? `${mins(t.ac)} plugged in, ${mins(t.dc)} on battery` : '–');
        return { sub: 'Screen brightness', title: br != null ? `${Math.round(br)}%` : power ? 'Not adjustable' : 'Reading…', color: 'var(--text)', meter: br != null ? br / 100 : null, rows: [
          power && br == null ? ['Why', 'The display driver in use does not let apps set the brightness.', 'wide'] : null,
          ['Turns off after', power ? both(power.screen) : '–', 'wide'], ['Sleeps after', power ? both(power.sleep) : '–', 'wide']] };
      }
      case 'charger': return { sub: 'Charger', title: !s.known ? 'Reading…' : s.ac ? 'Plugged in' : 'Unplugged', color: 'var(--text)', rows: !s.known ? [] : [
        ['Right now', s.ac ? (s.charge ? `Charging the battery at ${watts(s.charge)}.` : s.b ? 'Running the laptop. The battery is not taking charge.' : 'Running the laptop.')
          : 'Nothing is coming in. The laptop is running on its battery.', 'wide'],
        s.b ? ['Battery', s.charged] : null] };
      case 'battery': {
        const wear = health && health.design ? Math.min(1, health.full / health.design) : null, wh = (v) => (v / 1000).toFixed(1);
        return { sub: 'Battery', title: s.b ? `${s.b.pct}% charged` : s.known ? 'No battery found' : 'Reading…', color: 'var(--c-bat)', meter: s.b ? s.b.pct / 100 : null, rows: !s.b ? [] : [
          ['State', s.ac ? (s.charge ? 'Charging' : 'Plugged in, not charging') : 'Running the laptop'],
          ['Rate', s.charge ? `${watts(s.charge)} in` : s.drain ? `${watts(s.drain)} out` : 'Idle'],
          ['Time', s.eta ? s.eta[0].toUpperCase() + s.eta.slice(1) : '–'],
          ['Charge cycles', health && health.cycles ? health.cycles : '–'],
          ['Health', wear != null ? `${pct(wear)} of its original capacity, ${wh(health.full)} of ${wh(health.design)} Wh.${wear < 0.995 ? ' The hatched end of the bar is what wear has taken.' : ''}` : '–', 'wide']] };
      }
      case 'laptop': return { sub: 'This laptop', title: s.fm != null ? `${thermalName(s.fm)} mode` : s.win ? `${winName(s.win)} power mode` : 'Reading…', color: 'var(--text)', rows: [
        ['Power light', 'The ring around the power button takes the colour of the mode: blue for quiet, white for balanced, red for performance.', 'wide'],
        ['Thermal mode', s.fm != null ? thermalName(s.fm) : state.admin ? '–' : 'Needs administrator rights'], ['Windows mode', s.win ? winName(s.win) : '–'],
        ['Power plan', s.plan ? s.plan.name : '–'], ['Brightness', power && power.brightness != null ? `${Math.round(power.brightness)}%` : '–']] };
      default: return { sub: 'Point at anything on the deck to see what it does', title: !s.known ? 'Reading…' : s.ac ? (s.b ? 'Plugged in' : 'On mains power') : 'On battery', color: 'var(--dim)',
        meter: s.b ? s.b.pct / 100 : null, rows: [
          ['Battery', s.b ? s.charged : '–'], ['Thermal mode', s.fm != null ? thermalName(s.fm) : state.admin ? '–' : 'Needs administrator rights'],
          ['Windows mode', s.win ? winName(s.win) : '–'], ['Power plan', s.plan ? s.plan.name : '–'],
          ['Processor', temp('cpuTemp')], ['Fans', rpm.length ? `${rpm.join(' and ')} RPM` : '–']] };
    }
  }

  let shown = '';
  function render() {
    const d = describe(active), sig = JSON.stringify(d);
    if (sig === shown) return;
    shown = sig;
    title.textContent = d.title; sub.textContent = d.sub;
    read.style.setProperty('--pc', d.color);
    meter.style.visibility = d.meter == null ? 'hidden' : 'visible';
    meter.firstChild.style.width = `${clamp(d.meter || 0, 0, 1) * 100}%`;
    rows.replaceChildren(...d.rows.filter(Boolean).map(([name, value, cls]) => h('div', { class: cls || null }, h('dt', {}, name), h('dd', {}, String(value ?? '–')))));
  }
  function pick(id) {
    if ((drag && drag.moved) || id === active) return;
    if (active && parts[active]) parts[active].classList.remove('on');
    active = id;
    if (id && parts[id]) parts[id].classList.add('on');
    render();
  }

  // ---- the deck follows the machine ----------------------------------------------------------
  function paint() {
    const s = status(), { power, legion, health } = D;
    // colour is the mode; while a slider is dragged it follows the cap
    const live = peek && peek.live ? peek : null;
    const fm = live && live.part === 'thermal' ? live.value : s.fm, win = live && live.part === 'winmode' ? live.value : s.win;
    const winColor = WIN_LIGHT[win] || '#ffffff';
    stage.style.setProperty('--win', winColor);
    stage.style.setProperty('--mode', fm != null ? MODE_LIGHT[fm] || '#ffffff' : winColor);

    scr.cap.textContent = fm != null ? 'Thermal mode' : 'Windows power mode';
    scr.word.textContent = fm != null ? FAN_MODES[fm] || 'Custom' : win ? winName(win) : '–';
    scr.line.textContent = !s.known ? '' : !s.b ? 'On mains power' : s.ac ? (s.charge ? `Charging at ${watts(s.charge)}` : 'Plugged in') : s.drain ? `On battery, using ${watts(s.drain)}` : 'On battery';
    scr.fill.style.width = `${s.b ? s.b.pct : 0}%`; scr.val.textContent = s.b ? `${s.b.pct}%` : '–';

    // energy: which way it runs, and how fast
    world.classList.toggle('ac', s.ac);
    world.classList.toggle('low', !!s.b && !s.ac && s.b.pct <= 20);
    const tempo = (mw) => (mw < 8000 ? '1' : mw < 35000 ? '2' : '3');
    flows.dc.dataset.tempo = s.ac ? (s.charge ? tempo(s.charge) : '1') : '0';
    flows.batIn.dataset.tempo = s.charge ? tempo(s.charge) : '0';
    flows.batOut.dataset.tempo = s.drain ? tempo(s.drain) : s.known && !s.ac && s.b ? '1' : '0';
    const wear = health && health.design ? Math.min(1, health.full / health.design) : 1;
    battery.style.setProperty('--charge', (s.b ? (s.b.pct / 100) * wear : 0).toFixed(3));
    battery.style.setProperty('--worn', (1 - wear).toFixed(3));
    chargerTag.small.textContent = !s.known ? '' : s.ac ? (s.charge ? `${watts(s.charge)} into the battery` : 'Plugged in') : 'Unplugged';
    batteryTag.small.textContent = s.b ? s.charged : s.known ? 'None found' : '';

    // cooling: the fans turn as fast as the real ones, or, when their speed cannot be read, at the mode's pace
    const rpm = (legion && legion.fans) || [], pace = (fm != null ? MODE_REV[fm] : WIN_REV[win]) || 3.2;
    fans.forEach((f, i) => {
      f.classList.toggle('still', rpm[i] === 0);
      f.style.setProperty('--spin', `${(rpm[i] > 0 ? clamp(2400 / rpm[i], 0.3, 3.5) : pace).toFixed(2)}s`);
    });
    lcd.cpu.textContent = legion && legion.cpuTemp != null ? `${legion.cpuTemp}°` : '–';
    lcd.gpu.textContent = legion && legion.gpuTemp != null ? `${legion.gpuTemp}°` : '–';

    // sliders: where the machine is, or why they cannot be moved
    const why = !state.admin ? 'needs administrator rights' : !legion ? 'reading…' : legion.error ? 'not available' : s.fm == null ? 'not offered by this laptop' : '';
    const stop = THERMAL_STOPS.findIndex(([v]) => v === s.fm);
    legionBox.classList.toggle('locked', !!why);
    thermal.lock(!!why);
    if (stop >= 0) thermal.to(stop); else thermal.park(s.fm === 255 ? 0.5 : 1);
    legionNote.textContent = why || (stop < 0 ? `${(FAN_MODES[s.fm] || 'custom').toLowerCase()}, set from Lenovo software` : '');
    winmode.lock(!s.win);
    winmode.to(WIN_STOPS.findIndex(([v]) => v === s.win));
    winNote.textContent = !s.win ? 'reading…' : source() === 'ac' ? 'while plugged in' : 'while on battery';
    const br = power ? power.brightness : null;
    bright.lock(br == null);
    bright.to((br || 0) / 100);
    brightNote.textContent = !power ? 'reading…' : br == null ? 'not offered by this display' : `${Math.round(br)}%`;
    stage.style.setProperty('--bright', br != null ? (br / 100).toFixed(2) : '1');
    render();
  }

  function update(key, data) {
    if (key === 'overlay' && performance.now() < fresh.win) return;
    if (key === 'legion' && data && D.legion && D.legion.fanMode != null && performance.now() < fresh.thermal) data = { ...data, fanMode: D.legion.fanMode };
    D[key] = data;
    if (key === 'slow' && data && data.battery) state.onBattery = data.ac === false;
    paint();
  }

  // Changes the app reports by itself, as they happen: the brightness keys, Fn+Q and the Windows power mode.
  // A thermal mode heard this way shows even without administrator rights, though it still cannot be set.
  function pushed(ev, data) {
    if (!data) return;
    if (ev === 'power.brightness') {
      if (!D.power || (performance.now() < fresh.bright && data.level !== brightSent)) return;   // an echo of a drag still going
      D.power = { ...D.power, brightness: data.level };
    } else if (ev === 'legion.fanMode') D.legion = { ...(D.legion || {}), fanMode: data.mode };
    else if (ev === 'power.overlay') return update('overlay', data);
    paint();
  }

  paint();
  return { el: h('div', {}, stage, read), update, pushed };
}
