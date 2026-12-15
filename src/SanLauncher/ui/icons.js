// Line icons drawn for SanLauncher (24×24, stroke). Used as <i data-icon="name"></i>.
const ICONS = {
  play: '<path d="M8 5.5v13l10.5-6.5z"/>',
  layers: '<path d="M12 3 3 7.5l9 4.5 9-4.5z"/><path d="m3 12 9 4.5 9-4.5"/><path d="m3 16.5 9 4.5 9-4.5"/>',
  save: '<path d="M5 3h11l4 4v12a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V4a1 1 0 0 1 1-1z"/><path d="M8 3v5h7V3"/><path d="M7 21v-7h10v7"/>',
  news: '<rect x="3" y="4" width="18" height="16" rx="2.5"/><path d="M7 9h10M7 13h10M7 17h6"/>',
  sliders: '<path d="M4 7h9M17 7h3M4 17h3M11 17h9"/><circle cx="15" cy="7" r="2"/><circle cx="9" cy="17" r="2"/>',
  cloud: '<path d="M7 18.5a4.5 4.5 0 0 1-.5-8.97A6 6 0 0 1 18 8.5a5 5 0 0 1 0 10z"/>',
  folder: '<path d="M3 7.5A2.5 2.5 0 0 1 5.5 5H9l2 2h7.5A2.5 2.5 0 0 1 21 9.5v7a2.5 2.5 0 0 1-2.5 2.5h-13A2.5 2.5 0 0 1 3 16.5z"/>',
  download: '<path d="M12 4v11M7 10.5l5 5 5-5M5 20h14"/>',
  upload: '<path d="M12 20V9M7 13.5l5-5 5 5M5 4h14"/>',
  arrow: '<path d="M5 12h14M13 6l6 6-6 6"/>',
  chevL: '<path d="m14.5 6-6 6 6 6"/>',
  chevR: '<path d="m9.5 6 6 6-6 6"/>',
  clock: '<circle cx="12" cy="12" r="8.5"/><path d="M12 7.5V12l3 2"/>',
  plus: '<path d="M12 5v14M5 12h14"/>',
  trash: '<path d="M4 7h16M10 11v6M14 11v6M6 7l1 13h10l1-13M9 7V4h6v3"/>',
  hammer: '<path d="m14 7 3-3 3 3-3 3"/><path d="M17 4 6.5 14.5"/><path d="m3 21 4.5-4.5 2 2L5 23"/><path d="m8 13 3 3"/>',
  file: '<path d="M6 3h9l4 4v14H6z"/><path d="M14 3v5h5M9 13h7M9 17h7"/>',
  minus: '<path d="M6 12h12"/>',
  card: '<rect x="2.5" y="5" width="19" height="14" rx="2.5"/><path d="M2.5 9.5h19M6.5 15h4"/>',
  square: '<rect x="6.5" y="6.5" width="11" height="11" rx="1"/>',
  x: '<path d="m7 7 10 10M17 7 7 17"/>',
  user: '<circle cx="12" cy="8" r="4"/><path d="M4 21a8 8 0 0 1 16 0"/>',
  logout: '<path d="M14 4h5v16h-5M10 8l-4 4 4 4M6 12h11"/>',
  search: '<circle cx="11" cy="11" r="6.5"/><path d="m20 20-4.2-4.2"/>',
  ext: '<path d="M14 4h6v6M20 4l-9 9M18 14v5a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V7a1 1 0 0 1 1-1h5"/>',
  globe: '<circle cx="12" cy="12" r="8.5"/><path d="M3.5 12h17M12 3.5c2.6 2.6 2.6 14.4 0 17M12 3.5c-2.6 2.6-2.6 14.4 0 17"/>',
  gamepad: '<path d="M7 8h10a4 4 0 0 1 3.9 4.9l-1 4.3a2 2 0 0 1-3.5.8L14.5 16h-5L7.6 18a2 2 0 0 1-3.5-.8l-1-4.3A4 4 0 0 1 7 8z"/><path d="M8 11v3M6.5 12.5h3"/><circle cx="16" cy="11.5" r=".6"/><circle cx="17.5" cy="13.5" r=".6"/>',
  keyboard: '<rect x="2.5" y="6.5" width="19" height="11" rx="2"/><path d="M6 10h.01M9 10h.01M12 10h.01M15 10h.01M18 10h.01M7 14h10"/>',
  chip: '<rect x="6" y="6" width="12" height="12" rx="2"/><path d="M9 3v3M15 3v3M9 18v3M15 18v3M3 9h3M3 15h3M18 9h3M18 15h3"/>',
  github: '<path d="M9 19c-4 1.3-4-2-6-2.5M15 21v-3.2a2.8 2.8 0 0 0-.8-2.2c2.6-.3 5.3-1.3 5.3-5.8a4.5 4.5 0 0 0-1.2-3.1 4.2 4.2 0 0 0-.1-3.1s-1-.3-3.3 1.2a11.4 11.4 0 0 0-6 0C6.6 3.3 5.6 3.6 5.6 3.6a4.2 4.2 0 0 0-.1 3.1 4.5 4.5 0 0 0-1.2 3.1c0 4.5 2.7 5.5 5.3 5.8a2.8 2.8 0 0 0-.8 2.2V21"/>',
};

/* Console drawings made for SanLauncher (not the manufacturer's logos): a short white box with a
   round vent for Series S, a dark tower with a vented top for Series X. */
const CONSOLES = {
  'series-s': '<svg viewBox="0 0 72 44" aria-hidden="true"><rect x="6" y="9" width="60" height="28" rx="5" fill="#f4f2fa"/><rect x="6" y="31" width="60" height="6" rx="3" fill="#d9d5e6"/><circle cx="50" cy="21" r="9.5" fill="#1a1530"/><circle cx="50" cy="21" r="6.8" fill="#2e2950"/><g fill="#1a1530" opacity=".55"><circle cx="47" cy="18" r=".9"/><circle cx="50" cy="17" r=".9"/><circle cx="53" cy="18" r=".9"/><circle cx="46" cy="21" r=".9"/><circle cx="54" cy="21" r=".9"/><circle cx="47" cy="24" r=".9"/><circle cx="50" cy="25" r=".9"/><circle cx="53" cy="24" r=".9"/></g><rect x="13" y="15" width="16" height="2.4" rx="1.2" fill="#c9c4d8"/><circle cx="15" cy="27" r="1.6" fill="#c9c4d8"/></svg>',
  'series-x': '<svg viewBox="0 0 72 44" aria-hidden="true"><rect x="24" y="3" width="24" height="38" rx="3.5" fill="#15132a" stroke="#f4f2fa" stroke-width="1.4"/><ellipse cx="36" cy="6.5" rx="9" ry="2.2" fill="#3a3560"/><g fill="#8d86b8"><circle cx="32" cy="6.5" r=".8"/><circle cx="36" cy="6.5" r=".8"/><circle cx="40" cy="6.5" r=".8"/></g><rect x="27.5" y="14" width="2" height="22" rx="1" fill="#2a2648"/><circle cx="43" cy="34.5" r="1.4" fill="#f4f2fa"/></svg>',
};

function paintConsoles(root = document) {
  root.querySelectorAll('[data-console]').forEach((el) => { el.innerHTML = CONSOLES[el.dataset.console] || ''; });
}

function paintIcons(root = document) {
  root.querySelectorAll('i[data-icon]').forEach((el) => {
    if (el.firstChild) return;
    const name = el.dataset.icon;
    if (name.startsWith('s-') && typeof SOLAR !== 'undefined' && SOLAR[name.slice(2)]) {
      el.innerHTML = `<svg viewBox="0 0 24 24" aria-hidden="true">${SOLAR[name.slice(2)]}</svg>`;
      return;
    }
    const body = ICONS[name];
    if (!body) return;
    el.innerHTML = `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${body}</svg>`;
  });
}
