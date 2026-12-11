using System.Runtime.InteropServices;

namespace WinScreen.Native;

internal static unsafe partial class ParentProcess
{
    private const uint QueryLimited = 0x1000;
    private const int BasicInformation = 0, CommandLineInformation = 60;

    [StructLayout(LayoutKind.Sequential)]
    private struct Basic
    {
        public nint ExitStatus, Peb, Affinity, Priority, Id, ParentId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        public ushort Length, MaximumLength;
        public char* Buffer;
    }

    [LibraryImport("ntdll.dll")]
    private static partial int NtQueryInformationProcess(nint process, int kind, void* value, int size, out int needed);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    internal static uint Id
    {
        get
        {
            Basic basic;
            return NtQueryInformationProcess(GetCurrentProcess(), BasicInformation, &basic, sizeof(Basic), out _) == 0 ? (uint)basic.ParentId : 0;
        }
    }

    internal static string? CommandLineOf(uint processId)
    {
        nint process = processId == 0 ? 0 : OpenProcess(QueryLimited, false, processId);
        if (process == 0) return null;
        try
        {
            NtQueryInformationProcess(process, CommandLineInformation, null, 0, out int size);
            if (size < sizeof(UnicodeString)) return null;
            byte[] buffer = new byte[size];
            fixed (byte* start = buffer)
            {
                if (NtQueryInformationProcess(process, CommandLineInformation, start, size, out _) != 0) return null;
                var text = (UnicodeString*)start;
                return new string(text->Buffer, 0, text->Length / sizeof(char));
            }
        }
        finally { CloseHandle(process); }
    }
}
