import type { Api } from '../src/preload.ts';
declare global { interface Window { ns: Api } }
export const ns = window.ns;
export const $ = <T extends HTMLElement = HTMLElement>(id: string) => document.getElementById(id) as T;
type Child = Node | string | null | undefined | false;
/** Makes an element. Text is always set as text, never as HTML. */
export function el<K extends keyof HTMLElementTagNameMap>(tag: K, props: Record<string, any> = {}, ...children: Child[]): HTMLElementTagNameMap[K] {
  const e = document.createElement(tag);
  for (const [k, v] of Object.entries(props)) if (k.startsWith('on')) e.addEventListener(k.slice(2), v); else if (k === 'class') e.className = v; else if (k in e && !k.includes('-')) (e as any)[k] = v; else if (v !== false && v != null) e.setAttribute(k, String(v));
  e.append(...children.filter((c): c is Node | string => Boolean(c))); return e;
}
export function look(l: { vars: Record<string, string>; classic: string | null }) {
  for (const [k, v] of Object.entries(l.vars)) document.documentElement.style.setProperty('--' + k, v);
  document.documentElement.classList.toggle('classic', Boolean(l.classic));
}
const PATHS: Record<string, string> = {
  back: 'M20 12H4m7-7-7 7 7 7', forward: 'M4 12h16m-7-7 7 7-7 7', reload: 'M20 12a8 8 0 1 1-2.6-5.9M20 3v5h-5', stop: 'M6 6l12 12M18 6 6 18', home: 'M4 11.5 12 4l8 7.5V20h-5.5v-5.5h-5V20H4z',
  search: 'M10.5 4a6.5 6.5 0 1 1 0 13 6.5 6.5 0 0 1 0-13zM15.5 15.5 21 21', lock: 'M6 11h12v9H6zM8.5 11V8a3.5 3.5 0 0 1 7 0v3', open: 'M12 3.5a8.5 8.5 0 1 1 0 17 8.5 8.5 0 0 1 0-17zM12 11v5.5M12 7.6v.4', star: 'm12 4 2.5 5.1 5.6.8-4 4 1 5.6-5.1-2.7-5 2.7 1-5.6-4.1-4 5.6-.8z',
  bookmarks: 'M4 4h3v16H4zM9.5 4h3v16h-3zM15 5l3-.8L21.5 19l-3 .8z', cloud: 'M7 18.5a4 4 0 0 1-.5-8 5.5 5.5 0 0 1 10.7-1 4.5 4.5 0 0 1 .3 9z', history: 'M4 12a8 8 0 1 0 2.6-5.9L4 8.5M4 4v4.5h4.5M12 8v4.5l3 2', info: 'M12 3.5a8.5 8.5 0 1 1 0 17 8.5 8.5 0 0 1 0-17zM12 11v5.5M12 7.6v.4',
  downloads: 'M12 4v12m-5-5 5 5 5-5M5 20h14', mini: 'M13 5H5v14h14v-8M15 4h5v5M20 4l-9 9', add: 'M12 5v14M5 12h14', themes: 'M12 4c5 0 8.5 3 8.5 7.2 0 2.6-2 4-4.2 4h-1.8c-1.6 0-1.9 1.4-1.2 2.4.8 1.2 0 2.4-1.3 2.4A8 8 0 0 1 12 4zM8 11.5v.1M11 8v.1M15.5 8.6v.1',
  options: 'M12 9a3 3 0 1 1 0 6 3 3 0 0 1 0-6zM10.300 3.500h3.400l.5 2.500 1.900 1.100 2.400-.9 1.700 3-1.900 1.600v2.400l1.900 1.600-1.700 3-2.400-.9-1.900 1.100-.5 2.500h-3.400l-.5-2.500-1.900-1.100-2.400.9-1.700-3 1.900-1.600v-2.400L3.800 9.200l1.700-3 2.400.9L9.800 6z', close: 'M7 7l10 10M17 7 7 17', up: 'm6 15 6-6 6 6', down: 'm6 9 6 6 6-6', min: 'M7 12h10', max: 'M7.5 7.5h9v9h-9z', restore: 'M7 9.5h7.5V17H7zM9.5 9.5V7H17v7.5h-2.5',
  sound: 'M4 9.5h3.5L12 6v12l-4.5-3.5H4zM15.5 9a4.5 4.5 0 0 1 0 6', mask: 'M4 8c5 1.5 11 1.5 16 0 0 6-2 9-4.500 9S13 14.500 12 14.500 11 17 8.500 17 4 14 4 8zM7.500 11.500l3 .5M16.500 11.500l-3 .5', seal: 'M12 15A4 4 0 1 1 4 15A4 4 0 0 1 12 15ZM10.800 12.200L19.500 3.500M15.500 7.500L18.500 10.500', guard: 'M12 3.5l7 2.5v5.5c0 4.5-3 7.5-7 9-4-1.5-7-4.5-7-9V6zM8.8 12l2.300 2.300 4.100-4.300', shield: 'M12 3.500l7 2.500v5.500c0 4.500-3 7.500-7 9-4-1.500-7-4.500-7-9V6zM12 8v5M12 15.800v.2',
};
export function icon(name: string, fill = false) {
  const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg'), p = document.createElementNS('http://www.w3.org/2000/svg', 'path');
  s.setAttribute('viewBox', '0 0 24 24'); s.setAttribute('aria-hidden', 'true'); s.classList.add('icon'); p.setAttribute('d', PATHS[name]); if (fill) p.setAttribute('fill', 'currentColor'); s.append(p); return s;
}
export const letterIcon = (host: string) => {
  const name = host.replace(/^www\./, ''), h = [...name].reduce((a, c) => (a * 31 + c.codePointAt(0)!) >>> 0, 7);
  return el('span', { class: 'letter', style: `background:${['#1a3fae', '#4a6616', '#b45309', '#8a2d5b', '#0b6e6e', '#6b3fa0', '#a63232', '#35557a'][h % 8]}` }, ([...name][0] ?? '?').toUpperCase());
};
export const siteIcon = (data: string, host: string) => (data ? el('img', { src: data, alt: '', width: 16, height: 16, draggable: false }) : host ? letterIcon(host) : el('img', { src: 'asset/ns.png', alt: '', width: 16, height: 16, draggable: false }));
