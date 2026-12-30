// The language files of the Windows version, plus one per language for what differs on Mac and Linux.
export class Lang {
  readonly code: 'en' | 'el';
  private readonly text: Map<string, string>;
  private readonly english: Map<string, string>;
  /** @param read Gives the text of a language file by name. */
  constructor(code: string, read: (name: string) => string) {
    this.code = code === 'el' ? 'el' : 'en';
    this.english = load('en', read);
    this.text = this.code === 'en' ? this.english : load('el', read);
  }
  get = (key: string, ...values: (string | number)[]) => (this.text.get(key) ?? this.english.get(key) ?? key).replace(/\{(\d)\}/g, (all, i) => String(values[i] ?? all));
  /** All texts without menu accelerators, for the window. */
  all = () => Object.fromEntries([...this.english, ...this.text].map(([k, v]) => [k, v.replace(/&/g, '')]));
  /** The text without its menu accelerator. */
  plain = (key: string, ...values: (string | number)[]) => this.get(key, ...values).replace(/&/g, '');
}
function load(code: string, read: (name: string) => string) {
  const d = new Map<string, string>();
  for (const name of [`${code}.txt`, `${code}-extra.txt`, `${code}-desktop.txt`])
    for (const line of read(name).split(/\r?\n/)) {
      const eq = line.indexOf('=');
      if (eq > 0 && !line.startsWith('//')) d.set(line.slice(0, eq).trim().replace(/^\uFEFF/, ''), line.slice(eq + 1).replaceAll('\\*', '\n').replaceAll('\\?', ' '));
    }
  return d;
}
