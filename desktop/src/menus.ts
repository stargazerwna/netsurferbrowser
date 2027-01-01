// The menus of NetSurfer, with the names and the order of NetSurfer III. They are menus of the system, so they open over the page.
import { app, clipboard, Menu, nativeImage, type MenuItemConstructorOptions as Item, type WebContents } from 'electron';
import { ENGINES, isInternal, isSafeToStore, isWeb, originOf, searchUrl, toDisplay } from './core/address.ts';
import { isFolder, isSeparator } from './core/files.ts';
import { hasSeal } from './seal.ts';
import { AUTOMATIC, BUILT_IN } from './core/theme.ts';
import { acceleratorOf } from './keys.ts';
import type { Tab } from './tab.ts';
import type { NsWindow, TabGroup } from './window.ts';

const mac = process.platform === 'darwin';
const LANGUAGES = [['el', 27, 21], ['fr', 29, 22], ['de', 30, 23], ['it', 31, 24], ['es', 32, 25], ['pt', 33, 26]] as const;
export const PALETTE = ['#1a73e8', '#c83028', '#f2b400', '#188038', '#d01884', '#843cdc', '#007b83', '#6e747c'];
const NAMES = ['blue', 'red', 'yellow', 'green', 'pink', 'purple', 'cyan', 'grey'];
const sep: Item = { type: 'separator' };
const short = (s: string, n = 60) => { s = s.replace(/\s+/g, ' '); return (s.length > n ? s.slice(0, n - 1) + '…' : s).replace(/&/g, '&&'); };

export class Menus {
  private readonly w: NsWindow;
  private shown = '';
  constructor(w: NsWindow) { this.w = w; }
  private get l() { return this.w.store.lang; }
  private t = (key: string, ...v: string[]) => (mac ? this.l.plain(key, ...v) : this.l.get(key, ...v));
  /** An item that runs a command. Its key is only shown, because the window reads the keys itself. */
  private c = (key: string, command: string, more: Item = {}, arg?: unknown): Item => ({ label: this.t(key), accelerator: arg === undefined ? acceleratorOf(command) : undefined, registerAccelerator: false, click: () => void this.w.run(command, arg), ...more });

  popup(name: string, x?: number, y?: number) {
    const items = this.items(name); if (!items?.length) return;
    Menu.buildFromTemplate(items).popup({ window: this.w.bw, ...(x !== undefined && y !== undefined ? { x: Math.round(x), y: Math.round(y) } : {}) });
  }

  /** On a Mac the menus are at the top of the screen and belong to the window in front. */
  refresh() {
    if (!mac || !this.w.bw.isFocused()) return;
    const m = this.all(), key = JSON.stringify(m, (k, v) => (k === 'click' ? undefined : v)); if (key === this.shown && Menu.getApplicationMenu()) return;
    this.shown = key;
    Menu.setApplicationMenu(Menu.buildFromTemplate([{ label: app.name, submenu: [this.c('f0mnuHelp8', 'open', {}, 'netsurfer:about'), this.c('f0mnuCyber1', 'update'), sep, this.c('x.d.settings', 'options'), sep, { role: 'services' }, sep, { role: 'hide' }, { role: 'hideOthers' }, { role: 'unhide' }, sep, { role: 'quit' }] }, ...m]));
  }

  all(): Item[] {
    return [['f0mnuFile0', this.file()], ['f0mnuEdit0', this.edit()], ['f0mnuView0', this.view()], ['f0mnuGoNet0', this.go()], ['f0mnuBmk0', this.bookmarks()], ['f0mnuCyber0', this.windows()], ['f0mnuHelp0', this.help()]].map(([k, submenu]) => ({ label: this.t(k as string), submenu: submenu as Item[] }));
  }

  items(name: string): Item[] | null {
    const { w } = this, [kind, id] = name.split(':', 2), rest = name.slice(kind.length + 1);
    switch (kind) {
      case 'main': return this.all();
      case 'file': return this.file(); case 'edit': return this.edit(); case 'view': return this.view(); case 'go': return this.go(); case 'bookmarks': return this.bookmarks(); case 'cyber': return this.windows(); case 'help': return this.help();
      case 'bars': return this.bars();
      case 'tabs': return [this.c('x.newTab', 'newTab'), this.reopen(), sep, ...this.bars()];
      case 'tab': { const t = w.tabs.find((x) => x.id === Number(id)); return t ? this.tab(t) : null; }
      case 'group': { const g = w.groups.find((x) => x.id === Number(id)); return g ? this.group(g) : null; }
      case 'link': { const x = w.store.links[Number(id)]; return x ? [...this.address(x.url), sep, { label: this.t('x.delete'), click: () => w.store.setLinks(w.store.links.filter((y) => y !== x)) }, sep, this.c('f0mnuView13', 'editLinks')] : null; }
      case 'links': return [this.c('f0mnuBmk3', 'addLink'), sep, ...this.bars()];
      case 'panel': return [this.c('x.openNewTab', 'openNew', {}, rest), sep, this.c('x.delete', 'removePanel', {}, rest)];
      case 'back': case 'forward': return this.travel(kind === 'back');
      case 'reload': return [this.c('f0loadTBMenus3', 'reload'), this.c('f0loadTBMenus1', 'reloadHard')];
      case 'search': return ENGINES.map((e) => ({ label: e.name, click: () => w.navigate(e.home) }));
      case 'guard': {
        const g = w.guard(), o = originOf(w.active?.url ?? ''); if (!g || !o) return null;
        return [{ label: g.text, enabled: false }, sep, { label: this.t('x.d.guard.site', new URL(o).host), type: 'checkbox', checked: g.on, enabled: w.store.settings.BlockAds, click: () => w.command({ command: 'site.set', target: `Protection|${g.on ? 'block' : 'allow'}|${o}` }, 'user') }, sep, this.c('f0mnuView37', 'info'), this.c('f0mnuEdit8', 'options')];
      }
      case 'translate': return this.translate();
      case 'star': { const u = w.active?.url; return [this.c('x.starShow', 'bookmarks'), this.c('f0mnuBmk2', 'editBookmarks'), sep, this.c('x.starRemove', 'removeBookmark', {}, u)]; }
      default: return null;
    }
  }

  private reopen = () => this.c('x.reopenTab', 'reopen', { enabled: this.w.closed.length > 0 });
  private file = (): Item[] => [this.c('x.newTab', 'newTab'), this.c('f0mnuFile1', 'newWindow'), this.c('x.newPrivate', 'newPrivate'), this.c('f0mnuFile2', 'openLocation'), this.c('x.browse', 'openFile'), this.c('x.save', 'save'), sep, this.c('f0mnuFile7', 'print'), sep,
    this.reopen(), this.c('x.closeTab', 'closeTab'), this.c('f0mnuFile11', 'closeWindow')];
  private edit = (): Item[] => mac
    ? [{ role: 'undo' }, { role: 'redo' }, sep, { role: 'cut' }, { role: 'copy' }, { role: 'paste' }, { role: 'delete' }, { role: 'selectAll' }, sep, this.c('f0mnuEdit6', 'find'), this.c('f0mnuEdit7', 'findNext')]
    : [this.c('f0mnuEdit1', 'cut', { accelerator: 'Ctrl+X' }), this.c('f0mnuEdit2', 'copy', { accelerator: 'Ctrl+C' }), this.c('f0mnuEdit3', 'paste', { accelerator: 'Ctrl+V' }), this.c('f0mnuEdit4', 'delete'), this.c('f0mnuEdit5', 'selectAll', { accelerator: 'Ctrl+A' }), sep, this.c('f0mnuEdit6', 'find'), this.c('f0mnuEdit7', 'findNext'), sep, this.c('f0mnuEdit8', 'options')];
  private view(): Item[] {
    const z = Math.round((this.w.active?.wc?.getZoomFactor() ?? 1) * 100) / 100;
    return [this.c('f0mnuView1', 'fullScreen'), this.c('f0mnuView2', 'theater'), { label: this.t('f0mnuView3'), submenu: this.bars() }, { label: this.t('x.themes'), submenu: this.themes() }, sep,
      { label: this.t('f0mnuView14'), submenu: [this.c('f0mnuView15', 'bookmarks'), this.c('f0mnuView16', 'history'), this.c('f0mnuView17', 'help'), this.c('f0mnuView18', 'compare')] }, { label: this.t('f0mnuView19'), submenu: this.translate() }, sep,
      this.c('f0mnuView34', 'history'), this.c('x.downloads', 'downloads'), this.c('f0mnuView36', 'source'), this.c('f0mnuView37', 'info'), this.c('x.devTools', 'devTools'), sep,
      { label: this.t('f0mnuView38'), submenu: [...[1.5, 1.25, 1, 0.9, 0.75].map((f, i) => this.c(`f0mnuView${40 + i}`, 'zoomTo', { type: 'checkbox', checked: Math.abs(z - f) < 0.01 }, f)), sep, this.c('x.zoomIn', 'zoomIn'), this.c('x.zoomOut', 'zoomOut')] }];
  }
  private bars(): Item[] {
    const s = this.w.store.settings, classic = this.w.store.theme.Classic, bar = (n: string, name: keyof typeof s): Item => this.c(n, 'bar', { type: 'checkbox', checked: s[name] === true }, name);
    return [...(mac ? [] : [bar('f0mnuView4', classic ? 'ShowMenuBar' : 'ShowModernMenuBar')]), bar('f0mnuView5', 'ShowNavigation'), ...(classic ? [bar('f0mnuView6', 'ShowLogo')] : []), bar('f0mnuView7', 'ShowLocation'), bar('f0mnuView8', 'ShowLinks'), bar('f0mnuView9', 'ShowStatusBar'), bar('x.vertical', 'VerticalTabs'),
      classic ? this.c('f0mnuView10', 'info') : bar('x.panelBar', 'ShowPanelBar'), this.c('f0mnuView11', 'mini'), sep, this.c('f0mnuView13', 'editLinks'), this.c('x.themesEdit', 'themes')];
  }
  private themes(): Item[] {
    const s = this.w.store.settings, one = (name: string, label: string): Item => ({ label, type: 'checkbox', checked: s.Theme === name, click: () => void this.w.run('theme', name) });
    return [one(AUTOMATIC, this.t('x.theme.auto')), ...[...new Set([...s.OwnThemes, ...BUILT_IN].map((t) => t.Name))].map((n) => one(n, short(n))), sep, this.c('x.themesEdit', 'themes')];
  }
  private translate(): Item[] {
    const go = (label: string, from: string, to: string): Item => ({ label: this.t(label), click: () => void this.w.run('translate', { from, to }) });
    return [go('x.translateAuto', 'auto', this.l.code), { label: this.t('f0mnuView20'), submenu: LANGUAGES.map(([code, , to]) => go(`f0mnuView${to}`, 'en', code)) }, ...LANGUAGES.map(([code, from]): Item => ({ label: this.t(`f0mnuView${from}`), submenu: [go('f0mnuView28', code, 'en')] }))];
  }
  private go(): Item[] {
    const { w } = this, h = w.active?.wc?.navigationHistory;
    return [this.c('f0mnuGoNet1', 'back', { enabled: h?.canGoBack() ?? false }), this.c('f0mnuGoNet2', 'forward', { enabled: h?.canGoForward() ?? false }), this.c('f0mnuGoNet3', 'stop', { enabled: w.active?.busy ?? false }), this.c('f0mnuGoNet4', 'home'),
      ...(w.isPrivate ? [] : [sep, ...w.store.history.newest.slice(0, 10).map((e) => this.site(e.Title, e.Url))])];
  }
  private travel(back: boolean): Item[] {
    const h = this.w.active?.wc?.navigationHistory; if (!h) return [];
    const now = h.getActiveIndex(), all = h.getAllEntries().map((e, i) => ({ ...e, i }));
    return (back ? all.slice(0, now).reverse() : all.slice(now + 1)).slice(0, 15).map((e) => this.site(e.title || toDisplay(e.url), e.url, () => void this.w.run('goTo', e.i)));
  }
  private image(data: string) { if (!data.startsWith('data:image/')) return undefined; const i = nativeImage.createFromDataURL(data); return i.isEmpty() ? undefined : i.resize({ width: 16, height: 16 }); }
  private site = (title: string, url: string, click = () => this.w.navigate(url)): Item => ({ label: short(title || url), toolTip: url, icon: this.image(this.w.store.iconFor(url)), click });
  private bookmarks(): Item[] {
    const { store } = this.w, root: Item[] = [this.c('f0mnuBmk1', 'addBookmark'), this.c('f0mnuBmk2', 'editBookmarks'), this.c('f0mnuBmk3', 'addLink'), sep, this.c('x.online', 'online'), sep], into: Item[][] = [[], root];
    for (const b of store.bookmarks) {
      const at = into[b.level] ?? root;
      if (isSeparator(b)) at.push(sep); else if (isFolder(b)) { const sub: Item[] = []; at.push({ label: short(b.title || '-'), submenu: sub }); into[b.level + 1] = sub; } else at.push(this.site(b.title, b.url));
    }
    if (!store.bookmarks.length) root.push({ label: this.t('x.empty'), enabled: false });
    return root;
  }
  private windows(): Item[] {
    return [...[...this.w.program.windows].map((x): Item => ({ label: short(x.bw.getTitle(), 70), type: 'checkbox', checked: x === this.w, click: () => { if (x.bw.isMinimized()) x.bw.restore(); x.bw.focus(); } })), sep, this.c('x.mail', 'mail'), ...(hasSeal ? [{ label: 'CipherSeal', click: () => void this.w.run('seal') }] : []), sep, this.c('f0mnuCyber1', 'update'), sep, this.c('f0mnuCyber4', 'minimizeAll'), this.c('f0mnuCyber5', 'exitAll')];
  }
  private help = (): Item[] => [this.c('f0mnuHelp1', 'open', { accelerator: 'F1' }, 'netsurfer:help'), this.c('f0mnuHelp2', 'open', {}, 'netsurfer:releases'), this.c('f0mnuHelp3', 'website'), this.c('x.support', 'support'), sep, this.c('f0mnuHelp8', 'open', {}, 'netsurfer:about')];
  private address = (url: string): Item[] => [this.c('x.open', 'open', {}, url), this.c('x.openNewTab', 'openNew', {}, url), { label: this.t('x.copyAddress'), click: () => clipboard.writeText(url) }];

  private tab(t: Tab): Item[] {
    const { w } = this, here = t === w.active, others = w.groups.filter((g) => g !== t.group), on = (f: () => void) => () => { if (w.tabs.includes(t)) f(); };
    return [this.c('x.newTab', 'newTab'), { label: this.t('mstb7'), click: on(() => t.reload()) }, { label: this.t('x.duplicateTab'), click: on(() => w.openTab(t.url, true, t)) }, { label: this.t('x.copyAddress'), click: () => clipboard.writeText(toDisplay(t.url)) }, sep,
      { label: this.t('x.grp.add'), submenu: [{ label: this.t('x.grp.new'), click: async () => { const n = await w.askGroupName(''); if (n !== null && w.tabs.includes(t)) w.newGroup(t, n); } }, ...(others.length ? [sep] : []), ...others.map((g): Item => ({ label: short(w.groupName(g), 40), icon: dot(g.colour), click: on(() => w.setGroup(t, g)) }))] },
      ...(t.group ? [{ label: this.t('x.grp.leave'), click: on(() => w.setGroup(t, null)) }] : []), sep,
      { label: this.t('f0mnuBmk1'), enabled: isSafeToStore(t.url), click: on(() => { w.activate(t); void w.run('addBookmark'); }) }, { label: this.t('f0mnuBmk3'), enabled: isSafeToStore(t.url), click: on(() => { w.activate(t); void w.run('addLink'); }) }, sep,
      { label: this.t('x.closeTab'), accelerator: here ? acceleratorOf('closeTab') : undefined, registerAccelerator: false, click: on(() => w.closeTab(t)) }, { label: this.t('x.closeOthers'), enabled: w.tabs.length > 1, click: on(() => { w.activate(t); for (const x of w.tabs.filter((y) => y !== t)) w.closeTab(x); }) }, this.reopen(), sep,
      this.c('x.vertical', 'bar', { type: 'checkbox', checked: w.store.settings.VerticalTabs }, 'VerticalTabs')];
  }
  private group(g: TabGroup): Item[] {
    const { w } = this, on = (f: () => void) => () => { if (w.groups.includes(g)) f(); };
    return [{ label: this.t(g.collapsed ? 'x.grp.expand' : 'x.grp.collapse'), click: on(() => w.toggleGroup(g)) }, { label: this.t('x.grp.newTab'), click: on(() => { w.newTab(); w.setGroup(w.active!, g); }) }, sep,
      { label: this.t('x.grp.rename'), click: async () => { const n = await w.askGroupName(g.name); if (n !== null) { g.name = n; w.touch(); } } },
      { label: this.t('x.grp.colour'), submenu: NAMES.map((n, i): Item => ({ label: this.t('x.grp.' + n), icon: dot(i), type: 'checkbox', checked: g.colour === i, click: on(() => { g.colour = i; w.touch(); }) })) }, sep,
      { label: this.t('x.grp.ungroup'), click: on(() => { for (const t of w.tabs) if (t.group === g) t.group = null; w.touch(); }) }, { label: this.t('x.grp.close'), click: on(() => w.closeGroup(g)) }];
  }

  /** The right-click menu of a page. */
  page(wc: WebContents, p: Electron.ContextMenuParams, tab: Tab | null): Menu {
    const { w } = this, m: Item[] = [], link = isWeb(p.linkURL) || isInternal(p.linkURL), add = (label: string, click: () => void, more: Item = {}) => m.push({ label, click, ...more }), rule = () => { if (m.length && m[m.length - 1].type !== 'separator') m.push(sep); };
    if (p.linkURL && link) { add(this.t('x.openNewTab'), () => w.openTab(p.linkURL, false, tab)); if (isWeb(p.linkURL)) add(this.t('x.d.openPrivate'), () => w.program.newWindow(true, p.linkURL)); }
    if (p.linkURL) { add(this.t('x.d.copyLink'), () => clipboard.writeText(w.store.direct(p.linkURL).replace(/^mailto:/, ''))); rule(); }
    if (p.mediaType === 'image' && p.hasImageContents) { if (isWeb(p.srcURL)) add(this.t('x.d.openImage'), () => w.openTab(p.srcURL, true, tab)); add(this.t('x.d.saveImage'), () => wc.downloadURL(p.srcURL)); add(this.t('x.d.copyImage'), () => wc.copyImageAt(p.x, p.y)); rule(); }
    if (p.misspelledWord) { for (const s of p.dictionarySuggestions.slice(0, 5)) add(s, () => wc.replaceMisspelling(s)); rule(); }
    if (p.isEditable) add(this.t('f0mnuEdit1'), () => wc.cut(), { enabled: p.editFlags.canCut });
    if (p.isEditable || p.selectionText) add(this.t('f0mnuEdit2'), () => wc.copy(), { enabled: p.editFlags.canCopy });
    if (p.isEditable) { add(this.t('f0mnuEdit3'), () => wc.paste(), { enabled: p.editFlags.canPaste }); add(this.t('f0mnuEdit5'), () => wc.selectAll()); }
    const text = p.selectionText.trim(); if (text && !p.isEditable) add(this.t('x.d.searchFor', short(text, 30)), () => w.openTab(searchUrl(w.store.settings.SearchEngine, text.slice(0, 1000)), true, tab));
    if (!m.length && tab) {
      m.push(this.c('f0mnuGoNet1', 'back', { enabled: wc.navigationHistory.canGoBack() }), this.c('f0mnuGoNet2', 'forward', { enabled: wc.navigationHistory.canGoForward() }), this.c('mstb7', 'reload'), sep, this.c('f0mnuBmk1', 'addBookmark'), this.c('x.save', 'save'), this.c('f0mnuFile7', 'print'), sep, this.c('f0mnuView36', 'source'), this.c('f0mnuView37', 'info'));
    }
    if (!m.length) add(this.t('mstb7'), () => wc.reload());
    rule(); add(this.t('x.d.inspect'), () => wc.inspectElement(p.x, p.y));
    return Menu.buildFromTemplate(m);
  }
}

const dots = new Map<number, Electron.NativeImage>();
function dot(colour: number) {
  if (!dots.has(colour)) {
    const n = 16, c = PALETTE[colour], px = Buffer.alloc(n * n * 4), [r, g, b] = [1, 3, 5].map((i) => parseInt(c.slice(i, i + 2), 16));
    for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) { const a = Math.max(0, Math.min(1, 6.5 - Math.hypot(x - 7.5, y - 7.5))); px.set([b * a, g * a, r * a, 255 * a], (y * n + x) * 4); }
    dots.set(colour, nativeImage.createFromBitmap(px, { width: n, height: n }));
  }
  return dots.get(colour);
}
