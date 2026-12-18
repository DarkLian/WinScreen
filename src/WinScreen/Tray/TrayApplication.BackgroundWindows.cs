using static WinScreen.Localization.UiText;
using WinScreen.Pip;
using WinScreen.Windows;

namespace WinScreen.Tray;

// Windows chosen as Glass backgrounds (Glass.BackgroundWindows keeps them out of sight).
public sealed partial class TrayApplication
{
    // The chosen windows a Glass window's background set holds now, never the Glass window itself.
    private IReadOnlyCollection<nint> BackgroundWindowsWanted()
    {
        var wanted = new HashSet<nint>();
        foreach (nint source in _content.Sources)
        {
            if (!_content.Has(source, Glass.ContentLook.Glass) || _content.BackdropOf(source) is not { } set) continue;
            foreach (Glass.BackdropChoice item in set.Items)
                if (Glass.BackdropText.IsWindowText(item.File) && Glass.BackgroundWindows.Chosen(item.File) is { } window && window != source)
                    wanted.Add(window);
        }
        return wanted;
    }

    // Out of sight only while nothing else has it: a view, a tile, a look or cover of its own, or another hiding.
    private bool MayKeepBehindGlass(nint window) =>
        !_pips.ContainsKey(window) && !_shrunk.ContainsKey(window) && !HelperViews.Any(view => view.Source == window) &&
        _looks.LookOf(window) == Glass.EffectLook.None && !_covers.Has(window) && !OwnProcess.Owns(window) && CanReach(window) &&
        (_backgroundWindows.Keeps(window) || !_windows.IsHidden(window));

    // The view picker, windows only; the window chosen comes back as a background's item.
    private void PickBackgroundWindow(Action<string> chosen)
    {
        if (!SettingsHostNow().ShowPicker(() => new PipPickerOffer(window => !OwnProcess.Owns(window) && CanReach(window), _ => false, () => [])
            {
                Title = T("settings.backgrounds.window.title"),
                OpenWindow = window =>
                {
                    try { chosen(Glass.BackgroundWindows.ItemFor(window)); }
                    catch (WindowOperationException failure) { Alert(T("errors.operation.title"), failure.Message); }
                },
                OpenDisplay = _ => { },
                SelectRegion = _ => { },
                OpenRegion = (_, _) => { },
                OpenBookmark = (_, _) => { },
                Forget = _ => { },
            }))
            SettingsFailed();
    }
}
