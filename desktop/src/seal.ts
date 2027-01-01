// A place in the side panel for CipherSeal. CipherSeal itself is not in this repository: build.mjs takes its finished files from the folder in NETSURFER_SEAL, and without them nothing of this shows.
// Its page has a session and a scheme of its own, no way to the network, and a few fixed questions that it may ask the program. Web pages have none of it.
import { type BrowserWindow, WebContentsView, app, clipboard, dialog, ipcMain, net, session, type Session as WebSession } from 'electron';
import { existsSync, writeFileSync } from 'node:fs';
import { join, normalize } from 'node:path';
import { HERE, type Store, fileResponse } from './store.ts';

const HOME = 'nsseal://app/index.html', CSP = "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
export const hasSeal = existsSync(join(HERE, 'seal/index.html'));
export type SealHost = { bw: BrowserWindow; dark: boolean; pageText(): Promise<string> };
const hosts = new Map<number, SealHost>();
let ses: WebSession | null = null;

function own(): WebSession {
  if (ses) return ses;
  ses = session.fromPartition('persist:cipherseal'); ses.setSpellCheckerEnabled(false); if (process.platform !== 'darwin') ses.setSpellCheckerLanguages([]);
  ses.protocol.handle('nsseal', (r) => {
    const u = new URL(r.url), p = normalize(decodeURIComponent(u.pathname)).replace(/^[\\/]+/, '');
    return u.host !== 'app' || p.startsWith('..') ? new Response(null, { status: 404 }) : fileResponse(join(HERE, 'seal', p), { 'Content-Security-Policy': CSP });
  });
  ses.webRequest.onBeforeRequest((d, done) => done({ cancel: !/^(nsseal:\/\/app\/|data:|devtools:)/.test(d.url) }));
  ses.setPermissionRequestHandler((_w, _p, done) => done(false)); ses.setPermissionCheckHandler(() => false); ses.setDevicePermissionHandler(() => false);
  return ses;
}

export function sealView(host: SealHost): WebContentsView {
  const view = new WebContentsView({ webPreferences: { session: own(), preload: join(HERE, 'sealbridge.cjs'), sandbox: true, contextIsolation: true, nodeIntegration: false, webSecurity: true, spellcheck: false } }), wc = view.webContents, id = wc.id;
  hosts.set(id, host); wc.on('destroyed', () => hosts.delete(id));
  wc.on('will-frame-navigate', (d) => d.preventDefault()); wc.setWindowOpenHandler(() => ({ action: 'deny' }));
  void wc.loadURL(HOME).catch(() => {});
  return view;
}

/** Key lookup. Only the addresses of a Web Key Directory are allowed, and no redirects. */
async function wkd(url: string, agent: string): Promise<{ status: number; data: string }> {
  const u = new URL(url);
  if (u.protocol !== 'https:' || u.port || u.username || u.password || !u.pathname.startsWith('/.well-known/openpgpkey/')) throw new Error('address');
  let r: Response;
  try { r = await net.fetch(u.href, { redirect: 'error', credentials: 'omit', cache: 'no-store', headers: { 'User-Agent': agent }, signal: AbortSignal.timeout(8000) }); }
  // Most domains have no openpgpkey subdomain. That counts as "not here", so the domain itself is asked next.
  catch (e) { if (u.host.startsWith('openpgpkey.') && /ERR_NAME_NOT_RESOLVED/.test(String(e))) return { status: 404, data: '' }; throw e; }
  const parts: Uint8Array[] = []; let size = 0;
  if (r.ok && r.body) for await (const p of r.body as unknown as AsyncIterable<Uint8Array>) { size += p.length; if (size > 1024 * 1024) throw new Error('size'); parts.push(p); }
  return { status: r.status, data: Buffer.concat(parts).toString('base64') };
}

export function sealCalls(store: Store) {
  ipcMain.handle('seal', async (e, method: unknown, args: any) => {
    const host = hosts.get(e.sender.id);
    if (!host || e.senderFrame !== e.sender.mainFrame || e.senderFrame.url !== HOME) return { ok: false, code: 'internal' };
    try {
      switch (method) {
        case 'start': return { ok: true, result: { language: store.lang.code, dark: host.dark } };
        case 'copy': clipboard.writeText(String(args.text)); return { ok: true, result: true };
        case 'pageText': return { ok: true, result: await host.pageText() };
        case 'wkd': return { ok: true, result: await wkd(String(args.url), store.agent) };
        case 'saveFile': {
          const to = (await dialog.showSaveDialog(host.bw, { defaultPath: join(app.getPath('documents'), String(args.name).replace(/[\\/:*?"<>|\p{Cc}]/gu, '_').slice(0, 120)) })).filePath;
          if (to) writeFileSync(to, Buffer.from(String(args.data), 'base64'), { mode: 0o600 }); // It may be a private key.
          return { ok: true, result: Boolean(to) };
        }
      }
    } catch { /* The panel has its own words for it. */ }
    return { ok: false, code: 'internal' };
  });
}
