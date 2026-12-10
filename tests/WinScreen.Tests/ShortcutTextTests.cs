using WinScreen.Settings;
using Xunit;

namespace WinScreen.Tests;

// The Settings program has no WinForms, so the model keeps its own copy of the names shortcuts have always been written
// with: WinForms' Keys. A saved shortcut must read the same in both programs.
public sealed class ShortcutTextTests
{
    private static readonly Dictionary<Keys, string> Written = new()
    {
        [Keys.D0] = "0", [Keys.D9] = "9", [Keys.OemMinus] = "-", [Keys.Oemplus] = "Plus", [Keys.Oemcomma] = ",", [Keys.OemPeriod] = ".",
        [Keys.OemQuestion] = "/", [Keys.OemSemicolon] = ";", [Keys.OemQuotes] = "'", [Keys.Oemtilde] = "`", [Keys.OemOpenBrackets] = "[",
        [Keys.OemCloseBrackets] = "]", [Keys.OemPipe] = "\\", [Keys.PageUp] = "PageUp", [Keys.PageDown] = "PageDown",
        [Keys.Capital] = "CapsLock", [Keys.Return] = "Enter", [Keys.Back] = "Backspace", [Keys.Snapshot] = "PrintScreen",
        [Keys.Scroll] = "ScrollLock",
    };

    [Fact]
    public void Every_key_is_written_with_the_name_WinForms_gives_it()
    {
        for (int code = 0; code < 256; code++)
        {
            var key = (Keys)code;
            string expected = Written.GetValueOrDefault(key) ?? (code is >= 0x30 and <= 0x39 ? ((char)code).ToString() : key.ToString());
            Assert.Equal(expected, ShortcutText.KeyName(code));
        }
        Assert.Equal("Ctrl+Alt+Shift+Win+T", ShortcutText.Format((int)Keys.T, control: true, alt: true, shift: true, win: true));
        Assert.Equal("Ctrl+Shift+F5", HotkeyText.Format(Keys.F5 | Keys.Control | Keys.Shift));
    }

    [Fact]
    public void Every_name_WinForms_reads_is_read_the_same()
    {
        foreach (string name in Enum.GetNames<Keys>())
        {
            // "Alt" and "Shift" are read as the modifiers, so they are never the key.
            bool old = name is not ("Alt" or "Shift") && !char.IsAsciiDigit(name[0]) && Enum.TryParse(name, out Keys parsed) && Enum.IsDefined(parsed) && parsed != Keys.None;
            bool read = ShortcutText.TryParse("Ctrl+" + name, out uint modifiers, out int code);
            Assert.True(old == read, name);
            if (!read) continue;
            Assert.Equal(ShortcutText.Control, modifiers);
            Assert.Equal(Written.FirstOrDefault(pair => pair.Value == name) is { Value: not null } written ? (int)written.Key : (int)Enum.Parse<Keys>(name), code);
        }
        Assert.True(ShortcutText.TryParse("F7", out uint none, out int f7) && none == 0 && f7 == (int)Keys.F7);
        Assert.False(ShortcutText.TryParse("T", out _, out _));
        Assert.False(ShortcutText.TryParse("Ctrl+T+U", out _, out _));
        Assert.True(HotkeyText.TryParse("Win+Plus", out uint win, out Keys plus) && win == ShortcutText.Win && plus == Keys.Oemplus);
    }
}
