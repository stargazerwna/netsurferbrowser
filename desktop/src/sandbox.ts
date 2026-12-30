// Chromium locks web pages in a sandbox. On Linux that needs "user namespaces", which Ubuntu 23.10 and newer give only to programs that have an AppArmor rule.
// NetSurfer is one file without installation, so it has none, and the starter then adds --no-sandbox. A browser should not stay like that: this offers to add the rule.
import { app, dialog } from 'electron';
import { spawn, spawnSync } from 'node:child_process';
import { readFileSync, statSync } from 'node:fs';
import type { Lang } from './core/lang.ts';

const RULE = '/etc/apparmor.d/netsurfer-browser';
const LIMIT = '/proc/sys/kernel/apparmor_restrict_unprivileged_userns';
/** An AppImage runs from a folder with a new name each time, which begins like the name of the file. */
const TEXT = `# Lets NetSurfer Browser use the sandbox of Chromium. Made by NetSurfer. To take it back: sudo apparmor_parser -R ${RULE} && sudo rm ${RULE}
abi <abi/4.0>,
include <tunables/global>

profile netsurfer-browser "/tmp/.mount_*/netsurfer-browser" flags=(unconfined) {
  userns,
  include if exists <local/netsurfer-browser>
}
`;
const SCRIPT = `set -e; umask 022; printf %s '${TEXT}' > ${RULE}; apparmor_parser -r ${RULE}`;

const read = (f: string) => { try { return readFileSync(f, 'utf8').trim(); } catch { return ''; } };
export const unprotected = () => process.platform === 'linux' && app.commandLine.hasSwitch('no-sandbox');
const limited = () => read(LIMIT) === '1' && Boolean(process.env.APPIMAGE);

export function restart() { spawn(process.env.APPIMAGE!, process.argv.slice(1).filter((a) => a !== '--no-sandbox'), { detached: true, stdio: 'ignore' }).unref(); app.exit(0); }

/** For tests and for people who like a terminal: NetSurfer.AppImage --print-sandbox-rule | sudo sh */
export const ruleScript = () => SCRIPT;

/** @returns false when NetSurfer must not go on. */
export async function offer(l: Lang): Promise<boolean> {
  if (!unprotected()) return true;
  const canFix = limited() && read(RULE) !== TEXT.trim(), buttons = [...(canFix ? [l.plain('x.d.sandbox.fix')] : []), l.plain('x.d.sandbox.once'), l.plain('x.d.sandbox.quit')];
  const r = await dialog.showMessageBox({ type: 'warning', title: 'NetSurfer', message: l.plain('x.d.sandbox.t'), detail: l.get('x.d.sandbox').split('\n\n').slice(0, canFix ? 2 : 1).join('\n\n'), buttons, defaultId: 0, cancelId: buttons.length - 1, noLink: true });
  const chosen = buttons[r.response];
  if (chosen === l.plain('x.d.sandbox.quit')) return false;
  if (chosen !== l.plain('x.d.sandbox.fix')) return true;
  const done = spawnSync('pkexec', ['/bin/sh', '-c', SCRIPT], { stdio: 'ignore', timeout: 180000 });
  let there = false; try { there = statSync(RULE).isFile(); } catch { /* Not written. */ }
  if (done.status === 0 && there) { restart(); return false; }
  await dialog.showMessageBox({ type: 'warning', title: 'NetSurfer', message: l.plain('x.d.sandbox.t'), detail: l.get('x.d.sandbox.failed', `"${process.env.APPIMAGE}" --print-sandbox-rule | sudo sh`), buttons: [l.plain('x.ok')] });
  return true;
}
