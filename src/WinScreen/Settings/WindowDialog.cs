using System.Diagnostics;
using WinScreen.Glass;
using static WinScreen.Localization.UiText;

namespace WinScreen.Settings;

// An app whose largest window Glass shows live, typed or chosen from the apps with a window now.
internal sealed class WindowDialog : ThemedDialog
{
    private readonly TextBox _program = new() { Width = 420, AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.CustomSource };

    private WindowDialog() : base(T("settings.backgrounds.window.title"))
    {
        _program.AutoCompleteCustomSource.AddRange(Running());
        _program.PlaceholderText = T("programs.nameHint");
        Row(T("settings.backgrounds.window.label"), _program);
        Note(T("settings.backgrounds.window.help"));
        Buttons(T("common.add"), T("common.cancel"));
    }

    internal static string? Ask(IWin32Window owner)
    {
        using var dialog = new WindowDialog();
        if (dialog.ShowDialog(owner) != DialogResult.OK || dialog._program.Text.Trim().Length == 0) return null;
        return BackdropText.WindowText(dialog._program.Text);
    }

    private static string[] Running()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Process process in Process.GetProcesses())
            using (process)
            {
                try
                {
                    if (process.MainWindowHandle != 0 && process.Id != Environment.ProcessId) names.Add(process.ProcessName);
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { continue; } // Ended meanwhile.
            }
        return [.. names];
    }
}
