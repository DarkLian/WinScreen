using WinScreen.Native;
using WinScreen.Windows;

namespace WinScreen.Pip;

internal sealed record ItemGrab(string Name, Point FromCorner);

// Drag and drop as Windows runs it, and where a handed-over original goes. No state.
internal static class DragAndDrop
{
    internal static bool RunningInProcess(uint process)
    {
        if (process == 0) return false;
        try
        {
            using var running = System.Diagnostics.Process.GetProcessById((int)process);
            foreach (System.Diagnostics.ProcessThread thread in running.Threads)
                using (thread)
                    if (Running((uint)thread.Id)) return true;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { Diagnostics.Log.Swallowed(e); }
        return false;
    }

    internal static bool Running(uint thread)
    {
        var info = new GuiThreadInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<GuiThreadInfo>() };
        return thread != 0 && User32.GetGUIThreadInfo(thread, ref info) && info.Capture != 0 && WindowInfo.ClassName(info.Capture) == "CLIPBRDWNDCLASS";
    }

    internal static Rectangle DropPlace(Point pointer, Point spot, Size size, Rectangle area)
    {
        int x = pointer.X - spot.X, y = pointer.Y - spot.Y;
        x = size.Width >= area.Width ? area.Left : Math.Clamp(x, area.Left, area.Right - size.Width);
        y = size.Height >= area.Height ? area.Top : Math.Clamp(y, area.Top, area.Bottom - size.Height);
        return new Rectangle(new Point(x, y), size);
    }

    // As DropPlace, but the grabbed spot always on the area: a window bigger than it goes past its edges.
    internal static Rectangle PickupPlace(Point pointer, Point grab, Size size, Rectangle area)
    {
        static int Place(int at, int spot, int length, int start, int end)
        {
            if (length <= end - start) return Math.Clamp(at - spot, start, end - length);
            int least = Math.Max(end - length, start - spot), most = Math.Min(start, end - 1 - spot);
            return Math.Max(least, Math.Min(at - spot, most));
        }
        return new Rectangle(Place(pointer.X, grab.X, size.Width, area.Left, area.Right),
            Place(pointer.Y, grab.Y, size.Height, area.Top, area.Bottom), size.Width, size.Height);
    }

    internal static ItemGrab? ItemAt(string answer)
    {
        if (!answer.StartsWith("item:", StringComparison.Ordinal)) return null;
        int bar = answer.IndexOf('|', StringComparison.Ordinal);
        string[] at = bar < 0 ? [] : answer["item:".Length..bar].Split(',');
        return at.Length == 2 && int.TryParse(at[0], out int x) && int.TryParse(at[1], out int y)
            ? new ItemGrab(answer[(bar + 1)..], new Point(x, y)) : null;
    }

    internal static void PressThenBack(Point press, Point hand)
    {
        const uint Move = 0x0001, LeftDown = 0x0002, Absolute = 0x8000, VirtualDesk = 0x4000;
        Rectangle screen = SystemInformation.VirtualScreen;
        MouseInput At(Point p, uint flags) => new()
        {
            X = (int)((p.X - screen.Left + 0.5) * 65536 / screen.Width),
            Y = (int)((p.Y - screen.Top + 0.5) * 65536 / screen.Height),
            Flags = flags | Move | Absolute | VirtualDesk,
        };
        Input[] inputs = press == hand ? [new() { Type = 0, Mouse = At(press, LeftDown) }]
            : [new() { Type = 0, Mouse = At(press, LeftDown) }, new() { Type = 0, Mouse = At(hand, 0) }];
        User32.SendInput((uint)inputs.Length, inputs, System.Runtime.InteropServices.Marshal.SizeOf<Input>());
    }
}
