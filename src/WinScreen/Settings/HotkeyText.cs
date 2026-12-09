using WinScreen.Native;

namespace WinScreen.Settings;

public static class HotkeyText
{
    private const uint ModShift = 0x4;
    private const uint ModWin = 0x8;

    private static readonly Dictionary<Keys, string> Names = new()
    {
        [Keys.D0] = "0", [Keys.D1] = "1", [Keys.D2] = "2", [Keys.D3] = "3", [Keys.D4] = "4",
        [Keys.D5] = "5", [Keys.D6] = "6", [Keys.D7] = "7", [Keys.D8] = "8", [Keys.D9] = "9",
        [Keys.OemMinus] = "-", [Keys.Oemplus] = "Plus", [Keys.Oemcomma] = ",", [Keys.OemPeriod] = ".",
        [Keys.OemQuestion] = "/", [Keys.OemSemicolon] = ";", [Keys.OemQuotes] = "'", [Keys.Oemtilde] = "`",
        [Keys.OemOpenBrackets] = "[", [Keys.OemCloseBrackets] = "]", [Keys.OemPipe] = "\\",
        [Keys.PageUp] = "PageUp", [Keys.PageDown] = "PageDown", [Keys.Capital] = "CapsLock", [Keys.Return] = "Enter",
        [Keys.Back] = "Backspace", [Keys.Snapshot] = "PrintScreen", [Keys.Scroll] = "ScrollLock",
    };

    private static readonly Dictionary<string, Keys> KeysByName =
        Names.ToDictionary(pair => pair.Value, pair => pair.Key);

    // WinForms doesn't report the Windows key as a modifier.
    internal static bool WinKeyDown =>
        (User32.GetKeyState(0x5B) & 0x8000) != 0 || (User32.GetKeyState(0x5C) & 0x8000) != 0;

    public static bool IsFunctionKey(Keys key) => key is >= Keys.F1 and <= Keys.F24;

    internal static string? TypedText(uint modifiers, Keys key)
    {
        const uint altGr = User32.MOD_CONTROL | User32.MOD_ALT;
        return (modifiers & altGr) == altGr && (modifiers & ModWin) == 0
            ? KeyboardLayout.TextWithAltGr(key, (modifiers & ModShift) != 0)
            : null;
    }

    public static bool TryParse(string text, out uint modifiers, out Keys key)
    {
        modifiers = 0;
        key = Keys.None;
        foreach (string part in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (part)
            {
                case "Ctrl": modifiers |= User32.MOD_CONTROL; break;
                case "Alt": modifiers |= User32.MOD_ALT; break;
                case "Shift": modifiers |= ModShift; break;
                case "Win": modifiers |= ModWin; break;
                default:
                    if (key != Keys.None || !TryReadKey(part, out key))
                        return false;
                    break;
            }
        }

        return key != Keys.None && (modifiers != 0 || IsFunctionKey(key));
    }

    private static bool TryReadKey(string name, out Keys key)
    {
        if (KeysByName.TryGetValue(name, out key))
            return true;
        return !char.IsAsciiDigit(name[0]) && Enum.TryParse(name, out key) && Enum.IsDefined(key);
    }

    public static string Format(Keys keyData, bool win = false)
    {
        var parts = new List<string>();
        if (keyData.HasFlag(Keys.Control))
            parts.Add("Ctrl");
        if (keyData.HasFlag(Keys.Alt))
            parts.Add("Alt");
        if (keyData.HasFlag(Keys.Shift))
            parts.Add("Shift");
        if (win)
            parts.Add("Win");
        Keys key = keyData & Keys.KeyCode;
        parts.Add(Names.GetValueOrDefault(key) ?? key.ToString());
        return string.Join("+", parts);
    }
}
