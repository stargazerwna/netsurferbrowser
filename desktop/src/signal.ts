// Global Privacy Control for the scripts of web pages: "do not sell or share my data". Requests say the same with the header Sec-GPC.
import { contextBridge } from 'electron';
contextBridge.executeInMainWorld({ func: () => { Object.defineProperty(Navigator.prototype, 'globalPrivacyControl', { get: () => true, configurable: true, enumerable: true }); } });
