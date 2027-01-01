// The whole program with real windows: xvfb-run -s "-screen 0 1280x860x24" node --test tests/app.test.mjs (Linux). NETSURFER_SHOTS=<folder> keeps pictures, NETSURFER_PROGRAM=<file> tries a finished program, NETSURFER_SANDBOX=1 expects the sandbox.
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { existsSync, mkdtempSync, readFileSync, readdirSync, rmSync } from 'node:fs';
import { homedir, tmpdir } from 'node:os';
import { join } from 'node:path';
import { after, before, test } from 'node:test';
import { presser, site, start, until, wait } from './drive.mjs';

let web, a; const home = mkdtempSync(join(tmpdir(), 'nshome-'));
const env = { HOME: home, XDG_DOWNLOAD_DIR: home, XDG_CONFIG_HOME: join(home, '.config') };
const shot = async (n) => { if (process.env.NETSURFER_SHOTS) { await wait(500); const f = join(process.env.NETSURFER_SHOTS, n + '.png'); if (process.platform === 'darwin') execFileSync('screencapture', ['-x', f]); else execFileSync('import', ['-window', 'root', f]); } };
const open = async (path) => { await a.go(web.url + path); await until(`${path} is open`, async () => (await a.active()) && (await a.address()) === web.url + path && a.find(web.url + path, 100)); return a.find(web.url + path); };
// The button closes its window, sometimes before the click has reported back.
const closed = (e) => { if (!/has been closed/.test(e.message)) throw e; };
const done = (b) => b.click().catch(closed);
before(async () => { web = await site(); a = await start({ env }); });
after(async () => { await a?.stop(); web?.close(); });

test('pages, tabs, back and closed tabs', async () => {
  await open('/one'); await open('/two'); await a.run('back'); await until('back on one', async () => (await a.active()) === 'one');
  await a.run('newTab'); await until('two tabs', async () => (await a.tabs()).length === 2); assert.equal(await a.address(), '');
  await open('/three'); await a.run('closeTab'); await until('one tab', async () => (await a.tabs()).length === 1);
  await a.run('reopen'); await until('it is back', async () => (await a.tabs()).join() === 'one,three');
});
test('the tabs leave room for the three buttons of a Mac window', { skip: process.platform !== 'darwin' && 'not a Mac' }, async () => { assert.ok(await a.ui.evaluate(() => document.getElementById('tabbar').firstElementChild.getBoundingClientRect().left) >= 70); });
test('the user agent has NSBR and no Electron', () => { const h = web.seen.find((x) => x.url === '/one').headers; assert.match(h['user-agent'], /Chrome\/\d+\.0\.0\.0 Safari\/[\d.]+ NSBR\/\d+\.\d+$/); assert.ok(!/electron|netsurfer/i.test(JSON.stringify(h)), JSON.stringify(h)); });
test('Chromium keeps web pages in its sandbox', { skip: !process.env.NETSURFER_SANDBOX && 'NETSURFER_SANDBOX is not set' }, async () => {
  assert.equal(await a.ui.evaluate(() => document.getElementById('unprotected').hidden), true);
  if (process.platform !== 'linux') return;
  const pages = readdirSync('/proc').filter((p) => /^\d+$/.test(p)).filter((p) => { try { return readFileSync(`/proc/${p}/cmdline`, 'utf8').includes('--type=renderer') && readFileSync(`/proc/${p}/cmdline`, 'utf8').includes(a.data); } catch { return false; } });
  assert.ok(pages.length > 1, 'no page processes found');
  for (const p of pages) { const s = readFileSync(`/proc/${p}/status`, 'utf8'); assert.match(s, /^Seccomp:\s2$/m); assert.match(s, /^NSpid:(\s\d+){2,}$/m); }
});
test('a web page gets nothing of NetSurfer', async () => {
  const p = await open('/links'); await wait(400); assert.equal(await p.title(), 'Links', 'it could load a picture of NetSurfer'); assert.equal(await p.evaluate(() => typeof window.ns + typeof process + typeof require), 'undefinedundefinedundefined');
  assert.equal(a.pages().filter((x) => x.url().includes('app/history')).length, 0); assert.ok(p.frames().every((f) => !/^netsurfer:/.test(f.url())));
  await p.evaluate(() => { window.got = []; for (const n of ['mousedown', 'click']) addEventListener(n, (e) => window.got.push(`${n} ${e.target.id || e.target.tagName} ${e.clientX},${e.clientY}`), true); });
  const press = await presser(p, '#own', '#shell', '#hist', '#nic'); await press('#own'); await wait(300); assert.equal(await a.address(), web.url + '/links');
  for (const id of ['shell', 'hist']) { await press('#' + id); await press.over('#own'); await wait(150); const states = new Set();
    await until(`${id} is refused`, async () => { const t = await a.status(); states.add(t); return /did not run/.test(t); }).catch(async (e) => {
      throw new Error(`${e.message}. Status: ${[...states].join(' | ')}. The page got: ${(await p.evaluate(() => [...window.got, document.visibilityState, `${innerWidth}x${innerHeight}`, JSON.stringify(document.getElementById('shell').getBoundingClientRect())])).join('; ')}. Tabs: ${await a.tabs()}. Address: ${await a.address()}`); }); }
  await press('#nic'); await until('nic:surf.to works', async () => (await a.active()) === 'two');
});
test('windows that pages open become tabs, and only after a click', async () => {
  const p = await open('/links'), n = (await a.tabs()).length;
  await p.evaluate(() => { window.open('/popup'); }); await until('blocked', async () => /^Popup blocked: .*popup/.test(await a.status())); assert.equal((await a.tabs()).length, n, 'a window came without a click');
  await a.ui.click('#statustext'); await until('opened by hand', async () => (await a.active()) === 'popup'); await a.run('closeTab'); await until('closed', async () => (await a.tabs()).length === n);
  await p.click('#open'); await until('the tab', async () => (await a.active()) === 'popup'); const o = await a.find(web.url + '/popup'); assert.equal(await o.evaluate(() => Boolean(window.opener)), true);
  await o.evaluate(() => window.close()); await until('it closed itself', async () => (await a.tabs()).length === n);
  await a.run('activate', Number(await a.ui.evaluate(() => [...document.querySelectorAll('.tab')].find((t) => t.textContent === 'Links').dataset.tab))); await p.click('#blank'); await until('two', async () => (await a.active()) === 'two'); await a.run('closeTab'); await until('closed', async () => (await a.tabs()).length === n);
});
test('NetSurfer\'s own error page, and the address stays', async () => {
  await a.go('http://127.0.0.1:39/x'); await until('the error', async () => (await a.active()) === 'NetSurfer could not connect to this site'); assert.equal(await a.address(), 'http://127.0.0.1:39/x');
  const p = await until('the page', async () => { for (const x of a.pages()) if (await x.locator('h1').first().textContent({ timeout: 200 }).catch(() => '') === 'NetSurfer could not connect to this site') return x; }); await shot('error');
  assert.ok(await p.evaluate(() => document.images[0].naturalWidth > 0)); await a.go('netsurfer:nothing'); await until('no such page', async () => (await a.active()) === 'NetSurfer has no such page');
  await a.go('no-such-host.invalid'); await until('site not found', async () => (await a.active()) === 'This site was not found', 20000);
});
test('a download goes into the folder under a safe name', async () => {
  await open('/one'); await until('its title', async () => (await a.active()) === 'one'); await a.go(web.url + '/file.bin'); await until('the note', async () => /^Downloaded/.test(await a.status())); await a.run('downloads'); const p = await a.find('app/downloads'); await until('the list', async () => /5 KB/.test(await p.textContent('body')));
  const file = await p.locator('b').first().textContent(); assert.ok(!/[/:]/.test(file) && file[0] !== '.', file); assert.equal(await a.active(), 'one');
  await until('the file', () => [home, join(home, 'Downloads'), join(homedir(), 'Downloads')].some((d) => existsSync(join(d, file)))); await a.run('closePanel');
});
test('sign-in question of a site', async () => {
  await a.go(web.url + '/login'); const d = await a.find('dialog.html'); await d.fill('#f0', 'leo'); await d.fill('#f1', 'pw'); await done(d.locator('#ok')); await until('inside', async () => (await a.active()) === 'Inside leo:pw');
});
test('bookmarks, the star and the editor', async () => {
  await open('/one'); await a.run('star'); await until('the star', () => a.ui.evaluate(() => document.getElementById('star').classList.contains('on')));
  await a.run('editBookmarks'); const d = await a.find('dialog.html'); await d.getByText('New folder', { exact: true }).click(); await d.fill('#e1', 'Φάκελος'); await d.getByText('Bookmark', { exact: true }).click(); await d.fill('#e1', 'Inside'); await d.fill('#e2', 'https://inside.example/'); await shot('editor'); await done(d.locator('#ok'));
  const file = () => readFileSync(join(a.data, 'bookmarks.csr'), 'utf8'); await until('saved', () => /lev=2\r\nttl=Inside\r\nurl=https:\/\/inside\.example\//.test(file())); assert.match(file(), /format=ndf3/); assert.match(file(), /ttl=Φάκελος\r\nurl=<folder>/);
});
test('suggestions under the Location box', async () => {
  await a.ui.click('#address'); await a.ui.keyboard.type('insi'); const p = await a.find('popup.html'); await until('the list', () => p.evaluate(() => /inside\.example/.test(document.body.textContent))); await shot('suggest'); await a.ui.keyboard.press('Escape');
});
test('find in page', async () => { await open('/one'); await a.run('find'); await a.ui.fill('#findtext', 'some'); await until('two found', () => a.ui.evaluate(() => document.getElementById('found').textContent === '1 / 2')); await a.ui.click('#findnext'); await until('the second', () => a.ui.evaluate(() => document.getElementById('found').textContent === '2 / 2')); await a.ui.click('#findclose'); });
test('site settings are kept', async () => {
  await open('/one'); await a.run('info'); const p = await a.find('app/info'); const block = 'tr:has-text("Camera") >> text=Block'; await (await presser(p, block))(block); await until('blocked', () => p.locator('tr', { hasText: 'Camera' }).locator('b', { hasText: 'Block' }).count()); assert.deepEqual(JSON.parse(readFileSync(join(a.data, 'sites.json'), 'utf8')), { [web.url]: { Camera: false } });
  const denied = await (await a.find(web.url + '/one')).evaluate(() => navigator.mediaDevices.getUserMedia({ video: true }).then(() => 'yes', (e) => e.name)); assert.equal(denied, 'NotAllowedError'); await a.run('closePanel');
});
test('themes and languages', async () => {
  for (const [name, dark] of [['NetSurfer Dark', 1], ['Grey NS marble', 0], ['Blue-sea NS marble', 0], ['Deep Blue', 1]]) { await a.run('theme', name); await a.go('netsurfer:start'); await until(name, () => a.ui.evaluate((d) => (getComputedStyle(document.documentElement).colorScheme === 'dark') === Boolean(d), dark)); await shot(name); }
  await a.run('theme', 'Grey NS marble'); await a.run('info'); await shot('retro-info'); await a.run('closePanel'); await a.run('theme', 'NetSurfer Light');
  await a.run('options'); const d = await a.find('dialog.html'); await shot('options'); await d.getByText('Appearance', { exact: true }).click(); await d.selectOption('#b1', 'el'); await done(d.locator('#ok')); await until('Greek', () => a.ui.evaluate(() => /Αρχείο/.test(document.getElementById('menubar').textContent))); await shot('greek');
  await a.run('themes'); const m = await a.find('dialog.html'); await m.getByText('Aegean').click(); await m.locator('.btn').filter({ hasText: /Νέο/ }).first().click(); await m.locator('#t5').waitFor(); await shot('themes'); await done(m.locator('.btn.main')); assert.equal(JSON.parse(readFileSync(join(a.data, 'settings.json'), 'utf8')).OwnThemes.length, 1);
});
test('tab groups, vertical tabs and a restart', async () => {
  await open('/one'); const ids = async () => a.ui.evaluate(() => [...document.querySelectorAll('.tab')].map((t) => Number(t.dataset.tab)));
  while ((await a.tabs()).length > 1) { const n = (await a.tabs()).length; await a.run('closeTab'); await until('fewer', async () => (await a.tabs()).length < n); }
  await open('/a1'); for (const p of ['/a2', '/a3', '/a4']) { await a.run('newTab'); await open(p); }
  const [x1, x2, x3, x4] = await ids(); await a.run('drop', { id: x4, on: { tab: x1 }, after: false }); await until('moved', async () => (await a.tabs()).join() === 'a4,a1,a2,a3');
  await a.run('drop', { id: x4, on: {}, after: true }); await until('back at the end', async () => (await a.tabs()).join() === 'a1,a2,a3,a4'); await a.run('bar', 'VerticalTabs'); await until('at the side', () => a.ui.evaluate(() => document.querySelectorAll('#sidetabs .tab').length === 4)); await shot('vertical');
  void x2; void x3; const s = JSON.parse(readFileSync(join(a.data, 'settings.json'), 'utf8')); assert.equal(s.VerticalTabs, true);
  await a.stop(); const file = join(a.data, 'settings.json'), t = JSON.parse(readFileSync(file, 'utf8')); assert.deepEqual(t.Session.Tabs.map((q) => q.Title), ['a1', 'a2', 'a3', 'a4']);
  const { writeFileSync } = await import('node:fs'); writeFileSync(file, JSON.stringify({ ...t, StartWith: 'LastTabs', Language: 'en', Session: { ...t.Session, Groups: [{ Name: 'News', Colour: 1, Collapsed: false }], Tabs: t.Session.Tabs.map((q, i) => ({ ...q, Group: i < 2 ? 0 : -1 })), Active: 3 } }));
  a = await start({ data: a.data, env }); assert.deepEqual(await a.tabs(), ['a1', 'a2', 'a3', 'a4']); assert.equal(await a.active(), 'a4'); assert.equal(await a.ui.evaluate(() => document.querySelectorAll('.sleeping').length), 3); await a.run('bar', 'VerticalTabs'); await shot('groups');
  await a.ui.click('.group'); await until('collapsed', async () => (await a.tabs()).join() === 'a3,a4'); await a.ui.click('.group'); await until('open', async () => (await a.tabs()).length === 4);
});
test('a private window keeps nothing', async () => {
  const before = a.pages().length; await a.run('newPrivate'); const p = await until('the window', () => a.pages().find((x) => x.url().includes('index.html') && x !== a.ui)); assert.ok(a.pages().length > before);
  await until('it is drawn', () => p.evaluate(() => document.body.classList.contains('private'))); assert.ok(await p.evaluate(() => document.getElementById('private').innerText.includes('Private window'))); await until('the start page says so', async () => { for (const x of a.pages()) if (await x.locator('.private h2').count().catch(() => 0)) return !/Recent pages/.test(await x.locator('main').textContent()); }); await shot('private-start'); await p.evaluate((t) => window.ns.run('go', { text: t }), web.url + '/secret'); const s = await a.find('/secret'); await s.evaluate(() => { document.cookie = 'a=1; max-age=9999'; }); await shot('private');
  await p.evaluate(() => window.ns.run('closeWindow')).catch(closed); await until('closed', () => !a.pages().some((x) => x.url().includes('/secret'))); await a.stop(); assert.ok(!readFileSync(join(a.data, 'history.json'), 'utf8').includes('secret')); assert.ok(readFileSync(join(a.data, 'history.json'), 'utf8').includes('/one'));
  a = await start({ data: a.data, env, args: [web.url + '/fromline'] }); await until('the address of the command line', async () => (await a.active()) === 'fromline');
});
test('a second start opens a tab in the first', async () => { const { spawn } = await import('node:child_process'); const c = spawn(a.child.spawnfile, [...(process.env.NETSURFER_PROGRAM ? [] : ['.']), ...(process.getuid() === 0 ? ['--no-sandbox'] : []), '-data', a.data, web.url + '/again'], { cwd: join(import.meta.dirname, '..'), env: { ...process.env, ...env }, stdio: 'ignore' }); await new Promise((r) => c.once('exit', r)); await until('the tab', async () => (await a.active()) === 'again'); });
process.on('exit', () => rmSync(home, { recursive: true, force: true }));
