using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WinScreen.Native;

// An ordinary timed wait ends on the system timer's tick, about 15.6 ms; this one ends on time.
internal sealed class DeadlineTimer : IDisposable
{
    private const uint HighResolution = 2, AllAccess = 0x1F0003;

    internal EventWaitHandle Handle { get; } = new(false, EventResetMode.AutoReset);

    internal DeadlineTimer()
    {
        nint timer = Kernel32.CreateWaitableTimerEx(0, 0, HighResolution, AllAccess);
        if (timer == 0) timer = Kernel32.CreateWaitableTimerEx(0, 0, 0, AllAccess);
        if (timer == 0) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        // Replacing the handle doesn't close the event it had.
        SafeWaitHandle made = Handle.SafeWaitHandle;
        Handle.SafeWaitHandle = new SafeWaitHandle(timer, true);
        made.Dispose();
    }

    // Setting it again clears a signal it had not yet given.
    internal void Arm(TimeSpan after)
    {
        long due = -Math.Max(1, after.Ticks);
        if (!Kernel32.SetWaitableTimerEx(Handle.SafeWaitHandle, in due, 0, 0, 0, 0, 0))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }

    public void Dispose() => Handle.Dispose();
}
