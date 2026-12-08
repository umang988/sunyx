'use strict';
/* Remote control page: a phone sees this laptop's screen and controls it, and starts it up. Uses the helpers from
   app.js (h, api, toast, every, ask, loading, adminNote). The laptop side is Sunyx Remote, a Windows service that this
   page installs (remote/, native/Api/RemoteApi.cs); the phone side is the Sunyx Remote app for Android (phone/). */

const RM_PHONE = '<rect x="3.5" y="6" width="9" height="15" rx="2"/><path d="M7 18h2"/><path d="M15.5 9.5a4 4 0 0 1 0 6"/><path d="M18.5 6.5a8.5 8.5 0 0 1 0 12"/>';

async function remotePage(root) {
  root.append(loading());
  let st = await api('remote.status');
  let wake = null, busy = false;

  const statusCard = h('div', { class: 'card span5' });
  const pairCard = h('div', { class: 'card span7' });
  const phonesCard = h('div', { class: 'card span6 rm-short' });
  const wakeCard = h('div', { class: 'card span6' });
  const host = () => st.host || null;
  const running = () => st.installed && st.state === 'Running';
  const can = () => st.admin || st.test;

  // Calls that answer with the whole state, or with the service's own part of it (pairing, phones).
  const run = async (name, args, okMsg) => {
    if (busy) return false;
    busy = true; draw();
    let ok = false;
    try {
      const r = await api(name, args);
      if (r && 'installed' in r) st = r; else if (r && r.version) st.host = r;
      if (okMsg) toast(okMsg);
      ok = true;
    } catch (e) { toast(e.message, true); }
    busy = false; draw();
    return ok;
  };
  const btn = (label, fn, cls, off) => h('button', { class: 'btn' + (cls ? ` ${cls}` : ''), disabled: busy || off, onclick: fn }, label);

  // ---- on or off
  function drawStatus() {
    const hs = host();
    const pending = /Pending/.test(st.state || '');
    const [big, pill, pillCls] = !st.installed ? ['Off', 'Not set up', '']
      : running() ? ['On', st.test ? 'Test copy' : 'Running', 'ok']
        : !st.on ? ['Off', 'Turned off', '']
          : pending ? ['…', st.state === 'Start Pending' ? 'Starting' : 'Stopping', 'warn'] : ['Off', 'Stopped', 'warn'];
    statusCard.replaceChildren(h('h3', {}, 'Remote control'),
      !st.available ? h('div', { class: 'note' }, h('span', {}, 'Sunyx Remote is not built into this copy of Sunyx. Build it with native\\build.cmd.')) : null,
      h('div', { class: 'rm-state' }, h('span', { class: 'big' }, big), h('span', { class: 'pill ' + pillCls }, pill)),
      h('div', { class: 'sub rm-why' }, 'A phone you pair here sees this laptop\'s screen and controls it, also at the sign-in and lock screens, and can start it up. No other phone can connect.'),
      st.hostError && running() ? h('div', { class: 'sub rm-err' }, st.hostError) : null,
      st.outdated ? h('div', { class: 'sub' }, 'This Sunyx has a newer Sunyx Remote than the one installed.') : null,
      st.test ? null : h('div', { class: 'rm-actions' },
        running() || (st.installed && st.on && pending)
          ? btn('Turn off', () => run('remote.disable', {}, 'Remote control is off'), '', !st.admin)
          : btn('Turn on', () => run('remote.enable', {}, 'Remote control is on'), 'primary', !st.admin || !st.available),
        st.outdated ? btn('Update it', () => run('remote.update', {}, 'Sunyx Remote updated'), '', !st.admin) : null),
      hs ? h('dl', { class: 'kv rm-kv' },
        h('dt', {}, 'Laptop'), h('dd', {}, hs.name),
        h('dt', {}, 'Addresses'), h('dd', {}, hs.addresses.length ? hs.addresses.join(', ') : 'Not on a network'),
        h('dt', {}, 'Screen'), h('dd', {}, hs.desk === 'Winlogon' ? 'Sign-in or lock screen' : hs.desk === 'Test' ? 'Test screen' : 'Desktop'),
        h('dt', {}, 'Version'), h('dd', {}, hs.version)) : null,
      st.installed && !st.test ? h('div', { class: 'rm-foot' },
        h('button', { class: 'btn sm danger', disabled: busy || !st.admin, onclick: removeIt }, 'Remove from this PC')) : null);
  }

  async function removeIt() {
    const n = (host()?.devices || []).length;
    if (!await ask({ title: 'Remove Sunyx Remote?', risk: 'caution', ok: 'Remove',
      text: `The service, its firewall rules and its certificate are removed${n ? `, and ${n === 1 ? 'the paired phone has' : `all ${n} paired phones have`} to be paired again` : ''}. Turning it on later installs it again.` })) return;
    run('remote.remove', { ack: true }, 'Sunyx Remote removed');
  }

  // ---- pairing
  const countdown = h('span');
  function tick() {
    const p = host()?.pairing;
    if (!p) return;
    const left = Math.max(0, Math.round((p.until - Date.now()) / 1000));
    countdown.textContent = left ? `Works once, for ${Math.floor(left / 60)}:${String(left % 60).padStart(2, '0')}` : 'Expired';
  }
  function drawPair() {
    const hs = host(), p = hs?.pairing;
    const off = !running() || !hs;
    pairCard.replaceChildren(h('h3', {}, 'Pair a phone'),
      p ? h('div', { class: 'rm-code' },
        h('div', { class: 'rm-digits', 'aria-label': `Pairing code ${p.code.split('').join(' ')}` }, p.code.slice(0, 3), h('span'), p.code.slice(3)),
        h('div', { class: 'rm-codeside' }, h('div', { class: 'sub' }, countdown), btn('Stop', () => run('remote.stopPair'), 'sm'))) : null,
      h('ol', { class: 'rm-steps' },
        h('li', {}, 'Get the ', h('b', {}, 'Sunyx Remote'), ' app on the phone. On the phone\'s browser, open ',
          hs?.addresses?.length ? h('code', {}, `https://${hs.addresses[0]}:${hs.port}`) : 'this laptop\'s address',
          ', go past the certificate warning (the laptop signs its own) and tap ', h('i', {}, 'get the Android app'), '.'),
        h('li', {}, 'In the app, tap ', h('b', {}, 'Search this Wi-Fi'), ', then ', h('b', {}, 'Pair'), ` next to ${hs?.name || 'this laptop'}.`),
        h('li', {}, p ? 'Type the code above.' : 'Press the button below and type the code it shows.')),
      p ? null : h('div', { class: 'rm-actions' }, btn('Pair a phone', () => run('remote.pair'), 'primary', off || !can())),
      off ? h('div', { class: 'sub' }, st.installed ? 'Remote control has to be on to pair a phone.' : 'Turn on remote control first.') : null);
    tick();
  }

  // ---- paired phones
  const ago = (ms) => {
    const s = Math.max(0, (Date.now() - ms) / 1000);
    return s < 90 ? 'just now' : s < 5400 ? `${Math.round(s / 60)} min ago` : s < 129600 ? `${Math.round(s / 3600)} h ago` : `${Math.round(s / 86400)} days ago`;
  };
  async function forget(d) {
    if (!await ask({ title: `Forget ${d.name}?`, text: 'It is disconnected now and cannot connect again until it is paired again.', ok: 'Forget' })) return;
    run('remote.forget', { id: d.id }, `${d.name} forgotten`);
  }
  function drawPhones() {
    const hs = host();
    const list = hs ? hs.devices : [];
    phonesCard.replaceChildren(h('h3', {}, 'Paired phones', list.length ? h('span', { class: 'dim' }, String(list.length)) : null),
      !hs ? h('div', { class: 'sub' }, !st.installed ? 'None yet.' : !running() ? 'Shown while remote control is on.' : !can() ? 'Shown to administrators.' : (st.hostError || 'Asking Sunyx Remote…'))
        : !list.length ? h('div', { class: 'sub' }, 'No phone is paired yet.')
          : h('div', { class: 'rm-phones' }, list.map((d) => {
            const c = hs.clients.find((x) => x.device === d.name);
            return h('div', { class: 'rm-phone' },
              svgIcon(RM_PHONE),
              h('div', { class: 'rm-who' }, h('b', {}, d.name),
                h('small', {}, d.online ? `Connected${c ? ` from ${c.ip}` : ''}${c && c.watching ? ', watching the screen' : ''}` : `Last seen ${ago(d.seen)} · paired ${new Date(d.added).toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' })}`)),
              d.online ? h('span', { class: 'pill ok' }, c && c.watching ? 'Watching' : 'Online') : null,
              btn('Forget', () => forget(d), 'sm', !can()));
          })));
  }

  // ---- starting up from the phone
  function check(ok, label, text, extra) {
    return h('div', { class: 'rm-check' },
      h('span', { class: 'pill ' + (ok === true ? 'ok' : ok === false ? 'warn' : '') }, label),
      h('div', {}, text, extra || null));
  }
  function drawWake() {
    const kids = [h('h3', {}, 'Start it from the phone')];
    if (!wake) kids.push(loading('Checking the network cards…'));
    else if (wake.error) kids.push(h('div', { class: 'sub' }, `Could not check: ${wake.error}`));
    else {
      const wired = wake.cards.find((c) => c.wired), wifi = wake.cards.find((c) => !c.wired);
      const on = (v) => /enabled/i.test(v || '');
      kids.push(
        h('div', { class: 'sub rm-why' }, 'Wake in the app sends a wake-up packet over the network. Over Wi-Fi it starts the laptop from sleep. From shut down it takes a network cable, with the charger plugged in.'),
        wired ? check(wired.status === 'Up', wired.status === 'Up' ? 'Plugged in' : 'Not plugged in', h('span', {}, h('b', {}, 'Network cable'), ` (${wired.desc})`)) : check(false, 'None', h('b', {}, 'No network cable port found')),
        wired ? check(on(wired.magic) && on(wired.s5), on(wired.magic) && on(wired.s5) ? 'Listening' : 'Off',
          h('span', {}, h('b', {}, 'Wake-up from shut down'), ' on the cable\'s network card'),
          on(wired.magic) && on(wired.s5) ? null : h('div', { class: 'sub' }, `Turn on “Wake on Magic Packet” and “Wake On Magic Packet From S5” in Device Manager: ${wired.desc}, Advanced.`)) : null,
        wifi ? check(on(wifi.magic), on(wifi.magic) ? 'Listening' : 'Off', h('span', {}, h('b', {}, 'Wake-up from sleep'), ' over Wi-Fi')) : null,
        check(wake.fastStartup === false, wake.fastStartup ? 'On' : wake.fastStartup === false ? 'Off' : 'Unknown',
          h('span', {}, h('b', {}, 'Fast Startup'), wake.fastStartup ? ': with it on, Shut down leaves the network card too deeply asleep on many laptops.' : ''),
          wake.fastStartup ? h('div', { class: 'rm-inline' }, btn('Turn Fast Startup off', fastOff, 'sm', !st.admin || st.test)) : null),
        h('div', { class: 'sub rm-why' }, 'To try it: shut down, wait a minute, then press Wake in the app. If the laptop stays off, its firmware does not wake from shut down; waking from sleep still works.'),
        h('div', { class: 'sub rm-why' }, 'Away from home, wake-up packets do not reach the laptop, but remote control does with ', h('b', {}, 'Tailscale'), ' on the laptop and the phone: add the laptop\'s Tailscale address in the app.'));
    }
    wakeCard.replaceChildren(...kids);
  }
  async function fastOff() {
    if (busy) return;
    busy = true; draw();
    try { wake.fastStartup = await api('remote.fastStartup', { on: false }); toast('Fast Startup is off'); }
    catch (e) { toast(e.message, true); }
    busy = false; draw();
  }

  function draw() { drawStatus(); drawPair(); drawPhones(); drawWake(); }
  draw();
  root.replaceChildren(
    can() ? null : adminNote('Turning remote control on and pairing a phone'),
    h('div', { class: 'grid' }, statusCard, pairCard, phonesCard, wakeCard));

  api('remote.wake').then((w) => { wake = w; drawWake(); }, (e) => { wake = { error: e.message }; drawWake(); });
  every(1000, async () => tick());
  every(3000, async () => {
    if (busy) return;
    const next = await api('remote.status');
    if (busy) return;
    const changed = JSON.stringify(next) !== JSON.stringify(st);
    st = next;
    if (changed) { drawStatus(); drawPair(); drawPhones(); }
  });
}
