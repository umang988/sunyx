'use strict';
/* The 3D laptop: a CSS-3D model of the machine. Drag to rotate it, click the
   top of the lid to close it and see the back, and switch between the outside
   (keyboard deck) and the inside (an x-ray of the components). Point at a part
   to inspect it. */

// ---- the chassis, shared by the dashboard model and the desk on the Connected devices page ----
const lapSvg = (viewBox, cls, inner) => { const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); s.setAttribute('viewBox', viewBox); s.setAttribute('class', cls); s.innerHTML = inner; return s; };
// Scrolling over a 3D view zooms it; a touchpad pinch arrives as a small wheel step with Ctrl held, and gets a stronger push.
// get() and set(z) read and write the view's zoom factor, which stays within lo..hi. Used by every 3D view.
function lapWheelZoom(el, get, set, lo, hi) {
  el.addEventListener('wheel', (e) => {
    e.preventDefault();
    const dy = e.deltaY * (e.deltaMode === 1 ? 33 : e.deltaMode === 2 ? 400 : 1);
    const z = Math.max(lo, Math.min(hi, get() * Math.exp(-dy * (e.ctrlKey && Math.abs(dy) < 50 ? 0.01 : 0.0015))));
    if (z !== get()) set(z);
  }, { passive: false });
}
// Dragging with the right button moves a 3D view across its frame instead of turning it. get() and set(x, y) read and
// write the shift in pixels, zoom() is the wheel's factor. The shift stays within half the frame times that factor, so
// part of the model is always in sight. Each view grows the shift with its zoom, so zooming stays centred on the same
// point, and clears it on a reset. Used by every 3D view; their own drag handlers take the left button only.
function lapRightPan(el, get, set, zoom) {
  let at = null;
  el.addEventListener('pointerdown', (e) => {
    if (e.button !== 2 || e.target.closest('.kl-views')) return;
    at = { x: e.clientX, y: e.clientY };
    el.setPointerCapture(e.pointerId); el.classList.add('panning');
  });
  el.addEventListener('pointermove', (e) => {
    if (!at) return;
    const [x, y] = get(), w = el.clientWidth / 2 * zoom(), ht = el.clientHeight / 2 * zoom();
    set(Math.max(-w, Math.min(w, x + e.clientX - at.x)), Math.max(-ht, Math.min(ht, y + e.clientY - at.y)));
    at = { x: e.clientX, y: e.clientY };
  });
  const end = () => { at = null; el.classList.remove('panning'); };
  el.addEventListener('pointerup', end); el.addEventListener('pointercancel', end);
  el.addEventListener('contextmenu', (e) => e.preventDefault());
}
// The LEGION wordmark, traced from Lenovo's logo as filled shapes: viewBox 0 -1 350 66, caps 63.5 tall,
// upright strokes 14 wide, bars 12.5. Its O is a ring cut by three straight slits in a Y (upper left, upper
// right, bottom); the power button and the screen emblem use that O too.
// lapCut: the point on the circle of radius rad around (cx, cy) that lies on the line parallel to the ray at
// deg degrees (clockwise from 3 o'clock), shifted s sideways, towards larger angles when s > 0.
const lapCut = (cx, cy, deg, s, rad) => {
  const a = deg * Math.PI / 180, c = Math.cos(a), n = Math.sin(a), d = Math.sqrt(rad * rad - s * s);
  return `${(cx - s * n + d * c).toFixed(2)} ${(cy + s * c + d * n).toFixed(2)}`;
};
const LAP_SLITS = [90, 210, 330];
// the O: outer radius R, inner R * 19/33, slits R * 8/33 wide
const lapO = (cx, cy, R) => {
  const r = R * 19 / 33, g = R * 4 / 33;
  return LAP_SLITS.map((a, i) => { const b = LAP_SLITS[(i + 1) % 3];
    return `M${lapCut(cx, cy, a, g, R)}A${R} ${R} 0 0 1 ${lapCut(cx, cy, b, -g, R)}L${lapCut(cx, cy, b, -g, r)}A${r} ${r} 0 0 0 ${lapCut(cx, cy, a, g, r)}Z`; }).join('');
};
// the G: the same ring, ending where the O's upper-right slit begins, with a bar across from just left of centre
const LAP_G = (() => {
  const cx = 146, cy = 32, R = 33, r = 19, g = 4, top = 27, bot = 39.5;
  return `M142 ${top}H${(cx + Math.sqrt(R * R - (cy - top) ** 2)).toFixed(2)}A${R} ${R} 0 1 1 ${lapCut(cx, cy, 330, -g, R)}`
    + `L${lapCut(cx, cy, 330, -g, r)}A${r} ${r} 0 1 0 ${(cx + Math.sqrt(r * r - (bot - cy) ** 2)).toFixed(2)} ${bot}H142Z`;
})();
// the N: two stems and a diagonal with round ends, which round off its top left and bottom right corners
const LAP_N = (() => {
  const w = 7, ax = 300, ay = 7, bx = 343, by = 56.5, L = Math.hypot(bx - ax, by - ay), dx = (bx - ax) / L, dy = (by - ay) / L, f = (v) => v.toFixed(2);
  const t1x = ax + w * dy, t1y = ay - w * dx, t2x = bx - w * dy, t2y = by + w * dx;
  return `M293 63.5V${ay}A${w} ${w} 0 0 1 ${f(t1x)} ${f(t1y)}L336 ${f(t1y + (336 - t1x) * dy / dx)}V0H350V${by}`
    + `A${w} ${w} 0 0 1 ${f(t2x)} ${f(t2y)}L307 ${f(t2y - (t2x - 307) * dy / dx)}V63.5Z`;
})();
// the lid wordmark's letters; the lighting studio draws them too
const LAP_WORD_VB = '0 -1 350 66';
const LAP_WORD_PATHS = `<path d="M0 0H14V51H46.5V63.5H0Z"/><path d="M56 0H103V12.5H70V25H103V37.5H70V51H103V63.5H56Z"/><path d="${LAP_G}"/>`
  + `<path d="M191 0H205V63.5H191Z"/><path d="${lapO(249, 32, 33)}"/><path d="${LAP_N}"/>`;
const LAP_WORD = `<defs><linearGradient id="lgw" gradientUnits="userSpaceOnUse" x1="0" y1="0" x2="350" y2="0"><stop offset="0" stop-color="#12b8ff"/><stop offset=".6" stop-color="#5fe6e0"/><stop offset="1" stop-color="#e8fff4"/></linearGradient></defs>
  <g fill="url(#lgw)">${LAP_WORD_PATHS}</g>`;

// ---- any word in the wordmark's letters (the computer's name on the dashboard screen) ----
// Each glyph is [width, path] at x = 0, built like the wordmark: caps 0..63.5, stems 14, bars 12.5, rings 33 / 19,
// diagonals 14 with round outer corners. Shapes are wound clockwise and holes anticlockwise, so one path filled
// with the nonzero rule draws their union. L E G I O N are the wordmark's own.
const LAP_GLYPHS = (() => {
  const f = (v) => +v.toFixed(2), pt = (x, y) => `${f(x)} ${f(y)}`;
  const rect = (x, y, w, ht) => `M${pt(x, y)}H${f(x + w)}V${f(y + ht)}H${f(x)}Z`;
  const poly = (pts) => {
    let a = 0;
    pts.forEach(([x, y], i) => { const [u, v] = pts[(i + 1) % pts.length]; a += x * v - u * y; });
    return 'M' + (a < 0 ? [...pts].reverse() : pts).map(([x, y]) => pt(x, y)).join('L') + 'Z';
  };
  const ring = (cx, cy, r, ccw) => `M${pt(cx - r, cy)}A${r} ${r} 0 1 ${ccw ? 0 : 1} ${pt(cx + r, cy)}A${r} ${r} 0 1 ${ccw ? 0 : 1} ${pt(cx - r, cy)}Z`;
  const side = (x1, y1, x2, y2, a) => { const L = Math.hypot(x2 - x1, y2 - y1); return [(x2 - x1) / L, (y2 - y1) / L, (y2 - y1) / L * a, -(x2 - x1) / L * a]; };
  // a stroke 2a wide from (x1, y1) to (x2, y2) with round ends
  const capsule = (x1, y1, x2, y2, a = 7) => {
    const [, , lx, ly] = side(x1, y1, x2, y2, a);
    return `M${pt(x1 + lx, y1 + ly)}L${pt(x2 + lx, y2 + ly)}A${a} ${a} 0 0 1 ${pt(x2 - lx, y2 - ly)}L${pt(x1 - lx, y1 - ly)}A${a} ${a} 0 0 1 ${pt(x1 + lx, y1 + ly)}Z`;
  };
  // a stroke from a round end at (x1, y1) heading for (x2, y2), cut square by the line y = y2
  const leg = (x1, y1, x2, y2, a = 7) => {
    const [dx, dy, lx, ly] = side(x1, y1, x2, y2, a), at = (x, y) => [x + (y2 - y) * dx / dy, y2];
    return ring(x1, y1, a) + poly([[x1 + lx, y1 + ly], at(x1 + lx, y1 + ly), at(x1 - lx, y1 - ly), [x1 - lx, y1 - ly]]);
  };
  // a stroke 2a wide from (x1, y1) to (x2, y2), both ends cut level
  const band = (x1, y1, x2, y2, a = 7) => { const hw = a * Math.hypot(x2 - x1, y2 - y1) / Math.abs(y2 - y1); return poly([[x1 - hw, y1], [x1 + hw, y1], [x2 + hw, y2], [x2 - hw, y2]]); };
  // a box with rounded corners [top left, top right, bottom right, bottom left], each r or [rx, ry]; hole: wound the other way
  const box = (x0, y0, x1, y1, c, hole) => {
    const [tl, tr, br, bl] = c.map((v) => (Array.isArray(v) ? v : [v, v])), A = ([rx, ry], s, x, y) => `A${rx} ${ry} 0 0 ${s} ${pt(x, y)}`;
    return hole
      ? `M${pt(x0 + tl[0], y0)}${A(tl, 0, x0, y0 + tl[1])}V${f(y1 - bl[1])}${A(bl, 0, x0 + bl[0], y1)}H${f(x1 - br[0])}${A(br, 0, x1, y1 - br[1])}V${f(y0 + tr[1])}${A(tr, 0, x1 - tr[0], y0)}Z`
      : `M${pt(x0 + tl[0], y0)}H${f(x1 - tr[0])}${A(tr, 1, x1, y0 + tr[1])}V${f(y1 - br[1])}${A(br, 1, x1 - br[0], y1)}H${f(x0 + bl[0])}${A(bl, 1, x0, y1 - bl[1])}V${f(y0 + tl[1])}${A(tl, 1, x0 + tl[0], y0)}Z`;
  };
  // a quarter of an elliptical ring around (cx, cy): q 0 runs from 3 to 6 o'clock, 1 from 6 to 9, 2 from 9 to 12, 3 from 12 to 3
  const quarter = (cx, cy, R, rx, ry, q) => {
    const at = (X, Y, k) => [[cx + X, cy], [cx, cy + Y], [cx - X, cy], [cx, cy - Y]][k % 4];
    const [o0, o1, i1, i0] = [at(R, R, q), at(R, R, q + 1), at(rx, ry, q + 1), at(rx, ry, q)];
    return `M${pt(...o0)}A${R} ${R} 0 0 1 ${pt(...o1)}L${pt(...i1)}A${rx} ${ry} 0 0 0 ${pt(...i0)}Z`;
  };
  // the two loops used by S and the digits: an upper one (outer radius 18.75) and a lower one (19.25)
  const up = (cx, ...qs) => qs.map((q) => quarter(cx, 18.75, 18.75, 4.75, 6.25, q)).join('');
  const low = (cx, ...qs) => qs.map((q) => quarter(cx, 44.25, 19.25, 5.25, 6.75, q)).join('');
  const bowl = (x1) => box(0, 0, x1, 37.5, [0, 18.75, 18.75, 0]) + box(14, 12.5, x1 - 14, 25, [0, [4.75, 6.25], [4.75, 6.25], 0], true);
  const stem = rect(0, 0, 14, 63.5);
  const G = {
    L: [46.5, 'M0 0H14V51H46.5V63.5H0Z'],
    E: [47, 'M0 0H47V12.5H14V25H47V37.5H14V51H47V63.5H0Z'],
    G: [66, lapShift(LAP_G, -113)],
    I: [14, stem],
    O: [66, lapO(33, 32, 33)],
    N: [57, lapShift(LAP_N, -293)],
    A: [64, leg(32, 7, 7.6, 63.5) + leg(32, 7, 56.4, 63.5) + rect(13, 39, 38, 12.5)],
    B: [56, stem + bowl(52) + box(0, 25, 56, 63.5, [0, 19.25, 19.25, 0]) + box(14, 37.5, 42, 51, [0, [5.25, 6.75], [5.25, 6.75], 0], true)],
    C: [60, `M${lapCut(33, 32, 30, 4, 33)}A33 33 0 1 1 ${lapCut(33, 32, 330, -4, 33)}L${lapCut(33, 32, 330, -4, 19)}A19 19 0 1 0 ${lapCut(33, 32, 30, 4, 19)}Z`],
    D: [62, stem + box(0, 0, 62, 63.5, [0, 31.75, 31.75, 0]) + box(14, 12.5, 48, 51, [0, [17.75, 19.25], [17.75, 19.25], 0], true)],
    F: [47, 'M0 0H47V12.5H14V25H47V37.5H14V63.5H0Z'],
    H: [57, stem + rect(43, 0, 14, 63.5) + rect(14, 25, 29, 12.5)],
    J: [50, 'M36 0H50V38.5A25 25 0 0 1 0 38.5H14A11 11 0 0 0 36 38.5Z'],
    K: [57, stem + poly([[39, 0], [57, 0], [14, 51.6], [14, 30]]) + poly([[38.5, 63.5], [56, 63.5], [29.25, 33], [11.75, 33]])],
    M: [76, rect(0, 7, 14, 56.5) + rect(62, 7, 14, 56.5) + capsule(7, 7, 38, 56.5) + capsule(38, 56.5, 69, 7)],
    P: [54, stem + bowl(54)],
    Q: [66, ring(33, 32, 33) + ring(33, 32, 19, true) + poly([[36, 44], [46, 34], [66, 54], [56, 64]])],
    R: [56, stem + bowl(52) + poly([[22, 30], [38, 30], [56, 63.5], [40, 63.5]])],
    S: [56, rect(18.75, 0, 37.25, 12.5) + up(18.75, 2, 1) + rect(18.75, 25, 18, 12.5) + low(36.75, 3, 0) + rect(0, 51, 36.75, 12.5)],
    T: [56, rect(0, 0, 56, 12.5) + rect(21, 0, 14, 63.5)],
    U: [60, rect(0, 0, 14, 33.5) + rect(46, 0, 14, 33.5) + quarter(30, 33.5, 30, 16, 17.5, 0) + quarter(30, 33.5, 30, 16, 17.5, 1)],
    V: [62, leg(31, 56.5, 7.6, 0) + leg(31, 56.5, 54.4, 0)],
    W: [92, leg(24, 56.5, 7.6, 0) + capsule(24, 56.5, 46, 20) + capsule(46, 20, 68, 56.5) + leg(68, 56.5, 84.4, 0)],
    X: [60, band(8.6, 0, 51.4, 63.5) + band(51.4, 0, 8.6, 63.5)],
    Y: [62, leg(31, 34, 7.6, 0) + leg(31, 34, 54.4, 0) + rect(24, 34, 14, 29.5)],
    Z: [54, rect(0, 0, 54, 12.5) + rect(0, 51, 54, 12.5) + band(45, 6, 9, 57.5)],
    0: [54, box(0, 0, 54, 63.5, [27, 27, 27, 27]) + box(14, 12.5, 40, 51, Array(4).fill([13, 14.5]), true)],
    1: [36, rect(22, 0, 14, 63.5) + poly([[1, 12], [22, 0], [29, 12], [8, 24]])],
    2: [54, rect(0, 0, 35.25, 12.5) + up(35.25, 3, 0) + rect(19.25, 25, 16, 12.5) + quarter(19.25, 44.25, 19.25, 5.25, 6.75, 2) + rect(0, 44.25, 14, 19.25) + rect(0, 51, 54, 12.5)],
    3: [54, rect(0, 0, 35.25, 12.5) + up(35.25, 3, 0) + rect(12, 25, 23.25, 12.5) + low(34.75, 3, 0) + rect(0, 51, 34.75, 12.5)],
    4: [56, rect(0, 0, 14, 37.5) + rect(0, 25, 56, 12.5) + rect(34, 0, 14, 63.5)],
    5: [54, rect(0, 0, 54, 12.5) + rect(0, 0, 14, 37.5) + rect(0, 25, 34.75, 12.5) + low(34.75, 3, 0) + rect(0, 51, 34.75, 12.5)],
    6: [54, quarter(19.25, 19.25, 19.25, 5.25, 6.75, 2) + rect(19.25, 0, 34.75, 12.5) + rect(0, 19.25, 14, 25) + box(0, 25, 54, 63.5, Array(4).fill(19.25)) + box(14, 37.5, 40, 51, Array(4).fill([5.25, 6.75]), true)],
    7: [52, rect(0, 0, 52, 12.5) + band(43.5, 6, 15.5, 63.5)],
    8: [54, box(2, 0, 52, 37.5, Array(4).fill(18.75)) + box(16, 12.5, 38, 25, Array(4).fill([4.75, 6.25]), true) + box(0, 25, 54, 63.5, Array(4).fill(19.25)) + box(14, 37.5, 40, 51, Array(4).fill([5.25, 6.75]), true)],
    '-': [30, rect(0, 25, 30, 12.5)], '_': [46, rect(0, 51, 46, 12.5)], '.': [14, rect(0, 51, 14, 12.5)], ' ': [16, ''],
  };
  G[9] = [54, lapShift(G[6][1], 0, true, 54)];   // a 6 turned upside down
  return G;
})();
// Moves a path made of absolute M L H V A Z by dx, or turns it half round inside a glyph of width w.
function lapShift(d, dx, turn, w) {
  const X = (v) => (turn ? w - v : v + dx), Y = (v) => (turn ? 63.5 - v : v);
  return d.replace(/([MLHVAZ])([^MLHVAZ]*)/g, (_, c, args) => {
    const n = args.trim() ? args.trim().split(/[\s,]+/).map(Number) : [];
    return c + n.map((v, i) => +(c === 'H' ? X(v) : c === 'V' ? Y(v) : c === 'A' ? (i % 7 === 5 ? X(v) : i % 7 === 6 ? Y(v) : v) : i % 2 ? Y(v) : X(v)).toFixed(2)).join(' ');
  });
}
// The word drawn in those letters with the RGB gradient, or null when it has a character they lack.
function lapWord(text, cls) {
  let x = 0, d = '';
  for (const ch of String(text || '').trim().toUpperCase()) {
    const g = LAP_GLYPHS[ch];
    if (!g) return null;
    if (x) x += 10.5;
    d += lapShift(g[1], x);
    x += g[0];
  }
  if (!d) return null;
  const w = +x.toFixed(2), stops = ['#ff285a', '#ffbe28', '#28ff8c', '#28beff', '#9650ff'].map((c, i, a) => `<stop offset="${i / (a.length - 1)}" stop-color="${c}"/>`).join('');
  return lapSvg(`-1 -2 ${w + 2} 69`, cls, `<defs><linearGradient id="lgn" gradientUnits="userSpaceOnUse" x1="0" y1="0" x2="${w}" y2="0">${stops}</linearGradient></defs><path fill="url(#lgn)" d="${d}"/>`);
}
// Ports along each side as [distance from the back edge, length, kind].
// left: power, HDMI, two USB-C, USB-A.  right: network, camera switch, two USB-A, headphones.
const LAP_PORTS = {
  left: [[96, 11, 'dc'], [150, 17, 'hdmi'], [180, 10, 'usbc'], [197, 10, 'usbc'], [220, 15, 'usba']],
  right: [[92, 15, 'rj45'], [140, 6, 'sw'], [178, 15, 'usba'], [200, 15, 'usba'], [228, 6, 'jack']],
};
// The light around the power button shows the mode: blue quiet, white balanced, red performance.
// By Legion thermal mode, and by Windows power mode. The power deck (power.js) colours itself the same way.
const MODE_LIGHT = { 1: '#3aa0ff', 2: '#ffffff', 3: '#ff3b3b', 224: '#ff3b3b', 255: '#c04dff' };
const WIN_LIGHT = { efficiency: '#3aa0ff', balanced: '#ffffff', performance: '#ff3b3b' };
// How long the fans take to turn once in each mode, in seconds (where the real fan speed cannot be read).
const MODE_REV = { 1: 2.6, 2: 1.2, 3: 0.5, 224: 0.35, 255: 0.75 };
const WIN_REV = { efficiency: 2.6, balanced: 1.2, performance: 0.5 };
// Key widths per row, in key units.
const LAP_KEYS = [
  Array(19).fill(1),
  [...Array(13).fill(1), 2, 1, 1, 1, 1],
  [1.5, ...Array(12).fill(1), 1.5, 1, 1, 1, 1],
  [1.8, ...Array(11).fill(1), 2.2, 1, 1, 1, 1],
  [2.3, ...Array(10).fill(1), 2.7, 1, 1, 1, 1],
  [1.2, 1.2, 1.2, 1.2, 5.6, 1.2, 1.2, 1, 1, 1, 1, 1, 1, 1],
];

// Builds the bare machine: base, sides with their ports, keyboard deck and lid. The screen is left empty for the caller.
function laptopChassis() {
  const port = ([top, len, cls]) => h('i', { class: `port ${cls}`, style: `top:${top}px;height:${len}px` });
  const keyRows = [];
  const keyboard = h('div', { class: 'kb' }, LAP_KEYS.map((row, r) => {
    const total = row.reduce((a, b) => a + b, 0);
    let x = 0;
    const keys = row.map((u) => {
      const mid = (x + u / 2) / total; x += u;
      return h('i', { style: `flex:${u};--k:hsl(${Math.round(250 - mid * 320)} 95% 62%)` });
    });
    keyRows.push(keys);
    return h('div', { class: 'kb-row' + (r === 0 ? ' fn' : '') }, keys);
  }));
  const powerBtn = h('div', { class: 'pwr' }, lapSvg('0 0 24 24', 'pwr-ring', `<path fill="currentColor" d="${lapO(12, 12, 10)}"/>`));
  const touchpad = h('i', { class: 'touchpad' }), grille = h('i', { class: 'grille' });
  const outside = h('div', { class: 'outside' }, grille, powerBtn, keyboard, touchpad, h('i', { class: 'sticker st1' }), h('i', { class: 'sticker st2' }));
  const screen = h('div', { class: 'screen' }), cam = h('i', { class: 'cam' });
  const lid = h('div', { class: 'lid' },
    h('div', { class: 'lid-back' }, lapSvg(LAP_WORD_VB, 'lid-word', LAP_WORD)), cam,
    h('i', { class: 'lid-edge le-top' }), h('i', { class: 'lid-edge le-left' }), h('i', { class: 'lid-edge le-right' }), screen);
  const front = h('i', { class: 'side s-front' });
  const back = h('div', { class: 'side s-back' }, h('i', { class: 'rl rl-l' }), h('i', { class: 'rl-mid' }), h('i', { class: 'rl rl-r' }));
  const left = h('div', { class: 'side s-left' }, h('i', { class: 'sv' }), LAP_PORTS.left.map(port));
  const right = h('div', { class: 'side s-right' }, h('i', { class: 'sv' }), LAP_PORTS.right.map(port));
  const deck = h('div', { class: 'deck' }, h('div', { class: 'ledge' }, h('span', { class: 'plate' }, 'Lenovo')), h('i', { class: 'hinge' }), outside);
  const model = h('div', { class: 'laptop' }, h('i', { class: 'underglow' }), h('i', { class: 'slab' }), front, back, left, right, deck, lid);
  return { model, deck, outside, lid, screen, cam, grille, keyboard, keyRows, touchpad, powerBtn, front, back };
}

function buildLaptop() {
  const svg = lapSvg;
  const C = laptopChassis();
  const D = { overlay: null, info: null, live: null, gpu: null, slow: null, legion: null, net: null, health: null, power: null };
  let active = null;
  const parts = {};

  const part = (id, cls, box, ...kids) => {
    const [x, y, w, ht] = box;
    const el = h('div', { class: `part ${cls}`, tabIndex: 0, style: `left:${x}px;top:${y}px;width:${w}px;height:${ht}px`,
      onmouseenter: () => pick(id), onfocus: () => pick(id) }, kids);
    parts[id] = el;
    return el;
  };
  const label = (t) => h('span', { class: 'plabel' }, t);
  const fan = (id, x) => part(id, 'fan', [x, 30, 84, 84], h('i', { class: 'blades' }), h('b', {}));

  // ---- lid: screen on the inside, wordmark on the outside ----------------
  const scr = { name: h('div', { class: 'scr-name' }, ''), rows: {} };
  const scrRow = (key, text) => {
    const fill = h('i'), val = h('span', { class: 'scr-val' }, '–');
    scr.rows[key] = { fill, val };
    return h('div', { class: `scr-row c-${key}` }, h('span', {}, text), h('div', { class: 'scr-bar' }, fill), val);
  };
  const lid = C.lid, powerBtn = C.powerBtn, model = C.model;
  const inspectOn = (el, id) => { el.tabIndex = 0; el.addEventListener('mouseenter', () => pick(id)); el.addEventListener('focus', () => pick(id)); };
  inspectOn(lid, 'display');
  C.screen.append(svg('0 0 24 24', 'scr-emblem', `<path fill="#fff" d="${lapO(12, 12, 10.3)}"/>`), scr.name, scrRow('cpu', 'CPU'), scrRow('gpu', 'GPU'), scrRow('ram', 'RAM'), scrRow('bat', 'Battery'));
  parts.display = lid;

  // ---- outside: keyboard deck -------------------------------------------
  inspectOn(powerBtn, 'power');
  parts.power = powerBtn;
  C.front.addEventListener('mouseenter', () => pick('lights')); C.back.addEventListener('mouseenter', () => pick('lights'));

  // ---- inside: x-ray of the components ----------------------------------
  const inside = h('div', { class: 'inside' },
    h('i', { class: 'pipe p1' }), h('i', { class: 'pipe p2' }), h('i', { class: 'pipe p3' }),
    fan('fanL', 22), fan('fanR', 354),
    part('cpu', 'chip c-cpu', [128, 38, 86, 68], label('CPU')),
    part('gpu', 'chip c-gpu', [246, 38, 86, 68], label('GPU')),
    part('ram', 'ram c-ram', [34, 130, 150, 50], h('i', {}), h('i', {}), label('RAM')),
    part('wifi', 'nic c-wifi', [198, 134, 64, 42], label('Wi-Fi')),
    part('ssd0', 'ssd c-ssd', [276, 128, 150, 23], label('SSD 1')),
    part('ssd1', 'ssd c-ssd', [276, 158, 150, 23], label('SSD 2')),
    part('battery', 'batt c-bat', [34, 198, 392, 78], h('i', { class: 'level' }), label('Battery')));
  C.deck.append(inside);

  // ---- inspector ---------------------------------------------------------
  const title = h('h2', { class: 'insp-title' }, '');
  const sub = h('div', { class: 'insp-sub' }, '');
  const meter = h('div', { class: 'insp-meter' }, h('i'));
  const rows = h('dl', { class: 'kv insp-rows' });
  const panel = h('div', { class: 'inspector' }, title, sub, meter, rows);

  // ---- the lid opens and closes from its top, as on the real machine ------
  // A click on the top band of the screen, the camera bump or the top edge, or, with the lid shut, its front band.
  let closed = false;
  const toggleLid = () => { closed = !closed; model.classList.toggle('closed', closed); if (closed) pick(null); };
  C.screen.append(h('i', { class: 'lid-grip' }));
  lid.querySelector('.lid-back').append(h('i', { class: 'lid-grip' }));
  C.cam.classList.add('lid-grip'); lid.querySelector('.le-top').classList.add('lid-grip');
  lid.addEventListener('keydown', (e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); toggleLid(); } });

  // ---- rotate by dragging; a click on the lid's top opens or closes it -----
  const HOME = { rz: -22, rx: 58 };
  let rz = HOME.rz, rx = HOME.rx, zoom = 1, px = 0, py = 0, drag = null;   // px, py: the right button's shift
  const applyView = () => {
    model.style.setProperty('--rz', `${rz}deg`); model.style.setProperty('--rx', `${rx}deg`); model.style.setProperty('--zoom', zoom.toFixed(3));
    model.style.setProperty('--px', `${px.toFixed(1)}px`); model.style.setProperty('--py', `${py.toFixed(1)}px`);
  };
  const scene = h('div', { class: 'scene',
    onpointerdown: (e) => {
      if (e.button !== 0) return;
      drag = { x: e.clientX, y: e.clientY, sx: e.clientX, sy: e.clientY, moved: false, grip: !!e.target.closest('.lid-grip') };
      scene.setPointerCapture(e.pointerId); model.classList.add('dragging');
    },
    onpointermove: (e) => {
      if (!drag) return;
      if (Math.abs(e.clientX - drag.sx) + Math.abs(e.clientY - drag.sy) > 4) drag.moved = true;
      rz += (e.clientX - drag.x) * 0.45; rx = Math.max(8, Math.min(88, rx - (e.clientY - drag.y) * 0.3));
      drag.x = e.clientX; drag.y = e.clientY; applyView();
    },
    onpointerup: () => { const tap = drag && drag.grip && !drag.moved; drag = null; model.classList.remove('dragging'); if (tap) toggleLid(); },
    onpointercancel: () => { drag = null; model.classList.remove('dragging'); } }, model);
  lapWheelZoom(scene, () => zoom, (z) => { px *= z / zoom; py *= z / zoom; zoom = z; applyView(); }, 0.5, 2.4);
  lapRightPan(scene, () => [px, py], (x, y) => { px = x; py = y; applyView(); }, () => zoom);

  const controls = h('div', { class: 'lapctl' },
    seg([['out', 'Outside'], ['in', 'Inside']], 'out', (v) => { model.classList.toggle('xray', v === 'in'); spinFans(); pick(null); }),
    h('button', { class: 'btn sm', onclick: () => { rz = HOME.rz; rx = HOME.rx; zoom = 1; px = py = 0; applyView(); } }, 'Reset view'),
    h('span', { class: 'dim' }, 'Drag the laptop to rotate it'));

  // ---- what each part says about itself -----------------------------------
  const gb = (b, d) => fmtBytes(b, d);
  const needAdmin = 'Restart as admin to read';
  // The volumes on disk i: by the drive letters Windows lists for its partitions, or, where those are not given, by size.
  function volumesFor(i) {
    const disks = (D.info && D.info.disks) || [], vols = (D.slow && D.slow.drives) || [], k = disks[i];
    if (k && Array.isArray(k.letters)) return vols.filter((v) => k.letters.includes(String(v.d).charAt(0).toUpperCase()));
    return vols.filter((v) => {
      let best = -1, gap = Infinity;
      disks.forEach((k, j) => { const g = k.size - v.size; if (g >= -k.size * 0.1 && Math.abs(g) < gap) { gap = Math.abs(g); best = j; } });
      return best === i;
    });
  }
  // How full disk i is, over the volumes on it (null until both readings are in)
  function diskUse(i) {
    const vols = volumesFor(i), size = vols.reduce((a, v) => a + Number(v.size), 0);
    return size ? vols.reduce((a, v) => a + (v.size - v.free), 0) / size : null;
  }
  function describe(id) {
    const { info, live, gpu, slow, legion, net, health, power } = D;
    switch (id) {
      case 'cpu': return { title: info ? info.cpu : 'Processor', sub: 'Processor', color: 'var(--c-cpu)', meter: live ? live.cpu : null, rows: [
        ['Load', live ? pct(live.cpu) : '–'], ['Clock', live ? `${(live.speed / 1000).toFixed(2)} GHz` : '–'],
        ['Cores', info ? `${info.cores} cores, ${info.threads} threads` : '–'],
        ['Temperature', legion && legion.cpuTemp != null ? `${legion.cpuTemp} °C` : needAdmin]] };
      case 'gpu': return { title: gpu ? gpu.name : 'Graphics', sub: 'Graphics card', color: 'var(--c-gpu)', meter: gpu ? (gpu.util || 0) / 100 : null, rows: gpu ? [
        ['Load', `${gpu.util ?? 0}%`], ['Temperature', gpu.temp != null ? `${Math.round(gpu.temp)} °C` : '–'],
        ['Video memory', `${gb(gpu.memUsed * 1048576)} of ${gb(gpu.memTotal * 1048576, 0)}`],
        ['Power draw', gpu.power != null ? `${gpu.power.toFixed(0)} W` : '–'],
        ['Driver', ((info && info.gpus) || []).find((g) => /nvidia/i.test(g.name))?.driver || '–']] : [['Status', 'Not reporting']] };
      case 'ram': {
        const sticks = (info && info.ram) || [];
        return { title: live ? `${gb(live.memTotal, 0)} memory` : 'Memory', sub: 'Memory', color: 'var(--c-ram)', meter: live ? 1 - live.memFree / live.memTotal : null, rows: [
          ['In use', live ? `${gb(live.memTotal - live.memFree)} (${pct(1 - live.memFree / live.memTotal)})` : '–'], ['Free', live ? gb(live.memFree) : '–'],
          ...sticks.map((s, i) => [`Stick ${i + 1}`, `${gb(s.size, 0)} ${s.maker}, ${s.speed} MHz`])] };
      }
      case 'ssd0': case 'ssd1': {
        const i = id === 'ssd0' ? 0 : 1, k = ((info && info.disks) || [])[i], vols = volumesFor(i), use = diskUse(i);
        return { title: k ? k.name : `Drive ${i + 1}`, sub: 'Storage drive', color: 'var(--c-ssd)', meter: use, rows: k ? [
          ['Used', use != null ? pct(use) : '–'],
          ['Capacity', gb(k.size, 0)], ['Type', `${k.type} over ${k.bus}`], ['Health', k.health || '–'],
          ...vols.map((v) => [`${v.d} ${v.label || ''}`.trim(), `${gb(v.free)} free of ${gb(v.size, 0)}`])] : [['Status', 'Reading…']] };
      }
      case 'battery': {
        const b = slow && slow.battery, charging = slow && slow.ac, rate = slow ? (charging ? slow.charge : slow.discharge) : 0;
        return { title: b ? `${b.pct}% charged` : 'Battery', sub: 'Battery', color: 'var(--c-bat)', meter: b ? b.pct / 100 : null, rows: [
          ['State', b ? (charging ? (rate > 0 ? 'Charging' : 'Plugged in, not charging') : 'Running on battery') : '–'],
          ['Rate', rate > 0 ? `${(rate / 1000).toFixed(1)} W` : 'Idle'],
          ['Health', health && health.design ? `${pct(Math.min(1, health.full / health.design))} of original capacity` : '–'],
          ['Capacity', health ? `${(health.full / 1000).toFixed(1)} of ${(health.design / 1000).toFixed(1)} Wh` : '–'],
          ['Charge cycles', health && health.cycles ? health.cycles : '–']] };
      }
      case 'fanL': case 'fanR': {
        const i = id === 'fanL' ? 0 : 1, rpm = legion && legion.fans ? legion.fans[i] : null;
        return { title: rpm != null ? `${rpm} RPM` : 'Cooling fan', sub: i ? 'Right fan' : 'Left fan', color: 'var(--c-fan)', meter: rpm != null ? Math.min(1, rpm / 6000) : null, rows: [
          ['Speed', rpm != null ? `${rpm} RPM` : (state.admin ? 'Not reported' : needAdmin)],
          ['Thermal mode', legion && legion.fanMode != null ? (FAN_MODES[legion.fanMode] || `Mode ${legion.fanMode}`) : (state.admin ? '–' : needAdmin)],
          ['CPU', legion && legion.cpuTemp != null ? `${legion.cpuTemp} °C` : '–'], ['GPU', gpu && gpu.temp != null ? `${Math.round(gpu.temp)} °C` : '–']] };
      }
      case 'wifi': {
        const w = net && net.wifi, a = net && (net.adapters || []).find((x) => /wi-?fi|wireless/i.test(x.name + x.desc));
        return { title: w ? w.ssid : 'Wi-Fi', sub: 'Wireless card', color: 'var(--c-wifi)', meter: w && w.signal ? parseInt(w.signal, 10) / 100 : null, rows: [
          ['Signal', w ? w.signal : 'Not connected'], ['Link speed', w ? `${w.rx} down, ${w.tx} up (Mbps)` : '–'],
          ['Standard', w ? [w.radio, w.band].filter(Boolean).join(', ') : '–'], ['Address', a ? a.ip : '–'], ['Card', a ? a.desc : '–']] };
      }
      case 'display': {
        const g = ((info && info.gpus) || []).find((x) => x.w);
        return { title: g ? `${g.w} × ${g.h}` : 'Display', sub: 'Screen', color: 'var(--text)', meter: power && power.brightness != null ? power.brightness / 100 : null, rows: [
          ['Refresh rate', g ? `${g.hz} Hz` : '–'], ['Brightness', power && power.brightness != null ? `${power.brightness}%` : '–'], ['Driven by', g ? g.name : '–']] };
      }
      case 'lights': {
        const ls = (legion && legion.lights) || [];
        return { title: 'Lighting', sub: 'Light bars and logo', color: 'var(--text)', meter: null, rows: [
          ...(ls.length ? ls.map((l) => [`Light ${l.id}`, l.state == null ? 'No reading' : `state ${l.state}, brightness ${l.level}`]) : [['Logo and port lights', state.admin ? 'Not reported' : needAdmin]]),
          ['Keyboard light flag', legion && legion.kbLight != null ? String(legion.kbLight) : (state.admin ? '–' : needAdmin)],
          ['RGB bars and keys', 'Driven over USB, so their state cannot be read here']] };
      }
      case 'power': {
        const plan = power && (power.plans || []).find((p) => p.active), src = slow && slow.ac === false ? 'dc' : 'ac';
        const ov = D.overlay || (power && power.overlay), mode = ov ? ov[src] : null;
        return { title: legion && legion.fanMode != null ? `${FAN_MODES[legion.fanMode] || 'Custom'} mode` : 'Power', sub: 'Power button', color: 'var(--text)', meter: null, rows: [
          ['Thermal mode', legion && legion.fanMode != null ? (FAN_MODES[legion.fanMode] || `Mode ${legion.fanMode}`) : (state.admin ? '–' : needAdmin)],
          ['Windows power mode', mode ? mode[0].toUpperCase() + mode.slice(1) : '–'], ['Power plan', plan ? plan.name : '–'],
          ['Running for', live ? fmtDur(live.uptime) : '–']] };
      }
      default: return { title: info ? (info.family || info.model) : 'Your laptop', sub: 'Point at a part to inspect it', color: 'var(--dim)', meter: null, rows: info ? [
        ['Name', info.name], ['Processor', info.cpu], ['Windows', info.os.replace('Microsoft ', '')], ['Running for', live ? fmtDur(live.uptime) : '–']] : [] };
    }
  }

  function render() {
    const d = describe(active);
    title.textContent = d.title; sub.textContent = d.sub;
    panel.style.setProperty('--pc', d.color);
    meter.style.visibility = d.meter == null ? 'hidden' : 'visible';
    meter.firstChild.style.width = `${Math.max(0, Math.min(1, d.meter || 0)) * 100}%`;
    rows.replaceChildren(...d.rows.flatMap(([k, v]) => [h('dt', {}, k), h('dd', {}, String(v ?? '–'))]));
  }
  function pick(id) {
    if (drag) return;
    if (active && parts[active]) parts[active].classList.remove('on');
    active = id;
    if (id && parts[id]) parts[id].classList.add('on');
    render();
  }

  function setRow(key, frac, text) {
    const r = scr.rows[key];
    r.fill.style.width = `${Math.max(0, Math.min(1, frac || 0)) * 100}%`; r.val.textContent = text;
  }
  // The power button's light shows the mode (MODE_LIGHT, WIN_LIGHT above).
  // Uses the Legion thermal mode when it can be read (admin), otherwise the Windows power mode.
  const winMode = () => { const ov = D.overlay || (D.power && D.power.overlay); return ov ? ov[D.slow && D.slow.ac === false ? 'dc' : 'ac'] : null; };
  const fanMode = () => (D.legion && D.legion.fanMode != null ? D.legion.fanMode : null);
  function modeColor() {
    const fm = fanMode();
    return (fm != null ? MODE_LIGHT[fm] : WIN_LIGHT[winMode()]) || '#ffffff';
  }
  // The x-ray's fans turn at the thermal mode's pace (the Windows power mode's when that cannot be read). The speed
  // goes through playbackRate, which keeps the blades where they are instead of jumping as a new duration would.
  function spinFans() {
    const fm = fanMode(), rate = 1 / ((fm != null ? MODE_REV[fm] : WIN_REV[winMode()]) || 1.2);
    for (const id of ['fanL', 'fanR']) for (const a of parts[id].querySelector('.blades').getAnimations()) if (a.playbackRate !== rate) a.updatePlaybackRate(rate);
  }
  function update(key, data) {
    D[key] = data;
    const { info, live, gpu, slow, legion } = D;
    if (key === 'info' && info) {
      const word = lapWord(info.name, 'scr-word');
      scr.name.classList.toggle('drawn', !!word);
      if (word) scr.name.replaceChildren(word); else scr.name.textContent = info.name;
      parts.ssd1.style.display = (info.disks || []).length > 1 ? '' : 'none';
    }
    if (key === 'live' && live) {
      setRow('cpu', live.cpu, pct(live.cpu));
      setRow('ram', 1 - live.memFree / live.memTotal, pct(1 - live.memFree / live.memTotal));
      parts.cpu.style.setProperty('--load', live.cpu.toFixed(2));
      parts.ram.style.setProperty('--load', (1 - live.memFree / live.memTotal).toFixed(2));
    }
    if (key === 'gpu' && gpu) { setRow('gpu', (gpu.util || 0) / 100, `${gpu.util ?? 0}%`); parts.gpu.style.setProperty('--load', ((gpu.util || 0) / 100).toFixed(2)); }
    if (key === 'info' || key === 'slow') ['ssd0', 'ssd1'].forEach((p, i) => { const use = diskUse(i); parts[p].style.setProperty('--fill', (use || 0).toFixed(3)); });
    if (key === 'slow' && slow && slow.battery) {
      setRow('bat', slow.battery.pct / 100, `${slow.battery.pct}%`);
      parts.battery.querySelector('.level').style.width = `${slow.battery.pct}%`;
    }
    powerBtn.style.setProperty('--ring', modeColor());
    spinFans();
    render();
  }

  applyView(); render();
  // merge: part of a reading, e.g. a thermal mode the app reported by itself
  return { el: h('div', { class: 'hero' }, h('div', { class: 'stage' }, scene, controls), panel), update, merge: (key, part) => update(key, { ...(D[key] || {}), ...part }) };
}
