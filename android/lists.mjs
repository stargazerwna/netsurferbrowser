// Makes app/src/main/assets/lists.txt from EasyList and EasyPrivacy, in the order that Filters.kt looks things up. Run it before each release:
//   npm pack @eyeo/filterlists && tar xzf eyeo-filterlists-*.tgz && node lists.mjs package/filterlists
import { readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
const dir = process.argv[2];
const head = (text, name) => new RegExp(`^! ${name}: *(.+?)\\s*$`, 'm').exec(text.slice(0, 2000))?.[1] ?? '';
const all = readdirSync(dir).filter((f) => f !== 'index.json').map((f) => readFileSync(join(dir, f), 'utf8'));
const lists = ['EasyList', 'EasyPrivacy'].map((title) => {
  const text = all.find((t) => head(t, 'Title') === title);
  if (!text || !head(text, 'Licence').startsWith('https://easylist.to/')) throw new Error(`${title} is not there, or its license has changed`);
  return { title, text, version: head(text, 'Version') };
});

const PLAIN = new Set('script image stylesheet xmlhttprequest subdocument font media object ping websocket other'.split(' '));
const PAGE = new Set(['document', 'elemhide', 'generichide']);
const KNOWN = new Set(['third-party', 'match-case', 'domain']);
const net = [], simple = new Set(), base = new Set(), hosts = new Map();
let left = 0;
const host = (h, line) => { if (!hosts.has(h)) hosts.set(h, new Set()); hosts.get(h).add(line); };

function network(line) {
  const not = line.startsWith('@@'), body = not ? line.slice(2) : line;
  let at = body.lastIndexOf('$'); if (at >= 0 && !/^[a-z~]/.test(body.slice(at + 1))) at = -1;
  const pattern = at < 0 ? body : body.slice(0, at);
  let options = at < 0 ? [] : body.slice(at + 1).split(',');
  const names = options.map((o) => o.replace(/^~/, '').split('=')[0]);
  if (names.some((n) => !PLAIN.has(n) && !PAGE.has(n) && !KNOWN.has(n) && n !== 'popup')) { left++; return; }
  // Windows that open by themselves are blocked anyway, and whole pages are never blocked.
  const types = options.filter((o) => PLAIN.has(o) || PAGE.has(o) || o === 'popup');
  const keep = types.filter((o) => PLAIN.has(o) || (not && PAGE.has(o)));
  if (types.length && !keep.length) return;
  options = options.filter((o) => !types.includes(o) && o !== '~popup' && o !== '~document').concat(keep);
  net.push({ text: (not ? '@@' : '') + pattern + (options.length ? '$' + options.join(',') : ''), pattern });
}
function hiding(domains, kind, selector) {
  if (/[\t\n]/.test(selector)) { left++; return; }
  const list = domains ? domains.split(',') : [], yes = list.filter((d) => !d.startsWith('~')), no = list.filter((d) => d.startsWith('~')).map((d) => d.slice(1));
  if (kind === '#@#') { if (!list.length) left++; for (const d of yes) host(d, '-' + selector); return; }
  for (const d of yes) host(d, '+' + selector);
  if (!yes.length) (/^[.#][\w-]+$/.test(selector) ? simple : base).add(selector);
  for (const d of no) host(d, '-' + selector);
}
for (const { text } of lists) for (const raw of text.split(/\r?\n/)) {
  const line = raw.trim(); if (!line || line[0] === '!' || line[0] === '[') continue;
  const m = /^([\w.,~*-]*)(#@?[?$%]?#)(.+)$/.exec(line);
  if (!m) network(line); else if (m[2] === '##' || m[2] === '#@#') hiding(m[1], m[2], m[3]); else left++;
}

// A filter is looked at only when an address has its rarest word. A word counts when the pattern fixes both of its ends.
const words = (pattern) => {
  if (/^\/.*\/$/.test(pattern)) return [];
  const out = [], p = pattern.toLowerCase();
  for (const m of p.matchAll(/[a-z0-9%]+/g)) {
    const before = p[m.index - 1], after = p[m.index + m[0].length];
    if (before !== undefined && before !== '*' && after !== undefined && after !== '*') out.push(m[0]);
  }
  return out;
};
const often = new Map([['com', 1e9], ['https', 1e9], ['http', 1e9], ['www', 1e9], ['net', 1e8], ['org', 1e8], ['js', 1e8]]);
for (const f of net) for (const w of words(f.pattern)) often.set(w, (often.get(w) ?? 0) + 1);
const byText = (a, b) => (a < b ? -1 : a > b ? 1 : 0);
const lines = net.map((f) => `${words(f.pattern).sort((a, b) => often.get(a) - often.get(b) || b.length - a.length)[0] ?? ''}\t${f.text}`);
const out = [...new Set(lines)].sort((a, b) => byText(a.split('\t', 1)[0], b.split('\t', 1)[0]) || byText(a, b));
const hidden = [...hosts].sort((a, b) => byText(a[0], b[0])).map(([h, s]) => [h, ...s].join('\t'));
const file = [`! ${lists.map((l) => `${l.title} ${l.version}`).join(', ')}. By the EasyList authors, https://easylist.to/, license: https://easylist.to/pages/licence.html. Put in another order for NetSurfer.`,
  '[network]', ...out, '[simple]', ...simple, '[base]', ...base, '[hosts]', ...hidden, '[end]', ''].join('\n');
writeFileSync(new URL('app/src/main/assets/lists.txt', import.meta.url), file);
console.log(`${out.length} network filters (${out.filter((l) => l[0] === '\t').length} without a word), ${simple.size} + ${base.size} hidden everywhere, ${hosts.size} sites, ${left} left out, ${file.length} bytes`);
