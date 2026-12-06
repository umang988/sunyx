'use strict';
/* Game overlay page. Uses the helpers from app.js (h, api, toast, every, seg, loading, fmtBytes).
   The overlay is a separate small program (overlay/LegionOverlay.exe); this page starts it, edits
   its settings and shows a preview that the overlay program draws itself. */

const OV_READINGS = [
  ['fps', 'FPS', 'needs administrator rights'],
  ['low', '1% low and frame time', 'under FPS'],
  ['gpu', 'GPU load and temperature', ''],
  ['vram', 'Video memory', ''],
  ['power', 'GPU power draw', 'adds about 20 MB'],
  ['cpu', 'CPU load and temperature', 'temperature needs administrator rights'],
  ['ram', 'Memory', ''],
  ['fans', 'Fan speed', 'needs administrator rights'],
  ['clock', 'Clock', ''],
  ['name', 'Graphics card name', 'as a heading'],
];
const OV_HOTKEYS = ['Ctrl+Shift+F10', 'Ctrl+Shift+O', 'Ctrl+Alt+O', 'Alt+F10', 'Ctrl+F12', 'none'];
const OV_CORNERS = [['tl', 'Top left'], ['tr', 'Top right'], ['bl', 'Bottom left'], ['br', 'Bottom right']];

async function overlayPage(root) {
  root.append(loading());
  let st = await api('overlay.status', { full: true });
  let cfg = st.config;
  let busy = false;

  // ---- preview: the real overlay's drawing at this screen's scaling, shown at its real size
  const img = h('img', { alt: 'Preview of the overlay' });
  const stage = h('div', { class: 'ov-stage' }, img);
  let previewTimer = null, previewN = 0;
  const placePreview = () => { img.className = cfg.corner; };
  const refreshPreview = () => {
    clearTimeout(previewTimer);
    previewTimer = setTimeout(async () => {
      const n = ++previewN, dpr = window.devicePixelRatio || 1;
      try {
        const src = await api('overlay.preview', { zoom: dpr });
        if (n !== previewN) return;
        img.onload = () => { img.style.width = `${img.naturalWidth / dpr}px`; placePreview(); };
        img.src = src;
      } catch (e) { stage.replaceChildren(h('div', { class: 'empty' }, `No preview: ${e.message}`)); }
    }, 120);
  };

  let saves = 0;
  const save = async (patch) => {
    saves++;
    try { cfg = await api('overlay.save', patch); placePreview(); refreshPreview(); drawStatus(); return true; }
    catch (e) { toast(e.message, true); return false; }
  };

  // ---- status and start / stop
  const statusBody = h('div');
  const run = async (name, args, okMsg) => {
    if (busy) return;
    busy = true; drawStatus();
    try { st = { ...st, ...await api(name, args) }; if (okMsg) toast(okMsg); }
    catch (e) { toast(e.message, true); }
    busy = false; drawStatus();
  };
  function fpsLine() {
    if (!st.running) return st.hubAdmin ? 'Started from here it gets administrator rights, which FPS needs.' : 'FPS needs administrator rights: use Start as administrator (Windows asks for permission).';
    if (st.fps === 'ok') return 'FPS counter active.';
    if (st.fps === 'denied') return 'Running without administrator rights, so there is no FPS. Restart it as administrator.';
    return st.fps ? `FPS is unavailable (${st.fps}).` : '';
  }
  function hotkeyLine() {
    if (cfg.hotkey === 'none') return 'No hotkey: show and hide it from its tray icon.';
    if (st.running && st.hotkey === 'taken') return `${cfg.hotkey} is taken by another program. Pick another hotkey below.`;
    return `${cfg.hotkey} shows or hides it.`;
  }
  function drawStatus() {
    const btn = (label, fn, cls) => h('button', { class: 'btn' + (cls ? ` ${cls}` : ''), disabled: busy || !st.available, onclick: fn }, label);
    const elevate = !st.hubAdmin && st.admin !== true;
    statusBody.replaceChildren(
      !st.available ? h('div', { class: 'note' }, h('span', {}, 'The overlay program is not built yet. Run overlay\\build.cmd, then reopen this page.')) : null,
      h('div', { class: 'ov-state' },
        h('span', { class: 'big' }, st.running ? (st.mem ? fmtBytes(st.mem, 0) : 'On') : 'Off', st.running && st.mem ? h('small', {}, 'memory in use') : null),
        h('span', { class: 'pill ' + (st.running ? 'ok' : '') }, st.running ? (cfg.enabled ? 'Running' : 'Running, hidden') : 'Stopped')),
      h('div', { class: 'sub' }, fpsLine()),
      h('div', { class: 'sub' }, hotkeyLine()),
      h('div', { class: 'ov-actions' },
        st.running
          ? [btn('Stop', () => run('overlay.stop', {}, 'Overlay stopped')), btn('Restart', () => run('overlay.start', { restart: true }, 'Overlay restarted')),
            elevate ? btn('Restart as administrator', () => run('overlay.start', { admin: true }, 'Overlay restarted as administrator'), 'primary') : null]
          : [btn('Start', () => run('overlay.start', {}, cfg.show === 'auto' ? 'Overlay started. It appears when a full-screen game is in front.' : 'Overlay started'), elevate ? '' : 'primary'),
            elevate ? btn('Start as administrator', () => run('overlay.start', { admin: true }, 'Overlay started as administrator'), 'primary') : null]),
      autoRow);
  }

  // ---- start with Windows
  const autoBox = h('input', { type: 'checkbox', checked: st.autostart !== 'off', onchange: async () => {
    autoBox.disabled = true;
    try { st.autostart = await api('overlay.autostart', { on: autoBox.checked }); }
    catch (e) { toast(e.message + (/denied/i.test(e.message) && !st.hubAdmin ? ' Restart Sunyx as administrator to change this.' : ''), true); }
    autoBox.checked = st.autostart !== 'off'; autoBox.disabled = false; drawAuto();
  } });
  const autoHint = h('div', { class: 'sub' });
  const autoRow = h('div', { class: 'ov-auto' }, h('label', { class: 'chk' }, autoBox, 'Start with Windows'), autoHint);
  function drawAuto() {
    autoHint.textContent = st.autostart === 'admin' ? 'Starts with administrator rights when you sign in, so FPS works without a prompt.'
      : st.autostart === 'normal' ? `Starts without administrator rights, so there is no FPS.${st.hubAdmin ? ' Turn this off and on again to fix that.' : ' Restart Sunyx as administrator and turn this off and on again to fix that.'}`
        : st.hubAdmin ? 'It will start with administrator rights when you sign in (a scheduled task), so FPS works without a prompt.'
          : 'Sunyx is not running as administrator, so it would start without FPS. Restart Sunyx as administrator first to avoid that.';
  }

  // ---- appearance
  const line = (label, hint, control) => h('div', { class: 'ov-line' }, h('span', {}, label, hint ? h('small', {}, hint) : null), control);
  function buildAppearance() {
    const corners = h('div', { class: 'ov-corners', role: 'radiogroup', 'aria-label': 'Position' });
    const drawCorners = () => corners.replaceChildren(...OV_CORNERS.map(([v, label]) => h('button', {
      class: `${v}${cfg.corner === v ? ' on' : ''}`, title: label, role: 'radio', 'aria-checked': String(cfg.corner === v), 'aria-label': label,
      onclick: async () => { if (await save({ corner: v })) drawCorners(); },
    })));
    drawCorners();
    const opOut = h('output', {}, `${cfg.opacity}%`);
    const opacity = h('input', { type: 'range', min: 0, max: 100, step: 5, value: cfg.opacity, 'aria-label': 'Background',
      oninput: () => { opOut.textContent = `${opacity.value}%`; }, onchange: () => save({ opacity: Number(opacity.value) }) });
    const hotkeys = OV_HOTKEYS.includes(cfg.hotkey) ? OV_HOTKEYS : [cfg.hotkey, ...OV_HOTKEYS];
    const hotkey = h('select', { 'aria-label': 'Hotkey', onchange: () => save({ hotkey: hotkey.value }) },
      hotkeys.map((k) => h('option', { value: k, selected: k === cfg.hotkey }, k === 'none' ? 'None' : k)));
    return h('div', { class: 'card span6' }, h('h3', {}, 'Appearance'),
      line('Visible', 'The hotkey switches this', seg([[true, 'On'], [false, 'Off']], cfg.enabled, (v) => save({ enabled: v }))),
      line('Appears', null, seg([['auto', 'Over full-screen games'], ['always', 'Always']], cfg.show, (v) => save({ show: v }))),
      line('Position', null, corners),
      line('Layout', null, seg([['v', 'Panel'], ['h', 'One line']], cfg.layout, (v) => save({ layout: v }))),
      line('Size', null, seg([[0.85, 'S'], [1, 'M'], [1.25, 'L'], [1.5, 'XL']], cfg.scale, (v) => save({ scale: v }))),
      line('Background', '0% leaves only the text', h('div', { class: 'ov-range' }, opacity, opOut)),
      line('Hotkey', 'Show or hide, also in games', hotkey));
  }

  // ---- readings
  const buildReadings = () => h('div', { class: 'card span6 ov-reads' }, h('h3', {}, 'Readings'),
    OV_READINGS.map(([key, label, hint]) => {
      const box = h('input', { type: 'checkbox', checked: cfg[key], onchange: async () => { if (!await save({ [key]: box.checked })) box.checked = !box.checked; } });
      return h('label', { class: 'chk' }, box, h('span', {}, label), hint ? h('small', {}, hint) : null);
    }),
    h('div', { class: 'sub ov-foot' }, 'FPS comes from Windows\' own frame events: nothing is added to the game, so it is safe with anti-cheat. GPU figures are read from the NVIDIA driver.'));

  let appearance = buildAppearance(), readings = buildReadings();
  drawAuto();
  drawStatus();
  root.replaceChildren(
    h('div', { class: 'grid' },
      h('div', { class: 'card span5' }, h('h3', {}, 'Overlay'), statusBody,
        h('div', { class: 'sub ov-foot' }, 'A separate small program, so you can close Sunyx while you play. Its tray icon has the main settings too.')),
      h('div', { class: 'card span7' }, h('h3', {}, 'Preview', h('span', { class: 'dim' }, 'sample figures, actual size')), stage),
      appearance, readings));
  refreshPreview();

  // Keep the state current: the overlay can be closed, or changed from its tray menu or hotkey, while this page is open.
  every(3000, async () => {
    if (busy) return;
    const before = saves;
    const next = await api('overlay.status');
    st = { ...st, ...next };
    if (before === saves && JSON.stringify(next.config) !== JSON.stringify(cfg)) {
      cfg = next.config;
      const a = buildAppearance(), r = buildReadings();
      appearance.replaceWith(a); readings.replaceWith(r);
      appearance = a; readings = r;
      refreshPreview();
    }
    drawStatus();
  });
}
