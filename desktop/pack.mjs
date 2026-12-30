// Makes the files for people: node pack.mjs [linux] [mac]. The one for Mac needs a Mac.
import { execFileSync } from 'node:child_process';
import { readFileSync, renameSync, rmSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
process.chdir(fileURLToPath(new URL('.', import.meta.url)));
const { version } = JSON.parse(readFileSync('package.json', 'utf8'));
const run = (...a) => execFileSync(a[0], a.slice(1), { stdio: 'inherit' });
for (const what of process.argv.slice(2)) {
  run(process.execPath, 'node_modules/electron-builder/cli.js', `--${what}`, '--config', 'electron-builder.json', '--publish', 'never');
  if (what === 'mac') { const file = `dist/NetSurfer-${version}-mac.dmg`; renameSync(file, 'dist/large.dmg'); run('hdiutil', 'convert', '-quiet', 'dist/large.dmg', '-format', 'ULMO', '-o', file); rmSync('dist/large.dmg'); } // A smaller file.
}
