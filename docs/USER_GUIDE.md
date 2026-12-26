# WinScreen User Guide

[English](USER_GUIDE.md) · [简体中文](translations/USER_GUIDE.zh-CN.md) · [繁體中文](translations/USER_GUIDE.zh-TW.md) · [Back to README](../README.md)

To see the features first, [watch the full demo on YouTube](https://www.youtube.com/watch?v=-CEmz6qlaws) (11:13).

## Getting started

After installing WinScreen, its icon appears in the system tray (click the small overflow arrow if you don't see it).

- **Click** the tray icon to open **Settings**. You can also pin WinScreen to the taskbar or launch it from Start—doing so opens Settings as well, starting WinScreen first if it isn't running yet.
- **Right-click** the tray icon for **New view**, **Open views**, the last window you used, **Settings**, and **Exit**. **Open views** lists your views, and windows with Glass, Dark mode or blur, each with a way back. **All windows** holds **Privacy screen**, **Blur part of the screen**, **Restore all windows** and the actions that work on every window at once, such as **Unpin all windows** or **Pause backgrounds**; they're greyed out while there's nothing for them to change. **Help and diagnostics** holds update checks, **Save diagnostics**, and **About**. Menus stay open while you toggle options on or off so you can change several settings at once.
- **Shortcuts** apply to the currently focused window, while commands in the tray menu apply to the last window you used, shown below **Open views**.
- **Hover** over the middle of a window's title bar (or a browser's tab row) to reveal the floating toolbar. In **Settings → Toolbar**, you can set it to open from the minimize button instead, or from either location.

## Shortcuts

You can customize or clear any shortcut in **Settings → Actions and shortcuts**. Click a shortcut and press your new key combination, or press Delete to clear it. Click the reset button beside a modified shortcut to restore its default, or click **Reset all shortcuts** to reset everything at once. Use **Press keys** to check what a key combination does or whether it's free to assign. You can also filter the list to show only actions with shortcuts, modified shortcuts, or shortcuts that aren't working.

Hold **Ctrl+Alt** briefly anywhere to view your shortcut overlay. Keep holding Ctrl+Alt and press a key to trigger an action, or release to dismiss it. You can disable this overlay on the same settings page.

| Action | Shortcut |
| --- | --- |
| Pin / unpin on top | Ctrl+Alt+T |
| More opaque / more see-through | Ctrl+Alt+Up / Down |
| Toggle default transparency | Ctrl+Alt+O |
| Toggle click-through | Ctrl+Alt+C |
| Open / close a live view | Ctrl+Alt+P |
| Add / remove an Anchor | Ctrl+Alt+A |
| Dark mode | Ctrl+Alt+D |
| Glass | Ctrl+Alt+G |
| Shrink to a live tile | Ctrl+Alt+W |
| Crop / uncrop window | Ctrl+Alt+X |
| Remember / forget this app's setup | Ctrl+Alt+Shift+S |
| Reset this window | Ctrl+Alt+U |
| Reset all windows | Ctrl+Alt+R |

Other actions—such as snapping a window to a corner—start unassigned until you bind a shortcut to them. The same applies to view-specific actions: **Keep hidden**, **Interactive** or **Watch only**, **Use the original, then hide it again** or **Go to original window**, **Mute the original**, **Freeze**, **Rotate or mirror**, **Reset crop and zoom**, **Minimize view** / **Restore view**, **Capture**, **Freeze a copy**, **Copy text**, **Record**, **Save the last ...**, and **Blur parts**. These target the view belonging to the active window, falling back to the view under the pointer or the last view you hovered over; pressing the shortcut for a minimized view restores it.

<p align="center"><img src="assets/screenshots/settings-actions.png" width="880" alt="Settings, Actions and shortcuts page"></p>

## Pin and see-through

- **Ctrl+Alt+T** keeps a window pinned above all others.
- **Ctrl+Alt+Up/Down** adjusts window opacity in 10% steps down to 0%. At 0% the window is completely invisible, though it still captures clicks.
- **Ctrl+Alt+O** toggles between fully opaque and your default opacity level (configured in **Settings → Appearance**).
- **Ctrl+Alt+C** enables click-through so mouse clicks pass straight through the window to whatever lies behind it. Press it again to turn click-through off.

If you ever lose sight of or can't click a window, press **Ctrl+Alt+R** to restore every window to normal.

If another app overrides "always on top" on a pinned window, WinScreen automatically re-pins it. If an app modifies its own transparency, WinScreen releases its opacity and click-through overrides on that window and notifies you.

**Ctrl+Alt+wheel** adjusts the opacity of whichever window is under the pointer. In **Settings → Appearance**, you can turn that off, set the default opacity, and highlight pinned windows with a colored border.

## Picture-in-Picture views

Press **Ctrl+Alt+P** to open a compact live view of the active window, and press it again to close it. By default, the source window is hidden while its view is open so the live view keeps updating even when other windows overlap it. To bring the original window back while keeping the view open, uncheck **Keep hidden** under **Options** in the view's menu.
To capture an entire display or a custom screen area, right-click the tray icon and select **New view**. For a custom area, choose **Region** and drag across the screen.
To save a view for later, choose **Presets → Save this source** in the view's menu. It remembers the source along with the view's current layout (size, screen position, crop, and options), so you can reopen it anytime from **Saved sources** in the tray menu or under **New view**.

<p align="center"><a href="https://www.youtube.com/watch?v=-CEmz6qlaws&t=142s"><img src="assets/demos/view-watch.gif" width="880" alt="Two parts of one window side by side in one live view."></a></p>

| On a view | Action |
| --- | --- |
| Drag | Move the view |
| Wheel | Resize the view |
| Ctrl+wheel | Zoom in; Ctrl+double-click to zoom out |
| Shift+drag or middle-button drag | Pan across a cropped or zoomed view |
| Ctrl+drag | Crop to a selected region; Ctrl+double-click to remove crop |
| Right-click | Open the view's menu (with **Go to it** near the top) |

Every view has a title bar above the picture (or below it when near the top of the screen, or inset at the top edge when filling the display). Hover over the view to reveal the title bar, drag it to move the view, or use its buttons to minimize or close it. Drag any edge or corner to resize—when you get close to the source window's native size, it snaps cleanly to 1:1 scale. **Keep aspect ratio** under **Options** is enabled by default. The title bar fades out automatically once you move the pointer away; to keep it visible at all times, enable **Always show title bar** under **Options**, or set it as the default for new views in **Settings → Picture-in-Picture**.

**Useful options in the view's menu**

- **Keep hidden** (under **Options**): enabled by default for new views unless you turn off **Hide the original window for new views** in **Settings → Picture-in-Picture**. It hides the original window and removes it from the taskbar and Alt+Tab where supported. Uncheck it to reveal the original window again; closing the view also restores it.
  Some apps—such as web browsers—stop rendering when completely covered by other windows. When **Keep hidden** is off, WinScreen keeps them rendering by making the covered window invisible in place while fully obscured, then restoring it normally the moment any part becomes visible or you switch to it.
- **Mute the original:** mutes only that app's audio without affecting anything else. For web browsers, this mutes the entire browser process, so the menu item reads **Mute the browser**. Audio returns automatically when you unmute, restore the window, close the view, or exit WinScreen. Apps you had already muted yourself stay muted.
- **Size** and **Options:** configure the view's preset size, frame-rate limit, scaling mode, opacity, position lock, click-through, and auto-dodging behavior individually for that view. **Options** also holds **Keep hidden**, **Enhanced hover**, and **Middle-click scrolling**, with **Help and diagnostics** at the bottom.
  For scaling, **Best** works great for almost everything; **Pixelated** preserves sharp square pixels for pixel art, and **Soft** blends pixels smoothly for video.
- **Hide from screen sharing and screenshots** (under **Options**): excludes the view from video calls, screen recordings, and screenshots so private views stay visible only on your monitor. To start new window views hidden, turn on **Hide new views from screen sharing and screenshots** in **Settings → Picture-in-Picture**. Views of a full display or screen region start hidden by default—you can unhide them, except while the view overlaps the screen region it is capturing (to prevent infinite mirror feedback). Views with **Move away from text and images** enabled are always hidden from captures.
- **Presets:** save a view's appearance (crop, size, position, and options) under a custom name and apply it to any view later.
- **Freeze:** pauses the view on its current frame while the underlying window continues running. You can still move, resize, crop, and zoom a frozen view, though you can't interact with the app through it. Select **Freeze** again to resume live updates.
- **Rotate or mirror** (under **Picture**): rotate the view in 90° increments or flip it horizontally/vertically. You can still interact with the app through a rotated or mirrored view—clicks, drags, and typing map accurately to what you see. Native app menus stay upright, and **Upright** resets orientation. Saved with presets.
- **Effects and brightness** (under **Picture**): **Dark** and **Glass** here are the window's own. Turn either on, from the view or from the window, and both have it, with the window's Effect settings, which you can also open here; a window the view keeps hidden gets it back when it shows again. Glass lets a chat or lyrics window float see-through over a video, and needs a graphics card. **Brightness** and **Contrast** change the view only; captures and recordings include them. **Original colors** resets those two. Saved with presets.
- **Notify when content changes** (under **Picture**): notifies you once when anything in the view updates—or when activity stops for 5, 15, or 60 seconds—such as a new chat reply, a finished download, or a completed build. Blinking cursors and the pointer are ignored; a change under a blurred part still counts, without being shown. Keep the view open to monitor it; minimized views do not watch for changes.
- **Show several areas** (under **Picture**): drag across up to four regions of a window to display them side by side in a single view (for example, watching two metrics from opposite corners of a dashboard). While showing multiple regions, the view is watch-only and stays upright. **Reset crop and zoom** returns to the full window. Saved with presets.
- **Capture:** copies the view's image—preserving its current crop, zoom, and rotation—at the source window's native sharpness. Like Windows' Snipping Tool, it also saves an image file to your Screenshots folder; in **Settings → Picture-in-Picture**, you can pick a different folder and choose **Save only** or **Copy only** under **Capture**. Works regardless of overlapping windows, view opacity, or whether the view captures a display or screen region.
- **Freeze a copy** (under **Picture**): pins a separate frozen snapshot window beside the live view while the view continues updating. You can move it, resize it with the mouse wheel, Ctrl+drag to crop, Ctrl+wheel to zoom, middle-drag to pan, and Ctrl+double-click to reset. Right-click it for **Capture** (copy, save, or both), **Copy text**, **Opacity**, **Reset crop and zoom**, or **Close**. Shortcuts: **Ctrl+C** copies, **Ctrl+S** saves, and **Esc** closes.
- **Copy text** (under **Record & blur**): drag across specific text—or simply click to capture all text in the view—to copy it to the clipboard. Because it uses OCR on the rendered image, it works even on videos, games, remote desktops, and unselectable web pages, powered by Windows' built-in text recognition for your installed languages.
- **Record** (under **Record & blur**): records a video of the view at its frame rate (or the rate configured in Settings), preserving crop, zoom, and rotation, with blurred areas kept blurred in every frame. A red dot indicates active recording. Choose **Stop recording**, then click the notification on the view to locate the file. Minimizing or closing the view also stops and saves the recording. Like Snipping Tool, recordings save to **Videos\Screen Recordings** by default; in **Settings → Picture-in-Picture**, you can choose another folder and turn off **Record the app's sound** (muted views record silence). Works even when the view is covered by other windows, as well as on display/region views (without audio). On Windows 10, a view cannot record while its original window is kept hidden.
- **Last 30 seconds** (under **Record & blur**): turn on **Keep the last 30 seconds** to continuously buffer the view's last half-minute (including app audio unless you turned it off). **Save the last 30 seconds** exports that buffer as a video clip in your recordings folder whenever you want to save something that just happened. You can change the buffer length from 10 seconds up to 10 minutes in **Settings → Picture-in-Picture**. Nothing is retained once the view closes, and buffering pauses while **Record** is active.
- **Blur parts** (under **Record & blur**): drag across any sensitive content (such as an email address or private message) to blur it in the view. Blurred areas stay blurred in captures, frozen copies, recordings, and screen sharing, Copy text can't read them, and they stay aligned through zooming, cropping, rotation, **Freeze**, **Keep hidden**, and minimizing (and are saved with presets). Click a blurred area in the editor to remove it, or choose **Remove blur**. A view of a window with blurred parts blurs them too.
- **Interactive** lets you point, click, select text, drag, and scroll directly inside the view. It works best with Chrome, Edge, Brave, Vivaldi, Firefox, Electron apps, and File Explorer; most other apps work too.
  **Keep hidden** stays checked and locked while **Interactive** is active, restoring your previous visibility setting when turned off.
  To start every new view as **Interactive**, turn on **Turn on interactive mode for new views** in **Settings → Picture-in-Picture**.
  Drag the view's title bar to move it, or hold **Alt** and drag anywhere on the picture. Menus open near the pointer, and if an app displays a modal prompt, the original window comes forward so you can respond. Keyboard focus returns to your previous window when you move away.
  When an elevated (administrator) app is in the foreground, click once inside the view before it can track the pointer.
  On Windows 11, IME candidate lists and the emoji panel open right next to your text cursor inside the view.
  Microsoft Store apps (such as Calculator) work too—they retain their taskbar button, and clicking it brings up the app.
  On some modern UI controls in Store apps and parts of File Explorer, clicking, right-clicking, and scrolling work, while hover, drag, and text selection may not.
  By default, browser cursor icons update normally, though hover highlights and tooltips may not persist.
  **Enhanced hover** keeps hover effects alive while interacting through a view. WinScreen enables it automatically for well-supported apps: Chrome, Edge, Brave, Vivaldi, Firefox, Electron apps like VS Code and Discord, and many traditional desktop apps like Word and Notepad++. For other apps, including File Explorer, turn it on under **Options** in the view's menu, and WinScreen remembers it for that app. Don't use it with online games: their anti-cheat could mistake it for cheating. Requires a 64-bit Intel or AMD PC. See the [compatibility table](FEATURE_COMPATIBILITY.md) for tested apps; native tooltips may still be unavailable.
  With **Enhanced hover** active, native middle-click auto-scrolling works in browsers as well as VS Code and Discord. Where it doesn't, WinScreen's own **Middle-click scrolling** takes over: middle-click, and move the pointer away from the anchor point. Middle-click again, left-click, or press **Esc** to stop. To keep the app's own middle-click action instead, turn it off under **Options** in the view's menu, or for new views in **Settings → Picture-in-Picture**.
  A few apps (such as PowerShell ISE) cannot be hidden by Windows; WinScreen will let you know if this happens.
- **Go to it** brings up the real window. With **Keep hidden** on, it comes back to its previous position and hides again once you switch away, which suits apps that don't work well inside a view, such as games. To make clicking a view always do this for a specific app, add it under **Show original** in **Settings → Picture-in-Picture**. Java-based apps always use this behavior. If a click inside a view fails to reach the app, the view displays a notice—click it to use the original window instead, or enable **Show original** permanently if it keeps happening.
- **Drag onto a view:** drag a file, image, or text snippet onto a view and the real window pops up beneath your pointer so you can drop it straight in, hiding again as soon as you release the mouse button.
- **Drag out of a File Explorer view:** drag a file out of a File Explorer view onto another window, the desktop, or another view. The view steps aside while you drag and returns once you drop (files can't be dropped back into the same view).
- **Drag links out of a browser view:** drag links out of Chrome, Edge, Brave, or Vivaldi views onto another window, the desktop, or another view in the exact same way.

Views temporarily pause direct interaction while a WinScreen menu or the system tray overflow panel is open.

When Windows cannot hide the yellow capture border, hidden originals automatically fall back to **Standard** mode and switch back to your preferred mode once shown.

In **Settings → Picture-in-Picture**, you can enable a **Hover preview** (for compact views) or a **Reading lens**. Minimized views—and minimized windows that have an open view—remain on the taskbar unless you turn that off there.

## Anchors

An Anchor is a compact floating button tied to a window. Press **Ctrl+Alt+A** to add or remove one.

- **Left-click** restores and focuses the window.
- **Right-click** opens a menu to show, minimize, or close the window, or to open a view or a tile for it.
- **Middle-click** closes the window.
- **Drag a file over an Anchor** to bring its window to the front so you can drop the file inside. If the window has a view, the view comes forward instead.
- **Drag an Anchor** to put it somewhere else. It comes back to that spot if it goes and returns.
- **Hover** over an Anchor for a live preview of the window. It also tells apart two Anchors of the same app.

Choosing **Anchor → Minimize to an Anchor** in the window menu creates an Anchor and minimizes the window in one step.

In **Settings → Anchors**, you can let WinScreen automatically add Anchors for completely covered windows, and for minimized windows too if you like, and remove them once those windows become visible again. To keep an automatic Anchor, choose **Keep this Anchor** in its menu. You can also configure where new Anchors appear, the maximum count, their size and visual style (dark, light, or icon-only), whether they dodge text and images, and whether manually anchored windows are hidden from the taskbar. Anchors placed **Near the window** move with it. A small notch on an Anchor indicates that its window currently has a view or a tile. **Restore all windows** removes the Anchors you added and leaves automatic ones. Choose **Hide all Anchors** under **All windows** in the tray menu to temporarily hide them until you show them again.

Anchors appear across all virtual desktops by default, and clicking one switches to its window's desktop. To show each Anchor only on its own desktop, turn off **Show Anchors on every desktop** in **Settings → Anchors**.

## Arrange windows

<p align="center"><a href="https://www.youtube.com/watch?v=-CEmz6qlaws&t=531s"><img src="assets/demos/tools.gif" width="880" alt="A window is moved and resized from anywhere with Alt+drag, then shrunk to a small live tile."></a></p>

The toolbar's **Arrange window** button gathers all window-positioning tools in one place:

- Nine snap positions on the screen (corners, edges, and center).
- **Move to next display**.
- Common window dimensions, such as 1280 × 720.
- **Exact position and size** input.
- **Back to previous position**.
- **Send to bottom** (behind all other windows).
- **Roll up** to the title bar.

On a maximized window, picking a snap position or exact coordinates restores it to its normal window state at that location.

The toolbar's **Opacity** button opens an opacity slider alongside **Use default opacity**. Its **Window menu** button gives access to the remaining window commands not already pinned to your toolbar, such as **Copy** and **Open file location**. Customize which buttons appear in **Settings → Toolbar**.

Hold **Alt** and drag anywhere inside a window: left-drag moves the window, and right-drag resizes it from the nearest edge. This works on maximized windows too, and pressing **Esc** cancels and restores the window. Dragging a window to the left or right screen edge snaps it to half-screen, to a corner for a quarter-screen, or to the top edge to maximize it. **Ctrl+right-click** a window to open its menu. In **Settings → Mouse gestures**, you can turn either one off, hold **Win** instead of **Alt**, or leave certain apps alone.

The tray and window menus also include an **Opacity** slider, plus **Glass mode**, **Dark mode**, and **Blur window**, with the remaining effects and **Dark title bar** under **Effects**. **Anchor** holds **Anchor** and **Minimize to an Anchor**. **Arrange window** starts with a nine-position grid and also holds **Borderless** and **Fill display**, while **Remember setup**, **Window information**, **Copy**, and **Open file location** live under **More**. **Borderless** and **Fill display** work even on apps that draw custom title bars (such as web browsers), whereas **Dark title bar** applies only to standard Windows title bars.

<p align="center"><img src="assets/screenshots/window-menu.png" width="360" alt="A window's menu, with the Effects menu open"></p>

## Effects

- **Dark mode** inverts light and dark tones while leaving already-dark windows untouched.
- **Glass** makes a window's background transparent so your desktop or custom background shows through.
- **Crop** keeps only the region you drag over, letting clicks on the cropped-out area pass through to windows behind it. Click a highlighted UI element instead of dragging to keep that element cropped even when the window is resized. A view of a cropped window shows just that part.
- **Shrink** collapses a window into a compact live tile. Click the tile to restore the full window. Dark mode or Glass is paused while shrunk and resumes automatically when restored.

<p align="center"><a href="https://www.youtube.com/watch?v=-CEmz6qlaws&t=426s"><img src="assets/demos/dark.gif" width="880" alt="Dark mode is turned on for two apps with a shortcut."></a></p>

A window can use either **Dark mode** or **Glass**, not both—turning one on switches the other off.

Dark mode inverts brightness while preserving each color's original hue, which also inverts photos and videos. Raising **Keep colors** pulls colorful elements like images closer to their original colors while pages and text remain inverted (very high values can make colored text look slightly rough). To leave a specific region completely untouched, see **Keep pictures and video solid** below. Glass fades colors close to the page background while keeping text sharp. On a PC without a GPU, neither effect can exclude specific regions, and plain Glass turns a single exact background color transparent (passing clicks through those pixels). Both effects are configured in **Settings → Effects**, with **Background**, **Glass**, and **Dark mode** cards for **Every app** as well as any individual app you add. On Windows 10, Windows draws a yellow border around a window while these GPU effects are active. If a window using Dark mode or Glass ever stops accepting clicks, WinScreen automatically turns the effect off and notifies you; for apps designed to be click-through (such as desktop pets), you can disable this safeguard under **For every app**.

When WinScreen restarts or updates, the same windows get their Dark mode or Glass back; turn off **Bring back Glass and Dark mode when WinScreen starts again** under **For every app** if you'd rather not. Turn on **Dark mode follows Windows** to keep Dark mode only while Windows itself is dark: switching Windows to light mode takes it off, and switching back puts it on again. **Turn off Glass and Dark mode everywhere** under **All windows** in the tray menu clears every window at once.

### A picture or video behind Glass

In **Settings → Effects**, pick images, animated GIFs, or videos to display behind the text of windows using Glass, or click **Add a link** to load media from a web URL. **Add a window** lets you pick an open window to show live behind Glass, such as a video behind your notes. The window is kept out of sight while it plays, even if it was minimized. To use it, pick it from the taskbar or Alt+Tab; it hides again when you switch away. It comes back when you turn Glass off or remove it from the background. If that window closes—for example, when its app restarts—Settings marks it **(closed)** and the app's largest window shows instead, without being kept out of sight; select the closed item and choose **Add a window** to pick its replacement. **Every app** defines the global background, Glass, and Dark mode defaults for all apps; add an individual app to give it a custom background or disable backgrounds for it (`None for this app`). The preview pane shows how the media fits, and you can drag and drop files directly onto it. To make the background show through more strongly, lower **Page** under Glass.

Add multiple items to cycle through them **In order** or **Shuffle**. With **Switch** set to **When a video ends**, each video plays through once before advancing while images stay for the duration you choose; on **On a timer**, every item stays for that duration. Each item has its own **Fit**, **Sound**, **Speed**, and **Brightness**, and can even have its own Glass levels with **This picture or video only** (for example, increasing page opacity behind a very bright photo). Click **Apply to all** to copy the selected item's settings across the entire list. If a file is moved or deleted, Settings flags it as **(not found)** and Glass skips to the next item, resuming it automatically once the file returns. To pause one window's background, choose **Pause background** under **Effects** in its menu; **Pause backgrounds** under **All windows** in the tray menu stops them all until you play them again.

Videos play with sound; turn **Sound** down to mute one. Only the window you interacted with most recently plays audio, and only while that window is in the foreground. Videos pause automatically when their window is minimized, on another virtual desktop, or behind a game or full-screen app. Under **For every app**, you can also keep them playing behind full-screen apps, pause them while Windows Battery Saver is active, or allow audio to continue in the background.

### Keep pictures and video solid

Because Glass fades colors close to the page background, dark scenes on a dark page—or bright skies on a light page—can turn slightly translucent too. Two settings help prevent that:

- **Fade range** (under Glass in **Settings → Effects**): lowering this restricts transparency strictly to colors very close to the page background, keeping photos and videos solid and text edges crisper (50 is the standard balance; raising it toward 100 fades progressively more colors).
- **Select areas to keep** (under **Effects** in a window's menu): drag over a video or photo to exclude it from both Glass and Dark mode. Click a marked region to remove it, then press **Enter** or right-click to save (**Esc** cancels). Each app supports up to eight kept regions, which apply across all of its windows and scale automatically when resized. They stay in place on the window, so they don't move when a page scrolls. You can review or clear an app's kept regions at the bottom of **Settings → Effects**. Plain Glass supports kept regions too on PCs with a GPU.

### Text over a busy background

<p align="center"><a href="https://www.youtube.com/watch?v=-CEmz6qlaws&t=377s"><img src="assets/demos/effects.gif" width="880" alt="Text over a picture changes to dark, and its shadow gets wider."></a></p>

Glass adds a subtle backdrop shadow around text so it stays legible over busy or moving backgrounds. Three settings under Glass in **Settings → Effects** let you tune this:

- **Text color**: choosing **Light** or **Dark** automatically inverts the page when needed (just like Dark mode) to pair light text with a dark shadow, or dark text with a light shadow. Images invert as well unless excluded via **Select areas to keep**.
- **Shadow behind text (%)**: lower this if the shadow darkens a light page too much, or set it to `0` to turn the shadow off completely.
- **Shadow width (px)**: controls how far the shadow spreads around text (`0` to `8` px, DPI-scaled; at `0`, it sits directly behind the characters).

### Glass for each app or window

Under **Apps** in **Settings → Effects**, add an app to customize its background, Glass levels, and Dark mode levels independently—or turn any of them off for that app.

To experiment live on a single window, open its menu and choose **Effects → Effect settings**. On a window with Dark mode active, this opens Dark mode levels; with Glass active, Glass levels appear on the left and background media controls on the right (enable **This picture or video only** to give the selected item its own Glass levels). Changes take effect immediately until the window closes, or you can click **Save for this app** to persist them for all windows of that app.

**Page** controls how much of the window's own background color blends over the media, while **Brightness** adjusts the brightness of the media itself. On a dark page, both make the image dimmer; on a light page, raising **Page** washes the image out instead.

## Blur

Blur private things—a chat, an inbox, an account number—so nobody nearby can read them. What is blurred stays blurred in screenshots, screen sharing, and recordings.

- **Blur window** (in a window's menu or on the toolbar): blurs the whole window, which stays fully usable underneath.
- **Blur parts** (under **Effects** in a window's menu): drag over each part to blur. Blur window and Blur parts replace each other: the one you choose last is used, and turning Blur window off goes back to the parts. Parts are saved for all windows of that app; review or clear them under **Areas to blur** in **Settings → Effects**.
- **Blur part of the screen** (tray menu, under **All windows**): drag over parts of the screen to blur them. They stay where you put them and blur whatever is under them as it changes; clicks go through them. With Transparency effects off in Windows, or on Windows 10, they show the screen as it was when you made them instead. They go away if your displays change.
- **Privacy screen** (tray menu, under **All windows**, or a shortcut you choose): blurs every display at once. Press **Esc**, or the shortcut again, to show your screen.
- **Unblur all** (tray menu, under **All windows**) removes all blur, including in views.

Blur works together with Dark mode and Glass: turning those on or off keeps the blur. To make the blur stronger or lighter, or give it a tint, use **Blur** in **Settings → Effects**; a preview shows the result as you change it. A light blur can leave large text readable. Parts of the screen that use Windows' own blur keep its strength; the tint still applies. Blurred windows stay blurred after WinScreen restarts or updates. Blurring windows needs a graphics card.

When an app shares or records just one window (rather than your whole screen), it sends that window as it is, and Alt+Tab and taskbar thumbnails show it too. To keep it blurred there, share a view of the window with **Keep hidden** on: a view blurs what is blurred in its window too. In the view's menu, **Blur window** and **Remove blur** (under **Record & blur**) change the window's blur as well.

## Remember an app's setup

<p align="center"><a href="https://www.youtube.com/watch?v=-CEmz6qlaws&t=606s"><img src="assets/demos/remember.gif" width="880" alt="An app is closed and opens again pinned and dark."></a></p>

Configure a window just the way you like it—pinned, see-through, dark, or with a live view—and press **Ctrl+Alt+Shift+S**. From then on, windows from that app launch with the same setup, even after restarting your PC. Press **Ctrl+Alt+Shift+S** again on an unmodified window to forget the setup, or manage saved rules in **Settings → Saved setups**. You'll also find **Remember setup** under **More** in the window menu. Dark mode or Glass is saved too, though not a window's own levels or background.

Click **Change** in **Settings → Saved setups** to restrict a rule to specific window titles, place the window in a set location or display, make it borderless, attach an Anchor, or hide the toolbar. For apps with custom title bars where the toolbar doesn't appear automatically, enable **Show toolbar where the title bar normally sits**. You can also set a setup to reapply every time the window comes to the foreground, or toggle it off temporarily.

## Commands from scripts

Run `WinScreen.exe --run TogglePin --window title:Chat` to trigger any WinScreen command from a script or shortcut—just as if you had pressed its hotkey—targeting `active` (default), `pointer`, or the first window whose title contains the given text. WinScreen must already be running. Run `WinScreen.exe --list-commands` to see all available command names. Returns exit code `0` on success.

## Settings at a glance

<p align="center"><a href="https://www.youtube.com/watch?v=-CEmz6qlaws&t=627s"><img src="assets/demos/settings.gif" width="880" alt="The Settings pages, one after another, and the switch between light and dark."></a></p>

Changes apply immediately. The mouse wheel scrolls settings pages; click or drag controls to adjust values.

| Page | What you'll find |
| --- | --- |
| General | Language, light/dark theme, notifications, startup with Windows, running as administrator, updates, exporting/importing settings, and links to this guide and to send feedback |
| Picture-in-Picture | View appearance and behavior, capture backends, and folders for saved pictures and recordings |
| Effects | Backgrounds behind Glass, Glass and Dark mode appearance, kept regions globally or per app, blur, and areas to blur |
| Anchors | Automatic Anchors and Anchor appearance |
| Appearance | Window opacity and pinned window borders |
| Mouse gestures | Modifier-key move/resize and the mouse window menu |
| Toolbar | Toolbar trigger, hover delay, placement, and visible buttons |
| Actions and shortcuts | Every WinScreen action organized by group, with customizable shortcuts and where each action appears |
| Apps | Blocklist and allowlist controlling which apps WinScreen ignores or modifies |
| Saved setups | Per-app window setups you have saved |

## Putting things back

- Press **Ctrl+Alt+U** (or choose **Restore this window** in the window menu) to restore the active window to normal.
- Press **Ctrl+Alt+R** (or choose **All windows → Restore all windows** in the tray menu) to restore every modified window at once. Both also remove window blur; **Turn off Glass and Dark mode everywhere** keeps it.
- Choose **Turn off click-through everywhere** or **Unpin all windows** under **All windows** in the tray menu to clear just that state across all windows (turning off click-through everywhere also makes click-through views accept clicks again).
- Exiting WinScreen automatically restores all modified windows, and so does signing out or shutting down.
- Uninstalling WinScreen puts back any windows it changed and asks whether to delete your settings.
- If WinScreen ever stops unexpectedly, hidden windows reappear within a couple of seconds, and any remaining changes are restored the next time WinScreen starts.

If an action couldn't be completed, **Warning** appears in the tray menu; click it to see why.

## Updates

In **Settings → General → New versions**, choose **Off** (default—WinScreen never connects to the internet for update checks), **Tell me about them**, or **Install them for me** (downloads updates in the background and installs them when you close WinScreen). When enabled, WinScreen only queries GitHub for the latest release version and sends no other data. Portable builds cannot self-update—WinScreen notifies you and lets you open the release page in one click. You can also check manually anytime via **Help and diagnostics → Check for updates** in the tray menu or **Check now** in **Settings → General**, then click **Restart now** once ready. To update manually, exit WinScreen and run the newer installer; all settings are preserved.

After an update, WinScreen offers once to show release highlights. You can also open **What's new** anytime at the bottom of **Settings → General**.

## Reporting a problem

Select **Help and diagnostics → Save diagnostics** from the tray menu. WinScreen saves a compact archive and highlights it in File Explorer so you can attach it to a [new issue](https://github.com/DarkLian/WinScreen/issues). It contains WinScreen's recent diagnostic log and your configuration—apps are listed only by executable name (such as `chrome.exe`), never window titles, file paths, or typed text. Nothing leaves your PC unless you share it yourself.

## Good to know

- WinScreen runs on 64-bit Intel and AMD PCs (x64) with Windows 10 (version 2004 or later) and Windows 11. ARM devices and 32-bit Windows are not supported.
- To modify elevated windows (such as Task Manager), enable **Run as administrator** in **Settings → General**. WinScreen continues running normally as your user account and launches a lightweight elevated helper specifically for administrator windows (Windows may show a UAC prompt first). The helper starts and exits automatically alongside WinScreen. When **Start WinScreen when I sign in** is enabled, it starts at sign-in without prompting (Windows prompts once again after WinScreen updates).
- Shortcuts, mouse gestures, and the toolbar keep working in games and full-screen apps. To pause them there, turn on **Pause new commands during games and full-screen apps** in **Settings → General**.
- Minimizing a window that has an open view hides it behind the view instead so the view keeps updating, while keeping its button on the taskbar and in Alt+Tab so you can restore it normally. Windows that cannot be hidden stop rendering when minimized, and their view displays the last captured frame.
- Views appear across all virtual desktops and keep updating even while you work on another desktop. To keep updating smoothly, the view hides its window while you're away (shown as **Hidden while you're on another desktop** in the view's menu). On Windows 10 and Windows 11 24H2 or later, a hidden window returns to its original virtual desktop when shown again.
- On Windows 11, when **Transparency effects** is turned on in Windows Settings, WinScreen's menus adopt the same blurred backdrop. To use solid menus instead, turn off **Transparency effects in menus** in **Settings → General**.
- In **Smooth** capture mode, Windows draws a yellow border around captured windows. On Windows 11, WinScreen requests to hide it automatically (configurable in **Settings → Picture-in-Picture**). Windows 10 always displays this border—switch to **Standard** mode there if you prefer not to see it.

See [Limitations at a glance](FEATURE_COMPATIBILITY.md#limitations-at-a-glance) for per-feature limitations.
