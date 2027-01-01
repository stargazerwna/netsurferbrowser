import { app, BrowserWindow, ipcMain, protocol, session } from 'electron';
import { execFile } from 'node:child_process';
import { mkdirSync } from 'node:fs';
import { homedir } from 'node:os';
import { join, normalize, resolve as path } from 'node:path';
import { pathToFileURL } from 'node:url';
import { START, isWeb } from './core/address.ts';
import { readOr, writeSafe } from './core/files.ts';
import { fixSettings } from './core/settings.ts';
import { dialogCall } from './dialogs.ts';
import { offer, ruleScript, unprotected } from './sandbox.ts';
import { sealCalls } from './seal.ts';
import { HERE, Store, fileResponse } from './store.ts';
import { NsWindow, type Program } from './window.ts';

const linux = process.platform === 'linux', mac = process.platform === 'darwin';

// ---- The command line: [address] [-p profile] [-data folder] [--private] ----

type Line = { urls: string[]; profile: string; data: string; isPrivate: boolean };
function readLine(argv: string[], from: string): Line {
  const line: Line = { urls: [], profile: '', data: '', isPrivate: false }, a = argv.slice(app.isPackaged ? 1 : 2);
  for (let i = 0; i < a.length; i++) {
    if (a[i] === '-p' && a[i + 1]) { const p = a[++i]; if (/^[\p{L}\p{N} _-]{1,60}$/u.test(p)) line.profile = p; }
    else if (a[i] === '-data' && a[i + 1]) line.data = path(from, a[++i]);
    else if (a[i] === '--private') line.isPrivate = true;
    else if (a[i][0] !== '-') line.urls.push(/^[a-z][a-z0-9+.-]*:/i.test(a[i]) ? a[i] : /^(\/|\.)|\.(html?|pdf|svg|txt)$/i.test(a[i]) && !/^www\./.test(a[i]) ? pathToFileURL(path(from, a[i])).href : a[i]);
  }
  line.urls = line.urls.filter((u) => !/^(javascript|data|nic|netsurfer|vbscript):/i.test(u)); // another program may have given them
  return line;
}

if (process.argv.includes('--print-sandbox-rule')) { process.stdout.write(ruleScript() + '\n'); app.exit(0); }

const line = readLine(process.argv, process.cwd());
let base = line.data || app.getPath('userData');
if (line.profile) base = join(base, 'Profiles', line.profile);
mkdirSync(base, { recursive: true }); app.setPath('userData', base);
if (linux) app.commandLine.appendSwitch('class', 'netsurfer');
// Chromium itself keeps the cookies of other sites away, from scripts too, but it must be told before it starts.
if (fixSettings(readOr(join(base, 'settings.json'), (b) => JSON.parse(b.toString()), {}), 'en').BlockOtherCookies) app.commandLine.appendSwitch('test-third-party-cookie-phaseout');
protocol.registerSchemesAsPrivileged([{ scheme: 'nsui', privileges: { standard: true, secure: true, supportFetchAPI: true } }, { scheme: 'netsurfer', privileges: { standard: true, secure: true } }, { scheme: 'nsseal', privileges: { standard: true, secure: true } }]);

let program: Program | null = null;
const waiting: string[] = [];
const isWindow = (w: Electron.BrowserWindow | null) => [...(program?.windows ?? [])].find((x) => x.bw === w) ?? null;
/** The window in front, or the last one. */
function front(): NsWindow | null { const all = [...(program?.windows ?? [])].filter((w) => !w.isPrivate); return all.find((w) => w.bw.isFocused()) ?? all[all.length - 1] ?? null; }
function openFrom(l: Line) {
  if (!program) { waiting.push(...l.urls); return; }
  if (l.isPrivate) { program.newWindow(true, l.urls[0]); return; }
  const w = front();
  if (!w) { program.newWindow(false, l.urls[0]); return; }
  if (w.bw.isMinimized()) w.bw.restore(); w.bw.show(); w.bw.focus();
  for (const u of l.urls) w.typed(u, false, true);
}
app.on('open-url', (e, url) => { e.preventDefault(); openFrom({ urls: isWeb(url) ? [url] : [], profile: '', data: '', isPrivate: false }); });
app.on('open-file', (e, file) => { e.preventDefault(); openFrom({ urls: [pathToFileURL(file).href], profile: '', data: '', isPrivate: false }); });

if (!app.requestSingleInstanceLock()) app.quit();
else {
  app.on('second-instance', (_e, argv, from) => openFrom(readLine(argv.filter((a) => !/^--(?!private$)/.test(a)), from)));
  app.on('window-all-closed', () => { if (!mac) app.quit(); });
  app.on('activate', () => { if (program && !program.windows.size) program.newWindow(false); });
  app.on('before-quit', () => program?.store.saveAll());
  // Nothing may take the wrong kind of page: every view that is not ours is refused a way to make more.
  app.on('web-contents-created', (_e, wc) => wc.on('will-attach-webview', (e) => e.preventDefault()));
  void app.whenReady().then(start);
}

/** Linux knows a program by a small file in the home folder. It is written only when the user presses the button. */
async function makeDefault(): Promise<boolean> {
  if (mac) return app.setAsDefaultProtocolClient('http') && app.setAsDefaultProtocolClient('https');
  const exe = process.env.APPIMAGE ?? process.execPath, share = process.env.XDG_DATA_HOME || join(homedir(), '.local/share'), icon = join(share, 'icons/netsurfer.png');
  const { readFileSync } = await import('node:fs');
  writeSafe(icon, readFileSync(join(HERE, 'ui/asset/icon.png')));
  writeSafe(join(share, 'applications/netsurfer.desktop'), `[Desktop Entry]\nType=Application\nName=NetSurfer Browser\nComment=Surf the Net!\nExec="${exe.replace(/(["\\`$])/g, '\\\\$1').replace(/%/g, '%%')}" %U\nIcon=${icon}\nTerminal=false\nCategories=Network;WebBrowser;\nMimeType=text/html;application/xhtml+xml;x-scheme-handler/http;x-scheme-handler/https;\nStartupWMClass=netsurfer\n`);
  return new Promise((done) => execFile('xdg-settings', ['set', 'default-web-browser', 'netsurfer.desktop'], (e) => { known = !e; done(!e); }));
}
let known = false;
function askDefault() { if (mac) known = app.isDefaultProtocolClient('http'); else if (linux) execFile('xdg-settings', ['get', 'default-web-browser'], (_e, out) => { known = String(out).trim() === 'netsurfer.desktop'; }); }

async function start() {
  // NetSurfer's own window, apart from everything that belongs to the web.
  const ui = session.fromPartition('ui');
  ui.protocol.handle('nsui', (r) => {
    const u = new URL(r.url), p = normalize(decodeURIComponent(u.pathname)).replace(/^[\\/]+/, '');
    if (u.host !== 'app' || p.startsWith('..')) return new Response(null, { status: 404 });
    return fileResponse(join(HERE, 'ui', p), { 'Content-Security-Policy': "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; base-uri 'none'; form-action 'none'" });
  });
  ui.setPermissionRequestHandler((_w, _p, done) => done(false)); ui.setPermissionCheckHandler(() => false);
  for (const x of [ui, session.defaultSession]) { x.setSpellCheckerEnabled(false); if (!mac) x.setSpellCheckerLanguages([]); } // It would download word lists.

  const store = new Store(line.profile), windows = new Set<NsWindow>();
  if (app.isPackaged && !process.env.NETSURFER_TEST && !(await offer(store.lang))) { app.quit(); return; }
  askDefault();

  const newWindow = (isPrivate: boolean, url?: string | null) => { const w = new NsWindow(program!, isPrivate); if (url !== null) w.typed(url ?? START, false, true); return w; };
  program = { store, windows, unprotected: unprotected(), newWindow, makeDefault, isDefault: () => known, exitAll: () => { for (const w of [...windows]) w.bw.close(); if (mac) app.quit(); } };
  store.hostOf = (wc) => [...windows].find((w) => w.tabs.some((t) => t.wc === wc)) ?? isWindow(BrowserWindow.fromWebContents(wc)?.getParentWindow() ?? null) ?? front();
  store.stopped = (wc) => { for (const w of windows) { const t = w.tabs.find((x) => x.wc === wc); if (t) { t.blocked++; if (t === w.active) w.touch(); } } };
  store.isTab = (wc) => [...windows].some((w) => w.tabs.some((t) => t.wc === wc));
  store.hostById = (id) => [...windows].find((w) => w.bw.id === id) ?? null;
  store.changed = (what) => { for (const w of windows) w.redraw(what); };

  sealCalls(store);
  ipcMain.on('run', (e, name, arg) => { const w = [...windows].find((x) => x.bw.webContents === e.sender); if (w) receive(w, String(name), arg); });
  ipcMain.on('pick', (e, i) => { for (const w of windows) if (w.isPopup(e.sender)) w.tell('picked', Number(i)); });
  ipcMain.handle('ask', (e, name, arg) => {
    const w = [...windows].find((x) => x.bw.webContents === e.sender);
    if (w) return name === 'start' ? { text: store.lang.all(), language: store.lang.code, mac } : name === 'suggest' ? w.suggest(String(arg)) : null;
    return dialogCall(store, e, String(name), arg);
  });

  const s = store.settings, w = newWindow(line.isPrivate, null), urls = [...line.urls, ...waiting.splice(0)];
  if (!line.isPrivate) {
    const old = w.restore(s.Session, s.StartWith === 'LastTabs');
    if (urls.length) for (const u of urls) w.typed(u, false, true);
    else if (s.StartWith === 'LastTabs' && old) w.activate(old);
    else if (s.StartWith === 'LastPage' && s.Session.Tabs[s.Session.Active]) w.openTab(s.Session.Tabs[s.Session.Active].Url);
    else w.typed(s.StartWith === 'BlankPage' ? 'netsurfer:blank' : s.HomePage, false, true);
  } else w.typed(urls[0] ?? START, false, true);

  setInterval(() => { store.saveAll(); const n = front(); if (n) { s.Session = n.session; store.saveSettings(); } }, 60000).unref();
  setTimeout(() => { const f = front(); if (f) void store.checkForUpdate(f.bw, false, (u) => f.openTab(u)); }, 15000).unref();
}

function receive(w: NsWindow, name: string, arg: any) {
  switch (name) {
    case 'places': w.places(arg ?? {}); break;
    case 'popup': w.showPopup(arg); break;
    case 'menu': w.menus.popup(String(arg.name), arg.x, arg.y); break;
    case 'go': w.typed(String(arg.text), arg.searchMode === true, arg.newTab === true); break;
    case 'activate': { const t = w.tabs.find((x) => x.id === arg); if (t) w.activate(t); break; }
    case 'close': { const t = w.tabs.find((x) => x.id === arg); if (t) w.closeTab(t); break; }
    case 'group': { const g = w.groups.find((x) => x.id === arg); if (g) w.toggleGroup(g); break; }
    case 'drop': w.drop(Number(arg.id), arg.on ?? {}, arg.after === true); break;
    default: void w.run(name, arg);
  }
}
