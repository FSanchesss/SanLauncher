/* SanLauncher web UI. Talks to the C# host through WebView2 messages; animated with GSAP; works with a controller. */
'use strict';

// ---------------- bridge ----------------
const pending = new Map();
let seq = 0;
const handlers = {};
function call(cmd, args = {}) {
  return new Promise((resolve, reject) => {
    const id = ++seq;
    pending.set(id, { resolve, reject });
    window.chrome.webview.postMessage({ id, cmd, args });
  });
}
window.chrome.webview.addEventListener('message', (e) => {
  const m = e.data;
  if (m.id && pending.has(m.id)) {
    const p = pending.get(m.id);
    pending.delete(m.id);
    m.ok ? p.resolve(m.data) : p.reject(new Error(m.error || 'error'));
  } else if (m.event && handlers[m.event]) {
    handlers[m.event](m.data);
  }
});
window.addEventListener('error', (e) => call('log', { text: `${e.message} @${e.lineno}` }));
window.addEventListener('unhandledrejection', (e) => call('log', { text: String(e.reason) }));

// ---------------- helpers ----------------
const $ = (s, r = document) => r.querySelector(s);
const $$ = (s, r = document) => [...r.querySelectorAll(s)];
let S = {};
const t = (k) => S[k] ?? k;
const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) gsap.globalTimeline.timeScale(20);

let app = { profiles: [], selected: '', settings: {}, state: {}, art: [], runtime: {} };
let page = 'play';
const ORDER = ['play', 'profiles', 'saves', 'xbox', 'mp', 'mods', 'news', 'support', 'settings'];
const META = {
  play: ['NavHome', 'SubHome'], profiles: ['NavInstalls', 'SubInstalls'], saves: ['NavSaves', 'SubSaves'], xbox: ['NavXbox', 'SubXbox'],
  mp: ['NavMp', 'SubMp'], mods: ['NavMods', 'SubMods'], news: ['NavNews', 'SubNews'], support: ['Support', 'SubSupport'], settings: ['NavSettings', 'SubSettings'],
};
const tf = (k, ...a) => a.reduce((s, v, i) => s.replaceAll(`{${i}}`, v), t(k));
const abbr = (n) => {
  const w = String(n || '?').replace(/[^A-Za-z0-9 ]+/g, ' ').trim().split(/\s+/);
  return (w.length > 1 ? w[0][0] + w[1][0] : w[0].slice(0, 2)).toUpperCase();
};

// A button that opens another site carries that site's logo, so it is clear where it leads.
const SITES = { 'github.com': 'github', 'gamebanana.com': 'gamebanana', 'discord.gg': 'discord', 'discord.com': 'discord',
  'youtube.com': 'youtube', 'youtu.be': 'youtube', 'ko-fi.com': 'kofi', 'livepix.gg': 'pix' };
function site(url) {
  let host = '';
  try { host = new URL(url).hostname.replace(/^www\./, ''); } catch { return ''; }
  return `<i class="site" data-icon="s-${SITES[host] || 'global'}"></i>`;
}

function applyStrings() {
  $$('[data-t]').forEach((el) => { el.textContent = t(el.dataset.t); });
  $$('[data-ph]').forEach((el) => { el.placeholder = t(el.dataset.ph); });
  $$('[data-tip]').forEach((el) => el.setAttribute('aria-label', t(el.dataset.tip)));
  setTitle();
}
function setTitle() {
  const [a, b] = META[page];
  $('#pageTitle').textContent = t(a);
  $('#pageSub').textContent = page === 'play' && app.state && app.state.ready === false ? t('SubHomeNot') : t(b);
}

function toast(text, err = false) {
  const el = $('#toast');
  el.textContent = text;
  el.classList.toggle('err', err);
  gsap.killTweensOf(el);
  gsap.timeline()
    .fromTo(el, { opacity: 0, y: 16, scale: .96 }, { opacity: 1, y: 0, scale: 1, duration: .35, ease: 'back.out(1.6)' })
    .to(el, { opacity: 0, y: 8, duration: .3, ease: 'power2.in' }, '+=3.4');
}

let modalDone = null;
// `opt`: an optional tick box; a yes with it ticked resolves 'opt'.
function confirmBox(title, text, check = '', opt = '', list = null) {
  return new Promise((resolve) => {
    const m = $('#modal');
    $('#modalTitle').textContent = title;
    $('#modalText').textContent = text;
    const ml = $('#modalList');
    ml.hidden = !list?.length;
    ml.innerHTML = list?.length ? list.map((x) => `<div>${x}</div>`).join('') : '';
    // An explicit "I did it" box: Continue stays off until it is ticked.
    $('#modalCheck').hidden = !check && !opt;
    $('#modalCheckText').textContent = check || opt;
    $('#modalCheckBox').checked = false;
    $('#modalYes').disabled = !!check;
    $('#modalCheckBox').onchange = () => { if (check) $('#modalYes').disabled = !$('#modalCheckBox').checked; };
    m.hidden = false;
    gsap.fromTo(m, { opacity: 0 }, { opacity: 1, duration: .2 });
    gsap.fromTo('.modal-box', { y: 30, scale: .96, opacity: 0 }, { y: 0, scale: 1, opacity: 1, duration: .4, ease: 'power3.out' });
    modalDone = (v) => {
      modalDone = null;
      gsap.to(m, { opacity: 0, duration: .18, onComplete: () => { m.hidden = true; } });
      resolve(v);
    };
    $('#modalYes').onclick = () => modalDone && modalDone(opt && $('#modalCheckBox').checked ? 'opt' : true);
    $('#modalNo').onclick = () => modalDone && modalDone(false);
  });
}

async function run(btn, fn) {
  if (btn) btn.disabled = true;
  try { return await fn(); }
  catch (e) { toast(e.message, true); }
  finally { if (btn) btn.disabled = false; }
}

// ---------------- window ----------------
$$('[data-win]').forEach((b) => b.addEventListener('click', () => call('win', { action: b.dataset.win })));
for (const area of [$('#titlebar'), $('#top'), $('#rail')]) {
  area.addEventListener('mousedown', (e) => {
    if (e.button !== 0 || e.target.closest('button, input, textarea, a')) return;
    call('win', { action: 'drag' });
  });
}
// The page covers the whole window, so its edges resize it: thin grips along each side and corner.
for (const d of ['n', 's', 'e', 'w', 'ne', 'nw', 'se', 'sw']) {
  const g = document.createElement('div');
  g.className = `grip grip-${d}`;
  g.addEventListener('mousedown', (e) => { if (e.button === 0) { e.preventDefault(); call('win', { action: `resize:${d}` }); } });
  document.body.append(g);
}
handlers['win.state'] = (d) => document.documentElement.classList.toggle('maxed', !!d.max);
for (const area of [$('#titlebar'), $('#top')]) area.addEventListener('dblclick', (e) => { if (!e.target.closest('button')) call('win', { action: 'max' }); });

// Icon-only buttons say what they do on hover: beside the rail, above everything else.
const tip = $('#tip');
document.addEventListener('mouseover', (e) => {
  const el = e.target.closest('[data-tip]');
  if (!el) return;
  tip.textContent = t(el.dataset.tip);
  const r = el.getBoundingClientRect(), side = !!el.closest('#rail');
  const tw = tip.offsetWidth, th = tip.offsetHeight;
  let x = side ? r.right + 10 : r.left + r.width / 2 - tw / 2;
  let y = side ? r.top + r.height / 2 - th / 2 : r.top - th - 8;
  x = Math.max(8, Math.min(innerWidth - tw - 8, x));
  if (y < 8) y = r.bottom + 8;
  gsap.killTweensOf(tip);
  gsap.set(tip, { left: x, top: y });
  gsap.to(tip, { opacity: 1, duration: .15, delay: .3 });
});
document.addEventListener('mouseout', (e) => {
  if (!e.target.closest('[data-tip]')) return;
  gsap.killTweensOf(tip);
  gsap.to(tip, { opacity: 0, duration: .1 });
});

// ---------------- art carousel (character art only) ----------------
const art = { list: [], i: -1, front: $('#slideA'), back: $('#slideB'), timer: null };
function shuffle(a) { for (let i = a.length - 1; i > 0; i--) { const j = Math.floor(Math.random() * (i + 1)); [a[i], a[j]] = [a[j], a[i]]; } return a; }

function showArt(entry) {
  const img = new Image();
  img.onerror = () => fetch(entry.url)
    .then((r) => call('log', { text: `art did not load: ${entry.url} (HTTP ${r.status} ${r.headers.get('content-type')})` }))
    .catch((e) => call('log', { text: `art did not load: ${entry.url} (${e.message})` }));
  img.onload = () => {
    const { front, back } = art;
    back.style.backgroundImage = `url("${entry.url}")`;
    gsap.killTweensOf(back);
    const dir = Math.random() < .5 ? 1 : -1;
    gsap.set(back, { opacity: 0, scale: 1.05, xPercent: 1.6 * dir, yPercent: .8 });
    gsap.to(back, { scale: 1.16, xPercent: -1.6 * dir, yPercent: -.8, duration: 14, ease: 'none' });
    gsap.to(back, { opacity: 1, duration: 1.6, ease: 'sine.inOut' });
    gsap.to(front, { opacity: 0, duration: 1.6, ease: 'sine.inOut' });
    art.front = back; art.back = front;
  };
  img.src = entry.url;
}
function nextArt() { if (!art.list.length) return; art.i = (art.i + 1) % art.list.length; showArt(art.list[art.i]); }
function setArt(list) {
  art.list = shuffle(list.slice());
  art.i = -1;
  clearInterval(art.timer);
  if (art.list.length) { nextArt(); art.timer = setInterval(nextArt, 9000); }
  else gsap.to([art.front, art.back], { opacity: 0, duration: .6 });
}
handlers['art.added'] = (entry) => {
  art.list.splice(art.i + 1, 0, entry);
  if (art.list.length === 1) { nextArt(); clearInterval(art.timer); art.timer = setInterval(nextArt, 9000); }
};

// ---------------- menu and pages ----------------
function moveHighlight(btn, instant) {
  if (!btn) return;
  gsap.to('#hl', { y: btn.offsetTop, x: btn.offsetLeft, duration: instant ? 0 : .45, ease: 'power3.out' });
}

function go(p) {
  if (p === page || !ORDER.includes(p)) return;
  const from = $(`#page-${page}`), to = $(`#page-${p}`);
  const btn = $(`#menu button[data-page="${p}"]`);
  $$('#menu button').forEach((b) => b.classList.toggle('on', b === btn));
  moveHighlight(btn);
  page = p;
  setTitle();
  clearPadFocus();
  $('#promptPlay').hidden = p !== 'play';
  $('#promptBack').hidden = p === 'play';
  gsap.killTweensOf(from);
  gsap.to(from, {
    opacity: 0, x: 16, duration: .18, ease: 'power2.in',
    onComplete: () => {
      from.hidden = true;
      gsap.set(from, { clearProps: 'transform,opacity' });
      to.hidden = false;
      // No transform left on the page: the installation drawer inside it is position: fixed.
      gsap.fromTo([...to.children].filter((c) => !c.hidden && c.id !== 'editor'), { y: 22, opacity: 0 },
        { y: 0, opacity: 1, duration: .5, ease: 'power3.out', stagger: .06, clearProps: 'transform,opacity' });
    },
  });

  if (detailsOpen) toggleDetails(false);
  if (p === 'profiles') loadInstalls();
  if (p === 'saves') loadSaves();
  if (p === 'xbox') bandArt();
  if (p === 'mp') loadServers();
  if (p === 'mods') { loadMods(); loadModState(); }
  if (p === 'settings') loadPre();
  if (p === 'news') loadNews();
  if (p === 'support') loadGoal();
  if (p === 'settings') fillSettings();
}
const stepPage = (by) => go(ORDER[(ORDER.indexOf(page) + by + ORDER.length) % ORDER.length]);

$$('#menu button[data-page]').forEach((b) => b.addEventListener('click', () => go(b.dataset.page)));
$('#promptBack').addEventListener('click', () => go('play'));
$('#promptPlay').addEventListener('click', () => play());
$('#bell').addEventListener('click', () => go('news'));
$('#storyGo').addEventListener('click', () => go('saves'));
$('#allNews').addEventListener('click', () => go('mods'));
$('#xboxPromo').addEventListener('click', () => go('xbox'));
$('#gearBtn').addEventListener('click', () => { go('profiles'); setTimeout(openEditor, 240); });

document.addEventListener('keydown', (e) => {
  if (!$('#modal').hidden) {
    if (e.key === 'Enter') { e.preventDefault(); modalDone && modalDone(true); }
    if (e.key === 'Escape') { e.preventDefault(); modalDone && modalDone(false); }
    return;
  }
  if (['INPUT', 'TEXTAREA', 'SELECT'].includes(document.activeElement?.tagName)) return;
  if (e.key === 'Escape' && !$('#editor').hidden) { closeEditor(); e.preventDefault(); }
  else if (e.key === 'Escape' && page === 'play' && detailsOpen) { toggleDetails(false); e.preventDefault(); }
  else if (e.key === 'Escape' && page !== 'play') { go('play'); e.preventDefault(); }
  else if (page === 'play' && e.key === 'Enter') { play(); e.preventDefault(); }
  else if (page === 'play' && (e.key === 'd' || e.key === 'D')) toggleDetails();
  else if (page === 'play' && e.key === 'ArrowLeft') stepProfile(-1);
  else if (page === 'play' && e.key === 'ArrowRight') stepProfile(1);
  else if (e.key === 'ArrowUp' || e.key === 'ArrowDown') { stepPage(e.key === 'ArrowDown' ? 1 : -1); e.preventDefault(); }
});

// ---------------- installations: console drawing and tags ----------------
const dlssName = { dlaa: 'DLAA', quality: 'Quality', balanced: 'Balanced', performance: 'Performance', ultraperformance: 'Ultra Perf.' };
// Series S scene height by DLSS mode (VIctory: 720 quality, 626 balanced, 540 performance, 360 ultra performance).
const sHeight = { quality: '720p', balanced: '626p', performance: '540p', ultraperformance: '360p' };
// The same facts as plain words, for the play card: a short line, and the rest folded in Details.
function facts(p) {
  const f = { vr: !!p.vr };
  if (larpMode()) {
    const l = p[optKey()] || {};
    f.build = optKey() === 'vodka' ? 'VODKA' : 'larp';
    f.res = l.resolution ? l.resolution.split('x')[1] + 'p' : (p.console === 'series-x' ? 'Series X' : 'Series S');
    f.up = l.upscaler && l.upscaler !== 'off' ? `${l.upscaler.toUpperCase()}${l.upscaler_mode ? ' ' + (upName[l.upscaler_mode] || l.upscaler_mode) : ''}` : '';
    f.fps = l.frame_rate ? l.frame_rate + ' FPS' : t('NoCap');
    f.fg = l.frame_generation && l.frame_generation !== 'off' ? `Frame Gen ${l.frame_generation}` : '';
    const shadows = LARP_SHADOWS.filter((k) => l[k]).length;
    f.screen = shadows ? [`${cap(t('SectionLarpShadows'))} · ${shadows}`] : [];
    return f;
  }
  const f1 = p.f1 || {};
  f.build = app.runtime?.current?.name || 'VIctory';
  f.res = p.console === 'series-x' ? (p.resolution === '4k' ? '4K' : p.resolution === '1080to1440' ? '1080p → 1440p' : '1440p') : (sHeight[p.dlss] || '720p');
  f.up = p.dlss && p.dlss !== 'off' ? `DLSS ${dlssName[p.dlss] || p.dlss}` : '';
  f.rt = f1.VICTORY_BVH_BUILDER === '1';
  f.fps = p.fps && p.fps < 1000 ? p.fps + ' FPS' : t('NoCap');
  f.fg = p.frameGen ? `Frame Gen ${p.frameGenX || 2}×${p.fgType && p.fgType !== 'auto' ? ' · ' + p.fgType.toUpperCase() : ''}` : '';
  f.screen = [f1.VICTORY_FULLSCREEN === '1' && t('FullscreenChip'), f1.VICTORY_MNK === '1' && t('MnkChip')].filter(Boolean);
  return f;
}
const cap = (x) => String(x).charAt(0) + String(x).slice(1).toLowerCase();
function summary(p) {
  const f = facts(p);
  return [f.vr && 'VR', larpMode() && f.build, f.res, f.up].filter(Boolean).slice(0, 3).map(esc).join('<i class="sep">·</i>');
}
function detailRows(p) {
  const f = facts(p);
  const row = (label, parts) => (parts.some(Boolean) ? `<div class="drow"><span>${esc(t(label))}</span><b>${parts.filter(Boolean).map(esc).join(' · ')}</b></div>` : '');
  return row('DPicture', [f.res, f.up, f.rt && 'Ray tracing'])
    + row('DPerf', [f.fps, f.fg])
    + row('DScreen', f.screen)
    + row('DBuild', [f.build, f.vr && 'VR']);
}

// Details: closed by default, so the card stays clean; Y on the pad or the button opens it.
let detailsOpen = false;
function toggleDetails(open = !detailsOpen) {
  detailsOpen = open;
  const box = $('#profileDetails'), btn = $('#detailsBtn');
  btn.setAttribute('aria-expanded', String(open));
  btn.classList.toggle('open', open);
  gsap.killTweensOf(box);
  if (open) {
    box.hidden = false;
    gsap.fromTo(box, { x: 24, opacity: 0 }, { x: 0, opacity: 1, duration: .38, ease: 'power3.out' });
    gsap.fromTo(box.querySelectorAll('.drow, .dlabel, .ctrlpick, .link'), { y: 8, opacity: 0 }, { y: 0, opacity: 1, duration: .3, stagger: .035, delay: .06 });
  } else {
    gsap.to(box, { x: 16, opacity: 0, duration: .2, ease: 'power2.in', onComplete: () => { box.hidden = true; gsap.set(box, { clearProps: 'transform,opacity' }); } });
  }
}
$('#detailsBtn').addEventListener('click', () => toggleDetails());
$('#detailsClose').addEventListener('click', () => toggleDetails(false));

const consoleBadge = (c) => `<span class="cglyph" data-console="${c === 'series-x' ? 'series-x' : 'series-s'}"></span><b>${c === 'series-x' ? 'SERIES X' : 'SERIES S'}</b>`;

const current = () => app.profiles.find((p) => p.id === app.selected) || app.profiles[0];

function renderProfile(dir = 0) {
  const p = current();
  if (!p) return;
  const box = $('#optval');
  const set = () => {
    $('#consoleBadge').innerHTML = consoleBadge(p.console);
    $('#profileName').textContent = p.name;
    $('#profileSummary').innerHTML = summary(p);
    $('#detailRows').innerHTML = detailRows(p);
    $('#detailsTitle').textContent = p.name;
    paintConsoles(box); paintIcons(box);
  };
  if (!dir) set();
  else gsap.timeline()
    .to(box.children, { x: -30 * dir, opacity: 0, duration: .16, ease: 'power2.in' })
    .add(set)
    .fromTo(box.children, { x: 30 * dir, opacity: 0 }, { x: 0, opacity: 1, duration: .34, ease: 'power3.out', stagger: .04 });
  $('#profileDots').innerHTML = app.profiles.map((x) => `<span class="${x.id === p.id ? 'on' : ''}"></span>`).join('');
  const mode = (p.f1 || {}).VICTORY_CONTROLS || 'gamepad';
  $$('#ctrlPick button').forEach((b) => b.classList.toggle('on', b.dataset.v === (mode === '' ? 'gamepad' : mode)));
}

// Controls of the selected installation: the game's own prompts follow them.
async function setControls(mode) {
  const p = current();
  if (!p) return;
  const f1 = { ...(p.f1 || {}), VICTORY_CONTROLS: mode };
  // Keyboard and mouse also need VIctory's mouse-and-keyboard layer; a pad does not.
  if (mode === 'keyboard') f1.VICTORY_MNK = '1'; else delete f1.VICTORY_MNK;
  const r = await call('profile.save', { profile: { ...p, f1 } });
  app.profiles = r.profiles; app.selected = r.selected;
  renderProfile();
  const b = $(`#ctrlPick button[data-v="${mode}"]`);
  if (b) gsap.fromTo(b, { scale: .92 }, { scale: 1, duration: .35, ease: 'back.out(2)' });
  toast(t('CtrlSaved').replace('{0}', b ? b.textContent.trim() : mode));
}
$$('#ctrlPick button').forEach((b) => b.addEventListener('click', () => setControls(b.dataset.v).catch((e) => toast(e.message, true))));

async function stepProfile(by) {
  if (!app.profiles.length) return;
  const i = app.profiles.findIndex((p) => p.id === app.selected);
  const next = app.profiles[(i + by + app.profiles.length) % app.profiles.length];
  app.selected = next.id;
  renderProfile(by);
  const r = await call('profile.select', { id: next.id });
  app.profiles = r.profiles; app.selected = r.selected;
}
$('#prevProfile').addEventListener('click', () => stepProfile(-1));
$('#nextProfile').addEventListener('click', () => stepProfile(1));

$('#editInstall').addEventListener('click', () => { toggleDetails(false); go('profiles'); setTimeout(openEditor, 240); });

function renderState(st) {
  app.state = st;
  const btn = $('#playBtn');
  btn.disabled = !st.ready || st.running;
  $('#promptPlay').disabled = btn.disabled;
  $('#playLabel').textContent = st.running ? t('HPlaying') : t('HPlay');
  $('#gameState').textContent = st.running ? t('HPlaying') : st.ready ? t('HReady') : t('SubHomeNot');
  btn.hidden = !st.ready;
  $('#setupBtn').hidden = !!st.ready;
  // Only when this installation's shaders were never made for its current settings.
  $('#shaderBtn').hidden = !st.shaders || st.running;
  $('#lastPlayed').textContent = st.lastPlayed ? tf('HLastPlayed', st.lastPlayed) : '';
  $('#lastSave').innerHTML = st.lastSave ? `${esc(t('HLastSave'))} <b>${esc(saveName(st.lastSave.title).name)}</b>` : esc(t('HNoSave'));
  if (page === 'play') setTitle();
}

async function play(preload = false) {
  const btn = $('#playBtn');
  if (btn.disabled || btn.hidden || page !== 'play') return;
  gsap.fromTo(btn, { scale: .96 }, { scale: 1, duration: .5, ease: 'elastic.out(1, .5)' });
  btn.disabled = true;
  $('#playLabel').textContent = t('HStarting');
  try { await (preload ? call('victory.tool', { name: 'preload' }) : call('play')); return true; }
  catch (e) { toast(e.message, true); renderState(await call('state')); return false; }
}
$('#playBtn').addEventListener('click', () => play());
$('#shaderBtn').addEventListener('click', () => play(true));
$('#setupBtn').addEventListener('click', () => go('settings'));
handlers['play.progress'] = ({ text }) => { $('#playLabel').textContent = text; };
handlers['game.start'] = () => {
  // The loading screen comes up in place of the runtime's console (the glass Play button brings it in its own way).
  if (!window.glassPlayTakesStart?.()) showGameLoad();
  $('#coopPlay').disabled = true;
  $('#playLabel').textContent = t('HPlaying'); $('#gameState').textContent = t('HPlaying'); $('#shaderBtn').hidden = true;
};
handlers['game.window'] = () => hideGameLoad(true);
handlers['game.exit'] = (d) => {
  hideGameLoad(false);
  renderState(d.state);
  loadCoop();
  loadSaves();
  if (d.f1Changed) {
    // What was changed in F1 during the game is now the installation's.
    app.profiles = d.profiles; app.selected = d.selected; editing = null;
    renderProfile();
    if (!$('#editor').hidden) renderProfileList();
    toast(larpMode() ? t('Saved') : t('F1Saved'));
  } else toast(t('Closed').replace('{0}', d.code));
};
setInterval(async () => { try { renderState(await call('state')); } catch { } }, 4000);

// ---------------- loading screen while the game opens ----------------
// Shown from the moment the runtime starts until the game's own window is up (game.window), with the
// game's logo over the launcher's art. The runtime's console is hidden; "Show console" brings it back.
const gl = { open: false, t0: 0, tls: [], timers: [] };
function glStep(text) {
  const el = $('#glStep');
  if (el.textContent === text) return;
  gsap.to(el, { opacity: 0, y: -4, duration: .18, onComplete: () => { el.textContent = text; gsap.fromTo(el, { opacity: 0, y: 6 }, { opacity: 1, y: 0, duration: .3 }); } });
}
function showGameLoad() {
  if (gl.open) return;
  gl.open = true; gl.t0 = Date.now();
  const el = $('#gameLoad');
  el.classList.remove('slow');
  $('#glArt').setAttribute('style', bg(Math.floor(Math.random() * 12)));
  $('#glTitle').textContent = t('LoadTitle');
  $('#glRt').textContent = kindName(curRuntime());
  $('#glStep').textContent = tf('LoadStart', kindName(curRuntime()));
  el.hidden = false;
  gl.tls = [
    gsap.fromTo(el, { opacity: 0 }, { opacity: 1, duration: .45, ease: 'power2.out' }),
    gsap.fromTo('#glLogo', { scale: .86, opacity: 0, filter: 'blur(10px)' }, { scale: 1, opacity: 1, filter: 'blur(0px)', duration: 1.1, ease: 'expo.out', delay: .1 }),
    gsap.to('#glLogo', { scale: 1.035, duration: 2.4, ease: 'sine.inOut', yoyo: true, repeat: -1, delay: 1.2 }),
    gsap.fromTo('#glArt', { scale: 1 }, { scale: 1.08, duration: 40, ease: 'none' }),
    gsap.fromTo('#glBar', { width: '0%' }, { width: '88%', duration: 45, ease: 'power2.out' }),
  ];
  const tips = [1, 2, 3, 4].sort(() => Math.random() - .5);
  let ti = 0;
  const tip = () => {
    const n = tips[ti++ % tips.length];
    $('#glTip').innerHTML = `<b>${esc(t('HlTip'))}</b>${esc(t('Tip' + n + 'T'))}`;
    gsap.fromTo('#glTip', { opacity: 0, y: 6 }, { opacity: 1, y: 0, duration: .5 });
  };
  tip();
  gl.timers = [
    setInterval(tip, 7000),
    setTimeout(() => glStep(t('LoadWorld')), 5000),
    setTimeout(() => glStep(t('LoadShaders')), 16000),
    setTimeout(() => { glStep(t('LoadSlow')); el.classList.add('slow'); }, 45000),
  ];
}
function hideGameLoad(ready) {
  if (!gl.open) return;
  gl.open = false;
  gl.timers.forEach((x) => { clearTimeout(x); clearInterval(x); });
  const el = $('#gameLoad');
  const go = () => gsap.to(el, { opacity: 0, duration: .5, ease: 'power2.in', onComplete: () => { el.hidden = true; gl.tls.forEach((x) => x.kill()); } });
  if (!ready) return go();
  glStep(t('LoadReady'));
  gsap.to('#glBar', { width: '100%', duration: .5, ease: 'power2.out', overwrite: true, onComplete: () => setTimeout(go, 600) });
}
$('#glConsole').addEventListener('click', () => call('game.console').catch(() => {}));

// ---------------- installations page ----------------
let editing = null;
function renderProfileList() {
  const list = $('#profileList');
  list.innerHTML = app.profiles.map((p) => `
    <button class="row ${editing && p.id === editing.id ? 'on' : ''}" data-id="${p.id}">
      <span class="cglyph" data-console="${p.console}"></span>
      <span class="r-main"><span class="r-title">${esc(p.name)}</span><span class="r-sub">${summary(p)}</span></span>
    </button>`).join('');
  paintConsoles(list); paintIcons(list);
  $$('.row', list).forEach((r) => r.addEventListener('click', () => edit(r.dataset.id)));
  if (!editing) edit(app.selected);
}

function segSet(id, v) { $$(`#${id} button`).forEach((b) => b.classList.toggle('on', b.dataset.v === v)); }
function segGet(id) { return $(`#${id} button.on`)?.dataset.v; }
$$('.seg, .consoles').forEach((seg) => seg.addEventListener('click', (e) => {
  const b = e.target.closest('button');
  if (!b || !b.dataset.v) return;
  segSet(seg.id, b.dataset.v);
  gsap.fromTo(b, { scale: .94 }, { scale: 1, duration: .35, ease: 'back.out(2)' });
  if (seg.id === 'pConsole') $('#pRes').classList.toggle('off', b.dataset.v !== 'series-x');
  if (seg.id === 'sRuntime') runtimeHint();
}));
$$('.toggle').forEach((tg) => tg.addEventListener('click', () => tg.classList.toggle('on')));

const fpsText = (v) => (+v >= 120 ? t('NoCap') : `${v} FPS`);
$('#pFps').addEventListener('input', (e) => { $('#pFpsOut').textContent = fpsText(e.target.value); });

function edit(id) {
  editing = app.profiles.find((p) => p.id === id) || app.profiles[0];
  if (!editing) return;
  $$('#profileList .row').forEach((r) => r.classList.toggle('on', r.dataset.id === editing.id));
  $('#pName').value = editing.name;
  segSet('pConsole', editing.console);
  segSet('pRes', editing.resolution);
  segSet('pDlss', editing.dlss);
  $('#pRes').classList.toggle('off', editing.console !== 'series-x');
  const fps = editing.fps >= 1000 ? 120 : Math.max(20, Math.min(115, editing.fps));
  $('#pFps').value = fps;
  $('#pFpsOut').textContent = fpsText(fps);
  $('#pFrameGen').classList.toggle('on', !!editing.frameGen);
  $('#pVr').classList.toggle('on', !!editing.vr);
  $('#pVr').parentElement.hidden = !app.settings?.beta && !editing.vr;
  $('#fgOpts').hidden = !editing.frameGen;
  segSet('pFgX', String(editing.frameGenX || 2));
  segSet('pFgType', editing.fgType || 'auto');
  renderF1(editing.f1 || {});
  renderLarp(editing[optKey()] || {});
  segSet('pBudget', String(editing.streamBudget || 0));
  $('#pBudget button[data-v="0"]').textContent = t('StreamAuto') + (app.runtime?.streamBudget ? ` (${app.runtime.streamBudget} MB)` : '');
  showRuntimeParts();
  $('#pExtra').value = editing.extra || '';
  extraCount();
}
function extraCount() {
  const n = $('#pExtra').value.split('\n').filter((l) => l.trim()).length;
  $('#extraCount').textContent = n ? t('NChanged').replace('{0}', n) : '';
  $('#extraFold').classList.toggle('changed', n > 0);
}
$('#pExtra').addEventListener('input', extraCount);
$('#extraFold').addEventListener('click', (e) => {
  const f = e.currentTarget, g = f.nextElementSibling;
  g.hidden = !g.hidden;
  f.classList.toggle('open', !g.hidden);
});
$('#pFrameGen').addEventListener('click', () => { $('#fgOpts').hidden = !$('#pFrameGen').classList.contains('on'); });

// ---------------- the F1 menu's options, the same file the game reads ----------------
let F1ITEMS = [];
const F1_SECTIONS = [
  { key: 'SectionPicture', vars: ['VICTORY_BVH_BUILDER', 'VICTORY_DLSS_PRESET', 'VICTORY_AMBIENT', 'VICTORY_AMBIENT_SPECULAR', 'VICTORY_SHADOW_LIFT', 'VICTORY_WATER_LIGHT', 'VICTORY_AMBIENT_AIR', 'VICTORY_PROBE_NEUTRAL'] },
  { key: 'SectionScreen', vars: ['VICTORY_FULLSCREEN', 'VICTORY_FPS_LINE', 'VICTORY_PANEL', 'VICTORY_ADVISOR', 'VICTORY_MOVIE_GATE'] },
  { key: 'SectionControls', vars: ['VICTORY_CONTROLS', 'VICTORY_MNK', 'VICTORY_MOUSE_CAPTURE', 'VICTORY_VEHICLE_AUTO_CENTER', 'VICTORY_IME_ENGLISH'] },
  { key: 'SectionAdvanced', vars: null },
];
// Friendlier names for the options most people change; the rest keep F1's own label.
const F1_NAMES = {
  VICTORY_BVH_BUILDER: 'F1RayTracing', VICTORY_DLSS_PRESET: 'DlssModel', VICTORY_AMBIENT: 'Light', VICTORY_AMBIENT_SPECULAR: 'Reflections',
  VICTORY_SHADOW_LIFT: 'ShadowLift', VICTORY_WATER_LIGHT: 'F1Water', VICTORY_AMBIENT_AIR: 'F1Fog', VICTORY_PROBE_NEUTRAL: 'F1Probe',
  VICTORY_FULLSCREEN: 'F1Fullscreen', VICTORY_FPS_LINE: 'F1FpsLine', VICTORY_PANEL: 'F1Panel', VICTORY_ADVISOR: 'F1Advisor', VICTORY_MOVIE_GATE: 'F1MovieGate',
  VICTORY_CONTROLS: 'F1Controls', VICTORY_MNK: 'MouseKeyboard', VICTORY_MOUSE_CAPTURE: 'F1MouseCapture', VICTORY_VEHICLE_AUTO_CENTER: 'F1AutoCenter', VICTORY_IME_ENGLISH: 'F1EnglishKeys',
};
const F1_HINTS = { VICTORY_BVH_BUILDER: 'F1RayTracingHint', VICTORY_AMBIENT_SPECULAR: 'F1ReflectionsHint' };
const valueLabel = (l) => ({ ON: t('On'), OFF: t('Off'), NONE: t('Off'), AUTO: 'Auto', DEFAULT: t('GameDefault') }[l] || l.replace(/^0% \(OFF\)$/, t('Off')));

// Option sections fold away: a title, how many options differ from the game's default, and a caret.
function foldHtml(key, rows, open) {
  return `<button class="fold ${open ? 'open' : ''}"><span>${esc(t(key))}</span><em class="fcount"></em><i data-icon="chevR"></i></button>
    <div class="f1group" ${open ? '' : 'hidden'}>${rows}</div>`;
}
function countFolds(host) {
  $$('.fold', host).forEach((f) => {
    const g = f.nextElementSibling;
    const n = $$('.f1row', g).filter((r) => ($('.f1seg button.on', r)?.dataset.v ?? $('select', r)?.value ?? '__default') !== '__default').length;
    $('.fcount', f).textContent = n ? t('NChanged').replace('{0}', n) : t('NoChanges');
    f.classList.toggle('changed', n > 0);
  });
}
function wireFolds(host) {
  paintIcons(host);
  countFolds(host);
  if (!host.dataset.folds) {
    host.dataset.folds = '1';
    host.addEventListener('click', (e) => { if (e.target.closest('.f1seg')) countFolds(host); });
    host.addEventListener('change', () => countFolds(host));
  }
  $$('.fold', host).forEach((f) => f.addEventListener('click', () => {
    const g = f.nextElementSibling;
    g.hidden = !g.hidden;
    f.classList.toggle('open', !g.hidden);
    if (!g.hidden) gsap.fromTo(g.children, { opacity: 0, y: 8 }, { opacity: 1, y: 0, duration: .3, stagger: .015 });
  }));
}

function renderF1(values) {
  const host = $('#f1Sections');
  const shown = new Set(F1_SECTIONS.flatMap((s) => s.vars || []));
  const items = (vars) => (vars ? vars.map((v) => F1ITEMS.find((i) => i.var === v)).filter(Boolean)
    : F1ITEMS.filter((i) => !shown.has(i.var) && !i.var.startsWith('VICTORY_MENU_')));
  host.innerHTML = F1_SECTIONS.map((sec) => {
    const rows = items(sec.vars).map((it) => {
      const has = Object.prototype.hasOwnProperty.call(values, it.var);
      const cur = has ? values[it.var] : '__default';
      const name = F1_NAMES[it.var] ? t(F1_NAMES[it.var]) : it.label.charAt(0) + it.label.slice(1).toLowerCase();
      return `<div class="f1row" data-var="${it.var}">
        <div class="f1label">${esc(name)}${F1_HINTS[it.var] ? `<small>${esc(t(F1_HINTS[it.var]))}</small>` : ''}</div>
        <div class="seg f1seg">
          <button data-v="__default" class="${cur === '__default' ? 'on' : ''}">${esc(t('Default'))}</button>
          ${it.values.map((v) => `<button data-v="${esc(v.v)}" class="${cur === v.v ? 'on' : ''}">${esc(valueLabel(v.l))}</button>`).join('')}
        </div></div>`;
    }).join('');
    const adv = sec.vars === null;
    return foldHtml(sec.key, rows, false);
  }).join('');
  $$('.f1seg', host).forEach((seg) => seg.addEventListener('click', (e) => {
    const b = e.target.closest('button');
    if (!b) return;
    $$('button', seg).forEach((x) => x.classList.toggle('on', x === b));
    gsap.fromTo(b, { scale: .94 }, { scale: 1, duration: .3, ease: 'back.out(2)' });
  }));
  wireFolds(host);

}

function collectF1() {
  const f1 = {};
  $$('#f1Sections .f1row').forEach((row) => {
    const v = $('.f1seg button.on', row)?.dataset.v;
    if (v !== undefined && v !== '__default') f1[row.dataset.var] = v;
  });
  return f1;
}

// ---------------- larp: its F10 menu's options, the settings.ini the game reads ----------------
// larp and VODKA (a larp fork) share the F10 settings.ini; each lists its own options and the
// installation keeps each one's values apart (profile.larp / profile.vodka).
const LARP_KINDS = ['larp', 'vodka', 'sanvr'];
const ITEMS = { larp: [], vodka: [] };
const curRuntime = () => app.settings?.runtime || app.runtime?.selected;
const kindOf = (id) => (app.runtime?.kinds || []).find((k) => k.id === id);
const larpMode = () => LARP_KINDS.includes(curRuntime()) || !!kindOf(curRuntime())?.larp;
const optKey = () => (kindOf(curRuntime())?.opts === 'vodka' || ['vodka', 'sanvr'].includes(curRuntime()) ? 'vodka' : 'larp');
const larpItems = () => ITEMS[optKey()] || [];
// The installation page shows the selected runtime's options: VIctory's F1 or larp's F10.
function showRuntimeParts() {
  const larp = larpMode();
  $$('#page-profiles .vic-only').forEach((e) => { e.hidden = larp; });
  $$('#page-profiles .larp-only').forEach((e) => { e.hidden = !larp; });
}
const LARP_SHADOWS = ['directional_shadow_quality', 'directional_screen_space_shadow_quality', 'shadow_soft_shadows', 'global_illumination_quality',
  'lighting_quality', 'local_shadow_quality', 'rt_directional_shadows', 'rt_local_shadows', 'rt_dynamic_shadows', 'rt_lod_light_shadows',
  'shadow_long_shadows', 'shadow_grass_shadows', 'world_height_shadow_quality', 'reflection_quality', 'ssro_sample_count', 'volumetrics_quality', 'volumetrics_lighting_quality'];
// The few options most people change stay open; the rest of the picture options fold under "fine tuning".
const LARP_ESSENTIAL = ['display_mode', 'resolution', 'frame_rate', 'upscaler', 'upscaler_mode', 'frame_generation', 'frame_generator', 'hdr', 'language'];
const LARP_SECTIONS = [
  { key: 'SectionLarpPicture', pick: (i) => i.section === 'picture' && LARP_ESSENTIAL.includes(i.key), order: LARP_ESSENTIAL },
  { key: 'SectionLarpFine', pick: (i) => i.section === 'picture' && !LARP_ESSENTIAL.includes(i.key) },
  { key: 'SectionLarpShadows', pick: (i) => LARP_SHADOWS.includes(i.key), order: LARP_SHADOWS },
  { key: 'SectionLarpAdvanced', pick: (i) => i.section !== 'picture' && !LARP_SHADOWS.includes(i.key), adv: true },
];
// Portuguese names for the options most people change; the rest keep larp's own.
const LARP_PT = {
  language: 'Idioma do menu', resolution: 'Resolução', frame_rate: 'Limite de FPS', upscaler: 'Upscaler', upscaler_mode: 'Modo do upscaler',
  upscaler_sharpening: 'Nitidez', exposure: 'Exposição (brilho)', frame_generation: 'Geração de quadros', frame_generator: 'Gerador de quadros',
  reflex: 'NVIDIA Reflex', texture_detail: 'Detalhe das texturas', scaling_mode: 'Escala de render do jogo', taa: 'Anti-aliasing temporal',
  motion_blur: 'Desfoque de movimento', motion_blur_limit: 'Limite do desfoque', motion_blur_scale: 'Força do desfoque', gamma: 'Gama', sync_interval: 'Intervalo de sincronia',
  directional_shadow_quality: 'Sombras do sol', directional_screen_space_shadow_quality: 'Sombras de contato (tela)', shadow_soft_shadows: 'Sombras suaves',
  global_illumination_quality: 'Iluminação global', lighting_quality: 'Iluminação', local_shadow_quality: 'Sombras de luzes locais',
  rt_directional_shadows: 'Sombras do sol com ray tracing', rt_local_shadows: 'Sombras locais com ray tracing', rt_dynamic_shadows: 'Sombras de objetos em movimento (RT)',
  rt_lod_light_shadows: 'Sombras de luzes distantes (RT)', shadow_long_shadows: 'Sombras longas', shadow_grass_shadows: 'Sombras da grama',
  world_height_shadow_quality: 'Sombras do relevo', reflection_quality: 'Reflexos', ssro_sample_count: 'Amostras de reflexo/oclusão',
  volumetrics_quality: 'Neblina e raios de luz', volumetrics_lighting_quality: 'Luz da neblina',
  // VODKA's own
  display_mode: 'Modo de janela', hdr: 'HDR10', upscaler_sharpener: 'Tipo de nitidez do DLSS', ray_reconstruction: 'Ray Reconstruction (DLSS)',
  depth_of_field: 'Profundidade de campo', first_person: 'Primeira pessoa', first_person_fov: 'FOV da primeira pessoa', vignette: 'Vinheta (cantos escuros)',
  aim_vignette: 'Vinheta ao mirar e correr', dark_edges: 'Bordas escuras da tela', heat_haze: 'Distorção do calor', draw_scale: 'Distância de desenho',
  crowd_density: 'Densidade de pedestres', traffic_density: 'Densidade do trânsito', panel_scale: 'Tamanho do painel de FPS (F9)',
};
const larpValue = (v) => ({ off: t('Off'), on: t('On'), dlss: 'DLSS', fsr: 'FSR', xess: 'XeSS' }[v] || v);
function renderLarp(values) {
  const host = $('#larpSections');
  const pt = document.documentElement.lang === 'pt-BR';
  host.innerHTML = LARP_SECTIONS.map((sec) => {
    let list = larpItems().filter(sec.pick);
    if (sec.order) list = sec.order.map((k) => list.find((i) => i.key === k)).filter(Boolean);
    const rows = list.map((it) => {
      const cur = Object.prototype.hasOwnProperty.call(values, it.key) ? values[it.key] : '__default';
      const name = (pt && LARP_PT[it.key]) || it.label;
      const hint = it.restart ? t('NextStart') : '';
      const control = it.values.length > 7
        ? `<select class="larpsel"><option value="__default">${esc(t('Default'))}</option>${it.values.map((v) => `<option value="${esc(v)}" ${cur === v ? 'selected' : ''}>${esc(larpValue(v))}</option>`).join('')}</select>`
        : `<div class="seg f1seg"><button data-v="__default" class="${cur === '__default' ? 'on' : ''}">${esc(t('Default'))}</button>${it.values.map((v) => `<button data-v="${esc(v)}" class="${cur === v ? 'on' : ''}">${esc(larpValue(v))}</button>`).join('')}</div>`;
      return `<div class="f1row" data-key="${esc(it.key)}" title="${esc(it.about)}">
        <div class="f1label">${esc(name)}${hint ? `<small>${esc(hint)}</small>` : ''}</div>${control}</div>`;
    }).join('');
    return foldHtml(sec.key, rows, sec.key === 'SectionLarpPicture');
  }).join('');
  $$('.f1seg', host).forEach((seg) => seg.addEventListener('click', (e) => {
    const b = e.target.closest('button');
    if (!b) return;
    $$('button', seg).forEach((x) => x.classList.toggle('on', x === b));
    gsap.fromTo(b, { scale: .94 }, { scale: 1, duration: .3, ease: 'back.out(2)' });
  }));
  wireFolds(host);

}
function collectLarp() {
  const out = {};
  $$('#larpSections .f1row').forEach((row) => {
    const v = $('.f1seg button.on', row)?.dataset.v ?? $('select', row)?.value;
    if (v !== undefined && v !== '__default') out[row.dataset.key] = v;
  });
  return out;
}
const upName = { quality: 'Quality', balanced: 'Balanced', performance: 'Performance', 'ultra performance': 'Ultra Perf.' };

$('#saveProfile').addEventListener('click', (e) => run(e.currentTarget, async () => {
  const fps = +$('#pFps').value;
  const p = {
    ...editing, name: $('#pName').value, console: segGet('pConsole'), resolution: segGet('pRes'), dlss: segGet('pDlss'),
    fps: fps >= 120 ? 1000 : fps, frameGen: $('#pFrameGen').classList.contains('on'), vr: $('#pVr').classList.contains('on'), extra: $('#pExtra').value,
    fgType: segGet('pFgType') || 'auto', frameGenX: +(segGet('pFgX') || 2), f1: collectF1(),
  };
  if (larpMode()) { p[optKey()] = collectLarp(); p.streamBudget = +(segGet('pBudget') || 0); }
  const r = await call('profile.save', { profile: p });
  app.profiles = r.profiles; app.selected = r.selected;
  editing = app.profiles.find((x) => x.id === p.id);
  renderProfileList(); renderProfile();
  toast(t('Saved'));
}));
$('#newProfile').addEventListener('click', (e) => run(e.currentTarget, async () => {
  const r = await call('profile.new');
  app.profiles = r.profiles; app.selected = r.selected;
  editing = app.profiles.find((x) => x.id === r.created);
  renderProfileList(); edit(r.created); renderProfile();
}));
$('#deleteProfile').addEventListener('click', (e) => run(e.currentTarget, async () => {
  if (!editing || app.profiles.length < 2) return;
  if (!(await confirmBox(t('Delete'), editing.name))) return;
  const r = await call('profile.delete', { id: editing.id });
  app.profiles = r.profiles; app.selected = r.selected; editing = null;
  renderProfileList(); renderProfile();
}));

// ---------------- saves: story first, the slot names folded away ----------------
let savesCache = [];
// The game prefixes titles with the kind of save ("(Salvamento automático) …"): the name first, the kind small.
const saveName = (title) => { const m = /^\s*\(([^)]{2,40})\)\s*(.+)$/.exec(title || ''); return m ? { name: m[2], kind: m[1] } : { name: title || '', kind: '' }; };
const kindWhen = (s) => { const k = saveName(s.title).kind; return (k ? k + ' · ' : '') + s.when; };
const artUrl = (i) => (art.list.length ? art.list[((i % art.list.length) + art.list.length) % art.list.length].url : '');
const bg = (i) => { const u = artUrl(i); return u ? `background-image:url('${u}')` : ''; };
// A save's title may end in its completion ("… 68.4%"); the newest story save that has one is the story's.
const pctOf = (title) => { const m = /(\d{1,3}(?:[.,]\d+)?)\s*%/.exec(title || ''); return m ? Math.min(100, parseFloat(m[1].replace(',', '.'))) : null; };
const storyPct = (list) => { const s = list.find((x) => pctOf(x.title) != null); return s ? pctOf(s.title) : null; };

// A picture was just taken of a save the game wrote: the lists show it.
handlers['saves.shot'] = () => { if (savesCache) loadSaves(); };

async function loadSaves() {
  try { savesCache = await call('saves.list'); }
  catch (e) { $('#saveList').innerHTML = `<div class="empty">${esc(e.message)}</div>`; return; }
  renderSaves();
  renderStory();
}

function renderStory() {
  const story = savesCache.filter((s) => s.story);
  const pct = storyPct(story);
  $('#storyPct').hidden = pct == null;
  if (pct != null) { $('#storyPctText').textContent = tf('HStoryDone', Math.round(pct)); $('#storyBar').style.width = pct + '%'; }
  $('#storyList').innerHTML = story.length ? story.slice(0, 3).map((s) => `
    <div class="sitem">${s.shot ? `<span class="sq shot" style="background-image:url('${esc(s.shot)}')"></span>` : '<span class="sq"><i data-icon="s-diskette"></i></span>'}
      <span class="grow"><b>${esc(saveName(s.title).name)}</b><small>${esc(kindWhen(s))}</small></span></div>`).join('')
    : `<div class="dim small">${esc(t('HStoryNone'))}</div>`;
  paintIcons($('#storyList'));
}

function saveRow(s, i, story) {
  return `<div class="srow ${story ? '' : 'plain'}">
    <div class="shead">${story ? `<span class="simg" style="${s.shot ? `background-image:url('${esc(s.shot)}')` : bg(i)}"></span>` : ''}
      <span class="grow"><span class="st"><span>${esc(saveName(s.title).name)}</span>${story && i === 0 ? `<span class="tag cyan">${esc(t('SLast'))}</span>` : ''}</span><small>${esc(kindWhen(s))}</small></span>
      <button class="morebtn"><span>${esc(t('SMore'))}</span><i data-icon="s-alt-arrow-down"></i></button></div>
    <div class="smore" hidden>
      <span><small>${esc(t('SSlot'))}</small><b>${esc(s.name)}</b></span>
      <span><small>${esc(t('HInstall'))}</small><b>${esc(app.runtime?.current?.name || '—')}</b></span>
      <span><small>${esc(t('SSize'))}</small><b>${esc(s.size)}</b></span>
    </div></div>`;
}

function renderSaves() {
  const story = savesCache.filter((s) => s.story), other = savesCache.filter((s) => !s.story);
  $('#storyCount').textContent = story.length ? `· ${story.length}` : '';
  const pct = storyPct(story);
  $('#savesPct').hidden = pct == null;
  if (pct != null) { $('#savesPctText').textContent = tf('HStoryDone', Math.round(pct)); $('#savesBar').style.width = pct + '%'; }
  $('#saveList').innerHTML = story.length ? story.map((s, i) => saveRow(s, i, true)).join('') : `<div class="empty">${esc(t('NoSaves'))}</div>`;
  $('#otherList').innerHTML = other.map((s, i) => saveRow(s, i, false)).join('');
  $('#otherFold').hidden = !other.length;
  for (const host of [$('#saveList'), $('#otherList')]) {
    paintIcons(host);
    $$('.morebtn', host).forEach((b) => b.addEventListener('click', () => {
      const row = b.closest('.srow'), more = $('.smore', row), open = more.hidden;
      more.hidden = !open;
      row.classList.toggle('open', open);
      $('span', b).textContent = t(open ? 'SLess' : 'SMore');
      if (open) gsap.fromTo(more, { opacity: 0, y: -6 }, { opacity: 1, y: 0, duration: .25 });
    }));
  }
  gsap.fromTo($$('.srow', $('#saveList')), { opacity: 0, y: 10 }, { opacity: 1, y: 0, duration: .4, stagger: .04, ease: 'power2.out' });
  $('#xboxPromoArt').style.cssText = bg(6);
}
$('#otherFold').addEventListener('click', (e) => {
  const b = e.currentTarget, open = !b.classList.contains('open');
  b.classList.toggle('open', open);
  $('#otherList').hidden = !open;
});
$('#backupBtn').addEventListener('click', (e) => run(e.currentTarget, async () => {
  const zip = await call('saves.backup');
  toast(zip ? t('BackupDone').replace('{0}', zip) : t('NoSaves'));
}));
$('#restoreBtn').addEventListener('click', (e) => run(e.currentTarget, async () => {
  const before = await call('saves.restore');
  if (before === null) return;
  toast(before ? t('BackupDone').replace('{0}', before) : t('Saved'));
  loadSaves(); renderState(await call('state'));
}));
$('#openSavesBtn').addEventListener('click', () => call('saves.open'));

// ---------------- Saves do Xbox: through the Xbox app's sign-in ----------------
const xs = { slots: [], pick: new Set(), busy: false };
function bandArt() {
  $('#xbArt').style.cssText = bg(2);
}
function xsSide(s, newer) {
  return s ? `<span class="xsside"><b>${esc(saveName(s.title).name || '—')}</b><small class="${newer ? 'new' : ''}">${newer ? esc(t('XNewer')) + ' · ' : ''}${esc(s.when)}</small></span>`
    : `<span class="xsside"><b class="dim">—</b><small>${esc(t('XNothing'))}</small></span>`;
}
function xsRender() {
  const list = $('#xsList');
  list.innerHTML = xs.slots.length ? xs.slots.map((s) => {
    const newer = s.pc && s.xbox ? (s.pc.ticks > s.xbox.ticks ? 'pc' : s.pc.ticks < s.xbox.ticks ? 'xbox' : '') : '';
    const on = xs.pick.has(s.slot);
    return `<label class="xsrow ${s.can ? '' : 'off'} ${on ? 'picked' : ''}" data-slot="${esc(s.slot)}">
      <input type="checkbox" ${s.can ? '' : 'disabled'} ${on ? 'checked' : ''}>
      <span class="xbox"><i data-icon="s-check-circle"></i></span>
      ${xsSide(s.pc, newer === 'pc')}<span class="xsarrow"><i data-icon="s-alt-arrow-right"></i></span>${xsSide(s.xbox, newer === 'xbox')}</label>`;
  }).join('') : `<div class="empty">${esc(t('XsEmpty'))}</div>`;
  paintIcons(list);
  $$('input', list).forEach((c) => c.addEventListener('change', () => {
    const row = c.closest('.xsrow');
    if (c.checked) xs.pick.add(row.dataset.slot); else xs.pick.delete(row.dataset.slot);
    row.classList.toggle('picked', c.checked);
    xsCount();
  }));
  xsCount();
}
function xsCount() {
  const n = xs.pick.size;
  $('#xsCount').textContent = n === 0 ? t('XChoose') : n === 1 ? t('XChosenOne') : tf('XChosen', n);
  $('#xsSend').disabled = xs.busy || !n;
  $('#xsPull').disabled = xs.busy;
}
function xsStep(text) {
  const el = $('#xsStep');
  el.hidden = !text;
  el.textContent = text || '';
}
handlers['xbox.step'] = (d) => xsStep(d.text);
async function xsCompare(btn) {
  xs.busy = true; xsCount();
  xsStep(t('XsStarting'));
  try {
    await run(btn, async () => {
      const r = await call('xbox.compare');
      xs.slots = r.slots;
      xs.dataDir = r.dataDir; xs.backups = r.backups;
      xs.pick = new Set([...xs.pick].filter((n) => r.slots.some((s) => s.slot === n && s.can)));
      $('#xsWho').textContent = r.gamertag || '?';
      $('#xsStart').hidden = true; $('#xsCompare').hidden = true;
      $('#xsWhoBox').hidden = false; $('#xsRefresh').hidden = false;
      const first = $('#xsBody').hidden;
      $('#xsBody').hidden = false;
      xsRender();
      if (first) gsap.fromTo('#xsBody', { opacity: 0, y: 16 }, { opacity: 1, y: 0, duration: .45, ease: 'power3.out', clearProps: 'transform,opacity' });
      gsap.fromTo($$('.xsrow', $('#xsList')), { opacity: 0, y: 10 }, { opacity: 1, y: 0, duration: .35, stagger: .05, ease: 'power2.out' });
    });
  } finally { xs.busy = false; xsStep(''); xsCount(); }
}
$('#xsCompare').addEventListener('click', (e) => xsCompare(e.currentTarget));
$('#xsRefresh').addEventListener('click', (e) => xsCompare(e.currentTarget));
$('#xsBackups').addEventListener('click', () => call('open', { target: 'backups' }));
$('#xsSend').addEventListener('click', (e) => run(e.currentTarget, async () => {
  const picked = xs.slots.filter((s) => xs.pick.has(s.slot));
  if (!picked.length) return;
  const lines = picked.map((s) => `• ${s.pc?.title || '—'} (${s.pc?.when || ''})\n   → ${t('XXbox').toLowerCase()}: "${s.xbox?.title || '—'}" (${s.xbox?.when || ''})`).join('\n');
  if (!(await confirmBox(t('XsSendTitle'), t('XsSendConfirm').replace('{0}', lines).replace('{1}', xs.backups || ''), t('XsQuitXbox')))) return;
  xs.busy = true; xsCount();
  try {
    const r = await call('xbox.send', { slots: picked.map((s) => s.slot) });
    toast(t('XsSent').replace('{0}', r.backup));
    xs.pick.clear();
  } finally { xs.busy = false; xsStep(''); xsCount(); }
  await xsCompare(null);
}));
$('#xsPull').addEventListener('click', (e) => run(e.currentTarget, async () => {
  if (!(await confirmBox(t('XsPullTitle'), t('XsPullConfirm').replace('{0}', xs.dataDir || '').replace('{1}', xs.backups || '')))) return;
  xs.busy = true; xsCount();
  try {
    const r = await call('xbox.pull');
    toast(t('XsPulled').replace('{0}', r.count).replace('{1}', r.pcBackup || r.cloudBackup));
  } finally { xs.busy = false; xsStep(''); xsCount(); }
  loadSaves(); renderState(await call('state'));
  await xsCompare(null);
}));

// Beta: the VR mode. On, SanVr (VODKA with VR) can be installed and the VR installation shows.
function renderBeta() {
  const on = !!app.settings?.beta;
  $('#sBeta').classList.toggle('on', on);
  const box = $('#betaBox');
  box.hidden = !on;
  if (!on) return;
  const have = !!(app.settings.exes || {}).sanvr, inUse = curRuntime() === 'sanvr';
  box.innerHTML = `<div class="ihead"><span class="vr-thumb"></span><span class="grow"><b>SanVr</b><small>${esc(t('BetaSanVr'))}</small></span>${inUse ? `<span class="tag cyan">${esc(t('IInUse'))}</span>` : ''}</div>
    <div class="iacts">${have ? (inUse ? '' : `<button class="pill pill-white" data-beta-use>${esc(t('IUse'))}</button>`) : `<button class="pill pill-white" data-beta-install>${esc(t('BetaInstall'))}</button>`}
      <button class="pill pill-ghost" data-url="https://github.com/FSanchesss/SanVr">${site('https://github.com/FSanchesss/SanVr')}GitHub</button></div>
    <p class="hint">${esc(t('BetaVrHint'))}</p>`;
  wireCards(box);
  $('[data-beta-use]', box)?.addEventListener('click', (e) => run(e.currentTarget, () => useRuntime('sanvr')));
  $('[data-beta-install]', box)?.addEventListener('click', (e) => installRuntime(e.currentTarget, 'sanvr'));
}
$('#sBeta').addEventListener('click', async (e) => {
  await run(e.currentTarget, async () => {
    load(await call('beta.set', { on: !app.settings?.beta }));
    renderBeta(); renderRuntimes();
    toast(t(app.settings.beta ? 'BetaOn' : 'BetaOff'));
  });
});

function renderRuntimes() {
  const rt = app.runtime || {};
  $('#sRuntime').innerHTML = (rt.kinds || []).map((k) => `
    <button data-v="${k.id}"><span class="cglyph"><i data-icon="chip"></i></span><b>${esc(k.gpu)} · ${esc(k.name)}</b><small>${esc(k.repo)}</small></button>`).join('');
  paintIcons($('#sRuntime'));
}
function runtimeHint() {
  const rt = app.runtime || {}, sel = segGet('sRuntime');
  const kind = (rt.kinds || []).find((k) => k.id === sel);
  const gpu = (rt.gpus || [])[0];
  $('#gpuHint').textContent = gpu ? `${t('YourGpu')}: ${gpu}` + (kind && rt.vendor && !String(kind.gpu).toUpperCase().includes(String(rt.vendor).toUpperCase()) ? ` · ${t('GpuMismatch')}` : '') : '';
  $$('.nv-only').forEach((b) => { b.hidden = sel !== 'nvidia'; });
  // No default build: the build button and its hint name the runtime picked above, and hide with none.
  $('#buildBtn').hidden = $('#buildHint').hidden = !kind;
  if (kind) { $('#buildLabel').textContent = t('BuildVictory').replace('{0}', kind.name); $('#buildHint').textContent = t('BuildHint').replace('{0}', kind.repo); }
  const larpSel = LARP_KINDS.includes(sel) || !!kindOf(sel)?.larp;
  $$('#page-settings .larp-only').forEach((b) => { b.hidden = !larpSel; });
  $$('#page-settings .vic-only').forEach((b) => { b.hidden = larpSel; });
  $$('#page-settings [data-rt]').forEach((b) => { b.hidden = b.dataset.rt !== sel; });
  // Intel XeSS (upscaling and frame generation) is VODKA's; once fetched the button just says so.
  const vodkaSel = ['vodka', 'sanvr'].includes(sel) || kindOf(sel)?.opts === 'vodka';
  $('#xessBtn').hidden = !vodkaSel || !!rt.xess;
  $('#xessOk').hidden = !vodkaSel || !rt.xess;
  // Shaders and pipelines prepared before the game opens: VIctory-NVIDIA (play --preload) and VODKA (prepare-shaders).
  $('#preloadBtn').hidden = !(sel === 'nvidia' || vodkaSel);
  // Each runtime keeps its own executable and data folder.
  const s = app.settings || {};
  if (sel && sel !== runtimeHint.last) {
    if (runtimeHint.last) {
      $('#sVictory').value = (s.exes || {})[sel] ?? '';
      $('#sData').value = (s.datas || {})[sel] ?? '';
      $('#sLarpCache').value = (s.caches || {})[sel] ?? '';
    }
    runtimeHint.last = sel;
  }
}
function fillSettings() {
  const s = app.settings;
  renderRuntimes();
  renderBeta();
  segSet('sRuntime', s.runtime || app.runtime?.selected || '');
  runtimeHint.last = null;
  runtimeHint();
  $('#sLarpCache').value = s.larpCache || '';
  $('#sGame').value = s.game || '';
  $('#sVictory').value = s.victory || '';
  $('#sData').value = s.data || '';
  $('#sBg').value = s.bg || '';
  $('#sArt').classList.toggle('on', !!s.officialArt);
  $('#sMin').classList.toggle('on', !!s.minimize);
  $('#sGlass').classList.toggle('on', s.glass !== false);
  segSet('sLang', s.lang || 'auto');
  $('#aboutLine').textContent = `SanLauncher ${app.version} · ${t('Unofficial')}`;
}
$$('[data-browse]').forEach((b) => b.addEventListener('click', async () => {
  const path = await call('browse', { kind: b.dataset.browse });
  if (path) $('#' + b.dataset.for).value = path;
}));
$('#saveSettings').addEventListener('click', (e) => run(e.currentTarget, async () => {
  const init = await call('settings.save', {
    game: $('#sGame').value, victory: $('#sVictory').value, data: $('#sData').value, bg: $('#sBg').value,
    officialArt: $('#sArt').classList.contains('on'), minimize: $('#sMin').classList.contains('on'), glass: $('#sGlass').classList.contains('on'), lang: segGet('sLang'), runtime: segGet('sRuntime'), larpCache: $('#sLarpCache').value,
  });
  const artChanged = JSON.stringify(init.art) !== JSON.stringify(app.art);
  // A new language: much of the page (cards, lists, Destaques) was drawn in the old one, so the page starts again.
  if ((init.lang === 'pt' ? 'pt-BR' : 'en') !== document.documentElement.lang) return relang('settings');
  load(init);
  editing = null;
  if (artChanged) setArt(init.art);
  if (init.fetchArt) call('art.fetch');
  news.victory = null;
  toast(t('Saved'));
}));
$('#buildBtn').addEventListener('click', (e) => run(e.currentTarget, async () => {
  const exe = await call('victory.build', { runtime: segGet('sRuntime') });
  if (exe) { $('#sVictory').value = exe; toast(exe); }
}));
$('#dlssBtn').addEventListener('click', () => call('victory.tool', { name: 'get-dlss' }).catch((e) => toast(e.message, true)));
$('#d3dBtn').addEventListener('click', () => call('victory.tool', { name: 'get-d3d12' }).catch((e) => toast(e.message, true)));
$('#xessBtn').addEventListener('click', async () => {
  const b = $('#xessBtn');
  b.disabled = true;
  try {
    if (await call('xess.install')) { if (app.runtime) app.runtime.xess = true; toast(t('XessDone')); }
  } catch (e) { toast(e.message, true); }
  b.disabled = false;
  runtimeHint();
});
// The preparation shows its progress on the Play button, so it runs from the Play page.
$('#preloadBtn').addEventListener('click', () => { go('play'); setTimeout(() => play(true), 450); });
$('#logsBtn').addEventListener('click', () => call('open', { target: 'logs' }));

// ---------------- updates of the build in use: checked at start and every 30 minutes ----------------
const upd = { info: null, notified: false, busy: false };
function renderUpdate() {
  const u = upd.info, has = !!(u && u.available);
  $('#newsDot').hidden = !has;
  $('#bellDot').hidden = !has;
  const chip = $('#updChip');
  if (has) {
    $('#updChipText').textContent = tf('UpChip', app.runtime?.current?.name || u.repo);
    if (chip.hidden) { chip.hidden = false; gsap.fromTo(chip, { opacity: 0, y: -8 }, { opacity: 1, y: 0, duration: .4, ease: 'power3.out' }); }
  } else chip.hidden = true;
  if (page === 'news') renderRuntimeCard();
  if (page === 'profiles') renderInstalled();
  if (hl.cards.length && !hl.loading) renderHighlights();
}
$('#updChip').addEventListener('click', (e) => runUpdate(e.currentTarget));

// SanLauncher's own updates, from its GitHub releases.
const selfUpd = { info: null, busy: false, told: false };
async function checkSelf() {
  try {
    selfUpd.info = await call('self.check');
    const chip = $('#selfChip');
    if (selfUpd.info.available) {
      $('#selfChipText').textContent = tf('SelfChip', selfUpd.info.next);
      if (chip.hidden) { chip.hidden = false; gsap.fromTo(chip, { opacity: 0, y: -8 }, { opacity: 1, y: 0, duration: .4, ease: 'power3.out' }); }
      if (!selfUpd.told) { selfUpd.told = true; toast(tf('SelfToast', selfUpd.info.next)); }
    } else chip.hidden = true;
  } catch { }
}
$('#selfChip').addEventListener('click', async (e) => {
  if (selfUpd.busy || !selfUpd.info?.available) return;
  if (!await confirmBox(t('SelfTitle'), tf('SelfConfirm', selfUpd.info.next, selfUpd.info.version))) return;
  selfUpd.busy = true;
  const btn = e.currentTarget;
  await run(btn, async () => {
    try { await call('self.update'); $('#selfChipText').textContent = t('SelfRestart'); }
    catch (err) { toast(err.message, true); $('#selfChipText').textContent = tf('SelfChip', selfUpd.info.next); }
  });
  selfUpd.busy = false;
});
handlers['self.progress'] = (p) => {
  if (pre.busy) $('#preBtnText').textContent = tf('SelfDownloading', p);
  else $('#selfChipText').textContent = tf('SelfDownloading', p);
};

// ---- test versions (pre-releases): never in the notice above, only in Settings.
const pre = { info: null, busy: false };
async function loadPre() {
  if (pre.busy) return;
  try { pre.info = await call('self.pre'); }
  catch { $('#preText').textContent = t('PreFail'); $('#preBtn').hidden = true; return; }
  $('#preText').textContent = pre.info.newer ? tf('PreNew', pre.info.pre, pre.info.version) : tf('PreNone', pre.info.version);
  $('#preBtn').hidden = !pre.info.newer;
  $('#preBtnText').textContent = tf('PreUpdate', pre.info.pre);
}
$('#preBtn').addEventListener('click', async () => {
  if (pre.busy || !pre.info?.newer) return;
  if (!await confirmBox(t('SelfTitle'), tf('PreConfirm', pre.info.pre))) return;
  pre.busy = true;
  $('#preBtn').disabled = true;
  try { await call('self.pre.update'); $('#preBtnText').textContent = t('SelfRestart'); }
  catch (err) { toast(err.message, true); $('#preBtnText').textContent = tf('PreUpdate', pre.info.pre); $('#preBtn').disabled = false; }
  pre.busy = false;
});

// Updates for every installation, not only the selected one: git fetch in each checkout (no GitHub API limits),
// then each card says where it stands. upd.info mirrors the selected one for the bell, the chip and Novidades.
const ups = { items: {}, checking: false, pending: null, busy: {}, told: new Set() };
const kindName = (id) => (app.runtime?.kinds || []).find((k) => k.id === id)?.name || id;
async function checkUpdates(manual = false, fetch = true) {
  // A check asked for while one runs waits for it (the start-up fetch must not be lost behind the quick local read).
  if (ups.checking) { ups.pending = { manual: manual || !!ups.pending?.manual, fetch: fetch || !!ups.pending?.fetch }; return; }
  ups.checking = true;
  if (page === 'profiles') renderInstalled();
  try {
    ups.items = await call('updates.check', { fetch }) || {};
    const cur = ups.items[curRuntime()];
    upd.info = cur && cur.state ? { ...cur, behind: cur.behind || 0 } : null;
    const behind = Object.entries(ups.items).filter(([, u]) => u.available);
    for (const [id, u] of behind) {
      const key = id + ':' + u.remote;
      if (!ups.told.has(key) && !manual) { ups.told.add(key); toast(tf('UpdSome', kindName(id))); }
    }
    if (manual) toast(behind.length ? tf('UpdSome', behind.map(([id]) => kindName(id)).join(', ')) : t('UpdAllOk'));
  } catch (e) { if (manual) toast(e.message, true); }
  finally {
    ups.checking = false; renderUpdate(); if (page === 'profiles') renderInstalled();
    if (ups.pending) { const p = ups.pending; ups.pending = null; checkUpdates(p.manual, p.fetch); }
  }
}

// The line under each installed card: where it stands against its repository.
function updLine(id) {
  const u = ups.items[id];
  if (!u) return ups.checking ? `<div class="iupd dim"><i data-icon="s-refresh"></i>${esc(t('UpdChecking'))}</div>` : '';
  if (u.state === 'ok') return `<div class="iupd ok"><i data-icon="s-check-circle"></i>${esc(tf('UpdOk', u.local))}</div>`;
  if (u.state === 'behind') {
    const text = u.local !== u.remote ? tf('UpdNew', u.local, u.remote) : tf(u.behind === 1 ? 'UpdNewSameOne' : 'UpdNewSame', u.remote, u.behind);
    return `<div class="iupd new"><i data-icon="s-download"></i>${esc(text)}</div>`;
  }
  if (u.state === 'diverged') return `<div class="iupd warn"><i data-icon="s-danger-triangle"></i>${esc(t('UpdDivergedTag'))}</div>`;
  if (u.state === 'nogit') return `<div class="iupd dim">${esc(t('UpdNoGit'))}</div>`;
  if (u.state === 'error') return `<div class="iupd dim" title="${esc(u.error || '')}">${esc(t('UpdErr'))}</div>`;
  return '';
}
function updButton(id) {
  const u = ups.items[id];
  if (u?.available) return `<button class="pill pill-cyan" data-upd="${esc(id)}"><i data-icon="s-download"></i>${esc(t('UpdBtn'))}</button>`;
  if (u?.state === 'diverged') return `<button class="pill pill-ghost" data-open-rt="${esc(id)}"><i data-icon="s-folder"></i>${esc(t('UpdOpen'))}</button>`;
  return '';
}

// Show what is about to be built (the commits) and what happens to the folder before asking.
async function runUpdate(btn, id = curRuntime()) {
  if (ups.busy[id]) return;
  let u = ups.items[id];
  try { u = await call('update.check', { id, fetch: false }); ups.items[id] = u; } catch { }
  if (!u?.available) { renderInstalled(); return toast(u?.state === 'diverged' ? tf('UpdDiverged', u.branch) : t('UpdAllOk')); }
  const name = kindName(id);
  const list = [];
  if (u.changedCount > 0) {
    list.push(`<b>${esc(tf('UpdDirty', u.changedCount))}</b>`);
    u.changed.forEach((f) => list.push(`<span class="mono">${esc(f)}</span>`));
    if (u.changedCount > u.changed.length) list.push(esc(tf('UpdMore', u.changedCount - u.changed.length)));
  }
  if (u.branch !== u.target) list.push(`<b>${esc(tf('UpdSwitch', u.branch || 'HEAD', u.target))}</b>`);
  list.push(`<b>${esc(t('UpdCommitsHead'))}</b>`);
  u.commits.forEach((c) => list.push(`<span>${esc(c.title)}</span><em>${esc(c.who)} · ${esc(c.when)}</em>`));
  if (u.behind > u.commits.length) list.push(esc(tf('UpdMore', u.behind - u.commits.length)));
  const ok = await confirmBox(tf('UpdTitle', name), tf('UpdIntro', u.local, u.remote, u.behind, u.repo), '', '', list);
  if (!ok) return;
  ups.busy[id] = true;
  await run(btn, async () => {
    toast(tf('UpdRunning', name));
    try {
      const r = await call('update.run', { id });
      app.runtime = r.runtime;
      ups.items[id] = r.info;
      if (id === curRuntime()) { renderState(await call('state')); news.victory = null; upd.info = r.info; }
      toast(r.ok ? tf('UpdDone', name) : tf('UpdFail', name), !r.ok);
    } finally { ups.busy[id] = false; renderUpdate(); renderInstalled(); }
  });
}
handlers['upd.progress'] = ({ text }) => toast(text);
$('#checkBtn').addEventListener('click', (e) => run(e.currentTarget, () => checkUpdates(true)));
$('#instCheck').addEventListener('click', (e) => run(e.currentTarget, () => checkUpdates(true)));

// ---------------- news: PortWatch's, with the official art as pictures ----------------
const news = { portwatch: null, victory: null, filter: 'all', home: { page: 0, pages: 0, tl: null } };
const CAT_PT = { Takedown: 'Remoções', Port: 'Versões', Lab: 'Lab', Mods: 'Mods', Multiplayer: 'Multiplayer', Tools: 'Ferramentas', News: 'Notícias', Opinion: 'Opinião' };
const catName = (c) => (document.documentElement.lang === 'pt-BR' && CAT_PT[c]) || c;
async function portwatchData() {
  if (!news.portwatch) news.portwatch = await call('portwatch');
  return news.portwatch;
}
function newsCard(n, i, cls = 'ncard') {
  return `<button class="${cls}" data-url="${esc(n.url)}"><span class="nimg" style="${bg(i)}"></span>
    <span class="ntext"><span class="ntag">${esc(catName(n.category))} · ${esc((n.date || '').slice(0, 5))}</span>
    <span class="ntitle">${esc(n.title)}</span>${cls === 'feature' ? `<span class="ndek">${esc(n.dek)}</span>` : ''}</span></button>`;
}
function wireCards(host) {
  paintIcons(host);
  $$('[data-url]', host).forEach((c) => c.addEventListener('click', () => call('open', { target: 'url', url: c.dataset.url })));
}

// Home: "Destaques", big cards that pass by one at a time: where the runtimes in use stand (and what
// changed in them), mods that testers saw working on the runtime in use, and tips about the launcher.
const hl = { cards: [], tl: null, at: 0, modList: null, loading: false, shots: [], hover: false, moving: false };
// A screenshot of the game (from the official page) behind a card that has no picture of its own.
const shotBg = (i) => (hl.shots.length ? `background-image:url('shot/${hl.shots[i % hl.shots.length]}')` : bg(i + 5));
const TIPS = [
  { n: 1, icon: 's-diskette', go: () => go('saves') },
  { n: 2, icon: 's-users-group-rounded', go: () => go('mp') },
  { n: 3, icon: 'gamepad', go: () => toggleDetails(true) },
  { n: 4, icon: 's-cpu-bolt', go: () => go('settings') },
];
async function loadHomeNews() {
  if (hl.loading) return;
  hl.loading = true;
  renderHighlights();
  // Both from PortWatch: the builds (Lab score, FPS) and the mod catalogue; the cards come without them too.
  await Promise.allSettled([
    portwatchData(),
    (async () => { hl.shots = (await call('shots')).sort(() => Math.random() - .5).slice(0, 16); })(),
    (async () => { if (!mods.list) hl.modList = (await call('portwatch.mods')).mods.filter((m) => m.category !== 'launchers' && !/launcher/i.test(m.name)); })(),
  ]);
  hl.loading = false;
  renderHighlights();
}
function runtimeCard(k, i) {
  const on = k.id === curRuntime(), u = ups.items[k.id], b = buildOf(k.repo);
  const tag = u?.available ? `<span class="hltag teal"><i data-icon="s-download"></i>${esc(t('HlUpdate'))}</span>`
    : `<span class="hltag">${esc(t(on ? 'HlRuntime' : 'HlRuntimeOther'))}</span>`;
  const line = u?.available ? tf('HlNew', u.local, u.remote) : u?.state === 'ok' ? tf('HlUpToDate', u.local) : (k.gpu || k.repo);
  const news = (u?.commits || []).slice(0, 3).map((c) => `<li>${esc(c.title)}</li>`).join('');
  const stats = b ? [[t('HlLab'), b.score ? (+b.score).toFixed(1) : '—'], [t('HlFps'), b.fps ? Math.round(b.fps) : '—'], [t('HlReports'), b.reports || '—']]
    .map(([l, v]) => `<span><b>${esc(String(v))}</b><small>${esc(l)}</small></span>`).join('') : '';
  const act = u?.available ? `<button class="pill pill-cyan" data-hl-upd="${esc(k.id)}"><i data-icon="s-download"></i>${esc(t('UpdBtn'))}</button>`
    : `<button class="pill pill-white" data-hl-go="profiles">${esc(t('HlInstalls'))}</button>`;
  // SanVr (the VR build) shows Jason and Lucia in Meta Quests, so the VR card reads as VR at a glance.
  const pic = k.id === 'sanvr' ? "background-image:url('img/gtavr.jpg');background-position:74% 25%" : bg(i + 3);
  return `<div class="hcard hrt"><span class="hpic" style="${pic}"></span>
    <div class="hbody">${tag}<div class="hltitle">${esc(k.name)}</div><div class="hline">${esc(line)}</div>
      ${news ? `<div class="hsub">${esc(t('HlWhatsNew'))}</div><ul class="hnews">${news}</ul>` : stats ? `<div class="hstats">${stats}</div>` : ''}
      <div class="hlacts">${act}<button class="pill pill-ghost" data-url="${esc(k.url)}">${site(k.url)}GitHub</button></div></div></div>`;
}
function modCard(m, i) {
  const g = /^https:\/\/github\.com\/([\w.-]+)\/([\w.-]+)\/?$/.exec(m.url || '');
  const rt = kindName(curRuntime());
  // The mod's own picture when its README has one; a screenshot of the game under it shows otherwise.
  return `<div class="hcard hmod"><span class="hpic mod" style="${shotBg(i)}">${g ? `<img src="modimg/${g[1]}/${g[2]}" alt="" loading="lazy">` : ''}</span>
    <div class="hbody"><span class="hltag pink"><i data-icon="s-box"></i>${esc(t('HlMod'))}</span><div class="hltitle">${esc(m.name)}</div>
      <div class="hdesc">${esc(m.desc || '')}</div>
      <div class="hmeta">${m.works ? `<span class="ok"><i data-icon="s-check-circle"></i>${esc(tf('HlWorks', rt))}</span>` : ''}${m.likes ? `<span><i data-icon="s-heart"></i>${esc(tf('HlLikes', m.likes))}</span>` : ''}</div>
      <div class="hlacts"><button class="pill pill-white" data-hl-mod="${esc(m.name)}">${esc(t('HlSeeMod'))}</button><button class="pill pill-ghost" data-url="${esc(m.url)}">${site(m.url)}GitHub</button></div></div></div>`;
}
function tipCard(tp, i) {
  return `<div class="hcard htip"><span class="hpic" style="${shotBg(i + 7)}"></span><span class="hico"><i data-icon="${tp.icon}"></i></span>
    <div class="hbody"><span class="hltag peach"><i data-icon="s-info-circle"></i>${esc(t('HlTip'))}</span><div class="hltitle">${esc(t('Tip' + tp.n + 'T'))}</div>
      <div class="hdesc">${esc(t('Tip' + tp.n + 'D'))}</div>
      <div class="hlacts"><button class="pill pill-white" data-hl-tip="${tp.n}">${esc(t('Tip' + tp.n + 'B'))}</button></div></div></div>`;
}
function renderHighlights() {
  const host = $('#homeNews');
  const kinds = installedKinds().sort((a, b) => (b.id === curRuntime()) - (a.id === curRuntime()));
  const list = (mods.list || hl.modList || []).filter((m) => m.repo);
  const featured = [...list].sort((a, b) => b.works - a.works || b.likes - a.likes).slice(0, 4);
  // Interleaved: the runtime in use first, then a mod, a tip, and so on.
  const rts = kinds.map((k, i) => runtimeCard(k, i)), md = featured.map((m, i) => modCard(m, i)), tp = TIPS.map((x, i) => tipCard(x, i));
  const cards = [];
  for (let i = 0; i < Math.max(rts.length, md.length, tp.length); i++) cards.push(rts[i], md[i], tp[i]);
  hl.cards = cards.filter(Boolean);
  host.classList.add('htrack');
  host.innerHTML = hl.cards.join('');
  wireCards(host);
  $$('.hpic.mod img', host).forEach((img) => img.addEventListener('error', () => { img.hidden = true; }));
  $$('[data-hl-upd]', host).forEach((b) => b.addEventListener('click', (e) => runUpdate(e.currentTarget, b.dataset.hlUpd)));
  $$('[data-hl-go]', host).forEach((b) => b.addEventListener('click', () => go(b.dataset.hlGo)));
  $$('[data-hl-tip]', host).forEach((b) => b.addEventListener('click', () => TIPS.find((x) => x.n === +b.dataset.hlTip)?.go()));
  $$('[data-hl-mod]', host).forEach((b) => b.addEventListener('click', () => {
    go('mods');
    setTimeout(() => { const q = $('#modSearch'); q.value = b.dataset.hlMod; q.dispatchEvent(new Event('input')); }, 260);
  }));
  $('#newsBars').innerHTML = hl.cards.map(() => '<span><b></b></span>').join('');
  hl.at = 0;
  gsap.fromTo(host.children, { opacity: 0, y: 14 }, { opacity: 1, y: 0, duration: .5, stagger: .07, ease: 'power3.out' });
  stepHighlights();
}
// One card slides out to the left and goes to the back of the row; the bar under it fills while it waits.
// The row can also be dragged (or scrolled sideways) to the next or the previous card at once.
function hlBars() { $$('#newsBars b').forEach((b, i) => gsap.set(b, { width: i < hl.at ? '100%' : '0%' })); }
function stepHighlights() {
  const n = hl.cards.length;
  hl.tl?.kill();
  if (!n) return;
  hlBars();
  hl.tl = gsap.timeline()
    .to($$('#newsBars b')[hl.at], { width: '100%', duration: 7, ease: 'none' })
    .add(() => hlShift(1));
  if (hl.hover) hl.tl.pause();
}
const hlStep = () => { const c = $('#homeNews').firstElementChild; return c ? c.getBoundingClientRect().width + (parseFloat(getComputedStyle($('#homeNews')).columnGap) || 14) : 0; };
// dir 1: the first card leaves to the left; -1: the last card comes back in from the left. `from`: where a drag let go.
function hlShift(dir, from = 0) {
  const host = $('#homeNews'), n = hl.cards.length, w = hlStep();
  hl.tl?.kill();
  if (n < 2 || !w) return stepHighlights();
  hl.moving = true;
  const done = () => { hl.moving = false; hl.at = (hl.at + dir + n) % n; stepHighlights(); };
  if (dir > 0) {
    gsap.fromTo(host.children, { x: from }, { x: -w, duration: from ? .45 : .8, ease: 'power3.inOut', onComplete: () => {
      gsap.set(host.children, { x: 0 });
      host.appendChild(host.firstElementChild);
      done();
    } });
  } else {
    host.prepend(host.lastElementChild);
    gsap.fromTo(host.children, { x: -w + from }, { x: 0, duration: from ? .45 : .8, ease: 'power3.inOut', onComplete: done });
  }
}
(() => {
  const host = $('#homeNews');
  let drag = null, moved = false;
  host.addEventListener('pointerdown', (e) => {
    if (e.button !== 0 || hl.moving || hl.cards.length < 2) return;
    drag = { x: e.clientX, dx: 0, id: e.pointerId };
    moved = false;
  });
  host.addEventListener('pointermove', (e) => {
    if (!drag || e.pointerId !== drag.id) return;
    drag.dx = e.clientX - drag.x;
    if (!moved && Math.abs(drag.dx) > 6) { moved = true; hl.tl?.pause(); try { host.setPointerCapture(drag.id); } catch { } host.classList.add('dragging'); }
    if (!moved) return;
    // The last card is not ready to the left of the first: pulling right stretches less.
    gsap.set(host.children, { x: drag.dx > 0 ? drag.dx * .45 : drag.dx });
  });
  const end = () => {
    if (!drag) return;
    const dx = drag.dx;
    drag = null;
    host.classList.remove('dragging');
    if (!moved) return;
    if (dx < -60) hlShift(1, dx);
    else if (dx > 60) hlShift(-1, dx * .45);
    else gsap.to(host.children, { x: 0, duration: .35, ease: 'power3.out', onComplete: () => hl.tl?.resume() });
  };
  host.addEventListener('pointerup', end);
  host.addEventListener('pointercancel', end);
  // A drag is not a click on the card's buttons.
  host.addEventListener('click', (e) => { if (moved) { e.stopPropagation(); e.preventDefault(); moved = false; } }, true);
  host.addEventListener('dragstart', (e) => e.preventDefault());
  // A sideways scroll (touchpad, Shift+wheel) turns one card.
  let wheelAt = 0;
  host.addEventListener('wheel', (e) => {
    const d = Math.abs(e.deltaX) > Math.abs(e.deltaY) ? e.deltaX : e.shiftKey ? e.deltaY : 0;
    if (Math.abs(d) < 12 || hl.moving || performance.now() - wheelAt < 500) return;
    e.preventDefault();
    wheelAt = performance.now();
    hlShift(d > 0 ? 1 : -1);
  }, { passive: false });
})();
$('#homeNews').addEventListener('mouseenter', () => { hl.hover = true; hl.tl?.pause(); });
$('#homeNews').addEventListener('mouseleave', () => { hl.hover = false; hl.tl?.resume(); });

async function loadNews() {
  renderRuntimeCard();
  try { await portwatchData(); } catch { $('#newsGrid').innerHTML = `<div class="empty">${esc(t('NewsFail'))}</div>`; return; }
  const cats = ['all', ...new Set(news.portwatch.news.map((n) => n.category))];
  $('#newsFilter').innerHTML = cats.map((c) => `<button data-v="${esc(c)}" class="${c === news.filter ? 'on' : ''}">${esc(c === 'all' ? t('NAll') : catName(c))}</button>`).join('');
  renderNews();
  if (!news.victory) {
    try { news.victory = await call('news'); } catch { news.victory = []; }
  }
  $('#commitList').innerHTML = (news.victory || []).slice(0, 12).map((c) => `<button class="citem" data-url="${esc(c.url)}">${esc(c.title)}<small>${esc(c.when)} · ${esc(c.who)}</small></button>`).join('')
    || `<div class="dim small">—</div>`;
  wireCards($('#commitList'));
}
function renderNews() {
  const all = news.portwatch?.news || [];
  const list = all.filter((n) => news.filter === 'all' || n.category === news.filter);
  const [first, ...rest] = list;
  const f = $('#newsFeature');
  f.hidden = !first;
  if (first) {
    f.dataset.url = first.url;
    f.innerHTML = newsCard(first, all.indexOf(first), 'feature').replace(/^<button[^>]*>|<\/button>$/g, '');
  }
  $('#newsGrid').innerHTML = rest.map((n) => newsCard(n, all.indexOf(n))).join('');
  wireCards($('#newsGrid'));
  gsap.fromTo($$('.ncard', $('#newsGrid')), { opacity: 0, y: 16 }, { opacity: 1, y: 0, duration: .4, stagger: .03, ease: 'power3.out' });
}
$('#newsFeature').addEventListener('click', (e) => e.currentTarget.dataset.url && call('open', { target: 'url', url: e.currentTarget.dataset.url }));
$('#newsFilter').addEventListener('click', (e) => {
  const b = e.target.closest('button');
  if (!b) return;
  news.filter = b.dataset.v;
  $$('#newsFilter button').forEach((x) => x.classList.toggle('on', x === b));
  renderNews();
});
function renderRuntimeCard() {
  const c = app.runtime?.current || {}, u = upd.info;
  const what = u && (u.state === 'ok' || u.state === 'behind') ? (u.available ? tf('NBehind', u.behind) : t('NUpToDate')) : (c.built ? `${t('Built')} ${c.built}` : '');
  $('#runtimeCard').innerHTML = `<div class="uitem"><span class="sq">${esc(abbr(c.name))}</span>
    <span class="grow"><b>${esc(c.found ? c.name : t('NoVictory'))}</b><small>${esc(what)}</small>
    ${u?.available ? `<button class="pill pill-cyan" id="rtUpdate">${esc(t('UpdateNow'))}</button>` : ''}</span></div>`;
  $('#rtUpdate')?.addEventListener('click', (e) => runUpdate(e.currentTarget));
}

// ---------------- controller (Xbox / PlayStation pads through the Gamepad API) ----------------
const pad = { prev: {}, held: {}, focus: null };
function clearPadFocus() { pad.focus?.classList.remove('padfocus'); pad.focus = null; }
function focusables() {
  if (!$('#modal').hidden) return $$('#modal button');
  const root = $(`#page-${page}`);
  return $$('button, input, textarea', root).filter((el) => !el.disabled && el.offsetParent !== null && !el.closest('[hidden]') && !el.closest('.seg.off'));
}
function setPadFocus(el) {
  clearPadFocus();
  if (!el) return;
  pad.focus = el;
  el.classList.add('padfocus');
  el.scrollIntoView({ block: 'nearest', behavior: 'smooth' });
  gsap.fromTo(el, { scale: .97 }, { scale: 1, duration: .3, ease: 'back.out(2)' });
}
function moveFocus(by) {
  const list = focusables();
  if (!list.length) return;
  const i = list.indexOf(pad.focus);
  setPadFocus(list[i < 0 ? 0 : Math.max(0, Math.min(list.length - 1, i + by))]);
}
function padPress(k) {
  if (!$('#modal').hidden) {
    if (k === 'a') modalDone && modalDone(true);
    if (k === 'b') modalDone && modalDone(false);
    return;
  }
  if (k === 'lb') return stepPage(-1);
  if (k === 'rb') return stepPage(1);
  if (page === 'play') {
    if (k === 'a' || k === 'start') return play();
    if (k === 'x') {
      const order = ['gamepad', 'keyboard', 'dualsense'];
      const cur = (current()?.f1 || {}).VICTORY_CONTROLS || 'gamepad';
      return setControls(order[(order.indexOf(cur) + 1) % order.length]);
    }
    if (k === 'y') return toggleDetails();
    if (k === 'b' && detailsOpen) return toggleDetails(false);
    if (k === 'left') return stepProfile(-1);
    if (k === 'right') return stepProfile(1);
    if (k === 'up') return stepPage(-1);
    if (k === 'down') return stepPage(1);
    return;
  }
  if (k === 'b') return !$('#editor').hidden ? closeEditor() : go('play');
  if (k === 'up' || k === 'left') return moveFocus(-1);
  if (k === 'down' || k === 'right') return moveFocus(1);
  if (k === 'a' && pad.focus) {
    if (['INPUT', 'TEXTAREA'].includes(pad.focus.tagName)) pad.focus.focus();
    else pad.focus.click();
  }
  if (k === 'start' && page !== 'play') go('play');
}
function pollPad() {
  const gp = [...(navigator.getGamepads ? navigator.getGamepads() : [])].find((g) => g && g.connected);
  $('#padState').hidden = !gp;
  $('#prompts').hidden = !gp;
  document.body.classList.toggle('pad', !!gp);
  if (gp && document.hasFocus()) {
    const b = (i) => !!gp.buttons[i]?.pressed;
    const ax = gp.axes || [];
    const now = {
      a: b(0), b: b(1), x: b(2), y: b(3), lb: b(4), rb: b(5), start: b(9),
      up: b(12) || ax[1] < -0.6, down: b(13) || ax[1] > 0.6, left: b(14) || ax[0] < -0.6, right: b(15) || ax[0] > 0.6,
    };
    const t0 = performance.now();
    for (const k in now) {
      if (now[k] && !pad.prev[k]) { pad.held[k] = t0 + 380; padPress(k); }
      else if (now[k] && ['up', 'down', 'left', 'right'].includes(k) && t0 > pad.held[k]) { pad.held[k] = t0 + 140; padPress(k); }
    }
    pad.prev = now;
  }
  requestAnimationFrame(pollPad);
}
window.addEventListener('gamepadconnected', () => toast(t('PadOn')));

// ---------------- buttons: arrow nudge on hover ----------------
function wireHover(root = document) {
  $$('.pill', root).forEach((b) => {
    const arrow = b.querySelector('i[data-icon="arrow"]');
    if (!arrow || b.dataset.hover) return;
    b.dataset.hover = '1';
    b.addEventListener('mouseenter', () => gsap.to(arrow, { x: 4, duration: .25, ease: 'power2.out' }));
    b.addEventListener('mouseleave', () => gsap.to(arrow, { x: 0, duration: .3, ease: 'power2.out' }));
  });
}

// ---------------- installations: the ones you have, and PortWatch's list ----------------
const inst = { filter: 'all', q: '' };
function installedKinds() {
  const s = app.settings || {}, rt = app.runtime || {};
  return (rt.kinds || []).filter((k) => k.id === curRuntime() || (s.exes || {})[k.id] || k.added);
}
const buildOf = (repo) => (news.portwatch?.builds || []).find((b) => b.repo.toLowerCase() === String(repo).toLowerCase());

async function loadInstalls() {
  renderInstalled();
  if (!news.portwatch) {
    $('#buildList').innerHTML = `<div class="empty">${esc(t('Loading'))}</div>`;
    try { await portwatchData(); } catch { $('#buildList').innerHTML = `<div class="empty">${esc(t('NewsFail'))}</div>`; return; }
    renderInstalled();
  }
  renderBuilds();
}
// ---- edition and add-ons: the base game is always there; the Ultimate upgrade and the packs are switched
// on for the ones the person owns on their Xbox account (LARP_OWNED, read by larp and VODKA).
const EDITIONS = [
  { id: 'base', cover: '9NL3WWNZLZZN', name: 'Grand Theft Auto VI', sub: 'EdBase' },
  { id: '9PN4LLBR8RCH', cover: '9NNZSNHLR63L', name: 'Ultimate Edition', sub: 'EdUltimate' },
  { id: '9PLVSSH8849X', cover: '9PLVSSH8849X', name: 'Vintage Vice City', sub: 'EdVice' },
];
const ownedSet = () => new Set((app.settings.owned || '').split(',').map((x) => x.trim().toUpperCase()).filter(Boolean));
function renderEditions() {
  const owned = ownedSet(), art = !!app.settings.officialArt;
  $('#editions').innerHTML = EDITIONS.map((e) => {
    const base = e.id === 'base', on = base || owned.has(e.id);
    const gameOk = !!app.settings.gameOk;
    const btn = base
      ? (gameOk
        ? `<span class="pill ed-pill done"><i data-icon="s-check-circle"></i>${esc(t('EdIncluded'))}</span>
           <button class="egame" data-game title="${esc(app.settings.game || '')}"><i data-icon="s-folder"></i><span>${esc(shortPath(app.settings.game))}</span><em>${esc(t('GameChange'))}</em></button>`
        : `<button class="pill pill-cyan ed-pill" data-game><i data-icon="s-folder"></i>${esc(t('GameFind'))}</button><span class="egame-hint">${esc(t('GameFindHint'))}</span>`)
      : `<button class="pill ed-pill ${on ? 'done' : 'pill-white'}" data-addon="${e.id}">${on ? `<i data-icon="s-check-circle"></i>${esc(t('EdOn'))}` : esc(t('EdTurnOn'))}</button>`;
    return `<div class="edition ${on && (!base || gameOk) ? 'on' : ''}">
      <span class="ecover"><b>${esc(e.name)}</b>${art ? `<img src="storeimg/${e.cover}" alt="" loading="lazy">` : ''}</span>
      <span class="ename">${esc(e.name)}</span><span class="esub">${esc(t(e.sub))}</span>${btn}</div>`;
  }).join('');
  paintIcons($('#editions'));
  $$('#editions img').forEach((img) => img.addEventListener('error', () => { img.hidden = true; }));
  const larp = /^(larp|vodka)$/.test(curRuntime());
  $('#edNote').textContent = t(larp ? 'EdNote' : 'EdNoteVictory');
}
// The game's folder: the person points at game_scarlett_master.exe; the host checks it and keeps its folder.
const shortPath = (p) => { const parts = String(p || '').split(/[\\/]/).filter(Boolean); return parts.length > 2 ? '…\\' + parts.slice(-2).join('\\') : (p || ''); };
async function findGame(btn) {
  const dir = await call('browse', { kind: 'game' });
  if (!dir) return;
  await run(btn, async () => {
    load(await call('game.set', { dir }));
    renderInstalled();
    toast(t('GameFound'));
  });
}
$('#editions').addEventListener('click', async (ev) => {
  const g = ev.target.closest('[data-game]');
  if (g) return findGame(g);
  const b = ev.target.closest('[data-addon]');
  if (!b) return;
  const owned = ownedSet();
  owned.has(b.dataset.addon) ? owned.delete(b.dataset.addon) : owned.add(b.dataset.addon);
  try {
    app.settings.owned = await call('addons.set', { ids: [...owned].join(',') });
    renderEditions();
    gsap.fromTo(b.closest('.edition'), { scale: .97 }, { scale: 1, duration: .35, ease: 'back.out(2)' });
  } catch (e) { toast(e.message, true); }
});

function openMore() {
  const d = $('#more');
  d.hidden = false;
  gsap.fromTo(d, { opacity: 0 }, { opacity: 1, duration: .2 });
  gsap.fromTo('#more .dpanel', { x: 60 }, { x: 0, duration: .45, ease: 'power3.out' });
  setTimeout(() => $('#buildSearch').focus(), 50);
}
function closeMore() {
  const d = $('#more');
  gsap.to('#more .dpanel', { x: 60, duration: .2, ease: 'power2.in' });
  gsap.to(d, { opacity: 0, duration: .2, onComplete: () => { d.hidden = true; gsap.set('#more .dpanel', { clearProps: 'transform' }); } });
}
$('#moreOpen').addEventListener('click', openMore);
$('#moreClose').addEventListener('click', closeMore);
$('#more').addEventListener('mousedown', (e) => { if (e.target.id === 'more') closeMore(); });
document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && !$('#more').hidden) { closeMore(); e.preventDefault(); } });

// No build yet: the one that fits this PC's graphics card best, by PortWatch's scores (playable, then fps),
// among the builds the launcher can make from source. VODKA, PortWatch's first for both vendors, when unsure.
function recommendKind() {
  const rt = app.runtime || {}, vendor = String(rt.vendor || '').toUpperCase();
  const kinds = (rt.kinds || []).filter((k) => !vendor || String(k.gpu).toUpperCase().includes(vendor));
  const score = (k) => { const b = buildOf(k.repo); return b && !b.gone ? (b.playable || 0) * 1000 + (b.fps || 0) : -1; };
  const best = [...kinds].sort((a, b) => score(b) - score(a))[0];
  return score(best || {}) > 0 ? best : (rt.kinds || []).find((k) => k.id === 'vodka') || best;
}
function renderRecommend() {
  const rt = app.runtime || {}, k = recommendKind();
  if (!k) return '';
  const b = buildOf(k.repo), gpu = (rt.gpus || [])[0] || t('RecNoGpu');
  const vram = rt.vram > 0 ? ` · ${Math.round(rt.vram / 1024)} GB` : '';
  const vendor = rt.vendor || k.gpu, scored = b && !b.gone && b.playable > 0;
  const why = scored ? (b.fps > 0 ? tf('RecWhyFps', vendor, b.fps) : tf('RecWhy', vendor)) : t(k.id === 'vodka' ? 'RecWhyVodka' : 'RecWhyOther');
  const low = rt.vram > 0 && rt.vram < 8000 ? `<span class="rec-tip"><i data-icon="s-info-circle"></i>${esc(t('RecLowVram'))}</span>` : '';
  return `<div class="icard rec">
    <div class="ihead"><span class="sq txt">${esc(abbr(k.name))}</span><span class="grow"><b>${esc(k.name)}</b><small>${esc(k.gpu)}</small></span><span class="tag teal">${esc(t('RecTag'))}</span></div>
    <div class="rec-pc"><i data-icon="s-cpu-bolt"></i><span>${esc(t('RecYourPc'))}: <b>${esc(gpu)}${esc(vram)}</b></span></div>
    <div class="inote">${esc(why)}</div>${low}
    <div class="iacts"><button class="pill pill-cyan" data-install-rt="${esc(k.id)}"><i data-icon="s-download"></i>${esc(tf('RecInstall', k.name))}</button>
      <button class="pill pill-ghost" data-more>${esc(t('RecOthers'))}</button></div></div>`;
}
// Installing a build is making it from its source (git + Rust, in a console the person sees), then using it.
async function installRuntime(btn, id) {
  await run(btn, async () => {
    toast(t('RecBuilding'));
    const exe = await call('victory.build', { runtime: id });
    if (!exe) throw new Error(t('RecBuildFail'));
    const s = app.settings || {};
    load(await call('settings.save', {
      game: s.game, bg: s.bg, officialArt: !!s.officialArt, minimize: !!s.minimize, lang: s.lang, runtime: id,
      victory: exe, data: (s.datas || {})[id] || '', larpCache: (s.caches || {})[id] || '',
    }));
    renderInstalled();
    toast(tf('IUsed', (app.runtime?.kinds || []).find((k) => k.id === id)?.name || id));
  });
}

function renderInstalled() {
  renderEditions();
  const list = installedKinds(), sel = curRuntime();
  $('#installedCount').textContent = `· ${list.length}`;
  if (!list.length) {
    $('#installed').innerHTML = renderRecommend();
    paintIcons($('#installed'));
    $('[data-install-rt]', $('#installed'))?.addEventListener('click', (e) => installRuntime(e.currentTarget, e.currentTarget.dataset.installRt));
    $('[data-more]', $('#installed'))?.addEventListener('click', openMore);
    if (!news.portwatch) portwatchData().then(() => { if (!installedKinds().length) renderInstalled(); }).catch(() => {});
    return;
  }
  $('#installed').innerHTML = list.map((k) => {
    const on = k.id === sel, b = buildOf(k.repo), todo = k.added && !(app.settings?.exes || {})[k.id] && !on;
    if (todo) return `<div class="icard">
      <div class="ihead"><span class="sq txt">${esc(abbr(k.name))}</span><span class="grow"><b>${esc(k.name)}</b><small>${esc(k.repo)}</small></span><span class="tag">${esc(t('AddTodo'))}</span></div>
      <div class="iacts"><button class="pill pill-cyan" data-build="${esc(k.id)}"><i data-icon="hammer"></i>${esc(t('AddBuild'))}</button>
        <button class="pill pill-ghost" data-url="${esc(k.url)}">${site(k.url)}GitHub</button>
        <button class="iconbtn irm" data-rm="${esc(k.id)}" data-tip="IRemove" aria-label="${esc(t('IRemove'))}"><i data-icon="s-trash-bin-minimalistic"></i></button></div></div>`;
    const tag = on ? `<span class="tag cyan">${esc(t('IInUse'))}</span>` : (ups.items[k.id]?.available ? `<span class="tag teal">${esc(t('IUpdate'))}</span>` : '');
    return `<div class="icard ${on ? 'on' : ''}">
      <div class="ihead"><span class="sq txt">${esc(abbr(k.name))}</span><span class="grow"><b>${esc(k.name)}</b><small>${esc(k.gpu)}</small></span>${tag}</div>
      ${updLine(k.id)}
      <div class="iacts">${on ? `<button class="pill pill-white" data-edit>${esc(t('IConfigure'))}</button>` : `<button class="pill pill-white" data-use="${esc(k.id)}">${esc(t('IUse'))}</button>`}
        <button class="pill pill-ghost" data-url="${esc(k.url)}">${site(k.url)}GitHub</button>${updButton(k.id)}
        <button class="iconbtn irm" data-rm="${esc(k.id)}" data-tip="IRemove" aria-label="${esc(t('IRemove'))}"><i data-icon="s-trash-bin-minimalistic"></i></button></div></div>`;
  }).join('');
  const host = $('#installed');
  wireCards(host);
  $('[data-edit]', host)?.addEventListener('click', openEditor);
  $$('[data-use]', host).forEach((b) => b.addEventListener('click', (e) => run(e.currentTarget, () => useRuntime(b.dataset.use))));
  $$('[data-rm]', host).forEach((b) => b.addEventListener('click', (e) => removeRuntime(e.currentTarget, b.dataset.rm)));
  $$('[data-build]', host).forEach((b) => b.addEventListener('click', (e) => installRuntime(e.currentTarget, b.dataset.build)));
  $$('[data-upd]', host).forEach((b) => b.addEventListener('click', (e) => runUpdate(e.currentTarget, b.dataset.upd)));
  $$('[data-open-rt]', host).forEach((b) => b.addEventListener('click', () => call('open', { target: 'runtime', id: b.dataset.openRt })));
  paintIcons(host);
}
// Removing a build forgets it here; its files go too only when SanLauncher built it in its own folder and the
// person ticks the box. Saves are never touched.
async function removeRuntime(btn, id) {
  const k = (app.runtime?.kinds || []).find((x) => x.id === id);
  const name = k?.name || id;
  let info = { managed: false, dir: '', mb: 0 };
  try { info = await call('runtime.info', { id }); } catch { }
  const text = tf(info.managed ? 'IRemoveTextOwn' : 'IRemoveText', name, shortPath(info.dir));
  const size = info.mb >= 1024 ? (info.mb / 1024).toFixed(1) + ' GB' : info.mb + ' MB';
  const ok = await confirmBox(tf('IRemoveTitle', name), text, '', info.managed ? tf('IRemoveFiles', size) : '');
  if (!ok) return;
  await run(btn, async () => {
    if (ok === 'opt') toast(t('IRemoving'));
    load(await call('runtime.remove', { id, files: ok === 'opt' }));
    editing = null;
    renderUpdate(); checkUpdates(false, false);
    renderInstalled(); renderBuilds();
    toast(tf('IRemoved', name));
  });
}
// Switching builds is a settings change: each build keeps its own executable, data and cache folders.
async function useRuntime(id) {
  const s = app.settings || {};
  const init = await call('settings.save', {
    game: s.game, bg: s.bg, officialArt: !!s.officialArt, minimize: !!s.minimize, lang: s.lang, runtime: id,
    victory: (s.exes || {})[id] || '', data: (s.datas || {})[id] || '', larpCache: (s.caches || {})[id] || '',
  });
  load(init);
  editing = null;
  renderUpdate(); checkUpdates(false, false);
  renderInstalled(); renderBuilds();
  toast(tf('IUsed', (app.runtime?.kinds || []).find((k) => k.id === id)?.name || id));
}
function renderBuilds() {
  const mine = new Set(installedKinds().map((k) => k.repo.toLowerCase()));
  let list = (news.portwatch?.builds || []).filter((b) => !mine.has(b.repo.toLowerCase()));
  if (inst.filter === 'NVIDIA' || inst.filter === 'AMD') list = list.filter((b) => b.gpu.toUpperCase().includes(inst.filter));
  if (inst.filter === 'best') list = list.filter((b) => !b.gone && b.playable > 0);
  if (inst.q) list = list.filter((b) => b.name.toLowerCase().includes(inst.q));
  $('#buildList').innerHTML = list.length ? list.map((b) => `
    <div class="lrow ${b.gone ? 'gone' : ''}">
      <span class="sq txt">${esc(abbr(b.name))}</span>
      <span class="grow"><span class="lt"><span>${esc(b.name)}</span>${b.gpu ? `<span class="tag">${esc(b.gpu)}</span>` : ''}${b.playable >= 1 ? `<span class="tag teal">${esc(t('Playable'))}</span>` : ''}</span>
        <span class="ls">${esc(b.gone ? t('IGoneHint') : b.summary)}</span></span>
      <span class="lnum"><b class="${b.score > 0 || b.fps > 0 ? 'on' : ''}">${b.score > 0 ? esc(String(b.score).replace('.', app.lang === 'en' ? '.' : ',') + '%') : b.fps > 0 ? esc(b.fps + ' FPS') : '—'}</b><small>${b.score > 0 && b.fps > 0 ? esc(b.fps + ' FPS') : 'PortWatch'}</small></span>
      ${b.gone ? `<button class="pill pill-cyan" disabled>${esc(t('IGone'))}</button>` : `<button class="pill pill-cyan" data-add="${esc(b.repo)}" data-tip="AddFromList"><i data-icon="s-download-minimalistic"></i>${esc(t('IGet'))}</button>
      <button class="iconbtn" data-url="${esc(b.url)}" aria-label="GitHub">${site(b.url)}</button>`}
    </div>`).join('') : `<div class="empty">—</div>`;
  wireCards($('#buildList'));
  $$('[data-add]', $('#buildList')).forEach((b) => b.addEventListener('click', (e) => addRepo(e.currentTarget, b.dataset.add)));
}
// A build by its GitHub link (or from PortWatch's list): its source comes down here, then Build makes it.
async function addRepo(btn, url) {
  let known = null;
  await run(btn, async () => {
    toast(t('AddDownloading'));
    const r = await call('runtime.add', { url });
    load(r.init);
    closeMore();
    renderInstalled(); renderBuilds();
    const k = kindOf(r.id);
    toast(tf(k?.added ? 'AddReady' : 'AddKnown', k?.name || r.id));
    if (k && !k.added && !(app.settings?.exes || {})[k.id]) known = k.id;
    const card = $(`[data-build="${r.id}"]`) || $(`[data-use="${r.id}"]`);
    if (card) { card.scrollIntoView({ block: 'center', behavior: 'smooth' }); gsap.fromTo(card.closest('.icard'), { scale: .97 }, { scale: 1, duration: .5, ease: 'back.out(2)' }); }
  });
  // A build SanLauncher already knows: straight to building it.
  if (known) await installRuntime(btn, known);
}
$('#ghAdd').addEventListener('click', (e) => { const v = $('#ghLink').value.trim(); if (v) addRepo(e.currentTarget, v); });
$('#ghLink').addEventListener('keydown', (e) => { if (e.key === 'Enter') $('#ghAdd').click(); });
$('#buildFilter').addEventListener('click', (e) => {
  const b = e.target.closest('button');
  if (!b) return;
  inst.filter = b.dataset.v;
  $$('#buildFilter button').forEach((x) => x.classList.toggle('on', x === b));
  renderBuilds();
});
$('#buildSearch').addEventListener('input', (e) => { inst.q = e.target.value.trim().toLowerCase(); renderBuilds(); });
$('#buildRefresh').addEventListener('click', (e) => run(e.currentTarget, async () => { news.portwatch = null; await loadInstalls(); }));

function openEditor() {
  if (page !== 'profiles') return;
  editing = null;
  renderProfileList();
  $('#editorRuntime').textContent = ` · ${app.runtime?.current?.name || ''}`;
  const d = $('#editor');
  d.hidden = false;
  gsap.fromTo(d, { opacity: 0 }, { opacity: 1, duration: .2 });
  gsap.fromTo('.dpanel', { x: 60 }, { x: 0, duration: .45, ease: 'power3.out' });
}
function closeEditor() {
  const d = $('#editor');
  gsap.to('.dpanel', { x: 60, duration: .2, ease: 'power2.in' });
  gsap.to(d, { opacity: 0, duration: .2, onComplete: () => { d.hidden = true; gsap.set('.dpanel', { clearProps: 'transform' }); } });
}
$('#editorClose').addEventListener('click', closeEditor);
$('#editor').addEventListener('mousedown', (e) => { if (e.target.id === 'editor') closeEditor(); });

// ---------------- multiplayer: the server lists of VI:MP and AmericasM ----------------
const mp = { list: null, filter: 'all', q: '', source: 'vimp', installed: false };
const isAm = () => mp.source === 'americasm';
async function loadServers(force) {
  $('#mpArt').style.cssText = bg(5);
  loadCoop();
  if (mp.list && !force) { renderServers(); return; }
  $('#mpList').innerHTML = `<div class="empty">${esc(t('Loading'))}</div>`;
  const source = mp.source;
  try {
    const r = await call('mp.servers', { source });
    if (source !== mp.source) return;   // the other list was picked meanwhile
    mp.list = r.servers;
    mp.installed = !!r.installed;
  } catch {
    if (source === mp.source) $('#mpList').innerHTML = `<div class="empty">${esc(t('MFail'))}</div>`;
    return;
  }
  renderMpState();
  renderServers();
}
function renderMpState() {
  const ok = isAm() && mp.installed;
  const [title, text] = !isAm() ? ['MReady', 'MClientText'] : ok ? ['AmReady', 'AmReadyText'] : ['AmMissing', 'AmMissingText'];
  // data-t too, so that a change of language keeps the right text.
  [['b', title], ['small', text]].forEach(([el, k]) => { const x = $(`#mpState ${el}`); x.dataset.t = k; x.textContent = t(k); });
  $('#mpState').classList.toggle('ok', ok);
  const icon = document.createElement('i');
  icon.dataset.icon = ok ? 's-check-circle' : 's-danger-triangle';
  $('#mpState > i').replaceWith(icon);
  paintIcons($('#mpState'));
  $('#mpGet').hidden = !isAm() || ok;
  $('#mpFilter [data-v="official"]').hidden = isAm();
}
const isRp = (s) => /\brp\b|roleplay|role-play/i.test([s.name, ...(s.tags || [])].join(' '));
function renderServers() {
  const all = mp.list || [];
  $('#mpCount').textContent = tf('MCount', all.length, all.reduce((a, s) => a + s.players, 0));
  let list = all;
  if (mp.filter === 'rp') list = list.filter(isRp);
  if (mp.filter === 'free') list = list.filter((s) => !isRp(s));
  if (mp.filter === 'official') list = list.filter((s) => s.official);
  if (mp.filter === 'open') list = list.filter((s) => s.players < s.max && !s.locked && !s.whitelist);
  if (mp.q) list = list.filter((s) => s.name.toLowerCase().includes(mp.q));
  $('#mpList').innerHTML = list.length ? list.map((s) => `
    <div class="lrow">
      <span class="sq txt"><i data-icon="s-server-square"></i></span>
      <span class="grow"><span class="lt"><span>${esc(s.name)}</span>${s.official ? `<span class="tag teal">${esc(t('MOfficialTag'))}</span>` : ''}${s.locked ? `<span class="tag"><i data-icon="s-lock-keyhole"></i>${esc(t('MLocked'))}</span>` : ''}${s.whitelist ? `<span class="tag"><i data-icon="s-lock-keyhole"></i>${esc(t('MWhitelist'))}</span>` : ''}</span>
        <span class="ls">${esc(isRp(s) ? t('MRp') : t('MFree'))}${s.version ? ` · ${esc(tf('MVersion', s.version))}` : ''}</span></span>
      <span class="lnum"><b class="${s.players > 0 ? 'on' : ''}">${s.players}/${s.max}</b><small>${esc(t('MPlaying'))}</small></span>
      <button class="pill pill-cyan" data-join="${esc(s.id || '')}">${esc(t('MJoin'))}</button>
    </div>`).join('') : `<div class="empty">${esc(t('MNone'))}</div>`;
  paintIcons($('#mpList'));
  $$('[data-join]', $('#mpList')).forEach((b) => b.addEventListener('click', () => joinServer(b)));
  gsap.fromTo($$('.lrow', $('#mpList')), { opacity: 0, y: 10 }, { opacity: 1, y: 0, duration: .35, stagger: .04, ease: 'power2.out' });
}
async function joinServer(btn) {
  if (!isAm()) { toast(t('MClientText')); return; }
  await run(btn, async () => {
    try { await call('mp.join', { id: btn.dataset.join }); toast(t('AmOpening')); }
    catch (e) { toast(e.message, true); }
  });
}
$('#mpGet').addEventListener('click', () => call('open', { target: 'americasm' }));
$('#mpSource').addEventListener('click', (e) => {
  const b = e.target.closest('button');
  if (!b || b.dataset.v === mp.source) return;
  mp.source = b.dataset.v;
  mp.list = null;
  mp.filter = 'all';
  $$('#mpSource button').forEach((x) => x.classList.toggle('on', x === b));
  $$('#mpFilter button').forEach((x) => x.classList.toggle('on', x.dataset.v === 'all'));
  renderMpState();
  loadServers();
});
$('#mpFilter').addEventListener('click', (e) => {
  const b = e.target.closest('button');
  if (!b) return;
  mp.filter = b.dataset.v;
  $$('#mpFilter button').forEach((x) => x.classList.toggle('on', x === b));
  renderServers();
});
$('#mpSearch').addEventListener('input', (e) => { mp.q = e.target.value.trim().toLowerCase(); renderServers(); });
$('#mpRefresh').addEventListener('click', (e) => run(e.currentTarget, () => loadServers(true)));

// ---- co-op with friends: Menyoo DX12's co-op on VODKA, from its own folder and a copy of the saves.
const coop = { state: null };
function renderCoop(st) {
  coop.state = st;
  const running = app.state && app.state.running;
  $('#coopState').textContent = st.installed ? tf('CoopReady', st.when) : t('CoopMissing');
  $('#coopPlay').hidden = !st.installed;
  $('#coopPlay').disabled = !!running || !(app.state && app.state.ready);
  $('#coopSaves').hidden = !st.savesCopied;
  // Not installed: pick the folder. Installed: update from the same folder when it has a newer build.
  $('#coopInstallLabel').textContent = !st.installed ? t('CoopInstall') : st.update ? t('CoopUpdate') : t('CoopReinstall');
  $('#coopInstall').classList.toggle('pill-cyan', !st.installed || st.update);
  $('#coopInstall').classList.toggle('pill-ghost', st.installed && !st.update);
}
async function loadCoop() { try { renderCoop(await call('coop.state')); } catch { } }
async function coopInstall(btn, args) {
  const before = coop.state ? coop.state.when : '';
  await run(btn, async () => {
    try {
      const st = await call('coop.install', args);
      renderCoop(st);
      if (st.installed && st.when !== before) toast(t('CoopInstalledOk'));
    } finally { renderCoop(coop.state || { installed: false }); loadModState(); }
  });
}
// Not installed or no folder of one's own: Menyoo's official release. Update: again from the same folder.
$('#coopInstall').addEventListener('click', (e) => coopInstall(e.currentTarget, { update: !!(coop.state && coop.state.update) }));
$('#coopFolder').addEventListener('click', (e) => coopInstall(e.currentTarget, { folder: true }));
handlers['coop.progress'] = ({ text }) => { $('#coopInstallLabel').textContent = text; };
$('#coopSaves').addEventListener('click', () => call('coop.saves'));
$('#coopPlay').addEventListener('click', async () => {
  const btn = $('#coopPlay');
  if (btn.disabled) return;
  btn.disabled = true;
  try { await call('coop.play'); }
  catch (e) { toast(e.message, true); renderState(await call('state')); loadCoop(); }
});

// ---------------- mods: PortWatch's catalogue, kept apart from the normal game ----------------
const mods = { list: null, cat: 'all', q: '' };
// Other launchers are not mods: PortWatch's "launchers" category is left out of this page.
const MOD_CATS = ['menus', 'fun', 'graphics', 'multiplayer', 'hooks', 'fixes', 'other'];
// ---- installing: the host downloads the mod's own GitHub release and puts it in the runtime's mods folder.
mods.state = { mods: [], master: true };
mods.busy = {};
const mine = (repo) => mods.state.mods.find((x) => x.repo.toLowerCase() === repo.toLowerCase());
function modBtn(m) {
  if (mods.busy[m.repo]) return `<button class="pill pill-white" disabled><i data-icon="s-refresh" class="spin"></i>${esc(mods.busy[m.repo])}</button>`;
  if (mine(m.repo)) return `<span class="pill done-pill"><i data-icon="s-check-circle"></i>${esc(t('ModHave'))}</span>`;
  return `<button class="pill pill-white" data-install="${esc(m.repo)}" data-name="${esc(m.name)}"><i data-icon="s-download"></i>${esc(t('ModInstall'))}</button>`;
}
async function loadModState() {
  try { mods.state = await call('mods.state'); } catch { }
  renderMine();
}
function renderMine() {
  const st = mods.state;
  $('#modsOn').classList.toggle('on', st.master);
  $('#modNone').hidden = st.mods.length > 0;
  $('#modMine').innerHTML = st.mods.map((m) => `
    <div class="mrow ${m.coop || (m.on && st.master) ? '' : 'off'}">
      <span class="grow"><b>${esc(m.name)}</b><span class="dim small block">${esc(m.coop ? m.tag + ' · ' + t('CoopModHint') : m.vise ? m.tag + ' · ' + t('ModViseTag') : m.tag)}</span></span>
      ${m.coop ? '' : `<button class="toggle ${m.on ? 'on' : ''}" data-toggle="${esc(m.repo)}" title="${esc(t('ModToggle'))}"></button>`}
      <button class="icon-btn" data-remove="${esc(m.repo)}" title="${esc(t('ModRemove'))}"><i data-icon="s-close-circle"></i></button>
    </div>`).join('');
  paintIcons($('#modMine'));
}
async function modAct(cmd, args, okText) {
  try {
    mods.state = await call(cmd, args);
    renderMine();
    if (mods.list) renderMods();
    if (okText) toast(okText);
  } catch (e) { toast(e.message, true); }
}
$('#modMine').addEventListener('click', (e) => {
  const tg = e.target.closest('[data-toggle]');
  if (tg) return modAct('mods.toggle', { repo: tg.dataset.toggle, on: !tg.classList.contains('on') });
  const rm = e.target.closest('[data-remove]');
  if (rm) return modAct('mods.remove', { repo: rm.dataset.remove }, t('ModRemoved'));
});
$('#modsOn').addEventListener('click', () => modAct('mods.master', { on: !mods.state.master }));
$('#modList').addEventListener('click', async (e) => {
  const b = e.target.closest('[data-install]');
  if (!b) return;
  const repo = b.dataset.install, name = b.dataset.name;
  mods.busy[repo] = t('ModFinding');
  renderMods();
  try {
    mods.state = await call('mods.install', { repo, name });
    toast(tf('ModInstalledOk', name));
    loadCoop();
  } catch (err) { toast(err.message, true); }
  delete mods.busy[repo];
  renderMine();
  renderMods();
});
handlers['mods.progress'] = ({ repo, text }) => {
  if (repo === 'link') { $('#modLinkLabel').textContent = text; return; }
  if (mods.busy[repo]) { mods.busy[repo] = text; renderMods(); }
};
// A mod that is not in PortWatch's catalogue: "Adicionar" beside the search opens a panel for its GitHub
// link; it installs from the mod's latest release. A click outside or Esc closes the panel (not mid-install).
function modPop(open) {
  if (!open && $('#modLinkGo').disabled) return;
  $('#modPop').hidden = !open;
  $('#modAddBtn').setAttribute('aria-expanded', String(open));
  if (open) $('#modLink').focus();
}
$('#modAddBtn').addEventListener('click', () => modPop($('#modPop').hidden));
document.addEventListener('mousedown', (e) => { if (!$('#modPop').hidden && !e.target.closest('.modadd')) modPop(false); });
$('#modPop').addEventListener('keydown', (e) => { if (e.key === 'Escape') modPop(false); });
$('#modLinkGo').addEventListener('click', async (e) => {
  const url = $('#modLink').value.trim();
  if (!url) return $('#modLink').focus();
  await run(e.currentTarget, async () => {
    try {
      const r = await call('mods.link', { url });
      mods.state = r.state;
      $('#modLink').value = '';
      toast(tf('ModInstalledOk', r.name));
    } finally {
      $('#modLinkLabel').textContent = t('ModLinkGo');
      if (!$('#modLink').value) setTimeout(() => modPop(false));
      renderMine();
      if (mods.list) renderMods();
    }
  });
});
$('#modLink').addEventListener('keydown', (e) => { if (e.key === 'Enter') $('#modLinkGo').click(); });

async function loadMods(force) {
  if (mods.list && !force) { renderMods(); return; }
  $('#modList').innerHTML = `<div class="empty">${esc(t('Loading'))}</div>`;
  try { mods.list = (await call('portwatch.mods')).mods.filter((m) => m.category !== 'launchers' && !/launcher/i.test(m.name)); }
  catch { $('#modList').innerHTML = `<div class="empty">${esc(t('ModFail'))}</div>`; return; }
  const cats = MOD_CATS.filter((c) => mods.list.some((m) => m.category === c));
  $('#modFilter').innerHTML = ['all', ...cats].map((c) => `<button data-v="${c}" class="${c === mods.cat ? 'on' : ''}">${esc(c === 'all' ? t('CatAll') : t('Cat' + c))}</button>`).join('');
  renderMods();
}
function renderMods() {
  const rt = app.runtime?.current?.name || '';
  let list = mods.list || [];
  if (mods.cat !== 'all') list = list.filter((m) => m.category === mods.cat);
  if (mods.q) list = list.filter((m) => (m.name + ' ' + m.desc).toLowerCase().includes(mods.q));
  $('#modList').innerHTML = list.slice(0, 60).map((m) => `
    <div class="mcard">
      ${modPic(m)}
      <div class="mt"><b>${esc(m.name)}</b><span class="likes"><i data-icon="s-heart"></i>${m.likes}</span></div>
      <span class="mc">${esc(t('Cat' + m.category) === 'Cat' + m.category ? m.category : t('Cat' + m.category))}</span>
      <span class="md">${esc(m.desc || '')}</span>
      <div class="mf"><span class="works ${m.works ? '' : 'no'}">${m.works ? `<i data-icon="s-check-circle"></i>${esc(tf('ModWorks', rt))}` : esc(tf('ModUntested', rt))}</span>
        <span class="mbtns">${modBtn(m)}<button class="pill ghost-pill" data-url="${esc(m.url)}" title="${esc(t('ModSee'))}">${site(m.url)}</button></span></div>
    </div>`).join('') || `<div class="empty">—</div>`;
  paintIcons($('#modList'));
  wireCards($('#modList'));
  // No picture in the README: the mod's initials stand in, so every card keeps the same shape.
  $$('.mpic img', $('#modList')).forEach((img) => img.addEventListener('error', () => { img.parentElement.classList.add('none'); img.hidden = true; }));
}
// The mod's picture comes from its GitHub README, through the host (/modimg/owner/repo); loaded as cards scroll in.
function modPic(mod) {
  const m = /^https:\/\/github\.com\/([\w.-]+)\/([\w.-]+)\/?$/.exec(mod.url || '');
  const img = m ? `<img src="modimg/${m[1]}/${m[2]}" alt="" loading="lazy">` : '';
  return `<span class="mpic ${m ? '' : 'none'}"><b>${esc(abbr(mod.name))}</b>${img}</span>`;
}
$('#modFilter').addEventListener('click', (e) => {
  const b = e.target.closest('button');
  if (!b) return;
  mods.cat = b.dataset.v;
  $$('#modFilter button').forEach((x) => x.classList.toggle('on', x === b));
  renderMods();
});
$('#modSearch').addEventListener('input', (e) => { mods.q = e.target.value.trim().toLowerCase(); renderMods(); });

// ---------------- start ----------------
// Starts the page again in the language just saved (the setup, if still needed, opens again by itself).
function relang(page) {
  const q = new URLSearchParams(location.search);
  if (page) q.set('page', page);
  location.replace(location.pathname + (q.toString() ? '?' + q : ''));
}
function load(init) {
  S = init.strings;
  app = { ...app, ...init };
  document.documentElement.classList.toggle('glass', !!init.glass);
  const sup = init.support || {};
  $('#supportPix').hidden = !sup.pix;
  $('#supportKofi').hidden = !sup.kofi;
  const any = sup.pix || sup.kofi || sup.usdtSol;
  $('#supportRail').hidden = !any;
  // No donation address at all: the page leaves the rail and the gamepad's page cycle.
  if (!any && ORDER.includes('support')) ORDER.splice(ORDER.indexOf('support'), 1);
  cryptoCard(sup.usdtSol);
  document.documentElement.lang = init.lang === 'pt' ? 'pt-BR' : 'en';
  applyStrings();
  renderProfile();
  renderState(init.state);
}

// Cards drawn before the first art arrived get their pictures once it does.
const artAdded = handlers['art.added'];
handlers['art.added'] = (entry) => {
  const had = art.list.length;
  artAdded(entry);
  if (had < 8) {
    if (hl.cards.length && !hl.loading) renderHighlights();
    if (page === 'saves') renderSaves();
  }
};

async function boot() {
  paintIcons(); paintConsoles(); wireHover();
  try { F1ITEMS = await fetch('f1items.json').then((r) => r.json()); } catch { F1ITEMS = []; }
  for (const k of LARP_KINDS) {
    try { ITEMS[k] = await fetch(k + 'items.json').then((r) => r.json()); } catch { ITEMS[k] = []; }
  }
  const init = await call('init');
  load(init);
  moveHighlight($('#menu button.on'), true);
  setArt(init.art);
  if (init.fetchArt) call('art.fetch');
  loadSaves();
  loadHomeNews();

  gsap.timeline({ defaults: { ease: 'power3.out' } })
    .from('#brand', { scale: .8, opacity: 0, duration: .6 })
    .from('#menu button', { x: -18, opacity: 0, duration: .4, stagger: .04 }, '-=.4')
    .from('#top', { y: -10, opacity: 0, duration: .45, clearProps: 'transform,opacity' }, '-=.35')
    // No transform may stay on the hero: the details panel inside it is position: fixed.
    .from('.hero', { y: 26, opacity: 0, duration: .7, clearProps: 'transform,opacity' }, '-=.3')
    .from('.homegrid > *', { y: 26, opacity: 0, duration: .6, stagger: .08, clearProps: 'transform,opacity' }, '-=.45');
  requestAnimationFrame(pollPad);
  checkUpdates(false, false);
  setTimeout(() => checkUpdates(), 3000);
  setTimeout(checkSelf, 4000);
  setInterval(checkSelf, 6 * 60 * 60 * 1000);
  setInterval(() => checkUpdates(), 6 * 60 * 60 * 1000);

  const params = new URLSearchParams(location.search);
  if (init.setup || params.get('setup')) openSetup();
  if (params.get('page')) go(params.get('page'));
  if (params.get('play')) setTimeout(play, 600);
}
window.addEventListener('resize', () => moveHighlight($('#menu button.on'), true));
boot();

// ---------------- first start: game, build, quick choices, play ----------------
const setup = { step: 0, controls: 'gamepad', console: 'series-s', art: true, minimize: true };
const SETUP_STEPS = ['welcome', 'game', 'build', 'quick', 'done'];
function openSetup() {
  const s = app.settings || {};
  setup.step = 0;
  setup.art = s.officialArt !== false;
  setup.minimize = s.minimize !== false;
  $('#setup').hidden = false;
  renderSetup();
  gsap.fromTo('#setup', { opacity: 0 }, { opacity: 1, duration: .3 });
  gsap.fromTo('.setup-card', { y: 30, scale: .97 }, { y: 0, scale: 1, duration: .55, ease: 'power3.out' });
}
async function closeSetup() {
  await call('setup.done').catch(() => {});
  gsap.to('#setup', { opacity: 0, duration: .25, onComplete: () => { $('#setup').hidden = true; } });
  renderState(await call('state'));
}
const setupReady = {
  game: () => !!app.settings.gameOk,
  build: () => !!app.settings.victory,
};
function renderSetup(dir = 0) {
  const name = SETUP_STEPS[setup.step], s = app.settings || {}, rt = app.runtime || {};
  $('#setupDots').innerHTML = SETUP_STEPS.map((_, i) => `<span class="${i === setup.step ? 'on' : i < setup.step ? 'done' : ''}"></span>`).join('');
  const body = $('#setupBody');
  const gpu = (rt.gpus || [])[0] || t('RecNoGpu'), vram = rt.vram > 0 ? ` · ${Math.round(rt.vram / 1024)} GB` : '';
  if (name === 'welcome') {
    body.innerHTML = `<div class="setup-hero"><span class="setup-logo">SanLauncher</span></div>
      <h2>${esc(t('SetupHello'))}</h2><p>${esc(t('SetupHelloText'))}</p>
      <label>${esc(t('Language'))}</label>
      <div class="seg" id="setupLang"><button data-v="auto">Auto</button><button data-v="pt">Português</button><button data-v="en">English</button></div>`;
    $$('#setupLang button').forEach((b) => b.classList.toggle('on', b.dataset.v === (s.lang || 'auto')));
    $('#setupLang').addEventListener('click', async (e) => {
      const b = e.target.closest('button');
      if (!b) return;
      const init = await call('setup.lang', { lang: b.dataset.v });
      if ((init.lang === 'pt' ? 'pt-BR' : 'en') !== document.documentElement.lang) return relang();
      load(init);
      renderSetup();
    });
  } else if (name === 'game') {
    const ok = !!s.gameOk;
    body.innerHTML = `<span class="setup-step">${esc(tf('SetupStep', 1, 3))}</span><h2>${esc(t('SetupGame'))}</h2><p>${esc(t('SetupGameText'))}</p>
      <button class="setup-pick ${ok ? 'ok' : ''}" id="setupGameBtn">
        <i data-icon="${ok ? 's-check-circle' : 's-folder'}"></i>
        <span class="grow"><b>${esc(ok ? t('GameFound') : t('GameFind'))}</b><small>${esc(ok ? s.game : 'game_scarlett_master.exe')}</small></span>
        <em>${esc(ok ? t('GameChange') : t('SetupChoose'))}</em></button>`;
    $('#setupGameBtn').addEventListener('click', async (e) => {
      const dir = await call('browse', { kind: 'game' });
      if (!dir) return;
      await run(e.currentTarget, async () => { load(await call('game.set', { dir })); renderSetup(); });
    });
  } else if (name === 'build') {
    const mine = installedKinds(), rec = recommendKind(), sel = curRuntime();
    const rows = mine.filter((k) => (s.exes || {})[k.id]).map((k) => `
      <button class="setup-pick ${k.id === sel && s.victory ? 'ok' : ''}" data-use-kind="${esc(k.id)}"><i data-icon="${k.id === sel && s.victory ? 's-check-circle' : 's-cpu-bolt'}"></i>
        <span class="grow"><b>${esc(k.name)}</b><small>${esc(k.gpu)}</small></span><em>${esc(k.id === sel && s.victory ? t('IInUse') : t('IUse'))}</em></button>`).join('');
    body.innerHTML = `<span class="setup-step">${esc(tf('SetupStep', 2, 3))}</span><h2>${esc(t('SetupBuild'))}</h2><p>${esc(t('SetupBuildText'))}</p>
      <div class="setup-pc"><i data-icon="s-cpu-bolt"></i>${esc(t('RecYourPc'))}: <b>${esc(gpu + vram)}</b></div>
      ${rows}
      ${rec && !mine.some((k) => k.id === rec.id && (s.exes || {})[k.id]) ? `<button class="setup-pick rec" id="setupRec"><i data-icon="s-download"></i>
        <span class="grow"><b>${esc(tf('RecInstall', rec.name))} <span class="tag teal">${esc(t('RecTag'))}</span></b><small>${esc(rec.id === 'vodka' ? t('RecWhyVodka') : t('RecWhyOther'))}</small></span><em>${esc(t('SetupGet'))}</em></button>` : ''}
      <button class="setup-pick" id="setupHave"><i data-icon="s-folder"></i>
        <span class="grow"><b>${esc(t('SetupHave'))}</b><small>victory.exe · larp.exe · vodka.exe</small></span><em>${esc(t('SetupChoose'))}</em></button>
      ${rt.vram > 0 && rt.vram < 8000 ? `<span class="rec-tip"><i data-icon="s-info-circle"></i>${esc(t('RecLowVram'))}</span>` : ''}`;
    $$('[data-use-kind]', body).forEach((b) => b.addEventListener('click', (e) => run(e.currentTarget, async () => { await useRuntime(b.dataset.useKind); renderSetup(); })));
    $('#setupRec')?.addEventListener('click', async (e) => { await installRuntime(e.currentTarget, rec.id); renderSetup(); });
    $('#setupHave').addEventListener('click', async (e) => {
      const exe = await call('browse', { kind: 'victory' });
      if (!exe) return;
      await run(e.currentTarget, async () => { load(await call('setup.exe', { exe })); renderSetup(); });
    });
  } else if (name === 'quick') {
    const opt = (key, v, icon, label, sub) => `<button class="setup-opt ${setup[key] === v ? 'on' : ''}" data-k="${key}" data-v="${v}"><i data-icon="${icon}"></i><b>${esc(label)}</b>${sub ? `<small>${esc(sub)}</small>` : ''}</button>`;
    body.innerHTML = `<span class="setup-step">${esc(tf('SetupStep', 3, 3))}</span><h2>${esc(t('SetupQuick'))}</h2><p>${esc(t('SetupQuickText'))}</p>
      <label>${esc(t('SetupControls'))}</label>
      <div class="setup-opts">${opt('controls', 'gamepad', 's-xbox', t('SetupXbox'))}${opt('controls', 'dualsense', 's-gamepad', 'PlayStation')}${opt('controls', 'keyboard', 'keyboard', t('CtrlKeys'))}</div>
      <label>${esc(t('SetupLook'))}</label>
      <div class="setup-opts">${opt('console', 'series-s', 's-play', t('SetupLight'), t('SetupLightSub'))}${opt('console', 'series-x', 's-monitor', t('SetupBest'), t('SetupBestSub'))}</div>
      <div class="toggle-row"><button class="toggle ${setup.art ? 'on' : ''}" data-flag="art"></button><span>${esc(t('SetupArt'))}</span></div>
      <div class="toggle-row"><button class="toggle ${setup.minimize ? 'on' : ''}" data-flag="minimize"></button><span>${esc(t('CloseOnPlay'))}</span></div>`;
    $$('.setup-opt', body).forEach((b) => b.addEventListener('click', () => { setup[b.dataset.k] = b.dataset.v; renderSetup(); }));
    $$('[data-flag]', body).forEach((b) => b.addEventListener('click', () => { setup[b.dataset.flag] = !setup[b.dataset.flag]; renderSetup(); }));
  } else {
    body.innerHTML = `<div class="setup-hero done"><i data-icon="s-check-circle"></i></div>
      <h2>${esc(t('SetupDone'))}</h2><p>${esc(t('SetupDoneText'))}</p>`;
  }
  paintIcons(body);
  $('#setupBack').hidden = setup.step === 0 || name === 'done';
  $('#setupSkip').hidden = name === 'done';
  $('#setupNextLabel').textContent = name === 'welcome' ? t('SetupStart') : name === 'done' ? t('SetupPlay') : t('SetupNext');
  $('#setupNext').disabled = !!setupReady[name] && !setupReady[name]();
  if (dir) gsap.fromTo(body.children, { x: 30 * dir, opacity: 0 }, { x: 0, opacity: 1, duration: .35, ease: 'power3.out', stagger: .03 });
}
$('#setupNext').addEventListener('click', (e) => run(e.currentTarget, async () => {
  const name = SETUP_STEPS[setup.step];
  if (name === 'quick') {
    load(await call('setup.quick', { controls: setup.controls, console: setup.console, art: setup.art, minimize: setup.minimize }));
    if (app.fetchArt) call('art.fetch');
  }
  if (name === 'done') {
    await closeSetup();
    go('play');
    setTimeout(play, 500);
    return;
  }
  setup.step++;
  renderSetup(1);
}));
$('#setupBack').addEventListener('click', () => { if (setup.step > 0) { setup.step--; renderSetup(-1); } });
$('#setupSkip').addEventListener('click', () => closeSetup());
$('#redoSetup').addEventListener('click', openSetup);

// Support page: each card opens its donation page in the browser (the addresses live in the C# host).
$('#supportPix').addEventListener('click', () => call('open', { target: 'support:pix' }));
// Crypto: the address as text and as a QR code made from that same text (vendor/qrcode.js), so both always match.
function cryptoCard(addr) {
  $('#supportCrypto').hidden = !addr;
  if (!addr) return;
  $('#cryptoAddr').textContent = addr;
  const q = qrcode(0, 'M');
  q.addData(addr);
  q.make();
  $('#cryptoQr').innerHTML = q.createSvgTag({ cellSize: 4, margin: 2, scalable: true });
}
$('#cryptoCopy').addEventListener('click', async () => {
  await call('copy', { text: $('#cryptoAddr').textContent });
  toast(t('SupportCopied'));
});
$('#supportKofi').addEventListener('click', () => call('open', { target: 'support:kofi' }));

// ---------------- support goal: a bar with a flame at its tip, and the supporters wall ----------------
// donations.json is rebuilt every 15 min on GitHub from LivePix + the USDT address (tools/donations); the host fetches it.
const goal = { data: null, shown: 0, embers: false, flame: null };
// Whole amounts without decimals (R$ 5.000); anything with cents shows them (R$ 1,05). cents forces one way.
const hasCents = (v) => Math.round(v * 100) % 100 !== 0;
const brl = (v, cents = hasCents(v)) => new Intl.NumberFormat(document.documentElement.lang === 'en' ? 'en-US' : 'pt-BR', { style: 'currency', currency: 'BRL', minimumFractionDigits: cents ? 2 : 0, maximumFractionDigits: cents ? 2 : 0 }).format(v);
function ago(iso) {
  const m = Math.max(0, (Date.now() - new Date(iso)) / 60000);
  if (m < 2) return t('AgoNow');
  if (m < 60) return tf('AgoMin', Math.round(m));
  if (m < 24 * 60) return tf('AgoHour', Math.round(m / 60));
  const d = Math.floor(m / (24 * 60));
  return d === 1 ? t('AgoYesterday') : tf('AgoDays', d);
}
const AV = ['#ffd36b', '#ff9f8a', '#8AF1FD', '#c7b8ff', '#a8f0b0', '#ffb36b'];
async function loadGoal() {
  let d;
  try { d = await call('donations'); } catch { d = null; }
  const box = $('#goal');
  if (!d || !(d.goal > 0)) { box.hidden = true; $('.donate-head').hidden = false; return; }
  goal.data = d;
  box.hidden = false;
  $('.donate-head').hidden = true;
  const total = Math.max(0, d.total || 0), p = Math.min(1, total / d.goal), n = d.supporters || 0;
  $('#goalTitle').textContent = tf('GoalTitle', brl(d.goal));
  $('#goalOf').textContent = tf('GoalOf', brl(d.goal));
  $('#goalCount').innerHTML = n === 1 ? esc(t('GoalCountOne')) : esc(tf('GoalCount', '\u0001')).replace('\u0001', `<b>${n}</b>`);
  $('#goalLeft').innerHTML = p >= 1 ? esc(t('GoalDone')) : esc(tf('GoalLeft', '\u0001')).replace('\u0001', `<b>${esc(brl(d.goal - total))}</b>`);
  $('#wallCount').textContent = n;
  const rows = (d.recent || []).map((r, i) => {
    const name = r.name || (r.via === 'crypto' ? t('AnonCrypto') : t('Anon'));
    return `<div class="gm-row"><span class="gm-av" style="background:${r.name ? AV[(name.charCodeAt(0) + name.length) % AV.length] : '#3a4247'}">${esc(r.name ? name[0].toUpperCase() : '?')}</span>
      <span class="gn"><b>${esc(name)} <i class="t-${r.tier || 'bronze'}"></i></b>${r.msg ? `<small>“${esc(r.msg)}”</small>` : ''}</span><span class="gw">${esc(ago(r.at))}</span></div>`;
  });
  $('#wallList').innerHTML = rows.join('') || `<p class="gm-empty"><i data-icon="s-heart"></i>${esc(t('WallEmpty'))}</p>`;
  paintIcons($('#wallList'));
  // The bar fills from where it was to the new total; the flame rides its tip and grows with it.
  const o = { p: goal.shown }, cents = hasCents(total);
  gsap.to(o, { p, duration: goal.shown ? .8 : 1.6, ease: 'power3.out', onComplete: () => { $('#goalNow').textContent = brl(total, cents); }, onUpdate: () => {
    goal.shown = o.p;
    $('#goalFill').style.width = (o.p * 100) + '%';
    $('.gm-fire').style.left = (o.p * 100) + '%';
    $('#goalNow').textContent = brl(Math.round(o.p * d.goal * 100) / 100, cents);
    $('#goalPct').textContent = Math.floor(o.p * 100) + '%';
  } });
  gsap.set('.gm-fire', { scale: .75 + .45 * p, transformOrigin: '50% 90%' });
  if (!goal.flame) {
    goal.flame = [
      gsap.to('.gm-fire .f-out', { scaleY: 1.12, scaleX: .94, transformOrigin: '50% 90%', duration: .35, yoyo: true, repeat: -1, ease: 'sine.inOut' }),
      gsap.to('.gm-fire .f-in', { scaleY: 1.2, transformOrigin: '50% 90%', duration: .25, yoyo: true, repeat: -1, ease: 'sine.inOut' }),
    ];
  }
  if (!goal.embers && !matchMedia('(prefers-reduced-motion: reduce)').matches) {
    goal.embers = true;
    const track = $('#goalTrack');
    for (let i = 0; i < 12; i++) {
      const e = document.createElement('span');
      e.className = 'gm-ember';
      track.appendChild(e);
      const fly = () => gsap.fromTo(e, { left: (goal.shown * 100) + '%', top: 0, x: gsap.utils.random(-10, 10), y: 0, opacity: page === 'support' ? 1 : 0, scale: gsap.utils.random(.6, 1.3) },
        { y: gsap.utils.random(-60, -110), x: '+=' + gsap.utils.random(-25, 25), opacity: 0, duration: gsap.utils.random(1, 1.9), ease: 'power1.out', delay: gsap.utils.random(0, 1.5), onComplete: fly });
      fly();
    }
  }
}
$('#goalPix').addEventListener('click', () => call('open', { target: 'support:pix' }));
$('#goalCrypto').addEventListener('click', () => $('#supportCrypto').scrollIntoView({ behavior: 'smooth', block: 'center' }));

