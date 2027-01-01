// The built-in pages, served from netsurfer://app/. They contain no scripts: buttons are links with nic: commands. After Pages.cs of the Windows version.
import { INTERNAL, START, isInternal, isSafeToStore, isWeb, parse, toDisplay } from './address.ts';
import { type Bookmark, type History, type Link, escape as E, isFolder, isSeparator } from './files.ts';
import type { Lang } from './lang.ts';
import type { Settings } from './settings.ts';
import { type Theme, pageCss } from './theme.ts';

export const CSP = "default-src 'none'; style-src 'unsafe-inline'; img-src 'self' data:; form-action 'self'; base-uri 'none'; frame-ancestors 'none'";
import { BUILT_IN_LINKS, type StartLink } from './startlinks.ts';
export const SUPPORT = 'https://netsurferbrowser.com/donate/';
export const SITE_NAMES = ['Geolocation', 'Camera', 'Microphone', 'Notifications', 'ClipboardRead', 'FileReadWrite', 'MidiSystemExclusiveMessages', 'WindowManagement'] as const;
export type SiteName = (typeof SITE_NAMES)[number] | 'Protection' | 'Plain';
export type PageInfo = { url: string; title: string; security: string; origin: string | null; allowed: Partial<Record<SiteName, boolean>> };
export type Download = { id: number; name: string; path: string; url: string; state: 'progressing' | 'completed' | 'cancelled' | 'interrupted'; got: number; total: number };
export type LoadError = 'other' | 'internal' | 'site' | 'offline' | 'connect' | 'timeout' | 'cert' | 'crash' | 'plain';
export type Context = {
  lang: Lang; settings: Settings; history: History; bookmarks: Bookmark[]; links: Link[]; downloads: Download[]; theme: Theme; user: string; version: string; chromium: string; mac: boolean;
  info?: PageInfo | null; startLinks?: StartLink[]; isPrivate?: boolean; original: (name: 'gohome.htm' | 'LICENSE.md' | 'notices.txt') => string;
};

const OLD_BARS = (() => {
  const arrow = (where: string, points: string) => `\n::-webkit-scrollbar-button:single-button:${where} { display: block; background: #d4d0c8 url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 16 16'%3E%3Cpath d='${points}'/%3E%3C/svg%3E") center / 100% no-repeat; }`;
  return '\n::-webkit-scrollbar { width: 16px; height: 16px; } ::-webkit-scrollbar-track { background: #eae8e3; } ::-webkit-scrollbar-corner { background: #d4d0c8; } ::-webkit-scrollbar-thumb, ::-webkit-scrollbar-button:single-button { background-color: #d4d0c8; border: 1px solid; border-color: #d4d0c8 #404040 #404040 #d4d0c8; box-shadow: inset 1px 1px #fff, inset -1px -1px #808080; }'
    + arrow('vertical:decrement', 'M4 10h8L8 6z') + arrow('vertical:increment', 'M4 6h8l-4 4z') + arrow('horizontal:decrement', 'M10 4v8L6 8z') + arrow('horizontal:increment', 'M6 4v8l4-4z');
})();
const SITE_CSS = `
  .site { width: 100%; border-collapse: collapse; } .site th { text-align: left; font-weight: normal; padding: 5px 6px 5px 0; } .site td { text-align: right; white-space: nowrap; padding: 5px 0; }
  .site a, .site b { display: inline-block; padding: 1px 6px; } .site b { background: var(--link); color: var(--bg); border-radius: var(--r); }`;
const MESSAGE_CSS = `
  main { max-width: 620px; margin: 12vh auto 0; } main > img { display: block; margin-left: -12px; } h1 { font-size: 26px; line-height: 1.25; margin: 14px 0; }
  p { margin: 14px 0; } .again { display: inline-block; margin-right: 14px; padding: 8px 18px; font-weight: bold; border: 1px solid var(--btnline); border-radius: var(--r); background: var(--btn); color: var(--btnfg); }
  .again:hover { background: var(--btnhot); color: var(--btnfg); text-decoration: none; } footer { margin-top: 48px; padding-top: 12px; border-top: 1px solid var(--line); }`;

const nic = (command: string, target: string | number) => `nic:${command}(${encodeURIComponent(String(target))})`;
const anchor = (url: string, text: string, tip = url) => (isSafeToStore(url) ? `<a href="${E(url)}" title="${E(tip || url)}">${E(text || url)}</a>` : E(text));

export const searchFrom = (url: string) => { const u = isInternal(url) ? parse(url) : null; return u?.pathname === '/go' ? (u.searchParams.get('q') ?? '') : null; };

export class Pages {
  private readonly c: Context;
  constructor(c: Context) { this.c = c; }
  private t = (key: string, ...v: (string | number)[]) => E(this.c.lang.plain(key, ...v));
  /** NetSurfer's own links, which the web site can change. */
  private get ours() { const el = this.c.lang.code === 'el'; return (this.c.startLinks ?? BUILT_IN_LINKS).map((l) => `<a href="${E(l.url)}">${E(el ? l.el : l.en)}</a>`); }
  private get privacy() { return `<section class=private><h2>${this.t('x.d.private.t')}</h2><p>${this.t('x.d.private.x')}</p></section>`; }
  private get support() { return `<a href="${SUPPORT}">${this.t('x.support')}</a>`; }
  private date(iso: string, o: Intl.DateTimeFormatOptions) { return new Date(iso).toLocaleString(this.c.lang.code === 'el' ? 'el-GR' : 'en-GB', o); }

  /** Null for an address that has no page. */
  render(url: string): string | null {
    const u = parse(url); if (!u) return null;
    switch (u.pathname.replace(/^\/+|\/+$/g, '').toLowerCase()) {
      case '': case 'start': return this.c.theme.Classic ? this.classicStart() : this.start();
      case 'blank': return '<!DOCTYPE html><title></title>';
      case 'history': return this.historyPage(u.searchParams.get('q') ?? '');
      case 'bookmarks': return this.bookmarksPage();
      case 'downloads': return this.downloadsPage();
      case 'info': return this.infoPage();
      case 'help': return this.helpPage();
      case 'about': return this.aboutPage();
      case 'license': return this.licensePage();
      case 'notices': return this.shell('THIRD-PARTY-NOTICES', `<pre lang=en>${E(this.c.original('notices.txt'))}</pre>`, 'pre { white-space: pre-wrap; }');
      case 'gohome': return this.c.original('gohome.htm');
      case 'releases': return this.releasesPage();
      default: return null;
    }
  }

  private shell(title: string, body: string, css = ''): string {
    const { theme, lang } = this.c;
    return `<!DOCTYPE html>
<html lang="${lang.code}"><head><meta charset="utf-8"><title>${title}</title><meta name="viewport" content="width=device-width">
<style>
:root { ${pageCss(theme)}${theme.Classic ? '' : ' scrollbar-color: var(--bar) var(--barbg);'} }${theme.Classic ? OLD_BARS : ''}
body { margin: 0; padding: 14px 16px; background: var(--bg); color: var(--fg); font: var(--font); overflow-wrap: anywhere; }
a { color: var(--link); text-decoration: none; } a:hover { color: var(--hover); text-decoration: underline; }
a:focus-visible, input:focus-visible, button:focus-visible, summary:focus-visible { outline: 2px solid var(--focus); outline-offset: 1px; }
h1 { font-size: 20px; margin: 0 0 12px; } h2 { font-size: 14px; margin: 18px 0 6px; border-bottom: 1px solid var(--line); }
ul, ol { margin: 0; padding-left: 22px; } li { margin: 3px 0; }
small, .dim { color: var(--dim); }
input { font: inherit; padding: 6px 8px; border: 1px solid var(--fieldline); border-radius: var(--r); background: var(--field); color: var(--fieldfg); min-width: 0; }
button { font: inherit; font-weight: bold; padding: 6px 14px; border: 1px solid var(--btnline); border-radius: var(--r); background: var(--btn); color: var(--btnfg); cursor: pointer; } button:hover { background: var(--btnhot); }
${css}
</style></head><body>
${body}
</body></html>`;
  }

  /** Shown when a page can't be loaded. It has no right to NetSurfer's pictures, so the logo comes inside it. */
  errorPage(url: string, error: LoadError, logo = '/asset/netsurfer.webp'): string {
    if (url.startsWith('file:') && error === 'other') return this.message('x.err.file', url, logo);
    if (error === 'cert') return this.message('x.d.cert', url, logo);
    if (error === 'plain') return this.message('x.d.plain', url, logo, `<a href="${E(nic('surf.plain', url))}">${this.t('x.d.plain.go')}</a> &nbsp; `);
    if (error === 'crash') return this.shell('NetSurfer', `<main><img src="${logo}" alt="" width=120 height=120><h1>${this.t('x.crashed')}</h1></main>`, MESSAGE_CSS);
    return this.message(`x.err.${error}`, url, logo);
  }
  private message(key: string, url: string, logo: string, more = '') {
    const again = isWeb(url) ? `<a class=again href="${E(url)}">${this.t('x.err.again')}</a>` : '';
    return this.shell(this.t(key + '.t'), `<main><img src="${logo}" alt="" width=120 height=120><h1>${this.t(key + '.t')}</h1><p>${this.t(key)}</p><p class=dim>${E(toDisplay(url))}</p>
<p>${again} ${more}<a href="${START}">${this.t('x.err.start')}</a></p><footer class=dim>NetSurfer Browser</footer></main>`, MESSAGE_CSS);
  }

  /** A search box over tiles for the user's own pages. */
  private start(): string {
    const { history, bookmarks, links, theme, settings } = this.c, seen = new Set<string>();
    const pages = [...links.map((l) => ({ url: l.url, title: l.name, tip: l.tip })), ...bookmarks.filter((b) => !isFolder(b) && !isSeparator(b)).map((b) => ({ url: b.url, title: b.title, tip: b.comment }))]
      .filter((x) => { const k = x.url.replace(/\/$/, ''); return isWeb(x.url) && !seen.has(k) && seen.add(k); }).slice(0, 18);
    const tile = (p: { url: string; title: string; tip: string }) => { const host = parse(p.url)!.host; return `<a class=tile href="${E(p.url)}" title="${E(p.tip || p.url)}"><img src="/icon/${encodeURIComponent(host)}" alt="" width=32 height=32><span>${E(p.title || host)}</span></a>`; };
    const recent = history.newest.slice(0, 6).map((e) => `<li>${anchor(e.Url, e.Title)} <small>${E(parse(e.Url)?.host ?? '')}</small></li>`);
    return this.shell('NetSurfer', `<main><header><img src="/asset/netsurfer.webp" alt="NetSurfer" width=150 height=150></header>
<form action="/go"><input name=q autofocus autocomplete=off aria-label="${this.t('x.startBox')}" placeholder="${this.t('x.startBox')}"><button>GoNet!</button></form>
<p class=dim>${this.t('x.searchWith', settings.SearchEngine)}</p>
<nav class=tiles aria-label="${this.t('f0mnuBmk0')}">${pages.map(tile).join('')}</nav>
<nav class=ours aria-label=NetSurfer>${this.ours.join('')}</nav>
${this.c.isPrivate ? this.privacy : recent.length ? `<section><h2>${this.t('x.recent')}</h2><ul>${recent.join('')}</ul><p><a href="/history">${this.t('x.all')}</a></p></section>` : ''}
</main>`, `
${theme.Picture ? 'body { background: var(--bg) url(/theme-picture) center / cover fixed; } main { background: color-mix(in srgb, var(--bg) 82%, transparent); padding: 24px; border-radius: calc(var(--r) * 2); }' : ''}
main { box-sizing: border-box; max-width: 860px; margin: 6vh auto 0; } header { text-align: center; }
form { display: flex; gap: 8px; max-width: 620px; margin: 14px auto 0; } form input { flex: 1; font-size: 16px; padding: 10px 16px; } .dim { text-align: center; margin: 8px 0 28px; }
.tiles { display: grid; grid-template-columns: repeat(auto-fill, minmax(118px, 1fr)); gap: 12px; }
.tile { display: flex; flex-direction: column; align-items: center; gap: 10px; padding: 18px 10px 12px; background: var(--card); color: var(--fg); border: 1px solid transparent; border-radius: calc(var(--r) * 1.4); }
.tile:hover { text-decoration: none; color: var(--fg); border-color: var(--btn); } .tile img { border-radius: 6px; }
.tile span { max-width: 100%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-size: 13px; }
.ours { display: flex; flex-wrap: wrap; justify-content: center; gap: 8px 24px; margin: 24px 0 8px; font-size: 13px; }
section { margin: 30px 0 20px; } .private { max-width: 620px; margin: 30px auto 20px; padding: 14px 18px; box-sizing: border-box; background: var(--card); border-left: 4px solid #7c3aed; border-radius: var(--r); } .private h2 { border: 0; margin: 0 0 6px; font-size: 16px; } .private p { margin: 0; } section ul { list-style: none; padding: 0; } li { margin: 6px 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; } small { margin-left: 8px; }`);
  }

  /** Arranged like the first page of NetSurfer2000: a sand-coloured strip, a sea-blue column and the big picture. */
  private classicStart(): string {
    const { history, bookmarks, settings } = this.c;
    const recent = history.newest.slice(0, 8).map((e) => `<li>${anchor(e.Url, e.Title)}</li>`);
    const marks = bookmarks.filter((b) => !isFolder(b) && !isSeparator(b)).slice(0, 8).map((b) => `<li>${anchor(b.url, b.title, b.comment)}</li>`);
    const box = (title: string, items: string[], none: string, more: string) => `<section><h2>${title}</h2>${items.length ? `<ul>${items.join('')}</ul>` : `<p class=dim>${none}</p>`}<p><a href="${more}">${this.t('x.all')}</a></p></section>`;
    return this.shell('NetSurfer', `<header><b>&#123;${this.t('x.welcome')}&#125;</b> == [ <a href="/help">${this.t('f0mnuView17')}</a> | <a href="/releases">${this.t('f0mnuHelp2')}</a> | <a href="/about">${this.t('x.about')}</a> | ${this.ours.join(' | ')} ]</header>
<main><aside><img src="/asset/cyber.gif" alt="" width=100 height=100>
${box(this.t('f0mnuBmk0'), marks, this.t('x.noBookmarks'), '/bookmarks')}${this.c.isPrivate ? this.privacy : box(this.t('x.recent'), recent, this.t('x.noHistory'), '/history')}
</aside><article><img src="/asset/netsurfer.webp" alt="NetSurfer" width=230 height=230>
<form action="/go"><input name=q autofocus autocomplete=off aria-label="${this.t('x.startBox')}" placeholder="${this.t('x.startBox')}"><button>GoNet!</button></form>
<p>${this.t('x.searchWith', settings.SearchEngine)}</p></article></main>`, `
html { height: 100%; } body { min-height: 100%; box-sizing: border-box; padding: 0; display: flex; flex-direction: column; }
header { background: #d8cc98; color: #330066; padding: 3px 4px; } header a { color: #0000a0; text-decoration: underline; }
main { flex: 1; display: flex; }
aside { box-sizing: border-box; width: 240px; flex: none; padding: 6px 10px 16px; background: #006698; color: #fff; } aside h2 { border-color: #7fc0dc; } aside a, aside .dim { color: #fff; } aside a:hover { color: #ffe9a0; }
aside ul { padding-left: 18px; } aside li { list-style: disc; }
article { flex: 1; min-width: 0; box-sizing: border-box; padding: 5vh 24px 24px; text-align: center; color: #1c1c50;
  background: radial-gradient(circle at 50% 32%, #fffd 0, #fff0 34%), repeating-conic-gradient(from 8deg at 50% 32%, #fff3 0 1.2deg, #fff0 1.2deg 19deg, #2338c833 23deg 27deg, #fff0 33deg), repeating-radial-gradient(circle at -12% 118%, #fff0 0 60px, #ffffff66 64px, #6f748a55 70px, #fff0 84px 130px), linear-gradient(135deg, #4c6ee6, #a9adc4 38%, #8f95d6 62%, #eceef6); }
form { display: flex; max-width: 560px; margin: 24px auto 8px; } form input { flex: 1; font-size: 15px; } button { border-radius: 0; }
@media (max-width: 620px) { main { flex-direction: column-reverse; } aside { width: auto; } }`);
  }

  private historyPage(search: string): string {
    const { history, user } = this.c, entries = (search ? history.search(search) : history.newest).slice(0, 500);
    let s = `<h1>${this.t('x.historyFor')} ${E(user)}</h1><form action="/history"><input name=q value="${E(search)}" aria-label="${this.t('x.searchHistory')}" placeholder="${this.t('x.searchHistory')}"> <button>${this.t('mstb11')}</button></form>`;
    if (!entries.length) s += `<p>${this.t('x.noHistory')}</p>`;
    let day = '';
    for (const e of entries) {
      const d = this.date(e.LastVisit, { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });
      if (d !== day) { s += `${day ? '</ul>' : ''}<h2>${E(d)}</h2><ul>`; day = d; }
      s += `<li>${anchor(e.Url, e.Title)} <small>${this.date(e.LastVisit, { hour: '2-digit', minute: '2-digit', hour12: false })}</small> <a class=x href="${E(nic('history.remove', e.Url))}" title="${this.t('x.remove')}" aria-label="${this.t('x.remove')}: ${E(e.Title)}">&#215;</a></li>`;
    }
    return this.shell(this.t('mstb17'), s + (day ? '</ul>' : ''), 'li { list-style: square; } .x { padding: 0 6px; }');
  }

  private bookmarksPage(): string {
    const { bookmarks, user } = this.c;
    let s = `<h1>${this.t('x.bookmarksFor')} ${E(user)}</h1>${bookmarks.length ? '' : `<p>${this.t('x.noBookmarks')}</p>`}<ul>`, level = 1;
    for (const b of bookmarks) {
      for (; level > b.level; level--) s += '</ul></details></li>';
      if (isFolder(b)) { s += `<li class=f><details open><summary title="${E(b.comment)}">${E(b.title)}</summary><ul>`; level = b.level + 1; }
      else if (isSeparator(b)) s += `<li class=s>${b.title ? E(b.title) : '<hr>'}</li>`;
      else s += `<li>${anchor(b.url, b.title, b.comment)}</li>`;
    }
    for (; level > 1; level--) s += '</ul></details></li>';
    return this.shell(this.t('f0mnuBmk0'), s + '</ul>', `li { list-style-image: url(/asset/star_small.png); } li.f { list-style-image: url(/asset/folder.png); } li.s { list-style: none; }
summary { cursor: pointer; font-weight: bold; } hr { border: 0; border-top: 1px solid var(--line); }`);
  }

  private downloadsPage(): string {
    const { downloads } = this.c, size = (n: number) => (n < 1e6 ? `${Math.ceil(n / 1e3)} KB` : `${(n / 1e6).toFixed(1)} MB`);
    let s = `<h1>${this.t('x.downloads')}</h1>`;
    if (!downloads.length) s += `<p class=dim>${this.t('x.d.noDownloads')}</p>`;
    s += '<ul>';
    for (const d of downloads) {
      const state = d.state === 'progressing' ? (d.total ? `${Math.floor((d.got / d.total) * 100)} %, ${size(d.got)} / ${size(d.total)}` : size(d.got)) : d.state === 'completed' ? size(d.got) : this.t(`x.d.${d.state}`);
      const act = d.state === 'progressing' ? `<a href="${nic('download.cancel', d.id)}">${this.t('x.cancel')}</a>` : d.state === 'completed' ? `<a href="${nic('download.show', d.id)}">${this.t('x.d.show')}</a>` : '';
      s += `<li>${d.state === 'completed' ? `<a href="${nic('download.open', d.id)}"><b>${E(d.name)}</b></a>` : `<b>${E(d.name)}</b>`}<br><small>${state}</small> ${act}${d.state === 'progressing' && d.total ? `<progress max=${d.total} value=${d.got}></progress>` : ''}</li>`;
    }
    s += '</ul>';
    if (downloads.some((d) => d.state !== 'progressing')) s += `<p><a href="nic:download.clear">${this.t('x.d.clear')}</a></p>`;
    return this.shell(this.t('x.downloads'), s, 'ul { list-style: none; padding: 0; } li { margin: 12px 0; } progress { width: 100%; accent-color: var(--btn); }');
  }

  private infoPage(): string {
    const { theme, info: p, history } = this.c, classic = Boolean(theme.Classic);
    const links = [15, 16, 17, 18].map((n, i) => `<li><a href="nic:winfo.activate(${i + 1})">${this.t(`f0mnuView${n}`)}</a></li>`).join('');
    // The classic themes open with the page that WebInfo had in NetSurfer2000.
    let s = classic ? `<h1>${this.t('x.welcome')}</h1><p>${this.t('x.wi.intro')}</p><ol>${links}</ol>` : '';
    if (p?.url) {
      const visit = history.find(p.url);
      s += `<h2>${this.t('x.thisPage')}</h2><p><b>${E(p.title)}</b><br><small>${E(toDisplay(p.url))}</small></p><p>${E(p.security)}</p>`;
      if (visit) s += `<p class=dim>${this.t('x.visits', visit.Count, this.date(visit.FirstVisit, { dateStyle: 'short' }))}</p>`;
      if (p.origin) s += this.sitePart(p.origin, p.allowed);
    }
    if (!classic) s += `<h2>WebInfo</h2><ul>${links}</ul>`;
    return this.shell('WebInfo', s, SITE_CSS + (classic ? `
html { min-height: 100%; background: radial-gradient(ellipse 60% 32% at 84% 74%, #fff 25%, #fff0), radial-gradient(ellipse 75% 24% at 12% 40%, #eaffff, #fff0), radial-gradient(ellipse 60% 22% at 72% 8%, #c9f4ff, #fff0), linear-gradient(170deg, #4fb4f6, #8fe6fb 36%, #58c4f4 66%, #b4f1fd) fixed; }
body { background: none; color: #000; } h1 { font: 19px "Times New Roman", "Liberation Serif", serif; color: #0000d0; margin: 4px 0 18px; } a { color: #000099; }
ol { margin: 20px 0; padding-left: 42px; } h2 { border-color: #2a7fb8; } .site b { background: #000099; color: #fff; } small, .dim { color: #1c2c48; }` : 'li { list-style-image: url(/asset/star_small.png); }'));
  }

  /** Every choice is a link with an internal command, because the page has no scripts. */
  private sitePart(origin: string, allowed: PageInfo['allowed']): string {
    let s = `<h2>${this.t('x.site')}</h2><p><small>${E(origin)}</small></p><table class=site>`;
    const guarded = allowed.Protection !== false;
    s += `<tr><th>${this.t('x.d.protect')}</th><td>${[true, false].map((v) => (v === guarded ? `<b>${this.t(v ? 'x.d.on' : 'x.d.off')}</b>` : `<a href="${E(nic('site.set', `Protection|${v ? 'allow' : 'block'}|${origin}`))}">${this.t(v ? 'x.d.on' : 'x.d.off')}</a>`)).join('')}</td></tr>`;
    for (const name of SITE_NAMES) {
      const now = allowed[name] === undefined ? 'ask' : allowed[name] ? 'allow' : 'block';
      s += `<tr><th>${this.t('x.site.' + name)}</th><td>${['ask', 'allow', 'block'].map((c) => (c === now ? `<b>${this.t('x.site.' + c)}</b>` : `<a href="${E(nic('site.set', `${name}|${c}|${origin}`))}">${this.t('x.site.' + c)}</a>`)).join('')}</td></tr>`;
    }
    return s + `</table><p class=dim>${this.t('x.site.reload')} <a href="nic:reload.main">${this.t('x.site.reloadNow')}</a></p><p><a href="${E(nic('site.reset', origin))}">${this.t('x.site.reset')}</a><br><a href="${E(nic('site.clear', origin))}">${this.t('x.site.clear')}</a></p>`;
  }

  private helpPage(): string {
    let s = `<h1>${this.t('f0mnuView17')}</h1><p>${this.t('x.help.intro')}</p>`;
    for (const p of ['modes', 'webinfo', 'mini', 'screens', 'skins', 'ext', 'files']) s += `<h2>${this.t(`x.help.${p}.t`)}</h2><p>${this.t(`x.help.${p}`)}</p>`;
    s += `<h2>${this.t('x.help.keys')}</h2><table>`;
    const keys: [string, string][] = [['Ctrl+T', 'x.newTab'], ['Ctrl+W', 'x.closeTab'], ['Ctrl+Shift+T', 'x.reopenTab'], ['Ctrl+N', 'f0mnuFile1'], ['Ctrl+Shift+N', 'x.newPrivate'],
      this.c.mac ? ['Ctrl+L', 'f0cboAddr_KeyPress1'] : ['Alt+D', 'f0cboAddr_KeyPress1'], ['Ctrl+D', 'f0mnuBmk1'], ['Ctrl+E', 'f0mnuBmk2'], ...(this.c.mac ? [] : [['Ctrl+L', 'f0mnuBmk3'] as [string, string]]), [this.c.mac ? 'Ctrl+Y' : 'Ctrl+H', 'f0mnuView34'],
      ['Ctrl+F', 'f0mnuEdit6'], ['F11', 'f0mnuView1'], ['F12', 'f0mnuView2'], ['Alt+Home', 'mstb9'], ['Ctrl+Shift+I', 'x.devTools']];
    for (const [k, name] of keys) s += `<tr><th>${this.c.mac ? k.replace('Ctrl', 'Cmd') : k}</th><td>${this.t(name)}</td></tr>`;
    s += `</table><h2>${this.t('x.help.nic.t')}</h2><p>${this.t('x.help.nic')}</p><p><code>nic:surf.to(https://example.com/)<br>nic:do.websearch(netsurfer)<br>nic:winfo.activate(1)<br>nic:bookmarks.addnew</code></p>`;
    return this.shell(this.t('f0mnuView17'), s, 'body { max-width: 760px; } th { text-align: left; padding: 2px 22px 2px 0; white-space: nowrap; } td { padding: 2px 0; } code { background: var(--code); border-radius: var(--r); padding: 6px; display: inline-block; }');
  }

  private aboutPage = () => this.shell(this.t('f0mnuHelp8'), `<main><img src="/asset/netsurfer.webp" alt="NetSurfer" width=170 height=170><h1>NetSurfer Browser ${E(this.c.version)}</h1>
<p>${this.t('x.about.engine', this.c.chromium)}</p><p>CyberStar Development Team<br>&copy; 1999&ndash;2027 <a href="https://nerdid.lpapadopoulos.com/">Leonidas Papadopoulos</a></p>
<p><a href="https://netsurferbrowser.com/">netsurferbrowser.com</a> &middot; <a href="/releases">${this.t('f0mnuHelp2')}</a> &middot; <a href="/license">${this.t('x.license')}</a></p><p>${this.support}</p></main>`, 'main { text-align: center; margin-top: 6vh; } h1 { margin-top: 16px; }');

  /** LICENSE.md, with the few kinds of Markdown that it uses. */
  private licensePage(): string {
    let s = '', list = false;
    const inline = (x: string) => E(x).replace(/\*\*(.+?)\*\*/g, '<b>$1</b>');
    for (const raw of this.c.original('LICENSE.md').split('\n')) {
      const line = raw.trim(), item = line.startsWith('- ');
      if (item !== list) s += item ? '<ul>' : '</ul>';
      list = item;
      if (item) s += `<li>${inline(line.slice(2))}</li>`;
      else if (line.startsWith('## ')) s += `<h2>${inline(line.slice(3))}</h2>`;
      else if (line.startsWith('# ')) s += `<h1>${inline(line.slice(2))}</h1>`;
      else if (line.startsWith('> ')) s += `<blockquote>${inline(line.slice(2))}</blockquote>`;
      else if (line === '' || line === '---') s += '<p>';
      else s += inline(line) + (raw.replace(/\r$/, '').endsWith('  ') ? '<br>' : ' ');
    }
    return this.shell(this.t('x.license'), `<main lang=en>${s}<p><a href="/notices">THIRD-PARTY-NOTICES</a></p></main>`, 'body { max-width: 760px; }');
  }

  private releasesPage(): string {
    let s = `<h1>${this.t('f0mnuHelp2')}</h1>`;
    for (const v of ['4', '31', '3']) s += `<h2>${this.t(`x.rel.${v}.t`)}</h2><ul>${this.c.lang.get(`x.rel.${v}`).split('\n').map((x) => `<li>${E(x)}</li>`).join('')}</ul>`;
    return this.shell(this.t('f0mnuHelp2'), s, 'body { max-width: 760px; }');
  }
}
export { INTERNAL };
