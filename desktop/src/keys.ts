// Keys and what they do. On a Mac, Cmd takes the place of Ctrl, and a few keys belong to the system.
const mac = process.platform === 'darwin';
const KEYS: Record<string, string> = {
  'Ctrl+T': 'newTab', 'Ctrl+N': 'newWindow', 'Ctrl+Shift+N': 'newPrivate', 'Ctrl+O': 'openLocation', 'Ctrl+S': 'save', 'Ctrl+P': 'print', 'Ctrl+Shift+T': 'reopen', 'Ctrl+W': 'closeTab',
  'Ctrl+F': 'find', 'F3': 'findNext', 'Shift+F3': 'findBack', 'Ctrl+G': 'findNext', 'Ctrl+Shift+G': 'findBack', 'Shift+F2': 'options', 'F1': 'contents', 'F11': 'fullScreen', 'F12': 'theater', 'Ctrl+U': 'source', 'Ctrl+Shift+I': 'devTools',
  'Ctrl+D': 'addBookmark', 'Ctrl+E': 'editBookmarks', 'F5': 'reload', 'Ctrl+R': 'reload', 'Ctrl+F5': 'reloadHard', 'Ctrl+Shift+R': 'reloadHard', 'Ctrl+F1': 'update', 'F6': 'focusAddress',
  'Ctrl+Tab': 'nextTab', 'Ctrl+Shift+Tab': 'previousTab', 'Ctrl+PageDown': 'nextTab', 'Ctrl+PageUp': 'previousTab', 'Ctrl++': 'zoomIn', 'Ctrl+=': 'zoomIn', 'Ctrl+-': 'zoomOut', 'Ctrl+0': 'zoomReset', 'Alt+Home': 'home',
  ...(mac ? { 'Ctrl+L': 'focusAddress', 'Ctrl+Y': 'history', 'Ctrl+,': 'options', 'Ctrl+[': 'back', 'Ctrl+]': 'forward', 'Ctrl+Alt+I': 'devTools' }
    : { 'Alt+D': 'focusAddress', 'Ctrl+L': 'addLink', 'Ctrl+H': 'history', 'Ctrl+M': 'menuBar', 'Alt+ArrowLeft': 'back', 'Alt+ArrowRight': 'forward', 'Ctrl+F4': 'closeTab', 'Ctrl+Q': 'exitAll' }),
};
export function commandFor(i: Electron.Input): string | null {
  if (i.type !== 'keyDown') return null;
  // Ctrl+Tab is the real Ctrl key on a Mac too.
  const main = mac ? i.meta || (i.control && i.key === 'Tab') : i.control;
  if (mac && i.control && i.key !== 'Tab') return null;
  // With another layout, such as Greek, the key says "τ" where the code says T.
  const letter = /^Key([A-Z])$/.exec(i.code)?.[1], digit = /^(?:Digit|Numpad)(\d)$/.exec(i.code)?.[1];
  const key = (main || i.alt) && letter ? (/^[a-z]$/i.test(i.key) ? i.key.toUpperCase() : letter) : i.key;
  if (main && !i.alt && !i.shift && digit && digit !== '0') return `tab${digit}`;
  const name = `${main ? 'Ctrl+' : ''}${i.alt ? 'Alt+' : ''}${i.shift && key !== '+' ? 'Shift+' : ''}${main && digit === '0' ? '0' : key}`;
  return KEYS[name] ?? null;
}
/** For the menus. */
export function acceleratorOf(command: string): string | undefined {
  const k = Object.keys(KEYS).find((x) => KEYS[x] === command);
  return k?.replace('Ctrl++', 'CmdOrCtrl+Plus').replace('Ctrl+', 'CmdOrCtrl+').replace('Arrow', '');
}
