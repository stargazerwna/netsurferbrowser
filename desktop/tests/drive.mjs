// Starts the program for the tests: a small web site on this computer, and helpers to find the parts of the window.
import { spawn } from 'node:child_process';
import { mkdtempSync } from 'node:fs';
import { createServer } from 'node:http';
import { createRequire } from 'node:module';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
const require = createRequire(import.meta.url); let chromium; try { ({ chromium } = require('playwright')); } catch { ({ chromium } = require('playwright-core')); };
export const wait = (ms) => new Promise((r) => setTimeout(r, ms));
export const until = async (what, f, ms = 10000) => { const end = Date.now() + ms; for (;;) { let v; try { v = await f(); } catch { v = null; } if (v) return v; if (Date.now() > end) throw new Error(`Never happened: ${what}`); await wait(60); } };

/** Clicks on links that NetSurfer takes for itself. Playwright then waits for a page that never comes, so the places are read first. */
export const presser = async (page, ...ids) => {
  // Chromium drops presses on a page that has not been painted yet, which takes seconds on a slow computer that starts NetSurfer for the first time.
  await until('the page is painted', () => page.evaluate(() => performance.getEntriesByName('first-contentful-paint').length > 0 && new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(() => r(true))))));
  const at = {}; for (const id of ids) { const b = await page.locator(id).boundingBox(); at[id] = [b.x + b.width / 2, b.y + b.height / 2]; }
  return Object.assign((id) => page.mouse.click(...at[id]), { over: (id) => page.mouse.move(...at[id]) });
};

export async function site() {
  const seen = [];
  const server = createServer((q, r) => {
    seen.push({ url: q.url, headers: q.headers }); const u = new URL(q.url, 'http://x');
    const page = (t, b = '') => { r.setHeader('content-type', 'text/html; charset=utf-8'); r.end(`<!doctype html><title>${t}</title><link rel=icon href="data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 1 1'%3E%3Crect width='1' height='1' fill='red'/%3E%3C/svg%3E"><h1>${t}</h1>${b}`); };
    if (u.pathname === '/file.bin') { r.setHeader('content-disposition', 'attachment; filename="../../e:vil.bin"'); r.end(Buffer.alloc(5000)); }
    else if (u.pathname === '/login') { if (!q.headers.authorization) { r.statusCode = 401; r.setHeader('www-authenticate', 'Basic realm="x"'); r.end('no'); } else page('Inside ' + Buffer.from(q.headers.authorization.slice(6), 'base64')); }
    else if (u.pathname === '/links') page('Links', `<a id=blank target=_blank href="/two">two</a> <a id=own href="netsurfer://app/history">own</a> <a id=shell href="nic:surf.shell(x)">shell</a> <a id=nic href="nic:surf.to(${'http://' + q.headers.host}/two)">nic</a> <a id=hist href="nic:history.remove(x)">h</a><button id=open onclick="w = window.open('/popup','x','width=300')">open</button><img id=pic src="netsurfer://app/asset/netsurfer.webp" onload="document.title='LEAK'"><iframe src="netsurfer://app/history"></iframe>`);
    else page(u.pathname.slice(1) || 'root', '<p>some words, some more words</p>');
  });
  await new Promise((r) => server.listen(0, '127.0.0.1', r));
  return { url: `http://127.0.0.1:${server.address().port}`, seen, close: () => server.close() };
}

export async function start({ data = mkdtempSync(join(tmpdir(), 'ns-')), args = [], program = process.env.NETSURFER_PROGRAM || null, port = 9341, env = {} } = {}) {
  const root = fileURLToPath(new URL('..', import.meta.url)), exe = program ?? require(join(root, 'node_modules/electron'));
  const child = spawn(exe, [...(program ? [] : ['.']), `--remote-debugging-port=${port}`, '--no-proxy-server', '--use-fake-device-for-media-stream', ...(process.getuid?.() === 0 ? ['--no-sandbox'] : []), '-data', data, ...args], { cwd: root, env: { ...process.env, NETSURFER_TEST: '1', ...env }, stdio: ['ignore', 'pipe', 'pipe'] });
  let log = ''; child.stdout.on('data', (d) => (log += d)); child.stderr.on('data', (d) => (log += d));
  const browser = await until('the program answers', () => chromium.connectOverCDP(`http://127.0.0.1:${port}`), 60000).catch((e) => { child.kill(); throw new Error(e.message + '\n' + log); });
  const pages = () => browser.contexts().flatMap((c) => c.pages());
  const find = (part, ms) => until(`a page with ${part}`, () => pages().find((p) => p.url().includes(part)), ms);
  const ui = await find('nsui://app/index.html');
  await until('the window is drawn', () => ui.evaluate(() => document.querySelectorAll('.tab').length > 0));
  return { child, data, browser, pages, find, ui, log: () => log, run: (n, a) => ui.evaluate(([x, y]) => window.ns.run(x, y), [n, a]),
    go: async (text) => { await ui.evaluate((t) => window.ns.run('go', { text: t }), text); },
    tabs: () => ui.evaluate(() => [...document.querySelectorAll('.tab .title')].map((t) => t.textContent)), active: () => ui.evaluate(() => document.querySelector('.tab.active .title')?.textContent), status: () => ui.evaluate(() => document.getElementById('statustext').textContent), address: () => ui.evaluate(() => document.getElementById('address').value),
    stop: async () => { const gone = new Promise((r) => child.once('exit', r)); await ui.evaluate(() => window.ns.run('exitAll')).catch(() => {}); await Promise.race([gone, wait(8000).then(() => child.kill('SIGKILL'))]); await browser.close().catch(() => {}); return child.exitCode; } };
}
