// Blocks ads and trackers with the public lists EasyList and EasyPrivacy, which build.mjs puts into one file, and with our own short list.
import { FiltersEngine, Request } from '@ghostery/adblocker';
import type { WebContents } from 'electron';
import { readFileSync } from 'node:fs';
import { parse } from './core/address.ts';
import { blocks, site } from './core/trackers.ts';

const WORLD = 1077; // Apart from the scripts of the page.
/** The names that a page uses. The lists say which of them belong to ads. */
const NAMES = `(() => { const c = new Set(), i = new Set(), h = new Set(); for (const e of document.querySelectorAll('[class],[id],a[href]')) { for (const x of e.classList) c.add(x); if (e.id) i.add(e.id); if (e.localName === 'a' && e.href && h.size < 2000) h.add(e.href); } return { classes: [...c].slice(0, 10000), ids: [...i].slice(0, 10000), hrefs: [...h] }; })()`;

export class Blocker {
  private readonly engine: FiltersEngine;
  constructor(file: string) { this.engine = FiltersEngine.deserialize(new Uint8Array(readFileSync(file))); }

  /** @param page The page in the tab. @param from What asked for it: that page, or a frame in it. */
  stops(url: string, type: string, page: string, from: string): boolean {
    const r = this.engine.match(Request.fromRawDetails({ url, type: type as any, sourceUrl: from }));
    return !r.exception && (r.match || blocks(url, page));
  }

  private css(url: string, names: { classes: string[]; ids: string[]; hrefs: string[] } | null) {
    const hostname = parse(url)?.hostname ?? '';
    return this.engine.getCosmeticsFilters({ url, hostname, domain: site(hostname), ...(names ?? {}), getBaseRules: !names, getInjectionRules: false, getExtendedRules: false, getRulesFromHostname: !names, getRulesFromDOM: Boolean(names) }).styles;
  }
  /** Hides the places of ads that are part of the page itself. */
  async hide(wc: WebContents, looked: boolean) {
    const url = wc.getURL();
    const names = looked ? await wc.executeJavaScriptInIsolatedWorld(WORLD, [{ code: NAMES }]) : null;
    if (wc.isDestroyed() || wc.getURL() !== url) return;
    const css = this.css(url, names); if (css) await wc.insertCSS(css, { cssOrigin: 'user' });
  }
}
