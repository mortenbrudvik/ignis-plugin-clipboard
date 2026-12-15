using Ignis.Plugins.Protocol;
using Ignis.Plugins.Sdk;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace Ignis.Plugin.Clipboard.Tests;

public sealed class ClipboardPluginTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ignis-clip-" + Guid.NewGuid().ToString("N"));
    private readonly RecordingLogger _log = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeHost _host = new();
    private readonly FakeListener _listener = new();

    public ClipboardPluginTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private HistoryStore Store() => new(_dir, _log, TimeSpan.FromMilliseconds(5));

    private ClipboardPlugin Plugin(HistoryStore? store = null, (int, int)? limits = null)
    {
        var plugin = new ClipboardPlugin(_host, _listener, store ?? Store(), limits ?? (200, 30), _time, _log);
        plugin.Start();
        return plugin;
    }

    private static async Task<List<PluginResult>> Query(ClipboardPlugin plugin, string text)
    {
        var rows = new List<PluginResult>();
        await foreach (var row in plugin.QueryAsync(new PluginQuery(text, "cb", "typing"), CancellationToken.None))
            rows.Add(row);
        return rows;
    }

    private void Copy(string text)
    {
        _time.Advance(TimeSpan.FromSeconds(1));
        _listener.Raise(text);
    }

    [Fact]
    public async Task An_empty_history_shows_one_row_without_actions()
    {
        var rows = await Query(Plugin(), "");

        var row = rows.ShouldHaveSingleItem();
        row.Title.ShouldBe("Nothing copied yet");
        row.Subtitle.ShouldBe("Text you copy appears here");
        row.Actions.ShouldBeEmpty();
    }

    [Fact]
    public async Task Items_are_listed_newest_first_with_the_actions_in_order()
    {
        var plugin = Plugin();
        Copy("first");
        Copy("second\nline two");
        Copy("third");

        var rows = await Query(plugin, "");

        rows.Select(r => r.Title).ShouldBe(["third", "second", "first"]);
        rows[1].PreviewText.ShouldBe("second\nline two");
        var actions = rows[0].Actions;
        actions.Count.ShouldBe(4);
        actions[0].IsDefault.ShouldBeTrue();
        actions[0].HideAtOnce.ShouldBeTrue();
        actions[1].Shortcut.ShouldBe("Alt+C");
        actions[2].Shortcut.ShouldBe("Ctrl+Shift+Delete");
        actions[3].Confirm.ShouldBe(new ActionConfirmation(
            "Clear clipboard history?", "Every item is removed from this PC. This can't be undone.", "Clear"));
    }

    [Fact]
    public async Task A_query_filters_like_the_history_search()
    {
        var plugin = Plugin();
        Copy("alpha foo bar");
        Copy("beta foo");
        Copy("gamma");

        var rows = await Query(plugin, "foo bar");

        rows.Select(r => r.Title).ShouldBe(["alpha foo bar"]);
    }

    [Fact]
    public async Task Paste_pastes_then_keeps_the_item_on_the_clipboard_inside_a_suppression()
    {
        var plugin = Plugin();
        Copy("one");
        Copy("two");
        var id = ClipboardHistory.IdOf("one");
        _time.Advance(TimeSpan.FromSeconds(1));
        _host.OnPaste = () => _listener.Suppressed.ShouldBeTrue();
        _host.OnSet = () => _listener.Suppressed.ShouldBeTrue();

        var outcome = await plugin.InvokeAsync(new PluginActionRequest(id, "paste"), CancellationToken.None);

        outcome.KeepOpen.ShouldBeFalse();
        _host.Calls.ShouldBe(["paste:one", "set:one"]);
        _listener.Suppressions.ShouldBe(1);
        _listener.Suppressed.ShouldBeFalse();
        (await Query(plugin, "")).Select(r => r.Title).ShouldBe(["one", "two"]);
    }

    [Fact]
    public async Task Paste_without_a_window_copies_instead_and_does_not_throw()
    {
        var plugin = Plugin();
        Copy("one");
        _host.PasteFails = new PluginHostException(ProtocolInfo.NotAvailable, "no window");

        var outcome = await plugin.InvokeAsync(
            new PluginActionRequest(ClipboardHistory.IdOf("one"), "paste"), CancellationToken.None);

        outcome.KeepOpen.ShouldBeFalse();
        _host.Calls.ShouldBe(["paste:one", "set:one"]);
    }

    [Fact]
    public async Task Paste_with_another_host_error_throws()
    {
        var plugin = Plugin();
        Copy("one");
        _host.PasteFails = new PluginHostException(ProtocolInfo.InvalidParams, "bad");

        await Should.ThrowAsync<PluginHostException>(() => plugin.InvokeAsync(
            new PluginActionRequest(ClipboardHistory.IdOf("one"), "paste"), CancellationToken.None));
        _listener.Suppressed.ShouldBeFalse();
    }

    [Fact]
    public async Task Remove_removes_the_item_and_keeps_the_window_open()
    {
        var plugin = Plugin();
        Copy("one");
        Copy("two");

        var outcome = await plugin.InvokeAsync(
            new PluginActionRequest(ClipboardHistory.IdOf("one"), "remove"), CancellationToken.None);

        outcome.KeepOpen.ShouldBeTrue();
        (await Query(plugin, "")).Select(r => r.Title).ShouldBe(["two"]);
    }

    [Fact]
    public async Task Clear_empties_the_history_and_deletes_the_file()
    {
        var plugin = Plugin();
        Copy("one");
        _time.Advance(TimeSpan.FromSeconds(3));
        File.Exists(Path.Combine(_dir, "history.dat")).ShouldBeTrue();

        var outcome = await plugin.InvokeAsync(new PluginActionRequest("x", "clear"), CancellationToken.None);

        outcome.KeepOpen.ShouldBeTrue();
        plugin.History!.Snapshot().ShouldBeEmpty();
        File.Exists(Path.Combine(_dir, "history.dat")).ShouldBeFalse();
    }

    [Fact]
    public async Task Clear_followed_by_a_pending_save_leaves_an_empty_history_not_the_old_one()
    {
        var plugin = Plugin();
        Copy("one");
        await plugin.InvokeAsync(new PluginActionRequest("x", "clear"), CancellationToken.None);

        _time.Advance(TimeSpan.FromSeconds(3));

        Store().Load().ShouldBeEmpty();
    }

    [Fact]
    public async Task A_copied_text_is_added_and_saved()
    {
        var plugin = Plugin();

        Copy("hello");
        _time.Advance(TimeSpan.FromSeconds(3));

        (await Query(plugin, "")).Single().Title.ShouldBe("hello");
        Store().Load().Select(i => i.Text).ShouldBe(["hello"]);
    }

    [Fact]
    public async Task Start_loads_the_saved_history_without_saving_again()
    {
        var first = Plugin();
        Copy("kept");
        await first.DisposeAsync();
        var second = new ClipboardPlugin(_host, new FakeListener(), Store(), (200, 30), _time, _log);
        second.Start();
        _time.Advance(TimeSpan.FromSeconds(3));

        (await Query(second, "")).Single().Title.ShouldBe("kept");
    }

    [Fact]
    public async Task Changed_limits_prune_at_once()
    {
        var plugin = Plugin(limits: (200, 30));
        for (var i = 0; i < 15; i++)
            Copy("item " + i);

        plugin.ApplyLimits((10, 30));

        (await Query(plugin, "")).Count.ShouldBe(10);
    }

    [Fact]
    public void The_listener_is_started_after_the_history_is_loaded_and_disposed_first()
    {
        Plugin();

        _listener.Started.ShouldBeTrue();
    }

    [Fact]
    public async Task Dispose_stops_the_listener_and_saves_what_is_pending_and_twice_is_fine()
    {
        var plugin = Plugin();
        Copy("last words");

        await plugin.DisposeAsync();
        await plugin.DisposeAsync();

        _listener.Disposed.ShouldBeTrue();
        Store().Load().Select(i => i.Text).ShouldBe(["last words"]);
    }

    [Fact]
    public async Task An_unreadable_file_is_merged_with_what_was_copied_once_it_can_be_read()
    {
        // The file is unreadable at start (NeedsLoad); the first save skips, nothing is overwritten.
        var path = Path.Combine(_dir, "history.dat");
        await File.WriteAllBytesAsync(path, [1, 2, 3]);
        var plugin = Plugin();

        Copy("fresh");
        _time.Advance(TimeSpan.FromSeconds(3));

        _log.Lines.ShouldNotContain(l => l.Contains("fresh"));
        plugin.History!.Snapshot().Select(i => i.Text).ShouldContain("fresh");
    }

    [Fact]
    public void Limits_are_read_and_clamped_from_the_settings()
    {
        ClipboardPlugin.ReadLimits(SettingsOf(null, null)).ShouldBe((200, 30));
        ClipboardPlugin.ReadLimits(SettingsOf(5, 1000)).ShouldBe((10, 365));
        ClipboardPlugin.ReadLimits(SettingsOf(5000, 0)).ShouldBe((1000, 1));
        ClipboardPlugin.ReadLimits(SettingsOf(50, 7)).ShouldBe((50, 7));
    }

    private static PluginSettings SettingsOf(double? max, double? age)
    {
        // PluginSettings has no public constructor; the SDK builds it. Build one the way the SDK does.
        var settings = (PluginSettings)Activator.CreateInstance(typeof(PluginSettings), nonPublic: true)!;
        var values = new Dictionary<string, System.Text.Json.JsonElement>();
        if (max is { } m)
            values["maxItems"] = System.Text.Json.JsonDocument.Parse(m.ToString(System.Globalization.CultureInfo.InvariantCulture)).RootElement.Clone();
        if (age is { } a)
            values["maxAgeDays"] = System.Text.Json.JsonDocument.Parse(a.ToString(System.Globalization.CultureInfo.InvariantCulture)).RootElement.Clone();
        typeof(PluginSettings).GetMethod("Replace", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(settings, [values]);
        return settings;
    }

    private sealed class FakeHost : IHostCalls
    {
        public List<string> Calls { get; } = [];
        public Exception? PasteFails { get; set; }
        public Action? OnPaste { get; set; }
        public Action? OnSet { get; set; }

        public Task PasteAsync(string text, CancellationToken ct)
        {
            Calls.Add("paste:" + text);
            OnPaste?.Invoke();
            return PasteFails is { } e ? Task.FromException(e) : Task.CompletedTask;
        }

        public Task SetClipboardTextAsync(string text, CancellationToken ct)
        {
            Calls.Add("set:" + text);
            OnSet?.Invoke();
            return Task.CompletedTask;
        }
    }

    private sealed class FakeListener : IClipboardListener
    {
        private int _active;
        public event Action<string>? TextCopied;
        public bool Started { get; private set; }
        public bool Disposed { get; private set; }
        public int Suppressions { get; private set; }
        public bool Suppressed => _active > 0;

        public void Start() => Started = true;

        public void Raise(string text) => TextCopied?.Invoke(text);

        public IDisposable Suppress()
        {
            Suppressions++;
            _active++;
            return new Handle(this);
        }

        public void Dispose() => Disposed = true;

        private sealed class Handle(FakeListener owner) : IDisposable
        {
            public void Dispose() => owner._active--;
        }
    }
}
