'use strict';
/* The desk: the laptop with everything connected to it laid out around it.
   USB devices sit beside the side they are plugged into, with a cable to the
   exact port once you have said which one it is. Whatever is in the headphone
   jack sits on the right, cabled to it. Bluetooth devices sit along the front. The touchpad, keyboard, screen, camera and speakers are parts of
   the model. Click anything to pick it; drag the background to look around.
   The view zooms and shifts by itself so the lid and every device stay in the frame. */

// Desk size, where the back-left corner of the laptop (460 x 300) sits on it, the line Bluetooth devices
// sit on, and how far in front of it a second row stands when there are many.
const DESK = { W: 1040, H: 616, LX: 290, LY: 130, BT_Y: 564, BT_ROW: 96 };

// The USB ports of the case, taken from the chassis so the two never disagree.
const DESK_SPOTS = ['left', 'right'].flatMap((side) => {
  const usb = LAP_PORTS[side].map(([top, len, type], i) => ({ id: side[0] + i, side, top, len, type })).filter((p) => /^usb/.test(p.type));
  return usb.map((p) => {
    const twins = usb.filter((q) => q.type === p.type), name = p.type === 'usbc' ? 'USB-C' : 'USB-A';
    const where = twins.length > 1 ? (p === twins[0] ? 'back' : 'front') : '';
    return { ...p, x: DESK.LX + (side === 'left' ? 0 : 460), y: DESK.LY + 6 + p.top + p.len / 2,
      label: `${side === 'left' ? 'Left' : 'Right'} ${name}${where ? ', ' + where : ''}`,           // Left USB-C, back
      long: `the ${side} ${name} port${where ? ` nearer the ${where}` : ''}` };                     // the left USB-C port nearer the back
  });
});

// A closed smooth outline through [x, y] points (Catmull-Rom), as SVG path data.
function smoothPath(pts) {
  const n = pts.length, p = (i) => pts[(i + n) % n], f = (v) => v.toFixed(2);
  let d = `M${f(pts[0][0])} ${f(pts[0][1])}`;
  for (let i = 0; i < n; i++) {
    const a = p(i - 1), b = p(i), c = p(i + 1), e = p(i + 2);
    d += `C${f(b[0] + (c[0] - a[0]) / 6)} ${f(b[1] + (c[1] - a[1]) / 6)} ${f(c[0] - (e[0] - b[0]) / 6)} ${f(c[1] - (e[1] - b[1]) / 6)} ${f(c[0])} ${f(c[1])}`;
  }
  return d + 'Z';
}
const mirrorHalf = (half, w) => [...half, ...half.slice(1, -1).reverse().map(([x, y]) => [w - x, y])];

// The game controller seen from above, on its 112 x 78 footprint: the left half of the outline, from the middle of the
// back edge round to the middle of the front, as [x, y] where it meets the desk and [x, y] at the face plate, whose
// grips stop short because they curve down towards the desk. The bumpers stick out along the back edge.
const PAD_EDGE = [
  [56, 2.2, 56, 3.6], [38, 2.3, 38, 3.7], [21.7, 4.9, 22.2, 6.2], [14.8, 9.5, 15.8, 10.6], [11.3, 15.9, 12.6, 16.6], [9, 25.2, 10.5, 25.4],
  [6, 36.8, 8, 36.6], [3.1, 47.3, 5.6, 46.6], [0.8, 57.8, 4, 55.6], [0.1, 65.9, 4, 62], [1.4, 71.7, 5.2, 66.2], [5.5, 76.3, 8, 69],
  [11.3, 77.9, 12.2, 69.8], [15.9, 75.8, 15.6, 68.4], [21.7, 67.6, 20.6, 63.4], [27.5, 60.1, 26.4, 58], [32.2, 56.4, 31.6, 54.8], [38, 55.2, 38, 53.8], [56, 55, 56, 53.6],
];
const PAD_BUMPER = [[16.9, 7.6], [20.6, 3.4], [26.4, 0.8], [32.2, 0], [35.7, 0.3], [37.4, 1.4], [38, 2.9], [32.2, 4.3], [24, 6], [18.2, 7.8]];
const PAD_BUMPERS = smoothPath(PAD_BUMPER) + smoothPath(PAD_BUMPER.map(([x, y]) => [112 - x, y]));
let padFaces = 0;   // each face plate gets its own gradient id
// One slice of the controller at height t (0 at the desk, 1 at the face plate), as SVG markup.
function padSlice(t) {
  const f = t * t, edge = smoothPath(mirrorHalf(PAD_EDGE.map(([x, y, X, Y]) => [x + (X - x) * f, y + (Y - y) * f]), 112));
  if (t < 1) return (t > 0.35 && t < 0.8 ? `<path class="bump" d="${PAD_BUMPERS}"/>` : '') + `<path class="wall" d="${edge}"/>`;
  const id = 'pad-face-' + ++padFaces;
  return `<defs><linearGradient id="${id}" x1="0" y1="0" x2=".55" y2="1"><stop offset="0" stop-color="#30343e"/><stop offset=".45" stop-color="#1c1f26"/><stop offset="1" stop-color="#121419"/></linearGradient></defs>`
    + `<path class="face" fill="url(#${id})" d="${edge}"/>`;
}

// The headphone jack, on the right side of the case.
const DESK_JACK = (() => {
  const [top, len] = LAP_PORTS.right.find((p) => p[2] === 'jack');
  return { x: DESK.LX + 460, y: DESK.LY + 6 + top + len / 2, len };
})();

// w, h: footprint on the desk. z: height. dome: how much the shape narrows towards the top. step: height of one slice (3).
// shape(t): SVG markup for the slice at height t, drawn on a w x h grid, in place of a rounded box.
// plug: it sits in the port itself, without a cable. glyph: generic block with a symbol on top.
const DESK_KINDS = {
  mouse: { w: 50, h: 84, z: 22, dome: 0.3, type: 'Mouse' },
  keyboard: { w: 216, h: 78, z: 9, type: 'Keyboard' },
  phone: { w: 124, h: 62, z: 6, type: 'Phone' },
  drive: { w: 74, h: 104, z: 12, type: 'Drive' },
  gamepad: { w: 112, h: 78, z: 15, step: 1, shape: padSlice, type: 'Game controller' },
  buds: { w: 56, h: 46, z: 20, dome: 0.2, type: 'Earbuds' },
  speaker: { w: 60, h: 60, z: 48, type: 'Speaker' },
  watch: { w: 40, h: 44, z: 9, type: 'Watch' },
  dongle: { w: 26, h: 14, z: 7, plug: true, type: 'Wireless receiver' },
  stick: { w: 48, h: 17, z: 7, plug: true, type: 'USB stick' },
  monitor: { w: 250, h: 44, z: 150, type: 'Display' },
  headset: { w: 60, h: 60, z: 14, type: 'Headphones', glyph: '<path d="M5 14v-2a7 7 0 0 1 14 0v2"/><rect x="3.5" y="13" width="4" height="6.5" rx="1.5"/><rect x="16.5" y="13" width="4" height="6.5" rx="1.5"/>' },
  camera: { w: 60, h: 50, z: 22, type: 'Camera', glyph: '<rect x="3" y="7" width="18" height="12" rx="2.5"/><circle cx="12" cy="13" r="3.2"/><path d="M8 7l1.5-2.5h5L16 7"/>' },
  printer: { w: 100, h: 76, z: 34, type: 'Printer', glyph: '<path d="M7 9V4h10v5"/><rect x="4" y="9" width="16" height="8" rx="2"/><path d="M7 14h10v6H7z"/>' },
  hub: { w: 116, h: 46, z: 11, type: 'Hub or dock', glyph: '<rect x="3" y="9" width="18" height="6" rx="2"/><path d="M7.5 12h.01M12 12h.01M16.5 12h.01"/>' },
  audio: { w: 60, h: 56, z: 16, type: 'Audio device', glyph: '<path d="M4 10v4h3l4 3.5v-11L7 10z"/><path d="M15 9.5a3.5 3.5 0 0 1 0 5M17.5 7a7 7 0 0 1 0 10"/>' },
  computer: { w: 70, h: 56, z: 12, type: 'Computer', glyph: '<rect x="5" y="5" width="14" height="10" rx="1.5"/><path d="M3 19h18"/>' },
  usb: { w: 62, h: 48, z: 13, type: 'USB device', glyph: '<path d="M12 3v15"/><path d="M9.5 5.5 12 3l2.5 2.5"/><circle cx="12" cy="20" r="2"/><path d="M12 14l-4-2.5V9"/><path d="M12 16l4-2.5V11"/>' },
  bt: { w: 56, h: 56, z: 13, type: 'Bluetooth device', glyph: '<path d="M7 7.5 17 16l-5 4V4l5 4-10 8.5"/>' },
};

// What a device is, from what Windows says about it. conn: 'usb' or 'bt'.
function deskKind(d, conn) {
  const n = d.name || '';
  if (conn === 'bt' && d.cod) {   // Bluetooth class of device: major class in bits 8-12, minor in bits 2-7
    const major = (d.cod >> 8) & 31, minor = (d.cod >> 2) & 63;
    if (major === 1) return 'computer';
    if (major === 2) return 'phone';
    if (major === 5) return (minor & 15) === 1 || (minor & 15) === 2 ? 'gamepad' : (minor >> 4) === 2 ? 'mouse' : (minor >> 4) ? 'keyboard' : 'bt';
    if (major === 7) return 'watch';
    if (major === 4) return /speaker|sound|boom/i.test(n) || minor === 5 ? 'speaker' : /bud|pod|ear|air/i.test(n) ? 'buds' : minor === 1 || minor === 2 || minor === 6 ? 'headset' : 'audio';
  }
  const rules = [
    [/receiver|dongle|unifying/i, 'dongle'], [/mouse|trackball/i, 'mouse'], [/keyboard|keypad/i, 'keyboard'],
    [/controller|gamepad|joystick|xbox|dualsense|dualshock|joy-?con/i, 'gamepad'], [/buds|airpods|earbud|earphone/i, 'buds'],
    [/headphone|headset/i, 'headset'], [/speaker|soundbar|boom/i, 'speaker'], [/watch|\bband\b/i, 'watch'],
    [/flash|pendrive|thumb|datatraveler|cruzer/i, 'stick'], [/mass storage|disk|ssd|hdd|storage|card reader/i, 'drive'],
    [/\bhub\b|dock/i, 'hub'], [/cam/i, 'camera'], [/print/i, 'printer'], [/phone|galaxy|pixel|iphone|redmi|oneplus/i, 'phone'],
  ];
  for (const [re, kind] of rules) if (re.test(n)) return kind;
  if (d.cls === 'WPD') return 'phone';
  if (d.cls === 'DiskDrive') return 'drive';
  if (d.cls === 'Camera' || d.cls === 'Image') return 'camera';
  if (d.cls === 'Keyboard') return 'keyboard';
  if (d.cls === 'Mouse') return 'mouse';
  return conn === 'bt' ? 'bt' : 'usb';
}

// Finger positions on the 142 x 92 touchpad for each gesture: [x, y] taps, [x, y, dx, dy] strokes.
const PAD_DEMOS = {
  tap: [[71, 44]],
  twoTap: [[60, 46], [84, 42]],
  tapDrag: [[40, 48, 58, 0]],
  corner: [[122, 76]],
  speed: [[26, 60, 88, -28]],
  pan: [[60, 26, 0, 38], [84, 22, 0, 38]],
  panUp: [[60, 64, 0, -38], [84, 60, 0, -38]],
  zoom: [[62, 52, -24, 16], [80, 40, 24, -16]],
  swipe3: [[36, 50, 46, 0], [58, 44, 46, 0], [80, 50, 46, 0]],
  tap3: [[50, 50], [71, 42], [92, 50]],
  swipe4: [[28, 52, 46, 0], [48, 44, 46, 0], [68, 42, 46, 0], [88, 50, 46, 0]],
  tap4: [[40, 52], [60, 42], [82, 42], [102, 52]],
};

function buildDesk({ onPick }) {
  const NS = 'http://www.w3.org/2000/svg';
  const HINT = 'Click a device, the touchpad or the keyboard to see its settings. Drag the background to look around.';
  const C = laptopChassis();
  const pickable = (el, id, tip) => { el.dataset.pick = id; el.dataset.tip = tip; return el; };
  pickable(C.touchpad, 'touchpad', 'Touchpad'); pickable(C.keyboard, 'keyboard', 'Keyboard'); pickable(C.lid, 'display', 'Display');
  pickable(C.cam, 'camera', 'Camera'); pickable(C.grille, 'audio', 'Speakers and microphone');

  // fingers that act out a touchpad gesture, and the right-click corner
  const fingers = [0, 1, 2, 3].map(() => h('i', { class: 'fg' }));
  const zone = h('i', { class: 'fg-zone' });
  C.touchpad.append(zone, ...fingers);

  // the laptop's own screen keeps count
  const nUsb = h('b', {}, '–'), nBt = h('b', {}, '–'), btWord = h('span', {}, 'on Bluetooth');
  C.screen.append(h('div', { class: 'dv-scr usb' }, nUsb, h('span', {}, 'plugged in')), h('div', { class: 'dv-scr bt' }, nBt, btWord));

  const cables = document.createElementNS(NS, 'svg');
  cables.setAttribute('class', 'dv-cables'); cables.setAttribute('viewBox', `0 0 ${DESK.W} ${DESK.H}`);
  const spotEls = new Map(DESK_SPOTS.map((s) => [s.id, h('i', { class: `dv-spot ${s.side}`, style: `left:${s.x}px;top:${s.y}px;--len:${s.len + 2}px` })]));
  spotEls.set('jack', h('i', { class: 'dv-spot right jack', style: `left:${DESK_JACK.x}px;top:${DESK_JACK.y}px;--len:${DESK_JACK.len + 2}px` }));
  const tray = h('i', { class: 'dv-tray' });   // the strip Bluetooth devices sit on
  const desk = h('div', { class: 'dv-desk' }, h('i', { class: 'dv-mat' }), tray, cables, C.model, [...spotEls.values()]);
  desk.style.cssText = `width:${DESK.W}px;height:${DESK.H}px;margin:${-DESK.H / 2}px 0 0 ${-DESK.W / 2}px`;
  C.model.style.left = DESK.LX + 'px'; C.model.style.top = DESK.LY + 'px';

  const info = h('div', { class: 'kl-info' }, HINT);
  const busy = h('div', { class: 'dv-busy' });
  let placed = [], trayHalf = 0, trayFront = 0, busyText = '', noteText = '';
  const showNote = () => { busy.replaceChildren(busyText ? h('span', { class: 'spin' }) : null, busyText || noteText); };

  // ---- the view: two angles, and what has to stay in the frame ---------------
  const view = { rx: 57, rz: -12, frame: 'all', zoom: 1, px: 0, py: 0 };   // frame 'ports' leaves the Bluetooth row and the displays out, to get closer; zoom is the wheel's factor on top of the fit; px, py the right button's shift
  const PERSPECTIVE = 1700, EDGE = { side: 18, top: 16, bottom: 36 };   // same 1700 as the stylesheet; the bottom keeps clear of the hint

  // Desk points [x, y, z, name tag reach to the left, to the right, upwards] measured from the middle of the desk.
  function framePoints() {
    const L = DESK.LX, T = DESK.LY, pts = [[L, T, 0], [L + 460, T, 0], [L, T + 300, 0], [L + 460, T + 300, 0], [L, T + 300, 40], [L + 460, T + 300, 40],
      [L, T - 62, 290], [L + 460, T - 62, 290]];   // the last two: the top corners of the open lid
    for (const p of placed) {
      if (view.frame === 'ports' && p.it.conn !== 'usb' && p.it.conn !== 'jack') continue;
      const K = DESK_KINDS[p.it.kind], w = K.w / 2, d = K.h / 2, base = p.z || 0, top = base + (p.it.kind === 'monitor' ? 178 : K.z), bt = p.it.conn === 'bt';
      // the name tag, as .dv-tag draws it: centred, or growing away from the laptop for what sits beside it
      const tag = Math.min(212, 24 + p.it.name.length * 6.6), tl = p.side === 'left' ? tag - 22 : p.side === 'right' ? 22 : tag / 2;
      pts.push([p.x - w, p.y - d, 0], [p.x + w, p.y - d, 0], [p.x - w, p.y + d, 0], [p.x + w, p.y + d, 0], [p.x - w, p.y - d, top], [p.x + w, p.y - d, top], [p.x - w, p.y + d, top], [p.x + w, p.y + d, top],
        [p.x, p.y, base + K.z + (bt ? 4 : 10), tl, tag - tl, bt ? 32 : 38]);
    }
    if (trayHalf && view.frame !== 'ports') pts.push([DESK.W / 2 - trayHalf, trayFront, 0], [DESK.W / 2 + trayHalf, trayFront, 0]);
    return pts.map(([x, y, z, l = 0, r = 0, up = 0]) => [x - DESK.W / 2, y - DESK.H / 2, z, l, r, up]);
  }

  // Works out where those points land on screen, the same way the stylesheet moves the desk (shift, zoom,
  // tilt, turn, then perspective), and picks the largest zoom and the shift that keep them all inside.
  function fitView() {
    const W = stage.clientWidth, H = stage.clientHeight;
    if (!W || !H) return;
    const r = Math.PI / 180, cz = Math.cos(view.rz * r), sz = Math.sin(view.rz * r), cx = Math.cos(view.rx * r), sx = Math.sin(view.rx * r);
    const pts = framePoints().map(([x, y, z, tl, tr, up]) => { const y1 = x * sz + y * cz; return [x * cz - y * sz, y1 * cx - z * sx, y1 * sx + z * cx, tl, tr, up]; });
    const ox = W / 2, oy = H * 0.3;
    const box = (s, mx, my) => {
      let l = 1e9, rt = -1e9, t = 1e9, b = -1e9;
      for (const [x, y, z, tl, tr, up] of pts) {
        const f = PERSPECTIVE / (PERSPECTIVE - s * z), px = ox + (mx + s * x - ox) * f, py = oy + (my + s * y - oy) * f;
        l = Math.min(l, px - tl); rt = Math.max(rt, px + tr); t = Math.min(t, py - up); b = Math.max(b, py);
      }
      return [l, rt, t, b];
    };
    const place = (s) => {
      let mx = W / 2, my = H / 2, b;
      for (let i = 0; i < 4; i++) { b = box(s, mx, my); mx += W / 2 - (b[0] + b[1]) / 2; my += (EDGE.top + H - EDGE.bottom) / 2 - (b[2] + b[3]) / 2; }
      b = box(s, mx, my);
      return { mx, my, ok: b[1] - b[0] <= W - 2 * EDGE.side && b[3] - b[2] <= H - EDGE.top - EDGE.bottom };
    };
    let lo = 0.25, hi = 1.1;
    if (place(hi).ok) lo = hi;
    else for (let i = 0; i < 12; i++) { const mid = (lo + hi) / 2; if (place(mid).ok) lo = mid; else hi = mid; }
    const at = place(lo);
    desk.style.setProperty('--zoom', (lo * view.zoom).toFixed(4));
    desk.style.setProperty('--tx', (at.mx - W / 2 + view.px).toFixed(1) + 'px'); desk.style.setProperty('--ty', (at.my - H / 2 + view.py).toFixed(1) + 'px');
  }
  const setView = (v) => {
    Object.assign(view, v);
    desk.style.setProperty('--rx', view.rx + 'deg'); desk.style.setProperty('--rz', view.rz + 'deg');
    stage.classList.toggle('ports', view.frame === 'ports');
    fitView();
  };
  const viewBtn = (label, v) => h('button', { class: 'btn sm', onclick: () => setView({ ...v, zoom: 1, px: 0, py: 0 }) }, label);
  const stage = h('div', { class: 'dv-stage' }, desk, busy, info,
    h('div', { class: 'kl-views' }, viewBtn('Angled', { rx: 57, rz: -12, frame: 'all' }), viewBtn('Top', { rx: 0, rz: 0, frame: 'all' }),
      viewBtn('Left ports', { rx: 68, rz: -58, frame: 'ports' }), viewBtn('Right ports', { rx: 68, rz: 58, frame: 'ports' })));
  setView({});
  lapWheelZoom(stage, () => view.zoom, (z) => setView({ zoom: z, px: view.px * z / view.zoom, py: view.py * z / view.zoom }), 0.6, 2.6);
  lapRightPan(stage, () => [view.px, view.py], (x, y) => setView({ px: x, py: y }), () => view.zoom);
  // the first fit happens without the glide, later ones (a new device, another view) move smoothly
  new ResizeObserver(() => { fitView(); if (stage.clientWidth) requestAnimationFrame(() => stage.classList.add('live')); }).observe(stage);

  // ---- looking around and picking -----------------------------------------
  let drag = null;
  stage.addEventListener('pointerdown', (e) => {
    if (e.button !== 0 || e.target.closest('.kl-views')) return;
    drag = { x: e.clientX, y: e.clientY, moved: false, hit: e.target.closest('[data-pick]') };
    stage.setPointerCapture(e.pointerId);
  });
  stage.addEventListener('pointermove', (e) => {
    if (!drag) return;
    const dx = e.clientX - drag.x, dy = e.clientY - drag.y;
    if (!drag.moved && Math.abs(dx) + Math.abs(dy) < 5) return;
    drag.moved = true; drag.x = e.clientX; drag.y = e.clientY; stage.classList.add('grabbing');
    setView({ rz: view.rz + dx * 0.35, rx: Math.max(0, Math.min(82, view.rx - dy * 0.3)) });
  });
  const endDrag = (e) => {
    if (drag && !drag.moved && drag.hit && e.type === 'pointerup') onPick(drag.hit.dataset.pick);
    drag = null; stage.classList.remove('grabbing');
  };
  stage.addEventListener('pointerup', endDrag); stage.addEventListener('pointercancel', endDrag);
  desk.addEventListener('mouseover', (e) => { const p = e.target.closest('[data-pick]'); info.textContent = p ? p.dataset.tip : HINT; });
  desk.addEventListener('mouseleave', () => { info.textContent = HINT; });

  // ---- devices --------------------------------------------------------------
  const TOPS = {
    mouse: () => [h('i', { class: 'm-split' }), h('i', { class: 'm-wheel' })],
    phone: () => [h('i', { class: 'p-screen' }), h('i', { class: 'p-cam' })],
    keyboard: () => [h('i', { class: 'x-keys' })],
    drive: () => [h('i', { class: 'd-band' }), h('i', { class: 'led' })],
    gamepad: () => {
      const stick = (side) => h('div', { class: 'g-stick ' + side }, h('i'), h('i'), h('i'), h('i'));   // the well, then the stem and the cap rising from it
      return [h('i', { class: 'g-guide' }), h('i', { class: 'g-mini view' }), h('i', { class: 'g-mini menu' }), h('i', { class: 'g-mini share' }),
        stick('l'), stick('r'), h('i', { class: 'g-dpad' }), ...['y', 'x', 'b', 'a'].map((k) => h('i', { class: 'g-key ' + k }, k.toUpperCase()))];
    },
    buds: () => [h('i', { class: 'b-seam' }), h('i', { class: 'led' })],
    speaker: () => [h('i', { class: 's-cone' })],
    watch: () => [h('i', { class: 'w-face' })],
    dongle: () => [h('i', { class: 'u-metal' }), h('i', { class: 'led' })],
    stick: () => [h('i', { class: 'u-metal' }), h('i', { class: 'led' })],
  };
  // An extruded shape: thin slices stacked from the desk up, the last one carrying the detail.
  function solid(kind) {
    const K = DESK_KINDS[kind], n = Math.max(2, Math.ceil(K.z / (K.step || 3))), out = [];
    for (let j = 0; j < n; j++) {
      const t = j / (n - 1), last = j === n - 1;
      const kids = last ? (K.glyph ? lapSvg('0 0 24 24', 'dv-glyph', K.glyph) : TOPS[kind] ? TOPS[kind]() : null) : null;
      const shape = K.shape ? lapSvg(`0 0 ${K.w} ${K.h}`, 'sl-shape', K.shape(t)) : null;
      out.push(h(last ? 'div' : 'i', { class: 'sl' + (last ? ' top' : '') + (shape ? ' shaped' : ''), style: `--t:${t.toFixed(2)};transform:translateZ(${(1.5 + t * K.z).toFixed(1)}px) scale(${(1 - (K.dome || 0) * t * t).toFixed(3)})` }, shape, kids));
    }
    return out;
  }
  function deviceEl(p) {
    const it = p.it, K = DESK_KINDS[it.kind];
    const body = it.kind === 'monitor'
      ? [h('i', { class: 'mon-foot' }), h('i', { class: 'mon-neck' }), h('div', { class: 'mon-panel' }, h('i', { class: 'mon-scr' }))]
      : h('div', { class: 'dv-body' }, solid(it.kind));
    const el = h('div', { class: `dv-dev k-${it.kind} ${it.conn}` + (K.glyph ? ' block' : '') + (it.live === false ? ' idle' : '') + (it.ok === false ? ' bad' : '') + (p.flip ? ' flip' : '') + (p.side ? ' t' + p.side[0] : ''),
      style: `left:${p.x}px;top:${p.y}px;--w:${K.w}px;--h:${K.h}px;--z:${K.z}px;--base:${p.z || 0}px;--rot:${p.rot || 0}deg` },
      h('i', { class: 'dv-glow' }), body, h('div', { class: 'dv-tag' }, h('span', {}, it.name)));
    return pickable(el, it.id, it.tip || it.name);
  }

  // Where everything goes. spots maps a Windows port number to one of DESK_SPOTS.
  function arrange(items, spots) {
    const out = [], sides = { left: [], right: [] }, loose = [];
    for (const it of items.filter((x) => x.conn === 'jack')) sides.right.push({ it, spot: null, jack: true });
    for (const it of items.filter((x) => x.conn === 'usb')) {
      const K = DESK_KINDS[it.kind], spot = DESK_SPOTS.find((s) => s.id === spots[it.port]) || null;
      if (spot && K.plug) { const s = spot.side === 'left' ? -1 : 1; out.push({ it, spot, side: spot.side, x: spot.x + s * (K.w / 2 + 1), y: spot.y, z: 5, flip: s > 0, direct: true }); }
      else if (spot) sides[spot.side].push({ it, spot });
      else loose.push({ it, spot: null });
    }
    for (const p of loose) {   // port not known yet: a mouse goes on the right, the rest wherever there is room
      const side = p.it.kind === 'mouse' ? (sides.right.length <= sides.left.length + 1 ? 'right' : 'left') : (sides.left.length <= sides.right.length ? 'left' : 'right');
      sides[side].push(p);
    }
    for (const side of ['left', 'right']) {
      const at = (p) => (p.spot ? p.spot.y : p.jack ? 2e4 : 1e4);   // the jack is the frontmost port on its side, so it goes in front, even of a USB device whose port is unknown
      const list = sides[side].sort((a, b) => at(a) - at(b)), n = list.length;
      const gap = n > 1 ? Math.min(180, 300 / (n - 1)) : 0;   // far enough apart that one name tag does not cover the device behind it
      list.forEach((p, i) => {
        const K = DESK_KINDS[p.it.kind], away = Math.max(118 + (n > 2 && i % 2 ? 64 : 0), K.w / 2 + 46);
        out.push({ ...p, side, x: side === 'left' ? DESK.LX - away : DESK.LX + 460 + away, y: DESK.LY + 150 + (i - (n - 1) / 2) * gap, rot: [-7, 5, -3, 8][i % 4] * (side === 'left' ? 1 : -1) });
      });
    }
    const bt = items.filter((x) => x.conn === 'bt').sort((a, b) => (b.live ? 1 : 0) - (a.live ? 1 : 0) || a.name.localeCompare(b.name));
    // up to four in one row; more than that stand in two staggered rows, which leaves each name twice the room
    const shown = bt.slice(0, 7), gap = Math.min(215, 860 / Math.max(1, shown.length)), rows = shown.length > 4 ? 2 : 1;
    shown.forEach((it, i) => out.push({ it, x: DESK.W / 2 + (i - (shown.length - 1) / 2) * gap, y: DESK.BT_Y + (rows > 1 && i % 2 ? DESK.BT_ROW : 0), rot: [4, -6, 3, -4][i % 4] }));
    items.filter((x) => x.conn === 'display').slice(0, 2).forEach((it, i) => out.push({ it, x: i ? DESK.W - 150 : 150, y: 70 }));
    return { placed: out, shownBt: shown.length, hiddenBt: bt.length - shown.length, gap, rows };
  }

  let devEls = [], links = new Map(), spotOf = new Map(), selected = null;
  function set(items, spots) {
    devEls.forEach((e) => e.remove()); devEls = []; links = new Map(); spotOf = new Map();
    cables.replaceChildren();
    spotEls.forEach((e) => { e.className = e.className.replace(/ (used|on|hot)\b/g, ''); });
    const { placed: now, shownBt, hiddenBt, gap, rows } = arrange(items, spots || {});
    placed = now;
    const path = (cls, d) => { const p = document.createElementNS(NS, 'path'); p.setAttribute('class', cls); p.setAttribute('d', d); cables.append(p); return p; };
    for (const p of placed) {
      const it = p.it, el = deviceEl(p);
      desk.append(el); devEls.push(el);
      if (p.spot) { spotEls.get(p.spot.id).classList.add('used'); spotOf.set(it.id, p.spot.id); }
      if (it.conn === 'usb' && !p.direct) {
        const s = p.side === 'left' ? -1 : 1;
        const from = p.spot ? [p.spot.x + s * 12, p.spot.y] : [DESK.LX + (s > 0 ? 460 : 0), Math.max(DESK.LY + 70, Math.min(DESK.LY + 270, p.y))];
        // a cable for wired things, dots for a wireless receiver's radio link, dashes while the port is unknown
        links.set(it.id, path(p.spot ? (it.wireless ? 'air' : 'wire') : 'loose', `M${from[0]} ${from[1]} C${from[0] + s * 70} ${from[1]}, ${p.x - s * 50} ${p.y + 26}, ${p.x} ${p.y}`));
      } else if (it.conn === 'jack') {
        spotEls.get('jack').classList.add('used'); spotOf.set(it.id, 'jack');
        const [x, y] = [DESK_JACK.x + 12, DESK_JACK.y];
        links.set(it.id, path('wire jack', `M${x} ${y} C${x + 70} ${y}, ${p.x - 50} ${p.y + 26}, ${p.x} ${p.y}`));
      } else if (it.conn === 'bt' && it.live) {
        links.set(it.id, path('air bt', `M${DESK.W / 2} ${DESK.LY + 306} Q${(DESK.W / 2 + p.x) / 2} ${DESK.LY + 352}, ${p.x} ${p.y - DESK_KINDS[it.kind].h / 2}`));
      } else if (it.conn === 'display') {
        const hdmi = LAP_PORTS.left.find((q) => q[2] === 'hdmi'), y = DESK.LY + 6 + hdmi[0] + hdmi[1] / 2;
        links.set(it.id, path('wire mon', `M${DESK.LX} ${y} C${DESK.LX - 150} ${y}, ${p.x + 60} ${p.y + 110}, ${p.x} ${p.y + 12}`));
      }
    }
    const usb = items.filter((x) => x.conn === 'usb').length, bt = items.filter((x) => x.conn === 'bt');
    nUsb.textContent = String(usb);
    nBt.textContent = String(bt.filter((x) => x.live).length); btWord.textContent = bt.length ? `of ${bt.length} on Bluetooth` : 'on Bluetooth';
    // the tray is as long as the row on it; names are cut to the room each device has
    trayHalf = shownBt ? (shownBt - 1) / 2 * gap + 80 : 0; trayFront = DESK.BT_Y + 48 + (rows - 1) * DESK.BT_ROW;
    tray.style.cssText = shownBt ? `left:${DESK.W / 2 - trayHalf}px;width:${trayHalf * 2}px;top:${DESK.BT_Y - 48}px;height:${trayFront - DESK.BT_Y + 48}px` : 'display:none';
    desk.style.setProperty('--bt-gap', gap * rows + 'px');
    noteText = hiddenBt > 0 ? `${shownBt} of ${bt.length} Bluetooth devices are on the desk. The rest are in the list below.` : '';
    showNote();
    fitView();
    select(selected);
  }

  function select(id) {
    selected = id;
    stage.querySelectorAll('[data-pick]').forEach((e) => e.classList.toggle('on', e.dataset.pick === id));
    links.forEach((p, k) => p.classList.toggle('on', k === id));
    spotEls.forEach((e, k) => e.classList.toggle('on', spotOf.get(id) === k));
  }

  // Acts a touchpad gesture out on the model, or stops with null.
  function demoPad(name) {
    const d = PAD_DEMOS[name] || [];
    zone.classList.toggle('show', name === 'corner');
    fingers.forEach((f, i) => {
      const a = d[i];
      f.className = a ? 'fg show' : 'fg';
      f.style.cssText = a ? `left:${a[0]}px;top:${a[1]}px;--dx:${a[2] || 0}px;--dy:${a[3] || 0}px;animation:${a.length > 2 ? 'fg-move 1.7s' : 'fg-tap 1.3s'} ease-in-out infinite` : '';
    });
  }
  // Lights single keys, given as [row, index] pairs.
  function demoKeys(list) {
    C.keyboard.querySelectorAll('.hot').forEach((k) => k.classList.remove('hot'));
    (list || []).forEach(([r, i]) => { const k = (C.keyRows[r] || [])[i]; if (k) k.classList.add('hot'); });
    C.keyboard.classList.toggle('demo', !!(list && list.length));
  }

  return {
    el: stage, set, select, demoPad, demoKeys,
    hotSpot(id) { spotEls.forEach((e, k) => e.classList.toggle('hot', k === id)); },
    setPad(p) { C.touchpad.classList.toggle('off', !!(p && p.present && !p.on)); },
    busy(text) { busyText = text || ''; showNote(); },
  };
}
