using System.IO.Pipes;
using Microsoft.Win32.SafeHandles;

namespace WinScreen.Link;

internal abstract class SettingsLinkEnd(string threadName) : LinkEnd<SettingsMessage>(threadName)
{
    protected override string Encode(SettingsMessage message) => SettingsMessage.Encode(message);

    protected override SettingsMessage? Decode(string line) => SettingsMessage.Decode(line);

    protected override void OutboxFull() => Diagnostics.Log.Event("settingsLink.outboxFull");
}

// WinScreen's end: the pipe is made for one Settings process, and nothing but that process is read.
internal sealed class SettingsServer(string pipeName, Func<SafePipeHandle, uint> clientOf) : SettingsLinkEnd("WinScreen settings link")
{
    private NamedPipeServerStream? _pipe;
    private volatile uint _expected;

    internal string PipeName => pipeName;

    // The process the pipe was made for; known only once it has started, so a client before then waits for it.
    internal void Expect(uint process) => _expected = process;

    internal void Start()
    {
        var thread = new Thread(Serve) { IsBackground = true, Name = "WinScreen settings link" };
        thread.Start();
    }

    private void Serve()
    {
        try
        {
            using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            _pipe = pipe;
            pipe.WaitForConnectionAsync(Stopping.Token).GetAwaiter().GetResult();
            uint client = clientOf(pipe.SafePipeHandle);
            SpinWait.SpinUntil(() => _expected != 0 || Stopped, TimeSpan.FromSeconds(5));
            if (client == 0 || client != _expected)
            {
                Diagnostics.Log.Event("settingsLink.refused", ("process", (int)client));
                return;
            }
            Talk(pipe, client);
        }
        catch (OperationCanceledException) { return; } // Closed before Settings connected.
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            Diagnostics.Log.Swallowed(failure);
        }
        finally { _pipe = null; }
    }

    public override void Dispose()
    {
        base.Dispose();
        try { _pipe?.Dispose(); }
        catch (Exception failure) when (failure is IOException or ObjectDisposedException) { Diagnostics.Log.Swallowed(failure); }
    }
}

// Settings' end: it talks only to the WinScreen process that started it.
internal sealed class SettingsClient(string pipeName, uint parent, Func<SafePipeHandle, uint> serverOf) : SettingsLinkEnd("WinScreen Settings link")
{
    private NamedPipeClientStream? _pipe;

    // Returns once connected, or false; the conversation then runs on its own thread until the pipe breaks.
    internal bool Connect(TimeSpan wait)
    {
        try
        {
            var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            _pipe = pipe;
            pipe.ConnectAsync((int)wait.TotalMilliseconds, Stopping.Token).GetAwaiter().GetResult();
            if (serverOf(pipe.SafePipeHandle) != parent)
            {
                Diagnostics.Log.Event("settingsLink.wrongServer");
                pipe.Dispose();
                return false;
            }
            var thread = new Thread(() =>
            {
                Talk(pipe, parent);
                pipe.Dispose();
            }) { IsBackground = true, Name = "WinScreen Settings link" };
            thread.Start();
            SpinWait.SpinUntil(() => Connected || Stopped, TimeSpan.FromSeconds(2));
            return Connected;
        }
        catch (Exception failure) when (failure is IOException or TimeoutException or UnauthorizedAccessException or
                                            ObjectDisposedException or OperationCanceledException)
        {
            Diagnostics.Log.Swallowed(failure);
            return false;
        }
    }

    public override void Dispose()
    {
        base.Dispose();
        try { _pipe?.Dispose(); }
        catch (Exception failure) when (failure is IOException or ObjectDisposedException) { Diagnostics.Log.Swallowed(failure); }
    }
}
