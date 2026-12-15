namespace Ignis.Plugin.Clipboard;

/// <summary>
/// Runs <c>save</c> at most once per <c>interval</c>: the first request starts the wait, requests during it fold into
/// that save. A failing save is reported to <c>onError</c>; it never escapes <see cref="Request"/> or the timer.
/// </summary>
public sealed class DebouncedSaver : IAsyncDisposable
{
    private readonly Action _save;
    private readonly TimeSpan _interval;
    private readonly Action<Exception>? _onError;
    private readonly ITimer _timer;
    private readonly Lock _gate = new();
    private bool _pending;
    private bool _disposed;

    public DebouncedSaver(Action save, TimeSpan interval, TimeProvider time, Action<Exception>? onError = null)
    {
        _save = save;
        _interval = interval;
        _onError = onError;
        _timer = time.CreateTimer(_ => Flush(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public void Request()
    {
        lock (_gate)
        {
            if (_disposed || _pending)
                return;
            _pending = true;
            _timer.Change(_interval, Timeout.InfiniteTimeSpan);
        }
    }

    public async ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
        }

        await _timer.DisposeAsync().ConfigureAwait(false);
        Flush();
    }

    private void Flush()
    {
        lock (_gate)
        {
            if (!_pending)
                return;
            _pending = false;
        }

        try
        {
            _save();
        }
        catch (Exception ex)
        {
            try { _onError?.Invoke(ex); } catch { }
        }
    }
}
