import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { INTERNAL, START, isNear, isPrivateIp, nicAllowed, parseNic, resolve, searchUrl, toDisplay } from '../src/core/address.ts';
import { FOLDER, History, bookmark, decodeText, parseBookmarkHtml, parseBookmarks, parseLegacyHistory, parseLinks, writeBookmarkHtml, writeBookmarks, writeLinks } from '../src/core/files.ts';
import { Lang } from '../src/core/lang.ts';
import { Pages } from '../src/core/pages.ts';
import { defaults, fixSession, fixSettings, newer } from '../src/core/settings.ts';
import { BUILT_IN, contrast, fixTheme, parseRgb, readTheme, windowVars, writeTheme } from '../src/core/theme.ts';
import { BUILT_IN_LINKS, readStartLinks } from '../src/core/startlinks.ts';
import { isSister, readCookie } from '../src/core/sisters.ts';
import { clean, skip } from '../src/core/links.ts';
import { blocks, thirdParty } from '../src/core/trackers.ts';
import { errorKind } from '../src/core/errors.ts';

const fixture = (n: string) => readFileSync(new URL(`../../tests/NetSurfer.Tests/Fixtures/${n}`, import.meta.url));
const read = (n: string) => readFileSync(new URL(n.includes('desktop') ? `../lang/${n}` : `../../src/NetSurfer.Core/Lang/${n}`, import.meta.url), 'utf8');

test('the Location box', () => {
  const is = (t: string, kind: string, value: string, fall?: boolean) => { const a = resolve(t); assert.equal(a.kind, kind, t); assert.equal(a.value, value, t); if (fall !== undefined) assert.equal(a.canFallBack ?? false, fall, t); };
  is('', 'navigate', START); is('example.com', 'navigate', 'https://example.com', true); is('http://a.gr/x', 'navigate', 'http://a.gr/x', false); is('localhost:8080', 'navigate', 'http://localhost:8080', false); is('192.168.1.1', 'navigate', 'http://192.168.1.1', false);
  is('1.2', 'search', '1.2'); is('what is new', 'search', 'what is new'); is('καιρός', 'search', 'καιρός'); is('παράδειγμα.gr/α', 'navigate', 'https://παράδειγμα.gr/α', true); is('javascript:alert(1)', 'search', 'javascript:alert(1)'); is('data:text/html,x', 'search', 'data:text/html,x');
  is('netsurfer:about', 'navigate', INTERNAL + 'about'); is('?', 'searchMode', ''); is('? cats', 'search', 'cats'); is('nic:nav.home', 'command', 'nic:nav.home'); is('/home/leo/a b.html', 'navigate', 'file:///home/leo/a%20b.html'); is('user@example.com', 'search', 'user@example.com');
  assert.equal(toDisplay(START), 'netsurfer:start'); assert.equal(searchUrl('Google', 'a&b'), 'https://www.google.com/search?q=a%26b');
});
test('internal commands', () => {
  assert.deepEqual(parseNic('nic:surf.to(https://A.com/B)'), { command: 'surf.to', target: 'https://A.com/B' });
  assert.ok(!nicAllowed(parseNic('nic:surf.shell(rm)')!, 'user')); assert.ok(!nicAllowed(parseNic('nic:history.remove(x)')!, 'web')); assert.ok(!nicAllowed(parseNic('nic:site.set(x)')!, 'web')); assert.ok(!nicAllowed(parseNic('nic:download.open(1)')!, 'web'));
  assert.ok(!nicAllowed(parseNic('nic:surf.to(file:///etc/passwd)')!, 'web')); assert.ok(nicAllowed(parseNic('nic:surf.to(https://a.gr/)')!, 'web'));
});
test('files of NetSurfer III', () => {
  const b = parseBookmarks(decodeText(fixture('nsbmk_NetSurfer.csr'))), l = parseLinks(decodeText(fixture('nslnk_NetSurfer.csr'))), h = parseLegacyHistory(fixture('nsh_Default.dat'));
  assert.ok(b.length > 1 && l.length > 1 && h.length > 0); assert.ok(h.every((e) => /^20\d\d-/.test(e.LastVisit)), JSON.stringify(h[0]));
  assert.deepEqual(parseBookmarks(writeBookmarks(b, 'Leo')), b); assert.deepEqual(parseLinks(writeLinks(l, 'Leo')), l); assert.throws(() => parseBookmarks('format=ndf4'));
});
test('bookmark HTML', () => {
  const b = [bookmark('Φάκελος & "co"', FOLDER), bookmark('A <b>', 'https://a.gr/?x=1&y=2', 2, 'note'), bookmark('B', 'https://b.gr/')];
  assert.deepEqual(parseBookmarkHtml(writeBookmarkHtml(b, 'x')), b); assert.equal(parseBookmarkHtml('<dl><a href="javascript:x">x</a></dl>').length, 0);
});
test('history', () => {
  const h = new History(null), day = 86400000, now = new Date(); h.visit('https://a.gr/#x', 'Alpha', new Date(+now - 40 * day)); h.visit('https://b.gr/', 'Βήτα', now); h.visit(START, 'no'); h.visit('https://b.gr/#2', '', now);
  assert.equal(h.size, 2); assert.equal(h.find('https://b.gr/')!.Count, 2); assert.equal(h.search('βήτα').length, 1); h.expire(30); assert.equal(h.size, 1); h.expire(0); assert.equal(h.size, 0);
});
test('themes can be read', () => {
  for (const t of BUILT_IN) for (const page of [null, '#ffee00', '#000000']) { const v = windowVars(t, page); assert.ok(contrast(parseRgb(v.text)!, parseRgb(v.surface)!) >= 4.5, t.Name); assert.ok(contrast(parseRgb(v.bartext)!, parseRgb(v.back)!) >= 4.5, `${t.Name} ${page}`); }
  const t = fixTheme({ Name: 'x\u0000', Back: 'url(evil)', Picture: '../../x.png', Radius: 99 }); assert.equal(t.Name, 'x'); assert.match(t.Back, /^#[0-9a-f]{6}$/); assert.equal(t.Picture, ''); assert.equal(t.Radius, 14); assert.equal(readTheme(writeTheme(BUILT_IN[5])).Accent, BUILT_IN[5].Accent); assert.throws(() => readTheme('{}'));
});
test('settings changed by hand', () => {
  const s = fixSettings({ HistoryDays: 'x', Theme: 5, WebPanels: ['javascript:1', 'https://a.gr/'], Window: [1], Session: { Tabs: [{ Url: 'https://a/', Group: 0 }, { Url: 'https://b/', Group: 9 }, null, { Url: 'https://c/', Group: 0 }], Groups: [{ Colour: 99 }], Active: 3 } }, 'el');
  assert.equal(s.Language, 'el'); assert.equal(s.HistoryDays, 30); assert.deepEqual(s.WebPanels, ['https://a.gr/']); assert.deepEqual(s.Session.Tabs.map((t) => t.Url), ['https://a/', 'https://c/', 'https://b/']); assert.equal(s.Session.Active, 1); assert.equal(fixSession(null).Active, -1);
  assert.ok(newer('4.3.10', '4.3.9')); assert.ok(!newer('4.3', '4.3.0'));
});
test('trackers', () => {
  assert.ok(blocks('https://www.google-analytics.com/a.js', 'https://news.gr/')); assert.ok(!blocks('https://www.hotjar.com/', 'https://help.hotjar.com/')); assert.ok(!blocks('https://news.gr/a', 'https://news.gr/')); assert.ok(thirdParty('https://a.com.gr/', 'https://b.com.gr/')); assert.ok(!thirdParty('https://a.b.gr/', 'https://b.gr/'));
});
test('links without tracking', () => {
  assert.equal(clean('https://a.gr/x?utm_source=1&b=%20+2&fbclid=3&gad_source=1&srsltid=x#utm_x'), 'https://a.gr/x?b=%20+2#utm_x'); assert.equal(clean('https://a.gr/?gclid=1'), 'https://a.gr/'); for (const u of ['https://a.gr/?a=&b', 'https://a.gr/?', 'netsurfer:start', 'https://a.gr/#?utm_source=1']) assert.equal(clean(u), u);
  const to = 'https://news.gr/a?b=1', e = encodeURIComponent(to);
  for (const u of ['https://www.google.com/url?sa=t&url=', 'https://www.google.com.gr/url?q=', 'https://l.facebook.com/l.php?h=x&u=', 'https://out.reddit.com/t3_x?url=', 'https://duckduckgo.com/l/?uddg=', `https://l.instagram.com/?u=${encodeURIComponent('https://www.youtube.com/redirect?q=')}`]) assert.equal(skip(u + (u.includes('%3Fq') ? encodeURIComponent(e) : e)), to, u);
  assert.equal(skip('https://www.bing.com/ck/a?u=a1' + Buffer.from(to).toString('base64url')), to); for (const u of ['https://www.google.com/url?q=javascript:1', 'https://a.gr/url?q=' + e, 'https://www.google.com/search?q=' + e, 'https://www.google.com/url?q=nonsense']) assert.equal(skip(u), u);
});
test('sites that belong together', () => {
  for (const [p, u, yes] of [['https://drive.google.com/x', 'https://doc-0.googleusercontent.com/a', true], ['https://teams.microsoft.com/', 'https://login.microsoftonline.com/', true], ['https://news.gr/', 'https://doc-0.googleusercontent.com/a', false], ['https://notgoogle.com/', 'https://a.googleusercontent.com/', false], ['https://drive.google.com/', 'https://ads.doubleclick.net/', false], ['http://drive.google.com/', 'https://a.googleusercontent.com/', false]] as const) assert.equal(isSister(p, u), yes, p + u);
  assert.deepEqual(readCookie('https://a.b/', 'x=1=2; Max-Age=60; Path=/p; Secure; HttpOnly; SameSite=None', 1000), { url: 'https://a.b/', name: 'x', value: '1=2', path: '/p', secure: true, httpOnly: true, sameSite: 'no_restriction', expirationDate: 61 });
  for (const l of ['x=1', 'x=1; Secure', 'x=1; Secure; SameSite=Lax', '=1; Secure; SameSite=None', 'x=1; Secure; SameSite=None; Partitioned']) assert.equal(readCookie('https://a.b/', l), null, l);
});
test('links of the start page from the web site', () => {
  const S = 'https://netsurferbrowser.com/', file = (...links: unknown[]) => JSON.stringify({ links }), urls = (...links: unknown[]) => readStartLinks(file(...links))?.map((l) => l.url) ?? null;
  assert.deepEqual(readStartLinks(file(...BUILT_IN_LINKS)), BUILT_IN_LINKS); assert.deepEqual(readStartLinks(file({ en: 'News', url: S + 'news', more: 1 })), [{ en: 'News', el: 'News', url: S + 'news' }]);
  for (const url of ['http://netsurferbrowser.com/', 'https://www.netsurferbrowser.com/', 'https://netsurferbrowser.com.evil.gr/', 'https://netsurferbrowser.com:444/', 'https://netsurferbrowser.com:443/', 'https://a@netsurferbrowser.com/', 'https://netsurferbrowser.com@evil.gr/', 'javascript:1', '/mail/', 'https://netsurferbrowser.com\\@evil.gr/', 5]) assert.equal(urls({ en: 'x', url }), null, String(url));
  for (const en of ['', '  ', 'x'.repeat(41), 'a\u202eb', 'a\nb', 'a\u200bb', 5, null, undefined]) assert.deepEqual(urls({ en, url: S + 'a' }, { en: 'ok', url: S + 'b' }), [S + 'b'], String(en)); assert.equal(urls({ en: 'ok', el: '', url: S }), null);
  assert.equal(urls(...Array.from({ length: 12 }, (_, i) => ({ en: 'x', url: S + i })))!.length, 8); assert.deepEqual(urls({ en: 'x', url: S + 'a' }, { en: 'y', url: S + 'a' }), [S + 'a']);
  for (const t of ['', '{', 'null', '[]', '{"links":{}}', file(), file(null, 1), file(...BUILT_IN_LINKS).padEnd(16385)]) assert.equal(readStartLinks(t), null, t.slice(0, 20)); assert.ok(readStartLinks(file(...BUILT_IN_LINKS).padEnd(16384)));
});
test('hosts that need no https', () => { for (const h of ['localhost', '192.168.1.1', '169.254.1.1', '[fe80::1]', '[::1]', 'printer', 'nas.local', 'tv.home', '[fd12:3456::1]']) assert.ok(isNear(h), h); for (const h of ['a.gr', '8.8.8.8', 'local.gr', 'fd.gr', '[2001:db8::1]', '169.254.evil.gr']) assert.ok(!isNear(h), h); assert.ok(isPrivateIp('10.1.1.1') && isPrivateIp('fe80::1') && !isPrivateIp('8.8.8.8') && !isPrivateIp('2001:db8::1') && !isPrivateIp('fd.gr')); });
test('the protections are on, also for settings from before them', () => { for (const s of [fixSettings({}, 'en'), fixSettings({ StrictTracking: false }, 'en')]) assert.ok(s.BlockAds && s.BlockOtherCookies && s.HttpsFirst && s.CleanLinks && s.PrivacyControl); });
test('reasons of failures', () => { for (const [c, k] of [[-105, 'site'], [-106, 'offline'], [-118, 'timeout'], [-102, 'connect'], [-201, 'cert'], [-6, 'other']] as const) assert.equal(errorKind(c), k); });
test('every page, in both languages and looks', () => {
  for (const code of ['en', 'el']) for (const theme of [BUILT_IN[1], BUILT_IN[9]]) {
    const lang = new Lang(code, read), h = new History(null); h.visit('https://q.gr/"><script>', '<img src=x onerror=1>');
    const p = new Pages({ lang, settings: defaults(code), history: h, bookmarks: [bookmark('<b>', 'https://a.gr/')], links: [{ name: '<i>', url: 'https://b.gr/', tip: '' }], startLinks: [{ en: '<x>', el: '<x>', url: 'https://netsurferbrowser.com/?"<t>' }], downloads: [{ id: 1, name: '<x>', path: '/x', url: '', state: 'progressing', got: 5, total: 10 }], theme, user: 'Leo', version: '4.3.3', chromium: '144', mac: false, info: { url: 'https://a.gr/', title: '<t>', security: 's', origin: 'https://a.gr', allowed: { Camera: true } }, original: () => '# x' });
    for (const n of ['start', 'history', 'bookmarks', 'downloads', 'info', 'help', 'about', 'license', 'notices', 'releases']) { const html = p.render(INTERNAL + n)!; assert.ok(html, n); assert.ok(!/<script|<img src=x|<x>|<t>/.test(html), n); assert.ok(!/>(?:x\.|f0|mstb)\w|"(?:x\.|f0|mstb)\w/.test(html), `${n}: a text is missing`); }
    for (const e of ['other', 'internal', 'site', 'offline', 'connect', 'timeout', 'cert', 'crash'] as const) assert.ok(!/>x\./.test(p.errorPage('https://a.gr/', e)));
    assert.equal(p.render(INTERNAL + 'nothing'), null);
  }
  // Both languages have the same texts.
  const [en, el] = ['en', 'el'].map((c) => read(`${c}-desktop.txt`).split('\n').filter((l) => /^x\./.test(l)).map((l) => l.split('=')[0]).sort()); assert.deepEqual(el, en);
});
