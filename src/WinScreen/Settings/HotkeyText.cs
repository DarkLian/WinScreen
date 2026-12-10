using WinScreen.Native;

namespace WinScreen.Settings;

public static class HotkeyText
{
    private const uint ModShift = 0x4;
    private const uint ModWin = 0x8;

    // WinForms doesn't report the Windows key as a modifier.
    internal static bool WinKeyDown =>
        (User32.GetKeyState(0x5B) & 0x8000) != 0 || (User32.GetKeyState(0x5C) & 0x8000) != 0;

    public static bool IsFunctionKey(Keys key) => ShortcutText.IsFunctionKey((int)key);

    internal static string? TypedText(uint modifiers, Keys key)
    {
        const uint altGr = User32.MOD_CONTROL | User32.MOD_ALT;
        return (modifiers & altGr) == altGr && (modifiers & ModWin) == 0
            ? KeyboardLayout.TextWithAltGr(key, (modifiers & ModShift) != 0)
            : null;
    }

    public static bool TryParse(string text, out uint modifiers, out Keys key)
    {
        bool read = ShortcutText.TryParse(text, out modifiers, out int code);
        key = (Keys)code;
        return read;
    }

    public static string Format(Keys keyData, bool win = false) =>
        ShortcutText.Format((int)(keyData & Keys.KeyCode), keyData.HasFlag(Keys.Control), keyData.HasFlag(Keys.Alt), keyData.HasFlag(Keys.Shift), win);
}
