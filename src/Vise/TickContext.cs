namespace Vise;

// Post can come from an I/O completion on any thread. Only the script thread
// pumps work, and work posted by a continuation must wait for another pump.
internal sealed class TickContext(Action<Exception> onError, Action warnClosed) : SynchronizationContext
{
    private readonly Queue<(SendOrPostCallback Callback, object? State)> _pending = new();
    private bool _closed;
    private bool _warned;

    public override SynchronizationContext CreateCopy() => this;

    public override void Post(SendOrPostCallback d, object? state)
    {
        lock (_pending)
        {
            if (!_closed)
            {
                _pending.Enqueue((d, state));
                return;
            }
        }
        WarnIfClosed();
    }

    // Async void calls this before the first await. Warn while OnUnload still
    // has a host logger, even if an I/O completion won't post until much later.
    public override void OperationStarted() => WarnIfClosed();

    private void WarnIfClosed()
    {
        lock (_pending)
        {
            if (!_closed || _warned)
                return;
            _warned = true;
        }

        // The logger takes the lifetime lock. Release the queue lock first.
        warnClosed();
    }

    public override void Send(SendOrPostCallback d, object? state)
    {
        if (Current != this)
            throw new NotSupportedException("Use Post to queue work for the script thread.");
        d(state);
    }

    internal void Pump()
    {
        int count;
        lock (_pending)
            count = _pending.Count;

        while (count-- > 0)
        {
            (SendOrPostCallback Callback, object? State) work;
            lock (_pending)
            {
                if (!_pending.TryDequeue(out work))
                    return;
            }

            try { work.Callback(work.State); }
            catch (Exception ex) { onError(ex); }
        }
    }

    internal void Close()
    {
        lock (_pending)
        {
            _closed = true;
            _pending.Clear();
        }
    }
}
