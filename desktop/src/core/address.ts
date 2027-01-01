// What the text in the Location box means. Same rules as AddressResolver.cs of the Windows version.
export const INTERNAL = 'netsurfer://app/';
export const START = INTERNAL + 'start';

export type Address = { kind: 'navigate' | 'search' | 'command' | 'searchMode'; value: string; canFallBack?: boolean };
export type SearchEngine = { name: string; query: string; home: string };

export const ENGINES: SearchEngine[] = [
  { name: 'Startpage', query: 'https://www.startpage.com/sp/search?query=', home: 'https://www.startpage.com/' },
  { name: 'Google', query: 'https://www.google.com/search?q=', home: 'https://www.google.com/' },
  { name: 'DuckDuckGo', query: 'https://duckduckgo.com/?q=', home: 'https://duckduckgo.com/' },
  { name: 'Bing', query: 'https://www.bing.com/search?q=', home: 'https://www.bing.com/' },
  { name: 'Yahoo', query: 'https://search.yahoo.com/search?p=', home: 'https://search.yahoo.com/' },
  { name: 'Wikipedia', query: 'https://en.wikipedia.org/w/index.php?search=', home: 'https://en.wikipedia.org/' },
];
export const engine = (name: string) => ENGINES.find((e) => e.name === name) ?? ENGINES[0];
export const searchUrl = (name: string, text: string) => engine(name).query + encodeURIComponent(text);

const OPENABLE = ['http', 'https', 'file', 'view-source', 'about', 'mailto', 'tel'];

export function parse(url: string): URL | null { try { return new URL(url); } catch { return null; } }
export const isWeb = (url: string) => ['http:', 'https:'].includes(parse(url)?.protocol ?? '');
export const isInternal = (url: string) => url.startsWith(INTERNAL);
export const isNic = (url: string) => /^(nic|nicwebinfo|nicsurfto):/i.test(url);
/** Addresses that may go into bookmarks and links. Keeps scripts and data: out. */
export const isSafeToStore = (url: string) => isWeb(url) || isNic(url) || parse(url)?.protocol === 'file:';
export const originOf = (url: string) => (isWeb(url) ? new URL(url).origin : null);
/** Built-in pages show as "netsurfer:start". */
export const toDisplay = (url: string) => (isInternal(url) ? 'netsurfer:' + url.slice(INTERNAL.length) : url);
export const translateUrl = (url: string, from: string, to: string) =>
  `https://translate.google.com/translate?sl=${encodeURIComponent(from)}&tl=${encodeURIComponent(to)}&u=${encodeURIComponent(url)}`;

function fromDisplay(text: string): string | null {
  if (/^netsurfer:/i.test(text)) return isInternal(text) ? text : INTERNAL + text.slice(10).replace(/^\/+/, '');
  if (/^about:\s*netsurfer$/i.test(text)) return INTERNAL + 'about';
  if (text.toLowerCase() === 'res://ns30plus.dll/gohome.htm') return INTERNAL + 'gohome'; // the home page of version 3
  return null;
}

const isIp4 = (h: string) => /^\d{1,3}(\.\d{1,3}){3}$/.test(h) && h.split('.').every((n) => Number(n) < 256);

function isHost(h: string): boolean {
  if (h.toLowerCase() === 'localhost') return true;
  if (h[0] === '[') return parse(`http://${h}/`) !== null;
  if (h.includes('@') || !/^[\p{L}\p{N}\p{M}_.-]+$/u.test(h) || h.includes('..')) return false;
  if (/^[\d.]+$/.test(h)) return isIp4(h);
  const dot = h.lastIndexOf('.'), tld = h.slice(dot + 1);
  return dot > 0 && tld.length >= 2 && !/^\d+$/.test(tld);
}

function isLocalHost(h: string): boolean {
  h = h.toLowerCase();
  if (h === 'localhost' || h.endsWith('.localhost') || h === '[::1]') return true;
  if (!isIp4(h)) return false;
  const [a, b] = h.split('.').map(Number);
  return a === 127 || a === 10 || (a === 192 && b === 168) || (a === 172 && b >= 16 && b < 32);
}

/** At home or at work, where sites seldom have a certificate. */
/** A numeric address in a private network. Names are looked up first: see Store.upgrade. */
export const isPrivateIp = (ip: string) => (isIp4(ip) && !ip.startsWith('127.') && (isLocalHost(ip) || ip.startsWith('169.254.'))) || /^f([cd][0-9a-f]{2}|e[89ab][0-9a-f]):/i.test(ip);
export const isNear = (host: string) => isLocalHost(host) || (isIp4(host) && host.startsWith('169.254.')) || (host[0] === '[' && isPrivateIp(host.slice(1, -1))) || !/[.:]/.test(host) || /\.(local|lan|home|internal|home\.arpa)$/i.test(host);

export function resolve(input: string, searchMode = false): Address {
  const text = input.trim();
  if (!text) return { kind: 'navigate', value: START };
  if (text === '?' || /^(go|find)$/i.test(text)) return { kind: 'searchMode', value: '' };
  if (isNic(text)) return { kind: 'command', value: text };
  const page = fromDisplay(text);
  if (page) return { kind: 'navigate', value: page };
  if (text[0] === '?') return { kind: 'search', value: text.slice(1).trim() };
  if (searchMode) return { kind: 'search', value: text };
  if (text[0] === '/' && text.length > 1) return { kind: 'navigate', value: 'file://' + encodeURI(text).replace(/[?#]/g, encodeURIComponent) };

  const m = /^(\[[0-9a-f:.]+\]|[^\s/?#:]+)(:\d{1,5})?([/?#].*)?$/is.exec(text);
  const hostLike = m !== null && isHost(m[1]);
  const scheme = /^([a-z][a-z0-9+.-]*):/i.exec(text)?.[1].toLowerCase();
  if (scheme && OPENABLE.includes(scheme)) return { kind: 'navigate', value: text };
  // "localhost:8080" looks like a scheme but isn't. Anything else, such as javascript:, is searched for.
  if (!hostLike) return { kind: 'search', value: text };
  const local = isLocalHost(m![1]);
  return { kind: 'navigate', value: (local ? 'http://' : 'https://') + text, canFallBack: !local };
}

// ---- NetSurfer Internal Commands: nic:command(target) ----

export type Nic = { command: string; target: string };
export type NicSource = 'user' | 'page' | 'web';
const FOR_WEB = new Set(['nav.main', 'nav.main2', 'nav.search', 'nav.home', 'nav.back.main', 'surf.to', 'do.websearch', 'bookmarks.addnew',
  'winfo.activate', 'nav.side', 'hide.side', 'reload.main', 'reload2.main', 'refresh.main', 'msg.display', 'translate.page', 'version', 'list', 'test']);

const decode = (s: string) => { try { return decodeURIComponent(s); } catch { return s; } };

export function parseNic(url: string): Nic | null {
  if (!isNic(url)) return null;
  const colon = url.indexOf(':'), rest = url.slice(colon + 1).trim();
  if (colon !== 3) return { command: 'nav.side', target: decode(rest) }; // the 1998 forms
  const open = rest.indexOf('(');
  if (open < 0) return { command: rest.replace(/\/+$/, '').toLowerCase(), target: '' };
  let close = rest.lastIndexOf(')');
  if (close < open) close = rest.length;
  return { command: rest.slice(0, open).trim().toLowerCase(), target: decode(rest.slice(open + 1, close).trim()) };
}

/** surf.shell is offered to nobody: in 3.x any web page could start a program with it. */
export function nicAllowed(n: Nic, source: NicSource): boolean {
  if (n.command.startsWith('surf.shell')) return false;
  if (source !== 'web') return true;
  if (!FOR_WEB.has(n.command)) return false;
  return !['nav.main', 'nav.main2', 'nav.side', 'surf.to'].includes(n.command) || isWeb(n.target);
}
