// The row of NetSurfer's own links on the start page. The web site can change it without a new version, so the file is checked like anything from outside.
import { parse } from './address.ts';
export const LINKS_FILE = 'https://netsurferbrowser.com/browser/start-links.json', LINKS_LIMIT = 16384;
export type StartLink = { en: string; el: string; url: string };
export const BUILT_IN_LINKS: StartLink[] = [
  { en: 'NetSurfer Mail', el: 'NetSurfer Mail', url: 'https://netsurferbrowser.com/mail/' },
  { en: 'Support NetSurfer', el: 'Στηρίξτε τον NetSurfer', url: 'https://netsurferbrowser.com/donate/' },
];
const isTitle = (t: unknown): t is string => typeof t === 'string' && t.trim() !== '' && t.length <= 40 && !/[\p{Cc}\p{Cf}\p{Cs}\p{Zl}\p{Zp}]/u.test(t);

/** The good links of the file, at most 8, or null when the last copy has to stay. */
export function readStartLinks(text: string): StartLink[] | null {
  if (text.length > LINKS_LIMIT) return null;
  let all: unknown; try { all = JSON.parse(text.replace(/^\ufeff/, ''))?.links; } catch { return null; }
  if (!Array.isArray(all)) return null;
  const good = new Map<string, StartLink>();
  for (const x of all) {
    if (typeof x !== 'object' || !x || good.size === 8) continue;
    const { en, el = en, url } = x; if (!isTitle(en) || !isTitle(el) || typeof url !== 'string' || !/^https:\/\/netsurferbrowser\.com(?=[/?#]|$)/i.test(url) || /[\s\\\p{Cc}]/u.test(url)) continue;
    const u = parse(url); if (u?.origin === 'https://netsurferbrowser.com' && !u.username && !good.has(u.href)) good.set(u.href, { en: en.trim(), el: el.trim(), url: u.href });
  }
  return good.size ? [...good.values()] : null;
}
