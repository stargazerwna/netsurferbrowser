// Addresses without the codes that follow a person from site to site, and links that pass through a tracking address first.
import { isWeb, parse } from './address.ts';
const CODES = new Set(('fbclid gclid gclsrc dclid gbraid wbraid gad_source gad_campaignid srsltid msclkid yclid ysclid twclid ttclid igshid igsh li_fat_id epik mc_cid mc_eid _hsenc _hsmi __hssc __hstc __hsfp hsctatracking vero_id vero_conv mkt_tok '
  + 'oly_anon_id oly_enc_id ml_subscriber ml_subscriber_hash _openstat rb_clickid wickedid dm_i').split(' '));
const isCode = (name: string) => { const n = name.toLowerCase(); return n.startsWith('utm_') || CODES.has(n); };

/** The same address without tracking codes. Everything else stays as it was written. */
export function clean(url: string): string {
  const m = isWeb(url) ? /^([^?#]*)\?([^#]*)(#.*)?$/s.exec(url) : null; if (!m) return url;
  const all = m[2].split('&'), left = all.filter((p) => !isCode(p.split('=', 1)[0]));
  return left.length === all.length ? url : m[1] + (left.length ? '?' + left.join('&') : '') + (m[3] ?? '');
}

/** Host and path of pages that only pass a visitor on, and where they keep the real address. */
const PASSING: [RegExp, string[]][] = [
  [/^www\.google\.(com?\.)?[a-z]{2,3}\/url$/, ['url', 'q']], [/^lm?\.(facebook|messenger)\.com\/l\.php$/, ['u']], [/^l\.(instagram|threads)\.com\/$/, ['u']], [/^www\.youtube\.com\/redirect$/, ['q']],
  [/^out\.reddit\.com\//, ['url']], [/^t\.umblr\.com\/redirect$/, ['z']], [/^duckduckgo\.com\/l\/$/, ['uddg']], [/^steamcommunity\.com\/linkfilter\/?$/, ['u', 'url']], [/^(www\.)?vk\.com\/away\.php$/, ['to']],
  [/^www\.linkedin\.com\/(redir\/redirect|safety\/go)\/?$/, ['url']], [/^slack-redir\.net\/link$/, ['url']], [/^exit\.sc\/$/, ['url']], [/^www\.bing\.com\/ck\/a$/, ['u']],
  [/^(www\.)?googleadservices\.com\/pagead\/aclk$/, ['adurl']], [/^adclick\.g\.doubleclick\.net\/(pcs|aclk)/, ['adurl']],
];
export function skip(url: string): string {
  for (let i = 0; i < 3; i++) {
    const u = isWeb(url) ? parse(url) : null, rule = u && PASSING.find(([where]) => where.test(u.hostname + u.pathname)); if (!u || !rule) break;
    let to = rule[1].map((k) => u.searchParams.get(k)).find(Boolean) ?? '';
    if (u.hostname === 'www.bing.com') to = /^a1[\w-]+$/.test(to) ? Buffer.from(to.slice(2), 'base64url').toString() : '';
    if (!isWeb(to) || parse(to)!.hostname === u.hostname) break;
    url = to;
  }
  return url;
}
