// What protects people on the web, in the whole program: started like app.test.mjs. Invented sites are sent to small servers on this computer.
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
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
  if (host === 'loop.test' && secure) { r.writeHead(302, { location: 'http://loop.test/' }); r.end(); }
  else if (u.pathname === '/putback') { if (u.search) page('putback'); else { r.writeHead(302, { location: '/putback?utm_source=x' }); r.end(); } }
  else if (u.pathname === '/frame') { r.setHeader('set-cookie', 'byheader=1; SameSite=None; Secure; Path=/'); page('frame', `<script>document.cookie = 'byscript=1; SameSite=None; Secure; Path=/'; window.found = document.cookie;</script>`); }
  else if (u.pathname === '/framed') page('framed', `<iframe src="${other}/frame"></iframe>`);
  else if (u.pathname === '/ads') page('ads', `<p>News</p><div class="ad-banner-300">Buy!</div><img src="http://cdn.adskeeper.com/a.png"><img src="${other}/picture.png"><script>setTimeout(() => { const e = document.createElement('div'); e.className = 'ad-banner-250x600'; e.textContent = 'Late'; document.body.append(e); }, 300)</script>`);
  else page(`${secure ? 'secure' : 'plain'} ${host}`);
};
const listen = (s) => new Promise((done) => s.listen(0, '0.0.0.0', () => done(s.address().port)));
before(async () => {
  execFileSync('openssl', ['req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-days', '2', '-subj', '/CN=test', '-keyout', join(home, 'k'), '-out', join(home, 'c')], { stdio: 'ignore' });
  servers = [createServer(answer(false)), createSecure({ key: readFileSync(join(home, 'k')), cert: readFileSync(join(home, 'c')) }, answer(true)), createRaw((s) => { sockets.add(s); s.on('error', () => {}); })];
  const [http, https, silent] = await Promise.all(servers.map(listen)); web = `http://127.0.0.1:${http}`; other = `http://localhost:${http}`;
  args = ['--ignore-certificate-errors', `--host-resolver-rules=MAP port.test 127.0.0.1,MAP silent.test:443 127.0.0.1:${silent},MAP plain.test:443 127.0.0.1:39,MAP *.test:443 127.0.0.1:${https},MAP *.lan:80 127.0.0.1:${http},MAP fritz.box ${near ?? '127.0.0.1'},MAP *.test:80 127.0.0.1:${http},MAP cdn.adskeeper.com 127.0.0.1:${http}`];
  a = await start({ env, args, port: 9345 });
});
after(async () => { await a?.stop(); for (const s of sockets) s.destroy(); for (const s of servers) { s.closeAllConnections?.(); s.close(); } rmSync(home, { recursive: true, force: true }); });
const open = async (url, title) => { await a.go(url); await until(`${url} is open`, async () => (await a.active()) === title); };
const link = async (text) => { const p = await until('the page that asks', async () => { for (const x of a.pages()) if (await x.locator('a', { hasText: text }).first().textContent({ timeout: 200 }).catch(() => '')) return x; }); await (await presser(p, `a:has-text("${text}")`))(`a:has-text("${text}")`); };
const ASKS = 'This site has no secure connection';
/** The cookies that the frame of another site has, and sends when it loads again. */
const framed = async () => { await open(other + '/frame', 'frame'); await open(web + '/one', 'plain 127.0.0.1'); seen.length = 0; await open(web + '/framed', 'framed'); const f = await until('the frame', async () => { const f = (await a.find('/framed')).frames().find((x) => x.url().endsWith('/frame')); return f && (await f.evaluate(() => typeof window.found)) === 'string' && f; }); return { script: await f.evaluate(() => window.found), sent: seen.find((x) => x.url === '/frame').headers.cookie ?? '' }; };

test('overlap', async () => {
  await open('http://plain.test/', ASKS); await link('Open it anyway'); await until('o', async () => (await a.active()) === 'plain plain.test');
  for (let n = 0; n < 200; n++) { await a.go('http://plain.test/two?' + n); await until('s', () => seen.some((x) => x.url === '/two?' + n)); await a.go('http://good.test/?' + n); await until('x', async () => (await a.active()) === 'secure good.test', 4000).catch(async () => { console.log('STUCK', n, await a.active(), await a.address(), seen.filter((x) => x.url.endsWith('?' + n)).map((x) => x.host + x.secure).join()); console.log(a.log().split('\n').filter((l) => l.startsWith('EV')).slice(-30).join('\n')); }); }
});
