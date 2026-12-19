<p align="center">
  <img src="docs/assets/winscreen.png" width="96" alt="WinScreen icon">
</p>

<h1 align="center">WinScreen</h1>

<p align="center">
  <img src="https://img.shields.io/badge/status-stable-brightgreen" alt="Status: stable">
  <a href="https://github.com/DarkLian/WinScreen/actions/workflows/build.yml"><img src="https://github.com/DarkLian/WinScreen/actions/workflows/build.yml/badge.svg" alt="Build"></a>
  <a href="https://github.com/DarkLian/WinScreen/releases"><img src="https://img.shields.io/github/v/release/DarkLian/WinScreen?label=release" alt="Latest release"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6" alt="Windows 10 and 11">
  <img src="https://img.shields.io/badge/arch-x64-4c8bf5" alt="x64">
  <a href="LICENSE"><img src="https://img.shields.io/github/license/DarkLian/WinScreen" alt="MIT license"></a>
</p>

<p align="center">
  <a href="README.md">English</a> · <a href="docs/translations/README.zh-CN.md">简体中文</a> · <a href="docs/translations/README.zh-TW.md">繁體中文</a> · <a href="docs/translations/README.ja.md">日本語</a> · <a href="docs/translations/README.ko.md">한국어</a> · <a href="docs/translations/README.de.md">Deutsch</a> · <a href="docs/translations/README.fr.md">Français</a> · <a href="docs/translations/README.es.md">Español</a> · <a href="docs/translations/README.pt-BR.md">Português (Brasil)</a> · <a href="docs/translations/README.ru.md">Русский</a> · <a href="docs/translations/README.uk.md">Українська</a>
</p>

## See it in action

<p align="center">
  <a href="https://www.youtube.com/watch?v=e7Cy8dLCOQk"><img src="docs/assets/demos/video-thumbnail.png" width="640" alt="Watch the 3-minute demo on YouTube"></a>
</p>

<p align="center"><a href="https://www.youtube.com/watch?v=e7Cy8dLCOQk"><strong>Watch the 3-minute demo on YouTube</strong></a></p>

Two live views side by side: a video cropped down to just the player, and a web page you can scroll right inside the view. Both follow you across virtual desktops.

<p align="center">
  <img src="docs/assets/demos/views.gif" width="880" alt="Two live views side by side: a video cropped down to just the player, and a web page you can scroll right inside the view. Both follow you across virtual desktops.">
</p>

Freeze a view, pin a frozen snapshot beside it, record a clip, or mask sensitive areas.

<p align="center">
  <img src="docs/assets/demos/picture-tools.gif" width="880" alt="Freeze a view, pin a frozen snapshot beside it, record a clip, or mask sensitive areas.">
</p>

Set images or videos behind any app, cycling automatically. Videos can play with audio, and each item has its own speed and brightness.

<p align="center">
  <img src="docs/assets/demos/backgrounds.gif" width="880" alt="Set images or videos behind any app, cycling automatically. Videos can play with audio, and each item has its own speed and brightness.">
</p>

Glass fades only the page background. Adjust opacity, text color, and text shadow with instant live preview.

<p align="center">
  <img src="docs/assets/demos/glass-setup.gif" width="880" alt="Glass fades only the page background. Adjust opacity, text color, and text shadow with instant live preview.">
</p>

Keep photos and videos untouched when Dark mode or Glass is turned on.

<p align="center">
  <img src="docs/assets/demos/keep-areas.gif" width="880" alt="Keep photos and videos untouched when Dark mode or Glass is turned on.">
</p>

Anchors bring windows back in a single click from any virtual desktop. Hover over one to preview its window, or drag and drop a file straight onto it.

<p align="center">
  <img src="docs/assets/demos/anchors.gif" width="880" alt="Anchors bring windows back in a single click from any virtual desktop. Hover over one to preview its window, or drag and drop a file straight onto it.">
</p>

The title-bar toolbar: pin a window on top, snap it to a corner, toggle transparency or click-through, and move it anywhere with Alt+drag.

<p align="center">
  <img src="docs/assets/demos/toolbar.gif" width="880" alt="The title-bar toolbar: pin a window on top, snap it to a corner, toggle transparency or click-through, and move it anywhere with Alt+drag.">
</p>

## Use apps through a floating mini-view

Press **Ctrl+Alt+P** on any window to open a compact, always-on-top live view. Enable **Interactive** in the view's
menu to use the app directly inside that view—click, type, scroll, select text, and open menus. It works best with
Chrome, Edge, Brave, Vivaldi, Firefox, Electron apps, and File Explorer; most other apps work too.
The original window stays hidden out of the way, keeping a video, chat, or reference doc tucked neatly in a corner while you work.

**Enhanced hover** preserves hover effects in browsers and apps like VS Code and Discord. For apps
that don't play nicely inside a live view (such as games), clicking the view can bring the real window to the front
instead and automatically hide it again once you switch away. See [What works where](docs/FEATURE_COMPATIBILITY.md) for full details.

## Put an image or video behind any app

Turn on Glass for a window (**Ctrl+Alt+G**) to display an image, animated GIF, or video right behind its text. Head to
**Settings → Effects** to pick a global background or assign a custom one per app. Videos can play with sound and
automatically pause when their window is minimized or on another virtual desktop. You can cycle through multiple
backgrounds, load media directly from a web link, or show another app's window live behind your text, such as a video
behind your notes.

## Blur what others shouldn't see

Cover a whole window or just parts of it, blur parts of the screen, or blur every display at once with the privacy
screen. Covers stay blurred in screenshots, screen sharing, and recordings, and the window underneath stays usable.

## Features

**Windows**
- Always on top, with an optional colored border
- Transparency with a customizable default level, quick adjustment via Ctrl+Alt+scroll under the cursor, and auto-opaque on hover
- Click-through mode
- Borderless mode, fill display, and dark title bars
- Per-app presets matched by window title or class, applied once or automatically every time

**Picture-in-Picture**
- Live views of a single window, an entire display, or any screen region
- Crop, zoom, resize, preset dimensions, saved layouts, and saved sources
- Rotate a view in 90° increments or mirror it while keeping it interactive
- Keep the source window hidden while the live view continues updating
- Mute the source app directly from its view
- Freeze a view, copy its image or extract text (OCR), pin a frozen copy, record video, or mask sensitive areas
- Brightness and contrast for each view; Dark mode and Glass turned on from a view go to its window
- Change alerts: get notified when a view's content updates or stops changing
- Multi-region view: combine several parts of a window side by side in one view
- Replay buffer: keep the last 30 seconds (up to 10 minutes) and save a clip whenever something happens
- Hide views from screen sharing and screenshots, or let screen-capture views appear in them
- Full drag-and-drop: drop files, images, or text onto a view to pass them to its app, or drag files and links out
- Interactive views for Chrome, Edge, Brave, Vivaldi, Firefox, Electron apps, File Explorer, and most other apps, with Enhanced hover and middle-click scrolling
- Per-view frame-rate cap, opacity, position lock, and click-through
- Minimize views to the taskbar, hover previews, and a reading lens
- Auto-dodge views that move out of the way of text and images

**Anchors**
- Floating buttons that restore any window with one click
- Drag files onto an Anchor, or hover for a live preview
- Automatically appear and disappear as windows get covered or minimized
- Minimize a window straight into its Anchor
- Hide anchored windows from the taskbar, or temporarily hide all Anchors at once
- Pin Anchors across all virtual desktops or keep them on their window's desktop

**Arrange**
- Snap to nine screen positions, move to the next display, set an exact position/size, or jump back to the previous position
- Move and resize windows by holding Alt or Win while dragging, with edge snapping
- Roll a window up to its title bar or send it to the back

**Effects**
- Universal Dark mode for any app, preserving original color hues
- Fine-tune Dark mode page brightness, text brightness, and color saturation globally or per app
- Glass effect that fades only the window background
- Adjust Glass intensity per app or per individual window
- Light or dark text over Glass with a soft drop shadow (adjustable strength and spread)
- Exclude specific regions (like embedded videos) from Glass and Dark mode—and track them as you scroll
- Crop a window (or click an element to crop around it, preserving the crop on resize) or shrink it into a live tile
- Dark mode can follow Windows' own light and dark mode, and windows get their Dark mode or Glass back after WinScreen restarts

**Backgrounds**
- Display images, animated GIFs, or videos behind window text through Glass
- Show another app's window live behind Glass, kept out of sight while it plays
- Set one global background for all apps, override per app, or disable for specific apps
- Rotate through multiple images and videos, each with its own fit mode, audio, speed, brightness, and Glass settings
- Load images and videos directly from web URLs
- Fill, fit, stretch, tile, or center scaling modes
- Large preview pane: click to browse or drag and drop a file straight onto it
- Dedicated video audio volume, playing from the most recently active window while it's in focus
- Smart auto-pause when the window is minimized, on another desktop, or behind a game or fullscreen app, and optionally while Windows Battery Saver is active

**Covers**
- Blur a whole window, or just the parts you mark, while it stays usable
- Blur parts of the screen, or every display at once with the privacy screen
- Covers stay blurred in screenshots, screen sharing, recordings, and views; at the default strength, text recognition can't read them
- Adjustable blur strength and tint, with a live preview

**Everyday use**
- Title-bar toolbar, Ctrl+right-click window menu, and a complete system-tray menu
- Customizable shortcuts and a searchable list of every action, plus a shortcut sheet when you hold Ctrl+Alt
- Command-line interface (CLI) for scripting and automation
- Full keyboard navigation across settings and menus
- Native Windows 11-style Settings UI in light or dark theme
- Blocklist and allowlist: exclude specific apps or limit WinScreen to only the ones you choose
- Can pause automatically during games and fullscreen apps
- Optional elevation (run as administrator) for privileged apps like Task Manager
- Reset everything instantly with Ctrl+Alt+R—windows also restore automatically if WinScreen closes unexpectedly
- Automatic updates and portable settings you can bring to another PC
- Available in English, 简体中文, and 繁體中文

## Install

You can install WinScreen from the [Microsoft Store](https://apps.microsoft.com/detail/9phn2rwh95rg), where it's listed as **Win Screen**; it then
updates automatically through the Store. Or use the installer:

Download **WinScreen-…-x64-Setup.exe** from [Releases](https://github.com/DarkLian/WinScreen/releases) and run it.
WinScreen supports 64-bit Intel and AMD PCs (x64) running Windows 10 (version 2004 or later) and Windows 11. Check
[What works where](docs/FEATURE_COMPATIBILITY.md) for other setups and per-feature limitations.

No extra runtimes or administrator privileges are required. WinScreen runs quietly in the system tray.

Because the installer isn't code-signed, Windows SmartScreen may show a warning. Click **More info**, then
**Run anyway**. To uninstall, open Windows **Settings → Apps → Installed apps**. Uninstalling puts back any windows
WinScreen changed and asks whether to delete your settings.

If you use [Scoop](https://scoop.sh), you can install the portable version in two commands (and let Scoop handle updates):

```
scoop bucket add winscreen https://github.com/DarkLian/WinScreen
scoop install winscreen
```

## Quick start

1. Click the window you want to modify.
2. Press **Ctrl+Alt+T** to pin it on top, **Ctrl+Alt+P** to open a live view, or **Ctrl+Alt+A** to create an Anchor.
3. Click the tray icon to open Settings, or right-click it for all commands.
4. Press **Ctrl+Alt+R** at any time to restore every window to normal.

| Action | Shortcut |
| --- | --- |
| Pin / unpin on top | Ctrl+Alt+T |
| Open / close a live view | Ctrl+Alt+P |
| Add / remove an Anchor | Ctrl+Alt+A |
| Adjust transparency | Ctrl+Alt+Down / Up |
| Toggle default transparency | Ctrl+Alt+O |
| Toggle click-through | Ctrl+Alt+C |
| Toggle Dark mode | Ctrl+Alt+D |
| Toggle Glass | Ctrl+Alt+G |
| Shrink to a live tile | Ctrl+Alt+W |
| Crop / uncrop window | Ctrl+Alt+X |
| Remember / forget this app's setup | Ctrl+Alt+Shift+S |
| Reset this window | Ctrl+Alt+U |
| Reset all windows | Ctrl+Alt+R |
| Show shortcut overlay | Hold Ctrl+Alt |

See the **[User Guide](docs/USER_GUIDE.md)** for a full walkthrough of every feature.

## Q&A

### Reliability

WinScreen started as a passion project to solve everyday annoyances I ran into myself, and it's built with heavy help
from AI coding agents. I'd rather be upfront about that.

What I can guarantee is that I verify the work: changes are tested on both Windows 10 and Windows 11, and
reported bugs get fixed instead of sitting ignored. What I
can't test alone is every Windows build, hardware setup, and third-party app out there. That's where your feedback
matters most—if something breaks on your machine, please [open an issue](https://github.com/DarkLian/WinScreen/issues).

### Why not just use PowerToys?

PowerToys is a fantastic general-purpose utility suite for Windows. WinScreen focuses on a different niche: interactive
Picture-in-Picture, animated app backgrounds, floating Anchors, and deep per-window customization.

It's meant to complement tools like PowerToys, not replace them—and these features are far too specialized and complex
to fold into PowerToys as a pull request.

### How is WinScreen different from WindowTop?

WindowTop was a major inspiration for WinScreen. The biggest difference is that WindowTop is a closed-source, paid
product, whereas WinScreen is completely free and open source under the MIT license.

WinScreen also pushes in its own direction, especially around interactive Picture-in-Picture, animated app backgrounds,
and customizable window workflows.

### Will this project stay maintained?

WinScreen is a non-profit passion project. I plan to keep improving it, and community testing, bug reports, and
contributions go a long way toward keeping momentum going.

And because it's MIT-licensed, anyone is free to fork the project and carry it forward at any time.

### Is it safe?

WinScreen is 100% open source—anyone can inspect the code, review every change, or build it from source.

It collects and transmits zero personal data. Network access is strictly limited to checking for updates and fetching
background images or videos when you explicitly enter a web URL. Diagnostic logs stay locally on your PC unless you
choose to share them.

## Updates

In Settings, choose how WinScreen handles new releases: do nothing (default), notify you, or install updates
automatically when you exit the app. Portable copies can't self-update, so they notify you and open the release page
instead. To update manually, close WinScreen and run the latest installer—all your settings are preserved.

## Feedback & support

WinScreen is built by DarkLian with the help of AI agents. The best way to help is simply telling us how it works for
you. [Open an issue](https://github.com/DarkLian/WinScreen/issues) to share an idea, report a bug, or point out even a
small paper cut. Check **[Contributing](CONTRIBUTING.md)** to see what kind of feedback helps most.

If WinScreen makes your day easier, you can [support the project on Ko-fi](https://ko-fi.com/darklian).

## Build from source

You'll need the .NET 10 SDK specified in `global.json` (plus the MSVC C++ build tools, or Zig via `WINSCREEN_ZIG`, if
you also want to build the optional Enhanced hover helper). Run `.\build.ps1 -SkipInteractive`, and the installer will
be generated in `dist\local`.

For details on how each feature behaves across different window types—and where those decisions live in the codebase—see
[Feature compatibility](docs/FEATURE_COMPATIBILITY.md).

## Privacy

WinScreen sends nothing about you or your PC anywhere. It only connects to the internet when you enable update notifications/auto-updates or click **Check for updates**, in which case it simply queries GitHub for the latest release ([GitHub's privacy statement](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement)). If you supply a web URL for a Glass background, the media is fetched directly from that address, so the host sees a normal browser-like request. A brief local diagnostic log is kept on your PC for troubleshooting and never leaves your machine unless you send it yourself.

## License

[MIT](LICENSE)
