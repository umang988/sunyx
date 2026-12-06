'use strict';
/* The network bench: a CSS-3D model of the path your data takes. This laptop
   on the left, the router in the middle, the internet beyond it. Wi-Fi is the
   fan of arcs through the air; Ethernet is the cable on the bench, drawn only
   while one is plugged in. Traffic sets the tempo of everything that moves.
   Drag to rotate; point at a part to inspect it. */

function buildNetScene() {
  const svg = (viewBox, cls, inner) => { const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); s.setAttribute('viewBox', viewBox); s.setAttribute('class', cls); s.innerHTML = inner; return s; };
  const D = { info: null, rates: null };
  let active = null, drag = null;
  const parts = {};
  // a part answers to the pointer and to the keyboard
  const hot = (el, id) => {
    el.tabIndex = 0; el.dataset.part = id; parts[id] = el;
    el.addEventListener('mouseover', () => pick(id)); el.addEventListener('focus', () => pick(id));
    return el;
  };
  const tag = (cls, name) => { const small = h('small', {}, ''); return { el: h('span', { class: 'nw-tag ' + cls }, name, small), small }; };

  // ---- this laptop: its screen shows what is moving right now ------------
  const scr = { name: h('div', { class: 'ns-name' }, ''), down: h('b', {}, '–'), up: h('b', {}, '–') };
  const pc = hot(h('div', { class: 'nbox nw-pc' },
    h('i', { class: 'nb-base' }), h('i', { class: 'nb-side f' }), h('i', { class: 'nb-side b' }), h('i', { class: 'nb-side l' }),
    h('div', { class: 'nb-side r' }, h('i', { class: 'nw-jack' })),
    h('div', { class: 'nb-top pc-deck' }, h('i', { class: 'pc-keys' }), h('i', { class: 'pc-pad' })),
    h('div', { class: 'pc-lid' }, h('i', { class: 'pc-lidback' }),
      h('div', { class: 'pc-screen' }, scr.name, h('div', { class: 'ns-row down' }, '↓ ', scr.down), h('div', { class: 'ns-row up' }, '↑ ', scr.up)))), 'pc');

  // ---- router: lights for power, internet, Wi-Fi and the cable port -------
  const leds = { power: h('i', { class: 'rt-led' }), inet: h('i', { class: 'rt-led l-inet' }), wifi: h('i', { class: 'rt-led l-wifi' }), lan: h('i', { class: 'rt-led l-lan' }) };
  const gwText = h('small', {}, '');
  const router = hot(h('div', { class: 'nbox nw-router' },
    h('i', { class: 'nb-base' }), h('div', { class: 'nb-side f' }, Object.values(leds)), h('i', { class: 'nb-side b' }),
    h('div', { class: 'nb-side l' }, h('i', { class: 'nw-jack' })), h('i', { class: 'nb-side r' }),
    h('div', { class: 'nb-top rt-top' }, h('span', { class: 'nw-tag' }, 'Router', gwText)),
    h('i', { class: 'rt-ant a1' }), h('i', { class: 'rt-ant a1 x' }), h('i', { class: 'rt-ant a2' }), h('i', { class: 'rt-ant a2 x' })), 'router');

  // ---- the internet: a wire globe over a landing pad ----------------------
  const globe = h('div', { class: 'nw-globe' }, h('div', { class: 'nw-spin' },
    [0, 30, 60, 90, 120, 150].map((a) => h('i', { class: 'gm', style: `--a:${a}deg` })),
    [[0, 40], [-20, 34.6], [20, 34.6], [-34, 21], [34, 21]].map(([d, r]) => h('i', { class: 'gl' + (d ? '' : ' eq'), style: `--d:${d}px;--r:${r}px` }))));
  const inet = hot(h('div', { class: 'nw-inet' }, h('i', { class: 'nw-pad' }), h('i', { class: 'nw-beam' }), h('i', { class: 'nw-beam x' }), globe), 'inet');

  // ---- Wi-Fi: arcs fanning from the antennas to the lid; signal lights more of them
  const arcs = [70, 115, 160, 205, 250].map((r, i) => h('i', { class: 'arc', style: `--r:${r}px;--i:${i}` }));
  const wifiTag = tag('', 'Wi-Fi');
  const fan = hot(h('div', { class: 'nw-wifi' }, arcs, h('i', { class: 'nw-wifi-hit' }), wifiTag.el), 'wifi');

  // ---- cables on the bench: the Ethernet lead and the line out ------------
  const ETH = 'M196 160C236 160 232 226 286 222C332 219 322 168 372 168', WAN = 'M492 158H546';
  const cables = svg('0 0 660 300', 'nw-cables', `
    <path class="wan-line" d="${WAN}"/>
    <path class="flow w" data-k="wanUp" pathLength="100" d="${WAN}"/><path class="flow w rev" data-k="wanDown" pathLength="100" d="${WAN}"/>
    <g class="nw-eth"><path class="eth-shadow" d="${ETH}"/><path class="eth-main" pathLength="1" d="${ETH}"/>
      <path class="flow e" data-k="ethUp" pathLength="100" d="${ETH}"/><path class="flow e rev" data-k="ethDown" pathLength="100" d="${ETH}"/>
      <path class="eth-hit" d="${ETH}"/></g>`);
  const flows = {};
  cables.querySelectorAll('[data-k]').forEach((p) => { flows[p.dataset.k] = p; });
  hot(cables.querySelector('.nw-eth'), 'eth');

  const pcTag = tag('t-pc', 'This laptop'), ethTag = tag('t-eth', 'Ethernet'), inetTag = tag('t-inet', 'Internet');
  const world = h('div', { class: 'nw' }, h('i', { class: 'nw-floor' }), cables, h('i', { class: 'nw-plug p1' }), h('i', { class: 'nw-plug p2' }),
    pc, pcTag.el, router, inet, inetTag.el, fan, ethTag.el);

  // ---- inspector ---------------------------------------------------------
  const title = h('h2', { class: 'insp-title' }, '');
  const sub = h('div', { class: 'insp-sub' }, '');
  const meter = h('div', { class: 'insp-meter' }, h('i'));
  const rows = h('dl', { class: 'kv insp-rows' });
  const panel = h('div', { class: 'inspector' }, title, sub, meter, rows);

  // ---- rotate by dragging; a plain click on the bench returns to the overview
  const HOME = { rz: -18, rx: 60 };
  let rz = HOME.rz, rx = HOME.rx, zoom = 1, px = 0, py = 0;   // px, py: the right button's shift
  const applyView = () => {
    world.style.setProperty('--rz', `${rz}deg`); world.style.setProperty('--rx', `${rx}deg`); world.style.setProperty('--zoom', zoom.toFixed(3));
    world.style.setProperty('--px', `${px.toFixed(1)}px`); world.style.setProperty('--py', `${py.toFixed(1)}px`);
  };
  const endDrag = () => {
    const tap = drag && !drag.moved && !drag.onPart;
    drag = null; world.classList.remove('dragging');
    if (tap) pick(null);
  };
  const scene = h('div', { class: 'scene net',
    onpointerdown: (e) => { if (e.button !== 0) return; drag = { x: e.clientX, y: e.clientY, moved: false, onPart: !!e.target.closest('[data-part]') }; scene.setPointerCapture(e.pointerId); world.classList.add('dragging'); },
    onpointermove: (e) => {
      if (!drag) return;
      const dx = e.clientX - drag.x, dy = e.clientY - drag.y;
      if (Math.abs(dx) + Math.abs(dy) > 2) drag.moved = true;
      rz += dx * 0.45; rx = Math.max(8, Math.min(88, rx - dy * 0.3));
      drag.x = e.clientX; drag.y = e.clientY; applyView();
    },
    onpointerup: endDrag, onpointercancel: endDrag }, world);
  lapWheelZoom(scene, () => zoom, (z) => { px *= z / zoom; py *= z / zoom; zoom = z; applyView(); }, 0.5, 2.4);
  lapRightPan(scene, () => [px, py], (x, y) => { px = x; py = y; applyView(); }, () => zoom);
  // the bench is 660 wide; shrink it to fit a narrow window
  new ResizeObserver(([e]) => world.style.setProperty('--s', Math.max(0.5, Math.min(1.05, e.contentRect.width / 728)).toFixed(3))).observe(scene);
  const controls = h('div', { class: 'lapctl' },
    h('button', { class: 'btn sm', onclick: () => { rz = HOME.rz; rx = HOME.rx; zoom = 1; px = py = 0; applyView(); } }, 'Reset view'),
    h('span', { class: 'dim' }, 'Drag the bench to rotate it'));

  // ---- reading the data ---------------------------------------------------
  function links() {
    const info = D.info, ad = (info && info.adapters) || [];
    const of = (t) => ad.find((a) => a.type === t && a.primary) || ad.find((a) => a.type === t) || null;
    const wifiA = of('wifi'), ethA = of('ethernet');
    const primary = ad.find((a) => a.primary) || ethA || wifiA || ad[0] || null;
    const w = wifiA ? info.wifi : null;
    return { info, ad, wifiA, ethA, primary, w, online: ad.some((a) => a.inet),
      ssid: w ? w.ssid : wifiA ? wifiA.net || 'Connected' : '',
      port: ((info && info.ports) || []).find((p) => !p.up) || null,
      gw: (primary && primary.gw) || (ethA && ethA.gw) || (wifiA && wifiA.gw) || '' };
  }
  const rate = (a) => (a && D.rates && D.rates[a.name]) || null;
  const total = (...as) => { const rs = as.map(rate).filter(Boolean); return rs.length ? rs.reduce((t, r) => ({ rx: t.rx + r.rx, tx: t.tx + r.tx }), { rx: 0, tx: 0 }) : null; };
  const now = (r) => (r ? `↓ ${fmtBytes(r.rx)}/s, ↑ ${fmtBytes(r.tx)}/s` : 'Measuring…');
  const medium = (a) => (a.type === 'ethernet' ? 'Ethernet' : a.type === 'wifi' ? 'Wi-Fi' : a.name);

  // ---- what each part says about itself -----------------------------------
  function describe(id) {
    const { info, ad, wifiA, ethA, primary, w, online, ssid, port, gw } = links();
    if (!info) return { title: 'Network', sub: 'Reading your connections…', color: 'var(--dim)', meter: null, rows: [] };
    switch (id) {
      case 'wifi': {
        const sig = w && w.signal ? parseInt(w.signal, 10) : NaN;
        return { title: ssid || 'Wi-Fi', sub: 'Wi-Fi', color: 'var(--c-wifi)', meter: isNaN(sig) ? null : sig / 100, rows: wifiA ? [
          ethA && ['Role', ethA.primary ? 'Standing by while the cable carries your traffic' : 'Carrying your traffic'],
          ['Signal', w ? w.signal : '–'], ['Link speed', w ? `${w.rx} down, ${w.tx} up (Mbps)` : wifiA.speed],
          w && ['Standard', [w.radio, w.band, w.channel && `channel ${w.channel}`].filter(Boolean).join(', ')], w && ['Security', w.auth],
          ['Right now', now(rate(wifiA))], ['Address', wifiA.ip], ['Card', wifiA.desc], ['MAC', wifiA.mac]] : [['Status', 'Not connected']] };
      }
      case 'eth': return { title: ethA ? ethA.speed || 'Connected' : 'Ethernet', sub: 'Ethernet cable', color: 'var(--c-eth)', meter: null, rows: ethA ? [
        ['Status', ethA.primary ? 'Plugged in and carrying your traffic' : 'Plugged in'], ['Link speed', ethA.speed],
        ['Right now', now(rate(ethA))], ['Address', ethA.ip], ['Port', ethA.desc], ['MAC', ethA.mac]]
        : [['Status', port ? 'Not plugged in' : 'This laptop has no Ethernet port'], port && ['Port', port.desc]] };
      case 'router': return { title: gw || 'No router found', sub: 'Router', color: 'var(--c-fan)', meter: null, rows: primary ? [
        ['Reached over', [ethA, wifiA].filter((a) => a && a.gw).map(medium).join(' and ') || medium(primary)],
        ['Network', primary.net], ['Windows treats it as', primary.cat ? `${primary.cat} network` : '–'], ['Name lookups (DNS)', primary.dns]]
        : [['Status', 'Connect to Wi-Fi or plug in a cable to reach one']] };
      case 'inet': return { title: online ? 'Online' : 'No internet', sub: 'Internet', color: 'var(--accent)', meter: null, rows: [
        ['Status', online ? 'Reachable, by Windows’ own connectivity check' : primary ? 'The router answers, but nothing beyond it does' : 'No connection to check'],
        primary && ['Route', `${medium(primary)}, then ${gw || 'no router'}`], ['Right now', online ? now(total(wifiA, ethA)) : '–']] };
      case 'pc': {
        const others = ad.filter((a) => a !== wifiA && a !== ethA);
        return { title: info.host || 'This laptop', sub: 'This laptop', color: 'var(--text)', meter: null, rows: [
          ['Sending over', primary ? medium(primary) : 'Nothing connected'],
          wifiA && ['Wi-Fi address', wifiA.ip], ethA && ['Ethernet address', ethA.ip],
          wifiA && ['Wi-Fi MAC', wifiA.mac], ethA && ['Ethernet MAC', ethA.mac],
          others.length && ['Other adapters', others.map((a) => a.name).join(', ')]] };
      }
      default: {
        const t = total(wifiA, ethA);
        return { title: online ? `Online over ${medium(primary)}` : primary ? 'Connected, no internet' : 'Not connected', sub: 'Point at a part to inspect it', color: 'var(--dim)', meter: null, rows: [
          ['Wi-Fi', wifiA ? [ssid, w && w.signal].filter(Boolean).join(', ') : 'Not connected'],
          (ethA || port) && ['Ethernet', ethA ? `Plugged in, ${ethA.speed}` : 'Not plugged in'],
          ['Download', t ? `${fmtBytes(t.rx)}/s` : '–'], ['Upload', t ? `${fmtBytes(t.tx)}/s` : '–'], ['Router', gw]] };
      }
    }
  }

  function render() {
    const d = describe(active);
    title.textContent = d.title; sub.textContent = d.sub;
    panel.style.setProperty('--pc', d.color);
    meter.style.visibility = d.meter == null ? 'hidden' : 'visible';
    meter.firstChild.style.width = `${Math.max(0, Math.min(1, d.meter || 0)) * 100}%`;
    rows.replaceChildren(...d.rows.filter(Boolean).flatMap(([k, v]) => [h('dt', {}, k), h('dd', {}, String(v || '–'))]));
  }
  function pick(id) {
    if (drag || id === active) return;
    if (active && parts[active]) parts[active].classList.remove('on');
    active = id;
    if (id && parts[id]) parts[id].classList.add('on');
    render();
  }

  // Tempo of a moving stream: 0 still, then three speeds (up to 100 KB/s, up to 2 MB/s, beyond).
  const tempo = (bytes) => String(!bytes || bytes < 1024 ? 0 : bytes < 102400 ? 1 : bytes < 2097152 ? 2 : 3);
  function update(key, data) {
    D[key] = data;
    const { info, wifiA, ethA, primary, w, online, ssid, gw } = links();
    const cls = world.classList;
    cls.toggle('has-wifi', !!wifiA); cls.toggle('has-eth', !!ethA); cls.toggle('online', online);
    cls.toggle('wifi-standby', !!(wifiA && ethA && ethA.primary));
    fan.tabIndex = wifiA ? 0 : -1;
    if ((active === 'wifi' && !wifiA) || (active === 'eth' && !ethA)) { parts[active].classList.remove('on'); active = null; }

    const sig = w && w.signal ? parseInt(w.signal, 10) : NaN, lit = isNaN(sig) ? arcs.length : Math.max(1, Math.ceil(sig / 20));
    arcs.forEach((a, i) => a.classList.toggle('lit', !!wifiA && i < lit));
    leds.power.classList.toggle('lit', !!info); leds.inet.classList.toggle('lit', online);
    leds.wifi.classList.toggle('lit', !!wifiA); leds.lan.classList.toggle('lit', !!ethA);

    scr.name.textContent = (info && info.host) || '';
    gwText.textContent = gw;
    pcTag.small.textContent = (primary && primary.ip) || '';
    wifiTag.small.textContent = wifiA ? [ssid, w && w.signal].filter(Boolean).join(', ') : '';
    ethTag.small.textContent = (ethA && ethA.speed) || '';
    inetTag.small.textContent = !info ? '' : online ? 'Online' : 'No connection';

    const rw = rate(wifiA), re = rate(ethA), t = total(wifiA, ethA);
    scr.down.textContent = t ? `${fmtBytes(t.rx)}/s` : '–'; scr.up.textContent = t ? `${fmtBytes(t.tx)}/s` : '–';
    fan.dataset.tempo = tempo(rw && rw.rx + rw.tx);
    flows.ethUp.dataset.tempo = tempo(re && re.tx); flows.ethDown.dataset.tempo = tempo(re && re.rx);
    flows.wanUp.dataset.tempo = tempo(online && t && t.tx); flows.wanDown.dataset.tempo = tempo(online && t && t.rx);
    render();
  }

  applyView(); render();
  return { el: h('div', { class: 'hero' }, h('div', { class: 'stage' }, scene, controls), panel), update };
}
