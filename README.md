<p align="center">
  <img src="Assets/logo.png" width="96" alt="Swiftlet logo">
</p>

<h1 align="center">Swiftlet</h1>

<p align="center">
  A fast, lightweight web browser for Windows and Android, with Chrome and Firefox extensions (Windows), a built-in ad blocker and Tor windows.<br>
  <b><a href="https://github.com/KeshavKumar13/Swiftlet/releases/latest">⬇ Download the latest version</a></b>
</p>

---

## Why Swiftlet?

- **Tiny download.** Swiftlet uses the Microsoft Edge engine that's already built into Windows, so the installer is only a few MB, compared with hundreds of MB for Chrome or Firefox.
- **Extensions from any store.** Install extensions straight from the Chrome Web Store, Firefox Add-ons and Edge Add-ons.
- **Private by design.** It has a built-in ad and tracker blocker, private windows, Tor windows for anonymous browsing and an encrypted password manager.
- **Familiar.** Tabs, bookmarks, history and shortcuts work the way they do in Chrome and Firefox.

## Requirements

- Windows 10 or Windows 11 (64-bit)
- Nothing else. The Edge engine (WebView2) and .NET Framework 4.8 already come with Windows.

## Download and install

1. Open the **[latest release](https://github.com/KeshavKumar13/Swiftlet/releases/latest)** and download **`Swiftlet-Setup-x.y.z.exe`**.
2. Run it and choose where to install. The default location doesn't need administrator rights.
3. On the last page you can bring over your **bookmarks, history, settings and passwords** from Chrome, Edge, Firefox, Brave, Opera or Vivaldi.

> **Windows may warn you when you run the installer** ("Windows protected your PC"). That's because Swiftlet is new and not yet code-signed. Click **More info → Run anyway**.

**Portable version:** if you don't want to install anything, download **`Swiftlet-x.y.z-portable.zip`**, unzip it anywhere and run `Swiftlet.exe`.

## Swiftlet for Android

Works on phones and tablets with **Android 7.0 or newer**.

1. On your phone, open the **[latest release](https://github.com/KeshavKumar13/Swiftlet/releases/latest)** and download **`Swiftlet-x.y.z-android.apk`**.
2. Open the downloaded file. If Android asks, allow your browser to **install unknown apps**, then tap **Install**.
3. Optional: in Swiftlet, open **⋮ → Settings → Make Swiftlet your default browser**.

Swiftlet for Android checks GitHub for updates once a day and offers to install them (or **Settings → Check for updates now**).

**What it has:** tabs with a card view and private tabs (with their own cookies), a New tab page with your most-visited sites and pinned shortcuts, address-bar suggestions, an address bar (with the tab count and menu beside it, like Chrome) at the top or the bottom, shortcuts to sites on your phone's Home screen, Clear browsing data by time range (15 minutes to all time), bookmarks (import and export HTML files from Chrome, Firefox or Swiftlet for Windows), history, downloads, the ad and tracker blocker, **Translate to English** for whole pages and selected text, **Save chat** for ChatGPT, Claude and Grok (PDF, web page, Markdown, text), site permissions under the padlock (camera, microphone, location, cookies), find in page, desktop sites, dark mode for websites, pull to refresh, full-screen video (upright videos stay upright) with **picture-in-picture** when you leave the app, Add to Home screen, Print / save as PDF, and opening links shared from other apps.

Android doesn't let browsers like Swiftlet run Chrome or Firefox extensions, and Tor windows aren't in the Android version.

## Updating

Swiftlet checks for new versions once a day. When one is ready, an **Update** button appears in the toolbar: click it, and Swiftlet installs the update and reopens with all your tabs.

You can also check any time from **⋯ → Check for updates**, or turn automatic checks off in **Settings → Updates**.

## Features

### Browsing
- Chrome-style tabs. Drag them to reorder, drag one out to open it in its own window, or drag it onto another window's tabs to move it there.
- A clean New Tab page with search, shortcuts and themes.
- Suggestions as you type in the address bar and on the New Tab page: it completes sites you visit, matches your history and bookmarks, and shows your search engine's suggestions.
- **Translate to English.** The translate button next to the address bar (it turns blue on pages that aren't in English) shows the whole page in English; click it again for the original. Swiftlet keeps translating as you move around that site. Right-click selected text for **Translate to English** (the English appears in a bubble), or right-click a picture for **Translate image to English**: Swiftlet reads the text in it and lays the English over it. **Translate an area or picture…** lets you drag a box over anything on screen (a video frame, a chart, a scanned page). Reading other languages in pictures needs that language added in Windows Settings › Time & language › Language & region.
- **Site permissions.** Click the padlock in the address bar to see what the site may use (location, camera, microphone, notifications, and more under **More permissions**) and switch each one on or off, delete the site's cookies and data, or open **Site settings** to see and change every site's permissions in one place.
- **Save AI chats.** On ChatGPT, Claude and Grok, the save button next to the address bar saves the whole conversation, every message from the first, as a PDF, a web page, Markdown or plain text.
- Right-click a tab to reload, duplicate, mute, move it to a new window, or close other tabs / tabs to the right. A speaker shows on tabs playing sound; click it to mute.
- Right-click a bookmark to open it in a new tab, new window or private window, or copy its link; right-click a folder to open all of it in tabs, a new window or a private window.
- A full right-click menu: open links in a new tab, window or private window; search, translate or go to selected text; open images or search them with Google Lens; take a screenshot, translate the page, view its source, or **Block element…** to hide any part of a site for good.
- Find on page, zoom with a % indicator, full screen and printing.
- **Sleeping tabs.** A tab you haven't looked at for a while (1 hour unless you change it in **Settings → Performance**) stops using the processor and frees most of its memory; its icon fades. It wakes up instantly when you click it. Tabs playing sound never sleep.
- **On startup:** open the New Tab page, continue where you left off, or open your home page.
- **Restore previous session**, **Reopen closed tab** and **Reopen closed window**.
- Themes (System, Light, Dark, Blue, Green, Purple, Rose), with an option to make websites follow the dark theme.

### Extensions
- Install from the **Chrome Web Store**, **Firefox Add-ons** or **Edge Add-ons**: open an extension's page and click **Add to Swiftlet**.
- You can also install from a link, an ID, a `.crx` / `.xpi` / `.zip` file, or an unpacked folder.
- Manage everything from the puzzle-piece menu: turn extensions on or off, open their options or remove them.

### Bookmarks
- A bookmarks bar with site icons and folders. Anything that doesn't fit goes under the **»** button.
- Drag and drop everywhere: on the bar, inside folders, and from web pages.
- A **Bookmark manager** to select many items at once, move them to folders, search, and import or export HTML.

### Passwords and autofill
- Saves your logins and fills them in for you.
- Passwords are **encrypted** with your Windows account, and you can add a master password.
- Import from Chrome, Edge or Firefox (CSV), or export a backup.

### History and downloads
- Searchable history. **⋯ → History** shows recently closed tabs and recently visited pages.
- A full **download manager**:
  - Choose the download folder, or have Swiftlet ask where to save each file.
  - Choose what happens when a file with the same name already exists: ask, keep both or replace.
  - A downloads panel with progress, speed and time left, plus pause, resume, cancel and retry.
- **VirusTotal scanning** (optional): finished downloads are checked by 70+ antivirus engines. You need a free VirusTotal API key; see Settings → VirusTotal.

### Privacy and security
- **Ad and tracker blocker.** It's on by default and its lists update automatically. Use the shield button to allow ads on sites you want to support.
- **Private windows** (Ctrl+Shift+N) don't save history, cookies or form data.
- **Tor windows** (Ctrl+Shift+U) send all traffic through the Tor network, which hides your IP address from websites and your browsing from your internet provider.
  - The official Tor client is downloaded from torproject.org the first time you use it.
  - Click the padlock to see the Tor circuit for the site (entry, middle and exit relay, with their countries) and get a new circuit.
  - Tor is slower, and some sites block it.
  - For the strongest anonymity, use the official Tor Browser.
- Microsoft Defender SmartScreen protection for downloads.

### YouTube tools
Optional built-in controls, turned on in **Settings → YouTube**:
- default quality, speed and volume, plus a volume boost up to 600%
- skip ads, turn off autoplay of the next video, don't start videos by themselves
- extra player buttons: loop, screenshot, picture-in-picture and cinema mode
- theater mode, cinema mode, brightness/contrast/colour of the video
- mouse-wheel volume, no 60 fps, Shorts as normal videos, expanded descriptions
- hide Shorts, end-screen cards, comments, recommended videos or live chat

**Pause other tabs** (on by default, works on every site): when one tab starts playing, the others pause.

### Backup and import
- **Automatic backups** of bookmarks, history, passwords, settings and your extension list. They run every 6 hours to every week, and you choose what's included and where backups go.
- Restore from any backup in one click.
- Import from other browsers at any time: **Settings → Import & export**.

## Keyboard shortcuts

| Action | Shortcut |
|---|---|
| New tab / new window | Ctrl+T / Ctrl+N |
| New private window | Ctrl+Shift+N |
| New Tor window | Ctrl+Shift+U |
| Close tab / close window | Ctrl+W / Ctrl+Shift+W |
| Reopen closed tab | Ctrl+Shift+T |
| Next / previous tab | Ctrl+Tab / Ctrl+Shift+Tab |
| Bookmark this page | Ctrl+D |
| Show bookmarks bar | Ctrl+Shift+B |
| Bookmark manager | Ctrl+Shift+O |
| History | Ctrl+H |
| Downloads | Ctrl+J |
| Find on page | Ctrl+F (F3 for next) |
| Zoom in / out / reset | Ctrl + / Ctrl − / Ctrl+0 (or Ctrl + mouse wheel) |
| Focus the address bar | Ctrl+L or Alt+D |
| Reload | F5 or Ctrl+R |
| Full screen | F11 (Esc to leave) |
| Print | Ctrl+P |
| View page source | Ctrl+U |
| Clear browsing data | Ctrl+Shift+Delete |

## Your data

Everything Swiftlet stores stays on your PC in `%LOCALAPPDATA%\Swiftlet`. Passwords and your VirusTotal key are encrypted, so only your Windows account can open them. Swiftlet has no accounts, no sync servers and no telemetry.

## Uninstall

Open **Windows Settings → Apps → Installed apps → Swiftlet → Uninstall**. The uninstaller asks whether to keep your data (bookmarks, passwords and so on) or delete it.

## Help and feedback

Found a bug or have an idea? **[Open an issue](https://github.com/KeshavKumar13/Swiftlet/issues)** and describe what happened. A screenshot helps.

---

<p align="center">Crafted with ♥ by <b>Keshav Kumar</b></p>
