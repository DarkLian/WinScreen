namespace WinScreen.Settings;

// A shortcut as text ("Ctrl+Alt+T") and back, for WinScreen and the Settings program alike. Key codes are Windows'
// virtual-key codes; the names are those of WinForms' Keys, which the text has always used (ShortcutTextTests checks).
public static class ShortcutText
{
    public const uint Control = 0x2, Alt = 0x1, Shift = 0x4, Win = 0x8;

    private static readonly Dictionary<int, string> Names = new()
    {
        [0x30] = "0", [0x31] = "1", [0x32] = "2", [0x33] = "3", [0x34] = "4",
        [0x35] = "5", [0x36] = "6", [0x37] = "7", [0x38] = "8", [0x39] = "9",
        [0xBD] = "-", [0xBB] = "Plus", [0xBC] = ",", [0xBE] = ".",
        [0xBF] = "/", [0xBA] = ";", [0xDE] = "'", [0xC0] = "`",
        [0xDB] = "[", [0xDD] = "]", [0xDC] = "\\",
        [0x21] = "PageUp", [0x22] = "PageDown", [0x14] = "CapsLock", [0x0D] = "Enter",
        [0x08] = "Backspace", [0x2C] = "PrintScreen", [0x91] = "ScrollLock",
    };

    private static readonly Dictionary<string, int> KeysByName = Names.ToDictionary(pair => pair.Value, pair => pair.Key);

    private static readonly string?[] KeyNames =
    [
        "None", "LButton", "RButton", "Cancel", "MButton", "XButton1", "XButton2", "LButton, XButton2",
        "Back", "Tab", "LineFeed", "LButton, LineFeed", "Clear", "Enter", "RButton, Clear", "RButton, Enter",
        "ShiftKey", "ControlKey", "Menu", "Pause", "Capital", "KanaMode", "RButton, Capital", "JunjaMode",
        "FinalMode", "KanjiMode", "RButton, FinalMode", "Escape", "IMEConvert", "IMENonconvert", "IMEAceept", "IMEModeChange",
        "Space", "PageUp", "Next", "End", "Home", "Left", "Up", "Right",
        "Down", "Select", "Print", "Execute", "PrintScreen", "Insert", "Delete", "Help",
        "D0", "D1", "D2", "D3", "D4", "D5", "D6", "D7",
        "D8", "D9", "RButton, D8", "RButton, D9", "MButton, D8", "MButton, D9", "XButton2, D8", "XButton2, D9",
        null, "A", "B", "C", "D", "E", "F", "G",
        "H", "I", "J", "K", "L", "M", "N", "O",
        "P", "Q", "R", "S", "T", "U", "V", "W",
        "X", "Y", "Z", "LWin", "RWin", "Apps", "RButton, RWin", "Sleep",
        "NumPad0", "NumPad1", "NumPad2", "NumPad3", "NumPad4", "NumPad5", "NumPad6", "NumPad7",
        "NumPad8", "NumPad9", "Multiply", "Add", "Separator", "Subtract", "Decimal", "Divide",
        "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8",
        "F9", "F10", "F11", "F12", "F13", "F14", "F15", "F16",
        "F17", "F18", "F19", "F20", "F21", "F22", "F23", "F24",
        "Back, F17", "Back, F18", "Back, F19", "Back, F20", "Back, F21", "Back, F22", "Back, F23", "Back, F24",
        "NumLock", "Scroll", "RButton, NumLock", "RButton, Scroll", "MButton, NumLock", "MButton, Scroll", "XButton2, NumLock", "XButton2, Scroll",
        "Back, NumLock", "Back, Scroll", "LineFeed, NumLock", "LineFeed, Scroll", "Clear, NumLock", "Clear, Scroll", "RButton, Clear, NumLock", "RButton, Clear, Scroll",
        "LShiftKey", "RShiftKey", "LControlKey", "RControlKey", "LMenu", "RMenu", "BrowserBack", "BrowserForward",
        "BrowserRefresh", "BrowserStop", "BrowserSearch", "BrowserFavorites", "BrowserHome", "VolumeMute", "VolumeDown", "VolumeUp",
        "MediaNextTrack", "MediaPreviousTrack", "MediaStop", "MediaPlayPause", "LaunchMail", "SelectMedia", "LaunchApplication1", "LaunchApplication2",
        "Back, MediaNextTrack", "Back, MediaPreviousTrack", "OemSemicolon", "Oemplus", "Oemcomma", "OemMinus", "OemPeriod", "Oem2",
        "Oemtilde", "LButton, Oemtilde", "RButton, Oemtilde", "Cancel, Oemtilde", "MButton, Oemtilde", "XButton1, Oemtilde", "XButton2, Oemtilde", "LButton, XButton2, Oemtilde",
        "Back, Oemtilde", "Tab, Oemtilde", "LineFeed, Oemtilde", "LButton, LineFeed, Oemtilde", "Clear, Oemtilde", "Enter, Oemtilde", "RButton, Clear, Oemtilde", "RButton, Enter, Oemtilde",
        "ShiftKey, Oemtilde", "ControlKey, Oemtilde", "Menu, Oemtilde", "Pause, Oemtilde", "Capital, Oemtilde", "KanaMode, Oemtilde", "RButton, Capital, Oemtilde", "JunjaMode, Oemtilde",
        "FinalMode, Oemtilde", "KanjiMode, Oemtilde", "RButton, FinalMode, Oemtilde", "Oem4", "OemPipe", "Oem6", "OemQuotes", "Oem8",
        "Space, Oemtilde", "PageUp, Oemtilde", "Oem102", "LButton, Oem102", "Home, Oemtilde", "ProcessKey", "MButton, Oem102", "Packet",
        "Down, Oemtilde", "Select, Oemtilde", "Back, Oem102", "Tab, Oem102", "PrintScreen, Oemtilde", "Back, ProcessKey", "Clear, Oem102", "Back, Packet",
        "D0, Oemtilde", "D1, Oemtilde", "ShiftKey, Oem102", "ControlKey, Oem102", "D4, Oemtilde", "ShiftKey, ProcessKey", "Attn", "Crsel",
        "Exsel", "EraseEof", "Play", "Zoom", "NoName", "Pa1", "OemClear", "LButton, OemClear",
    ];

    // Every name WinForms' Keys has, aliases and modifiers included, as Enum.TryParse read them.
    private static readonly Dictionary<string, int> NamedKeys = new()
    {
        ["None"] = 0, ["LButton"] = 1, ["RButton"] = 2, ["Cancel"] = 3, ["MButton"] = 4, ["XButton1"] = 5,
        ["XButton2"] = 6, ["Back"] = 8, ["Tab"] = 9, ["LineFeed"] = 10, ["Clear"] = 12, ["Return"] = 13,
        ["Enter"] = 13, ["ShiftKey"] = 16, ["ControlKey"] = 17, ["Menu"] = 18, ["Pause"] = 19, ["CapsLock"] = 20,
        ["Capital"] = 20, ["HangulMode"] = 21, ["HanguelMode"] = 21, ["KanaMode"] = 21, ["JunjaMode"] = 23, ["FinalMode"] = 24,
        ["HanjaMode"] = 25, ["KanjiMode"] = 25, ["Escape"] = 27, ["IMEConvert"] = 28, ["IMENonconvert"] = 29, ["IMEAccept"] = 30,
        ["IMEAceept"] = 30, ["IMEModeChange"] = 31, ["Space"] = 32, ["Prior"] = 33, ["PageUp"] = 33, ["PageDown"] = 34,
        ["Next"] = 34, ["End"] = 35, ["Home"] = 36, ["Left"] = 37, ["Up"] = 38, ["Right"] = 39,
        ["Down"] = 40, ["Select"] = 41, ["Print"] = 42, ["Execute"] = 43, ["Snapshot"] = 44, ["PrintScreen"] = 44,
        ["Insert"] = 45, ["Delete"] = 46, ["Help"] = 47, ["D0"] = 48, ["D1"] = 49, ["D2"] = 50,
        ["D3"] = 51, ["D4"] = 52, ["D5"] = 53, ["D6"] = 54, ["D7"] = 55, ["D8"] = 56,
        ["D9"] = 57, ["A"] = 65, ["B"] = 66, ["C"] = 67, ["D"] = 68, ["E"] = 69,
        ["F"] = 70, ["G"] = 71, ["H"] = 72, ["I"] = 73, ["J"] = 74, ["K"] = 75,
        ["L"] = 76, ["M"] = 77, ["N"] = 78, ["O"] = 79, ["P"] = 80, ["Q"] = 81,
        ["R"] = 82, ["S"] = 83, ["T"] = 84, ["U"] = 85, ["V"] = 86, ["W"] = 87,
        ["X"] = 88, ["Y"] = 89, ["Z"] = 90, ["LWin"] = 91, ["RWin"] = 92, ["Apps"] = 93,
        ["Sleep"] = 95, ["NumPad0"] = 96, ["NumPad1"] = 97, ["NumPad2"] = 98, ["NumPad3"] = 99, ["NumPad4"] = 100,
        ["NumPad5"] = 101, ["NumPad6"] = 102, ["NumPad7"] = 103, ["NumPad8"] = 104, ["NumPad9"] = 105, ["Multiply"] = 106,
        ["Add"] = 107, ["Separator"] = 108, ["Subtract"] = 109, ["Decimal"] = 110, ["Divide"] = 111, ["F1"] = 112,
        ["F2"] = 113, ["F3"] = 114, ["F4"] = 115, ["F5"] = 116, ["F6"] = 117, ["F7"] = 118,
        ["F8"] = 119, ["F9"] = 120, ["F10"] = 121, ["F11"] = 122, ["F12"] = 123, ["F13"] = 124,
        ["F14"] = 125, ["F15"] = 126, ["F16"] = 127, ["F17"] = 128, ["F18"] = 129, ["F19"] = 130,
        ["F20"] = 131, ["F21"] = 132, ["F22"] = 133, ["F23"] = 134, ["F24"] = 135, ["NumLock"] = 144,
        ["Scroll"] = 145, ["LShiftKey"] = 160, ["RShiftKey"] = 161, ["LControlKey"] = 162, ["RControlKey"] = 163, ["LMenu"] = 164,
        ["RMenu"] = 165, ["BrowserBack"] = 166, ["BrowserForward"] = 167, ["BrowserRefresh"] = 168, ["BrowserStop"] = 169, ["BrowserSearch"] = 170,
        ["BrowserFavorites"] = 171, ["BrowserHome"] = 172, ["VolumeMute"] = 173, ["VolumeDown"] = 174, ["VolumeUp"] = 175, ["MediaNextTrack"] = 176,
        ["MediaPreviousTrack"] = 177, ["MediaStop"] = 178, ["MediaPlayPause"] = 179, ["LaunchMail"] = 180, ["SelectMedia"] = 181, ["LaunchApplication1"] = 182,
        ["LaunchApplication2"] = 183, ["Oem1"] = 186, ["OemSemicolon"] = 186, ["Oemplus"] = 187, ["Oemcomma"] = 188, ["OemMinus"] = 189,
        ["OemPeriod"] = 190, ["OemQuestion"] = 191, ["Oem2"] = 191, ["Oem3"] = 192, ["Oemtilde"] = 192, ["OemOpenBrackets"] = 219,
        ["Oem4"] = 219, ["Oem5"] = 220, ["OemPipe"] = 220, ["OemCloseBrackets"] = 221, ["Oem6"] = 221, ["Oem7"] = 222,
        ["OemQuotes"] = 222, ["Oem8"] = 223, ["OemBackslash"] = 226, ["Oem102"] = 226, ["ProcessKey"] = 229, ["Packet"] = 231,
        ["Attn"] = 246, ["Crsel"] = 247, ["Exsel"] = 248, ["EraseEof"] = 249, ["Play"] = 250, ["Zoom"] = 251,
        ["NoName"] = 252, ["Pa1"] = 253, ["OemClear"] = 254, ["KeyCode"] = 65535, ["Shift"] = 65536, ["Control"] = 131072,
        ["Alt"] = 262144, ["Modifiers"] = -65536,
    };

    public static bool IsFunctionKey(int key) => key is >= 0x70 and <= 0x87;

    public static string KeyName(int key) => Names.GetValueOrDefault(key) ??
        (key is >= 0 and < 256 && KeyNames[key] is { } name ? name : key.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public static string Format(int key, bool control, bool alt, bool shift, bool win)
    {
        var parts = new List<string>();
        if (control) parts.Add("Ctrl");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");
        if (win) parts.Add("Win");
        parts.Add(KeyName(key));
        return string.Join("+", parts);
    }

    public static bool TryParse(string text, out uint modifiers, out int key)
    {
        modifiers = 0;
        key = 0;
        foreach (string part in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (part)
            {
                case "Ctrl": modifiers |= Control; break;
                case "Alt": modifiers |= Alt; break;
                case "Shift": modifiers |= Shift; break;
                case "Win": modifiers |= Win; break;
                default:
                    if (key != 0 || !TryReadKey(part, out key))
                        return false;
                    break;
            }
        }

        return key != 0 && (modifiers != 0 || IsFunctionKey(key));
    }

    private static bool TryReadKey(string name, out int key) =>
        KeysByName.TryGetValue(name, out key) || !char.IsAsciiDigit(name[0]) && NamedKeys.TryGetValue(name, out key);
}
