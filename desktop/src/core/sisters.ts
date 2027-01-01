// Cookies of other sites are blocked. A few services are spread over several sites, and a download or a sign-in fails without their cookies. Only on their own pages those may pass.
import { isWeb, parse } from './address.ts';
const OFFICE = ['microsoftonline.com', 'live.com', 'microsoft.com', 'office.com', 'office365.com', 'teams.skype.com'];
const SISTERS: Record<string, string[]> = {
  'google.com': ['googleusercontent.com'], // Downloads from Google Drive
  ...Object.fromEntries(['live.com', 'microsoft.com', 'office.com', 'office365.com', 'outlook.com', 'sharepoint.com'].map((h) => [h, OFFICE.filter((o) => o !== h)])), // Teams and the sign-in of Office
};
const under = (host: string, site: string) => host === site || host.endsWith('.' + site);

export function isSister(page: string, url: string): boolean {
  const p = isWeb(page) ? parse(page) : null, u = parse(url); if (p?.protocol !== 'https:' || u?.protocol !== 'https:') return false;
  const site = Object.keys(SISTERS).find((s) => under(p.hostname, s));
  return site !== undefined && SISTERS[site].some((s) => under(u.hostname, s));
}

export type Cookie = { url: string; name: string; value: string; domain?: string; path?: string; secure: true; httpOnly: boolean; sameSite: 'no_restriction'; expirationDate?: number };
/** A Set-Cookie line that is meant for pages of other sites too, or null. */
export function readCookie(url: string, line: string, now = Date.now()): Cookie | null {
  const [pair, ...rest] = line.split(';'), at = pair.indexOf('='); if (at < 1) return null;
  const has = new Map(rest.map((p) => { const i = p.indexOf('='); return [(i < 0 ? p : p.slice(0, i)).trim().toLowerCase(), i < 0 ? '' : p.slice(i + 1).trim()]; }));
  if (!has.has('secure') || has.get('samesite')?.toLowerCase() !== 'none' || has.has('partitioned')) return null;
  const age = Number(has.get('max-age') || NaN), ends = Number.isFinite(age) ? now + age * 1000 : Date.parse(has.get('expires') ?? ''), path = has.get('path');
  return { url, name: pair.slice(0, at).trim(), value: pair.slice(at + 1).trim(), ...(has.get('domain') ? { domain: has.get('domain') } : {}), ...(path?.startsWith('/') ? { path } : {}),
    secure: true, httpOnly: has.has('httponly'), sameSite: 'no_restriction', ...(Number.isNaN(ends) ? {} : { expirationDate: ends / 1000 }) };
}
