// Everything that belongs to the program and not to one window: settings, files, themes and the two web sessions.
import { app, dialog, nativeImage, nativeTheme, net, session, shell, type Session as WebSession, type WebContents } from 'electron';
import { createHash } from 'node:crypto';
import { copyFileSync, existsSync, mkdirSync, readFileSync } from 'node:fs';
import { userInfo } from 'node:os';
import { basename, extname, join } from 'node:path';
import { Blocker } from './blocker.ts';
import { isInternal, isNear, isNic, isPrivateIp, isWeb, originOf, parse } from './core/address.ts';
import { type Bookmark, History, type Link, bookmark, decodeText, parseBookmarks, parseLinks, readOr, writeBookmarks, writeLinks, writeSafe } from './core/files.ts';
import { Lang } from './core/lang.ts';
import { isSister, readCookie } from './core/sisters.ts';
import { clean, skip } from './core/links.ts';
import { CSP, type Download, type PageInfo, Pages, type SiteName } from './core/pages.ts';
import { type Settings, fixSettings, newer } from './core/settings.ts';
import { BUILT_IN_LINKS, LINKS_FILE, LINKS_LIMIT, type StartLink, readStartLinks } from './core/startlinks.ts';
import { type Theme, findTheme } from './core/theme.ts';

export const HERE = import.meta.dirname;
export const UPDATE_FILE = 'https://netsurferbrowser.com/4/desktop.json', DOWNLOAD_PAGE = 'https://netsurferbrowser.com/4/';
const TYPES: Record<string, string> = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript', '.css': 'text/css', '.webp': 'image/webp', '.png': 'image/png', '.jpg': 'image/jpeg', '.jpeg': 'image/jpeg', '.gif': 'image/gif' };
const PAGE_ASSETS = ['netsurfer.webp', 'marble.jpg', 'cyber.gif', 'gohome.jpg', 'star_small.png', 'folder.png'];
const read = (name: string) => readFileSync(join(HERE, name), 'utf8');
export const fileResponse = (path: string, headers: Record<string, string> = {}) => {
  try { return new Response(new Uint8Array(readFileSync(path)), { headers: { 'Content-Type': TYPES[extname(path).toLowerCase()] ?? 'application/octet-stream', 'X-Content-Type-Options': 'nosniff', ...headers } }); }
  catch { return new Response(null, { status: 404 }); }
};

/** What a window does for the sessions, which know only web contents. */
export type Host = { parent: Electron.BrowserWindow; isPrivate: boolean; info(): PageInfo | null; ask(text: string, yes: string, no: string, remember?: string): Promise<{ yes: boolean; remember: boolean }>; note(text: string): void };

export class Store {
  readonly dir = app.getPath('userData');
  readonly user: string;
  settings: Settings;
  lang: Lang;
  bookmarks: Bookmark[];
  links: Link[];
  private startLinks: StartLink[];
  readonly history: History;
  readonly downloads: Download[] = [];
  private readonly items = new Map<number, Electron.DownloadItem>();
  private readonly site: Record<string, Partial<Record<SiteName, boolean>>>;
  private readonly privateSite: Store['site'] = {};
  private readonly icons = new Map<string, string>();
  private readonly iconFile: string;
  /** Finds the window of a page. Set by the windows. */
  hostOf: (wc: WebContents) => Host | null = () => null;
  hostById: (id: number) => Host | null = () => null;
  changed: (what: 'look' | 'data' | 'downloads') => void = () => {};
  /** Pages on their way to https instead of http, by the id of their web contents. */
  private readonly upgrades = new Map<number, { url: string; hosts: Set<string>; request?: number; answered?: boolean; refused?: boolean; late?: NodeJS.Timeout }>();
  /** Is this the page of a tab, which can ask about a site without encryption? */
  isTab: (wc: WebContents) => boolean = () => false;
  /** Pages that have answered, whose tab does not know yet. Their first requests can come before it does. */
  private readonly coming = new Map<number, { url: string; count: number }>();
  /** Electron does not always know which page a main request is for, when one page follows another quickly. So the tabs say where they are going. */
  readonly going = new Map<WebContents, { url: string }>();
  private readonly mains = new Map<number, { wc: WebContents; going?: { url: string } }>();
  private whose(d: { id: number; url: string; webContents?: WebContents }) {
    const wc = d.webContents ?? this.mains.get(d.id)?.wc ?? [...this.going].find(([, to]) => to.url.split('#')[0] === d.url.split('#')[0])?.[0];
    return wc && !wc.isDestroyed() ? wc : undefined;
  }
  arrived(id: number) { const n = this.coming.get(id)?.count ?? 0; this.coming.delete(id); return n; }
  /** The blocker stopped something in this page. */
  stopped: (wc: WebContents) => void = () => {};
  readonly blocker = new Blocker(join(HERE, 'blocker.bin'));
  readonly web: WebSession;
  private priv: WebSession | null = null;
  private count = 0;

  constructor(profile: string) {
    this.user = profile || userName();
    const language = (app.getPreferredSystemLanguages()[0] ?? '').toLowerCase().startsWith('el') ? 'el' : 'en';
    this.settings = fixSettings(readOr(this.path('settings.json'), (b) => JSON.parse(b.toString()), {}), language);
    this.lang = this.loadLang();
    this.bookmarks = readOr(this.path('bookmarks.csr'), (b) => parseBookmarks(decodeText(b)), null as Bookmark[] | null) ?? [
      bookmark('NetSurfer Browser', 'https://netsurferbrowser.com/', 1, 'NetSurfer Browser Official site'), bookmark('NetSurfer Bookmarks', 'https://bookmarks.netsurferbrowser.com/', 1, 'NetSurfer Bookmarks on the web')];
    this.startLinks = readOr(this.path('start-links.json'), (b) => readStartLinks(b.toString()), null) ?? BUILT_IN_LINKS;
    this.links = readOr(this.path('links.csr'), (b) => parseLinks(decodeText(b)), null as Link[] | null) ?? [
      { name: 'NetSurfer', url: 'https://netsurferbrowser.com/', tip: 'NetSurfer Browser Official site' }, { name: 'Bookmarks', url: 'https://bookmarks.netsurferbrowser.com/', tip: 'NetSurfer Bookmarks on the web' },
      { name: 'Wikipedia', url: 'https://www.wikipedia.org/', tip: 'The free encyclopedia' }, { name: 'Translate', url: 'https://translate.google.com/', tip: 'Google Translate' }];
    this.history = new History(this.path('history.json'));
    this.history.expire(this.settings.HistoryDays);
    this.site = readOr(this.path('sites.json'), (b) => JSON.parse(b.toString()) as Store['site'], {});
    this.iconFile = this.path('icons.json');
    for (const [k, v] of Object.entries(readOr(this.iconFile, (b) => JSON.parse(b.toString()) as Record<string, string>, {}))) if (/^data:image\//.test(v)) this.icons.set(k, v);
    this.web = session.fromPartition('persist:web');
    this.prepare(this.web, false);
    nativeTheme.on('updated', () => { if (this.settings.Theme === 'Automatic') this.changed('look'); });
  }

  path = (name: string) => join(this.dir, name);
  private loadLang() { return new Lang(this.settings.Language, (n) => read(`lang/${n}`)); }
  get theme(): Theme { return findTheme(this.settings.Theme, this.settings.OwnThemes, nativeTheme.shouldUseDarkColors); }

  saveSettings() { writeSafe(this.path('settings.json'), JSON.stringify(this.settings, null, 2)); }
  change(s: Partial<Settings>) {
    const language = this.settings.Language;
    this.settings = fixSettings({ ...this.settings, ...s }, language);
    if (this.settings.Language !== language) this.lang = this.loadLang();
    if ('PrivacyControl' in s) for (const ses of [this.web, this.priv]) if (ses) this.signal(ses);
    if ('UserAgent' in s) for (const ses of [this.web, this.priv]) ses?.setUserAgent(this.agent);
    if ('HistoryDays' in s) this.history.expire(this.settings.HistoryDays);
    this.saveSettings(); this.changed('look');
  }
  setBookmarks(b: Bookmark[]) { this.bookmarks = b; writeSafe(this.path('bookmarks.csr'), writeBookmarks(b, this.user)); this.changed('data'); }
  setLinks(l: Link[]) { this.links = l; writeSafe(this.path('links.csr'), writeLinks(l, this.user)); this.changed('data'); }
  saveAll() { this.history.save(); writeSafe(this.iconFile, JSON.stringify(Object.fromEntries([...this.icons].slice(-600)))); }

  // ---- Icons of sites ----

  iconFor(url: string) { const h = parse(url)?.host; return (h && this.icons.get(h)) || ''; }
  async loadIcon(url: string, from: WebSession, page: string, keep: boolean): Promise<string> {
    let data = '';
    if (url.startsWith('data:image/')) data = url.length < 200000 ? url : '';
    else if (isWeb(url)) {
      const r = await from.fetch(url, { credentials: 'omit' }).catch(() => null), type = r?.headers.get('content-type') ?? '';
      if (!r?.ok || !/^image\//.test(type)) return '';
      const bytes = Buffer.from(await r.arrayBuffer()); if (bytes.length > 300000) return '';
      const small = nativeImage.createFromBuffer(bytes);
      data = small.isEmpty() ? `data:${type.split(';')[0]};base64,${bytes.toString('base64')}` : small.resize({ width: 32, height: 32, quality: 'best' }).toDataURL();
      if (data.length > 200000) return '';
    }
    const host = parse(page)?.host;
    if (data && host && keep) { this.icons.delete(host); this.icons.set(host, data); }
    return data;
  }

  // ---- What a site may do ----

  allowed(origin: string, isPrivate: boolean) { return (isPrivate ? this.privateSite : this.site)[origin] ?? {}; }
  setSite(origin: string, name: SiteName, value: boolean | null, isPrivate: boolean) {
    const all = isPrivate ? this.privateSite : this.site, s = { ...all[origin] };
    if (value === null) delete s[name]; else s[name] = value;
    if (Object.keys(s).length) all[origin] = s; else delete all[origin];
    if (!isPrivate) writeSafe(this.path('sites.json'), JSON.stringify(this.site));
  }
  async clearSite(origin: string, ses: WebSession) {
    await ses.clearStorageData({ origin });
    const host = new URL(origin).hostname;
    for (const c of await ses.cookies.get({})) { const d = (c.domain ?? '').replace(/^\./, ''); if (host === d || host.endsWith('.' + d)) await ses.cookies.remove(`http${c.secure ? 's' : ''}://${d}${c.path ?? '/'}`, c.name); }
  }

  // ---- Web sessions ----

  sessionFor(isPrivate: boolean): WebSession {
    if (!isPrivate) return this.web;
    // Not "persist:", so it lives only in memory.
    if (!this.priv) this.prepare((this.priv = session.fromPartition(`private-${++this.count}`)), true);
    return this.priv;
  }
  endPrivate() { void this.priv?.clearStorageData(); void this.priv?.clearCache(); this.priv = null; for (const k of Object.keys(this.privateSite)) delete this.privateSite[k]; }

  /** The normal Chromium text, with NSBR/ and the version at the end. */
  get agent() {
    return this.settings.UserAgent || `${session.defaultSession.getUserAgent().replace(/ (?:NetSurfer|netsurfer|Electron)\/\S+/g, '').replace(/(Chrome\/\d+)[\d.]+/, '$1.0.0.0')} NSBR/${app.getVersion().split('.').slice(0, 2).join('.')}`;
  }

  /** Tells the scripts of pages about Global Privacy Control, or stops telling them. */
  private signal(ses: WebSession) {
    for (const p of ses.getPreloadScripts()) ses.unregisterPreloadScript(p.id);
    if (this.settings.PrivacyControl) ses.registerPreloadScript({ type: 'frame', filePath: join(HERE, 'signal.cjs') });
  }
  /** Addresses that the page on its way in this tab was already sent to without tracking codes. */
  private readonly cleaned = new Map<number, Set<string>>();
  /** The real address of a link: past the addresses that only count it, and without tracking codes. */
  direct(url: string, isPrivate = false) {
    if (!this.settings.CleanLinks) return url;
    const to = skip(url), o = isWeb(to) ? originOf(to) : null;
    return o && this.allowed(o, isPrivate).Protection !== false ? clean(to) : to;
  }

  /** Are ads and trackers blocked in this page? */
  guards(page: string, isPrivate: boolean) { const o = isWeb(page) ? originOf(page) : null; return this.settings.BlockAds && o !== null && this.allowed(o, isPrivate).Protection !== false; }

  /** A page without encryption is tried with it first. If that fails, the tab asks the user: see Tab.fail. */
  private async upgrade(wc: WebContents, url: string, ses: WebSession, isPrivate: boolean, request: number): Promise<Electron.CallbackResponse> {
    const u = parse(url);
    if (!this.settings.HttpsFirst || u?.protocol !== 'http:' || isNear(u.hostname) || this.allowed(u.origin, isPrivate).Plain || !this.isTab(wc)) return {};
    // A router may have a name of its own, such as fritz.box. A site that is refused below needs no second look, and a slow answer is not waited for.
    const found = this.upgrades.get(wc.id)?.hosts.has(u.hostname) ? [] : (await Promise.race([ses.resolveHost(u.hostname).catch(() => null), new Promise<null>((r) => setTimeout(r, 3000, null))]))?.endpoints ?? [];
    const main = this.mains.get(request); if (!main || main.going !== this.going.get(wc)) return { cancel: true }; // Another address has taken its place meanwhile.
    if (wc.isDestroyed() || (found.length && found.every((e) => isPrivateIp(e.address)))) return {};
    const was = this.upgrades.get(wc.id), hosts = was?.hosts ?? new Set<string>();
    clearTimeout(was?.late);
    // The site sends its visitors back to http.
    if (hosts.has(u.hostname)) { this.upgrades.set(wc.id, { url, hosts, answered: true, refused: true }); return { cancel: true }; }
    hosts.add(u.hostname);
    // No answer at all: loaded again with the host in the list, it is refused above, and the tab asks.
    const late = setTimeout(() => { if (wc.isDestroyed()) return; this.upgrades.set(wc.id, { url, hosts }); wc.loadURL(url).catch(() => {}); }, 8000);
    this.upgrades.set(wc.id, { url, hosts, request, late });
    u.protocol = 'https:'; return { redirectURL: u.href };
  }
  /** The address without encryption that was asked for, if https has just been tried instead. */
  asked(id: number, failed: string) {
    const was = this.upgrades.get(id); if (!was?.hosts.has(parse(failed)?.hostname ?? '')) return null; // An older address failed late.
    this.forget(id, true); return was.url;
  }
  /** A new page begins in this tab, or the last one is finished. */
  forget(id: number, begins = false, next = '') {
    this.cleaned.delete(id);
    const was = this.upgrades.get(id); if (!was) return;
    if (next && !was.answered && next.split('#')[0] === was.url.split('#')[0]) return; // It is the page that is being tried, whichever of the two events came first.
    if (!begins && (!was.answered || was.refused)) return; // The page before it has only just come.
    clearTimeout(was.late); this.upgrades.delete(id);
  }

  private prepare(ses: WebSession, isPrivate: boolean) {
    ses.setUserAgent(this.agent);
    // On Linux and Windows it would download word lists. The Mac has its own.
    if (process.platform !== 'darwin') { ses.setSpellCheckerEnabled(false); ses.setSpellCheckerLanguages([]); }
    ses.protocol.handle('netsurfer', (r) => this.serve(r.url, isPrivate));

    ses.webRequest.onBeforeRequest((d, done) => {
      const coming = d.webContents && this.coming.get(d.webContents.id), page = coming?.url || d.webContents?.getURL() || d.referrer, main = d.resourceType === 'mainFrame', from = coming && !d.frame?.parent ? coming.url : d.frame?.url;
      // NetSurfer's pages and pictures are only for NetSurfer's pages.
      if (isInternal(d.url)) { done({ cancel: !main && !(from && isInternal(from)) }); return; }
      if (main) {
        const wc = this.whose(d); if (d.method !== 'GET') { done({}); return; }
        // Nobody to ask, so it does not go there without encryption by itself.
        if (!wc) { const u = parse(d.url); if (this.settings.HttpsFirst && u?.protocol === 'http:' && !isNear(u.hostname) && !this.allowed(u.origin, isPrivate).Plain) { u.protocol = 'https:'; done({ redirectURL: u.href }); } else done({}); return; }
        if (!this.mains.has(d.id)) this.mains.set(d.id, { wc, going: this.going.get(wc) });
        // Once for each page, because a site may put its codes back.
        const to = this.direct(d.url, isPrivate), first = to !== d.url && !this.cleaned.get(wc.id)?.has(to);
        if (first) this.cleaned.set(wc.id, (this.cleaned.get(wc.id) ?? new Set()).add(to));
        void this.upgrade(wc, first ? to : d.url, ses, isPrivate, d.id).catch((): Electron.CallbackResponse => ({})).then((r) => done(r.cancel || r.redirectURL || !first ? r : { redirectURL: to })); return;
      }
      const cancel = this.guards(page, isPrivate) && this.blocker.stops(d.url, d.resourceType, page, from && isWeb(from) ? from : page);
      if (cancel && coming) coming.count++; else if (cancel && d.webContents) this.stopped(d.webContents);
      done({ cancel });
    });
    // Chromium has no exceptions for the cookies that it blocks, so those of a sister site are added and kept here.
    const sister = (d: { url: string; webContentsId?: number; webContents?: WebContents; resourceType: string }) => app.commandLine.hasSwitch('test-third-party-cookie-phaseout') && d.resourceType !== 'mainFrame' && d.webContents !== undefined
      && isSister(this.coming.get(d.webContents.id)?.url ?? d.webContents.getURL(), d.url);
    ses.webRequest.onBeforeSendHeaders((d, done) => {
      const requestHeaders = this.settings.PrivacyControl && isWeb(d.url) ? { ...d.requestHeaders, 'Sec-GPC': '1' } : d.requestHeaders;
      if (!sister(d)) { done({ requestHeaders }); return; }
      ses.cookies.get({ url: d.url }).catch(() => []).then((all) => {
        const mine = all.filter((c) => c.secure && c.sameSite === 'no_restriction').map((c) => `${c.name}=${c.value}`).join('; ');
        done({ requestHeaders: mine ? { ...requestHeaders, Cookie: mine } : requestHeaders });
      });
    });
    ses.webRequest.onHeadersReceived((d, done) => {
      const lines = sister(d) ? Object.entries(d.responseHeaders ?? {}).filter(([k]) => k.toLowerCase() === 'set-cookie').flatMap(([, v]) => v) : [];
      if (!lines.length) { done({}); return; }
      void Promise.all(lines.map((l) => { const c = readCookie(d.url, l); return c && ses.cookies.set(c).catch(() => {}); })).then(() => done({}));
    });
    this.signal(ses);
    ses.webRequest.onCompleted((d) => { this.mains.delete(d.id); });
    ses.webRequest.onErrorOccurred((d) => { this.mains.delete(d.id); });
    ses.webRequest.onResponseStarted((d) => { const wc = d.resourceType === 'mainFrame' ? this.whose(d) : undefined; if (!wc) return;
      const on = this.upgrades.get(wc.id); if (on?.request === d.id) { clearTimeout(on.late); on.answered = true; }
      const id = wc.id; this.coming.set(id, { url: d.url, count: 0 });
      if (!this.isTab(wc)) wc.once('did-stop-loading', () => this.arrived(id)); // A tab does it itself.
    });

    ses.setPermissionRequestHandler((wc, permission, done, details) => { void this.permit(wc, permission, details, isPrivate).then(done, () => done(false)); });
    ses.setPermissionCheckHandler((_wc, permission, origin, details) => {
      if (['fullscreen', 'pointerLock', 'clipboard-sanitized-write', 'background-sync'].includes(permission as string)) return true;
      const names = siteNames(permission, 'mediaType' in details && details.mediaType ? [details.mediaType] : ['video', 'audio']), o = originOf(origin);
      return Boolean(o && names.length && names.every((n) => this.allowed(o, isPrivate)[n]));
    });
    ses.setDevicePermissionHandler(() => false);
    ses.on('will-download', (_e, item, wc) => this.download(item, wc, isPrivate));
  }

  private async permit(wc: WebContents, permission: string, details: any, isPrivate: boolean): Promise<boolean> {
    if (['fullscreen', 'pointerLock', 'clipboard-sanitized-write'].includes(permission)) return true;
    const host = this.hostOf(wc), l = this.lang; if (!host) return false;
    if (permission === 'openExternal') {
      const url = String(details.externalURL ?? '');
      if (!url || isNic(url) || isInternal(url) || /^(file|javascript|data|vbscript|nsui|nsseal):/i.test(url)) return false;
      return (await host.ask(l.get('x.d.external', url.slice(0, 200)), l.plain('x.open'), l.plain('x.cancel'))).yes;
    }
    const origin = originOf(details.requestingUrl ?? wc.getURL()), names = siteNames(permission, details.mediaTypes ?? []);
    if (!origin || !names.length) return false;
    const now = this.allowed(origin, isPrivate);
    if (names.some((n) => now[n] === false)) return false;
    const open = names.filter((n) => now[n] === undefined);
    if (open.length) {
      const a = await host.ask(l.get('x.d.asks', new URL(origin).host, open.map((n) => l.plain('x.site.' + n)).join(', ')), l.plain('x.site.allow'), l.plain('x.site.block'), l.plain('x.d.remember'));
      if (a.remember) for (const n of open) this.setSite(origin, n, a.yes, isPrivate);
      if (!a.yes) return false;
    }
    if (process.platform === 'darwin') {
      const { systemPreferences } = await import('electron');
      for (const n of names) if (n === 'Camera' || n === 'Microphone') if (!(await systemPreferences.askForMediaAccess(n === 'Camera' ? 'camera' : 'microphone'))) return false;
    }
    return true;
  }

  // ---- Downloads ----

  private download(item: Electron.DownloadItem, wc: WebContents | undefined, isPrivate: boolean) {
    const l = this.lang, dir = app.getPath('downloads'), host = wc && this.hostOf(wc);
    if (!item.getSavePath()) {
      const name = item.getFilename().replace(/[\\/:*?"<>|\p{Cc}]/gu, '_').replace(/^\.+/, '') || 'download', ext = extname(name), stem = basename(name, ext);
      let path = join(dir, name);
      const taken = (p: string) => existsSync(p) || this.downloads.some((d) => d.path === p && d.state === 'progressing');
      for (let i = 1; taken(path); i++) path = join(dir, `${stem} (${i})${ext}`);
      mkdirSync(dir, { recursive: true });
      item.setSavePath(path);
    }
    const d: Download = { id: ++this.count, name: basename(item.getSavePath() || item.getFilename()), path: item.getSavePath(), url: isPrivate ? '' : item.getURL(), state: 'progressing', got: 0, total: item.getTotalBytes() };
    this.downloads.unshift(d); this.items.set(d.id, item);
    host?.note(l.plain('x.d.downloading', d.name)); this.changed('downloads');
    item.on('updated', () => { d.got = item.getReceivedBytes(); d.total = item.getTotalBytes(); this.changed('downloads'); });
    item.once('done', (_e, state) => {
      d.state = state; d.got = item.getReceivedBytes(); this.items.delete(d.id);
      if (state !== 'cancelled') host?.note(l.plain(state === 'completed' ? 'x.d.downloaded' : 'x.d.failed', d.name));
      this.changed('downloads');
    });
  }
  get downloading() { return this.items.size; }
  downloadCommand(what: string, id: number) {
    const d = this.downloads.find((x) => x.id === id);
    if (what === 'clear') { for (let i = this.downloads.length - 1; i >= 0; i--) if (this.downloads[i].state !== 'progressing') this.downloads.splice(i, 1); }
    else if (!d) return;
    else if (what === 'cancel') this.items.get(id)?.cancel();
    else if (what === 'show') shell.showItemInFolder(d.path);
    else if (what === 'open' && d.state === 'completed') void shell.openPath(d.path);
    this.changed('downloads');
  }

  // ---- NetSurfer's own pages ----

  pages(info: PageInfo | null = null, isPrivate = false) {
    return new Pages({ lang: this.lang, settings: this.settings, history: this.history, bookmarks: this.bookmarks, links: this.links, downloads: this.downloads, startLinks: this.startLinks, isPrivate, theme: this.theme, user: this.user, version: app.getVersion(),
      chromium: process.versions.chrome.split('.')[0], mac: process.platform === 'darwin', info, original: (n) => read(n === 'notices.txt' ? 'licences.txt' : n) });
  }
  private serve(url: string, isPrivate: boolean): Response {
    const u = parse(url), same = { 'Cross-Origin-Resource-Policy': 'same-origin', 'Cache-Control': 'no-store' };
    if (!u || u.host !== 'app') return new Response(null, { status: 404 });
    const asset = /^\/asset\/([\w.-]+)$/.exec(u.pathname)?.[1];
    if (asset) return PAGE_ASSETS.includes(asset) ? fileResponse(join(HERE, 'ui/asset', asset), same) : new Response(null, { status: 404 });
    if (u.pathname === '/theme-picture') { const p = this.theme.Picture; return p ? fileResponse(join(this.dir, 'Themes', p), same) : new Response(null, { status: 404 }); }
    if (u.pathname.startsWith('/icon/')) return this.iconResponse(decodeURIComponent(u.pathname.slice(6)), same);
    const host = u.searchParams.has('w') ? this.hostById(Number(u.searchParams.get('w'))) : null, pages = this.pages(host?.info() ?? null, isPrivate);
    const html = pages.render(url);
    return new Response(html ?? pages.errorPage(url, 'internal'), { status: html ? 200 : 404, headers: { 'Content-Type': 'text/html; charset=utf-8', 'Content-Security-Policy': CSP, 'X-Content-Type-Options': 'nosniff', ...same } });
  }
  /** The icon of the site, or its first letter on a colour. */
  private iconResponse(host: string, headers: Record<string, string>) {
    const icon = this.icons.get(host), m = icon && /^data:(image\/[\w.+-]+);base64,(.*)$/.exec(icon);
    if (m) return new Response(new Uint8Array(Buffer.from(m[2], 'base64')), { headers: { 'Content-Type': m[1], ...headers } });
    return new Response(letterIcon(host), { headers: { 'Content-Type': 'image/svg+xml', ...headers } });
  }

  // ---- Theme pictures ----

  addPicture(file: string): string {
    const ext = extname(file).toLowerCase(); if (!/^\.(png|jpe?g|webp|gif)$/.test(ext)) return '';
    const name = createHash('sha256').update(readFileSync(file)).digest('hex').slice(0, 16) + ext;
    mkdirSync(join(this.dir, 'Themes'), { recursive: true }); copyFileSync(file, join(this.dir, 'Themes', name));
    return name;
  }

  // ---- New versions ----

  /** Together with the daily look for a new version, so not at all without it. */
  private async loadStartLinks() {
    try {
      const r = await net.fetch(LINKS_FILE, { cache: 'no-store', credentials: 'omit', redirect: 'error' }); if (!r.ok || !r.body) return;
      const parts: Uint8Array[] = []; let size = 0;
      for await (const p of r.body as unknown as AsyncIterable<Uint8Array>) { parts.push(p); if ((size += p.length) > LINKS_LIMIT * 4) return; }
      const text = new TextDecoder('utf-8', { fatal: true }).decode(Buffer.concat(parts)), links = readStartLinks(text);
      if (links) { this.startLinks = links; writeSafe(this.path('start-links.json'), JSON.stringify({ links })); }
    } catch { /* No connection, or no such file. The last ones stay. */ }
  }
  async checkForUpdate(parent: Electron.BrowserWindow | null, asked: boolean, open: (url: string) => void) {
    const s = this.settings, l = this.lang;
    if (!asked && (!s.CheckForUpdates || Date.now() < s.NextUpdateCheck)) return;
    let version = ''; if (s.CheckForUpdates) void this.loadStartLinks();
    try { const r = await net.fetch(UPDATE_FILE, { cache: 'no-store', credentials: 'omit' }); if (r.ok) version = String((await r.json()).version ?? ''); } catch { /* No connection. */ }
    s.NextUpdateCheck = Date.now() + 86400000; this.saveSettings();
    if (!/^\d+(\.\d+){1,3}$/.test(version)) { if (asked && parent) void dialog.showMessageBox(parent, { type: 'warning', message: l.plain('x.upd.failed') }); return; }
    if (!newer(version, app.getVersion())) { if (asked && parent) void dialog.showMessageBox(parent, { type: 'info', message: l.plain('x.upd.none', app.getVersion()) }); return; }
    if (!parent || parent.isDestroyed()) return;
    const a = await dialog.showMessageBox(parent, { type: 'info', message: l.plain('x.upd.new', version), detail: l.plain('x.d.upd.ask', app.getVersion()), buttons: [l.plain('x.d.upd.open'), l.plain('x.upd.later')], defaultId: 0, cancelId: 1 });
    if (a.response === 0) open(DOWNLOAD_PAGE);
  }
}

function userName() { try { return userInfo().username; } catch { return 'NetSurfer'; } }
function siteNames(permission: string, media: string[]): SiteName[] {
  switch (permission) {
    case 'media': return [...(media.includes('video') ? ['Camera' as const] : []), ...(media.includes('audio') ? ['Microphone' as const] : [])];
    case 'geolocation': return ['Geolocation'];
    case 'notifications': return ['Notifications'];
    case 'clipboard-read': return ['ClipboardRead'];
    case 'midi': case 'midiSysex': return ['MidiSystemExclusiveMessages'];
    case 'fileSystem': return ['FileReadWrite'];
    case 'window-management': return ['WindowManagement'];
    default: return [];
  }
}
export function letterIcon(host: string) {
  const name = host.replace(/^www\./, ''), letter = ([...name][0] ?? '?').toUpperCase().replace(/[&<>]/g, '?');
  const colour = ['#1a3fae', '#4a6616', '#b45309', '#8a2d5b', '#0b6e6e', '#6b3fa0', '#a63232', '#35557a'][[...name].reduce((h, c) => (h * 31 + c.codePointAt(0)!) >>> 0, 7) % 8];
  return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32"><rect width="32" height="32" rx="6" fill="${colour}"/><text x="16" y="22.5" font-family="system-ui,sans-serif" font-size="18" font-weight="600" fill="#fff" text-anchor="middle">${letter}</text></svg>`;
}

