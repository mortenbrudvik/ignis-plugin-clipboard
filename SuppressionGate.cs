namespace Ignis.Plugin.Clipboard;

/// <summary>
/// Says whether clipboard changes are to be ignored: while any handle from <see cref="Suppress"/> is open, and for
/// <see cref="Tail"/> after the last one is disposed (the paste's own clipboard writes arrive late).
/// </summary>
internal sealed class SuppressionGate(TimeProvider time)
{
    public static readonly TimeSpan Tail = TimeSpan.FromSeconds(1);

    private readonly Lock _lock = new();
    private int _open;
    private long? _lastReleased;

    public bool IsSuppressed
    {
        get
        {
            lock (_lock)
                return _open > 0 || (_lastReleased is { } released && time.GetElapsedTime(released) < Tail);
        }
    }

    public IDisposable Suppress()
    {
        lock (_lock)
            _open++;
        return new Handle(this);
    }

    private void Release()
    {
        lock (_lock)
        {
            _open--;
            _lastReleased = time.GetTimestamp();
        }
    }

    private sealed class Handle(SuppressionGate gate) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                gate.Release();
        }
    }
}
