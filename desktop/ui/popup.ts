// The list under the Location box. It lies over the page, so it is a small page of its own.
import { $, el, icon, look, ns, siteIcon } from './common.ts';
ns.on((name, d) => {
  if (name !== 'list') return; look(d);
  $('list').replaceChildren(...d.items.map((x: any, i: number) => { const host = (() => { try { return new URL(x.url).host; } catch { return ''; } })();
    return el('div', { class: `item${i === d.selected ? ' on' : ''}`, role: 'option', onmousedown: (e: Event) => { e.preventDefault(); ns.pick(i); } }, siteIcon(x.icon, host), el('span', { class: 'title' }, x.title || host), el('span', { class: 'url' }, x.url.replace(/^https?:\/\/(www\.)?/, '').replace(/\/$/, '')), icon(x.kind === 'star' ? 'star' : 'history', x.kind === 'star')); }));
});
