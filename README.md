# Silk Taskbar

Clean glass Windows 11 taskbar: apps and widgets in **one centred glass frame**, pearl-white Start and Search icons, Mac-style hover zoom, classic tray and clock, and a click on the bottom-right corner shows the desktop.

![preview](docs/preview.png)

**Widgets:** calendar, Gmail (unread count + list), music (Spotify controls), Higgsfield and YouTube shortcuts. Clicking a widget opens a glass panel.

## Instalacija (HR)

1. Gore desno **Code → Download ZIP**, pa raspakiraj.
2. Desni klik na **`install.ps1` → Run with PowerShell**. Kad Windows pita za dozvolu, klikni **Da**.
3. Traka se na par sekundi ugasi i vrati s novim izgledom. Sve se pali samo s Windowsom.
4. Gmail: klikni Gmail widget → **Prijavi se** (prijava ide izravno kod Googlea).

Treba **Windows 11 (22H2+)**, 64-bit. Ako imaš **TranslucentTB**, deinstaliraj ga: sudara se s Windhawkom i ruši traku.

**Micanje:** desni klik na `uninstall.ps1` → Run with PowerShell.

## Install (EN)

Download ZIP, extract, right-click `install.ps1` → *Run with PowerShell*, approve the admin prompt. Remove with `uninstall.ps1`.

## What it installs

- [Windhawk](https://windhawk.net) (free) + 4 mods from mods.windhawk.net: *Windows 11 Taskbar Styler* (DockLike theme with custom styles), *Taskbar Dock Animation*, *Taskbar tray system icon tweaks* (hides mic + language icons), *Taskbar height and icon size*. Settings are in `windhawk/mods.json`.
- **SilkBar** (`silkbar/`): small C# app + WebView2, built on your PC by `build.ps1` with the compiler that comes with Windows. Goes to `%USERPROFILE%\SilkBar`.
- **SilkCorner**: invisible strip in the bottom-right corner, click = show desktop.
- Taskbar settings: search as an icon, no Task View, no Widgets.

Optional: put one email address in `%USERPROFILE%\SilkBar\gmail-account.txt` to prefill the Gmail sign-in.

Higgsfield and YouTube logos belong to their owners; this project is not affiliated with them.
