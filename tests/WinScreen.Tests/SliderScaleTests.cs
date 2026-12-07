using WinScreen.Settings;
using Xunit;

namespace WinScreen.Tests;

/// <summary>
/// Glass's fade range is kept as 1% to 650% but shown and moved as 0 to 100 (the owner, 8 Dec 2026: every percentage
/// slider goes 0 to 100; it went 1 to 650 on a curve, by 1 up to about 100 and in jumps above). 50 is the band Glass
/// always had.
/// </summary>
public sealed class SliderScaleTests
{
    [Fact]
    public void The_fade_range_shows_0_to_100_with_the_usual_band_at_50()
    {
        using ScaledNumber fade = ScaledNumber.FadeRange();
        foreach ((int stored, int shown) in new[] { (1, 0), (100, 50), (EffectPreferences.MostFadeRange, 100) })
        {
            fade.Value = stored;
            Assert.Equal(shown, fade.Shown);
        }
        for (int shown = 0; shown <= 100; shown++)
        {
            fade.SetShown(shown);
            Assert.Equal(shown, fade.Shown);
        }
    }

    // Opening Settings mustn't change a saved value that falls between two shown steps: only moving the slider does.
    [Fact]
    public void A_stored_value_between_steps_stays_until_the_slider_moves()
    {
        using ScaledNumber fade = ScaledNumber.FadeRange();
        fade.Value = 137;
        int shown = fade.Shown;
        fade.SetShown(shown);
        Assert.Equal(137, fade.Value);
        fade.SetShown(shown + 1);
        Assert.NotEqual(137, fade.Value);
        Assert.Equal(shown + 1, fade.Shown);
    }
}
