// The only way from the CipherSeal panel to the program. See seal.ts.
import { contextBridge, ipcRenderer } from 'electron';
contextBridge.exposeInMainWorld('nsseal', (method: string, args?: unknown) => ipcRenderer.invoke('seal', method, args ?? {}));
