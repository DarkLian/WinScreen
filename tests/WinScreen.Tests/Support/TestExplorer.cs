using System.Diagnostics;
using System.Runtime.InteropServices;
using WinScreen.Windows;
using Xunit;

namespace WinScreen.Tests.Support;

/// <summary>
/// A File Explorer window of the test's own. Explorer can open a folder as a new tab in a window that is already open
/// (Windows 11: "Open desktop folders and external folder links in new tab"). That window is the person's, and a test
/// that moved it, put a view on it or closed it would take the person's tabs with it, so then only the new tab is closed
/// and the test returns early.
/// </summary>
internal static class TestExplorer
{
    internal const string OpenedAsATab = "File Explorer opened the test folder as a tab in a window that was already open.";

    private static List<nint> ExplorerWindows()
    {
        var found = new List<nint>();
        foreach (Process process in Process.GetProcessesByName("explorer"))
            using (process)
                Desktop.EachProcessWindow(process.Id, window =>
                {
                    if (WindowInfo.ClassName(window) == "CabinetWClass") found.Add(window);
                });
        return found;
    }

    /// <summary>
    /// Opens the folder and gives its window, or 0 when it opened in a window that was already open (say
    /// <see cref="OpenedAsATab"/> with <see cref="Skipped.Because"/> and return). Fails when it doesn't open at all.
    /// </summary>
    internal static nint Open(string folder)
    {
        string name = Path.GetFileName(folder);
        var before = new HashSet<nint>(ExplorerWindows());
        Process.Start(new ProcessStartInfo("explorer.exe", folder) { UseShellExecute = true })?.Dispose();
        nint window = 0;
        Assert.True(Desktop.WaitFor(() =>
        {
            window = ExplorerWindows().FirstOrDefault(found => WindowInfo.Title(found).StartsWith(name, StringComparison.Ordinal));
            return window != 0;
        }, 15000), "File Explorer didn't open " + name + ".");
        if (!before.Contains(window)) return window;
        CloseTab(window, name);
        return 0;
    }

    private static void CloseTab(nint window, string name)
    {
        if (Type.GetTypeFromProgID("Shell.Application") is not { } type || Activator.CreateInstance(type) is not { } shell) return;
        try
        {
            foreach (dynamic tab in ((dynamic)shell).Windows())
            {
                if ((long)tab.HWND != window.ToInt64()) continue;
                string path = ((string)tab.Document.Folder.Self.Path).TrimEnd('\\');
                if (string.Equals(Path.GetFileName(path), name, StringComparison.OrdinalIgnoreCase)) tab.Quit();
            }
        }
        catch (Exception e) when (e is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            Console.WriteLine($"The test's tab in File Explorer stays open: {e.GetType().Name}");
        }
        finally { Marshal.ReleaseComObject(shell); }
    }
}
