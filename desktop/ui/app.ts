// NetSurfer's own window: draws what the program tells it, and sends back what the user does.
import { $, el, icon, look, ns, siteIcon } from './common.ts';

type TabState = { id: number; title: string; icon: string; own: boolean; busy: boolean; group: number; sleeping: boolean; host: string; audible: boolean };
type GroupState = { id: number; name: string; colour: number; collapsed: boolean };
type State = { tabs: TabState[]; groups: GroupState[]; active: number; title: string; nav: { back: boolean; forward: boolean; busy: boolean }; address: string; url: string; security: string; seal: boolean; guard: { on: boolean; count: number; text: string } | null; starred: boolean; zoom: number; popup: boolean; status: string; screen: string; maximized: boolean; focused: boolean; systemFull: boolean;
  links: { name: string; url: string; tip: string; icon: string; host: string }[]; panels: { url: string; host: string; icon: string }[]; panel: { page: string; title: string }; mini: boolean; isPrivate: boolean; downloading: number; unprotected: boolean; engine: string; settings: any; look: any };
const PALETTE = ['#1a73e8', '#c83028', '#f2b400', '#188038', '#d01884', '#843cdc', '#007b83', '#6e747c'], NAMES = ['blue', 'red', 'yellow', 'green', 'pink', 'purple', 'cyan', 'grey'];

let s: State, T: Record<string, string> = {}, mac = false, editing = false, searchMode = false;
let items: { title: string; url: string; icon: string; kind: string }[] = [], selected = -1, typed = '', asked = 0;
const address = $<HTMLInputElement>('address'), mode = $<HTMLSelectElement>('mode'), findText = $<HTMLInputElement>('findtext');
const run = ns.run, t = (k: string) => T[k] ?? k;
const button = (name: string, label: string, what: string, more: Record<string, any> = {}) => el('button', { title: label, 'aria-label': label, 'data-run': what, class: 'tool', ...more }, icon(name));

// ---- Clicks on anything with data-run or data-menu ----

function menuAt(name: string, e: Element) { const r = e.getBoundingClientRect(); run('menu', { name, x: r.left, y: r.bottom }); }
document.addEventListener('click', (e) => {
  const b = (e.target as Element).closest<HTMLElement>('[data-run],[data-menu]'); if (!b || (b as HTMLButtonElement).disabled) return;
  if (b.dataset.menu) menuAt(b.dataset.menu, b); else run(b.dataset.run!, b.dataset.arg);
});
document.addEventListener('contextmenu', (e) => {
  if ((e.target as Element).closest('input')) return;
  e.preventDefault(); const at = (e.target as Element).closest<HTMLElement>('[data-context]');
  run('menu', { name: at?.dataset.context ?? 'bars', x: e.clientX, y: e.clientY });
});
document.addEventListener('auxclick', (e) => {
  if (e.button !== 1) return; const at = (e.target as Element).closest<HTMLElement>('[data-tab],[data-url]');
  if (at?.dataset.tab) run('close', Number(at.dataset.tab)); else if (at?.dataset.url) run('openNew', at.dataset.url);
});

// ---- Tabs ----

const shownTabs = new Map<number, HTMLElement>();
function drawTabs() {
  const side = s.settings.VerticalTabs, classic = s.look.classic, bar = side ? $('sidetabs') : classic ? $('retrotabs') : $('tabbar');
  for (const other of [$('sidetabs'), $('retrotabs'), $('tabbar')]) if (other !== bar) other.replaceChildren();
  const list: HTMLElement[] = [];
  if (!classic) { const m = el('button', { id: 'mainmenu', title: t('x.menu'), 'aria-label': t('x.menu'), 'data-menu': 'main' }, el('img', { src: 'asset/star_blue.png', alt: '', width: 20, height: 20 })); if (side) { $('tabbar').replaceChildren(m, el('span', { class: 'windowtitle' }, s.title)); } else list.push(m); }
  let last = 0;
  for (const x of s.tabs) {
    const g = s.groups.find((y) => y.id === x.group);
    if (g && g.id !== last) {
      const name = g.name || t('x.grp.' + NAMES[g.colour]);
      list.push(el('button', { class: 'group', style: `--group:${PALETTE[g.colour]};color:${g.colour === 2 ? '#202020' : '#fff'}`, 'data-context': `group:${g.id}`, 'data-group': g.id, title: `${name} (${t(g.collapsed ? 'x.grp.expand' : 'x.grp.collapse')})`, 'aria-expanded': String(!g.collapsed), onclick: () => run('group', g.id) }, g.collapsed ? `${name} (${s.tabs.filter((y) => y.group === g.id).length})` : name));
    }
    last = x.group; if (g?.collapsed) continue;
    list.push(tab(x, g));
  }
  list.push(el('button', { class: 'tool newtab', title: t('x.newTab'), 'aria-label': t('x.newTab'), 'data-run': 'newTab' }, icon('add')));
  bar.dataset.context = 'tabs';
  // While a tab is dragged its element has to stay.
  if (dragged) { pendingDraw = true; return; }
  bar.replaceChildren(...list);
  bar.querySelector('.tab.active')?.scrollIntoView({ block: 'nearest', inline: 'nearest' });
}
function tab(x: TabState, g?: GroupState) {
  const e = el('div', { class: `tab${x.id === s.active ? ' active' : ''}${x.sleeping ? ' sleeping' : ''}${g ? ' ingroup' : ''}`, role: 'tab', 'aria-selected': String(x.id === s.active), tabIndex: 0, title: x.title, draggable: true, 'data-tab': x.id, 'data-context': `tab:${x.id}`, style: g ? `--group:${PALETTE[g.colour]}` : '',
    onmousedown: (ev: MouseEvent) => { if (ev.button === 0 && !(ev.target as Element).closest('.x')) run('activate', x.id); }, onkeydown: (ev: KeyboardEvent) => { if (ev.key === 'Enter' || ev.key === ' ') run('activate', x.id); },
    ondragstart: (ev: DragEvent) => { dragged = x.id; ev.dataTransfer!.effectAllowed = 'move'; ev.dataTransfer!.setData('text/x-netsurfer-tab', String(x.id)); }, ondragend: () => { dragged = 0; mark(null); if (pendingDraw) { pendingDraw = false; drawTabs(); } } },
    x.busy ? el('span', { class: 'spin' }) : siteIcon(x.icon, x.own ? '' : x.host), x.audible && icon('sound'), el('span', { class: 'title' }, x.title), el('button', { class: 'x', title: t('x.closeTab'), 'aria-label': `${t('x.closeTab')}: ${x.title}`, onclick: () => run('close', x.id) }, icon('close')));
  shownTabs.set(x.id, e); return e;
}
let dragged = 0, pendingDraw = false, marked: Element | null = null;
function mark(e: Element | null, after = false) { marked?.classList.remove('before', 'after'); marked = e; e?.classList.add(after ? 'after' : 'before'); }
for (const bar of [$('tabbar'), $('retrotabs'), $('sidetabs')]) {
  const target = (e: DragEvent) => { const at = (e.target as Element).closest<HTMLElement>('[data-tab],[data-group]'); if (!at) return null; const r = at.getBoundingClientRect(); return { at, after: bar.id === 'sidetabs' ? e.clientY > r.top + r.height / 2 : e.clientX > r.left + r.width / 2 }; };
  bar.addEventListener('dragover', (e) => { if (!dragged) return; e.preventDefault(); const on = target(e); mark(on?.at ?? null, on?.after); });
  bar.addEventListener('drop', (e) => { if (!dragged) return; e.preventDefault(); const on = target(e), id = dragged; run('drop', { id, on: { tab: Number(on?.at.dataset.tab) || 0, group: Number(on?.at.dataset.group) || 0 }, after: on?.after ?? true }); });
  bar.addEventListener('wheel', (e) => { if (bar.id !== 'sidetabs' && !e.deltaX) bar.scrollLeft += e.deltaY; }, { passive: true });
}

// ---- Bars ----

function fixed() {
  $('wmin').title = t('x.d.minimize'); $('wmax').title = t('x.d.maximize'); $('wclose').title = $('panelclose').title = $('findclose').title = t('x.close');
  for (const [id, i] of [['wmin', 'min'], ['wclose', 'close'], ['panelclose', 'close'], ['findclose', 'close'], ['findback', 'up'], ['findnext', 'down']]) { $(id).replaceChildren(icon(i)); $(id).setAttribute('aria-label', $(id).title); }
  for (const [id, k] of [['findback', 'x.d.previous'], ['findnext', 'x.d.next']]) { $(id).title = t(k); $(id).setAttribute('aria-label', t(k)); }
  findText.placeholder = t('x.d.find'); findText.setAttribute('aria-label', t('x.d.find'));
  $('menubar').replaceChildren(...[['file', 'f0mnuFile0'], ['edit', 'f0mnuEdit0'], ['view', 'f0mnuView0'], ['go', 'f0mnuGoNet0'], ['bookmarks', 'f0mnuBmk0'], ['cyber', 'f0mnuCyber0'], ['help', 'f0mnuHelp0']].map(([m, k]) => el('button', { class: 'text', role: 'menuitem', 'data-menu': m }, t(k))));
  $('nav').replaceChildren(button('back', t('mstb2'), 'back', { id: 'back', 'data-context': 'back' }), button('forward', t('mstb4'), 'forward', { id: 'forward', 'data-context': 'forward' }), button('reload', t('mstb8'), 'reload', { id: 'reload', 'data-context': 'reload' }), button('home', t('mstb10'), 'home'));
  const r = (id: string, k: string, tip: string, what: string, menu = '') => [el('button', { id: 'r' + id, class: 'text', title: t(tip), 'data-run': what }, t(k)), ...(menu ? [el('button', { class: 'text arrow', 'aria-label': `${t(k)}...`, 'data-menu': menu }, '▾')] : [])];
  $('retronav').replaceChildren(...r('back', 'mstb1', 'mstb2', 'back', 'back'), ...r('forward', 'mstb3', 'mstb4', 'forward', 'forward'), ...r('stop', 'mstb5', 'mstb6', 'stop'), ...r('reload', 'mstb7', 'mstb8', 'reload', 'reload'), ...r('home', 'mstb9', 'mstb10', 'home'), ...r('search', 'mstb11', 'mstb12', 'searchPage', 'search'), el('i', { class: 'ridge' }),
    ...r('print', 'mstb13', 'mstb14', 'print'), ...r('full', 'mstb15', 'mstb16', 'fullScreen'), ...r('history', 'mstb17', 'mstb18', 'history'), el('button', { class: 'text', 'data-menu': 'translate', title: t('mstb20') }, `${t('mstb19')} ▾`), ...r('mini', 'mstb21', 'mstb22', 'mini'), ...r('info', 'mstb23', 'mstb24', 'info'));
  $('addresslabel').textContent = t('f0cboAddr_KeyPress1'); $('browse').textContent = t('f0initRebar1');
  mode.replaceChildren(...[['url', 'x.urlMode'], ['search', 'x.searchMode'], ['hide', 'x.hideMe']].map(([v, k]) => el('option', { value: v }, t(k)))); mode.title = t('x.modeTip');
  $('star').replaceChildren(icon('star')); $('star').title = t('f0mnuBmk1'); $('zoom').title = t('x.zoomReset'); $('unprotected').textContent = t('x.d.sandbox.note'); $('unprotected').title = t('x.d.sandbox.t');
  address.placeholder = t('x.addressTip'); address.setAttribute('aria-label', t('f0cboAddr_KeyPress1'));
}

function draw() {
  const set = s.settings, classic = Boolean(s.look.classic), normal = s.screen === 'normal', full = s.screen === 'full', show = (id: string, on: boolean) => { $(id).hidden = !on; };
  look(s.look); const c = document.body.classList;
  c.toggle('mac', mac); c.toggle('full', s.systemFull); c.toggle('private', s.isPrivate); c.toggle('blurred', !s.focused); c.toggle('side', set.VerticalTabs); c.toggle('square', s.maximized || !normal);
  show('winbuttons', !mac && normal); show('caption', classic && normal); show('tabbar', !classic && normal); show('retrotabs', classic && normal && !set.VerticalTabs); show('menubar', !mac && normal && (classic ? set.ShowMenuBar : set.ShowModernMenuBar));
  show('navrow', classic && (full || (normal && (set.ShowNavigation || set.ShowLogo)))); show('retronav', full || set.ShowNavigation); show('logo', set.ShowLogo); show('nav', !classic && (full || set.ShowNavigation));
  show('addressrow', full || (normal && (set.ShowLocation || (!classic && set.ShowNavigation)))); show('field', full || set.ShowLocation); show('links', normal && set.ShowLinks); show('status', normal && set.ShowStatusBar);
  show('rail', !classic && normal && set.ShowPanelBar); show('sidetabs', normal && set.VerticalTabs); show('tabsplit', normal && set.VerticalTabs); const panel = normal && Boolean(s.panel.page); show('panel', panel); show('panelsplit', panel);
  $('captionText').textContent = `NetSurfer: {${s.title}}`; $('wmax').replaceChildren(icon(s.maximized ? 'restore' : 'max'));
  drawTabs();
  for (const [id, on] of [['back', s.nav.back], ['forward', s.nav.forward], ['rback', s.nav.back], ['rforward', s.nav.forward], ['rstop', s.nav.busy]] as const) ($(id) as HTMLButtonElement).disabled = !on;
  const rl = $('reload'), what = s.nav.busy ? 'stop' : 'reload'; if (rl.dataset.run !== what || !rl.dataset.done) { rl.dataset.run = what; rl.dataset.done = '1'; rl.replaceChildren(icon(what)); rl.title = t(s.nav.busy ? 'mstb6' : 'mstb8'); rl.setAttribute('aria-label', rl.title); }
  $('rinfo').classList.toggle('on', s.panel.page === 'info'); $('rmini').classList.toggle('on', s.mini);
  if (!editing) address.value = s.address;
  $('site').replaceChildren(icon(s.security === 'secure' ? 'lock' : s.security === 'own' ? 'search' : 'open')); $('site').title = t(s.security === 'secure' ? 'x.secure' : s.security === 'own' ? 'x.builtIn' : 'x.notSecure'); $('site').setAttribute('aria-label', $('site').title);
  $('site').classList.toggle('warn', s.security === 'open' && s.url.startsWith('http:'));
  $('private').replaceChildren(...(s.isPrivate ? [icon('mask'), el('b', {}, t('x.d.private')), el('i', {}, t('x.private'))] : [])); $('star').classList.toggle('on', s.starred);
  const guard = $('guard'); guard.hidden = !s.guard; if (s.guard) { guard.classList.toggle('off', !s.guard.on); guard.replaceChildren(icon('guard'), ...(s.guard.on && s.guard.count ? [el('b', {}, s.guard.count > 99 ? '99+' : String(s.guard.count))] : [])); guard.title = s.guard.text; guard.setAttribute('aria-label', s.guard.text); }
  const cl = classic ? [el('span', { class: 'label' }, t('x.linksLabel'))] : [];
  $('links').dataset.context = 'links';
  $('links').replaceChildren(...cl, ...s.links.map((x, i) => el('button', { class: 'text link', title: `${x.tip || x.name}\n${x.url}`, 'data-run': 'open', 'data-arg': x.url, 'data-url': x.url, 'data-context': `link:${i}` }, classic ? el('img', { src: 'asset/retro_link.png', alt: '', width: 20, height: 18 }) : siteIcon(x.icon, x.host), x.name)));
  const rail = (name: string, label: string, what: string) => { const b = button(name, t(label), what); b.classList.toggle('on', s.panel.page === what || (what === 'online' && s.panel.page === 'web:https://bookmarks.netsurferbrowser.com/bookmarks') || (what === 'mini' && s.mini)); return b; };
  const sealButton = button('seal', 'CipherSeal', 'seal'); sealButton.classList.toggle('on', s.panel.page === 'seal');
  const down = rail('downloads', 'x.downloads', 'downloads'); if (s.downloading) down.append(el('b', { class: 'badge' }, String(s.downloading)));
  $('rail').replaceChildren(rail('bookmarks', 'f0mnuBmk0', 'bookmarks'), rail('cloud', 'x.online', 'online'), rail('history', 'mstb17', 'history'), rail('info', 'x.thisPage', 'info'), down, ...(s.seal ? [sealButton] : []), rail('mini', 'mstb21', 'mini'), el('hr'),
    ...s.panels.map((p) => el('button', { class: `tool${s.panel.page === 'web:' + p.url ? ' on' : ''}`, title: p.host, 'aria-label': p.host, 'data-run': 'webPanel', 'data-arg': p.url, 'data-context': `panel:${p.url}` }, siteIcon(p.icon, p.host))), rail('add', 'x.addPanel', 'addPanel'), el('span', { class: 'space' }), rail('themes', 'x.themes', 'themes'), rail('options', 'f0mnuEdit8', 'options'));
  if (!resizing) { $('panel').style.width = `${set.PanelWidth}px`; $('sidetabs').style.width = `${set.VerticalTabsWidth}px`; } $('sidetabs').classList.toggle('narrow', set.VerticalTabsWidth < 90);
  $('paneltitle').textContent = classic ? 'WebInfo' : s.panel.title;
  const now = s.tabs.find((x) => x.id === s.active); ($('statusicon') as HTMLImageElement).src = now?.icon || (classic ? 'asset/retro_state.png' : 'asset/ns.png');
  $('statustext').textContent = s.status; $('statustext').classList.toggle('popup', s.popup); $('zoom').textContent = `${s.zoom} %`; show('unprotected', s.unprotected); document.documentElement.classList.toggle('busy', s.nav.busy);
  places();
}

// ---- The places for the pages, which the program lays over this window ----

let sent = '';
function places() {
  const at = (id: string) => { const r = $(id).getBoundingClientRect(); return r.width > 0 && r.height > 0 ? { x: r.left, y: r.top, width: r.width, height: r.height } : null; };
  const p = { page: at('page'), panel: $('panel').hidden ? null : at('panelpage') }, key = JSON.stringify(p); if (key !== sent) { sent = key; run('places', p); }
}
new ResizeObserver(places).observe($('page')); new ResizeObserver(places).observe($('panelpage')); addEventListener('resize', places);

let resizing = false;
for (const [split, box, name] of [['panelsplit', 'panel', 'panel'], ['tabsplit', 'sidetabs', 'tabs']] as const) $(split).addEventListener('pointerdown', (e) => {
  const from = e.clientX, was = $(box).offsetWidth, way = document.documentElement.classList.contains('classic') && box === 'panel' ? -1 : 1; resizing = true; $(split).setPointerCapture(e.pointerId);
  const move = (m: PointerEvent) => { $(box).style.width = `${Math.min(innerWidth - 220, Math.max(box === 'panel' ? 200 : 44, was + (m.clientX - from) * way))}px`; };
  $(split).addEventListener('pointermove', move);
  $(split).addEventListener('pointerup', () => { $(split).removeEventListener('pointermove', move); resizing = false; run('sizes', { [name]: $(box).offsetWidth }); }, { once: true });
});

// ---- Address ----

function popup() {
  if (!items.length || document.activeElement !== address) { run('popup', null); address.setAttribute('aria-expanded', 'false'); return; }
  const r = $('field').getBoundingClientRect(); address.setAttribute('aria-expanded', 'true'); run('popup', { x: r.left, y: r.bottom + 3, width: r.width, items, selected });
}
function done() { editing = false; items = []; selected = -1; popup(); address.value = s.address; }
function go(text: string, newTab = false) {
  editing = false; items = []; selected = -1; popup(); address.blur(); if (s.active) address.value = text;
  if (mode.value === 'hide') { mode.value = 'url'; run('newPrivate'); return; }
  run('go', { text, searchMode, newTab });
}
let fresh = false; // The first click selects all, and the mouse going up must not undo that.
address.addEventListener('focus', () => { if (!editing) address.select(); });
address.addEventListener('pointerdown', () => { fresh = document.activeElement !== address; });
address.addEventListener('click', () => { if (fresh && !editing && address.selectionStart === address.selectionEnd) address.select(); fresh = false; });
address.addEventListener('blur', () => setTimeout(() => { if (document.activeElement !== address) { items = []; popup(); if (editing && !address.value) done(); } }, 180));
address.addEventListener('input', async (e) => {
  editing = true; typed = address.value; selected = -1; const n = ++asked, list = await ns.ask('suggest', typed); if (n !== asked) return; items = list ?? []; popup();
  // Completes the name of a site that was visited before.
  const first = items[0]; if ((e as InputEvent).inputType?.startsWith('insert') && first && !searchMode) { const name = first.url.replace(/^https?:\/\/(www\.)?/, '').replace(/\/.*$/, '/'); if (typed.length > 1 && name.startsWith(typed.toLowerCase()) && address.value === typed) { address.value = typed + name.slice(typed.length).replace(/\/$/, ''); address.setSelectionRange(typed.length, address.value.length); } }
});
address.addEventListener('keydown', (e) => {
  if (e.key === 'Enter') { e.preventDefault(); let v = selected >= 0 ? items[selected].url : address.value; if (e.ctrlKey && /^[\w-]+$/.test(v)) v = `www.${v}.com`; go(v, e.altKey); }
  else if (e.key === 'Escape') { if (items.length) { items = []; popup(); } else { done(); address.select(); } }
  else if ((e.key === 'ArrowDown' || e.key === 'ArrowUp') && items.length) { e.preventDefault(); selected = ((selected + 1 + (e.key === 'ArrowDown' ? 1 : items.length)) % (items.length + 1)) - 1; address.value = selected < 0 ? typed : items[selected].url; popup(); }
  else if (e.key === 'Backspace' && !address.value && searchMode) setSearch(false);
});
$('statustext').addEventListener('click', () => { if (s.popup) run('openPopup'); });
$('gonet').addEventListener('click', () => go(address.value));
function setSearch(on: boolean) { searchMode = on; mode.value = on ? 'search' : 'url'; address.placeholder = on ? `${t('x.searchMode')}: ${s.engine}` : t('x.addressTip'); editing = true; address.value = ''; address.focus(); }
mode.addEventListener('change', () => { if (mode.value === 'hide') { mode.value = 'url'; run('newPrivate'); } else setSearch(mode.value === 'search'); });

// ---- Find ----

function closeFind() { $('find').hidden = true; findText.value = ''; $('found').textContent = ''; run('findStop'); }
findText.addEventListener('input', () => { $('found').textContent = ''; run('findText', { text: findText.value }); });
findText.addEventListener('keydown', (e) => { if (e.key === 'Enter') run('findText', { text: findText.value, back: e.shiftKey }); else if (e.key === 'Escape') closeFind(); });
$('findback').addEventListener('click', () => run('findText', { text: findText.value, back: true })); $('findnext').addEventListener('click', () => run('findText', { text: findText.value })); $('findclose').addEventListener('click', closeFind);

$('caption').addEventListener('dblclick', () => run('maximize')); $('logo').addEventListener('click', () => run('open', 'https://netsurferbrowser.com/'));

let language = '';
async function texts() { const a = await ns.ask('start'); T = a.text; mac = a.mac; language = a.language; document.documentElement.lang = language; fixed(); }
let first: Promise<void> | null = null;
ns.on(async (name, data) => {
  first ??= texts(); await first;
  switch (name) {
    case 'state': s = data; draw(); break;
    case 'texts': await texts(); if (s) draw(); break;
    case 'focusAddress': editing = false; if (s) address.value = s.address; address.focus(); address.select(); break;
    case 'pageFocus': if (editing) done(); address.blur(); break;
    case 'searchMode': setSearch(true); break;
    case 'picked': if (items[data]) go(items[data].url); break;
    case 'find': $('find').hidden = false; findText.focus(); findText.select(); break;
    case 'found': $('found').textContent = `${data.now} / ${data.all}`; break;
  }
});
