<p align="center">
  <img src="docs/assets/winscreen.png" width="96" alt="WinScreen icon">
</p>

<h1 align="center">WinScreen</h1>

<p align="center">
  <strong>Stable.</strong> Features marked <em>experimental</em> may still change. Your feedback helps most right now.
</p>

<p align="center">
  <img src="https://img.shields.io/badge/status-stable-brightgreen" alt="Status: stable">
  <a href="https://github.com/DarkLian/WinScreen/actions/workflows/build.yml"><img src="https://github.com/DarkLian/WinScreen/actions/workflows/build.yml/badge.svg" alt="Build"></a>
  <a href="https://github.com/DarkLian/WinScreen/releases"><img src="https://img.shields.io/github/v/release/DarkLian/WinScreen?label=release" alt="Latest release"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6" alt="Windows 10 and 11">
  <img src="https://img.shields.io/badge/arch-x64-4c8bf5" alt="x64">
  <a href="LICENSE"><img src="https://img.shields.io/github/license/DarkLian/WinScreen" alt="MIT license"></a>
</p>

<p align="center">
  <a href="README.md">English</a> · <a href="README.zh-CN.md">简体中文</a> · <a href="README.zh-TW.md">繁體中文</a> · <a href="README.ja.md">日本語</a> · <a href="README.ko.md">한국어</a> · <a href="README.de.md">Deutsch</a> · <a href="README.fr.md">Français</a> · <a href="README.es.md">Español</a> · <a href="README.pt-BR.md">Português (Brasil)</a> · <a href="README.ru.md">Русский</a> · <a href="README.uk.md">Українська</a>
</p>

## See it in action

<p align="center">
  <a href="https://www.youtube.com/watch?v=e7Cy8dLCOQk"><img src="docs/assets/demos/video-thumbnail.png" width="640" alt="Watch the 3-minute demo on YouTube"></a>
</p>

<p align="center"><a href="https://www.youtube.com/watch?v=e7Cy8dLCOQk"><strong>Watch the 3-minute demo on YouTube</strong></a></p>

Two views at once: a video cropped to just the picture, and a page you scroll right inside its view. They follow you to another virtual desktop.

<p align="center">
  <img src="docs/assets/demos/views.gif" width="880" alt="Two views at once: a video cropped to just the picture, and a page you scroll right inside its view. They follow you to another virtual desktop.">
</p>

Freeze a view, keep a frozen copy beside it, record a clip, or cover private parts.

<p align="center">
  <img src="docs/assets/demos/picture-tools.gif" width="880" alt="Freeze a view, keep a frozen copy beside it, record a clip, or cover private parts.">
</p>

A picture or video behind any app, taking turns. A video plays its own sound, and each has its own speed and brightness.

<p align="center">
  <img src="docs/assets/demos/backgrounds.gif" width="880" alt="A picture or video behind any app, taking turns. A video plays its own sound, and each has its own speed and brightness.">
</p>

Glass fades only the page. Change how much, the text and its shadow, and see it as you go.

<p align="center">
  <img src="docs/assets/demos/glass-setup.gif" width="880" alt="Glass fades only the page. Change how much, the text and its shadow, and see it as you go.">
</p>

Keep a photo or video as it is under Dark mode and Glass.

<p align="center">
  <img src="docs/assets/demos/keep-areas.gif" width="880" alt="Keep a photo or video as it is under Dark mode and Glass.">
</p>

Anchors bring windows back with a click, from any desktop. Rest the pointer on one to see its window, or drag a file onto it to drop it there.

<p align="center">
  <img src="docs/assets/demos/anchors.gif" width="880" alt="Anchors bring windows back with a click, from any desktop. Rest the pointer on one to see its window, or drag a file onto it to drop it there.">
</p>

The toolbar on a window's title bar: pin it, put it in a corner, make it see-through or click-through, and move it with Alt+drag.

<p align="center">
  <img src="docs/assets/demos/toolbar.gif" width="880" alt="The toolbar on a window's title bar: pin it, put it in a corner, make it see-through or click-through, and move it with Alt+drag.">
</p>

## Use apps through a small view

Press **Ctrl+Alt+P** on a window for a small live view of it that stays on top. Turn on **Interactive** in the view's
menu and you can use the app right inside the view: click, type, scroll, select text and open menus. It's ready for
Chrome, Edge, Brave, Vivaldi, Firefox, Electron apps and File Explorer; for other apps it's *(experimental)*.
The real window stays hidden out of the way, so a video, chat or document stays at hand in a corner while you work.

**Enhanced hover** *(experimental)* keeps hover effects working in browsers and apps like VS Code and Discord. For an app that doesn't
work well through a view, such as a game, a click on its view can bring the real window back instead, and it hides
again when you switch away. [What works where](docs/FEATURE_COMPATIBILITY.md) lists the details.

## A picture or video behind any app

Turn on Glass for a window (**Ctrl+Alt+G**) and it can show a picture, animated GIF or video behind its text. Choose
one in **Settings → Effects** for every app, or give an app its own. A video can play its sound, and it pauses
while its window is minimized or on another desktop.
Several can take turns, and they can come from a web link too.

## Features

**Windows**
- Pin on top, with an optional colored border
- See-through, with a default level, Ctrl+Alt+wheel under the pointer, and solid again while the mouse is over it
- Click-through
- Borderless, fill the display, dark title bar
- Remember an app's setup for its windows, matched by title or class, once or every time

**Picture-in-Picture**
- Live views of a window, a whole display or part of the screen
- Crop, zoom, resize, preset sizes, presets and saved sources
- Rotate a view a quarter turn at a time, or mirror it, and still use apps through it
- Keep the original hidden and the view updating
- Mute the original's sound from the view
- Freeze a view, copy its picture or text, keep a frozen copy, record it, or cover private parts
- Brightness, contrast and Dark for a view, without changing the window
- Be told when a view's picture changes or stops changing
- Several parts of a window side by side in one view
- Keep a view's last 30 seconds, or up to 10 minutes, and save them when something happens
- Hide any view from screen sharing and screenshots, or let a view of the screen show in them
- Drag files, pictures or text onto a view to drop them into its app, and drag files or links out of one
- Use apps through a view: Chrome, Edge, Brave, Vivaldi, Firefox, Electron apps and File Explorer, and other apps, Enhanced hover and middle-click scrolling *(experimental)*
- Per-view frame limit, opacity, position lock and click-through
- Minimize views to the taskbar, hover preview and reading lens
- Views that move away from text and pictures

**Anchors**
- Floating buttons that bring a window back with a click
- Drop files on them, rest the pointer for a live preview
- Added and removed for you as windows get covered
- Minimize a window to its Anchor
- Take their windows off the taskbar, or hide them all for now
- Show on every virtual desktop, or only on their window's

**Arrange**
- Nine places on the screen, the next display, an exact position and size, the previous position
- Move and resize by holding Alt or Win and dragging, with edge snapping
- Roll up to the title bar, send to the back

**Effects**
- Dark mode for any app, keeping each color's hue
- How bright Dark mode makes pages and text, and how much color it keeps, for every app or each app
- Glass that fades only the background
- How much Glass fades, for each app or for a single window
- Light or dark text over Glass, with a soft shadow whose strength and width you can adjust
- Areas of an app's windows, such as a video, that Glass and Dark mode leave as they are, even as the page scrolls
- Crop a window (or click a part of it and keep that crop when the window is resized), or shrink it to a live tile

**Backgrounds**
- A picture, animated GIF or video behind a window's text, through Glass
- One background for every app, and apps with their own or with none
- Several pictures and videos that take turns, each with its own fit, sound, speed, brightness and Glass levels
- Pictures and videos from a web link
- Fill, fit, stretch, tile or center
- A large preview: click it to choose a file, or drop one onto it
- A video's sound, with its own volume, from the window you used last, while that window is in front
- Videos pause while their window is minimized or on another desktop, behind a game or full-screen app, and while Windows saves battery

**Everyday use**
- A toolbar on title bars, a window menu on Ctrl+right-click, and a full tray menu
- Shortcuts you can change, and a searchable list of every action
- A command line for scripts
- Settings and menus that work with the keyboard alone
- Settings that look like Windows 11's, in light or dark
- Apps to leave alone, or the only ones to work on
- Pauses during games and full-screen apps
- Runs as administrator when you want it to, for apps such as Task Manager
- Put everything back with Ctrl+Alt+R; windows come back even if WinScreen stops unexpectedly
- Automatic updates, and settings you can move to another PC
- English, 简体中文 and 繁體中文

## Install

Download **WinScreen-…-x64-Setup.exe** from [Releases](https://github.com/DarkLian/WinScreen/releases) and run it. It works on
Windows 10 (version 2004 or later) and Windows 11, on 64-bit Intel or AMD PCs (x64). See
[what works where](docs/FEATURE_COMPATIBILITY.md) for other systems and for what each feature can and can't do.

You don't need anything else installed, and it runs without administrator rights. WinScreen lives in the system tray.

The installer isn't signed, so Windows may say it doesn't recognize it. Choose **More info**, then **Run anyway**.
To remove it, go to **Settings → Apps → Installed apps** in Windows.

With [Scoop](https://scoop.sh), it installs in two lines (the portable version, updated by Scoop):

```
scoop bucket add winscreen https://github.com/DarkLian/WinScreen
scoop install winscreen
```

## Quick start

1. Click the window you want to change.
2. Press **Ctrl+Alt+T** to pin it on top, **Ctrl+Alt+P** for a live view, or **Ctrl+Alt+A** for an Anchor.
3. Click the tray icon for Settings, or right-click it for every command.
4. Press **Ctrl+Alt+R** to put every window back the way it was.

| Do this | Shortcut |
| --- | --- |
| Pin or unpin on top | Ctrl+Alt+T |
| Open or close a live view | Ctrl+Alt+P |
| Add or remove an Anchor | Ctrl+Alt+A |
| More or less see-through | Ctrl+Alt+Down / Up |
| Switch default see-through on or off | Ctrl+Alt+O |
| Click-through on or off | Ctrl+Alt+C |
| Dark mode on or off | Ctrl+Alt+D |
| Glass on or off | Ctrl+Alt+G |
| Shrink to a live tile | Ctrl+Alt+W |
| Crop or uncrop | Ctrl+Alt+X |
| Remember or forget this app's setup | Ctrl+Alt+Shift+S |
| Put this window back | Ctrl+Alt+U |
| Put every window back | Ctrl+Alt+R |
| See your shortcuts | Hold Ctrl+Alt |

The **[User Guide](docs/USER_GUIDE.md)** explains every feature.

## Q&A

### Reliability

WinScreen started out of passion, to solve problems I actually had, and it's built with a lot of help from AI agents.
I'd rather say that up front.

What I can do is check the work: changes are tested on Windows 10 and Windows 11, features that aren't reliable
yet are marked *experimental*, and reported bugs get fixed rather than left open. What I can't do alone is cover every
Windows version, PC and app. That's where your reports help most: if something doesn't work for you, please
[open an issue](https://github.com/DarkLian/WinScreen/issues).

### Why not use PowerToys?

PowerToys is an excellent general-purpose Windows utility suite. WinScreen focuses on a different set of features: interactive PiP, animated application backgrounds, floating Anchors, and advanced window customization.

WinScreen is designed to complement the Windows utility ecosystem, not replace PowerToys. These features also don't suit as a PR due to the complexity.

### How is WinScreen different from WindowTop?

WindowTop was a major inspiration for WinScreen. It is a closed-source, paid product, while WinScreen is free and open source under the MIT license.

WinScreen also develops its own features and improvements, with a particular focus on interactive PiP, application backgrounds, and window-management workflows.

### Will the project be continuously maintained?

WinScreen is a passion-driven, non-profit project. I intend to keep improving it, but community testing, bug reports, and contributions make a meaningful difference.

The MIT license also allows anyone to fork the project and continue its development.

### Is it safe?

WinScreen is fully open source. Anyone can inspect the source code, build it independently, or review changes.

WinScreen does not collect or transmit personal information. Its network access is limited to update checks and fetching background media when you explicitly provide a web link. Local diagnostic logs stay on your PC unless you choose to share them.

## Updates

In Settings, choose what WinScreen does about new versions: nothing (the default), tell you about them, or install
them for you when you close it. A portable copy can't update itself, so it tells you and opens the new version's page.
To update by hand, close WinScreen and run the newer installer. Your settings stay as they are.

## Tell us what you think

WinScreen is made by DarkLian with the help of AI agents. The best way to help is to tell us how it works for you.
[Open an issue](https://github.com/DarkLian/WinScreen/issues) to share an idea, report a problem, or mention something
small that bugs you. See **[Contributing](CONTRIBUTING.md)** for what helps most.

If WinScreen is useful to you, you can [support it on Ko-fi](https://ko-fi.com/darklian).

## Build it yourself

You need the .NET 10 SDK named in `global.json` (and MSVC C++ build tools, or Zig via `WINSCREEN_ZIG`, if you also want
to build the optional Enhanced hover helper). Run `.\build.ps1 -SkipInteractive`, and the installer appears in `dist\local`.

How each feature behaves with every kind of window, and where the code decides it, is in
[Feature compatibility](docs/FEATURE_COMPATIBILITY.md).

## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

WinScreen has applied, but isn't approved yet: SignPath Foundation wants the project to have more users first.
Until then, releases are unsigned.
Once it's approved, the installer and
WinScreen's own program files are built from this repository by GitHub Actions and signed only after the request is
approved by hand in SignPath.

- **Committers and reviewers:** [DarkLian](https://github.com/DarkLian) writes and reviews WinScreen's code, with help from AI agents. Changes from
  anyone else are reviewed by DarkLian before they're merged. Nobody else can change the code or publish a release.
- **Approvers:** [DarkLian](https://github.com/DarkLian) approves every signing request and every release.
- **Privacy:** WinScreen doesn't send anything about you or your PC anywhere. It only goes online when you ask to hear
  about new versions or have them installed, or choose **Check for updates**, and then it just asks GitHub which version
  is newest ([GitHub's privacy statement](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement)). A picture or video you give Glass as a web link is fetched from that
  address, so that site sees the request as it would from a browser. It keeps a short log on your PC to help fix
  problems, which never leaves your PC unless you send it yourself.

## License

[MIT](LICENSE)
