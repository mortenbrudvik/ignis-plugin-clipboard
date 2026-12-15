using Ignis.Plugins.Sdk;

namespace Ignis.Plugin.Clipboard;

/// <summary>
/// What the log says about a history that cannot be saved. The saver tries again every minute at most, so a failure
/// that lasts (a full disk, a file locked for hours) would fill the log: the first failure is logged in full, the
/// same kind again at most once an hour (with the number of failed attempts), a different kind at once, and a save
/// that works after failures once. Not thread-safe by itself: it is called under the saver's save lock.
/// </summary>
public sealed class SaveFailureLog(IPluginLogger logger, TimeProvider time)
{
    /// <summary>How long the same failure stays quiet before it is mentioned again.</summary>
    public static readonly TimeSpan ReminderInterval = TimeSpan.FromHours(1);

    private readonly Lock _gate = new();
    private Type? _kind;
    private int _attempts;
    private DateTimeOffset _lastLogged;

    public void Failed(Exception exception)
    {
        lock (_gate)
        {
            var now = time.GetUtcNow();
            var kind = exception.GetType();
            if (_kind != kind)
            {
                _kind = kind;
                _attempts = 1;
                _lastLogged = now;
                logger.Warn("The clipboard history could not be saved: " + kind.Name, exception);
                return;
            }

            _attempts++;
            if (now - _lastLogged < ReminderInterval)
                return;
            _lastLogged = now;
            logger.Warn($"The clipboard history still could not be saved: {kind.Name} ({_attempts} failed attempts so far).");
        }
    }

    public void Succeeded()
    {
        lock (_gate)
        {
            if (_kind is null)
                return;
            logger.Info($"The clipboard history was saved again after {_attempts} failed attempts.");
            _kind = null;
            _attempts = 0;
        }
    }
}
