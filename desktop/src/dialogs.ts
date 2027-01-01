// The dialog windows: options, themes, editors and simple questions. They are pages of the program itself, in ui/dialog.html.
import { BrowserWindow, type IpcMainInvokeEvent } from 'electron';
import { join } from 'node:path';
import { windowVars } from './core/theme.ts';
import { HERE, type Store } from './store.ts';

export type Field = { name: string; label: string; value?: string; password?: boolean };
type Open = { window: BrowserWindow; kind: string; data: unknown; act: (name: string, arg: any) => unknown; done: (result: any) => void };
const open = new Map<number, Open>();
const SIZES: Record<string, [number, number]> = { ask: [460, 210], options: [640, 600], themes: [660, 560], bookmarks: [760, 560], links: [700, 480] };

/** Shows a dialog and gives what it was closed with, or null. */
export function showDialog(store: Store, parent: BrowserWindow, kind: string, title: string, data: unknown, act: Open['act'] = () => null): Promise<any> {
  // A second one of the same kind only comes to the front.
  for (const o of open.values()) if (o.kind === kind && o.window.getParentWindow() === parent && kind !== 'ask') { o.window.focus(); return Promise.resolve(null); }
  return new Promise((resolve) => {
    const [width, height] = SIZES[kind], v = windowVars(store.theme);
    const w = new BrowserWindow({ parent, modal: process.platform !== 'darwin' || kind === 'ask', width, height, useContentSize: true, title, show: false, minimizable: false, maximizable: false, fullscreenable: false, resizable: kind !== 'ask', autoHideMenuBar: true, backgroundColor: v.surface,
      webPreferences: { preload: join(HERE, 'preload.cjs'), partition: 'ui', sandbox: true, contextIsolation: true, nodeIntegration: false, spellcheck: false } });
    const id = w.webContents.id; let result: any = null;
    open.set(id, { window: w, kind, data, act, done: (r) => { result = r; w.close(); } });
    guard(w.webContents);
    w.setMenu(null);
    w.on('page-title-updated', (e) => e.preventDefault());
    w.once('ready-to-show', () => w.show());
    w.on('closed', () => { open.delete(id); resolve(result); });
    void w.loadURL('nsui://app/dialog.html');
  });
}

export const ask = (store: Store, parent: BrowserWindow, title: string, fields: Field[], ok: string, note = '', browse = false): Promise<Record<string, string> | null> => showDialog(store, parent, 'ask', title, { fields, ok, note, browse });

/** Nothing may replace a page of the program. */
export function guard(wc: Electron.WebContents) {
  wc.setWindowOpenHandler(() => ({ action: 'deny' }));
  wc.on('will-navigate', (e) => e.preventDefault());
  wc.on('will-attach-webview', (e) => e.preventDefault());
}

export const themeFor = (store: Store) => ({ vars: windowVars(store.theme), classic: store.theme.Classic ?? null });
export async function dialogCall(store: Store, e: IpcMainInvokeEvent, name: string, arg: any): Promise<unknown> {
  const o = open.get(e.sender.id); if (!o) return null;
  if (name === 'start') return { kind: o.kind, data: o.data, text: store.lang.all(), language: store.lang.code, ...themeFor(store), mac: process.platform === 'darwin' };
  if (name === 'close') { o.done(arg); return null; }
  if (name === 'height') { const [w] = o.window.getContentSize(); o.window.setContentSize(w, Math.min(700, Math.max(120, Math.round(Number(arg) || 0)))); return null; }
  return o.act(name, arg);
}
