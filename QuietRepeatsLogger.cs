using Ignis.Plugins.Sdk;

namespace Ignis.Plugin.Clipboard;

/// <summary>
/// A logger that passes a warning on at once the first time and, while the very same text repeats, at most once an
/// hour with a count: a read that keeps failing is tried again by every save, and would log each time. Other levels
/// are passed on as they are.
/// </summary>
public sealed class QuietRepeatsLogger(IPluginLogger inner, TimeProvider time) : IPluginLogger
{
    private const int MaxRemembered = 64;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, (DateTimeOffset Logged, int Count)> _seen = [];

    public void Debug(string message) => inner.Debug(message);

    public void Info(string message) => inner.Info(message);

    public void Error(string message, Exception? exception = null) => inner.Error(message, exception);

    public void Warn(string message, Exception? exception = null)
    {
        string? text;
        lock (_gate)
        {
            var now = time.GetUtcNow();
            if (!_seen.TryGetValue(message, out var entry))
            {
                if (_seen.Count >= MaxRemembered)
                    _seen.Clear();
                _seen[message] = (now, 1);
                text = message;
            }
            else if (now - entry.Logged < SaveFailureLog.ReminderInterval)
            {
                _seen[message] = (entry.Logged, entry.Count + 1);
                text = null;
            }
            else
            {
                _seen[message] = (now, entry.Count + 1);
                text = $"{message} (repeated; {entry.Count + 1} times so far)";
            }
        }

        if (text is not null)
            inner.Warn(text, exception);
    }
}
