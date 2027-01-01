// The only way from NetSurfer's own window to the program. Web pages have no such thing.
import { contextBridge, ipcRenderer } from 'electron';
const api = {
  run: (name: string, arg?: unknown) => ipcRenderer.send('run', name, arg),
  pick: (i: number) => ipcRenderer.send('pick', i),
  ask: (name: string, arg?: unknown) => ipcRenderer.invoke('ask', name, arg) as Promise<any>,
  on: (f: (name: string, data: any) => void) => { ipcRenderer.on('event', (_e, name, data) => f(name, data)); },
};
export type Api = typeof api;
contextBridge.exposeInMainWorld('ns', api);
