// What protects people on the web, in the whole program: started like app.test.mjs. Invented sites are sent to small servers on this computer.
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { existsSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { createServer } from 'node:http';
import { createServer as createSecure } from 'node:https';
import { createServer as createRaw } from 'node:net';
import { networkInterfaces, tmpdir } from 'node:os';
import { join } from 'node:path';
import { after, before, test } from 'node:test';
import { presser, start, until, wait } from './drive.mjs';

const home = mkdtempSync(join(tmpdir(), 'nsguard-')), env = { HOME: home, XDG_CONFIG_HOME: join(home, '.config') }, seen = [], sockets = new Set();
const shot = async (n) => { if (process.env.NETSURFER_SHOTS) { await wait(500); const f = join(process.env.NETSURFER_SHOTS, n + '.png'); if (process.platform === 'darwin') execFileSync('screencapture', ['-x', f]); else execFileSync('import', ['-window', 'root', f]); } };
/** This computer in its own network, in the place of a router. */
const near = Object.values(networkInterfaces()).flat().find((x) => x.family === 'IPv4' && /^(10\.|192\.168\.|172\.(1[6-9]|2\d|3[01])\.)/.test(x.address))?.address;
let a, web, other, args, servers;
const answer = (secure) => (q, r) => {
  const host = q.headers.host.split(':')[0], u = new URL(q.url, 'http://x'); seen.push({ secure, host, url: q.url, headers: q.headers });
  const page = (t, b = '') => { r.setHeader('content-type', 'text/html; charset=utf-8'); r.end(`<!doctype html><title>${t}</title><link rel=icon href="data:,"><h1>${t}</h1>${b}`); };
  if (host === 'netsurferbrowser.com' && u.pathname === '/browser/start-links.json') { r.end(JSON.stringify({ links: [{ en: 'News & more', el: 'Νέα', url: 'https://netsurferbrowser.com/news/' }, { en: 'Other', url: 'https://evil.test/' }] })); }
  else if (host === 'loop.test' && secure) { r.writeHead(302, { location: 'http://loop.test/' }); r.end(); }
  else if (u.pathname === '/putback') { if (u.search) page('putback'); else { r.writeHead(302, { location: '/putback?utm_source=x' }); r.end(); } }
  else if (u.pathname === '/frame') { r.setHeader('set-cookie', 'byheader=1; SameSite=None; Secure; Path=/'); page('frame', `<script>document.cookie = 'byscript=1; SameSite=None; Secure; Path=/'; window.found = document.cookie;</script>`); }
  else if (u.pathname === '/drive') page('drive', `<iframe src="https://doc.googleusercontent.com/first"></iframe><iframe src="https://shop.test/first"></iframe>`);
  else if (u.pathname === '/first') { r.writeHead(302, { location: '/second', 'set-cookie': 'pass=1; SameSite=None; Secure; Path=/' }); r.end(); }
  else if (u.pathname === '/framed') page('framed', `<iframe src="${other}/frame"></iframe>`);
  else if (u.pathname === '/ads') page('ads', `<p>News</p><div class="ad-banner-300">Buy!</div><img src="http://cdn.adskeeper.com/a.png"><img src="${other}/picture.png"><script>setTimeout(() => { const e = document.createElement('div'); e.className = 'ad-banner-250x600'; e.textContent = 'Late'; document.body.append(e); }, 300)</script>`);
  else page(`${secure ? 'secure' : 'plain'} ${host}`);
};
const listen = (s) => new Promise((done) => s.listen(0, '0.0.0.0', () => done(s.address().port)));
before(async () => {
  execFileSync('openssl', ['req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-days', '2', '-subj', '/CN=test', '-keyout', join(home, 'k'), '-out', join(home, 'c')], { stdio: 'ignore' });
  servers = [createServer(answer(false)), createSecure({ key: readFileSync(join(home, 'k')), cert: readFileSync(join(home, 'c')) }, answer(true)), createRaw((s) => { sockets.add(s); s.on('error', () => {}); })];
  const [http, https, silent] = await Promise.all(servers.map(listen)); web = `http://127.0.0.1:${http}`; other = `http://localhost:${http}`;
  args = ['--ignore-certificate-errors', `--host-resolver-rules=MAP port.test 127.0.0.1,MAP silent.test:443 127.0.0.1:${silent},MAP plain.test:443 127.0.0.1:39,MAP netsurferbrowser.com:443 127.0.0.1:${https},MAP *.google.com:443 127.0.0.1:${https},MAP *.googleusercontent.com:443 127.0.0.1:${https},MAP *.test:443 127.0.0.1:${https},MAP *.lan:80 127.0.0.1:${http},MAP fritz.box ${near ?? '127.0.0.1'},MAP *.test:80 127.0.0.1:${http},MAP cdn.adskeeper.com 127.0.0.1:${http}`];
  a = await start({ env, args, port: 9345 });
});
after(async () => { await a?.stop(); for (const s of sockets) s.destroy(); for (const s of servers) { s.closeAllConnections?.(); s.close(); } rmSync(home, { recursive: true, force: true }); });
const open = async (url, title) => { await a.go(url); await until(`${url} is open`, async () => (await a.active()) === title); };
const link = async (text) => { const p = await until('the page that asks', async () => { for (const x of a.pages()) if (await x.locator('a', { hasText: text }).first().textContent({ timeout: 200 }).catch(() => '')) return x; }); await (await presser(p, `a:has-text("${text}")`))(`a:has-text("${text}")`); };
const ASKS = 'This site has no secure connection';
/** The cookies that the frame of another site has, and sends when it loads again. */
const framed = async () => { await open(other + '/frame', 'frame'); await open(web + '/one', 'plain 127.0.0.1'); seen.length = 0; await open(web + '/framed', 'framed'); const f = await until('the frame', async () => { const f = (await a.find('/framed')).frames().find((x) => x.url().endsWith('/frame')); return f && (await f.evaluate(() => typeof window.found)) === 'string' && f; }); return { script: await f.evaluate(() => window.found), sent: seen.find((x) => x.url === '/frame').headers.cookie ?? '' }; };

test('ads and trackers are blocked and counted, and one site can be left out', async () => {
  await open('http://news.lan/ads', 'ads'); const p = await a.find('/ads'), count = () => a.ui.evaluate(() => document.querySelector('#guard b')?.textContent ?? '');
  await until('the late one is hidden too', () => p.evaluate(() => { const e = [...document.querySelectorAll('div')]; return e.length === 2 && e.every((x) => !x.offsetHeight); })); await until('one is counted', async () => (await count()) === '1'); await shot('shield');
  assert.ok(seen.some((x) => x.url === '/picture.png')); assert.ok(!seen.some((x) => x.host === 'cdn.adskeeper.com'));
  await a.run('info'); const info = await a.find('app/info'), off = 'tr:has-text("ads and trackers") >> a'; await info.locator(off).waitFor(); await shot('guard-info'); await (await presser(info, off))(off);
  await until('it is asked for now', () => seen.some((x) => x.host === 'cdn.adskeeper.com')); await until('and seen', () => p.evaluate(() => document.querySelector('.ad-banner-300').offsetHeight > 0)); await until('no number', async () => (await count()) === ''); assert.ok(await a.ui.evaluate(() => document.getElementById('guard').classList.contains('off')));
  assert.deepEqual(JSON.parse(readFileSync(join(a.data, 'sites.json'), 'utf8')), { 'http://news.lan': { Protection: false } }); await a.run('closePanel');
});
test('http becomes https, and without it NetSurfer asks', async () => {
  await open('http://good.test/', 'secure good.test'); assert.equal(await a.address(), 'https://good.test/'); assert.ok(!seen.some((x) => x.host === 'good.test' && !x.secure));
  for (const u of ['http://plain.test/', 'http://loop.test/', `http://port.test:${web.split(':')[2]}/`]) { await open(web + '/one', 'plain 127.0.0.1'); await open(u, ASKS); assert.equal(await a.address(), u); }
  assert.ok(!seen.some((x) => !x.secure && /^(plain|loop|port)\.test$/.test(x.host)), 'it went there without asking'); await open(web + '/one', 'plain 127.0.0.1'); await open('plain.test', ASKS); await shot('no-https');
  await link('Open it anyway'); await until('it opens', async () => (await a.active()) === 'plain plain.test'); assert.equal(await a.address(), 'http://plain.test/'); await open('http://plain.test/two', 'plain plain.test'); await until('the second page', async () => seen.some((x) => x.url === '/two') && (await a.address()) === 'http://plain.test/two'); assert.equal(JSON.parse(readFileSync(join(a.data, 'sites.json'), 'utf8'))['http://plain.test'].Plain, true);
  for (let n = 0; n < 6; n++) { for (const h of ['loop', 'good', 'port', 'plain2', 'loop']) await a.go(`http://${h}.test/?q${n}`); await a.go('http://loop.test/?end' + n); await until('the question for the last one', async () => (await a.active()) === ASKS && (await a.address()) === 'http://loop.test/').catch(async (e) => { throw new Error(`${e.message} (${n}). Tab: ${await a.active()}. Address: ${await a.address()}. Status: ${await a.status()}`); }); }
  // One page right after another. Electron then does not always know whose request it is.
  for (let n = 0; n < 4; n++) { for (const u of ['http://good.test/?a', 'http://plain.test/two?a', 'http://good.test/?b', 'http://plain.test/two?b']) await a.go(u + n); await open('http://good.test/?c' + n, 'secure good.test'); }
  for (let n = 0; n < 12; n++) { await a.go('http://plain.test/two?' + n); await until('it is asked for', () => seen.some((x) => x.url === '/two?' + n)); await open('http://good.test/?' + n, 'secure good.test'); } assert.ok(!seen.some((x) => x.host === 'good.test' && !x.secure), 'it went there without encryption');
  await a.go('http://silent.test/'); await until('no answer', async () => (await a.active()) === ASKS, 15000).catch(async (e) => { throw new Error(`${e.message}. Tab: ${await a.active()}. Address: ${await a.address()}. Status: ${await a.status()}. Pages: ${a.pages().map((p) => p.url()).join(' ')}. Connections: ${sockets.size}`); }); assert.equal(await a.address(), 'http://silent.test/');
  await open(web + '/one', 'plain 127.0.0.1');
});
test('a router opens without a question', { skip: !near && 'no network' }, async () => {
  const port = web.split(':')[2]; for (const h of [near, 'fritz.box']) { await open(`http://${h}:${port}/`, `plain ${h}`); assert.equal(await a.address(), `http://${h}:${port}/`); } await open('http://router.lan/', 'plain router.lan'); assert.ok(!seen.some((x) => x.secure && /^(router\.lan|fritz\.box)$/.test(x.host)));
});
test('the start page takes its links from the web site', async () => {
  await until('they are read', () => existsSync(join(a.data, 'start-links.json')), 20000); assert.ok(!('cookie' in seen.find((x) => x.url === '/browser/start-links.json').headers));
  await a.go('netsurfer:start'); const p = await a.find('netsurfer://app/start'), row = p.locator('.ours a'); await row.first().waitFor();
  assert.deepEqual(await row.evaluateAll((l) => l.map((x) => [x.textContent, x.href])), [['News & more', 'https://netsurferbrowser.com/news/']]); await shot('start-links');
});
test('links lose their tracking codes and do not pass through trackers', async () => {
  await a.go(web + '/x?a=1&utm_source=n&fbclid=2#p'); await until('clean', async () => (await a.address()) === web + '/x?a=1#p'); assert.ok(!seen.some((x) => /fbclid/.test(x.url)));
  await a.go('https://www.google.com/url?sa=t&q=' + encodeURIComponent(web + '/straight?gclid=1')); await until('straight there', async () => (await a.address()) === web + '/straight');
  await a.go('https://l.facebook.com/l.php?u=' + encodeURIComponent('http://good.test/fb')); await until('and with https', async () => (await a.address()) === 'https://good.test/fb');
  await a.go(web + '/putback'); await until('a site that puts them back still opens', async () => (await a.active()) === 'putback');
});
test('Global Privacy Control', async () => {
  const f = await framed(); assert.ok(f); const p = await a.find('/framed'); for (const x of p.frames()) assert.equal(await x.evaluate(() => navigator.globalPrivacyControl), true);
  assert.ok(seen.length && seen.every((x) => x.headers['sec-gpc'] === '1')); assert.equal(await p.evaluate(() => typeof process + typeof require + typeof window.ns), 'undefinedundefinedundefined');
  await a.run('options'); const d = await a.find('dialog.html'); await d.getByText('Protection', { exact: true }).click(); await shot('guard-options'); await d.getByText(/Global Privacy Control/).click(); await d.locator('#ok').click().catch(() => {}); seen.length = 0;
  await open(web + '/off', 'plain 127.0.0.1'); await until('off', () => seen.some((x) => x.url === '/off')); assert.equal(seen.find((x) => x.url === '/off').headers['sec-gpc'], undefined); assert.equal(await (await a.find('/off')).evaluate(() => navigator.globalPrivacyControl), undefined);
});
test('cookies of other sites', async () => {
  const on = await framed(); assert.deepEqual(on, { script: '', sent: '' });
  const passed = async (top) => { seen.length = 0; await open(top, 'drive'); await until('both frames', () => seen.filter((x) => x.url === '/second').length === 2); return Object.fromEntries(seen.filter((x) => x.url === '/second').map((x) => [x.host, x.headers.cookie ?? ''])); };
  assert.deepEqual(await passed('https://news.test/drive'), { 'doc.googleusercontent.com': '', 'shop.test': '' }); assert.deepEqual(await passed('https://drive.google.com/drive'), { 'doc.googleusercontent.com': 'pass=1', 'shop.test': '' }, 'a download from Google Drive');
  assert.deepEqual(await passed('https://news.test/drive'), { 'doc.googleusercontent.com': '', 'shop.test': '' });
  await a.stop(); const file = join(a.data, 'settings.json'), s = JSON.parse(readFileSync(file, 'utf8')); assert.equal(s.BlockOtherCookies, true); writeFileSync(file, JSON.stringify({ ...s, BlockOtherCookies: false }));
  a = await start({ env, args, data: a.data, port: 9345 }); const off = await framed(); assert.match(off.script, /byscript/); assert.match(off.sent, /byheader/); // Without the setting they are there, so the test can see them.
});
test('a bad certificate does not lead to http by itself', async () => {
  const b = await start({ env, port: 9342, args: args.slice(1) }), title = async (t) => until(t, async () => (await b.active()) === t); seen.length = 0;
  await b.go('bad.test'); await title('The connection to this site is not safe'); await b.go('http://bad2.test/'); await title(ASKS); assert.ok(!seen.some((x) => /^bad/.test(x.host) && !x.secure)); await b.stop();
});
