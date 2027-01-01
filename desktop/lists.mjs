// The lists of ads and trackers, in the form that src/blocker.ts reads quickly. They come with the npm package @eyeo/filterlists: raise its version for newer ones.
import { readFileSync, readdirSync } from 'node:fs';
import { FiltersEngine } from '@ghostery/adblocker';
const dir = new URL('node_modules/@eyeo/filterlists/filterlists/', import.meta.url);
const head = (text, name) => new RegExp(`^! ${name}: *(.+?)\\s*$`, 'm').exec(text.slice(0, 2000))?.[1] ?? '';
export function lists() {
  const all = readdirSync(dir).filter((f) => f !== 'index.json').map((f) => readFileSync(new URL(f, dir), 'utf8'));
  return ['EasyList', 'EasyPrivacy'].map((title) => {
    const text = all.find((t) => head(t, 'Title') === title);
    if (!text || !head(text, 'Licence').startsWith('https://easylist.to/')) throw new Error(`${title} is not in the package, or its license has changed`);
    return { title, text, version: head(text, 'Version') };
  });
}
export const engine = () => FiltersEngine.parse(lists().map((l) => l.text).join('\n'), { enableCompression: false }).serialize();
