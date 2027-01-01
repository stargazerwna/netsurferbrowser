// Builds the program into out/. Then `npx electron .` starts it, and pack.mjs makes the files for people. Texts and pictures come from the Windows version in ../src.
import { cpSync, existsSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { build } from 'esbuild';
import { engine, lists } from './lists.mjs';
process.chdir(fileURLToPath(new URL('.', import.meta.url)));
rmSync('out', { recursive: true, force: true }); mkdirSync('out/lang', { recursive: true });
const common = { bundle: true, minify: true, legalComments: 'none' };
await build({ ...common, platform: 'node', target: 'node24', external: ['electron'], entryPoints: ['src/main.ts'], outfile: 'out/main.js', format: 'esm' });
await build({ ...common, platform: 'node', target: 'node24', external: ['electron'], entryPoints: ['src/preload.ts'], outfile: 'out/preload.cjs', format: 'cjs' });
await build({ ...common, platform: 'browser', target: 'chrome140', entryPoints: ['ui/app.ts', 'ui/popup.ts', 'ui/dialog.ts'], outdir: 'out/ui', format: 'iife' });
await build({ ...common, platform: 'node', target: 'node24', external: ['electron'], entryPoints: ['src/signal.ts'], outfile: 'out/signal.cjs', format: 'cjs' });
await build({ ...common, platform: 'node', target: 'node24', external: ['electron'], entryPoints: ['src/sealbridge.ts'], outfile: 'out/sealbridge.cjs', format: 'cjs' });
for (const f of ['app.css', 'index.html', 'popup.html', 'dialog.html']) cpSync(`ui/${f}`, `out/ui/${f}`);
const core = '../src/NetSurfer.Core', assets = '../src/NetSurfer/Assets';
for (const l of ['en', 'el']) { cpSync(`${core}/Lang/${l}.txt`, `out/lang/${l}.txt`); cpSync(`${core}/Lang/${l}-extra.txt`, `out/lang/${l}-extra.txt`); cpSync(`lang/${l}-desktop.txt`, `out/lang/${l}-desktop.txt`); }
for (const a of ['netsurfer.webp', 'marble.jpg', 'cyber.gif', 'gohome.jpg', 'star_small.png', 'star_blue.png', 'folder.png', 'ns.png', 'retro_icon.png', 'retro_link.png', 'retro_state.png', 'retro_idle.jpg', 'retro_busy.jpg']) cpSync(`${assets}/${a}`, `out/ui/asset/${a}`);
if (existsSync('icons/icon.png')) cpSync('icons/icon.png', 'out/ui/asset/icon.png');
cpSync(`${core}/Html/gohome.htm`, 'out/gohome.htm'); cpSync('../LICENSE.md', 'out/LICENSE.md');
writeFileSync('out/blocker.bin', engine());
// CipherSeal, whose source is private. Without it the program is complete, and only its panel is missing.
const seal = process.env.NETSURFER_SEAL; if (seal) cpSync(seal, 'out/seal', { recursive: true });
const electron = JSON.parse(readFileSync('node_modules/electron/package.json', 'utf8'));
writeFileSync('out/licences.txt', `NetSurfer Browser for Mac and Linux contains these parts by others. The licenses of Chromium and what is in it are in the file LICENSES.chromium.html beside the program.\n\nElectron ${electron.version} (MIT)\nhttps://www.electronjs.org/\n\n${readFileSync(`node_modules/electron/${readdirSync('node_modules/electron').find((f) => /^licen/i.test(f))}`, 'utf8')}

----

${lists().map((l) => `${l.title}, version ${l.version}`).join('\n')}
The lists of ads and trackers, by the authors of EasyList (https://easylist.to/), used under the Creative Commons Attribution-ShareAlike 3.0 license (https://creativecommons.org/licenses/by-sa/3.0/). NetSurfer keeps them in a file of its own, blocker.bin, in another form; that file is under the same license. Text and license: https://easylist.to/pages/licence.html

----

Ghostery adblocker ${JSON.parse(readFileSync('node_modules/@ghostery/adblocker/package.json', 'utf8')).version}, unchanged (Mozilla Public License 2.0)
Source: https://github.com/ghostery/adblocker
${seal ? '\n----\n\n' + readFileSync(`${seal}/NOTICES.txt`, 'utf8') : ''}`);
