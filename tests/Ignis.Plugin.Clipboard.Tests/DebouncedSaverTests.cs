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

    [Fact]
    public async Task Saves_never_overlap_and_a_request_during_a_save_is_saved_after_it()
    {
        var time = new FakeTimeProvider();
        var gate = new ManualResetEventSlim();
        var entered = new ManualResetEventSlim();
        var running = 0;
        var maxRunning = 0;
        var saves = 0;
        var saver = new DebouncedSaver(() =>
        {
            var now = Interlocked.Increment(ref running);
            maxRunning = Math.Max(maxRunning, now);
            Interlocked.Increment(ref saves);
            entered.Set();
            gate.Wait();
            Interlocked.Decrement(ref running);
        }, Interval, time);

        saver.Request();
        var first = Task.Run(() => time.Advance(Interval));
        entered.Wait(TimeSpan.FromSeconds(5)).ShouldBeTrue();

        saver.Request();
        time.Advance(Interval);
        maxRunning.ShouldBe(1);
        saves.ShouldBe(1);

        gate.Set();
        await first;
        time.Advance(Interval);
        saves.ShouldBe(2);
        maxRunning.ShouldBe(1);
    }

    [Fact]
    public async Task Dispose_waits_for_a_running_save_and_then_saves_the_folded_request()
    {
        var time = new FakeTimeProvider();
        var gate = new ManualResetEventSlim();
        var entered = new ManualResetEventSlim();
        var running = 0;
        var maxRunning = 0;
        var saves = 0;
        var saver = new DebouncedSaver(() =>
        {
            maxRunning = Math.Max(maxRunning, Interlocked.Increment(ref running));
            Interlocked.Increment(ref saves);
            entered.Set();
            gate.Wait();
            Interlocked.Decrement(ref running);
        }, Interval, time);

        saver.Request();
        var first = Task.Run(() => time.Advance(Interval));
        entered.Wait(TimeSpan.FromSeconds(5)).ShouldBeTrue();
        saver.Request();

        var dispose = Task.Run(async () => await saver.DisposeAsync());
        await Task.Delay(100);
        dispose.IsCompleted.ShouldBeFalse();

        gate.Set();
        await first;
        await dispose;
        saves.ShouldBe(2);
        maxRunning.ShouldBe(1);
    }
}
