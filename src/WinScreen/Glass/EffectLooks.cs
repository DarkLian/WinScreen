using WinScreen.Dark;
using WinScreen.Native;
using WinScreen.Windows;

namespace WinScreen.Glass;

// The five looks a window can have and who draws each: Dark's filter (no graphics card) or overlay, and Glass by colour
// key, by overlay fading the page, or by overlay making only the page colour see-through (an app with areas to keep).
internal enum EffectLook { None, FilterDark, ContentDark, ColorGlass, LayeredGlass, PlainGlass }

// Turning looks on and off so a window never has two, and never loses one for nothing.
internal sealed class EffectLooks(WindowController windows, DarkMode dark, ContentEffects content, Func<bool> layeredGlass, Func<nint, bool> hasKeptAreas)
{
    public EffectLook LookOf(nint window) => DarkLook(window) is var look and not EffectLook.None ? look : GlassLook(window);

    public EffectLook DarkLook(nint window) =>
        dark.IsDark(window) ? EffectLook.FilterDark : content.Has(window, ContentLook.Dark) ? EffectLook.ContentDark : EffectLook.None;

    public EffectLook GlassLook(nint window) =>
        windows.IsGlass(window) ? EffectLook.ColorGlass :
        content.Has(window, ContentLook.Glass) ? content.IsPlain(window) ? EffectLook.PlainGlass : EffectLook.LayeredGlass : EffectLook.None;

    // Glass goes first: the two can't share a window.
    public void ToggleDark(nint window) => Switch(window, DarkLook(window), GlassLook(window), DarkKind);

    public void ToggleGlass(nint window) => Switch(window, GlassLook(window), DarkLook(window), GlassKind(window));

    // The kind turning Dark or Glass on gives this window.
    public static EffectLook DarkKind => ContentOverlay.GraphicsCardPresent ? EffectLook.ContentDark : EffectLook.FilterDark;

    // Plain Glass is the colour-key kind's look, drawn by the effect when the app has areas kept as they are.
    public EffectLook GlassKind(nint window) => !ContentOverlay.GraphicsCardPresent ? EffectLook.ColorGlass : layeredGlass() ? EffectLook.LayeredGlass :
        hasKeptAreas(window) ? EffectLook.PlainGlass : EffectLook.ColorGlass;

    // Every look off, Dark's and Glass's, or an error when one stays.
    public void TurnOff(nint window)
    {
        EffectLook look;
        while ((look = LookOf(window)) != EffectLook.None)
        {
            Set(window, look, false);
            if (LookOf(window) == look) throw new WindowOperationException(Localization.UiText.T("errors.effects.otherStayed"));
        }
    }

    // When the new look fails or is refused the old one is put back, so a window never ends up with both, and never
    // loses one for nothing.
    // With replace, the current look is swapped for the wanted one, and put back if that fails.
    public void Switch(nint window, EffectLook current, EffectLook other, EffectLook wanted, bool replace = false)
    {
        if (replace && current != EffectLook.None)
        {
            Set(window, current, false);
            try { Set(window, wanted, true); }
            catch (Exception failure) when (WindowOperationException.IsExpected(failure))
            {
                Set(window, current, true);
                throw;
            }
            if (GlassLook(window) != wanted && DarkLook(window) != wanted) Set(window, current, true);
            return;
        }
        if (current != EffectLook.None)
        {
            Set(window, current, false);
            return;
        }
        if (RefusesAsHidden(window))
            throw new WindowOperationException(Localization.UiText.T("errors.window.showFirst"));
        if (other != EffectLook.None)
        {
            Set(window, other, false);
            if (Has(other)) throw new WindowOperationException(Localization.UiText.T("errors.effects.otherStayed"));
        }
        try
        {
            Set(window, wanted, true);
            if (Has(wanted)) return;
        }
        catch (Exception failure) when (WindowOperationException.IsExpected(failure) && other != EffectLook.None)
        {
            PutBack(failure.Message);
            throw;
        }
        if (other != EffectLook.None) PutBack(null); // Refused without an error, as Dark is for a window that is dark already.

        bool Has(EffectLook look) => look is EffectLook.FilterDark or EffectLook.ContentDark ? DarkLook(window) == look : GlassLook(window) == look;

        void PutBack(string? problem)
        {
            try { Set(window, other, true); }
            catch (Exception failure) when (WindowOperationException.IsExpected(failure))
            {
                throw new WindowOperationException(problem is null ? failure.Message : problem + Environment.NewLine + failure.Message);
            }
        }
    }

    // Hidden behind a view or tile: both looks work from what is on screen, where it isn't.
    public bool RefusesAsHidden(nint window) => windows.IsHidden(window) && !content.Has(window) && !windows.IsDrawnByEffect(window);

    public void Set(nint window, EffectLook look, bool on)
    {
        switch (look)
        {
            case EffectLook.FilterDark:
                if (dark.IsDark(window) != on) dark.Toggle(window);
                break;
            case EffectLook.ContentDark:
                if (on && !content.Has(window, ContentLook.Dark) && dark.RefusesAsAlreadyDark(window)) break;
                if (on != content.Has(window, ContentLook.Dark)) content.Toggle(window, ContentLook.Dark);
                break;
            case EffectLook.LayeredGlass:
                if (on != content.Has(window, ContentLook.Glass)) content.Toggle(window, ContentLook.Glass);
                break;
            case EffectLook.PlainGlass:
                if (on != content.Has(window, ContentLook.Glass)) content.Toggle(window, ContentLook.Glass, plain: true);
                break;
            case EffectLook.ColorGlass:
                if (windows.IsGlass(window) != on) windows.ToggleGlass(window);
                break;
        }
        // Which kind ran, and what became of the original: hidden under the effect, and whether it still takes presses.
        Diagnostics.Log.Event("effect", ("look", look), ("on", on), ("program", Diagnostics.LogValue.ProgramOf(window)),
            ("concealed", WindowInfo.IsConcealed(window)),
            ("clickThrough", (User32.GetWindowLongPtr(window, User32.GWL_EXSTYLE) & User32.WS_EX_TRANSPARENT) != 0));
    }

}
