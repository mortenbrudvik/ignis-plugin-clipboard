using Shouldly;
using Microsoft.Extensions.Time.Testing;

namespace Ignis.Plugin.Clipboard.Tests;

public sealed class DebouncedSaverTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    [Fact]
    public void Three_requests_in_the_wait_make_one_save()
    {
        var time = new FakeTimeProvider();
        var saves = 0;
        var saver = new DebouncedSaver(() => saves++, Interval, time);

        saver.Request();
        time.Advance(TimeSpan.FromMilliseconds(500));
        saver.Request();
        saver.Request();
        time.Advance(TimeSpan.FromMilliseconds(1400));
        saves.ShouldBe(0);
        time.Advance(TimeSpan.FromMilliseconds(200));
        saves.ShouldBe(1);
        time.Advance(TimeSpan.FromSeconds(10));
        saves.ShouldBe(1);
    }

    [Fact]
    public void A_request_after_a_save_makes_a_second_save()
    {
        var time = new FakeTimeProvider();
        var saves = 0;
        var saver = new DebouncedSaver(() => saves++, Interval, time);

        saver.Request();
        time.Advance(Interval);
        saves.ShouldBe(1);
        saver.Request();
        time.Advance(Interval);
        saves.ShouldBe(2);
    }

    [Fact]
    public async Task Dispose_with_a_pending_request_saves_at_once()
    {
        var time = new FakeTimeProvider();
        var saves = 0;
        var saver = new DebouncedSaver(() => saves++, Interval, time);

        saver.Request();
        await saver.DisposeAsync();
        saves.ShouldBe(1);
        time.Advance(TimeSpan.FromSeconds(10));
        saves.ShouldBe(1);
    }

    [Fact]
    public async Task Dispose_without_a_request_does_not_save()
    {
        var saves = 0;
        var saver = new DebouncedSaver(() => saves++, Interval, new FakeTimeProvider());
        await saver.DisposeAsync();
        saves.ShouldBe(0);
    }

    [Fact]
    public void A_failing_save_is_reported_and_does_not_escape()
    {
        var time = new FakeTimeProvider();
        var errors = new List<Exception>();
        var saver = new DebouncedSaver(() => throw new IOException("disk"), Interval, time, errors.Add);

        saver.Request();
        Should.NotThrow(() => time.Advance(Interval));
        errors.Count.ShouldBe(1);

        saver.Request();
        time.Advance(Interval);
        errors.Count.ShouldBe(2);
    }
}
