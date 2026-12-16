namespace WinScreen.Windows;

public sealed class WindowOperationException(string message) : Exception(message)
{
    // What a change to another app's window can meet and say to the person, rather than a bug.
    public static bool IsExpected(Exception failure) => failure is WindowOperationException or IOException
        or UnauthorizedAccessException or System.Security.SecurityException or System.Runtime.InteropServices.ExternalException;
}
