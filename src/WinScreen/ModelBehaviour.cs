using WinScreen.Diagnostics;
using WinScreen.Glass;
using WinScreen.Pip;
using WinScreen.Settings;
using WinScreen.Windows;

namespace WinScreen;

// What the shared model (WinScreen.Model) becomes in this program: Glass's levels and backdrops, a view's look, the
// setup for a window. In namespace WinScreen so every folder finds them without a using.
internal static class ModelBehaviour
{
    extension(EffectPreferences effects)
    {
        internal ContentLevels Levels => effects.Main("").Levels;

        internal ContentLevels LevelsFor(string program) => effects.LevelsOf(program).Levels;
    }

    extension(AppGlassLevels levels)
    {
        internal ContentLevels Levels =>
            new(levels.BackgroundPercent / 100f, levels.TextPercent / 100f, levels.FadeRangePercent / 100f, TextColor: levels.TextColor,
                Shadow: levels.ShadowPercent / 100f, ShadowWidth: levels.ShadowWidth, DarkPage: levels.DarkPagePercent / 100f,
                DarkText: levels.DarkTextPercent / 100f, DarkColors: levels.DarkColorsPercent / 100f);
    }

    extension(BackgroundPreferences backgrounds)
    {
        internal BackdropSet? For(string program) => (backgrounds.OwnOf(program) ?? backgrounds.Everywhere).Backdrop;
    }

    extension(BackgroundChoice choice)
    {
        internal BackdropSet? Backdrop => choice.Items.Count == 0 ? null
            : new([.. choice.Items.Select(item => item.Backdrop)], choice.Order, choice.PictureMinutes, choice.Switch);
    }

    extension(BackgroundItem item)
    {
        internal BackdropChoice Backdrop => new(item.File, item.Fit, item.Volume, item.Speed, item.Brightness, item.GlassLevels?.Over);
    }

    extension(ItemGlass glass)
    {
        internal GlassOver Over => new(glass.PagePercent / 100f, glass.TextPercent / 100f, glass.FadeRangePercent / 100f, glass.TextColor,
            glass.ShadowPercent / 100f, glass.ShadowWidth);
    }

    extension(PipPreset preset)
    {
        internal ViewLook Look => new ViewLook(preset.Brightness ?? 0, preset.Contrast ?? 0, preset.Dark == true).Validated();

        internal ViewTurn Turn => new(preset.Turns ?? 0, preset.Mirrored == true);
    }

    extension(AppSettings settings)
    {
        public ProgramSetup? SetupForWindow(nint window) =>
            settings.SavedSetups.Count == 0 ? null : ProgramSetup.Choose(settings.SavedSetups, WindowInfo.ProgramOf(window),
                WindowInfo.ExecutablePath(window), WindowInfo.Title(window), WindowInfo.ClassName(window));
    }

    extension(LogValue)
    {
        internal static LogValue ProgramOf(nint window) => LogValue.Program(WindowInfo.ProgramOf(window));

        internal static LogValue ClassOf(nint window) => LogValue.WindowClass(WindowInfo.ClassName(window));
    }
}
