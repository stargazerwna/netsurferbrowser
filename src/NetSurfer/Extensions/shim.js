// Added by NetSurfer to the background script and the pages of an extension. WebView2 has no toolbar, side panel
// or shortcuts of its own, so this passes those requests to NetSurfer, and stands in for the parts of chrome.* that are missing.
(() => {
  const c = globalThis.chrome;
  if (globalThis.location?.protocol !== 'chrome-extension:' || !c?.runtime?.id || globalThis.__netsurfer) return;
  const hosted = globalThis.__netsurferHosted === true; // a popup, a side panel or the hidden helper page

  const ask = async (what, data = {}) => {
    try {
      const r = await fetch('https://netsurfer.internal/ext/' + what, { method: 'POST', body: JSON.stringify(data) });
      return r.ok ? await r.json() : null;
    } catch { return null; }
  };
  const makeEvent = () => {
    const list = new Set();
    return {
      addListener: f => { list.add(f); }, removeListener: f => { list.delete(f); }, hasListener: f => list.has(f), hasListeners: () => list.size > 0,
      dispatch: (...a) => { for (const f of [...list]) { try { f(...a); } catch (e) { console.error(e); } } },
    };
  };
  const callback = (promise, f) => { if (typeof f === 'function') { promise.then(f, () => f()); return undefined; } return promise; };
  const isExtensionPage = p => (p || '').startsWith('chrome-extension://');

  // An extension that names an API in its manifest expects it to be there, and would stop at its first line without it.
  const manifest = c.runtime.getManifest();
  const wanted = new Set([...(manifest.permissions || []), ...(manifest.optional_permissions || [])].filter(p => typeof p === 'string' && /^[a-z]+$/i.test(p)));
  if (manifest.commands) wanted.add('commands');
  if (manifest.omnibox) wanted.add('omnibox');
  const notApis = new Set(['activeTab', 'background', 'clipboardRead', 'clipboardWrite', 'favicon', 'geolocation', 'nativeMessaging', 'unlimitedStorage', 'declarativeNetRequestFeedback', 'webRequestBlocking', 'webRequestAuthProvider']);
  for (const name of wanted) {
    if (notApis.has(name) || c[name]) continue;
    const parts = {};
    if (name === 'commands') Object.assign(parts, {
      getAll: f => callback(Promise.resolve(Object.entries(manifest.commands || {}).map(([n, v]) => ({ name: n, description: v.description || '', shortcut: v.suggested_key?.default || '' }))), f),
    });
    if (name === 'downloads') Object.assign(parts, {
      download: (o, f) => callback(ask('download', { url: o?.url }).then(() => 1), f),
    });
    try {
      c[name] = new Proxy(parts, {
        get(t, key) {
          if (key in t || typeof key !== 'string') return t[key];
          if (key === 'then') return undefined;
          if (/^on[A-Z]/.test(key)) return t[key] = makeEvent();
          return t[key] = (...a) => callback(Promise.reject(new Error(`chrome.${name}.${key} is not available in NetSurfer`)), a.at(-1));
        },
      });
    } catch { }
  }

  // "The active tab of the current window" is the page in the NetSurfer window, not the popup that asks.
  const query = c.tabs?.query?.bind(c.tabs);
  const pageTab = async () => {
    const now = await ask('active');
    const all = (await query({})).filter(t => !isExtensionPage(t.url));
    const same = now?.url ? all.filter(t => t.url === now.url) : [];
    return (same.length ? same : all).sort((a, b) => (b.lastAccessed || 0) - (a.lastAccessed || 0))[0];
  };
  const inPage = globalThis.document && !hosted; // an options page in a tab is a normal tab
  if (query && !inPage) {
    c.tabs.query = (o = {}, f) => {
      if (!(o.active && (o.currentWindow || o.lastFocusedWindow || o.windowId !== undefined))) return callback(query(o), f);
      return callback(pageTab().then(t => t ? [t] : []), f);
    };
    for (const name of ['update', 'reload']) {
      const real = c.tabs[name]?.bind(c.tabs);
      if (!real) continue;
      c.tabs[name] = (...a) => typeof a[0] === 'number' ? real(...a)
        : callback(pageTab().then(t => real(t.id, ...a.filter(x => typeof x === 'object' && x))), a.at(-1));
    }
  }

  if (c.sidePanel) {
    c.sidePanel.open = (o, f) => callback(ask('panel').then(r => { if (!r) throw new Error('The side panel could not be opened.'); }), f);
  }
  // The engine never shows its question about optional permissions, so NetSurfer asks it.
  if (c.permissions) {
    for (const what of ['request', 'contains', 'remove']) {
      c.permissions[what] = (o, f) => callback(ask('permission', { what, permissions: o?.permissions || [], origins: o?.origins || [] }).then(r => r?.ok === true), f);
    }
  }
  const action = c.action || c.browserAction;
  if (action?.setBadgeText) {
    const text = action.setBadgeText.bind(action), color = action.setBadgeBackgroundColor?.bind(action);
    action.setBadgeText = (d, f) => { ask('badge', { text: String(d?.text ?? '') }); return text(...[d, f].filter(x => x !== undefined)); };
    if (color) action.setBadgeBackgroundColor = (d, f) => {
      const v = d?.color;
      ask('badge', { color: Array.isArray(v) ? '#' + v.slice(0, 3).map(n => (n & 255).toString(16).padStart(2, '0')).join('') : String(v ?? '') });
      return color(...[d, f].filter(x => x !== undefined));
    };
  }

  Object.defineProperty(globalThis, '__netsurfer', {
    value: {
      // What NetSurfer does when the toolbar button is pressed.
      async button() {
        const tab = await pageTab();
        const at = tab ? { tabId: tab.id } : {};
        const popup = await action?.getPopup?.(at).catch(() => '') || '';
        const panel = await c.sidePanel?.getPanelBehavior?.().catch(() => null);
        const options = await c.sidePanel?.getOptions?.({}).catch(() => null);
        return JSON.stringify({ popup, panel: panel?.openPanelOnActionClick ? options?.path || '' : '', tab: tab?.id ?? 0 });
      },
      async click(id) { c.action.onClicked.dispatch(await c.tabs.get(id)); return 'ok'; },
      async command(name) { const t = await pageTab(); (name.startsWith('_execute_') ? c.action.onClicked : c.commands.onCommand).dispatch(...(name.startsWith('_execute_') ? [t] : [name, t])); return 'ok'; },
    },
  });
})();
