# UpBar: Microsoft Store listing

Paste-ready text for Partner Center. Privacy policy: https://github.com/BibekPoudel38/upbar/blob/main/PRIVACY.md

## Properties

- **Category:** Utilities & tools
- **Privacy policy URL:** https://github.com/BibekPoudel38/upbar/blob/main/PRIVACY.md
- **Website:** https://github.com/BibekPoudel38/upbar
- **Support contact:** (the support email set in Partner Center) (issues: https://github.com/BibekPoudel38/upbar/issues)
- **Pricing:** Free, all markets
- **System requirements:** Windows 10 version 1809 or later, Windows 11 recommended

## Short description (≤ 270 characters)

A fast top bar for Windows 10 and 11: quick settings, live device batteries, instant search, media controls, notes, clipboard history and desktop widgets, all in one lightweight app with springy animations.

## Description

UpBar adds a clean, customizable top bar to your Windows desktop, built to be light (a ~450 KB app) and fast (240 Hz spring animations).

QUICK SETTINGS, ONE CLICK AWAY
Wi-Fi with an inline network picker, Bluetooth with device batteries, sound output and per-app volume, microphone, power mode, airplane mode, mobile hotspot, keyboard layout, screen cast, a live sound meter that warns you when it gets too loud, and shortcuts to camera, location and colour settings.

SEARCH EVERYTHING
One box finds apps (including Store apps like Settings and Calculator), jumps to Settings pages, finds your files through the Windows Search index, does maths and unit conversions, and sends anything else to the web or your favourite AI assistant.

HOVER TO PEEK
Hover the media pill for the full now-playing panel, the devices pill for every battery, a workspace dot for the windows on that desktop, or the activity chip for the whole story. Nothing steals your focus.

A SMART ACTIVITY CHIP
Downloads in progress, timers and alarms, meetings about to start with one-click Join, copied links, screen recording and low batteries, surfaced the moment they matter.

MADE FOR YOUR DESK
- Connected headphones, mice, keyboards, phones and controllers with colour-coded battery levels
- Android phone over Wi-Fi with the free KDE Connect app: battery, notifications, shared clipboard, ring and file sharing
- File shelf, clipboard history with pinned snippets, and a fast Markdown notes app (Alt+N)
- Eight desktop widgets: clock, weather, calendar, system, app grid, devices, now playing and notes
- Eleven visual styles, from Acrylic and Glass to Paper, Clay, Brutalist and Terminal
- Workspace dots, bar tinting and cursor themes
- Hides automatically for full-screen videos and games

PRIVATE BY DESIGN
No accounts, no ads, no telemetry. Everything stays on your PC. UpBar is open source on GitHub.

## Features (one per line, up to 20)

Quick settings for Wi-Fi, Bluetooth, sound, privacy and power
One search box for apps, Settings pages and files
Hover tiles for media, devices, desktops and activities
Smart activity chip for downloads, meetings, timers and links
Live battery levels for headphones, mice, keyboards and phones
Per-app volume mixer and live sound meter
Android phone link: battery, notifications, clipboard and files
File shelf and clipboard history with pinned snippets
Markdown notes with live preview (Alt+N)
Eight snap-to-grid desktop widgets
Eleven visual styles, from Acrylic to Terminal
Workspace dots for Windows virtual desktops
Hides automatically for full-screen apps
Lightweight: about 450 KB, no background polling

## Search terms (up to 7)

top bar, menu bar, status bar, quick settings, widgets, taskbar, battery

## What's new in this version

Phone link over Wi-Fi with the free KDE Connect app: battery, notifications, shared clipboard, ring and file sharing. Network speed and CPU, GPU and memory use in the bar. A pointer magnifier (hold Ctrl+Alt and scroll). Accent colour from your wallpaper, a One UI style, sharper glass widgets and Material icons in quick settings and Settings.

## Notes for certification (Submission options › Notes for certification)

UpBar is a desktop shell enhancement (a top app bar registered with SHAppBarMessage) written in C# for .NET Framework 4.8, packaged as a full-trust MSIX. No account or test credentials are needed: launch it from Start and the bar appears at the top of the primary screen. Right-click the bar or open the tray icon for Settings.

Restricted capabilities:
- runFullTrust: UpBar is a Win32 desktop app (app bar window, WinForms UI).
- unvirtualizedResources: denied three times (third report 2026-12-08). Dropped in 1.1.1: the Store build makes no HKCU writes outside its own data. Dark theme, Camera and Location tiles open their Settings pages; cursor themes use SetSystemCursor (re-applied at start); squircle icons are hidden. Tested locally as a registered package 2026-12-09.
- History: unvirtualizedResources was denied twice (second report 2026-12-01 asked for a valid support contact or website). Third request, as entered in Submission options (500 chars max):
  "Needed only for quick-settings tiles that change the user's own settings when clicked; virtualized, Windows ignores them. Writes: HKCU Themes\Personalize (dark mode), HKCU CapabilityAccessManager\ConsentStore webcam+location, HKCU Control Panel\Cursors with .cur files, and opt-in squircle icons on the user's shortcuts. No HKLM, no elevation, all reversible in-app. Support: (the support email set in Partner Center) Site: https://github.com/BibekPoudel38/upbar"
  Earlier, longer detail (second request): UpBar is a quick-settings panel, and several controls exist only to change the user's own Windows settings when clicked. With write virtualization these writes land in a private per-package copy that Windows never reads (tested: HKCU and Start menu writes were redirected and had no effect).
  - Dark theme tile: HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize.
  - Camera and location tiles: HKCU\Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore.
  - Cursor themes: HKCU\Control Panel\Cursors plus .cur files; the original scheme is backed up and restored in one click.
  - Squircle app icons (off by default): .ico files and the user's desktop/Start menu shortcuts; originals backed up and restorable.
  - Nothing goes to HKLM or system folders, nothing runs elevated, nothing changes until the user acts. Own data: %LOCALAPPDATA%\Upbar.
  - Website: https://github.com/BibekPoudel38/upbar · Support: https://github.com/BibekPoudel38/upbar/issues
- userNotificationListener: shows the user's notifications in UpBar's notification panel after the user grants Notification access. Nothing is stored or transmitted.

Other notes:
- A low-level keyboard hook (WH_KEYBOARD_LL) watches only the volume up, down and mute keys to show UpBar's own volume overlay. No other keys are read, logged or transmitted.
- The optional phone link (off by default) listens on local network ports 1714-1764 for the KDE Connect app, over TLS with a certificate pinned at pairing. UpBar doesn't download executables.
- The GitHub build has a self-updater; it's disabled in the Store build (updates come from the Store).
