// The twelve looks, and themes that people make. Same colours and file format as Theme.cs of the Windows version.
export type Skin = 'GreyMarble' | 'BlueSeaMarble' | 'Plain';
export type Theme = { Name: string; Back: string; Surface: string; Text: string; Accent: string; Radius: number; AccentFromPage?: boolean; Picture?: string; Classic?: Skin };
type Rgb = [number, number, number];

export const parseRgb = (s: unknown): Rgb | null => {
  let h = String(s ?? '').trim().replace(/^#/, '');
  if (h.length === 3) h = [...h].map((c) => c + c).join('');
  return /^[0-9a-f]{6}$/i.test(h) ? [0, 2, 4].map((i) => parseInt(h.slice(i, i + 2), 16)) as Rgb : null;
};
export const hex = (c: Rgb) => '#' + c.map((v) => v.toString(16).padStart(2, '0')).join('');
const W: Rgb = [255, 255, 255], K: Rgb = [0, 0, 0];
export const mix = (a: Rgb, b: Rgb, t: number) => a.map((v, i) => Math.round(v + (b[i] - v) * t)) as Rgb;
export const luminance = (c: Rgb) => { const [r, g, b] = c.map((v) => { const x = v / 255; return x <= 0.04045 ? x / 12.92 : ((x + 0.055) / 1.055) ** 2.4; }); return 0.2126 * r + 0.7152 * g + 0.0722 * b; };
/** Contrast ratio from 1 to 21, as in WCAG. Text needs 4.5. */
export const contrast = (a: Rgb, b: Rgb) => { const x = luminance(a), y = luminance(b); return (Math.max(x, y) + 0.05) / (Math.min(x, y) + 0.05); };
/** This colour, moved towards black or white until it can be read on the given background. */
export function readableOn(c: Rgb, back: Rgb, ratio = 4.5): Rgb {
  const target = contrast(W, back) > contrast(K, back) ? W : K;
  for (let i = 0; i < 10; i++) { const m = mix(c, target, i / 10); if (contrast(m, back) >= ratio) return m; }
  return target;
}

const theme = (Name: string, o: Partial<Theme> = {}): Theme => ({ Name, Back: '#dfe6f2', Surface: '#ffffff', Text: '#16213a', Accent: '#1a3fae', Radius: 9, ...o });
export const AUTOMATIC = 'Automatic';
export const BUILT_IN: Theme[] = [
  theme('NetSurfer Light'),
  theme('NetSurfer Dark', { Back: '#10151f', Surface: '#1c2433', Text: '#e6ebf5', Accent: '#6ea0ff' }),
  theme('Deep Blue', { Back: '#00004f', Surface: '#0b1a7a', Text: '#eef2ff', Accent: '#f0a83a' }),
  theme('Aegean', { Back: '#0d5c8c', Surface: '#f4fafd', Text: '#10303f', Accent: '#0b6ea8' }),
  theme('Olive', { Back: '#d9dec5', Surface: '#fafaf2', Text: '#2b3014', Accent: '#5d6b1f' }),
  theme('Sunset', { Back: '#3a1c2c', Surface: '#4c2638', Text: '#ffeee4', Accent: '#ff9b5e' }),
  theme('Graphite', { Back: '#202020', Surface: '#2d2d2d', Text: '#f0f0f0', Accent: '#ffb84d', Radius: 4 }),
  theme('Rose', { Back: '#f3d9e0', Surface: '#fffafb', Text: '#3f1a26', Accent: '#b3305a', Radius: 14 }),
  theme('Page Colors', { AccentFromPage: true }),
  theme('Grey NS marble', { Classic: 'GreyMarble' }),
  theme('Blue-sea NS marble', { Classic: 'BlueSeaMarble' }),
  theme('Classic without marble', { Classic: 'Plain' }),
];

const rgb = (s: string, other: Rgb) => parseRgb(s) ?? other;
const colours = (t: Theme) => ({ back: rgb(t.Back, W), surface: rgb(t.Surface, W), text: rgb(t.Text, K), accent: rgb(t.Accent, [26, 63, 174]) });
export const isDark = (t: Theme) => !t.Classic && luminance(colours(t).surface) < 0.2;
export const findTheme = (name: string, own: Theme[], systemDark: boolean) => own.find((t) => t.Name === name) ?? BUILT_IN.find((t) => t.Name === name) ?? BUILT_IN[systemDark ? 1 : 0];

/** Makes any values from a file safe to use. */
export function fixTheme(t: Partial<Theme>): Theme {
  const c = colours({ ...theme(''), ...t } as Theme);
  return {
    Name: [...String(t.Name ?? '').replace(/\p{Cc}/gu, '')].slice(0, 60).join('').trim() || 'Theme',
    Back: hex(c.back), Surface: hex(c.surface), Text: hex(c.text), Accent: hex(c.accent),
    Radius: Math.min(14, Math.max(0, Math.round(Number(t.Radius ?? 9)) || 0)), AccentFromPage: t.AccentFromPage === true,
    Picture: /^[\w-]+\.(png|jpe?g|webp|gif)$/i.test(String(t.Picture ?? '')) ? t.Picture : '',
  };
}
export const writeTheme = (t: Theme) => { const { Picture: _p, Classic: _c, ...rest } = t; return JSON.stringify(rest, null, 2); };
export function readTheme(json: string): Theme {
  const t = JSON.parse(json);
  if (!t || typeof t !== 'object' || !('Accent' in t)) throw new Error('This is not a NetSurfer theme.');
  return fixTheme({ ...t, Picture: '' });
}

/** The colours of the built-in pages. */
export function pageCss(t: Theme): string {
  if (t.Classic) return `--bg: #fff${t.Classic === 'Plain' ? '' : ' linear-gradient(#ffffffdb, #ffffffdb), url(/asset/marble.jpg)'}; --fg: #0000a0; --link: #000099; --hover: #3333ff; --focus: #e09020; --line: #a7d3f6; --bar: #7fb4e6; --barbg: #fff; --dim: #4a4a68;
    --field: #fff; --fieldfg: #000; --fieldline: #3333cc; --btn: #1a3fae; --btnhot: #2f62e8; --btnfg: #fff; --btnline: #000060; --code: #eef5fd; --r: 0; --font: 13px/1.55 Verdana, "DejaVu Sans", Geneva, sans-serif; --card: transparent;`;
  const { back, surface: s, text, accent: a } = colours(t), dark = isDark(t), fg = readableOn(text, s), page = dark ? back : s, link = readableOn(a, page);
  return `color-scheme: ${dark ? 'dark' : 'light'}; --bg: ${hex(page)}; --fg: ${hex(fg)}; --link: ${hex(link)}; --hover: ${hex(mix(link, fg, 0.4))}; --focus: ${hex(readableOn(a, page, 3))}; --line: ${hex(mix(page, fg, 0.16))}; --bar: ${hex(mix(page, fg, 0.35))}; --barbg: ${hex(page)};
    --dim: ${hex(readableOn(mix(fg, page, 0.25), page))}; --field: ${hex(dark ? s : mix(page, fg, 0.04))}; --fieldfg: ${hex(fg)}; --fieldline: ${hex(mix(page, fg, 0.45))}; --btn: ${hex(a)}; --btnhot: ${hex(mix(a, fg, 0.2))}; --btnfg: ${hex(readableOn(W, a))}; --btnline: transparent;
    --code: ${hex(mix(page, fg, 0.07))}; --r: ${t.Radius}px; --font: 14px/1.55 system-ui, -apple-system, "Noto Sans", "DejaVu Sans", Arial, sans-serif; --card: ${hex(dark ? s : mix(page, fg, 0.045))};`;
}

/** The colours of the window itself. */
export function windowVars(t: Theme, pageColour?: string | null): Record<string, string> {
  if (t.Classic) {
    const sea = t.Classic === 'BlueSeaMarble';
    return { back: sea ? '#cadcea' : '#d4d0c8', surface: '#ffffff', text: '#000000', bartext: '#000000', dim: '#464646', accent: '#00006e', line: '#00006e', field: '#ffffff', radius: '0px', scheme: 'light',
      texture: t.Classic === 'Plain' ? 'none' : `${sea ? 'linear-gradient(#8cc4ec9e, #8cc4ec9e), ' : ''}url(asset/marble.jpg)` };
  }
  const c = colours(t), dark = isDark(t), page = t.AccentFromPage ? parseRgb(pageColour) : null, back = page ? mix(page, W, 0.25) : c.back, text = readableOn(c.text, c.surface);
  return { back: hex(back), surface: hex(c.surface), text: hex(text), bartext: hex(readableOn(c.text, back)), dim: hex(readableOn(mix(text, c.surface, 0.3), c.surface)), accent: hex(readableOn(c.accent, c.surface, 3)),
    line: hex(mix(c.surface, text, 0.18)), field: hex(dark ? mix(c.surface, K, 0.28) : mix(c.surface, text, 0.06)), radius: `${t.Radius}px`, scheme: dark ? 'dark' : 'light', texture: 'none' };
}
