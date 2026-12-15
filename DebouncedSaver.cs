namespace Ignis.Plugin.Clipboard;

/// <summary>
/// Runs <c>save</c> at most once per <c>interval</c>: the first request starts the wait, requests during it fold into
/// that save. Two saves never run at once: a request during a running save is saved one interval after it ends. A
/// failing save is reported to <c>onError</c> (it never escapes <see cref="Request"/> or the timer) and is tried again
/// without a new request, after twice the interval, then twice that, up to <see cref="MaxRetryDelay"/>; a save that
/// works brings the wait back to the interval.
/// <see cref="DisposeAsync"/> waits for a running save, then runs a pending one at once.
/// </summary>
public sealed class DebouncedSaver : IAsyncDisposable
{
    private readonly Action _save;
    private readonly TimeSpan _interval;
    private readonly Action<Exception>? _onError;
    private readonly ITimer _timer;
    private readonly Lock _gate = new();
    private readonly Lock _saveLock = new();
    private bool _pending;
    private bool _saving;
    private bool _disposed;
    private int _failures;

    /// <summary>The longest wait before a failed save is tried again.</summary>
    public static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(1);

    public DebouncedSaver(Action save, TimeSpan interval, TimeProvider time, Action<Exception>? onError = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);
        _save = save;
        _interval = interval;
        _onError = onError;
        _timer = time.CreateTimer(_ => OnTimer(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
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

        // Waits for a running save (it holds _saveLock), then saves what was folded into it.
        lock (_saveLock)
        {
            bool run;
            lock (_gate)
            {
                run = _pending;
                _pending = false;
            }

            if (run)
                RunSave();
        }
    }

    private void OnTimer()
    {
        lock (_gate)
        {
            // A save is running: it re-arms the timer when it ends, so this one is skipped, not run beside it.
            if (_disposed || !_pending || _saving)
                return;
            _pending = false;
            _saving = true;
        }

        // The outcome is recorded before _saveLock is let go, so a DisposeAsync waiting for this save sees a failed
        // save as still pending and runs it once more.
        lock (_saveLock)
        {
            var saved = false;
            try
            {
                saved = RunSave();
            }
            finally
            {
                lock (_gate)
                {
                    _saving = false;
                    if (saved)
                    {
                        _failures = 0;
                    }
                    else
                    {
                        _failures++;
                        _pending = true; // what failed to be saved is still to be saved
                    }

                    if (_pending && !_disposed)
                        _timer.Change(saved ? _interval : RetryDelay(), Timeout.InfiniteTimeSpan);
                }
            }
        }
    }

    /// <summary>Twice the interval after the first failure, doubling after each one, at most <see cref="MaxRetryDelay"/>.</summary>
    private TimeSpan RetryDelay()
    {
        var delay = _interval;
        for (var i = 0; i < _failures && delay < MaxRetryDelay; i++)
            delay += delay;
        return delay < MaxRetryDelay ? delay : MaxRetryDelay;
    }

    /// <summary>Runs the save; false when it failed (the failure went to <c>onError</c>).</summary>
    private bool RunSave()
    {
        try
        {
            _save();
            return true;
        }
        catch (Exception ex)
        {
            try { _onError?.Invoke(ex); } catch { }
            return false;
        }
    }
}
