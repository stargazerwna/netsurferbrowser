// Companies that follow people from site to site. Their own sites still work: only requests from other sites are blocked. The list of the Android version.
import { parse } from './address.ts';
const HOSTS = new Set(('2mdn.net 2o7.net 33across.com adform.net adnxs.com adroll.com adsafeprotected.com adsrvr.org adsymptotic.com adtechus.com advertising.com agkn.com amazon-adsystem.com amplitude.com app-measurement.com bidswitch.net bluekai.com '
  + 'branch.io casalemedia.com chartbeat.com chartbeat.net clarity.ms contextweb.com crazyegg.com criteo.com criteo.net crwdcntrl.net demdex.net dotomi.com doubleclick.net doubleverify.com everesttech.net exelator.com eyeota.net '
  + 'fullstory.com google-analytics.com googleadservices.com googlesyndication.com gemius.pl heapanalytics.com hotjar.com hotjar.io id5-sync.com krxd.net lijit.com liveramp.com mathtag.com mixpanel.com moatads.com mookie1.com '
  + 'mouseflow.com nr-data.net omtrdc.net openx.net outbrain.com pubmatic.com quantserve.com quantcount.com rfihub.com rlcdn.com rubiconproject.com scorecardresearch.com segment.io serving-sys.com sharethrough.com '
  + 'simpli.fi sitescout.com smartadserver.com taboola.com tapad.com teads.tv tribalfusion.com turn.com yieldmo.com zemanta.com zeotap.com connect.facebook.net analytics.tiktok.com analytics.twitter.com ads-twitter.com bat.bing.com '
  + 'px.ads.linkedin.com snap.licdn.com ct.pinterest.com tr.snapchat.com mc.yandex.ru ads.yahoo.com analytics.yahoo.com').split(' '));
const SHARED = new Set(['co', 'com', 'org', 'net', 'gov', 'edu', 'ac', 'gr']);
/** The registered name of a host, near enough without the public suffix list. */
export function site(host: string) { const p = host.split('.'); return p.slice(p.length > 2 && p[p.length - 1].length === 2 && SHARED.has(p[p.length - 2]) ? -3 : -2).join('.'); }
export const thirdParty = (url: string, page: string) => { const a = parse(url)?.hostname, b = parse(page)?.hostname; return Boolean(a && b && site(a) !== site(b)); };
export function blocks(url: string, page: string): boolean {
  const host = parse(url)?.hostname; if (!host) return false;
  for (let h = host; h.includes('.'); h = h.slice(h.indexOf('.') + 1)) if (HOSTS.has(h)) { const from = parse(page)?.hostname ?? ''; return from !== '' && from !== h && !from.endsWith('.' + h) && site(from) !== site(host); }
  return false;
}
