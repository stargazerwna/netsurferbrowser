# NetSurfer for Mac and Linux

The same browser as the Windows one, in one file that needs no installation: an AppImage for Linux (64-bit Intel or AMD) and a disk image with one program for Mac (Apple and Intel processors).
It is written in TypeScript on Electron, so it brings its own Chromium. The texts, pictures, themes and built-in pages come from the Windows version in `../src`.

## Build it

It needs Node.js 24.

```
npm ci
node node_modules/electron/install.js   # fetches Electron
npm run build
npx electron .                          # starts it
node pack.mjs linux                     # or mac, on a Mac; the file is in dist
```

`npx tsc` checks the types, `npm test` tests the parts without a window, and `tests/app.test.mjs` and `tests/guard.test.mjs` (protection on the web) drive the whole program (their first lines say how).

The official files also have CipherSeal in the side panel. Its source is private and not here: `build.mjs` takes its finished files from the folder in `NETSURFER_SEAL`, and a build without them only lacks that panel (`src/seal.ts`).

The lists of ads and trackers, EasyList and EasyPrivacy, come with the npm package `@eyeo/filterlists` and are built into `out/blocker.bin`. They are only as new as that package, so raise its version before each release.
GitHub Actions does all of it on Ubuntu 24.04 and on a Mac, with the finished files.

## Good to know

- **Your data** is in `~/.config/NetSurfer` on Linux and `~/Library/Application Support/NetSurfer` on Mac. `-data <folder>` keeps it elsewhere, `-p <name>` uses another profile, `--private` opens a private window.
- **First start on Linux:** make the file executable (Properties, Permissions, or `chmod +x`). Then double-click it.
- **First start on Mac:** the program is not signed by Apple, so macOS refuses it once. Open System Settings, Privacy & Security, and press Open Anyway.
- **The sandbox on Ubuntu 23.10 and newer:** Chromium locks web pages in a sandbox, and these systems give it only to programs that they know. NetSurfer then asks at the start and, if you agree, adds a small AppArmor rule (`/etc/apparmor.d/netsurfer-browser`) with your password. Without it, a red mark in the status bar says that the sandbox is off. In a terminal: `./NetSurfer-*.AppImage --print-sandbox-rule | sudo sh`.

## Not there yet

Chrome extensions (so no NetSurfer Bookmarks extension and no Litewarden), bookmark sync (the online list opens in the side panel), saved passwords, protected video such as Netflix, and a warning list of dangerous sites.
