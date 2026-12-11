using WinScreen.Hotkeys;
using WinScreen.Native;
using WinScreen.Tests.Support;
using Xunit;

namespace WinScreen.Tests;

[Trait("Category", "RealWindows")]
public class HotkeyHostTests
{
    private const uint Modifiers = User32.MOD_CONTROL | User32.MOD_ALT;

    private static void OnUiThread(Action test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                test();
            }
            catch (Exception e)
            {
                failure = e;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
            throw new Xunit.Sdk.XunitException(failure.ToString());
    }

    [Fact]
    [Trait("Category", "Interactive")]
    public void Real_key_press_reaches_the_app()
    {
        OnUiThread(() =>
        {
            using var host = new HotkeyHost();
            int pressed = 0;
            host.Pressed += id => pressed = id;
            Assert.True(host.TryRegister(7, Modifiers, Keys.F24, out string? failure), failure);

            Desktop.Press(Keys.F24, Keys.ControlKey, Keys.Menu);

            Assert.True(Desktop.WaitFor(() => pressed == 7, 2000, Application.DoEvents));
        });
    }

    // An uninstall run without administrator rights couldn't close a copy running with them: WinScreen let in only
    // its Settings message, and WM_CLOSE never arrived. Its own close message ends it the way WM_CLOSE does. Whether
    // Windows lets it through to an elevated copy needs an uninstall in the VM with -Elevated.
    [Fact]
    public void Its_own_close_message_closes_it_like_WM_CLOSE()
    {
        OnUiThread(() =>
        {
            using var host = new HotkeyHost();
            int closed = 0;
            host.CloseRequested += () => closed++;
            Assert.NotEqual(0, Tray.Launch.Close);
            User32.SendMessage(host.Handle, (uint)Tray.Launch.Close, 0, 0);
            User32.SendMessage(host.Handle, (uint)User32.WM_CLOSE, 0, 0);
            Assert.Equal(2, closed);
        });
    }

    [Fact]
    public void A_hotkey_already_taken_is_reported()
    {
        OnUiThread(() =>
        {
            using var first = new HotkeyHost();
            using var second = new HotkeyHost();
            Assert.True(first.TryRegister(8, Modifiers, Keys.F23, out _));

            Assert.False(second.TryRegister(8, Modifiers, Keys.F23, out string? failure));
            Assert.False(string.IsNullOrWhiteSpace(failure));
        });
    }

    [Fact]
    public void One_taken_hotkey_at_startup_leaves_the_others_working()
    {
        OnUiThread(() =>
        {
            using var host = new HotkeyHost();
            using var blocker = new HotkeyHost();
            using var probe = new HotkeyHost();
            Assert.True(blocker.TryRegister(2, Modifiers, Keys.F23, out _));
            var conflicts = host.RegisterAvailable(new Dictionary<int, (uint, Keys)>
            {
                [1] = (Modifiers, Keys.F23),
                [3] = (Modifiers, Keys.F22),
            });
            Assert.Equal([1], conflicts);
            Assert.False(probe.TryRegister(5, Modifiers, Keys.F22, out _)); // Held by the host, as hoped.
        });
    }

    [Fact]
    public void Replacement_conflicts_and_failed_persistence_leave_the_previous_recovery_binding_active()
    {
        OnUiThread(() =>
        {
            using var host = new HotkeyHost();
            using var blocker = new HotkeyHost();
            using var probe = new HotkeyHost();
            Assert.True(host.TryRegister(1, Modifiers, Keys.F24, out _));
            Assert.True(blocker.TryRegister(2, Modifiers, Keys.F23, out _));
            bool persisted = false;
            Assert.False(host.TryReplaceBindings(new Dictionary<int, (uint, Keys)> { [1] = (Modifiers, Keys.F23) }, _ => false,
                () => persisted = true, out var conflicts));
            Assert.Equal([1], conflicts);
            Assert.False(persisted);
            Assert.False(probe.TryRegister(3, Modifiers, Keys.F24, out _));
            Assert.Throws<IOException>(() => host.TryReplaceBindings(
                new Dictionary<int, (uint, Keys)> { [1] = (Modifiers, Keys.F22) }, _ => false,
                () => throw new IOException("Injected write failure"), out _));
            Assert.False(probe.TryRegister(3, Modifiers, Keys.F24, out _));
            Assert.True(probe.TryRegister(4, Modifiers, Keys.F22, out _));
        });
    }
}
