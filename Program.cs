using Ignis.Plugin.Clipboard;

// The SDK disposes the plugin when it shuts down: that stops the listener and saves the history.
var plugin = new ClipboardPlugin(
    context => new Win32ClipboardListener(context.Logger, TimeProvider.System),
    context => new HistoryStore(context.DataDirectory, new QuietRepeatsLogger(context.Logger, TimeProvider.System)),
    TimeProvider.System);

// The SDK type by its full name, so that a project named like it (PluginHost) still builds.
await global::Ignis.Plugins.Sdk.PluginHost.RunAsync(plugin);
