using Ignis.Plugins.Sdk;

namespace Ignis.Plugin.Clipboard;

/// <summary>What the plugin asks Ignis to do; a seam so the tests need no running Ignis.</summary>
public interface IHostCalls
{
    Task PasteAsync(string text, CancellationToken ct);

    Task SetClipboardTextAsync(string text, CancellationToken ct);

    /// <summary>Tells Ignis the plugin's data changed, so it runs the search it shows again.</summary>
    Task NotifyDataChangedAsync(CancellationToken ct);
}

/// <summary>The real calls: the SDK's host services.</summary>
public sealed class SdkHostCalls(PluginHostServices host, PluginItems items) : IHostCalls
{
    public Task PasteAsync(string text, CancellationToken ct) => host.PasteAsync(text, ct);

    public Task SetClipboardTextAsync(string text, CancellationToken ct) => host.SetClipboardTextAsync(text, ct);

    public Task NotifyDataChangedAsync(CancellationToken ct) => items.NotifyDataChangedAsync(ct);
}
