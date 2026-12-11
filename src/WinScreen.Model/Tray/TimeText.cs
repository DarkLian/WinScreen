using System.Globalization;
using static WinScreen.Localization.UiText;

namespace WinScreen.Tray;

internal static class TimeText
{
    // "2 minutes 30 seconds", or "2 min 30 s" when brief.
    internal static string Of(int seconds, bool brief = false)
    {
        int minutes = seconds / 60, rest = seconds % 60;
        string? whole = minutes == 0 ? null
            : minutes == 1 && !brief ? T("time.minute")
            : string.Format(CultureInfo.CurrentCulture, brief ? T("time.short.minutes") : T("time.minutes"), minutes);
        string? part = rest == 0 && whole is not null ? null
            : string.Format(CultureInfo.CurrentCulture, brief ? T("time.short.seconds") : T("time.seconds"), rest);
        return whole is null ? part! : part is null ? whole : whole + " " + part;
    }

    // "2:30", as a video's length: short enough to sit beside a slider without moving it.
    internal static string Clock(int seconds) =>
        string.Format(CultureInfo.CurrentCulture, "{0}:{1:00}", seconds / 60, seconds % 60);
}
