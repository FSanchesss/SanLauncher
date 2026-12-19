// Liquid Glass UI on the launcher's buttons (vendor/liquid-glass.js, built from tools/liquid-glass).
// Clear glass bends the page behind it; tinted glass takes the button's own CSS colour.
// Effects from the library on the main buttons:
//  - a label that changes comes in letter by letter, each letter out of a blur (GlassSwap's look);
//  - a button that starts work (it turns disabled right after a click) shows the library's spinner
//    where its icon was; when the work ends the glass swells once (`pulse`) and a check draws itself
//    in (GlassActionButton's success), or the button shakes if the launcher showed an error;
//  - Play: spinner while the game starts, then a wave out of it into the loading screen (below).
(() => {
  const G = window.SanGlass;
  if (!G) return;
  const RULES = [
    ['.hero .cta', { material: 'tinted', live: true }],
    ['.cta', { material: 'tinted' }],
    ['.pill-cyan, .pill-pink, .pill-peach, .pill-white', { material: 'tinted' }],
    ['.pill-ghost, .pill-glass, .upchip', { material: 'clear', tint: 0.18 }],
    ['.iconbtn', { material: 'clear', tint: 0.2 }],
    ['.hero .rbtn', { material: 'clear', tint: 0.12, live: true }],
    ['.rbtn', { material: 'clear', tint: 0.15 }],
    ['#menu .hl', { material: 'clear', tint: 0.25, swell: false, pull: false }],
    ['#toast', { material: 'clear', tint: 0.3, swell: false, pull: false }],
  ];
  // Buttons whose label and busy state get the effects.
  const MAIN = '.cta, .pill, .upchip';

  const css = document.createElement('style');
  css.textContent = `
    [data-glass-host] > :not(canvas) { scale: var(--glass-bend, 1); }
    .sg-ico { display: inline-grid; place-items: center; flex: none; }
    .sg-ico svg { width: 18px; height: 18px; display: block; }
    .pill .sg-ico svg { width: 17px; height: 17px; }
    .sg-hide { display: none !important; }
    .sg-word { display: inline-block; white-space: pre; }
  `;
  document.head.appendChild(css);

  const SVG = (inner, attr = '') =>
    `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.5" stroke-linecap="round" stroke-linejoin="round" ${attr}>${inner}</svg>`;
  const SPIN = SVG('<path d="M21 12a9 9 0 1 1-6.22-8.56"/>', 'data-glass-spin=""');
  const CHECK = SVG('<path data-glass-draw="" d="M4.5 12.75l6 6 9-13.5"/>');

  // ---- labels: letter by letter ----
  let quiet = 0; // our own DOM writes are not changes to animate
  const letters = (el, text) => {
    quiet++;
    el.setAttribute('aria-label', text);
    el.textContent = '';
    const word = document.createElement('span');
    word.className = 'sg-word';
    word.setAttribute('aria-hidden', 'true');
    Array.from(text).forEach((ch, i) => {
      const s = document.createElement('span');
      s.setAttribute('data-glass-letter', '');
      s.style.setProperty('--glass-c', i);
      s.textContent = ch;
      word.appendChild(s);
    });
    el.appendChild(word);
    queueMicrotask(() => quiet--);
  };
  const lastText = new WeakMap();
  const labelOf = (node) => {
    const el = node.nodeType === 3 ? node.parentElement : node;
    if (!el || el.closest('.sg-ico, canvas, svg, i')) return null;
    const host = el.closest('[data-glass-host]');
    if (!host || !host.matches(MAIN) || el === host) return null;
    return el.children.length === 0 || el.querySelector(':scope > .sg-word') ? el : null;
  };

  // ---- icons: spinner, check ----
  const iconOf = (host) => host.querySelector(':scope > i');
  const showIcon = (host, html) => {
    quiet++;
    host.querySelector(':scope > .sg-ico')?.remove();
    const icon = iconOf(host);
    if (html) {
      const s = document.createElement('span');
      s.className = 'sg-ico';
      s.setAttribute('data-glass-in', '');
      s.innerHTML = html;
      if (icon) { icon.classList.add('sg-hide'); icon.before(s); } else host.prepend(s);
    } else if (icon) icon.classList.remove('sg-hide');
    queueMicrotask(() => quiet--);
  };

  // ---- busy: disabled right after a click ----
  const clicked = new WeakMap();
  const busy = new Map(); // host -> { failed }
  document.addEventListener('click', (e) => {
    const host = e.target.closest && e.target.closest('[data-glass-host]');
    if (host && host.matches(MAIN)) clicked.set(host, performance.now());
  }, true);
  const playing = () => (typeof t === 'function' ? t('HPlaying') : 'Jogando');
  const startBusy = (host) => {
    if (busy.has(host)) return;
    busy.set(host, { failed: false });
    showIcon(host, SPIN);
  };
  const endBusy = (host) => {
    const b = busy.get(host);
    if (!b) return;
    busy.delete(host);
    if (b.failed) {
      showIcon(host, null);
      if (window.gsap) gsap.fromTo(host, { x: -6 }, { x: 0, duration: .5, ease: 'elastic.out(1, .3)' });
      return;
    }
    showIcon(host, CHECK);
    G.pulse(host, .45);
    setTimeout(() => { if (!busy.has(host)) showIcon(host, null); }, 1600);
  };
  const toastEl = document.getElementById('toast');
  if (toastEl) new MutationObserver(() => {
    if (toastEl.classList.contains('err')) for (const b of busy.values()) b.failed = true;
  }).observe(toastEl, { attributes: true, attributeFilter: ['class'], childList: true, characterData: true, subtree: true });

  // Play: the label says when the game runs (the button stays disabled while it does).
  const playBtn = document.getElementById('playBtn');
  const onPlayLabel = (text) => {
    if (!playBtn) return;
    if (text === playing() && busy.has(playBtn)) endBusy(playBtn);
  };

  // ---- attach and watch ----
  const scan = (root) => {
    for (const [sel, props] of RULES) {
      if (root.matches && root.matches(sel)) G.attach(root, props);
      if (root.querySelectorAll) root.querySelectorAll(sel).forEach((el) => G.attach(el, props));
    }
    remember(root);
  };
  // The labels there now: only later changes animate.
  const remember = (root) => {
    const hosts = root.matches && root.matches(MAIN) ? [root] : [...(root.querySelectorAll ? root.querySelectorAll(MAIN) : [])];
    for (const h of hosts) h.querySelectorAll('span').forEach((s) => { const el = labelOf(s); if (el && !lastText.has(el)) lastText.set(el, el.textContent); });
  };
  G.start();
  scan(document.body);

  new MutationObserver((list) => {
    for (const m of list) {
      // Code that replaces a host's content takes the glass canvas with it: put it back.
      for (const n of m.removedNodes) if (n.nodeName === 'CANVAS' && m.target.hasAttribute && m.target.hasAttribute('data-glass-host') && !n.isConnected) m.target.prepend(n);
      if (m.type === 'attributes') {
        const host = m.target;
        if (!host.matches(MAIN) || !G.has(host)) continue;
        if (host.disabled) { if (performance.now() - (clicked.get(host) || 0) < 1500) startBusy(host); }
        else if (host !== playBtn || busy.has(host)) endBusy(host);
        continue;
      }
      for (const n of m.addedNodes) if (n.nodeType === 1 && n.id !== 'sanglass-root') scan(n);
      if (quiet) continue;
      const el = labelOf(m.target);
      if (!el) continue;
      const text = el.textContent;
      if (!text.trim() || lastText.get(el) === text) continue;
      const had = lastText.has(el);
      lastText.set(el, text);
      if (had) letters(el, text);
      if (el.id === 'playLabel') onPlayLabel(text);
    }
  }).observe(document.body, { childList: true, subtree: true, characterData: true, attributes: true, attributeFilter: ['disabled'] });

  // ---- Play: the wave into the loading screen ----
  // A press on Play (one button, as it was) leans the page in towards it while the launcher gets the
  // game ready; when the runtime has started, a wave of colour bursts out of the button and the loading
  // screen is behind it (Action Button's `sweep`, the library's sweepPage). A failed start lets the page go.
  if (playBtn && typeof play === 'function' && G.sweep) {
    let starting = null;
    const plainPlay = window.play;
    window.play = async (preload = false) => {
      if (preload || starting || playBtn.disabled || playBtn.hidden || page !== 'play') return plainPlay(preload);
      let res, rej;
      const work = new Promise((a, b) => { res = a; rej = b; });
      work.catch(() => {});
      starting = { res, rej };
      G.sweep(playBtn, { work, change: () => showGameLoad() });
      const ok = await plainPlay(preload);
      if (!ok && starting) { starting.rej(new Error('play')); starting = null; }
      return ok;
    };
    // app.js asks on game.start: the wave brings the loading screen in, so it does not show it itself.
    window.glassPlayTakesStart = () => {
      if (!starting) return false;
      starting.res(); starting = null;
      return true;
    };
    const exited = handlers['game.exit'];
    handlers['game.exit'] = (d) => {
      if (starting) { starting.rej(new Error('exit')); starting = null; }
      exited(d);
    };
  }

})();
