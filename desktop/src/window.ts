// One browser window: tabs and groups, the side panel, and the commands of menus, keys and buttons. The window itself is drawn by ui/index.html.
import { app, BrowserWindow, dialog, screen, WebContentsView, type Rectangle } from 'electron';
import { readFileSync } from 'node:fs';
import { basename, join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { ENGINES, INTERNAL, type Nic, type NicSource, START, isInternal, isSafeToStore, isWeb, nicAllowed, originOf, parseNic, resolve, searchUrl, toDisplay, translateUrl } from './core/address.ts';
import { type Bookmark, FOLDER, SEPARATOR, type Link, bookmark, decodeText, normalize, parseBookmarkHtml, parseBookmarks, parseLegacyHistory, parseLinks, writeBookmarkHtml, writeBookmarks, writeLinks, writeSafe } from './core/files.ts';
import { type PageInfo, SITE_NAMES, type SiteName, SUPPORT } from './core/pages.ts';
import { GROUP_COLOURS, type Session, type Settings, fixSession } from './core/settings.ts';
import { AUTOMATIC, BUILT_IN, type Theme, fixTheme, isDark, readTheme, windowVars, writeTheme } from './core/theme.ts';
import { ask, guard, showDialog, themeFor } from './dialogs.ts';
import { commandFor } from './keys.ts';
import { Menus } from './menus.ts';
import { DOWNLOAD_PAGE, HERE, type Host, type Store } from './store.ts';
import { hasSeal, sealView } from './seal.ts';
import { Tab } from './tab.ts';

export type TabGroup = { id: number; name: string; colour: number; collapsed: boolean };
export type Program = { store: Store; windows: Set<NsWindow>; unprotected: boolean; newWindow(isPrivate: boolean, url?: string | null): NsWindow; exitAll(): void; makeDefault(): Promise<boolean>; isDefault(): boolean };
type Screen = 'normal' | 'full' | 'theater';
const ONLINE = 'https://bookmarks.netsurferbrowser.com/bookmarks', mac = process.platform === 'darwin';
let nextGroup = 1;

export class NsWindow implements Host {
  readonly program: Program; readonly store: Store; readonly isPrivate: boolean; readonly bw: BrowserWindow;
  readonly tabs: Tab[] = []; active: Tab | null = null;
  readonly closed: { url: string; title: string }[] = [];
  readonly menus: Menus;
  private rects: Record<string, Rectangle | null> = {};
  private screen: Screen = 'normal'; private pageFull = false; private wasFull = false;
  private panel: { page: string; title: string; view: WebContentsView | null } = { page: '', title: '', view: null };
  private popup: WebContentsView; private popupReady = false;
  private mini: BrowserWindow | null = null;
  private queued = false; private noteText = ''; private blockedPopup = ''; private noteTimer: NodeJS.Timeout | undefined;
  private finding = ''; private closing = false;
  private ready = false;

  constructor(program: Program, isPrivate: boolean) {
    this.program = program; this.store = program.store; this.isPrivate = isPrivate;
    const s = this.store.settings, v = windowVars(this.store.theme), at = isPrivate ? null : place(s.Window, [...program.windows].filter((w) => !w.isPrivate).length);
    this.bw = new BrowserWindow({
      width: 1200, height: 800, ...at, minWidth: 420, minHeight: 320, show: false, title: 'NetSurfer Browser', backgroundColor: v.back,
      ...(mac ? { titleBarStyle: 'hidden' as const, trafficLightPosition: { x: 13, y: 13 } } : { frame: false, icon: join(HERE, 'ui/asset/icon.png') }),
      webPreferences: { preload: join(HERE, 'preload.cjs'), partition: 'ui', sandbox: true, contextIsolation: true, nodeIntegration: false, spellcheck: false },
    });
    const ui = this.bw.webContents; guard(ui);
    ui.on('before-input-event', (e, i) => this.key(e, i));
    this.popup = new WebContentsView({ webPreferences: { preload: join(HERE, 'preload.cjs'), partition: 'ui', sandbox: true, contextIsolation: true, nodeIntegration: false } });
    guard(this.popup.webContents); this.popup.setBackgroundColor('#00000000'); this.popup.setVisible(false);
    this.bw.contentView.addChildView(this.popup);
    void this.popup.webContents.loadURL('nsui://app/popup.html').then(() => { this.popupReady = true; });
    this.menus = new Menus(this);
    if (!isPrivate && s.Maximized) this.bw.maximize();
    this.bw.once('ready-to-show', () => { this.ready = true; this.bw.show(); this.active?.wc && !this.isStart(this.active) ? this.active.wc.focus() : this.focusAddress(); });
    for (const e of ['maximize', 'unmaximize', 'focus', 'blur', 'enter-full-screen'] as const) this.bw.on(e as 'focus', () => this.touch());
    this.bw.on('leave-full-screen', () => { if (this.pageFull) this.active?.wc?.executeJavaScript('document.exitFullscreen()').catch(() => {}); if (!this.pageFull) this.screen = 'normal'; this.touch(); });
    this.bw.on('resize', () => this.arrange());
    this.bw.on('page-title-updated', (e) => e.preventDefault());
    this.bw.on('close', () => { this.closing = true; if (!isPrivate) this.remember(); });
    this.bw.on('closed', () => {
      program.windows.delete(this);
      // A closed window does not end the pages in it by itself.
      for (const v of [...this.tabs.map((t) => t.view), this.panel.view, this.popup]) if (v && !v.webContents.isDestroyed()) v.webContents.close();
      if (isPrivate && ![...program.windows].some((w) => w.isPrivate)) this.store.endPrivate();
    });
    program.windows.add(this);
    ui.on('did-finish-load', () => this.touch());
    void this.bw.loadURL('nsui://app/index.html');
  }

  // ---- What the window shows ----

  tell(name: string, data: unknown) { if (!this.bw.isDestroyed()) this.bw.webContents.send('event', name, data); }
  /** Something the window shows has changed. Many changes at once are sent once. */
  touch() { if (this.queued) return; this.queued = true; setImmediate(() => { this.queued = false; if (!this.bw.isDestroyed()) { this.send(); this.menus.refresh(); } }); }
  private send() {
    const { store, active } = this, s = store.settings, l = store.lang, wc = active?.wc, dark = store.theme;
    const title = active?.title ?? 'NetSurfer';
    this.bw.setTitle(`${this.isPrivate ? `[${l.plain('x.private')}] ` : ''}${title} - NetSurfer Browser`);
    if (!mac) this.bw.setBackgroundColor(windowVars(dark).back);
    this.tell('state', {
      tabs: this.tabs.map((t) => ({ id: t.id, title: t.title, icon: t.icon, own: isInternal(t.url), busy: t.busy, group: t.group?.id ?? 0, sleeping: t.sleeping, host: hostOf(t.url), audible: t.wc?.isCurrentlyAudible() ?? false })),
      groups: this.groups.map((g) => ({ ...g })), active: active?.id ?? 0, title,
      nav: { back: wc?.navigationHistory.canGoBack() ?? false, forward: wc?.navigationHistory.canGoForward() ?? false, busy: active?.busy ?? false },
      guard: this.guard(),
      address: active && !this.isStart(active) ? toDisplay(active.url) : '', url: active?.url ?? '',
      security: !active || isInternal(active.url) ? 'own' : active.secure ? 'secure' : 'open', starred: Boolean(active && store.bookmarks.some((b) => b.url === active.url)),
      zoom: wc ? Math.round(wc.getZoomFactor() * 100) : 100, popup: Boolean(this.blockedPopup), status: this.noteText || active?.status || (active?.busy ? `${l.plain('f0busy')} ${hostOf(active.url)}...` : active?.secure ? l.plain('x.secure') : 'NetSurfer Browser'),
      screen: this.pageFull ? 'page' : this.screen, maximized: this.bw.isMaximized(), focused: this.bw.isFocused(), systemFull: this.bw.isFullScreen(),
      links: store.links.map((x) => ({ ...x, icon: store.iconFor(x.url), host: hostOf(x.url) })), panels: s.WebPanels.map((u) => ({ url: u, host: hostOf(u), icon: store.iconFor(u) })),
      panel: { page: this.panel.page, title: this.panel.title }, mini: Boolean(this.mini), seal: hasSeal, isPrivate: this.isPrivate, downloading: store.downloading, unprotected: this.program.unprotected, engine: s.SearchEngine,
      settings: pick(s, ['VerticalTabs', 'VerticalTabsWidth', 'PanelWidth', 'ShowModernMenuBar', 'ShowMenuBar', 'ShowNavigation', 'ShowLogo', 'ShowLocation', 'ShowLinks', 'ShowStatusBar', 'ShowPanelBar']),
      look: { classic: dark.Classic ?? null, vars: windowVars(dark, active?.colour) },
    });
  }
  note(text: string, popup = '') { this.noteText = text; this.blockedPopup = popup; clearTimeout(this.noteTimer); this.noteTimer = setTimeout(() => { this.noteText = this.blockedPopup = ''; this.touch(); }, popup ? 15000 : 6000); this.touch(); }
  /** What the shield beside the address says. */
  guard() {
    const t = this.active, l = this.store.lang; if (!t || !isWeb(t.url)) return null;
    const on = this.store.guards(t.url, this.isPrivate);
    return { on, count: t.blocked, text: on ? l.plain('x.d.guard.count', String(t.blocked)) : l.plain('x.d.guard.off') };
  }
  private isStart(t: Tab) { return t.url === START || t.url === INTERNAL || t.url === INTERNAL + 'blank'; }

  /** Puts the pages in the places that the window left free for them. */
  arrange() {
    if (this.bw.isDestroyed()) return;
    const [width, height] = this.bw.getContentSize(), page = this.pageFull ? { x: 0, y: 0, width, height } : this.rects.page;
    for (const t of this.tabs) if (t.view) { const on = t === this.active && Boolean(page); if (on) t.view.setBounds(page!); t.view.setVisible(on); }
    const p = this.panel.view, r = this.pageFull || this.screen !== 'normal' ? null : this.rects.panel;
    if (p) { p.setVisible(Boolean(r && this.panel.page)); if (r) p.setBounds(r); }
  }
  isPopup = (wc: Electron.WebContents) => this.popup.webContents === wc;
  places(r: Record<string, Rectangle | null>) {
    const ok = (x: any): Rectangle | null => (x && [x.x, x.y, x.width, x.height].every(Number.isFinite) && x.width > 0 && x.height > 0 ? { x: Math.round(x.x), y: Math.round(x.y), width: Math.round(x.width), height: Math.round(x.height) } : null);
    this.rects = { page: ok(r.page), panel: ok(r.panel) }; this.arrange();
  }
  hold(t: Tab) { t.view!.setVisible(false); this.bw.contentView.addChildView(t.view!); this.bw.contentView.addChildView(this.popup); this.arrange(); }

  // ---- Tabs ----

  add(at = this.tabs.length, group: TabGroup | null = null): Tab { const t = new Tab(this); t.group = group; this.tabs.splice(at, 0, t); return t; }
  openTab(url: string, front = true, near: Tab | null = null): Tab {
    // A page opened from another stands behind it, in the same group.
    const t = near && this.tabs.includes(near) ? this.add(this.tabs.indexOf(near) + 1, near.group) : this.add();
    t.load(url); if (front || !this.active) this.activate(t); else this.touch();
    return t;
  }
  activate(t: Tab) {
    if (!this.tabs.includes(t)) return;
    if (this.pageFull && t !== this.active) this.active?.wc?.executeJavaScript('document.exitFullscreen()').catch(() => {});
    const changed = this.active !== t;
    this.active = t; if (t.group) t.group.collapsed = false;
    t.wake(); this.arrange(); this.stopFind(); this.refreshInfo(); this.touch();
    if (changed && this.ready && t.wc) if (this.isStart(t)) this.focusAddress(); else t.wc.focus();
  }
  focusAddress() { this.bw.webContents.focus(); this.tell('focusAddress', null); }
  closeTab(t: Tab) {
    if (!this.tabs.includes(t)) return;
    if (t.wc) t.wc.close({ waitForBeforeUnload: true }); // comes back through gone()
    else this.gone(t);
  }
  /** The user chose to stay on a page that was asked to close. */
  keep(t: Tab) { this.closing = false; this.activate(t); }
  gone(t: Tab) {
    const i = this.tabs.indexOf(t); if (i < 0) return;
    if (t.view && !this.bw.isDestroyed()) this.bw.contentView.removeChildView(t.view);
    t.view = null; this.tabs.splice(i, 1);
    if (this.closing || this.bw.isDestroyed()) return;
    if (t.url && !this.isPrivate && !isInternal(t.url)) { this.closed.push({ url: t.url, title: t.title }); if (this.closed.length > 50) this.closed.shift(); }
    if (t === this.active) {
      this.active = null; this.pageFull = false;
      const shown = this.shown, next = shown.find((x) => this.tabs.indexOf(x) >= i) ?? shown[shown.length - 1] ?? this.tabs[this.tabs.length - 1];
      if (next) this.activate(next); else { this.bw.close(); return; }
    }
    this.touch();
  }
  newTab = () => { this.openTab(START); this.focusAddress(); };

  /** A page opens a window: it becomes a tab here, and the page keeps its hold on it, which sign-in windows need. */
  newWindow(from: Tab, d: Electron.HandlerDetails): Electron.WindowOpenHandlerResponse {
    const nic = parseNic(d.url);
    if (nic) { this.command(nic, isInternal(from.url) ? 'page' : 'web'); return { action: 'deny' }; }
    if (isInternal(d.url) && isInternal(from.url)) { this.openTab(d.url, d.disposition !== 'background-tab', from); return { action: 'deny' }; }
    if (!isWeb(d.url) && !/^(about:blank|blob:)/.test(d.url)) return { action: 'deny' };
    if (!this.store.settings.AllowPopups) {
      if (Date.now() - from.touched > 5000) { const l = this.store.lang; this.note(`${l.plain('x.popupBlocked', toDisplay(d.url))}${isWeb(d.url) ? `  ${l.plain('x.popupAllow')}` : ''}`, isWeb(d.url) ? d.url : ''); return { action: 'deny' }; }
      from.touched = 0; // One window for a click, as in Chrome.
    }
    return { action: 'allow', createWindow: (options) => {
      const t = this.tabs.includes(from) ? this.add(this.tabs.indexOf(from) + 1, from.group) : this.add();
      t.start({ ...options, webPreferences: { ...(options as any).webPreferences, ...Tab.preferences(this) } } as Electron.WebContentsViewConstructorOptions);
      if (!t.url) t.url = d.url;
      if (d.disposition !== 'background-tab') this.activate(t); else this.touch();
      return t.wc!;
    } };
  }

  // ---- Tab groups ----

  get groups(): TabGroup[] { return [...new Set(this.tabs.map((t) => t.group).filter((g) => g !== null))]; }
  get shown() { return this.tabs.filter((t) => !t.group?.collapsed); }
  newGroup(t: Tab, name: string) {
    const used = this.groups.map((g) => g.colour), counts = Array.from({ length: GROUP_COLOURS }, (_, c) => used.filter((u) => u === c).length);
    const g: TabGroup = { id: nextGroup++, name, colour: counts.indexOf(Math.min(...counts)), collapsed: false };
    this.setGroup(t, g); return g;
  }
  /** Puts a tab at the end of a group, or behind its old group when it leaves that. */
  setGroup(t: Tab, g: TabGroup | null) {
    const i = this.tabs.indexOf(t); if (i < 0 || t.group === g) return;
    const old = t.group; this.tabs.splice(i, 1);
    const next = g && this.tabs.some((x) => x.group === g) ? g : old, last = next ? this.tabs.findLastIndex((x) => x.group === next) : -1;
    this.tabs.splice(last < 0 ? i : last + 1, 0, t); t.group = g;
    if (t === this.active && g) g.collapsed = false;
    this.touch();
  }
  /** A tab was dropped on the first or second half of another tab or of the name of a group, or on the rest of the bar. */
  drop(id: number, on: { tab?: number; group?: number }, after: boolean) {
    const t = this.tabs.find((x) => x.id === id), target = this.tabs.find((x) => x.id === on.tab), g = this.groups.find((x) => x.id === on.group);
    if (!t || t === target) return;
    let index = this.tabs.length, group: TabGroup | null = null;
    if (target) { index = this.tabs.indexOf(target) + (after ? 1 : 0); group = target.group; }
    else if (g) { const behind = after && g.collapsed; index = behind ? this.tabs.findLastIndex((x) => x.group === g) + 1 : this.tabs.findIndex((x) => x.group === g); group = behind || !after ? null : g; }
    const i = this.tabs.indexOf(t); this.tabs.splice(i, 1);
    let at = index > i ? index - 1 : index;
    const around = this.tabs[at]?.group; // never split a group
    if (at > 0 && around && this.tabs[at - 1].group === around && group !== around) at = this.tabs.findLastIndex((x) => x.group === around) + 1;
    this.tabs.splice(at, 0, t); t.group = group;
    if (t === this.active && group) group.collapsed = false;
    this.touch();
  }
  toggleGroup(g: TabGroup) {
    if (!g.collapsed && this.active?.group === g) {
      // The active tab can't be hidden, so the nearest one outside becomes active.
      const first = this.tabs.findIndex((t) => t.group === g), others = this.shown.filter((t) => t.group !== g);
      const other = others.find((t) => this.tabs.indexOf(t) > first) ?? others[others.length - 1];
      g.collapsed = true;
      if (other) this.activate(other); else this.newTab();
    } else g.collapsed = !g.collapsed;
    this.touch();
  }
  closeGroup(g: TabGroup) {
    const tabs = this.tabs.filter((t) => t.group === g); if (tabs.length === this.tabs.length) this.newTab();
    for (const t of tabs.sort((a, b) => Number(a === this.active) - Number(b === this.active))) this.closeTab(t);
  }
  groupName = (g: TabGroup) => g.name || this.store.lang.plain('x.grp.' + ['blue', 'red', 'yellow', 'green', 'pink', 'purple', 'cyan', 'grey'][g.colour]);
  async askGroupName(old: string) { const l = this.store.lang; return (await ask(this.store, this.bw, l.plain('x.grp.title'), [{ name: 'v', label: l.plain('x.grp.name'), value: old }], l.plain('x.ok')))?.v ?? null; }

  // ---- Over a restart ----

  get session(): Session {
    const tabs = this.tabs.filter((t) => t.url), groups = this.groups;
    return { Groups: groups.map((g) => ({ Name: g.name, Colour: g.colour, Collapsed: g.collapsed })), Tabs: tabs.map((t) => ({ Url: t.url, Title: t.title, Group: t.group ? groups.indexOf(t.group) : -1 })), Active: this.active ? tabs.indexOf(this.active) : -1 };
  }
  private remember() {
    const s = this.store.settings; if (this.tabs.length) s.Session = this.session;
    const b = this.bw.getNormalBounds(); s.Window = [b.x, b.y, b.width, b.height]; s.Maximized = this.bw.isMaximized();
    this.store.saveSettings(); this.store.saveAll();
  }
  /** Brings back the tabs. A page loads when its tab is chosen, so many tabs cost little. */
  restore(from: Session, all: boolean) {
    const s = fixSession(from), groups = s.Groups.map((g): TabGroup => ({ id: nextGroup++, name: g.Name, colour: g.Colour, collapsed: g.Collapsed }));
    let front: Tab | null = null;
    s.Tabs.forEach((x, i) => { if (!all && x.Group < 0) return; const t = this.add(); t.group = groups[x.Group] ?? null; t.sleep(x.Url, x.Title); if (all && i === s.Active) front = t; });
    return front as Tab | null;
  }

  // ---- Address ----

  /** What the user typed in the Location box or the start page. */
  typed(text: string, searchMode = false, newTab = false) {
    const a = resolve(text, searchMode);
    if (a.kind === 'searchMode') { this.tell('searchMode', null); return; }
    if (a.kind === 'command') { this.command(parseNic(a.value), 'user'); return; }
    const url = a.kind === 'search' ? (a.value ? searchUrl(this.store.settings.SearchEngine, a.value) : START) : a.value;
    if (newTab || !this.active) { this.openTab(url); return; }
    this.active.load(url, a.canFallBack); this.active.wc?.focus();
  }
  navigate = (url: string) => this.typed(url);
  suggest(text: string) {
    const { store } = this, seen = new Set<string>(), out: { title: string; url: string; icon: string; kind: string }[] = [];
    const q = text.trim(); if (!q) return [];
    const add = (title: string, url: string, kind: string) => { const k = url.replace(/^https?:\/\/(www\.)?/, '').replace(/\/$/, ''); if (seen.has(k) || out.length >= 8) return; seen.add(k); out.push({ title, url, kind, icon: store.iconFor(url) }); };
    const words = q.toLocaleLowerCase().split(/\s+/), hit = (s: string) => { const t = s.toLocaleLowerCase(); return words.every((w) => t.includes(w)); };
    for (const b of store.bookmarks) if (isWeb(b.url) && hit(`${b.title} ${b.url}`)) { add(b.title, b.url, 'star'); if (out.length >= 4) break; }
    if (!this.isPrivate) for (const e of store.history.search(q).slice(0, 60).sort((a, b) => Number(starts(b.Url, q)) - Number(starts(a.Url, q)) || b.Count - a.Count)) add(e.Title, e.Url, 'history');
    return out;
  }
  showPopup(p: { x: number; y: number; width: number; items: unknown[]; selected: number } | null) {
    if (!p || !p.items.length || !this.popupReady) { this.popup.setVisible(false); return; }
    this.popup.webContents.send('event', 'list', { ...p, ...themeFor(this.store) });
    this.popup.setBounds({ x: Math.round(p.x), y: Math.round(p.y), width: Math.round(p.width), height: Math.min(p.items.length * 34 + 14, 320) });
    this.popup.setVisible(true);
  }

  // ---- The side panel ----

  showPanel(page: string, toggle = false) {
    if (page === 'online') page = 'web:' + ONLINE;
    if (toggle && this.panel.page === page) { this.closePanel(); return; }
    const l = this.store.lang, names: Record<string, string> = { bookmarks: 'f0mnuBmk0', history: 'mstb17', help: 'f0mnuView17', info: this.store.theme.Classic ? 'mstb23' : 'x.thisPage', downloads: 'x.downloads' };
    const url = page.startsWith('web:') ? page.slice(4) : null, seal = page === 'seal';
    if (seal && !hasSeal) return;
    // CipherSeal never shares a view with other pages, and is open in one window at a time, because each keeps the whole list of keys.
    if (this.panel.view && seal !== (this.panel.page === 'seal')) this.closePanel();
    if (seal) for (const w of this.program.windows) if (w !== this && w.panel.page === 'seal') w.closePanel();
    this.panel.page = page; this.panel.title = seal ? 'CipherSeal' : url === ONLINE ? l.plain('x.online') : url ? hostOf(url) : l.plain(names[page] ?? page);
    if (seal) {
      if (this.panel.view) return;
      const v = (this.panel.view = sealView({ bw: this.bw, dark: isDark(this.store.theme), pageText: () => this.selectedText() }));
      v.setVisible(false); this.bw.contentView.addChildView(v); this.bw.contentView.addChildView(this.popup); v.webContents.on('before-input-event', (e, i) => this.key(e, i));
      this.arrange(); this.touch(); return;
    }
    if (!this.panel.view) {
      const v = (this.panel.view = new WebContentsView({ webPreferences: Tab.preferences(this) })), wc = v.webContents;
      v.setVisible(false); this.bw.contentView.addChildView(v); this.bw.contentView.addChildView(this.popup);
      wc.on('will-frame-navigate', (d) => {
        const own = isInternal(wc.getURL()), nic = parseNic(d.url);
        if (nic) { d.preventDefault(); if (d.isMainFrame) this.command(nic, own ? 'page' : 'web'); }
        else if (own && d.isMainFrame && !isInternal(d.url)) { d.preventDefault(); this.navigate(d.url); }
        else if (own && d.isMainFrame && /\/(start|about|license|releases|go)\b/.test(new URL(d.url).pathname)) { d.preventDefault(); this.navigate(d.url); }
        else if (!own && isInternal(d.url)) d.preventDefault();
      });
      wc.setWindowOpenHandler((d) => { if (isWeb(d.url)) this.openTab(d.url, d.disposition !== 'background-tab'); return { action: 'deny' }; });
      wc.on('before-input-event', (e, i) => this.key(e, i));
      wc.on('context-menu', (_e, p) => this.menus.page(wc, p, null).popup({ window: this.bw }));
    }
    void this.panel.view.webContents.loadURL(url ?? `${INTERNAL}${page}?w=${this.bw.id}`).catch(() => {});
    this.arrange(); this.touch();
  }
  /** What is selected in the page, also in a frame, or else the first OpenPGP text in it. */
  private async selectedText(): Promise<string> {
    const wc = this.active?.wc; if (!wc || !isWeb(wc.getURL())) return '';
    const ask = async (code: string) => { for (const f of wc.mainFrame.framesInSubtree) { const s = await f.executeJavaScript(code).catch(() => ''); if (typeof s === 'string' && s.trim()) return s.slice(0, 1_000_000); } return ''; };
    return (await ask('(() => { const a = document.activeElement; return a && /^(TEXTAREA|INPUT)$/.test(a.tagName) && a.type !== "password" && a.selectionStart !== a.selectionEnd ? a.value.slice(a.selectionStart, a.selectionEnd) : String(getSelection()); })()'))
      || ask('(/-----BEGIN PGP (SIGNED MESSAGE|MESSAGE|PUBLIC KEY BLOCK)-----[^]*?-----END PGP (MESSAGE|SIGNATURE|PUBLIC KEY BLOCK)-----/.exec(document.body?.innerText ?? "") ?? [""])[0]');
  }
  closePanel() { this.panel.page = ''; const v = this.panel.view; this.panel.view = null; if (v) { this.bw.contentView.removeChildView(v); v.webContents.close(); } this.arrange(); this.touch(); }
  private refreshing: NodeJS.Timeout | undefined;
  /** Later, because a link of the panel itself may have asked for it, and that click has to end first. */
  refreshInfo(pages = ['info']) {
    if (!this.panel.view || !pages.includes(this.panel.page)) return;
    clearTimeout(this.refreshing); this.refreshing = setTimeout(() => { const v = this.panel.view; if (v && !v.webContents.isDestroyed() && pages.includes(this.panel.page)) v.webContents.reload(); }, 40);
  }
  info(): PageInfo | null { return this.active?.info() ?? null; }
  get parent() { return this.bw; }

  /** NetSurfer's own pages show the settings and lists, so they load again after a change. */
  redraw(what: 'look' | 'data' | 'downloads') {
    if (what === 'downloads') this.refreshInfo(['downloads']);
    else {
      this.refreshInfo(['bookmarks', 'history', 'info', 'help', 'downloads']);
      if (what === 'look') this.tell('texts', null);
      if (what === 'look') for (const t of this.tabs) if (t.wc && isInternal(t.url)) t.wc.reload();
    }
    this.touch();
  }

  // ---- The MiniBrowser: a small window that stays over this one ----

  async toggleMini() {
    if (this.mini) { this.mini.close(); return; }
    const l = this.store.lang, a = await ask(this.store, this.bw, 'MiniBrowser', [{ name: 'v', label: l.plain('x.miniAsk'), value: this.active && isWeb(this.active.url) ? this.active.url : 'https://' }], l.plain('x.ok'));
    const to = a && resolve(a.v); if (!to || this.mini || to.kind === 'command' || to.kind === 'searchMode') return;
    this.openMini(to.kind === 'search' ? searchUrl(this.store.settings.SearchEngine, to.value) : to.value);
  }
  openMini(url: string) {
    const b = this.bw.getBounds();
    const m = (this.mini ??= new BrowserWindow({ parent: this.bw, width: 420, height: 340, x: b.x + b.width - 450, y: b.y + b.height - 380, title: 'MiniBrowser', autoHideMenuBar: true, minimizable: false, webPreferences: Tab.preferences(this) }));
    m.setMenu(null);
    if (!m.webContents.listenerCount('will-frame-navigate')) {
      m.webContents.setWindowOpenHandler((d) => { if (isWeb(d.url)) this.openTab(d.url); return { action: 'deny' }; });
      m.webContents.on('will-frame-navigate', (d) => { if (!isWeb(d.url) && !d.url.startsWith('about:')) d.preventDefault(); });
      m.on('page-title-updated', (e, t) => { e.preventDefault(); m.setTitle(`MiniBrowser: ${t}`); });
      m.on('closed', () => { this.mini = null; if (!this.bw.isDestroyed()) this.touch(); });
    }
    void m.loadURL(url).catch(() => {}); this.touch();
  }

  // ---- Screens ----

  toggleScreen(to: Screen) {
    this.screen = this.screen === to ? 'normal' : to;
    this.bw.setFullScreen(this.screen !== 'normal'); this.touch(); this.arrange();
  }
  pageFullScreen(t: Tab, on: boolean) {
    if (t !== this.active) return;
    if (on) this.wasFull = this.bw.isFullScreen();
    this.pageFull = on; if (!on && !this.wasFull) this.bw.setFullScreen(false);
    this.arrange(); this.touch();
  }

  // ---- Keys, commands and questions ----

  key(e: Electron.Event, i: Electron.Input) {
    if (i.type === 'keyDown' && i.key === 'Escape') { if (this.active?.busy) this.active.wc?.stop(); else if (this.screen !== 'normal' && !this.pageFull) this.toggleScreen(this.screen); return; }
    const c = commandFor(i); if (c) { e.preventDefault(); void this.run(c); }
  }

  async run(name: string, arg?: any): Promise<unknown> {
    const { active, store } = this, wc = active?.wc, s = store.settings, l = store.lang;
    if (/^tab\d$/.test(name)) { const n = Number(name[3]), t = n === 9 ? this.shown.at(-1) : this.shown[n - 1]; if (t) this.activate(t); return; }
    switch (name) {
      case 'newTab': this.newTab(); break;
      case 'newWindow': this.program.newWindow(false); break;
      case 'newPrivate': this.program.newWindow(true); break;
      case 'closeTab': if (active) this.closeTab(active); break;
      case 'closeWindow': this.bw.close(); break;
      case 'reopen': { const c = this.closed.pop(); if (c) this.openTab(c.url); break; }
      case 'nextTab': case 'previousTab': { const all = this.shown, i = active ? all.indexOf(active) : 0; if (all.length) this.activate(all[(i + (name === 'nextTab' ? 1 : all.length - 1)) % all.length]); break; }
      case 'back': wc?.navigationHistory.goBack(); break;
      case 'forward': wc?.navigationHistory.goForward(); break;
      case 'goTo': wc?.navigationHistory.goToIndex(arg); break;
      case 'stop': wc?.stop(); break;
      case 'searchPage': this.navigate(ENGINES.find((e) => e.name === s.SearchEngine)!.home); break;
      case 'reload': active?.reload(); break;
      case 'reloadHard': active?.reload(true); break;
      case 'home': this.navigate(s.HomePage); break;
      case 'focusAddress': if (this.screen === 'theater' || (!s.ShowLocation && this.screen === 'normal')) await this.run('openLocation'); else this.focusAddress(); break;
      case 'openLocation': { const a = await ask(store, this.bw, l.plain('x.openTitle'), [{ name: 'v', label: l.plain('x.openAsk') }], 'GoNet!', '', true); if (a?.v) this.typed(a.v); break; }
      case 'openFile': { const r = await dialog.showOpenDialog(this.bw, { properties: ['openFile'] }); if (r.filePaths[0]) this.typed(pathToFileURL(r.filePaths[0]).href); break; }
      case 'save': if (wc && active) { const r = await dialog.showSaveDialog(this.bw, { defaultPath: join(app.getPath('downloads'), (active.title.replace(/[\\/:*?"<>|\p{Cc}]/gu, '_').slice(0, 100) || 'page') + '.mhtml'), filters: [{ name: 'MHTML', extensions: ['mhtml'] }, { name: 'HTML', extensions: ['html'] }] });
        if (r.filePath) await wc.savePage(r.filePath, /\.html?$/i.test(r.filePath) ? 'HTMLComplete' : 'MHTML').then(() => this.note(l.plain('x.done')), () => this.note(l.plain('x.d.failed', basename(r.filePath)))); } break;
      case 'print': wc?.print({ printBackground: true }, () => {}); break;
      case 'find': this.bw.webContents.focus(); this.tell('find', null); break;
      case 'findText': this.find(String(arg?.text ?? ''), arg?.back === true); break;
      case 'findNext': case 'findBack': if (this.finding) this.find(this.finding, name === 'findBack'); else await this.run('find'); break;
      case 'findStop': this.stopFind(); wc?.focus(); break;
      case 'cut': case 'copy': case 'paste': case 'selectAll': case 'delete': { const at = this.bw.webContents.isFocused() ? this.bw.webContents : wc; at?.[name](); break; }
      case 'fullScreen': this.toggleScreen('full'); break;
      case 'theater': this.toggleScreen('theater'); break;
      case 'menuBar': this.toggleBar(store.theme.Classic ? 'ShowMenuBar' : 'ShowModernMenuBar'); break;
      case 'bar': this.toggleBar(arg); break;
      case 'source': if (active && isWeb(active.url)) this.openTab('view-source:' + active.url, true, active); break;
      case 'devTools': wc?.toggleDevTools(); break;
      case 'zoomIn': this.zoom(1); break;
      case 'zoomOut': this.zoom(-1); break;
      case 'zoomReset': this.zoom(0); break;
      case 'zoomTo': if (wc) { wc.setZoomFactor(arg); this.touch(); } break;
      case 'history': case 'bookmarks': case 'info': case 'help': case 'downloads': case 'online': case 'seal': this.showPanel(name, true); break;
      case 'webPanel': this.showPanel('web:' + arg, true); break;
      case 'addPanel': if (!active || !isWeb(active.url)) this.note(l.plain('x.addPanelHow')); else { if (!s.WebPanels.includes(active.url)) store.change({ WebPanels: [...s.WebPanels, active.url] }); this.showPanel('web:' + active.url); } break;
      case 'removePanel': store.change({ WebPanels: s.WebPanels.filter((u) => u !== arg) }); if (this.panel.page === 'web:' + arg) this.closePanel(); break;
      case 'closePanel': this.closePanel(); break;
      case 'compare': { const a = await ask(store, this.bw, l.plain('x.compareTitle'), [{ name: 'v', label: l.plain('x.compareAsk'), value: 'https://' }], l.plain('x.compare')); const to = a && resolve(a.v); if (to?.kind === 'navigate') { store.change({ PanelWidth: Math.max(s.PanelWidth, Math.round(this.bw.getContentSize()[0] * 0.42)) }); this.showPanel('web:' + to.value); } break; }
      case 'mini': await this.toggleMini(); break;
      case 'translate': if (active && isWeb(active.url)) this.navigate(translateUrl(active.url, arg.from, arg.to)); break;
      case 'addBookmark': this.addBookmark(); break;
      case 'openPopup': { const url = this.blockedPopup; this.note(''); if (url) this.openTab(url, true, active); } break;
      case 'star': if (active && store.bookmarks.some((b) => b.url === active.url)) this.menus.popup('star'); else this.addBookmark(); break;
      case 'removeBookmark': store.setBookmarks(store.bookmarks.filter((b) => b.url !== arg)); break;
      case 'addLink': if (!active || !isSafeToStore(active.url)) this.note(l.plain('x.lnkBad')); else { store.setLinks([...store.links, { name: active.title, url: active.url, tip: '' }]); this.note(l.plain('x.lnkAdded', active.title)); } break;
      case 'editBookmarks': { const to = await this.editor('bookmarks'); if (to) this.navigate(to); break; }
      case 'editLinks': await this.editor('links'); break;
      case 'options': await this.options(); break;
      case 'themes': await this.themes(); break;
      case 'theme': store.change({ Theme: String(arg) }); break;
      case 'update': await store.checkForUpdate(this.bw, true, (u) => this.openTab(u)); break;
      case 'minimizeAll': for (const w of this.program.windows) w.bw.minimize(); break;
      case 'exitAll': this.program.exitAll(); break;
      case 'minimize': this.bw.minimize(); break;
      case 'maximize': if (this.bw.isMaximized()) this.bw.unmaximize(); else this.bw.maximize(); break;
      case 'open': this.navigate(String(arg)); break;
      case 'openNew': this.openTab(String(arg)); break;
      case 'contents': this.navigate('netsurfer:help'); break;
      case 'support': this.openTab(SUPPORT); break;
      case 'mail': this.openTab('https://netsurferbrowser.com/mail/'); break;
      case 'website': this.openTab(DOWNLOAD_PAGE.replace('/4/', '/')); break;
      case 'sizes': store.settings.PanelWidth = Math.round(arg.panel || s.PanelWidth); store.settings.VerticalTabsWidth = Math.round(arg.tabs || s.VerticalTabsWidth); store.saveSettings(); this.touch(); break;
      default: return null;
    }
    return null;
  }
  toggleBar(name: keyof Settings) { if (/^(Show\w+|VerticalTabs)$/.test(name)) this.store.change({ [name]: !this.store.settings[name] }); }

  private find(text: string, back = false) {
    const wc = this.active?.wc; if (!wc) return;
    if (!text) { this.stopFind(); return; }
    wc.findInPage(text, { forward: !back, findNext: text !== this.finding }); this.finding = text;
  }
  private stopFind() { if (!this.finding) return; this.finding = ''; this.active?.wc?.stopFindInPage('keepSelection'); }
  zoom(by: number) { const wc = this.active?.wc; if (!wc) return; wc.setZoomFactor(by === 0 ? 1 : Math.min(5, Math.max(0.25, Math.round(wc.getZoomFactor() * (by > 0 ? 1.1 : 1 / 1.1) * 100) / 100))); this.touch(); }
  private addBookmark() {
    const a = this.active, { store } = this, l = store.lang;
    if (!a || !isSafeToStore(a.url)) { this.note(l.plain('x.lnkBad')); return; }
    const title = (!a.failed && a.wc?.getTitle()) || a.title; // The tab may still show the name of the page before.
    if (!store.bookmarks.some((b) => b.url === a.url)) store.setBookmarks([...store.bookmarks, bookmark(title, a.url)]);
    this.note(l.plain('x.bmkAdded', title));
  }

  /** A NetSurfer Internal Command. */
  command(n: Nic | null, source: NicSource) {
    if (!n) return;
    const l = this.store.lang, t = n.target;
    if (!nicAllowed(n, source)) { this.note(l.plain('x.nicRefused', n.command)); return; }
    if (n.command.startsWith('download.')) { this.store.downloadCommand(n.command.slice(9), Number(t)); return; }
    switch (n.command) {
      case 'surf.to': case 'nav.main': case 'nav.main2': this.navigate(t); break;
      case 'nav.search': case 'do.websearch': this.typed(t, true); break;
      case 'nav.home': void this.run('home'); break;
      case 'nav.back.main': void this.run('back'); break;
      case 'nav.side': if (isWeb(t)) this.showPanel('web:' + t); break;
      case 'hide.side': this.closePanel(); break;
      // From the page that asks for it: see Store.upgrade.
      case 'surf.plain': if (source !== 'web' && isWeb(t)) { this.store.setSite(new URL(t).origin, 'Plain', true, this.isPrivate); this.navigate(t); } break;
      case 'reload.main': case 'refresh.main': void this.run('reload'); break;
      case 'reload2.main': void this.run('reloadHard'); break;
      case 'bookmarks.addnew': if (source === 'web') void this.ask(l.get('f0nicActivate2'), l.plain('x.ok'), l.plain('x.cancel')).then((a) => { if (a.yes) this.addBookmark(); }); else this.addBookmark(); break;
      case 'winfo.activate': if (t === '4') void this.run('compare'); else this.showPanel(['info', 'bookmarks', 'history', 'help'][Number(t)] ?? 'info'); break;
      case 'translate.page': void this.run('translate', { from: 'auto', to: /^[a-z]{2}$/.test(t) ? t : l.code }); break;
      case 'msg.display': void dialog.showMessageBox(this.bw, { message: l.plain('x.nicMessage'), detail: t.slice(0, 1000) }); break;
      case 'version': this.navigate('netsurfer:about'); break;
      case 'browser_ver.history': this.navigate('netsurfer:releases'); break;
      case 'history.remove': this.store.history.remove(t); this.redraw('data'); for (const x of this.tabs) if (x.wc && x.url.startsWith(INTERNAL + 'history')) x.wc.reload(); break;
      case 'site.set': {
        const m = /^(\w+)\|(ask|allow|block)\|(.+)$/.exec(t), o = m && originOf(m[3]);
        if (m && o && (m[1] === 'Protection' || SITE_NAMES.includes(m[1] as any))) {
          const on = m[1] === 'Protection' ? (m[2] === 'block' ? false : null) : m[2] === 'ask' ? null : m[2] === 'allow';
          this.store.setSite(o, m[1] as SiteName, on, this.isPrivate); this.refreshInfo(); if (m[1] === 'Protection') void this.run('reload');
        }
        break;
      }
      case 'site.reset': { const o = originOf(t); if (o) for (const s of [...SITE_NAMES, 'Protection', 'Plain'] as const) this.store.setSite(o, s, null, this.isPrivate); this.refreshInfo(); break; }
      case 'site.clear': { const o = originOf(t); if (o) void this.ask(l.get('x.site.clearAsk', new URL(o).host), l.plain('x.ok'), l.plain('x.cancel')).then(async (a) => { if (a.yes) { await this.store.clearSite(o, this.store.sessionFor(this.isPrivate)); this.note(l.plain('x.site.cleared')); } }); break; }
      default: this.note(l.plain('x.nicUnknown', n.command));
    }
  }

  async ask(text: string, yes: string, no: string, remember = '') {
    if (this.bw.isDestroyed()) return { yes: false, remember: false };
    const r = await dialog.showMessageBox(this.bw, { type: 'question', message: text, buttons: [yes, no], defaultId: 1, cancelId: 1, noLink: true, ...(remember ? { checkboxLabel: remember } : {}) });
    return { yes: r.response === 0, remember: r.checkboxChecked };
  }
  async login(url: string, info: Electron.AuthInfo, done: (user?: string, password?: string) => void) {
    const l = this.store.lang, open = !info.isProxy && !url.startsWith('https:');
    const a = await ask(this.store, this.bw, l.plain('x.d.login', info.host), [{ name: 'user', label: l.plain('x.d.user') }, { name: 'password', label: l.plain('x.d.password'), password: true }], l.plain('x.ok'), open ? l.plain('x.d.loginInsecure') : '');
    if (a) done(a.user, a.password); else done();
  }
  /** No site gets a certificate that the user has not chosen. */
  async chooseCertificate(url: string, list: Electron.Certificate[], done: (c?: Electron.Certificate) => void) {
    const l = this.store.lang, some = list.slice(0, 6);
    const r = await dialog.showMessageBox(this.bw, { message: l.plain('x.d.cert.choose', hostOf(url)), buttons: [...some.map((c) => `${c.subjectName} (${c.issuerName})`), l.plain('x.d.cert.none')], defaultId: some.length, cancelId: some.length, noLink: true });
    done(some[r.response]);
  }
  pageMenu(t: Tab, p: Electron.ContextMenuParams) { if (t.wc) this.menus.page(t.wc, p, t).popup({ window: this.bw }); }

  // ---- Dialogs with files and settings ----

  private bad(e: unknown) { void dialog.showMessageBox(this.bw, { type: 'warning', message: this.store.lang.plain('x.badFile', (e as Error).message) }); }
  private async editor(kind: 'bookmarks' | 'links'): Promise<string | null> {
    const { store } = this, l = store.lang, marks = kind === 'bookmarks';
    const r = await showDialog(store, this.bw, kind, l.plain(marks ? 'x.bmkEditor' : 'x.lnkEditor'), marks ? { items: store.bookmarks, FOLDER, SEPARATOR } : { items: store.links }, async (name, arg) => {
      if (name === 'import') {
        const f = (await dialog.showOpenDialog(this.bw, { properties: ['openFile'], filters: [{ name: 'NetSurfer', extensions: marks ? ['csr', 'ndf3', 'html', 'htm'] : ['csr', 'ndf4'] }, { name: '*', extensions: ['*'] }] })).filePaths[0]; if (!f) return null;
        try { const t = decodeText(readFileSync(f)); return marks ? (/<dl|<!doctype|<html/i.test(t.slice(0, 3000)) ? parseBookmarkHtml(t) : parseBookmarks(t)) : parseLinks(t); } catch (e) { this.bad(e); return null; }
      }
      if (name === 'export') {
        const f = (await dialog.showSaveDialog(this.bw, { defaultPath: join(app.getPath('documents'), marks ? 'nsbmk.csr' : 'nslnk.csr'), filters: marks ? [{ name: 'NetSurfer', extensions: ['csr'] }, { name: 'HTML', extensions: ['html'] }] : [{ name: 'NetSurfer', extensions: ['csr'] }] })).filePath; if (!f) return null;
        try { writeSafe(f, marks ? (/\.html?$/i.test(f) ? writeBookmarkHtml(cleanMarks(arg), l.plain('f0mnuBmk6')) : writeBookmarks(cleanMarks(arg), store.user)) : writeLinks(cleanLinks(arg), store.user)); } catch (e) { this.bad(e); }
      }
      return null;
    });
    if (!r) return null;
    if (marks) store.setBookmarks(cleanMarks(r.items)); else store.setLinks(cleanLinks(r.items));
    return typeof r.goTo === 'string' && isSafeToStore(r.goTo) ? r.goTo : null;
  }

  private async options() {
    const { store } = this, l = store.lang;
    const r = await showDialog(store, this.bw, 'options', `${l.plain('x.options')} ${store.user}`, { settings: { ...store.settings, HomePage: toDisplay(store.settings.HomePage) }, engines: ENGINES.map((e) => e.name), current: this.active ? toDisplay(this.active.url) : '', isDefault: this.program.isDefault() }, async (name) => {
      const sure = (t: string) => this.ask(l.get(t), l.plain('x.ok'), l.plain('x.cancel')).then((a) => a.yes);
      switch (name) {
        case 'clearHistory': if (await sure('x.clearHistoryAsk')) { store.history.clear(); store.history.save(); this.closed.length = 0; store.changed('data'); return l.plain('x.cleared'); } return '';
        case 'clearData': if (await sure('x.clearDataAsk')) { await store.web.clearStorageData(); await store.web.clearCache(); await store.web.clearAuthCache(); return l.plain('x.cleared'); } return '';
        case 'importHistory': {
          const f = (await dialog.showOpenDialog(this.bw, { properties: ['openFile'], filters: [{ name: 'nsh_*.dat', extensions: ['dat'] }, { name: '*', extensions: ['*'] }] })).filePaths[0]; if (!f) return '';
          try { const n = store.history.merge(parseLegacyHistory(readFileSync(f))); store.history.save(); store.changed('data'); return l.plain('x.imported', n); } catch (e) { this.bad(e); return ''; }
        }
        case 'makeDefault': { const ok = await this.program.makeDefault(); void dialog.showMessageBox(this.bw, { message: l.plain(ok ? 'x.d.defaultMoved' : 'x.d.defaultFailed') }); return ok ? l.plain('x.default.yes') : ''; }
        default: return null;
      }
    });
    if (!r) return;
    if (typeof r.HomePage === 'string') { const a = resolve(r.HomePage); r.HomePage = a.kind === 'navigate' ? a.value : START; }
    store.change(r);
  }

  private async themes() {
    const { store } = this, l = store.lang;
    const list = () => ({ own: store.settings.OwnThemes, builtIn: BUILT_IN, automatic: AUTOMATIC, now: store.settings.Theme });
    await showDialog(store, this.bw, 'themes', l.plain('x.themes'), list(), async (name, arg) => {
      const own = [...store.settings.OwnThemes];
      switch (name) {
        case 'use': store.change({ Theme: String(arg) }); break;
        case 'copy': {
          const from = store.settings.OwnThemes.find((t) => t.Name === arg) ?? BUILT_IN.find((t) => t.Name === arg) ?? store.theme, base = l.plain('x.theme.mine'); let n = base;
          for (let i = 2; [...own, ...BUILT_IN].some((t) => t.Name === n); i++) n = `${base} ${i}`;
          store.change({ OwnThemes: [...own, fixTheme({ ...from, Name: n })], Theme: n }); break;
        }
        case 'save': { const i = own.findIndex((t) => t.Name === arg.old); if (i < 0) break; const t = fixTheme(arg.theme); if (own.some((x, j) => j !== i && x.Name === t.Name) || BUILT_IN.some((x) => x.Name === t.Name)) t.Name = arg.old; own[i] = t; store.change({ OwnThemes: own, Theme: t.Name }); break; }
        case 'delete': store.change({ OwnThemes: own.filter((t) => t.Name !== arg), Theme: AUTOMATIC }); break;
        case 'picture': { const f = (await dialog.showOpenDialog(this.bw, { properties: ['openFile'], filters: [{ name: '*', extensions: ['png', 'jpg', 'jpeg', 'webp', 'gif'] }] })).filePaths[0]; try { return f ? store.addPicture(f) : ''; } catch (e) { this.bad(e); return ''; } }
        case 'import': { const f = (await dialog.showOpenDialog(this.bw, { properties: ['openFile'], filters: [{ name: l.plain('x.theme.files'), extensions: ['json', 'nstheme'] }] })).filePaths[0]; if (f) try { const t = readTheme(readFileSync(f, 'utf8')); const n = t.Name; for (let i = 2; [...own, ...BUILT_IN].some((x) => x.Name === t.Name); i++) t.Name = `${n} ${i}`; store.change({ OwnThemes: [...own, t], Theme: t.Name }); } catch (e) { this.bad(e); } break; }
        case 'export': { const t: Theme | undefined = own.find((x) => x.Name === arg) ?? BUILT_IN.find((x) => x.Name === arg); if (!t || t.Classic) break; const f = (await dialog.showSaveDialog(this.bw, { defaultPath: join(app.getPath('documents'), `${t.Name}.json`) })).filePath; if (f) writeSafe(f, writeTheme(t)); break; }
      }
      return { ...list(), ...themeFor(store) };
    });
  }
}

const hostOf = (url: string) => { try { return new URL(url).host; } catch { return ''; } };
const starts = (url: string, q: string) => url.replace(/^https?:\/\/(www\.)?/, '').startsWith(q.toLowerCase());
function pick<T extends object, K extends keyof T>(o: T, keys: K[]): Pick<T, K> { return Object.fromEntries(keys.map((k) => [k, o[k]])) as Pick<T, K>; }
const cleanMarks = (list: any): Bookmark[] => normalize((Array.isArray(list) ? list : []).filter((b) => b && (b.url === FOLDER || b.url === SEPARATOR || isSafeToStore(String(b.url)))).map((b) => ({ level: Number(b.level) || 1, title: String(b.title ?? ''), url: String(b.url), comment: String(b.comment ?? ''), data: String(b.data ?? '') })));
const cleanLinks = (list: any): Link[] => (Array.isArray(list) ? list : []).filter((x) => x && isSafeToStore(String(x.url))).map((x) => ({ name: String(x.name ?? ''), url: String(x.url), tip: String(x.tip ?? '') }));
/** The last place, if it is still on a screen. A second window goes a little lower. */
function place(w: number[], nth: number): Partial<Rectangle> | null {
  if (w.length !== 4) return null;
  const [x, y, width, height] = [w[0] + nth * 28, w[1] + nth * 28, w[2], w[3]];
  return screen.getAllDisplays().some(({ workArea: a }) => x + width > a.x + 80 && x < a.x + a.width - 80 && y >= a.y - 10 && y < a.y + a.height - 80) ? { x, y, width, height } : { width, height };
}
