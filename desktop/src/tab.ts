// One page: a Chromium view and what the window shows about it.
import { WebContentsView, dialog, type WebContents } from 'electron';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { INTERNAL, type Address, isInternal, isNear, isNic, isWeb, originOf, parseNic, searchFrom, toDisplay } from './exports.ts';
import { errorKind } from './core/errors.ts';
import type { PageInfo } from './core/pages.ts';
import { HERE } from './store.ts';
import type { NsWindow, TabGroup } from './window.ts';

const LOGO = () => 'data:image/webp;base64,' + readFileSync(join(HERE, 'ui/asset/netsurfer.webp')).toString('base64');
const BLOCKED = -20, ABORTED = -3;
let nextId = 1;

export class Tab {
  readonly id = nextId++;
  readonly win: NsWindow;
  view: WebContentsView | null = null;
  group: TabGroup | null = null;
  title = ''; private shown = ''; url = ''; icon = ''; status = ''; busy = false; crashed = false; failed = false;
  colour: string | null = null;
  /** When the person last clicked or pressed a key in this page. A page may open one window for it. */
  touched = 0;
  /** Requests that the blocker stopped in this page. */
  blocked = 0;
  private fallback: string | null = null;

  constructor(win: NsWindow) { this.win = win; this.title = win.store.lang.plain('x.untitled'); }

  get wc(): WebContents | null { const w = this.view?.webContents; return w && !w.isDestroyed() ? w : null; }
  /** A tab from the last time, whose page has not been loaded yet. */
  get sleeping() { return !this.view; }
  get secure() { return this.url.startsWith('https:') && !this.failed; }

  sleep(url: string, title: string) { this.url = url; this.title = title || toDisplay(url); this.icon = this.win.store.iconFor(url); }
  wake() { if (this.sleeping) this.load(this.url || INTERNAL + 'start'); }

  static preferences(win: NsWindow): Electron.WebPreferences {
    const s = win.store.settings;
    // nodeIntegrationInSubFrames gives no Node to pages in a sandbox. It only lets src/signal.ts reach frames too.
    return { session: win.store.sessionFor(win.isPrivate), sandbox: true, contextIsolation: true, nodeIntegration: false, webSecurity: true, plugins: true, nodeIntegrationInSubFrames: true, spellcheck: process.platform === 'darwin', javascript: s.RunScripts, images: s.ShowPictures, autoplayPolicy: 'user-gesture-required', safeDialogs: true };
  }

  load(url: string, fallBack = false) {
    this.start();
    this.fallback = fallBack ? new URL(url).href : null; // As Chromium writes it, with the last slash.
    this.url = url; this.failed = false;
    this.wc?.loadURL(url).catch(() => {}); // did-fail-load tells
    this.win.touch();
  }
  go(a: Address) { this.load(a.value, a.canFallBack); }

  /** @param options From a page that opens a window. Its new page is already made then. */
  start(options?: Electron.WebContentsViewConstructorOptions) {
    if (this.view) return;
    const { win } = this;
    const view = (this.view = new WebContentsView(options ?? { webPreferences: Tab.preferences(win) })), wc = view.webContents;
    const id = wc.id, hide = (looked: boolean) => { if (!wc.isDestroyed() && win.store.guards(wc.getURL(), win.isPrivate)) win.store.blocker.hide(wc, looked).catch(() => {}); };
    view.setBackgroundColor('#ffffff');
    win.hold(this);
    wc.setAudioMuted(!win.store.settings.PlaySounds);
    const touch = () => win.touch();
    wc.on('did-start-loading', () => { this.busy = true; touch(); });
    wc.on('did-stop-loading', () => { win.store.arrived(id); win.store.going.delete(wc); this.busy = false; touch(); });
    wc.on('did-start-navigation', (d) => { if (d.isMainFrame && !d.isSameDocument) { win.store.going.set(wc, d.url); win.store.forget(id, true, d.url); this.crashed = false; this.status = ''; } });
    wc.on('did-navigate', (_e, url) => {
      win.store.forget(id); this.blocked = win.store.arrived(id); hide(false);
      if (url !== this.shown) { this.shown = url; this.title = toDisplay(url); } // Until the page says its own, and not the title of the page before it.
      this.touched = 0; this.url = url; this.failed = false; this.fallback = null; this.icon = isInternal(url) ? '' : win.store.iconFor(url); this.colour = null;
      if (!win.isPrivate) win.store.history.visit(url, '');
      touch();
    });
    wc.on('dom-ready', () => hide(true));
    wc.on('did-finish-load', () => { const url = wc.getURL(); setTimeout(() => { if (!wc.isDestroyed() && wc.getURL() === url) hide(true); }, 1500); }); // Ads often come last.
    wc.on('did-navigate-in-page', (_e, url, main) => { if (!main) return; this.url = url; if (!win.isPrivate) win.store.history.visit(url, this.title); touch(); });
    wc.on('page-title-updated', (_e, title) => { this.title = title || toDisplay(wc.getURL()); if (!win.isPrivate && !this.failed) win.store.history.setTitle(wc.getURL(), title); touch(); });
    wc.on('page-favicon-updated', async (_e, urls) => {
      const page = wc.getURL(); if (!urls.length || this.failed) return;
      const icon = await win.store.loadIcon(urls[0], wc.session, page, !win.isPrivate).catch(() => '');
      if (icon && !wc.isDestroyed() && wc.getURL() === page) { this.icon = icon; touch(); }
    });
    wc.on('did-change-theme-color', (_e, colour) => { this.colour = colour; touch(); });
    wc.on('update-target-url', (_e, url) => { this.status = toDisplay(url); touch(); });
    wc.on('did-fail-load', (_e, code, _text, url, main) => { if (main && code !== ABORTED) void this.fail(code, url); });
    wc.on('render-process-gone', (_e, d) => { if (d.reason === 'clean-exit') return; this.crashed = true; this.busy = false; this.status = win.store.lang.plain('x.crashed'); touch(); });
    wc.on('will-prevent-unload', (e) => {
      const l = win.store.lang;
      if (dialog.showMessageBoxSync(win.bw, { type: 'question', message: l.plain('x.d.leave'), buttons: [l.plain('x.d.leaveYes'), l.plain('x.d.stay')], defaultId: 1, cancelId: 1 }) === 0) e.preventDefault(); else win.keep(this);
    });
    wc.on('will-frame-navigate', (d) => {
      const from = this.trusted(wc);
      if (isNic(d.url)) { d.preventDefault(); if (d.isMainFrame) win.command(parseNic(d.url), from ? 'page' : 'web'); }
      else if (isInternal(d.url)) {
        const q = d.isMainFrame && from ? searchFrom(d.url) : null;
        if (!from || !d.isMainFrame) d.preventDefault(); else if (q !== null) { d.preventDefault(); win.typed(q); }
      }
    });
    wc.setWindowOpenHandler((d) => win.newWindow(this, d));
    wc.on('context-menu', (_e, p) => win.pageMenu(this, p));
    wc.on('enter-html-full-screen', () => win.pageFullScreen(this, true));
    wc.on('leave-html-full-screen', () => win.pageFullScreen(this, false));
    wc.on('before-input-event', (e, i) => win.key(e, i));
    wc.on('input-event', (_e, i) => { if (/^(mouseDown|mouseUp|rawKeyDown|keyDown|touchEnd|gestureTap)$/.test(i.type)) this.touched = Date.now(); });
    wc.on('focus', () => win.tell('pageFocus', null));
    wc.on('found-in-page', (_e, r) => { if (this === win.active) win.tell('found', { now: r.activeMatchOrdinal, all: r.matches }); });
    wc.on('zoom-changed', (_e, way) => win.zoom(way === 'in' ? 1 : -1));
    wc.on('login', (e, d, info, done) => { e.preventDefault(); void win.login(d.url, info, done); });
    wc.on('select-client-certificate', (e, url, list, done) => { e.preventDefault(); void win.chooseCertificate(url, list, done as (c?: Electron.Certificate) => void); });
    wc.on('destroyed', () => { win.store.forget(id, true); win.store.going.delete(wc); win.gone(this); });
    if (options) { this.url = wc.getURL(); touch(); }
  }

  /** Is NetSurfer's own page showing, so that its links may give commands? */
  private trusted(wc: WebContents) { return isInternal(wc.getURL()) || this.failed; }

  private async fail(code: number, url: string) {
    const { win } = this, wc = this.wc; if (!wc) return;
    let kind = errorKind(code);
    const typed = this.fallback === url && (kind === 'connect' || kind === 'timeout' || (kind === 'cert' && code === -107)) ? url.replace(/^https:/, 'http:') : null;
    // Only Store.upgrade refuses a web page, so that code is always a page without https.
    const plain = win.store.asked(wc.id, url) ?? (code === BLOCKED && /^http:/i.test(url) ? url : null) ?? (win.store.settings.HttpsFirst && typed && !isNear(new URL(typed).hostname) ? typed : null);
    if (plain && kind !== 'site' && kind !== 'offline') { kind = 'plain'; url = plain; }
    else if (this.fallback === url && (kind === 'connect' || kind === 'timeout' || kind === 'cert' && code === -107)) { this.fallback = null; this.load(url.replace(/^https:/, 'http:')); win.note(win.store.lang.plain('x.err.wait')); return; }
    this.fallback = null; this.failed = true; this.shown = ''; this.url = url; this.icon = ''; this.busy = false; this.title = toDisplay(url);
    win.touch();
    if (code === BLOCKED && kind !== 'plain' && isInternal(url)) return;
    // The address stays that of the page that failed, so Reload and Back work.
    const html = win.store.pages().errorPage(url, kind, LOGO());
    await wc.executeJavaScript(`if (location.protocol === 'chrome-error:') { document.open(); document.write(${JSON.stringify(html)}); document.close(); }`).catch(() => {});
    if (this.failed && this.wc) { this.title = win.store.lang.plain(kind === 'cert' || kind === 'plain' ? `x.d.${kind}.t` : `x.err.${kind}.t`); this.icon = ''; win.touch(); }
  }

  reload(hard = false) {
    const wc = this.wc; if (!wc) { this.wake(); return; }
    if (this.failed) this.load(this.url); else if (hard) wc.reloadIgnoringCache(); else wc.reload();
  }
  info(): PageInfo {
    const l = this.win.store.lang, o = this.failed ? null : originOf(this.url);
    const security = isInternal(this.url) ? 'x.builtIn' : this.url.startsWith('file:') ? 'x.local' : this.secure ? 'x.secure' : 'x.notSecure';
    return { url: this.url, title: this.title, security: isWeb(this.url) || isInternal(this.url) || this.url.startsWith('file:') ? l.plain(security) : '', origin: o, allowed: o ? this.win.store.allowed(o, this.win.isPrivate) : {} };
  }
}
