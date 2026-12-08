using System.Reflection;
using System.Runtime.InteropServices;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

/// <summary>
/// A claimed press (a window menu press, or a drag) waits for its own release to swallow it. That release can go
/// where the hook isn't told, as to an administrator window that came to the front in between. The press stayed
/// claimed for good: the next release of that button was swallowed, from the app it belonged to, and the hook couldn't
/// be removed. A second press of the same button proves the release was lost. The hook's callback is called here as
/// Windows would call it.
/// </summary>
public sealed class MouseGestureReleaseTests
{
    private const int WM_RBUTTONDOWN = 0x0204, WM_RBUTTONUP = 0x0205, WM_MBUTTONDOWN = 0x0207, WM_MBUTTONUP = 0x0208;
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    private static nint Hook(MouseGestures gestures, int message)
    {
        nint data = Marshal.AllocHGlobal(64);
        try
        {
            Marshal.Copy(new byte[64], 0, data, 64);
            return (nint)typeof(MouseGestures).GetMethod("Callback", Private)!.Invoke(gestures, [0, (nint)message, data])!;
        }
        finally { Marshal.FreeHGlobal(data); }
    }

    private static void Claim(MouseGestures gestures, int release)
    {
        typeof(MouseGestures).GetField("_pendingRelease", Private)!.SetValue(gestures, release);
        typeof(MouseGestures).GetField("_swallowRelease", Private)!.SetValue(gestures, true);
    }

    private static bool Swallowing(MouseGestures gestures) =>
        (bool)typeof(MouseGestures).GetField("_swallowRelease", Private)!.GetValue(gestures)!;

    [Theory]
    [InlineData(WM_MBUTTONDOWN, WM_MBUTTONUP)]
    [InlineData(WM_RBUTTONDOWN, WM_RBUTTONUP)]
    public void A_second_press_of_the_claimed_button_lets_its_release_through(int down, int up)
    {
        using var gestures = new MouseGestures(_ => false, _ => { });
        Claim(gestures, up);
        Assert.NotEqual(1, Hook(gestures, down));
        Assert.False(Swallowing(gestures), "The lost release still held the claimed press.");
        Assert.NotEqual(1, Hook(gestures, up)); // The app's own release reaches it.
    }

    [Fact]
    public void Another_button_pressed_meanwhile_leaves_the_claimed_release_to_be_swallowed()
    {
        using var gestures = new MouseGestures(_ => false, _ => { });
        Claim(gestures, WM_MBUTTONUP);
        Hook(gestures, WM_RBUTTONDOWN);
        Hook(gestures, WM_RBUTTONUP);
        Assert.True(Swallowing(gestures));
        Assert.Equal(1, Hook(gestures, WM_MBUTTONUP));
        Assert.False(Swallowing(gestures));
    }
}
