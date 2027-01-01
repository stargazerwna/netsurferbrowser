import { START, isWeb } from './address.ts';
import { AUTOMATIC, fixTheme, type Theme } from './theme.ts';
export type SavedGroup = { Name: string; Colour: number; Collapsed: boolean };
export type SavedTab = { Url: string; Title: string; Group: number };
export type Session = { Groups: SavedGroup[]; Tabs: SavedTab[]; Active: number };

export const defaults = (language: string) => ({
  Language: language, HomePage: START, StartWith: 'HomePage' as 'HomePage' | 'LastPage' | 'BlankPage' | 'LastTabs', Session: { Groups: [], Tabs: [], Active: -1 } as Session,
  VerticalTabs: false, VerticalTabsWidth: 220, HistoryDays: 30, SearchEngine: 'Startpage', Theme: AUTOMATIC, OwnThemes: [] as Theme[], WebPanels: [] as string[],
  ShowModernMenuBar: false, ShowMenuBar: true, ShowNavigation: true, ShowLogo: true, ShowLocation: true, ShowLinks: true, ShowStatusBar: true, ShowPanelBar: true, PanelWidth: 320,
  AllowPopups: false, PlaySounds: true, ShowPictures: true, RunScripts: true, BlockAds: true, BlockOtherCookies: true, HttpsFirst: true, CleanLinks: true, PrivacyControl: true, CheckForUpdates: true, NextUpdateCheck: 0, UserAgent: '', Window: [] as number[], Maximized: false,
});
export type Settings = ReturnType<typeof defaults>;
const MOST_TABS = 500;
export const GROUP_COLOURS = 8;
const clamp = (v: unknown, lo: number, hi: number, other: number) => (Number.isFinite(v) ? Math.min(hi, Math.max(lo, v as number)) : other);

/** The file may have been changed by hand. */
export function fixSession(s: any): Session {
  const Groups = (Array.isArray(s?.Groups) ? s.Groups : []).map((g: any) => ({ Name: String(g?.Name ?? ''), Colour: Math.round(clamp(g?.Colour, 0, GROUP_COLOURS - 1, 0)), Collapsed: g?.Collapsed === true }));
  const all: any[] = Array.isArray(s?.Tabs) ? s.Tabs : [], active = all[s?.Active];
  let Tabs: SavedTab[] = all.filter((t) => typeof t?.Url === 'string' && t.Url).slice(0, MOST_TABS);
  for (const t of Tabs) { t.Title = String(t.Title ?? ''); if (!Number.isInteger(t.Group) || t.Group < 0 || t.Group >= Groups.length) t.Group = -1; }
  // The tabs of a group stand together, at the place of its first one.
  Tabs = Tabs.map((t, i) => ({ t, at: t.Group < 0 ? i : Tabs.findIndex((x) => x.Group === t.Group) })).sort((a, b) => a.at - b.at).map((x) => x.t);
  return { Groups, Tabs, Active: Tabs.indexOf(active) };
}
export function fixSettings(from: any, language: string): Settings {
  const s = defaults(language), raw = from && typeof from === 'object' ? from : {};
  // Only known names, and only values of the right kind.
  for (const k of Object.keys(s) as (keyof Settings)[]) if (typeof raw[k] === typeof s[k] && Array.isArray(raw[k]) === Array.isArray(s[k]) && raw[k] !== null) (s as any)[k] = raw[k];
  s.Session = fixSession(s.Session);
  s.VerticalTabsWidth = clamp(s.VerticalTabsWidth, 44, 800, 220); s.PanelWidth = clamp(s.PanelWidth, 200, 1200, 320); s.HistoryDays = Math.round(clamp(s.HistoryDays, 0, 3650, 30));
  s.OwnThemes = s.OwnThemes.filter((t) => t && typeof t === 'object').map(fixTheme);
  s.WebPanels = [...new Set(s.WebPanels.filter((u) => typeof u === 'string' && isWeb(u)))];
  s.Window = s.Window.length === 4 && s.Window.every(Number.isFinite) ? s.Window : [];
  if (!s.HomePage.trim()) s.HomePage = START;
  if (!['HomePage', 'LastPage', 'BlankPage', 'LastTabs'].includes(s.StartWith)) s.StartWith = 'HomePage';
  return s;
}
/** Is version a newer than version b? */
export function newer(a: string, b: string): boolean {
  const [x, y] = [a, b].map((v) => v.split('.').map(Number));
  for (let i = 0; i < 4; i++) if ((x[i] || 0) !== (y[i] || 0)) return (x[i] || 0) > (y[i] || 0);
  return false;
}
