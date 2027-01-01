# NetSurfer 4

NetSurfer Internet Browser, rebuilt on Chromium. It keeps the names and the features of
NetSurfer III (CyberStar Development Team, 2002), replaces the Internet Explorer engine inside it, and has a modern look.
The old look, with its marble, is still there as a theme.

Not related to NetSurf (netsurf-browser.org) or SSuite NetSurfer.

## Run it

Download `netsurfer4setup.exe` from [Releases](https://github.com/stargazerwna/netsurferbrowser/releases/latest) or [netsurferbrowser.com/4/](https://netsurferbrowser.com/4/), or build it yourself (see below). The build is one file, `NetSurfer.exe`, that needs no installation. NetSurfer needs Windows 10 or 11 (64-bit) and the
Microsoft Edge WebView2 Runtime, which Windows 11 includes. If the runtime is missing, NetSurfer says so and offers the download page.

The program is not signed, so Windows SmartScreen can warn about it on other computers.

Your data is in `%LOCALAPPDATA%\NetSurfer\Profiles\<name>`: bookmarks and links as `.csr` files, history and settings as JSON,
and extensions in `Extensions`.

| Command line | |
|---|---|
| `NetSurfer.exe <address>` | open a page; a running NetSurfer opens it in a new tab |
| `-p <name>` | use another profile |
| `-NetSurferProfiles` | choose a profile |
| `-data <folder>` | keep all data in another folder |

## What is in it

- **From NetSurfer III:** the marble skins, the star buttons; URL, Search and Hide Me modes in the
  Location bar; WebInfo with Compare; the MiniBrowser; FullScreen (F11) and Theater Mode (F12); the bookmark and link
  editors; profiles; the custom toolbar; translation; English and Greek; `nic:` commands.
- **New:** the Chromium engine, tabs, private windows, downloads, find in page, address suggestions, popup blocking,
  tracking prevention, sharp display on high-resolution screens, import and export of bookmarks as HTML.
- **Look:** tabs in the title bar, one address row, a side panel for bookmarks, history, web pages and extensions, and
  twelve themes. Make your own under View, Themes: colours, corners and a start page picture. Themes from the Chrome Web Store work too.
- **Retro look:** the themes Grey NS marble, Blue-sea NS marble and Classic without marble look like NetSurfer2000: blue title bar, marble rows with
  text buttons, the pyramid logo, the WebInfo sign. The star buttons of NetSurfer III are under Customize Toolbar. The drawing is in `Retro.cs` and `Skin.cs`.
- **Tab groups:** right-click a tab, Add to Tab Group. A group has a name and a colour. Click its name to collapse it, right-click it for more, and drag tabs to move them.
  Groups come back after a restart; their pages load when you open them.
- **Site settings:** the icon at the left of the address opens the panel of the page, with what the site may do (camera, location, notifications and so on)
  and a link that deletes its cookies and data.
- **Online bookmarks:** the cloud button of the side panel, or the Bookmarks menu, opens the side panel of the NetSurfer Bookmarks extension with your list beside the page. It needs a NerdID account.
- **Bookmark sync:** Bookmarks menu, "Sync with Online Bookmarks". It is off until you turn it on. Then your bookmarks and folders stay the same here and on bookmarks.netsurferbrowser.com, as private bookmarks of your NerdID account. The first time the two lists are only joined. NetSurfer keeps the last ten lists from before a change in the folder `Bookmark backups` of its profile, and asks before it deletes many bookmarks.
- **NetSurfer Mail:** when the mail program is on the computer, the CyberStar menu has an entry that opens it. The program writes its own path to `HKEY_CURRENT_USER\Software\NetSurfer Mail`, value `ExePath`, each time it starts.
- **Vertical tabs:** View, Toolbars, Vertical Tabs puts the tabs and their groups in a list at the left. Drag its edge to change the width; when narrow it shows only icons.
- **Default browser:** Options, General, "Make NetSurfer the default..." opens the right page of Windows Settings. It needs the installer.
- **Extensions:** see below.
- **Your old files:** `.csr` bookmarks and links open in the editors, and `nsh_*.dat` history in Options, General.

## Extensions

NetSurfer runs Chrome extensions. Open one in the Chrome Web Store or Edge Add-ons and press **Add to NetSurfer** in the address row,
or use Edit, Extensions, which also takes a `.crx` or `.zip` file or a folder.

NetSurfer Bookmarks, NetSurfer CipherSeal, Litewarden and uBlock Origin Lite are included, and can be turned off or removed. They are in `src/NetSurfer/Extensions`:
`netsurfer-bookmarks.crx` is the signed package from its own site, and `cipherseal.zip` is a build of CipherSeal,
whose source is private. **`cipherseal.zip` is not in this repository**, so a NetSurfer that you build yourself has no CipherSeal; the official installer has it. CipherSeal's id comes from the key in `Extensions.cs`. Never change that key: the saved vault belongs to the id.
In that build OpenPGP.js is a file of its own, `assets/openpgp.min.mjs`, unchanged, because its license (LGPL) asks that people can replace it.
`litewarden.crx` and `ublock-origin-lite.crx` are by others (GPL-3.0) and come unchanged from the Chrome Web Store, which also updates them. With another version,
change the version and source link in `THIRD-PARTY-NOTICES.txt`.

WebView2 loads extensions but has no toolbar buttons, popups, side panel, badges or shortcuts. NetSurfer adds them, with `shim.js`
in front of each extension's own scripts. Known limits:

- Extensions do not run in private windows.
- `chrome.bookmarks` and most of `chrome.downloads` do not work, so extensions built around them do not either.
- "Only when I click" access (`activeTab`) becomes lasting access. The question before installing says so.
- Updates come when you press "Check for updates". They are not automatic.

## Protection

These are on from the start, and each has a switch in Options, Protection:

- **HTTPS first:** web addresses open over https. When a site has none, or its certificate is not valid, NetSurfer asks before it opens it over http, and remembers a yes for that site. Forms that are sent over http are left as they are. Addresses and names in the local network open without a question.
- **Ads are blocked** by the included extension uBlock Origin Lite, but not in private windows, where no extension runs.
- **Cookies from other sites are blocked,** except between a few addresses of the same company that stop working without them (`CookieBlocking.Sisters`). WebView2 has no setting for it, so NetSurfer writes Chromium's own setting into the profile of the engine before it starts.
- **Trackers are blocked** by the engine's strict tracking prevention and by the list in `src/NetSurfer.Core/Tracking.cs`, which also works in private windows. It is a short list of large companies.
- **Clean links:** codes such as `fbclid` and `utm_source` are taken out of addresses, and known addresses that only count a click are skipped.
- **Global Privacy Control:** pages get the `Sec-GPC` header and `navigator.globalPrivacyControl`. Pictures, scripts and other parts of a page are asked for without the header.
- **Microsoft Defender SmartScreen**, which sends information to Microsoft.

The shield next to the star (in the classic themes: in the status bar) shows how many ads and trackers were blocked on the page and turns the protection off for the site.
While such a site is open, the engine uses its balanced level for all tabs, because it has no exceptions. In a private window the cookies stay blocked there too.
Crash reports of the engine stay on the computer. Microsoft still collects the diagnostic data of WebView2 that the settings of Windows allow.

## Error pages

When a page can't be loaded, NetSurfer shows its own page with the logo of netsurferbrowser.com, in your theme and language. Two pages still come from the engine: the warning about a bad certificate and Microsoft's red warning about dangerous sites. They stay because they protect you.

## Mac and Linux

`desktop` holds NetSurfer for Mac and Linux: one file for each, without installation, with its own Chromium inside (Electron). It has the tabs, groups, themes, languages and built-in pages of the Windows version, but no extensions yet. See [desktop/README.md](desktop/README.md).

## Android

`android` holds NetSurfer for Android, a beta for Android 8 and newer. It is written in Kotlin with plain Android views, and pages open in the phone's own Chromium engine, Android System WebView.
It has tabs and private tabs, bookmarks with import of `.csr` and HTML files, the search engines and themes of the Windows version, and English and Greek. The user agent ends in `NSBR/` too.

On by default, each with its own switch in Settings:

- Ads and trackers are blocked with EasyList and EasyPrivacy. The shield beside the address counts them and turns protection off for one site. The lists are fixed at build time. Run `android/lists.mjs` before each release to renew `lists.txt`. The places of ads are hidden in the page itself, not in frames inside it.
- Cookies of other sites are blocked. Pages of Google Drive and of Microsoft's office sites are spared, with all cookies, because Android only knows yes or no for a whole page.
- https is tried first, and NetSurfer asks before it opens a site without it. Addresses at home or at work, such as `192.168.1.1` or `nas.local`, open without a question.
- Tracking codes such as `utm_source` and `fbclid` are removed from links, and links that only pass through a tracking address go straight to the page.
- Global Privacy Control. Where the engine is too old to send its header with every request, it goes only with the addresses that NetSurfer opens itself. Scripts of pages see it in both cases.

The row of NetSurfer links on the start page comes from `https://netsurferbrowser.com/browser/start-links.json`, read together with the daily update check. It can only lead to netsurferbrowser.com.

The finished app also has CipherSeal. Its source is not public, so it is not in this repository. `SealActivity.kt` is the window for it, in a process of its own that web pages can't reach. A build without the folder in the environment variable `NETSURFER_SEAL` leaves CipherSeal out, menu and all.

It needs JDK 17 or newer and the Android SDK (platform 36):

    cd android
    ./gradlew :app:testDebugUnitTest :app:assembleDebug

A release is signed with a key that is not in this repository. Without `android/key.properties` the release build stays unsigned. Every update must have the same key.
The APK goes to `/4/` on the web site, beside the page that links to it, together with `android.json`, such as `{"versionCode":3,"versionName":"4.4.0"}`. The app reads that file at most once a day and tells the user when its number is higher than its own. Publish it last. On GitHub, publish an Android version only as a pre-release, because the download links of the Windows version follow the latest release.

## User agent

NetSurfer III was `Mozilla/4.0 (compatible; NetsurferIII; Win32; NSBR 3.0)`. NetSurfer 4 sends the normal Chromium text with
`NSBR/` and the first two numbers of the version at the end, such as `NSBR/4.4`. To find both, look for `NSBR`. You can set another text in Options, Browsing.

## Build it

Needs the .NET 10 SDK.

    dotnet build NetSurfer.slnx
    dotnet test tests/NetSurfer.Tests
    dotnet publish src/NetSurfer -c Release -o dist

The tests open real NetSurfer windows for about three minutes, and two tests need the Internet. With `NETSURFER_STORE=1` one more
test installs an extension from the Chrome Web Store into a temporary profile. Set `NETSURFER_SHOTS` to a folder to get screenshots.

| Folder | |
|---|---|
| `src/NetSurfer.Core` | file formats, addresses, commands, texts, built-in pages; no windows |
| `src/NetSurfer` | the program: Windows Forms and WebView2 |
| `tests/NetSurfer.Tests` | tests for both |
| `installer` | the installer, and the pages of the web site |
| `android` | NetSurfer for Android |

## Installer and AutoUpdate

`installer\build.ps1` makes `dist\upload\browser`. Its contents go straight into `public_html` of the web site, because its .htaccess serves `/browser/X` from `/X`:

| File | For |
| --- | --- |
| `download\netsurfer4setup.exe` | the installer |
| `download\netsurfer4web.exe` | a small installer that downloads the big one, for AutoUpdate of NetSurfer III |
| `updchk.ndf` | tells NetSurfer III about the new version |
| `netsurfer4.json` | tells NetSurfer 4 about the new version (CyberStar > AutoUpdate, and once a day) |
| `support\extra\index.html` | the notice in the WebInfo panel of NetSurfer III |

`dist\upload\donate` goes to `/donate/`, where the Support NetSurfer links lead.
`dist\upload\4` goes to `/4/`: the page about NetSurfer 4, from `installer\4`. `dist\upload\home\index.html` is the home page, which leads there.

All five belong to one build, so upload them together, the `.ndf` and `.json` last. For a new version, change `Version` in `Directory.Build.props` first.
CipherSeal is part of this build since 4.1.0. Its source is private, and its package has to be in `src/NetSurfer/Extensions` when an official installer is built.
`build.ps1 -Preview` builds the same into `dist\preview\<version>`, so that `dist\upload` stays what is published.
To try the setup without touching the computer: `netsurfer4setup.exe /test <folder>`. Run it from PowerShell, because Git Bash changes `/test` into a path and then the real setup starts.

## License

You may read, study, compile and change the source for non-commercial purposes. You may not distribute changed versions or use the NetSurfer name and logo without written permission. This is a source-available license, not an open source one: see [LICENSE.md](LICENSE.md). The components by others, such as the WebView2 SDK and .NET, are in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt). Update that file when their versions change.


## Υποστήριξη

Το NetSurfer είναι δωρεάν. Αν σου φάνηκε χρήσιμο, μπορείς να
[με κεράσεις έναν καφέ](https://ko-fi.com/stargazerwna).
