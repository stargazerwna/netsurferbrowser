// Makes the files for people: node pack.mjs [linux] [mac]. The one for Mac needs a Mac.
import { execFileSync } from 'node:child_process';
import { chmodSync, copyFileSync, readFileSync, renameSync, rmSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
process.chdir(fileURLToPath(new URL('.', import.meta.url)));
const { version } = JSON.parse(readFileSync('package.json', 'utf8'));
const run = (...a) => execFileSync(a[0], a.slice(1), { stdio: 'inherit' });
const builder = (...a) => run(process.execPath, 'node_modules/electron-builder/cli.js', ...a, '--config', 'electron-builder.json', '--publish', 'never');
for (const what of process.argv.slice(2)) {
  if (what === 'linux') {
    const dir = 'dist/linux-unpacked';
    builder('--linux', 'dir'); renameSync(`${dir}/netsurfer`, `${dir}/netsurfer-browser`); copyFileSync('starter.sh', `${dir}/netsurfer`); chmodSync(`${dir}/netsurfer`, 0o755);
    builder('--linux', '--prepackaged', dir);
  } else {
    const file = `dist/NetSurfer-${version}-mac.dmg`;
    builder('--mac'); renameSync(file, 'dist/large.dmg'); run('hdiutil', 'convert', '-quiet', 'dist/large.dmg', '-format', 'ULMO', '-o', file); rmSync('dist/large.dmg'); // A smaller file.
  }
}
