# Swiftlet Browser

<img src="Assets/logo.png" width="96" alt="Swiftlet logo">

Crafted by **Keshav Kumar**.

A small Windows browser that can install extensions straight from the **Chrome Web Store**, **Firefox Add-ons** and **Edge Add-ons**.

Swiftlet runs on the **Microsoft Edge WebView2** engine, which already comes with Windows 10 and 11. Because of that, Swiftlet doesn't ship its own copy of Chromium. The app is about 1–2 MB, compared with the ~300 MB+ that Chrome takes up. It runs on .NET Framework 4.8, which is also part of Windows, so there's nothing else to install.

## Install
Download **Swiftlet-Setup-x.y.z.exe** from this repo's **Releases** page and run it.
- You choose where to install. The default (your user folder) needs no admin rights.
- The last page offers to **import bookmarks, history, passwords and settings** from your old browser before you open Swiftlet.
  You can do this later too: Start menu → **Swiftlet - Import from another browser**.
- Swiftlet checks this repo for new releases once a day and shows an **Update** button. One click installs the update and reopens Swiftlet with your tabs.

## Publish it on GitHub (once)
1. Create a **public** repository on GitHub, e.g. `Swiftlet` (public, so installed copies can see its releases).
2. In this folder:
   ```
   git init
   git add .
   git commit -m "Swiftlet 1.0.0"
   git branch -M main
   git remote add origin https://github.com/YOURNAME/Swiftlet.git
   git push -u origin main
   ```
3. Publish the first release:
   ```
   git tag v1.0.0
   git push origin v1.0.0
   ```
   GitHub Actions builds Swiftlet, builds the installer and creates a release with
   `Swiftlet-Setup-1.0.0.exe` and `Swiftlet-1.0.0-portable.zip` (about 5 minutes; watch it in the **Actions** tab).

## Ship an update
1. Change the code, then bump `<Version>` in `Swiftlet.csproj` (e.g. `1.0.1`).
2. Commit, push, and tag the same version:
   ```
   git commit -am "Swiftlet 1.0.1"
   git push
   git tag v1.0.1
   git push origin v1.0.1
   ```
3. That's it: everyone with Swiftlet installed sees **Update** within a day (or at once via ⋯ → Check for updates).

The repo that each build updates from is baked in automatically by the workflow (`-p:UpdateRepo=owner/repo`).

## Build locally
- Browser only: double-click `build.bat` (needs `winget install Microsoft.DotNet.SDK.8`), then run `publish\Swiftlet.exe`.
- Installer: also `winget install JRSoftware.InnoSetup`, then double-click `build-installer.bat` and get `installer\Output\Swiftlet-Setup-<version>.exe`.

## Installing extensions

- **From the store page:** open any extension page on chromewebstore.google.com, addons.mozilla.org or microsoftedge.microsoft.com. A blue **Add to Swiftlet** button appears on the toolbar. Click it. (The store's own "Add to Chrome" button won't work, so use Swiftlet's button instead.)
- **From the puzzle menu (🧩):** *Install from link or ID…* (paste a store link), *Install from file* (.crx / .xpi / .zip), or *Load unpacked folder*.
- Installed extensions show as icons on the toolbar. **Left-click** opens the extension's popup. **Right-click** gives you Options, Turn off and Remove.
- If an extension is already installed, its store page shows **Update in Swiftlet** instead.

### Good to know
- **Chrome extensions** install with their real store ID, so they behave the way they do in Chrome.
- **Manifest V2 extensions don't work.** Chromium-based engines dropped them. Use the MV3 version instead, for example *uBlock Origin Lite* rather than *uBlock Origin*. If an install fails because of this, Swiftlet tells you.
- **Firefox add-ons** are converted automatically. Swiftlet adds the `browser.*` API name and converts Firefox-style background scripts. Most simple add-ons work. Add-ons that rely on Firefox-only APIs (sidebars, some proxy/tab APIs) won't. If the same extension is on the Chrome Web Store, the Chrome version is the safer choice.
- **Popups** open in a small window under the toolbar icon. A few extensions that ask "which tab is active?" from their popup may act differently than in Chrome.

## Features (v1.0)
- **Tabs** in the title bar (Chrome-style), session restore, lazy-loaded restored tabs
- **New Tab page** with clock, search, shortcut tiles and backgrounds
- **Bookmarks**: star in the address bar (Ctrl+D), bookmarks bar with folders (Ctrl+Shift+B), right-click to edit/delete
- **Bookmark manager** (Ctrl+Shift+O): folders and bookmarks in any order; select any mix (Ctrl/Shift+click, Ctrl+A) and drag it anywhere or use Move to
- **Bookmarks bar**: drag items to reorder or drop them on a folder; drag links from web pages, the Bookmark manager or folder dropdowns onto it; folder dropdowns with site icons and sub-folders; **All bookmarks** button for everything that doesn't fit
- Site icons on every bookmark (saved when you visit a site, downloaded for imported ones)
- **Password manager**: offers to save logins, fills them from a native popup, encrypted vault (Windows DPAPI) plus a master password to view/copy/export
- **Import**: bookmarks (Bookmark manager → Import) from Chrome, Edge, Brave, Vivaldi, Opera, Firefox or HTML; history and passwords in Settings
- **Export**: bookmarks (HTML), history (CSV), passwords (CSV, needs the master password)
- **History** page with search, grouped by day (Ctrl+H)
- **Find on page** (Ctrl+F, Enter / Shift+Enter, F3)
- **Save passwords and autofill forms** (toggle in Settings)
- **Private windows** (Ctrl+Shift+N) and **new windows** (Ctrl+N)
- **Themes**: System, Light, Dark, Blue, Green, Purple, Rose, plus "Make websites follow the browser theme"
- **Settings** page: home page, search engine (Google, Bing, DuckDuckGo, Brave), passwords, privacy, updates
- **Auto-update** from your GitHub releases
- Extensions from Chrome Web Store, Edge Add-ons and Firefox Add-ons

| Shortcut | Action |
|---|---|
| Ctrl+T / Ctrl+W | New / close tab |
| Ctrl+N / Ctrl+Shift+N | New window / private window |
| Ctrl+Shift+T | Reopen closed tab |
| Ctrl+Tab, Ctrl+Shift+Tab, Ctrl+1…9 | Switch tabs |
| Ctrl+L / F6 / Alt+D | Address bar (Alt+Enter opens in a new tab) |
| Ctrl+D / Ctrl+Shift+B | Bookmark page / show bookmarks bar |
| Ctrl+H / Ctrl+J | History / downloads |
| Ctrl+Shift+O | Bookmark manager |
| Ctrl+F, F3 | Find on page |
| F5 / Ctrl+R | Reload |
| Alt+Left / Alt+Right / Alt+Home | Back / forward / home |
| F11 | Full screen |
| Middle-click a tab or bookmark | Close tab / open bookmark in background |

## Where things are stored
`%LOCALAPPDATA%\Swiftlet\`
- `Profile\`: cookies, history, cache
- `Extensions\`: unpacked extensions
- `extensions.tsv`: list of installed extensions
- `session.txt`: tabs that were open last time
- `bookmarks_tree.json`, `history.tsv`, `settings.json`: your bookmarks, history and settings
- `passwords.vault`: saved passwords, encrypted with your Windows account (DPAPI)
- `Home\`: the built-in pages (New Tab, History, Settings), rewritten on every start

Home page and search engine are in **⋯ → Settings**.

## Project layout
| File | What it does |
|---|---|
| `Program.cs` | Entry point, single instance, shared engine setup |
| `ImportWizard.cs` | Import wizard (bookmarks, history, settings, passwords) |
| `installer/Swiftlet.iss` | Inno Setup installer script |
| `BrowserForm.cs` | Main window: tabs, toolbar, shortcuts, extension UI |
| `ExtensionManager.cs` | Store downloads, .crx parsing, Firefox conversion, install/remove/restore |
| `Controls.cs` | Tab strip, address box, extension popup window, small dialogs |

## Password security
- The vault file is encrypted with Windows DPAPI, so only your Windows account on this PC can decrypt it.
- Showing, copying, editing or exporting a password needs Swiftlet's **master password** (stored only as a PBKDF2-SHA256 hash, 210,000 rounds). It stays unlocked for 5 minutes, or until you click **Lock now**.
- Saved logins are offered in a native Swiftlet popup, so websites can't trigger it or read the list. They're only filled into the same site they were saved for.
- Copied passwords are cleared from the clipboard after 30 seconds.
- Like Chrome on Windows, the vault doesn't protect against malware that's already running under your account.
