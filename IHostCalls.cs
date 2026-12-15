using Ignis.Plugins.Sdk;

namespace Ignis.Plugin.Clipboard;

/// <summary>What the plugin asks Ignis to do; a seam so the tests need no running Ignis.</summary>
public interface IHostCalls
{
    Task PasteAsync(string text, CancellationToken ct);

    Task SetClipboardTextAsync(string text, CancellationToken ct);
}

/// <summary>The real calls: the SDK's host services.</summary>
public sealed class SdkHostCalls(PluginHostServices host) : IHostCalls
{
    public Task PasteAsync(string text, CancellationToken ct) => host.PasteAsync(text, ct);

    public Task SetClipboardTextAsync(string text, CancellationToken ct) => host.SetClipboardTextAsync(text, ct);
}
