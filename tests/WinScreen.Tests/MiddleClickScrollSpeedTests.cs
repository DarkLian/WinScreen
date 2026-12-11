using WinScreen.Pip;
using Xunit;

namespace WinScreen.Tests;

public sealed class MiddleClickScrollSpeedTests
{
    // Chrome: 0.04 * distance^2.2 pixels per second, a wheel notch (120) per 100 pixels.
    [Theory]
    [InlineData(20, 35)]
    [InlineData(50, 262)]
    [InlineData(100, 1206)]
    [InlineData(200, 5540)]
    [InlineData(400, 25458)]
    public void The_pointer_s_distance_from_the_press_scrolls_as_fast_as_in_Chrome(double distance, double wheelPerSecond)
    {
        Assert.Equal(wheelPerSecond, PipInteraction.ScrollSpeed(distance), wheelPerSecond * .01);
        Assert.Equal(-wheelPerSecond, PipInteraction.ScrollSpeed(-distance), wheelPerSecond * .01);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    [InlineData(-15)]
    public void Close_to_the_press_nothing_scrolls(double distance) => Assert.Equal(0, PipInteraction.ScrollSpeed(distance));

    [Fact]
    public void Speed_grows_with_distance_and_stays_within_one_wheel_message()
    {
        double last = 0;
        for (int distance = 16; distance < 8000; distance += 7)
        {
            double speed = PipInteraction.ScrollSpeed(distance);
            Assert.True(speed >= last, $"{distance}");
            last = speed;
        }
        // The worker counts at most 50 ms between steps; a wheel message carries a 16-bit amount.
        Assert.True(last * .05 < short.MaxValue);
    }
}
