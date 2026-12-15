namespace Ignis.Plugin.Clipboard;

/// <summary>Watches the clipboard and raises the text that is copied.</summary>
public interface IClipboardListener : IDisposable
{
    /// <summary>Raised with the copied text, on the listener's own thread, after the clipboard is closed again.</summary>
    event Action<string>? TextCopied;

    /// <summary>Starts watching. Throws when the watching window cannot be made.</summary>
    void Start();

    /// <summary>
    /// Ignores clipboard changes until the returned handle is disposed and one second more. Suppressions stack: changes
    /// are ignored until every handle is disposed, plus one second after the last.
    /// </summary>
    IDisposable Suppress();
}
