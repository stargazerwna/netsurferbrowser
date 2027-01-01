// The dialogs: questions, options, themes, and the bookmark and link editors.
import { $, el, look, ns } from './common.ts';
let T: Record<string, string>; const t = (k: string, ...v: any[]) => (T[k] ?? k).replace(/\{(\d)\}/g, (a, i) => String(v[i] ?? a));
const main = $('main'), close = (r: any = null) => ns.ask('close', r);
const btn = (text: string, onclick: () => void, more: Record<string, any> = {}) => el('button', { class: 'btn', type: 'button', onclick, ...more }, text);
const okCancel = (ok: () => void, name = t('x.ok')) => el('div', { class: 'row end' }, btn(t('x.cancel'), () => close()), btn(name, ok, { class: 'btn main', id: 'ok' }));
let onEnter: (() => void) | null = null;
document.addEventListener('keydown', (e) => { if (e.key === 'Escape') close(); else if (e.key === 'Enter' && onEnter && !(e.target as Element).closest('button,textarea')) { e.preventDefault(); onEnter(); } });
document.addEventListener('contextmenu', (e) => { if (!(e.target as Element).closest('input')) e.preventDefault(); });
const labelled = (label: string, input: HTMLElement, id: string) => { input.id = id; return [el('label', { htmlFor: id }, label), input]; };

function question(d: { fields: { name: string; label: string; value?: string; password?: boolean }[]; ok: string; note: string; browse: boolean }) {
  document.body.classList.add('fit'); const inputs = d.fields.map((f) => el('input', { name: f.name, value: f.value ?? '', type: f.password ? 'password' : 'text', autocomplete: 'off' }));
  const ok = () => close(Object.fromEntries(inputs.map((i) => [i.name, i.value]))); onEnter = ok;
  main.append(el('div', { class: 'fields one' }, ...d.fields.flatMap((f, i) => labelled(f.label, inputs[i], 'f' + i))), d.note ? el('p', { class: 'note warning' }, d.note) : '', okCancel(ok, d.ok)); inputs[0]?.focus(); inputs[0]?.select();
  void ns.ask('height', main.getBoundingClientRect().height);
}

function options(d: { settings: any; engines: string[]; current: string; isDefault: boolean }) {
  const s = { ...d.settings }, changed: Record<string, any> = {}, set = (k: string, v: any) => { s[k] = v; changed[k] = v; };
  const text = (k: string, more = {}) => el('input', { value: s[k], oninput: (e: any) => set(k, e.target.value), ...more }), pick = (k: string, list: [string, string][]) => { const x = el('select', { onchange: (e: any) => set(k, e.target.value) }, ...list.map(([v, n]) => el('option', { value: v }, n))); x.value = s[k]; return x; };
  const check = (k: string, label: string) => el('label', { class: 'check' }, el('input', { type: 'checkbox', checked: s[k], onchange: (e: any) => set(k, e.target.checked) }), t(label));
  const said = el('span', { class: 'note', role: 'status' }), act = (label: string, name: string) => btn(t(label), async () => { said.textContent = (await ns.ask(name)) || ''; });
  const home = text('HomePage'), days = el('input', { type: 'number', min: 0, max: 3650, value: s.HistoryDays, onchange: (e: any) => set('HistoryDays', Math.max(0, Math.round(Number(e.target.value) || 0))) });
  const setHome = (v: string) => { home.value = v; set('HomePage', v); };
  const parts: [string, HTMLElement[]][] = [
    ['x.tab.general', [el('div', { class: 'fields' }, ...labelled(t('x.startWith'), pick('StartWith', ['HomePage', 'LastPage', 'BlankPage', 'LastTabs'].map((v) => [v, t('x.start.' + v)])), 'a1'), ...labelled(t('x.homePage'), home, 'a2'), el('span'), el('div', { class: 'row wrap' }, btn(t('x.useCurrent'), () => setHome(d.current)), btn(t('x.useDefault'), () => setHome('netsurfer:start'))),
      ...labelled(t('x.searchEngine'), pick('SearchEngine', d.engines.map((e) => [e, e])), 'a3'), ...labelled(t('x.historyDays'), days, 'a4')), el('div', { class: 'row wrap' }, act('x.clearHistory', 'clearHistory'), act('x.clearData', 'clearData'), act('x.importHistory', 'importHistory')),
      el('div', { class: 'row' }, el('span', { class: 'grow' }, d.isDefault ? t('x.default.yes') : t('x.default')), act('x.default.make', 'makeDefault')), check('CheckForUpdates', 'x.upd.auto')]],
    ['x.tab.appearance', [el('div', { class: 'fields' }, ...labelled(t('x.language'), pick('Language', [['en', 'English'], ['el', 'Ελληνικά']]), 'b1')), check('ShowPanelBar', 'x.panelBar'), check('VerticalTabs', 'x.vertical'), check('ShowLinks', 'f0mnuView8'), check('ShowStatusBar', 'f0mnuView9')]],
    ['x.d.tabProtect', [check('BlockAds', 'x.d.blockAds'), check('BlockOtherCookies', 'x.d.cookies'), check('HttpsFirst', 'x.d.https'), check('CleanLinks', 'x.d.cleanLinks'), check('PrivacyControl', 'x.d.gpc')]],
    ['x.tab.browsing', [check('AllowPopups', 'x.popups'), check('PlaySounds', 'x.sounds'), check('ShowPictures', 'x.pictures'), check('RunScripts', 'x.scripts'), el('div', { class: 'fields one' }, ...labelled(t('x.userAgent'), text('UserAgent'), 'c1'))]],
  ];
  const box = el('div', { class: 'section', role: 'tabpanel' }), bar = el('div', { class: 'sections', role: 'tablist' }, ...parts.map(([k, c]) => el('button', { role: 'tab', onclick: (e: any) => { box.replaceChildren(...c); for (const b of bar.children) b.setAttribute('aria-selected', String(b === e.currentTarget)); } }, t(k))));
  const ok = () => close(changed); onEnter = ok; main.append(bar, box, el('div', { class: 'row' }, el('div', { class: 'grow' }, said), okCancel(ok))); (bar.firstElementChild as HTMLElement).click();
}

function themes(d: any) {
  let all = d; const list = el('div', { class: 'list', role: 'listbox' }), edit = el('div', { class: 'edit' }); main.append(el('div', { class: 'columns' }, list, edit), el('div', { class: 'row' }, btn(t('x.import'), () => act('import')), el('span', { class: 'grow' }), btn(t('x.close'), () => close(), { class: 'btn main' })));
  async function act(name: string, arg?: any) { const r = await ns.ask(name, arg); if (r?.builtIn) { all = r; look(r); draw(); } return r; }
  function draw() {
    const mine = all.own.find((x: any) => x.Name === all.now), shown = [{ Name: all.automatic, auto: true }, ...all.own, ...all.builtIn];
    list.replaceChildren(...shown.map((x: any) => el('div', { class: `entry${x.Name === all.now ? ' on' : ''}`, role: 'option', tabIndex: 0, 'aria-selected': String(x.Name === all.now), onclick: () => act('use', x.Name), onkeydown: (e: KeyboardEvent) => { if (e.key === 'Enter') act('use', x.Name); } }, el('i', { class: 'swatch', style: x.auto ? 'background:linear-gradient(90deg,#fff 50%,#1c2433 50%)' : x.Classic ? `background:${x.Classic === 'Plain' ? '#d4d0c8' : `${x.Classic === 'BlueSeaMarble' ? 'linear-gradient(#8cc4ec9e,#8cc4ec9e),' : ''}url(asset/marble.jpg)`}` : `background:linear-gradient(90deg,${x.Back} 40%,${x.Surface} 40% 75%,${x.Accent} 75%)` }), x.auto ? t('x.theme.auto').split(' (')[0] : x.Name)));
    list.querySelector('.on')?.scrollIntoView({ block: 'nearest' });
    if (!mine) {
      const now = all.builtIn.find((x: any) => x.Name === all.now);
      edit.replaceChildren(el('p', { class: 'note' }, t(!now ? 'x.theme.autoHint' : now.Classic ? 'x.theme.classicHint' : 'x.theme.copyHint')), el('div', { class: 'row wrap' }, btn(t('x.theme.copy'), () => act('copy', all.now)), now && !now.Classic ? btn(t('x.export'), () => act('export', all.now)) : '')); return;
    }
    const save = (o: any) => act('save', { old: mine.Name, theme: { ...mine, ...o } });
    const colour = (k: string) => el('input', { type: 'color', value: mine[k], onchange: (e: any) => save({ [k]: e.target.value }) });
    edit.replaceChildren(el('p', { class: 'note' }, t('x.theme.ownHint')), el('div', { class: 'fields' }, ...labelled(t('x.name'), el('input', { value: mine.Name, maxLength: 60, onchange: (e: any) => save({ Name: e.target.value }) }), 't0'), ...labelled(t('x.theme.back'), colour('Back'), 't1'), ...labelled(t('x.theme.surface'), colour('Surface'), 't2'), ...labelled(t('x.theme.text'), colour('Text'), 't3'), ...labelled(t('x.theme.accent'), colour('Accent'), 't4'),
      ...labelled(t('x.theme.radius'), el('input', { type: 'range', min: 0, max: 14, value: mine.Radius, onchange: (e: any) => save({ Radius: Number(e.target.value) }) }), 't5'), el('span', {}, t('x.theme.start')), el('div', { class: 'row' }, btn(t('x.theme.picture'), async () => { const p = await ns.ask('picture'); if (p) save({ Picture: p }); }), mine.Picture ? btn(t('x.theme.noPicture'), () => save({ Picture: '' })) : '')),
      el('label', { class: 'check' }, el('input', { type: 'checkbox', checked: mine.AccentFromPage, onchange: (e: any) => save({ AccentFromPage: e.target.checked }) }), t('x.theme.page')), el('div', { class: 'row wrap' }, btn(t('x.theme.copy'), () => act('copy', mine.Name)), btn(t('x.export'), () => act('export', mine.Name)), btn(t('x.delete'), () => act('delete', mine.Name))));
  }
  draw();
}

/** Bookmarks have levels from 1 to 9: what stands below a folder with a higher level is in it. */
function bookmarks(d: { items: any[]; FOLDER: string; SEPARATOR: string }) {
  const items = d.items.map((x) => ({ ...x })); let at = items.length ? 0 : -1;
  const isF = (x: any) => x?.url === d.FOLDER, isS = (x: any) => x?.url === d.SEPARATOR, end = (i: number) => { let e = i + 1; if (isF(items[i])) while (e < items.length && items[e].level > items[i].level) e++; return e; };
  const list = el('div', { class: 'list', role: 'tree', tabIndex: 0 }), form = el('div', { class: 'fields' }), said = el('span', { class: 'note', role: 'status' });
  const put = (x: any) => { const i = at < 0 ? items.length : isF(items[at]) ? at + 1 : at + 1; x.level = at < 0 ? 1 : isF(items[at]) ? Math.min(9, items[at].level + 1) : items[at].level; items.splice(i, 0, x); at = i; draw(); form.querySelector('input')?.select(); };
  const move = (way: number) => {
    if (at < 0) return; const e = end(at), block = items.slice(at, e), level = items[at].level;
    if (way < 0) { let p = at - 1; while (p >= 0 && items[p].level > level) p--; if (p < 0 || items[p].level < level) return; items.splice(at, block.length); items.splice(p, 0, ...block); at = p; }
    else { if (e >= items.length || items[e].level < level) return; const n = end(e) - e; items.splice(at, block.length); items.splice(at + n, 0, ...block); at += n; } draw();
  };
  const into = () => { let p = at - 1; while (p >= 0 && items[p].level > items[at].level) p--; if (p < 0 || !isF(items[p]) || items[p].level !== items[at].level || items[at].level > 8) return; for (let i = at, e = end(at); i < e; i++) items[i].level++; draw(); };
  const out = () => { if (at < 0 || items[at].level < 2) return; const e = end(at), block = items.slice(at, e); let q = e; while (q < items.length && items[q].level >= items[at].level) q++; for (const b of block) b.level--; items.splice(at, block.length); at = q - block.length; items.splice(at, 0, ...block); draw(); };
  const drop = () => { if (at < 0) return; items.splice(at, end(at) - at); at = Math.min(at, items.length - 1); draw(); };
  const imported = async () => { const r = await ns.ask('import'); if (r?.length) { items.push(...r); at = items.length - r.length; draw(); said.textContent = t('x.imported', r.length); } };
  function draw() { rows(); fields(); }
  function rows() {
    list.replaceChildren(...items.map((x, i) => el('div', { class: `entry${i === at ? ' on' : ''}`, role: 'treeitem', 'aria-selected': String(i === at), 'aria-level': x.level, style: `padding-left:${8 + (x.level - 1) * 20}px`, onclick: () => { at = i; draw(); }, ondblclick: () => { if (!isF(x) && !isS(x)) close({ items, goTo: x.url }); } }, el('img', { src: isF(x) ? 'asset/folder.png' : 'asset/star_small.png', alt: '' }), isS(x) ? '────────' : x.title || x.url, el('small', {}, isF(x) || isS(x) ? '' : x.url))));
    list.querySelector('.on')?.scrollIntoView({ block: 'nearest' });
  }
  function fields() {
    const x = items[at]; form.replaceChildren(); if (!x) return; const f = (k: string) => el('input', { value: x[k], oninput: (e: any) => { x[k] = e.target.value; rows(); } });
    form.append(...labelled(t('x.name'), f('title'), 'e1'), ...(isF(x) || isS(x) ? [] : labelled(t('x.address'), f('url'), 'e2')), ...labelled(t('x.comment'), f('comment'), 'e3'));
  }
  list.addEventListener('keydown', (e) => { const n = e.key === 'ArrowDown' ? 1 : e.key === 'ArrowUp' ? -1 : 0; if (n) { e.preventDefault(); at = Math.max(0, Math.min(items.length - 1, at + n)); draw(); } else if (e.key === 'Delete') drop(); });
  main.append(el('div', { class: 'row wrap' }, btn(t('x.bookmark'), () => put({ title: t('x.untitled'), url: 'https://', comment: '', data: '' })), btn(t('x.newFolder'), () => put({ title: t('x.newFolder'), url: d.FOLDER, comment: '', data: '' })), btn(t('x.separator'), () => put({ title: '', url: d.SEPARATOR, comment: '', data: '' })), btn(t('x.delete'), drop), btn(t('x.up'), () => move(-1)), btn(t('x.down'), () => move(1)), btn(t('x.right'), into), btn(t('x.left'), out)), list, form,
    el('div', { class: 'row' }, btn(t('x.import'), imported), btn(t('x.export'), () => ns.ask('export', items)), el('div', { class: 'grow' }, said), okCancel(() => close({ items })))); draw(); list.focus();
}

function links(d: { items: any[] }) {
  const items = d.items.map((x) => ({ ...x })); let at = items.length ? 0 : -1; const list = el('div', { class: 'list', role: 'listbox' }), form = el('div', { class: 'fields' });
  const rows = () => list.replaceChildren(...items.map((x, i) => el('div', { class: `entry${i === at ? ' on' : ''}`, role: 'option', 'aria-selected': String(i === at), onclick: () => { at = i; draw(); } }, el('img', { src: 'asset/star_small.png', alt: '' }), x.name || x.url, el('small', {}, x.url))));
  const draw = () => { rows(); const x = items[at]; form.replaceChildren(); if (!x) return; const f = (k: string) => el('input', { value: x[k], oninput: (e: any) => { x[k] = e.target.value; rows(); } }); form.append(...labelled(t('x.name'), f('name'), 'l1'), ...labelled(t('x.address'), f('url'), 'l2'), ...labelled(t('x.tip'), f('tip'), 'l3')); };
  const move = (n: number) => { const to = at + n; if (at < 0 || to < 0 || to >= items.length) return; [items[at], items[to]] = [items[to], items[at]]; at = to; draw(); };
  main.append(el('div', { class: 'row wrap' }, btn(t('x.add'), () => { items.splice(at + 1, 0, { name: t('x.untitled'), url: 'https://', tip: '' }); at++; draw(); form.querySelector('input')?.select(); }), btn(t('x.delete'), () => { if (at < 0) return; items.splice(at, 1); at = Math.min(at, items.length - 1); draw(); }), btn(t('x.up'), () => move(-1)), btn(t('x.down'), () => move(1))), list, form,
    el('div', { class: 'row' }, btn(t('x.import'), async () => { const r = await ns.ask('import'); if (r?.length) { items.push(...r); draw(); } }), btn(t('x.export'), () => ns.ask('export', items)), el('span', { class: 'grow' }), okCancel(() => close({ items })))); draw();
}

void ns.ask('start').then((a) => { T = a.text; document.documentElement.lang = a.language; look(a); ({ ask: question, options, themes, bookmarks, links } as Record<string, (d: any) => void>)[a.kind](a.data); });
