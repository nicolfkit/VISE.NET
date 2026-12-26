namespace Vise;

public sealed partial class ViseContext
{
    private readonly List<KeyListener> _keys = [];

    /// <summary>Resolve the current binding on each key press. Runs on the tick thread while the menu is closed.</summary>
    public IDisposable OnKeyPressed(Func<KeyBind> bind, Action handler)
    {
        ArgumentNullException.ThrowIfNull(bind);
        ArgumentNullException.ThrowIfNull(handler);
        if (s_callbackContext != this)
            throw new InvalidOperationException("Register keys from a mod callback or its tick continuation.");

        lock (_lifetime)
        {
            ObjectDisposedException.ThrowIf(_disabled, this);
            var listener = new KeyListener(this, bind, handler);
            _keys.Add(listener);
            return listener;
        }
    }

    private sealed class KeyListener(ViseContext owner, Func<KeyBind> bind, Action handler) : IDisposable
    {
        private volatile bool _disposed;

        public void Dispose()
        {
            lock (owner._lifetime)
            {
                _disposed = true;
                owner._keys.Remove(this);
            }
        }

        internal void Deliver(KeyBind key)
        {
            if (!_disposed && bind() == key && !_disposed && !owner._disabled)
                handler();
        }
    }

    internal void Press(KeyBind key)
    {
        KeyListener[] listeners;
        lock (_lifetime)
            listeners = _keys.ToArray();
        foreach (var listener in listeners)
            RunCallback(() => listener.Deliver(key));
    }
}
