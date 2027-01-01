import type { LoadError } from './pages.ts';
/** The kind of failure behind a net error code of Chromium. */
export function errorKind(code: number): LoadError {
  if (code <= -200 && code > -300) return 'cert';
  if (code === -105 || code === -137 || code === -300) return 'site';
  if (code === -106) return 'offline';
  if (code === -118 || code === -7) return 'timeout';
  if ((code <= -100 && code > -118) || code === -21 || code === -15 || code === -324) return 'connect';
  return 'other';
}
