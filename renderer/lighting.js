'use strict';
/* Keyboard lighting studio: a 3D model of the keyboard deck whose keys and
   light bars can be selected, grouped into effect layers and written to any
   of the six profiles stored in the keyboard. The on-screen animation is a
   simulation of each effect, not a readout of the real LEDs. */

// ---- physical layout (key codes read from the keyboard's own LED map) ----
const KL = (() => {
  const leds = [];
  const add = (code, label, x, y, w, hh, ev, kind) => leds.push({ code, label, x, y, w, h: hh, ev, kind: kind || 'key' });
  const run = (y, x, hh, list) => { for (const [code, label, w = 1, ev] of list) { add(code, label, x, y, w, hh, ev); x += w; } };
  const NP = 15.35, W = 19.35, fw = 15 / 16;
  run(0, 0, 0.7, [[1, 'Esc', fw, 'Escape'], ...Array.from({ length: 12 }, (_, i) => [2 + i, 'F' + (i + 1), fw, 'F' + (i + 1)]), [14, 'Ins', fw, 'Insert'], [15, 'PrtSc', fw, 'PrintScreen'], [16, 'Del', fw, 'Delete']]);
  run(0, NP, 0.7, [[17, 'Home', 1, 'Home'], [18, 'End', 1, 'End'], [19, 'PgUp', 1, 'PageUp'], [20, 'PgDn', 1, 'PageDown']]);
  run(0.9, 0, 1, [[0x16, '`', 1, 'Backquote'], ...'123456'.split('').map((c, i) => [0x17 + i, c, 1, 'Digit' + c]), ...'7890'.split('').map((c, i) => [0x1D + i, c, 1, 'Digit' + c]),
    [0x21, '-', 1, 'Minus'], [0x22, '=', 1, 'Equal'], [0x38, 'Backspace', 2, 'Backspace']]);
  run(0.9, NP, 1, [[0x26, 'Num', 1, 'NumLock'], [0x27, '/', 1, 'NumpadDivide'], [0x28, '*', 1, 'NumpadMultiply'], [0x29, '-', 1, 'NumpadSubtract']]);
  run(1.9, 0, 1, [[0x40, 'Tab', 1.5, 'Tab'], [0x42, 'Q', 1, 'KeyQ'], ...'WERTYUIOP'.split('').map((c, i) => [0x43 + i, c, 1, 'Key' + c]),
    [0x4C, '[', 1, 'BracketLeft'], [0x4D, ']', 1, 'BracketRight'], [0x4E, '\\', 1.5, 'Backslash']]);
  run(1.9, NP, 1, [[0x4F, '7', 1, 'Numpad7'], [0x50, '8', 1, 'Numpad8'], [0x51, '9', 1, 'Numpad9']]);
  add(0x68, '+', NP + 3, 1.9, 1, 2, 'NumpadAdd');
  run(2.9, 0, 1, [[0x55, 'Caps', 1.75, 'CapsLock'], [0x6D, 'A', 1, 'KeyA'], [0x6E, 'S', 1, 'KeyS'], [0x58, 'D', 1, 'KeyD'], [0x59, 'F', 1, 'KeyF'], [0x5A, 'G', 1, 'KeyG'], [0x71, 'H', 1, 'KeyH'],
    [0x72, 'J', 1, 'KeyJ'], [0x5B, 'K', 1, 'KeyK'], [0x5C, 'L', 1, 'KeyL'], [0x5D, ';', 1, 'Semicolon'], [0x5F, "'", 1, 'Quote'], [0x77, 'Enter', 2.25, 'Enter']]);
  run(2.9, NP, 1, [[0x79, '4', 1, 'Numpad4'], [0x7B, '5', 1, 'Numpad5'], [0x7C, '6', 1, 'Numpad6']]);
  run(3.9, 0, 1, [[0x6A, 'Shift', 2.25, 'ShiftLeft'], [0x82, 'Z', 1, 'KeyZ'], [0x83, 'X', 1, 'KeyX'], [0x6F, 'C', 1, 'KeyC'], [0x70, 'V', 1, 'KeyV'], [0x87, 'B', 1, 'KeyB'], [0x88, 'N', 1, 'KeyN'],
    [0x73, 'M', 1, 'KeyM'], [0x74, ',', 1, 'Comma'], [0x75, '.', 1, 'Period'], [0x76, '/', 1, 'Slash'], [0x8D, 'Shift', 2.75, 'ShiftRight']]);
  run(3.9, NP, 1, [[0x8E, '1', 1, 'Numpad1'], [0x90, '2', 1, 'Numpad2'], [0x92, '3', 1, 'Numpad3']]);
  add(0xA7, 'Enter', NP + 3, 3.9, 1, 2, 'NumpadEnter');
  run(4.9, 0, 1, [[0x7F, 'Ctrl', 1.25, 'ControlLeft'], [0x80, 'Fn', 1], [0x96, 'Win', 1, 'MetaLeft'], [0x97, 'Alt', 1.25, 'AltLeft'], [0x98, '', 5.5, 'Space'], [0x9A, 'Alt', 1, 'AltRight'], [0x9B, 'Ctrl', 1, 'ControlRight']]);
  run(4.9, NP, 1, [[0xA3, '0', 2, 'Numpad0'], [0xA5, '.', 1, 'NumpadDecimal']]);
  add(0x9D, '▲', 13, 5.2, 1, 1, 'ArrowUp'); add(0x9C, '◀', 12, 6.2, 1, 1, 'ArrowLeft'); add(0x9F, '▼', 13, 6.2, 1, 1, 'ArrowDown'); add(0xA1, '▶', 14, 6.2, 1, 1, 'ArrowRight');
  // light bars: rear strip (order taken from the LED map), U-shaped front bar, one extra LED
  const rear = [1001, 1011, 1002, 1012, 1003, 1013, 1004, 1014, 1005, 1006, 1007, 1015, 1008, 1016, 1009, 1017, 1010, 1018];
  rear.forEach((c, i) => add(c, '', i * W / 18, -0.8, W / 18, 0.3, null, 'rear'));
  add(501, '', -0.75, 4.3, 0.3, 2.6, null, 'front'); add(510, '', W + 0.45, 4.3, 0.3, 2.6, null, 'front');
  add(502, '', -0.75, 7.6, 2.1, 0.3, null, 'front'); add(509, '', W - 1.35, 7.6, 2.1, 0.3, null, 'front');
  for (let i = 0; i < 6; i++) add(503 + i, '', 1.35 + i * (W - 2.7) / 6, 7.6, (W - 2.7) / 6, 0.3, null, 'front');
  add(1501, '', W / 2 - 1.3, -1.62, 2.6, 0.56, null, 'logo');
  for (const l of leds) { l.cx = (l.x + l.w / 2) / W; l.cy = (l.y + l.h / 2 + 1.6) / 9.5; }
  const of = (f) => leds.filter(f).map((l) => l.code);
  const named = (...evs) => of((l) => evs.includes(l.ev));
  const GROUPS = [
    ['Everything', of(() => true)], ['All keys', of((l) => l.kind === 'key')],
    ['Letters', of((l) => /^Key/.test(l.ev || ''))], ['Number row', of((l) => /^Digit|Backquote|Minus|Equal/.test(l.ev || ''))], ['F row', of((l) => l.kind === 'key' && l.y === 0)],
    ['WASD', named('KeyW', 'KeyA', 'KeyS', 'KeyD')], ['Arrows', of((l) => /^Arrow/.test(l.ev || ''))], ['Numpad', of((l) => l.kind === 'key' && l.x >= NP && l.y > 0)],
    ['Modifiers', of((l) => /Shift|Control|Alt|Meta|Tab|Caps|Enter|Backspace|Space/.test(l.ev || '') || l.code === 0x80)],
    ['Front bar', of((l) => l.kind === 'front')], ['Rear strip', of((l) => l.kind === 'rear')], ['Logo', [1501]],
  ];
  return { leds, W, GROUPS, byCode: new Map(leds.map((l) => [l.code, l])), byEv: new Map(leds.filter((l) => l.ev).map((l) => [l.ev, l.code])) };
})();

// s speed, d direction, w spin, c colours, r random colours, a needs audio
const KL_FX = [
  [11, 'Static colour', 'c', 'One fixed colour.'],
  [1, 'Spiral rainbow', 'sw', 'The spectrum rotating around the centre of the keyboard.'],
  [2, 'Rainbow wave', 'sd', 'The spectrum sweeping across in one direction.'],
  [5, 'Colour wave', 'sdcr', 'Bands of your colours sweeping across.'],
  [3, 'Colour change', 'scr', 'Every light steps through the colours together.'],
  [4, 'Colour pulse', 'scr', 'Breathing: fades in and out, changing colour each breath.'],
  [6, 'Smooth', 'scr', 'A slow continuous blend through the colours.'],
  [7, 'Rain', 'scr', 'Drops of colour falling down the keyboard.'],
  [8, 'Ripple', 'scr', 'A ring spreads out from every key you press.'],
  [12, 'Type lighting', 'scr', 'Each key lights when pressed, then fades.'],
  [9, 'Audio bounce', 'a', 'Moves with sound. Needs Lenovo’s software running to feed it audio.'],
  [10, 'Audio ripple', 'a', 'Pulses with sound. Needs Lenovo’s software running to feed it audio.'],
];
const KL_CAP = Object.fromEntries(KL_FX.map(([id, name, cap, about]) => [id, { name, cap, about }]));
const KL_RAINBOW = [[255, 40, 90], [255, 190, 40], [40, 255, 140], [40, 190, 255], [150, 80, 255]];

function lightingPage(root) {
  const U = 36, PAD = 30, OX = PAD + 0.75 * U, OY = PAD + 1.6 * U;
  const st = { profile: 1, brightness: 9, logo: 1, layers: [], cur: 0, sel: new Set(), dirty: false, busy: false };
  const view = { rx: 52, rz: -14, zoom: 0.93, px: 0, py: 0 };   // px, py: the right button's shift
  const presses = new Map(), ripples = [];
  let owner = new Map(), hoverLayer = -1;

  // ------------------------------------------------------------- 3D stage
  const board = h('div', { class: 'kl-board', style: `width:${KL.W * U + 2 * OX}px;height:${7.9 * U + OY + PAD + 10}px` },
    h('i', { class: 'kl-face f' }), h('i', { class: 'kl-face b' }), h('i', { class: 'kl-face l' }), h('i', { class: 'kl-face r' }));
  const els = new Map();
  for (const l of KL.leds) {
    const gap = l.kind === 'key' ? 3 : 1;
    const e = h('div', { class: 'k3 ' + l.kind + (l.label.length > 3 ? ' small' : ''),
      style: `left:${OX + l.x * U + gap / 2}px;top:${OY + l.y * U + gap / 2}px;width:${l.w * U - gap}px;height:${l.h * U - gap}px` },
      l.kind === 'logo' ? lapSvg(LAP_WORD_VB, 'kl-logo', `<g fill="currentColor">${LAP_WORD_PATHS}</g>`) : l.label);
    e.dataset.code = l.code; els.set(l.code, e); board.append(e);
  }
  const info = h('div', { class: 'kl-info' }, 'Drag the background to rotate, scroll to zoom. Click or drag across keys to select them.');
  const setView = (v) => { Object.assign(view, v); board.style.setProperty('--rx', view.rx + 'deg'); board.style.setProperty('--rz', view.rz + 'deg'); board.style.setProperty('--zoom', view.zoom);
    board.style.setProperty('--px', view.px.toFixed(1) + 'px'); board.style.setProperty('--py', view.py.toFixed(1) + 'px'); };
  const stage = h('div', { class: 'kl-stage' }, board, info,
    h('div', { class: 'kl-views' },
      h('button', { class: 'btn sm', onclick: () => setView({ rx: 0, rz: 0, zoom: 0.9, px: 0, py: 0 }) }, 'Top'),
      h('button', { class: 'btn sm', onclick: () => setView({ rx: 52, rz: -14, zoom: 0.93, px: 0, py: 0 }) }, 'Angled'),
      h('button', { class: 'btn sm', onclick: () => setView({ rx: 72, rz: 0, zoom: 1.1, px: 0, py: 0 }) }, 'Low')));
  setView({});

  let drag = null;
  const keyAt = (e) => { const t = document.elementFromPoint(e.clientX, e.clientY); const k = t && t.closest && t.closest('.k3'); return k && board.contains(k) ? Number(k.dataset.code) : null; };
  stage.addEventListener('pointerdown', (e) => {
    if (e.button !== 0 || e.target.closest('.kl-views')) return;
    stage.setPointerCapture(e.pointerId);
    const code = keyAt(e);
    if (code == null) { drag = { mode: 'orbit', x: e.clientX, y: e.clientY, moved: false }; stage.classList.add('grabbing'); return; }
    let on = true;
    if (e.ctrlKey || e.shiftKey) { on = !st.sel.has(code); }
    else if (st.sel.size === 1 && st.sel.has(code)) on = false;
    else st.sel.clear();
    on ? st.sel.add(code) : st.sel.delete(code);
    drag = { mode: 'paint', on }; press(code); drawSel();
  });
  stage.addEventListener('pointermove', (e) => {
    if (!drag) {
      const code = keyAt(e), l = code != null && KL.byCode.get(code);
      if (l) { const li = owner.get(code); info.textContent = `${ledName(l)} · ${li == null ? 'off (not in any layer)' : `layer ${li + 1}, ${KL_CAP[st.layers[li].type].name.toLowerCase()}`}`; }
      return;
    }
    if (drag.mode === 'orbit') {
      const dx = e.clientX - drag.x, dy = e.clientY - drag.y;
      if (Math.abs(dx) + Math.abs(dy) > 3) drag.moved = true;
      drag.x = e.clientX; drag.y = e.clientY;
      setView({ rz: view.rz + dx * 0.35, rx: Math.max(0, Math.min(80, view.rx - dy * 0.35)) });
    } else {
      const code = keyAt(e);
      if (code != null && st.sel.has(code) !== drag.on) { drag.on ? st.sel.add(code) : st.sel.delete(code); drawSel(); }
    }
  });
  const endDrag = () => { if (drag && drag.mode === 'orbit' && !drag.moved && st.sel.size) { st.sel.clear(); drawSel(); } drag = null; stage.classList.remove('grabbing'); };
  stage.addEventListener('pointerup', endDrag); stage.addEventListener('pointercancel', endDrag);
  lapWheelZoom(stage, () => view.zoom, (z) => setView({ zoom: z, px: view.px * z / view.zoom, py: view.py * z / view.zoom }), 0.55, 2);
  lapRightPan(stage, () => [view.px, view.py], (x, y) => setView({ px: x, py: y }), () => view.zoom);
  // typing on the real keyboard presses the model's keys (and feeds the reactive previews)
  const onKey = (e) => {
    if (!stage.isConnected) return window.removeEventListener('keydown', onKey);
    const code = KL.byEv.get(e.code); if (code == null) return;
    press(code); const el = els.get(code); el.classList.add('down'); setTimeout(() => el.classList.remove('down'), 140);
  };
  window.addEventListener('keydown', onKey);
  const ledName = (l) => l.kind === 'key' ? (l.label ? `${l.label} key` : 'Space bar') : l.kind === 'rear' ? `Rear strip light ${l.code - 1000}` : l.kind === 'front' ? `Front bar light ${l.code - 500}` : 'Logo light';
  function press(code) { const l = KL.byCode.get(code), t = performance.now() / 1000; presses.set(code, t); ripples.push({ x: l.cx, y: l.cy, t }); if (ripples.length > 12) ripples.shift(); }

  // ------------------------------------------------------- effect preview
  const hue = (hh) => { hh = ((hh % 1) + 1) % 1 * 6; const f = hh % 1, q = 1 - f; return [[1, f, 0], [q, 1, 0], [0, 1, f], [0, q, 1], [f, 0, 1], [1, 0, q]][Math.floor(hh) % 6].map((v) => v * 255); };
  const mix = (a, b, f) => [a[0] + (b[0] - a[0]) * f, a[1] + (b[1] - a[1]) * f, a[2] + (b[2] - a[2]) * f];
  const pal = (L) => (L.colorMode === 2 && L.colors.length ? L.colors : KL_RAINBOW);
  const palAt = (L, p) => { const c = pal(L), n = c.length; p = ((p % 1) + 1) % 1 * n; const i = Math.floor(p) % n; return mix(c[i], c[(i + 1) % n], p - Math.floor(p)); };
  const rnd = (n) => { const x = Math.sin(n * 127.1) * 43758.5453; return x - Math.floor(x); };
  const along = (L, l) => [0, 1 - l.cy, l.cy, l.cx, 1 - l.cx][L.direction] ?? l.cx;   // 1 up, 2 down, 3 right, 4 left
  function colourOf(L, l, t) {
    const sp = [1, 0.5, 1, 2][L.speed] || 1, dim = (c, v) => [c[0] * v, c[1] * v, c[2] * v];
    switch (L.type) {
      case 11: return pal(L)[0];
      case 1: return hue(Math.atan2(l.cy - 0.5, (l.cx - 0.5) * 2.2) / (2 * Math.PI) + t * sp * 0.25 * (L.clockwise === 2 ? 1 : -1));
      case 2: return hue(along(L, l) * 0.9 - t * sp * 0.3);
      case 5: return palAt(L, along(L, l) * 0.9 - t * sp * 0.3);
      case 3: { const c = pal(L), p = t * sp * 0.5, i = Math.floor(p); return mix(c[i % c.length], c[(i + 1) % c.length], Math.max(0, (p - i - 0.8) * 5)); }
      case 4: { const c = pal(L), p = t * sp * 0.4; return dim(c[Math.floor(p) % c.length], Math.sin(Math.PI * (p % 1)) ** 2); }
      case 6: return palAt(L, t * sp * 0.12);
      case 7: { const col = Math.round(l.cx * 21), y = (t * sp * 0.45 + rnd(col)) % 1.3; const d = y - l.cy; return dim(pal(L)[Math.floor(rnd(col + Math.floor(t * sp * 0.45 + rnd(col))) * pal(L).length)], d >= 0 && d < 0.3 ? 1 - d / 0.3 : 0); }
      case 8: { let v = 0, c = [0, 0, 0]; const all = ripples.concat([{ x: rnd(Math.floor(t / 2.4)) * 0.8 + 0.1, y: rnd(Math.floor(t / 2.4) + 9) * 0.5 + 0.25, t: Math.floor(t / 2.4) * 2.4 }]);
        for (const r of all) { const age = t - r.t; if (age > 1.8) continue; const d = Math.hypot((l.cx - r.x) * 2.2, l.cy - r.y), b = Math.max(0, 1 - Math.abs(d - age * sp * 0.9) * 7) * (1 - age / 1.8); if (b > v) { v = b; c = palAt(L, r.t * 0.37); } }
        return dim(c, v); }
      case 12: { const tp = Math.max(presses.get(l.code) || -9, rnd(l.code + Math.floor(t * 3)) > 0.965 ? Math.floor(t * 3) / 3 : -9); return dim(palAt(L, l.code * 0.13), Math.max(0, 1 - (t - tp) * sp * 1.2)); }
      case 9: { const col = Math.round(l.cx * 21), lvl = 0.25 + 0.65 * Math.abs(Math.sin(t * 5 + col * 0.9) * Math.sin(t * 1.7 + col * 0.3)); return 1 - l.cy < lvl ? hue(l.cx * 0.8) : [0, 0, 0]; }
      case 10: { const d = Math.hypot((l.cx - 0.5) * 2.2, l.cy - 0.5), p = (t * 1.4) % 1; return dim(hue(t * 0.1), Math.max(0, 1 - Math.abs(d - p * 1.3) * 5)); }
      default: return [0, 0, 0];
    }
  }
  const last = new Map();
  function tick() {
    if (document.hidden || !stage.isConnected) return;
    const t = performance.now() / 1000, b = st.brightness ? 0.3 + 0.7 * st.brightness / 9 : 0;
    for (const l of KL.leds) {
      const li = owner.get(l.code); let c = [0, 0, 0];
      if (li != null) c = colourOf(st.layers[li], l, t);
      if (l.kind === 'logo' && !st.logo) c = [0, 0, 0];
      const lit = Math.max(c[0], c[1], c[2]) * b > 14;
      const s = lit ? `rgb(${Math.round(c[0] * b)},${Math.round(c[1] * b)},${Math.round(c[2] * b)})` : '';
      if (last.get(l.code) !== s) { last.set(l.code, s); const el = els.get(l.code); el.classList.toggle('lit', lit); el.style.setProperty('--c', s || '#3a3f4d'); }
    }
  }
  timers.push(setInterval(tick, 45));

  // ------------------------------------------------------------- controls
  const profSeg = seg([1, 2, 3, 4, 5, 6].map((n) => [n, String(n)]), 0, async (p) => {
    if (p === st.profile || st.busy) return false;
    if (st.dirty && !await ask({ title: 'Discard your changes?', text: 'The changes you have not applied to the keyboard are lost.', ok: 'Discard' })) return false;
    load(p);
  });
  const status = h('span', { class: 'pill' }, '');
  const applyBtn = h('button', { class: 'btn primary', onclick: apply }, 'Apply to keyboard');
  const revertBtn = h('button', { class: 'btn', onclick: () => load(st.profile) }, 'Revert');
  const copySel = h('select', { onchange: async (e) => {
    const p = Number(e.target.value); e.target.value = ''; if (!p) return;
    try { setLayers(await api('light.peek', { profile: p }), true); toast(`Copied the design of profile ${p}. Apply to store it in profile ${st.profile}.`); } catch (err) { toast(err.message, true); }
  } }, h('option', { value: '' }, 'Copy from profile…'), [1, 2, 3, 4, 5, 6].map((n) => h('option', { value: n }, `Profile ${n}`)));
  const resetBtn = h('button', { class: 'btn warn', onclick: async () => {
    if (!await ask({ title: `Put profile ${st.profile} back to its factory design?`, why: 'Your own design for this profile is erased from the keyboard.', risk: 'caution', ok: 'Reset' })) return;
    await busy(async () => { adopt(await api('light.reset', { profile: st.profile })); toast(`Profile ${st.profile} is back to its factory design`); });
  } }, 'Factory default');
  const brightVal = h('b', { class: 'num', style: 'width:50px' }, '');
  let bt;
  // A change made here bumps gen, so a keyboard read already in flight is ignored, and holds the
  // polling off for a moment so a stale reading cannot pull the control back.
  let gen = 0, quietUntil = 0;
  const touched = (ms = 1500) => { gen++; quietUntil = Math.max(quietUntil, performance.now() + ms); };
  const bright = h('input', { type: 'range', min: 0, max: 9, step: 1, oninput: (e) => {
    st.brightness = Number(e.target.value); drawBright(); touched(); clearTimeout(bt);
    bt = setTimeout(() => api('light.set', { what: 'brightness', value: st.brightness }).catch((err) => toast(err.message, true)).finally(() => touched(400)), 250);
  } });
  const drawBright = () => { brightVal.textContent = st.brightness ? `${st.brightness} of 9` : 'Off'; };
  const logoChk = h('input', { type: 'checkbox', onchange: async (e) => { st.logo = e.target.checked ? 1 : 0; touched(); try { await api('light.set', { what: 'logo', value: st.logo }); } catch (err) { toast(err.message, true); } finally { touched(400); } } });

  const selCount = h('span', { class: 'sub', style: 'margin:0' }, '');
  const groupBar = h('div', { class: 'kl-chips' }, h('span', { class: 'sub', style: 'margin:0 4px 0 0' }, 'Select'),
    KL.GROUPS.map(([name, codes]) => h('button', { class: 'kchip', onclick: (e) => { if (!(e.ctrlKey || e.shiftKey)) st.sel.clear(); codes.forEach((c) => st.sel.add(c)); drawSel(); } }, name)),
    h('button', { class: 'kchip', onclick: () => { st.sel = new Set(KL.leds.map((l) => l.code).filter((c) => !owner.has(c))); drawSel(); } }, 'Unlit'),
    h('button', { class: 'kchip', onclick: () => { st.sel = new Set(KL.leds.map((l) => l.code).filter((c) => !st.sel.has(c))); drawSel(); } }, 'Invert'),
    h('button', { class: 'kchip', onclick: () => { st.sel.clear(); drawSel(); } }, 'None'));

  const layerList = h('div', { class: 'kl-layers' });
  const editor = h('div', {});
  const layersCard = h('div', { class: 'card span5' }, h('h3', {}, 'Effect layers', selCount), layerList,
    h('div', { class: 'row', style: 'margin-top:10px' },
      h('button', { class: 'btn sm', onclick: () => { if (!st.sel.size) return toast('Select some keys or lights first', true); st.layers.push({ type: 11, speed: 2, clockwise: 1, direction: 3, colorMode: 2, colors: [[255, 255, 255]], keys: new Set() }); st.cur = st.layers.length - 1; assign(st.cur); } }, 'New layer from selection'),
      h('button', { class: 'btn sm', onclick: () => { if (!st.sel.size) return toast('Select some keys or lights first', true); for (const L of st.layers) st.sel.forEach((c) => L.keys.delete(c)); changed(); } }, 'Turn selection off')),
    h('div', { class: 'sub', style: 'margin-top:10px' }, 'Each layer runs one effect on its own set of lights. A light belongs to one layer at most; lights in no layer stay off.'));
  const editCard = h('div', { class: 'card span7' }, editor);
  const DESIGNS = {
    'One colour': () => [{ type: 11, colors: [[21, 141, 221]], keys: KL.GROUPS[0][1] }],
    'Rainbow': () => [{ type: 1, speed: 2, clockwise: 1, keys: KL.GROUPS[1][1] }, { type: 2, speed: 2, direction: 3, keys: nonKeys() }],
    'WASD and arrows': () => { const hot = [...KL.GROUPS[5][1], ...KL.GROUPS[6][1]]; return [{ type: 11, colors: [[255, 30, 60]], keys: hot }, { type: 11, colors: [[70, 80, 110]], keys: KL.GROUPS[1][1].filter((c) => !hot.includes(c)) }, { type: 4, speed: 1, colorMode: 2, colors: [[255, 30, 60]], keys: nonKeys() }]; },
    'Row gradient': () => { const ys = [...new Set(KL.leds.filter((l) => l.kind === 'key').map((l) => Math.floor(l.y)))].sort((a, b) => a - b); const rows = ys.map((y) => ({ type: 11, colors: [[0, 0, 0]], keys: KL.leds.filter((l) => l.kind === 'key' && Math.floor(l.y) === y).map((l) => l.code) })); rows.forEach((r, i) => { r.colors = [hue(0.52 + i * 0.07).map(Math.round)]; }); return [...rows, { type: 5, speed: 1, direction: 3, colorMode: 2, colors: [hue(0.52).map(Math.round), hue(0.9).map(Math.round)], keys: nonKeys() }]; },
    'Reactive': () => [{ type: 8, speed: 3, colorMode: 1, keys: KL.GROUPS[1][1] }, { type: 6, speed: 2, colorMode: 1, keys: nonKeys() }],
    'Rain': () => [{ type: 7, speed: 2, colorMode: 2, colors: [[40, 190, 255], [150, 80, 255]], keys: KL.GROUPS[1][1] }, { type: 11, colors: [[40, 190, 255]], keys: nonKeys() }],
  };
  const nonKeys = () => KL.leds.filter((l) => l.kind !== 'key').map((l) => l.code);
  const designBar = h('div', { class: 'kl-chips' }, h('span', { class: 'sub', style: 'margin:0 4px 0 0' }, 'Start from'),
    Object.entries(DESIGNS).map(([name, make]) => h('button', { class: 'kchip', onclick: () => { setLayers(make(), true); } }, name)));

  root.append(
    h('div', { class: 'toolbar' }, h('span', { class: 'sub', style: 'margin:0' }, 'Profile'), profSeg, status, h('span', { class: 'grow' }), copySel, resetBtn, revertBtn, applyBtn),
    stage,
    h('div', { class: 'kl-bars' }, groupBar, designBar),
    h('div', { class: 'grid' }, layersCard, editCard,
      h('div', { class: 'card span12' }, h('div', { class: 'row', style: 'gap:22px' },
        h('div', { class: 'row', style: 'flex:1;min-width:280px' }, h('span', {}, 'Brightness'), bright, brightVal),
        h('label', { class: 'chk' }, logoChk, 'Lid logo light'),
        h('button', { class: 'btn sm', onclick: () => act('tools.open', { id: 'lighting' }) }, 'Windows Dynamic Lighting')),
      h('div', { class: 'sub', style: 'margin-top:10px' }, 'Brightness and the logo switch take effect immediately. Layer changes are stored in the keyboard when you press Apply, and stay there without this app running. Fn + Space still cycles the six profiles.'))));

  // -------------------------------------------------------------- drawing
  function drawSel() {
    for (const [code, el] of els) el.classList.toggle('sel', st.sel.has(code));
    selCount.textContent = st.sel.size ? `${st.sel.size} selected` : 'nothing selected';
    drawEditorButtons();
  }
  function reindex() { owner = new Map(); st.layers.forEach((L, i) => L.keys.forEach((c) => owner.set(c, i))); }
  function changed() { st.dirty = true; reindex(); drawLayers(); drawEditor(); drawStatus(); }
  function drawStatus() {
    status.textContent = st.busy ? 'Talking to the keyboard…' : st.dirty ? 'Changes not applied yet' : 'Matches the keyboard';
    status.className = 'pill ' + (st.dirty ? 'warn' : 'ok');
    applyBtn.disabled = st.busy || !st.dirty; revertBtn.disabled = st.busy || !st.dirty; resetBtn.disabled = st.busy; copySel.disabled = st.busy;
  }
  const swatch = (L) => { const cap = KL_CAP[L.type].cap; const c = cap.includes('c') && L.colorMode === 2 && L.colors.length ? L.colors : KL_RAINBOW; const css = (x) => `rgb(${x.join(',')})`;
    return h('i', { class: 'kl-sw', style: `background:${c.length > 1 ? `linear-gradient(90deg, ${c.map(css).join(',')})` : css(c[0])}` }); };
  function hoverKeys(i) { hoverLayer = i; for (const [code, el] of els) el.classList.toggle('dimmed', i >= 0 && owner.get(code) !== i); }
  function drawLayers() {
    if (st.cur >= st.layers.length) st.cur = Math.max(0, st.layers.length - 1);
    layerList.replaceChildren(...st.layers.map((L, i) => h('div', { class: 'kl-layer' + (i === st.cur ? ' on' : ''), onclick: () => { st.cur = i; drawLayers(); drawEditor(); }, onmouseenter: () => hoverKeys(i), onmouseleave: () => hoverKeys(-1) },
      swatch(L), h('div', { class: 'grow' }, h('b', {}, KL_CAP[L.type].name), h('small', {}, L.keys.size ? `${L.keys.size} light${L.keys.size === 1 ? '' : 's'}` : 'no lights, will be dropped')),
      h('button', { class: 'btn sm', title: 'Select the lights in this layer', onclick: (e) => { e.stopPropagation(); st.sel = new Set(L.keys); drawSel(); } }, 'Select'),
      h('button', { class: 'btn sm danger', title: 'Delete this layer (its lights turn off)', onclick: (e) => { e.stopPropagation(); st.layers.splice(i, 1); hoverKeys(-1); changed(); } }, '✕'))));
    if (!st.layers.length) layerList.append(h('div', { class: 'sub' }, 'No layers. Select lights on the model and create one.'));
  }
  let assignBtn = null;
  function drawEditorButtons() { if (assignBtn) { assignBtn.textContent = st.sel.size ? `Move ${st.sel.size} selected into this layer` : 'Select lights to add them here'; assignBtn.disabled = !st.sel.size; } }
  function assign(i) { for (const L of st.layers) st.sel.forEach((c) => L.keys.delete(c)); st.sel.forEach((c) => st.layers[i].keys.add(c)); changed(); }
  const toHex = (c) => '#' + c.map((v) => v.toString(16).padStart(2, '0')).join('');
  const fromHex = (s) => [1, 3, 5].map((i) => parseInt(s.slice(i, i + 2), 16));
  function drawEditor() {
    const L = st.layers[st.cur];
    if (!L) { assignBtn = null; return editor.replaceChildren(h('h3', {}, 'Effect'), h('div', { class: 'sub' }, 'Pick or create a layer to edit its effect.')); }
    const cap = KL_CAP[L.type].cap, set = (k, v) => { L[k] = v; changed(); };
    const line = (label, ...c) => h('div', { class: 'row kl-line' }, h('span', { class: 'kl-lab' }, label), ...c);
    assignBtn = h('button', { class: 'btn sm', onclick: () => assign(st.cur) }, '');
    const parts = [h('h3', {}, `Layer ${st.cur + 1} effect`),
      line('Effect', h('select', { onchange: (e) => { L.type = Number(e.target.value); const nc = KL_CAP[L.type].cap; if (nc.includes('c') && !nc.includes('r')) { L.colorMode = 2; L.colors = [L.colors[0] || [21, 141, 221]]; } if (!L.speed) L.speed = 2; if (!L.direction) L.direction = 3; if (!L.clockwise) L.clockwise = 1; changed(); } },
        KL_FX.map(([id, name]) => h('option', { value: id, selected: id === L.type }, name)))),
      h('div', { class: 'sub', style: 'margin:0 0 10px 86px' }, KL_CAP[L.type].about)];
    if (cap.includes('s')) parts.push(line('Speed', seg([[1, 'Slow'], [2, 'Medium'], [3, 'Fast']], L.speed, (v) => { set('speed', v); })));
    if (cap.includes('d')) parts.push(line('Direction', seg([[4, '← Left'], [3, 'Right →'], [1, '↑ Up'], [2, '↓ Down']], L.direction, (v) => { set('direction', v); })));
    if (cap.includes('w')) parts.push(line('Spin', seg([[1, 'Clockwise'], [2, 'Counter-clockwise']], L.clockwise, (v) => { set('clockwise', v); })));
    if (cap.includes('c')) {
      const random = cap.includes('r') && L.colorMode !== 2, max = L.type === 11 ? 1 : 4;
      if (cap.includes('r')) parts.push(line('Colours', seg([[1, 'Random'], [2, 'My colours']], random ? 1 : 2, (v) => { L.colorMode = v; if (v === 2 && !L.colors.length) L.colors = [[255, 40, 90], [40, 190, 255]]; changed(); })));
      if (!random) parts.push(line(cap.includes('r') ? '' : 'Colour',
        L.colors.map((c, i) => h('span', { class: 'kl-col' },
          h('input', { type: 'color', value: toHex(c), oninput: (e) => { L.colors[i] = fromHex(e.target.value); st.dirty = true; drawStatus(); }, onchange: () => changed() }),
          L.colors.length > 1 ? h('button', { class: 'kl-x', title: 'Remove this colour', onclick: () => { L.colors.splice(i, 1); changed(); } }, '✕') : null)),
        L.colors.length < max ? h('button', { class: 'btn sm', onclick: () => { L.colors.push([255, 255, 255]); changed(); } }, 'Add colour') : null,
        h('span', { class: 'kl-quick' }, [[255, 255, 255], [255, 30, 60], [255, 140, 0], [255, 220, 0], [40, 255, 140], [40, 190, 255], [60, 80, 255], [170, 70, 255], [255, 60, 200]].map((c) =>
          h('button', { style: `background:rgb(${c.join(',')})`, title: 'Use this colour', onclick: () => { L.colors[L.colors.length - 1] = c; changed(); } })))));
    }
    if (cap.includes('a')) parts.push(h('div', { class: 'note' }, h('span', {}, 'Audio effects only move while Lenovo’s own software (Legion Space) streams sound levels to the keyboard. Without it the lights stay dark.')));
    parts.push(h('div', { class: 'row', style: 'margin-top:12px' }, assignBtn));
    editor.replaceChildren(...parts); drawEditorButtons();
  }

  // ------------------------------------------------------- state exchange
  function setLayers(effects, dirty) {
    st.layers = effects.filter((e) => KL_CAP[e.type]).map((e) => ({ type: e.type, speed: e.speed || 2, clockwise: e.clockwise || 1, direction: e.direction || 3, colorMode: e.colorMode ?? (e.colors && e.colors.length ? 2 : 1), colors: (e.colors || []).map((c) => c.slice()), keys: new Set(e.keys) }));
    // one owner per light: later layers win, like a fresh assignment would
    const seen = new Set(); for (let i = st.layers.length - 1; i >= 0; i--) for (const c of [...st.layers[i].keys]) { if (seen.has(c) || !KL.byCode.has(c)) st.layers[i].keys.delete(c); else seen.add(c); }
    st.cur = 0; st.dirty = !!dirty; reindex(); drawLayers(); drawEditor(); drawStatus();
  }
  function adopt(s) {
    st.profile = s.profile; st.brightness = s.brightness; st.logo = s.logo;
    profSeg.set(st.profile); bright.value = st.brightness; drawBright(); logoChk.checked = !!st.logo;
    setLayers(s.effects || [], false);
  }
  async function busy(fn) { st.busy = true; gen++; drawStatus(); try { await fn(); } catch (e) { toast(e.message, true); } finally { st.busy = false; gen++; drawStatus(); } }
  async function load(profile) {
    await busy(async () => {
      const s = await api('light.load', profile ? { profile } : {});
      if (!s.supported) { root.replaceChildren(h('div', { class: 'empty' }, 'No controllable keyboard lighting was found on this machine.')); return; }
      st.sel.clear(); adopt(s); drawSel();
    });
  }
  async function apply() {
    const effects = st.layers.filter((L) => L.keys.size).map((L) => ({ type: L.type, speed: L.speed, clockwise: L.clockwise, direction: L.direction, colorMode: L.colorMode, colors: L.colors, keys: [...L.keys] }));
    if (!effects.length) return toast('Put at least one light in a layer first. To switch everything off, set brightness to Off.', true);
    await busy(async () => {
      const s = await api('light.apply', { profile: st.profile, effects });
      adopt(s);
      toast(s.verified ? `Stored in profile ${st.profile}` : 'Sent, but the keyboard reports a different design than the one sent', !s.verified);
    });
  }
  // Fn + Space and the other keyboard shortcuts change the lights without telling the app, so read
  // the keyboard again while this page is showing and follow what it reports.
  let toldProfile = 0;
  async function follow() {
    const idle = () => !st.busy && performance.now() >= quietUntil && stage.isConnected;
    if (!idle()) return;
    const g = gen, s = await api('light.get');
    if (g !== gen || !idle() || !s || !s.supported) return;
    if (s.brightness >= 0 && s.brightness <= 9 && s.brightness !== st.brightness) { st.brightness = s.brightness; bright.value = s.brightness; drawBright(); }
    if ((s.logo === 0 || s.logo === 1) && s.logo !== st.logo) { st.logo = s.logo; logoChk.checked = !!s.logo; }
    if (s.profile >= 1 && s.profile <= 6 && s.profile !== st.profile) {
      if (!st.dirty) { toldProfile = 0; await load(); }
      else if (toldProfile !== s.profile) { toldProfile = s.profile; toast(`The keyboard switched to profile ${s.profile}. Your changes not yet applied are still for profile ${st.profile}.`); }
    } else toldProfile = 0;
  }

  drawSel(); drawStatus(); drawBright();
  const first = load();
  every(1500, follow);
  return first;
}
