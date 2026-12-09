using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text;

namespace WinScreen.Link;

// One message per line over a pipe both ends have checked. Messages and Connected changes arrive on the reading thread;
// Send may be called from any thread.
internal abstract class LinkEnd<TMessage>(string threadName) : IDisposable where TMessage : class
{
    private const int OutboxSize = 256;
    // At most this long for what is queued to go out when this end closes (an exit message, a last save).
    private static readonly TimeSpan DrainLimit = TimeSpan.FromSeconds(1);

    private readonly object _gate = new();
    private BlockingCollection<string>? _outbox;
    private Thread? _delivering;
    private volatile bool _stopped;
    protected readonly CancellationTokenSource Stopping = new();

    internal event Action<TMessage>? Received;
    internal event Action<bool>? ConnectionChanged;

    public bool Connected { get; private set; }

    public uint Peer { get; private set; }

    protected bool Stopped => _stopped;

    protected abstract string Encode(TMessage message);

    protected abstract TMessage? Decode(string line);

    protected abstract void OutboxFull();

    // Queued: a peer that stops reading must not stall the caller (often the UI thread). False when there is no peer,
    // or it has stopped reading long enough for the queue to fill.
    internal bool Send(TMessage message)
    {
        lock (_gate)
        {
            if (_outbox is null || _outbox.IsAddingCompleted) return false;
            if (_outbox.TryAdd(Encode(message))) return true;
        }
        OutboxFull();
        return false;
    }

    private static void Deliver(BlockingCollection<string> outbox, StreamWriter writer)
    {
        try
        {
            foreach (string line in outbox.GetConsumingEnumerable())
            {
                writer.WriteLine(line);
                writer.Flush();
            }
        }
        catch (Exception failure) when (failure is IOException or ObjectDisposedException or InvalidOperationException)
        {
            Diagnostics.Log.Swallowed(failure);
        }
    }

    private void CloseOutbox()
    {
        Thread? delivering;
        lock (_gate)
        {
            _outbox?.CompleteAdding();
            delivering = _delivering;
        }
        if (delivering is not null && delivering != Thread.CurrentThread) delivering.Join(DrainLimit);
    }

    protected void Talk(PipeStream pipe, uint peer)
    {
        var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 1024, leaveOpen: true);
        var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, leaveOpen: true);
        var outbox = new BlockingCollection<string>(OutboxSize);
        var delivering = new Thread(() => Deliver(outbox, writer)) { IsBackground = true, Name = threadName + " out" };
        lock (_gate)
        {
            _outbox = outbox;
            _delivering = delivering;
        }
        delivering.Start();
        Peer = peer;
        Connected = true;
        ConnectionChanged?.Invoke(true);
        try
        {
            while (!_stopped && reader.ReadLine() is { } line)
                if (Decode(line) is { } message) Received?.Invoke(message);
        }
        catch (Exception failure) when (failure is IOException or ObjectDisposedException or OperationCanceledException)
        {
            Diagnostics.Log.Swallowed(failure);
        }
        finally
        {
            CloseOutbox();
            lock (_gate)
            {
                _outbox = null;
                _delivering = null;
            }
            try { writer.Dispose(); }
            catch (Exception failure) when (failure is IOException or ObjectDisposedException) { Diagnostics.Log.Swallowed(failure); }
            outbox.Dispose();
            reader.Dispose();
            Connected = false;
            Peer = 0;
            ConnectionChanged?.Invoke(false);
        }
    }

    public virtual void Dispose()
    {
        CloseOutbox();
        _stopped = true;
        Stopping.Cancel();
    }
}
