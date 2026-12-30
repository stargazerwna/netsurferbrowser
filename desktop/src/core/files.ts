// The .csr bookmark and link files of NetSurfer, bookmark HTML, and history. Same formats as the Windows version.
import { copyFileSync, existsSync, mkdirSync, readFileSync, renameSync, writeFileSync } from 'node:fs';
import { dirname } from 'node:path';
import { isSafeToStore, isWeb } from './address.ts';

export type Bookmark = { level: number; title: string; url: string; comment: string; data: string };
export type Link = { name: string; url: string; tip: string };
export const FOLDER = '<folder>', SEPARATOR = '<separator>', MAX_LEVEL = 9;
export const isFolder = (b: Bookmark) => b.url.toLowerCase() === FOLDER;
export const isSeparator = (b: Bookmark) => b.url.toLowerCase() === SEPARATOR;
export const bookmark = (title: string, url: string, level = 1, comment = ''): Bookmark => ({ level, title, url, comment, data: '' });

/** Writes through a temporary file, so a crash can't leave a half-written file. */
export function writeSafe(path: string, text: string | Buffer) {
  mkdirSync(dirname(path), { recursive: true });
  writeFileSync(path + '.tmp', text, { mode: 0o600 });
  renameSync(path + '.tmp', path);
}
/** Reads a file with the given reader. A file that can't be read is kept beside it as .bad. */
export function readOr<T>(path: string, read: (b: Buffer) => T, other: T): T {
  if (!existsSync(path)) return other;
  try { return read(readFileSync(path)); } catch { try { copyFileSync(path, path + '.bad'); } catch { /* Read-only disk. */ } return other; }
}

/** Old files are Windows-1253. New files are UTF-8. */
export function decodeText(bytes: Uint8Array): string {
  try { return new TextDecoder('utf-8', { fatal: true }).decode(bytes); } catch { return new TextDecoder('windows-1253').decode(bytes); }
}

function* fields(text: string): Generator<[string, string]> {
  for (const raw of text.split('\n')) {
    const line = raw.trim(), eq = line.indexOf('=');
    if (eq > 0) yield [line.slice(0, eq).toLowerCase(), line.slice(eq + 1).trim()];
  }
}
function require(text: string, format: string) {
  for (const [k, v] of fields(text)) if (k === 'format') { if (v.toLowerCase().startsWith(format)) return; break; }
  throw new Error(`This is not a NetSurfer ${format} file.`);
}
const oneLine = (s: string) => s.replace(/[\r\n\u0085\u2028\u2029]+/g, ' ').trim();
const header = (what: string, user: string, format: string) => `CyberStar NetSurfer Browser <User ${what} for ${oneLine(user)}>\r\nformat=${format}\r\nparam=\r\ntag=\r\n\r\n`;

export function parseBookmarks(text: string): Bookmark[] {
  require(text, 'ndf3');
  const list: Bookmark[] = [];
  for (const [k, v] of fields(text)) {
    const b = list[list.length - 1];
    if (k === 'lev') list.push(bookmark('', '', /^\d/.test(v) ? Number(v[0]) : 1));
    else if (!b) continue;
    else if (k === 'ttl') b.title = v;
    else if (k === 'url') b.url = v;
    else if (k === 'com') b.comment = v;
    else if (k === 'dat') b.data = v;
  }
  return normalize(list.filter((b) => b.url || b.title));
}
export function writeBookmarks(items: Bookmark[], user: string): string {
  let s = header('Bookmarks', user, 'ndf3');
  for (const b of items) {
    s += `lev=${Math.min(MAX_LEVEL, Math.max(1, b.level))}\r\nttl=${oneLine(b.title)}\r\nurl=${oneLine(b.url)}\r\n`;
    if (b.comment) s += `com=${oneLine(b.comment)}\r\n`;
    if (b.data) s += `dat=${oneLine(b.data)}\r\n`;
  }
  return s;
}
/** An entry can only be one deeper than a folder just above it. */
export function normalize(items: Bookmark[]): Bookmark[] {
  let max = 1;
  for (const b of items) { b.level = Math.min(max, Math.max(1, b.level)); max = Math.min(MAX_LEVEL, isFolder(b) ? b.level + 1 : b.level); }
  return items;
}

export function parseLinks(text: string): Link[] {
  require(text, 'ndf4');
  const list: Link[] = [];
  for (const [k, v] of fields(text)) {
    const l = list[list.length - 1];
    if (k === 'nme') list.push({ name: v, url: '', tip: '' }); else if (l && k === 'url') l.url = v; else if (l && k === 'tip') l.tip = v;
  }
  return list.filter((l) => l.url);
}
export const writeLinks = (items: Link[], user: string) => header('Links', user, 'ndf4') + items.map((l) => `nme=${oneLine(l.name)}\r\nurl=${oneLine(l.url)}\r\ntip=${oneLine(l.tip)}\r\n`).join('');

// ---- Bookmark HTML, which every browser can export and import ----

const NAMED: Record<string, string> = { amp: '&', lt: '<', gt: '>', quot: '"', apos: "'", nbsp: '\u00a0' };
const unescape = (s: string) => s.replace(/&(#x[0-9a-f]+|#\d+|\w+);/gi, (all, e: string) => {
  if (e[0] !== '#') return NAMED[e.toLowerCase()] ?? all;
  const n = /^#x/i.test(e) ? parseInt(e.slice(2), 16) : Number(e.slice(1));
  return n > 0 && n <= 0x10ffff ? String.fromCodePoint(n) : all;
});
export const escape = (s: string) => s.replace(/[&<>"']/g, (c) => `&#${c.charCodeAt(0)};`);

export function parseBookmarkHtml(html: string): Bookmark[] {
  const list: Bookmark[] = []; let depth = 0;
  const text = (s: string) => oneLine(unescape(s.replace(/<[^>]+>/g, '')));
  for (const m of html.matchAll(/<h3[^>]*>(.*?)<\/h3>|<a\s([^>]*)>(.*?)<\/a>|(<dl)|(<\/dl)|(<hr)|<dd>([^<]*)/gis)) {
    const level = Math.min(MAX_LEVEL, Math.max(1, depth));
    if (m[4]) depth++; else if (m[5]) depth = Math.max(0, depth - 1);
    else if (m[6]) list.push(bookmark('', SEPARATOR, level));
    else if (m[1] !== undefined) list.push(bookmark(text(m[1]), FOLDER, level));
    else if (m[7] !== undefined) { if (list.length) list[list.length - 1].comment = text(m[7]); }
    else { const url = unescape(/href\s*=\s*"([^"]*)"/i.exec(m[2])?.[1] ?? ''); if (isSafeToStore(url)) list.push(bookmark(text(m[3]), url, level)); }
  }
  return normalize(list);
}
export function writeBookmarkHtml(items: Bookmark[], title: string): string {
  const E = escape;
  let s = `<!DOCTYPE NETSCAPE-Bookmark-file-1>\n<META HTTP-EQUIV="Content-Type" CONTENT="text/html; charset=UTF-8">\n<TITLE>${E(title)}</TITLE>\n<H1>${E(title)}</H1>\n<DL><p>\n`, level = 1;
  for (const b of items) {
    for (; level > b.level; level--) s += '</DL><p>\n';
    const dd = b.comment && !isSeparator(b) ? `<DD>${E(b.comment)}\n` : '';
    if (isFolder(b)) { s += `<DT><H3>${E(b.title)}</H3>\n${dd}<DL><p>\n`; level = b.level + 1; }
    else s += (isSeparator(b) ? '<HR>\n' : `<DT><A HREF="${E(b.url)}">${E(b.title)}</A>\n`) + dd;
  }
  for (; level > 1; level--) s += '</DL><p>\n';
  return s + '</DL><p>\n';
}

// ---- History ----

export type Visit = { Url: string; Title: string; FirstVisit: string; LastVisit: string; Count: number };
const LEGACY = 255 + 96 + 8 + 8 + 4, MOST = 20000;

export class History {
  private byUrl = new Map<string, Visit>();
  private sorted: Visit[] | null = null;
  private dirty = false;
  private readonly path: string | null;
  constructor(path: string | null) {
    this.path = path;
    if (path) for (const e of readOr(path, (b) => JSON.parse(b.toString()) as Visit[], [])) if (e?.Url) this.byUrl.set(e.Url, e);
  }
  private key(url: string) { const i = url.indexOf('#'); return i > 0 ? url.slice(0, i) : url; }
  private changed() { this.sorted = null; this.dirty = true; }
  get newest(): Visit[] { return (this.sorted ??= [...this.byUrl.values()].sort((a, b) => Date.parse(b.LastVisit) - Date.parse(a.LastVisit))); }
  get size() { return this.byUrl.size; }
  find(url: string) { return this.byUrl.get(this.key(url)); }
  visit(url: string, title: string, now = new Date()) {
    if (!isWeb(url)) return;
    url = this.key(url);
    const e = this.byUrl.get(url) ?? { Url: url, Title: '', FirstVisit: now.toISOString(), LastVisit: '', Count: 0 };
    e.LastVisit = now.toISOString(); e.Count++; if (title) e.Title = title;
    this.byUrl.set(url, e); this.changed();
  }
  setTitle(url: string, title: string) { const e = this.find(url); if (e && title && e.Title !== title) { e.Title = title; this.dirty = true; } }
  remove(url: string) { if (this.byUrl.delete(this.key(url))) this.changed(); }
  clear() { this.byUrl.clear(); this.changed(); }
  /** Adds entries from another file without changing pages that are already here. */
  merge(items: Visit[]) { let n = 0; for (const e of items) if (!this.byUrl.has(this.key(e.Url))) { this.byUrl.set(this.key(e.Url), e); n++; } this.changed(); return n; }
  /** Drops entries older than the number of days to keep. Zero keeps nothing. */
  expire(days: number, now = new Date()) {
    if (days <= 0) { this.clear(); return; }
    const limit = now.getTime() - days * 86400000;
    for (const old of this.newest.filter((e, i) => i >= MOST || Date.parse(e.LastVisit) < limit)) this.byUrl.delete(old.Url);
    this.changed();
  }
  search(text: string): Visit[] {
    const words = text.toLocaleLowerCase().split(/\s+/).filter(Boolean);
    return this.newest.filter((e) => { const t = `${e.Title}\n${e.Url}`.toLocaleLowerCase(); return words.every((w) => t.includes(w)); });
  }
  save() { if (this.path && this.dirty) { writeSafe(this.path, JSON.stringify([...this.byUrl.values()])); this.dirty = false; } }
}

/** The fixed 371-byte records of nsh_*.dat (2003): url, title, two OLE dates, visit count. */
export function parseLegacyHistory(data: Buffer): Visit[] {
  const dec = new TextDecoder('windows-1253'), str = (at: number, n: number) => dec.decode(data.subarray(at, at + n)).replace(/^[\s\0]+|[\s\0]+$/g, '');
  if (data.length < LEGACY || !str(0, 255).startsWith('NetSurfer Browser History File version')) throw new Error('This is not a NetSurfer history file.');
  // OLE dates are days since 30 December 1899, in local time.
  const date = (d: number) => new Date(1899, 11, 30 + Math.floor(d), 0, 0, Math.round((d - Math.floor(d)) * 86400));
  const list: Visit[] = [];
  for (let p = LEGACY; p + LEGACY <= data.length; p += LEGACY) {
    const url = str(p, 255); if (!url) continue;
    const last = data.readDoubleLE(p + 359), first = data.readDoubleLE(p + 351);
    if (!(last > 0 && last < 2900000)) continue;
    list.push({ Url: url, Title: str(p + 255, 96), LastVisit: date(last).toISOString(), FirstVisit: date(first > 32874 && first < 2900000 ? first : last).toISOString(), Count: Math.max(1, data.readInt32LE(p + 367)) });
  }
  return list;
}
