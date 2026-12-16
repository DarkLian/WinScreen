using static WinScreen.Localization.UiText;
using WinScreen.Windows;

namespace WinScreen.Pip;

// What a window or display shows now, before choosing it; shared by both pickers.
internal static class PipSourcePreview
{
    // Still there and still allowed, as it was when listed. helped: an administrator app's window the helper opens.
    internal static bool StillValid(PipChoice choice, Func<nint, bool> allowed, bool helped) =>
        choice.Device is { } device
            ? new ScreenPipSource(device, null).IsAvailable
            : (helped ? choice.Identity?.IsSameWindow() == true : choice.Identity?.Matches() == true) && allowed(choice.Window);

    // Kept over the picker, which is in the Settings program: read by the tray's list of windows kept on top.
    private static volatile nint _shown;
    internal static nint Shown => _shown;

    // Null once shown and closed; else why it couldn't be. restore: a minimized window is restored first.
    internal static string? Show(IWin32Window? owner, PipChoice choice, bool helped, bool restore = false)
    {
        try
        {
            using var preview = new Form { Text = T("pip.sources.preview") + " - " + choice.Title,
                Size = new Size(640, 420), StartPosition = owner is null ? FormStartPosition.Manual : FormStartPosition.CenterParent, TopMost = true,
                BackColor = Settings.SettingsStyle.Page, ShowInTaskbar = false };
            preview.HandleCreated += (_, _) => Settings.ThemedDialog.ThemeCaption(preview.Handle);
            // The picker is in the Settings program: on the display it was used on, under the pointer.
            if (owner is null) Settings.ThemedDialog.CenterIn(preview, Screen.FromPoint(Cursor.Position).WorkingArea);
            preview.Shown += (_, _) => _shown = preview.Handle;
            preview.FormClosed += (_, _) => _shown = 0;
            if (choice.Device is { } device)
            {
                var source = new ScreenPipSource(device, null);
                source.Require();
                Rectangle bounds = source.Screen.Bounds;
                using var picture = new Bitmap(bounds.Width, bounds.Height);
                using (Graphics graphics = Graphics.FromImage(picture))
                    graphics.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
                preview.Controls.Add(new PictureBox { Dock = DockStyle.Fill, Image = picture, SizeMode = PictureBoxSizeMode.Zoom });
                preview.ShowDialog(owner);
                return null;
            }
            if (Native.User32.IsIconic(choice.Window))
            {
                if (!restore) return T("pip.sources.previewMinimized");
                Native.User32.ShowWindow(choice.Window, Native.User32.SW_RESTORE);
                for (int wait = 0; wait < 20 && Native.User32.IsIconic(choice.Window); wait++) Thread.Sleep(50);
                if (Native.User32.IsIconic(choice.Window)) return T("pip.sources.previewMinimized");
            }
            if (!helped) WindowIdentity.Capture(choice.Window).Require();
            else if (choice.Identity?.IsSameWindow() != true) throw new WindowOperationException(T("errors.identity.windowGone"));
            using var thumbnail = DwmThumbnail.TryCreate(preview.Handle, choice.Window);
            if (thumbnail is null) return null;
            void Update() => thumbnail.Show(preview.ClientRectangle, WindowInfo.VisiblePart(choice.Window, thumbnail.SourceSize));
            preview.Resize += (_, _) =>
            {
                // Minimized, the preview has no area to show anything in.
                if (preview.WindowState == FormWindowState.Minimized || preview.ClientSize.IsEmpty) return;
                try { Update(); }
                catch (WindowOperationException gone) { Diagnostics.Log.Swallowed(gone); }
            };
            Update();
            preview.ShowDialog(owner);
            return null;
        }
        catch (Exception failure) when (failure is WindowOperationException or System.ComponentModel.Win32Exception or
            System.Runtime.InteropServices.ExternalException)
        {
            return failure.Message;
        }
    }
}
