# Contributing to WinScreen

WinScreen is maintained by [DarkLian](https://github.com/DarkLian) with help from AI coding agents. Because I read every report, decide what to work on next, and use AI agents to help build it, writing code isn't where help is needed most. What I can't replicate on my own is running WinScreen on your machine, with your apps and daily habits—that real-world experience is the most valuable thing you can share.

**Please open an [issue](https://github.com/DarkLian/WinScreen/issues) rather than a pull request.** Describe what you ran into or what you'd like to see, and I'll take it from there. You don't need to read the codebase or know how to fix anything.

If you'd also like to support development, you can [buy me a coffee on Ko-fi](https://ko-fi.com/darklian).

## What helps most

- **Your experience.** Did anything feel confusing, sluggish, or awkward? Did something behave differently than you expected, or did a label or tooltip sound unclear?
- **Feature ideas.** Tell me what you're trying to accomplish and what would make that workflow smoother.
- **Bug reports.** Let me know whenever something breaks, even if you aren't sure it's a bug.
- **Translations.** If any English, 简体中文, or 繁體中文 text reads awkwardly or inaccurately, let me know how it should be phrased.

Small details are always welcome—a clunky label or a slightly misplaced toolbar is worth reporting.

## What makes a report easy to act on

Include whatever details you can; even a brief report is better than none.

1. **Steps to reproduce:** what you did, step by step.
2. **Expected vs. actual behavior:** what you expected to happen, and what happened instead.
3. **System info:** your Windows version, plus the WinScreen version if you know it.
4. **Display setup:** how many monitors you use and each monitor's DPI scaling (such as 100% or 150%).
5. **Target app & visuals:** which app's window was involved, along with a screenshot or short screen recording if helpful.
6. **Diagnostics file:** generated via **Save diagnostics** in the system tray menu. It records apps by executable name only (such as `chrome.exe`)—never window titles, file paths, or anything you typed—and you can inspect the archive yourself before attaching it.

Please make sure screenshots don't expose any private information before posting.

## Supported PCs

WinScreen is supported on 64-bit Intel and AMD PCs (x64) running Windows 10 (version 2004 or later) and Windows 11.

ARM devices aren't supported right now. Because I don't have an ARM PC to test on, I can't reproduce issues or verify fixes there. You're still welcome to share what happens on ARM, though I can't guarantee a fix. An automated CI check still compiles WinScreen for ARM64—a passing check only confirms that the code builds, not that the app runs properly on ARM hardware.

## Editing translations

Localization catalogs live in `src/WinScreen.Model/Localization/en.json`, `zh-Hans.json`, and `zh-Hant.json`. They are embedded directly into the app, so changes take effect after rebuilding and restarting WinScreen. `Localization.cs` exposes the `UiText.Initialize(...)` and `UiText.T(...)` API, falling back to English whenever a translation key is missing.

- **Keys & lookups:** Use descriptive keys such as `settings.title`, `pip.open`, or `window.restore`, and keep existing keys stable even when wording changes. When adding a new label, add the same key across all three catalogs and call `T("stable.key")` where the UI element is created. Pass already-translated strings into helper methods and lookup tables so every `T(...)` call remains statically visible to the test suite. Keep app names, file paths, shortcuts, and other user data out of the catalogs.
- **Formatting & structure:** Preserve format placeholders such as `{0}` and `{1}` (their order may change to fit target grammar), intentional leading or trailing spaces, punctuation, and menu accelerator markers such as `&Save`. Escape quotes and backslashes using standard JSON syntax, save as UTF-8, and keep entries sorted alphabetically by key. Every catalog must have unique keys and non-empty string values. When removing a lookup's last reference in code, remove that key from all three files. In PiP control-hint strings (`pip.controls.*`), `\n` starts a new line and `\t` separates the action from its shortcut or gesture.

Run the localization and unit test suites after editing:

```powershell
dotnet test WinScreen.slnx -c Release --filter 'FullyQualifiedName~LocalizationTests|FullyQualifiedName~LocalizationSurfaceTests'
dotnet test WinScreen.slnx -c Release --filter 'Category!=RealWindows&Category!=Interactive'
```

The first command spins up isolated test windows to verify Settings, menus, PiP, Anchors, and error messages across all three languages. Validation fails on missing or unused keys, duplicate keys, malformed JSON, empty strings, or mismatched format placeholders. A digest test also tracks each catalog's exact contents, including whitespace and accelerator markers. After reviewing your catalog diff for intentional wording updates, run the tests once with `WINSCREEN_UPDATE_REVIEWED=1` to refresh the digests in `tests/WinScreen.Tests/Fixtures/localization`.
