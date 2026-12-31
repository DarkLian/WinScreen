# WinScreen privacy policy

Last updated: December 31, 2026

This policy covers the WinScreen app for Windows, published by DarkLian.

WinScreen works on your PC. It has no account, ads, analytics, or telemetry, and it never sends your screen, windows, recordings, text, or settings to the developer or anyone else.

## What WinScreen works with

To do its job, WinScreen uses:

- **What is in windows and on displays**, to show live views, Glass, Dark mode, and blur. This stays in memory unless you capture, record, or turn on **Keep the last 30 seconds**.
- **Details about windows and apps**, such as titles, app names, file locations, sizes, and positions, to list windows and apply your settings.
- **An app's sound**, only while you record a view of it or keep its last seconds. You can turn this off. WinScreen never records your microphone.
- **Mouse and keyboard input**, to respond to shortcuts and let you use an app through a view. WinScreen doesn't record what you type.
- **Text in a view**, only when you choose **Copy text**. Windows' own text recognition reads it on your PC.

## What is saved on your PC

| What | Where | How long |
|---|---|---|
| Screenshots | The clipboard and your Screenshots folder, or as you chose in Settings | Until you delete them |
| Copied text and window information | The clipboard | Until the clipboard is replaced or cleared |
| Recordings and saved clips | Videos\Screen Recordings, or the folder you chose | Until you delete them |
| The last seconds of a view (off by default) | Your temporary folder | Older parts are deleted as new ones are recorded. The rest goes when you turn it off, close the view, or exit WinScreen. After a crash, it goes the next time WinScreen starts |
| Settings, saved setups, saved sources, and presets. These can include app names and locations, window title text used in a rule, names you typed, and background files or links | `%APPDATA%\WinScreen` | Until you remove them or delete the folder. Up to five copies of a damaged settings file are kept |
| An exported settings file, only when you choose **Export saved settings** | Where you save it | Until you delete it |
| Where apps are installed, to show their icons | `%APPDATA%\WinScreen` | Until you delete the folder |
| Which windows WinScreen changed, to put them back after a crash or restart | `%APPDATA%\WinScreen` | Until the windows are put back |
| A short log of what WinScreen did, with app names, errors, and basic details about Windows, your displays, and your graphics card. It never contains window titles, typed text, or what was on screen | `%APPDATA%\WinScreen` | The oldest entries are replaced as the log fills up |
| A diagnostics file, only when you choose **Save diagnostics** | `%APPDATA%\WinScreen\diagnostics` | Until you save another or delete it |

If you use **Run as administrator**, the log and window records for administrator windows are in `C:\Program Files\WinScreen\Data`.

Windows or other apps may sync these places if you set them up to, such as OneDrive for your Screenshots folder or Windows clipboard sync.

## When WinScreen goes online

- **Updates.** Off by default. If you turn them on, or choose **Check for updates**, WinScreen asks GitHub for the latest version and downloads it if you want it. While they are on, it checks every few hours.
- **Web links for Glass backgrounds.** If you add a link, WinScreen or Windows gets the picture or video from that address.

As with any connection, GitHub or that site can see your IP address and basic request details. Their own privacy policies apply, such as [GitHub's privacy statement](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement). Links to the guide, release notes, and feedback open in your browser. Copies from the Microsoft Store are updated by Windows.

## Sharing

WinScreen doesn't sell or share your data. The developer only gets what you choose to send, such as a message or a diagnostics file attached to a GitHub issue. Issues are public, so check what you attach. You can edit or delete your own comments on GitHub, or ask for an issue to be removed.

## Your choices

- Turn update checks on or off in **Settings → General**.
- Choose where pictures and recordings are saved, and whether sound is recorded, in **Settings → Picture-in-Picture**. Pictures can be copied without being saved.
- Remove saved setups in **Settings → Saved setups**.
- Blur private parts of a view before you capture or record it. They stay blurred in the result.
- Delete your screenshots and recordings like any other file.

To delete everything else, exit WinScreen and delete `%APPDATA%\WinScreen`, and `C:\Program Files\WinScreen\Data` if it exists. Uninstalling from Windows Settings asks whether to delete your settings and logs. Uninstalling with a package manager such as winget keeps them, so delete the folder yourself. Screenshots and recordings are never deleted for you.

## Security

- Your files are protected by your Windows account. WinScreen doesn't encrypt them itself, so apps running under your account can read them.
- Files used for administrator windows are in a folder only administrators can change.
- Updates are downloaded over an encrypted connection, and their signature is checked before they are installed.
- WinScreen is open source, so anyone can [check how it works](https://github.com/DarkLian/WinScreen).

To report a security problem, see [Security](SECURITY.md).

## Changes and questions

Changes to this policy are published on this page with a new date, and its [history](https://github.com/DarkLian/WinScreen/commits/main/PRIVACY.md) is public.

For questions, [open an issue](https://github.com/DarkLian/WinScreen/issues). Issues are public, so leave out anything private.
