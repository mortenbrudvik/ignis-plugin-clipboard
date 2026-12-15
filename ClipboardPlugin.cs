using System.Runtime.CompilerServices;
using Ignis.Plugins.Protocol;
using Ignis.Plugins.Sdk;

namespace Ignis.Plugin.Clipboard;

/// <summary>
/// Clipboard History: <c>cb</c> lists and searches the text you copied, Enter pastes it. The history is kept in memory,
/// saved encrypted by <see cref="HistoryStore"/> and filled by an <see cref="IClipboardListener"/>. No log line or
/// exception message ever holds clipboard text.
/// </summary>
public sealed class ClipboardPlugin : IQueryHandler, IActionHandler, IPluginStartup, IAsyncDisposable
{
    internal const int MaxRows = 50;
    internal const int MaxPreviewLength = 20_000;
    internal const int DefaultMaxItems = 200;
    internal const int DefaultMaxAgeDays = 30;
    private static readonly TimeSpan SaveInterval = TimeSpan.FromSeconds(2);

    private readonly Func<PluginContext, IClipboardListener>? _listenerFactory;
    private readonly Func<PluginContext, HistoryStore>? _storeFactory;
    private readonly TimeProvider _time;

    private IHostCalls? _host;
    private IClipboardListener? _listener;
    private HistoryStore? _store;
    private IPluginLogger? _logger;
    private ClipboardHistory? _history;
    private DebouncedSaver? _saver;
    private SaveFailureLog? _saveFailures;
    private (int MaxItems, int MaxAgeDays) _limits = (DefaultMaxItems, DefaultMaxAgeDays);
    private int _disposed;

    /// <summary>For the program: the listener and the store are made once Ignis has given the plugin its context.</summary>
    public ClipboardPlugin(
        Func<PluginContext, IClipboardListener> listener, Func<PluginContext, HistoryStore> store, TimeProvider time)
    {
        _listenerFactory = listener;
        _storeFactory = store;
        _time = time;
    }

    /// <summary>For the tests: everything is given, and <see cref="Start"/> replaces <see cref="StartAsync"/>.</summary>
    internal ClipboardPlugin(
        IHostCalls host, IClipboardListener listener, HistoryStore store, (int MaxItems, int MaxAgeDays) limits,
        TimeProvider time, IPluginLogger logger)
    {
        _host = host;
        _listener = listener;
        _store = store;
        _limits = limits;
        _time = time;
        _logger = logger;
    }

    internal ClipboardHistory? History => _history;

    public Task StartAsync(PluginContext context, CancellationToken ct)
    {
        _logger = context.Logger;
        _host = new SdkHostCalls(context.Host, context.Items);
        _listener = _listenerFactory!(context);
        _store = _storeFactory!(context);
        _limits = ReadLimits(context.Settings);
        Start(() => context.Settings.Changed += () => ApplyLimits(ReadLimits(context.Settings)));
        return Task.CompletedTask;
    }

    /// <summary>
    /// Start-up, in this order: load the store, load the history, apply the limits, then subscribe what saves it
    /// (after the load, so the load itself starts no save), the settings and the listener. Start-up then requests one
    /// save, which persists what the age pruning dropped.
    /// </summary>
    internal void Start(Action? subscribeSettings = null)
    {
        var store = _store!;
        var listener = _listener!;
        var now = _time.GetUtcNow();

        var history = new ClipboardHistory(_limits.MaxItems, _limits.MaxAgeDays);
        history.Load(store.Load(), now);
        history.SetLimits(_limits.MaxItems, _limits.MaxAgeDays, now);
        _history = history;

        _saveFailures = _logger is null ? null : new SaveFailureLog(_logger, _time);
        var saver = new DebouncedSaver(SaveHistory, SaveInterval, _time, OnSaveError);
        _saver = saver;
        history.Changed += saver.Request;
        saver.Request();

        subscribeSettings?.Invoke();

        listener.TextCopied += OnTextCopied;
        listener.Start();
    }

    internal static (int MaxItems, int MaxAgeDays) ReadLimits(PluginSettings settings) => (
        Clamp(settings.GetNumber("maxItems"), 10, 1000, DefaultMaxItems),
        Clamp(settings.GetNumber("maxAgeDays"), 1, 365, DefaultMaxAgeDays));

    private static int Clamp(double? value, int min, int max, int fallback) =>
        value is { } v && !double.IsNaN(v) ? (int)Math.Clamp(Math.Round(v), min, max) : fallback;

    /// <summary>The settings changed: the new limits apply at once.</summary>
    internal void ApplyLimits((int MaxItems, int MaxAgeDays) limits)
    {
        _limits = limits;
        _history?.SetLimits(limits.MaxItems, limits.MaxAgeDays, _time.GetUtcNow());
    }

    private void SaveHistory()
    {
        var history = _history!;
        var store = _store!;
        if (store.NeedsLoad)
        {
            var fileItems = store.Load();
            if (store.NeedsLoad)
                throw new IOException("history.dat could not be read yet, so it is not saved over; the saver tries again later.");
            history.Merge(fileItems, _time.GetUtcNow());
        }

        store.Save(history.Snapshot());
        _saveFailures?.Succeeded();
    }

    private void OnSaveError(Exception ex) => _saveFailures?.Failed(ex);

    private void OnTextCopied(string text)
    {
        try
        {
            _history?.Add(text, _time.GetUtcNow());
        }
        catch (Exception ex)
        {
            _logger?.Warn("A copied text could not be added to the history: " + ex.GetType().Name);
        }
    }

    public async IAsyncEnumerable<PluginResult> QueryAsync(
        PluginQuery query, [EnumeratorCancellation] CancellationToken ct)
    {
        await Task.CompletedTask;
        var now = _time.GetUtcNow();
        var items = _history?.Search(query.Text, now) ?? [];
        if (items.Count == 0 && string.IsNullOrWhiteSpace(query.Text))
        {
            yield return new PluginResult("empty", "Nothing copied yet") { Subtitle = "Text you copy appears here" };
            yield break;
        }

        foreach (var item in items.Take(MaxRows))
        {
            ct.ThrowIfCancellationRequested();
            yield return new PluginResult(item.Id, RowText.Title(item.Text))
            {
                Subtitle = RowText.Subtitle(item, now),
                PreviewText = Preview(item.Text),
                Actions =
                [
                    // Ignis must hide first: the paste goes to the window that was in front.
                    PluginAction.Custom("paste", "Paste") with { IsDefault = true, HideAtOnce = true },
                    PluginAction.Copy(item.Text) with { Shortcut = "Alt+C" },
                    PluginAction.Custom("remove", "Remove") with { Shortcut = "Ctrl+Shift+Delete" },
                    PluginAction.Custom("clear", "Clear history") with
                    {
                        Confirm = new ActionConfirmation(
                            "Clear clipboard history?", "Every item is removed from this PC. This can't be undone.", "Clear"),
                    },
                ],
            };
        }
    }

    /// <summary>The preview is capped: a row with a very long text would be too large to send.</summary>
    internal static string Preview(string text)
    {
        if (text.Length <= MaxPreviewLength)
            return text;
        var length = char.IsHighSurrogate(text[MaxPreviewLength - 1]) ? MaxPreviewLength - 1 : MaxPreviewLength;
        return text[..length] + "…";
    }

    public async Task<ActionOutcome> InvokeAsync(PluginActionRequest request, CancellationToken ct)
    {
        switch (request.ActionId)
        {
            case "paste":
                return await PasteAsync(request.ResultId, ct).ConfigureAwait(false);
            case "remove":
                if (request.ResultId is { } id && _history?.Remove(id) == true)
                    await NotifyDataChangedAsync(ct).ConfigureAwait(false);
                return ActionOutcome.KeepWindowOpen;
            case "clear":
                Clear();
                await NotifyDataChangedAsync(ct).ConfigureAwait(false);
                return ActionOutcome.KeepWindowOpen;
            default:
                return ActionOutcome.KeepWindowOpen;
        }
    }

    private async Task<ActionOutcome> PasteAsync(string? id, CancellationToken ct)
    {
        var text = id is null ? null : _history?.Find(id)?.Text;
        if (text is null)
            return ActionOutcome.Hide;

        using (_listener!.Suppress())
        {
            try
            {
                await _host!.PasteAsync(text, ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Nothing to paste into, or Ignis refused: copying is what is left. Ignis is already hidden, so
                // nothing is thrown at it.
                LogHostFailure("The clipboard text could not be pasted", e);
            }

            try
            {
                // The pasted item stays on the clipboard.
                await _host!.SetClipboardTextAsync(text, ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                LogHostFailure("The clipboard text could not be copied", e);
            }
        }

        _history!.Add(text, _time.GetUtcNow());
        return ActionOutcome.Hide;
    }

    /// <summary>Ignis does not search again after a keep-open action unless the plugin says its data changed.</summary>
    private async Task NotifyDataChangedAsync(CancellationToken ct)
    {
        try
        {
            await _host!.NotifyDataChangedAsync(ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            LogHostFailure("Ignis could not be told the history changed", e);
        }
    }

    private void LogHostFailure(string message, Exception e) =>
        _logger?.Warn(message + ": " + e.GetType().Name + (e is PluginHostException h ? " (code " + h.Code + ")" : ""));

    private void Clear()
    {
        _history?.Clear();
        try
        {
            _store?.Delete();
        }
        catch (Exception ex)
        {
            _logger?.Warn("The saved clipboard history could not be deleted: " + ex.GetType().Name);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _listener?.Dispose();
        if (_saver is { } saver)
            await saver.DisposeAsync().ConfigureAwait(false);
    }
}
