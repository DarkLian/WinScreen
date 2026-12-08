# Security

## Reporting a vulnerability

If you discover a security issue in WinScreen, please report it privately first:

- Use **Report a vulnerability** on the [Security tab](https://github.com/DarkLian/WinScreen/security), or
- [Open an issue](https://github.com/DarkLian/WinScreen/issues) stating only that you found a security issue (without sharing technical details), and we'll arrange a private channel to follow up.

I'll respond as soon as possible and let you know once a fix is available.

## Supported versions

Security fixes are shipped in the latest release, which targets Windows 10 and Windows 11 on 64-bit Intel or AMD PCs (x64). Older ARM64 builds are no longer maintained.

## Updates

WinScreen verifies every update against a signature embedded in the application before installing it, protecting updates against tampering in transit. Automatic updates remain off unless you explicitly enable them.

Because the installer is not code-signed yet, Windows SmartScreen may show a warning the first time you run it. Only download WinScreen from this repository's official [Releases](https://github.com/DarkLian/WinScreen/releases) page.
