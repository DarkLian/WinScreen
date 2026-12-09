namespace WinScreen.Windows;

public static class WindowOpacity
{
    // Shown as 0%. Alpha 0 marks a view's hidden source and 1 a window Glass or Dark draws again (IsHiddenForView,
    // IsConcealed, read back after a crash and by the administrator helper), so a person's 0% must not write either.
    public const byte Minimum = 2;

    public static int PercentOf(byte alpha) => alpha <= Minimum ? 0 : (int)Math.Round(alpha * 100.0 / 255);
}
