using System.Diagnostics;
using System.Runtime.InteropServices;
using WinScreen.Native;
using WinScreen.Pip;
using WinScreen.Settings;
using WinScreen.Tests.Support;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests;

/// <summary>Enhanced hover in a desktop app nobody listed, known by Windows' own controls inside it: Notepad++.</summary>
[Trait("Category", "Interactive")]
public sealed class DesktopAppHoverTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const int ToolbarGetHotItem = 0x0400 + 71, ToolbarButtonCount = 0x0400 + 24;

    [DllImport("user32.dll")] private static extern nint SendMessageW(nint window, int message, nint wParam, nint lParam);

    /// <summary>With it, the toolbar button under the pointer stays lit while the pointer rests. Without it, it goes out.</summary>
    [NativeHoverFact]
    public void A_toolbar_button_stays_lit_under_the_pointer_by_default()
    {
        string exe = Path.Combine(AppContext.BaseDirectory, "test-apps", "notepad++", "notepad++.exe");
        if (!File.Exists(exe)) { Skipped.Because("Notepad++ isn't in test-apps."); return; }
        PipHoverPreferences before = PipHoverApps.Preferences;
        using var process = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, ArgumentList = { "-multiInst", "-nosession", "-noPlugin" } })!;
        try
        {
            Assert.True(Desktop.WaitFor(() => { process.Refresh(); return process.MainWindowHandle != 0 && Toolbar(process.MainWindowHandle) != 0; }, 20000),
                "Notepad++ didn't open.");
            nint window = process.MainWindowHandle, toolbar = Toolbar(window);
            User32.SetWindowPos(window, 0, 120, 100, 900, 600, 0x14);
            Thread.Sleep(800);
            PipHoverApps.Preferences = new PipHoverPreferences();
            Assert.Equal((PipHoverApp.Desktop, true), PipEnhancedHover.Describe(window));
            Assert.True(PipEnhancedHover.StartsOn(window));
            (int lit, string status, bool clears) off = Visit(window, toolbar, on: false), on = Visit(window, toolbar, on: true);
            output.WriteLine($"Lit in 20 looks: without {off.lit}, with {on.lit}. {on.status}");
            Assert.StartsWith("active", on.status);
            Assert.True(on.lit >= 18, $"The button went out: lit {on.lit} of 20. {on.status}");
            Assert.True(off.lit < on.lit, $"It stays lit without Enhanced hover too ({off.lit} of 20), so this test shows nothing.");
            Assert.True(on.clears, "The button stayed lit after the pointer left the view.");
        }
        finally
        {
            PipHoverApps.Preferences = before;
            if (!process.HasExited) { process.Kill(); process.WaitForExit(5000); }
        }
    }

    private static nint Toolbar(nint window) => ChildWindows.Of(window, 200).FirstOrDefault(child => User32.IsWindowVisible(child) &&
        WindowInfo.ClassName(child) == "ToolbarWindow32" && SendMessageW(child, ToolbarButtonCount, 0, 0) > 5);

    private static (int Lit, string Status, bool Clears) Visit(nint window, nint toolbar, bool on)
    {
        (int lit, string status, bool clears) result = (0, "", false);
        WindowMenuBuilderTests.OnUiThread(() =>
        {
            Point home = Desktop.CursorPosition();
            Desktop.MoveMouse(new Point(1000, 760));
            using var view = new PipWindow(window, new WindowController([]));
            view.ShowOnTop();
            view.Location = new Point(1000, 160);
            view.SetInteractive(true);
            if (!on) view.SetEnhancedHover(false); // On by itself otherwise.
            Exception? failure = null;
            var driver = new Thread(() =>
            {
                try
                {
                    Desktop.SlideMouse(new Point(view.Left + view.Width / 2, view.Top + view.Height / 2));
                    Assert.True(Desktop.WaitFor(() => view.LiveInteraction is not null), "No visit started: " + view.NoVisitBecause);
                    Assert.Equal(on, view.LiveInteraction!.EnhancedHover);
                    var (area, shown) = view.LiveInteraction!.CurrentGeometry;
                    Rectangle bounds = Desktop.BoundsOf(window), bar = Desktop.BoundsOf(toolbar);
                    Point button = new(bar.Left - bounds.Left + 14, bar.Top - bounds.Top + bar.Height / 2);
                    Point at = new(area.Left + (int)Math.Round((button.X - shown.Left) * (double)area.Width / shown.Width),
                        area.Top + (int)Math.Round((button.Y - shown.Top) * (double)area.Height / shown.Height));
                    Desktop.SlideMouse(at + new Size(6, 0));
                    Thread.Sleep(300);
                    Desktop.SlideMouse(at);
                    Thread.Sleep(700);
                    for (int look = 0; look < 20; look++)
                    {
                        if (SendMessageW(toolbar, ToolbarGetHotItem, 0, 0) >= 0) result.lit++;
                        Thread.Sleep(50);
                    }
                    result.status = view.LiveInteraction?.HoverStatus ?? "no visit";
                    Desktop.SlideMouse(new Point(view.Left - 60, view.Bottom + 60));
                    result.clears = Desktop.WaitFor(() => SendMessageW(toolbar, ToolbarGetHotItem, 0, 0) < 0, 3000);
                }
                catch (Exception e) { failure = e; }
                finally { Desktop.MoveMouse(home); }
            });
            driver.Start();
            while (driver.IsAlive) { Application.DoEvents(); Thread.Sleep(5); }
            view.Close();
            if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
        });
        return result;
    }
}
