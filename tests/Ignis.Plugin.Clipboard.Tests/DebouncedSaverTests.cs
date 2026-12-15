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
    public void A_failed_save_is_tried_again_after_a_longer_wait()
    {
        var time = new FakeTimeProvider();
        var attempts = 0;
        var saver = new DebouncedSaver(() => { if (++attempts == 1) throw new IOException("locked"); }, Interval, time);

        saver.Request();
        time.Advance(Interval);
        attempts.ShouldBe(1);
        time.Advance(TimeSpan.FromSeconds(3.9));
        attempts.ShouldBe(1, "the retry waits twice the interval");
        time.Advance(TimeSpan.FromSeconds(0.1));
        attempts.ShouldBe(2);
        time.Advance(TimeSpan.FromMinutes(5));
        attempts.ShouldBe(2, "a save that worked is not repeated");
    }

    [Fact]
    public void Repeated_failures_wait_longer_each_time_up_to_a_minute()
    {
        var time = new FakeTimeProvider();
        var start = time.GetUtcNow();
        var at = new List<double>();
        var saver = new DebouncedSaver(() => { at.Add((time.GetUtcNow() - start).TotalSeconds); throw new IOException("locked"); }, Interval, time);

        saver.Request();
        for (var i = 0; i < 400; i++)
            time.Advance(TimeSpan.FromSeconds(1));

        at.Take(7).ShouldBe([2, 6, 14, 30, 62, 122, 182]);
    }

    [Fact]
    public void After_a_retry_that_worked_the_next_request_waits_the_usual_interval()
    {
        var time = new FakeTimeProvider();
        var attempts = 0;
        var saver = new DebouncedSaver(() => { if (++attempts == 1) throw new IOException("locked"); }, Interval, time);

        saver.Request();
        time.Advance(Interval);
        time.Advance(Interval + Interval);
        attempts.ShouldBe(2);
        saver.Request();
        time.Advance(Interval);
        attempts.ShouldBe(3);
    }

    [Fact]
    public void An_interval_of_zero_or_less_is_refused()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new DebouncedSaver(() => { }, TimeSpan.Zero, new FakeTimeProvider()));
        Should.Throw<ArgumentOutOfRangeException>(() => new DebouncedSaver(() => { }, TimeSpan.FromSeconds(-1), new FakeTimeProvider()));
    }

    [Fact]
    public void A_request_during_a_failing_save_waits_for_the_retry_and_is_saved_with_it()
    {
        var time = new FakeTimeProvider();
        var attempts = 0;
        DebouncedSaver? saver = null;
        saver = new DebouncedSaver(() =>
        {
            if (++attempts == 1)
            {
                saver!.Request(); // a copy made while the save runs
                throw new IOException("locked");
            }
        }, Interval, time);

        saver.Request();
        time.Advance(Interval);
        attempts.ShouldBe(1);
        time.Advance(Interval);
        attempts.ShouldBe(1, "the retry delay, not the usual interval, decides the next try");
        time.Advance(Interval);
        attempts.ShouldBe(2);
        time.Advance(TimeSpan.FromMinutes(5));
        attempts.ShouldBe(2, "the request made during the failed save was saved by the retry");
    }

    [Fact]
    public async Task A_save_that_fails_while_dispose_waits_is_tried_once_more_by_dispose()
    {
        var time = new FakeTimeProvider();
        var release = new ManualResetEventSlim();
        var entered = new ManualResetEventSlim();
        var attempts = 0;
        var saver = new DebouncedSaver(() =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                entered.Set();
                release.Wait(TimeSpan.FromSeconds(10));
                throw new IOException("locked");
            }
        }, Interval, time);

        saver.Request();
        var firing = Task.Run(() => time.Advance(Interval));
        entered.Wait(TimeSpan.FromSeconds(10)).ShouldBeTrue();
        var disposing = Task.Run(async () => await saver.DisposeAsync());
        await Task.Delay(100);
        release.Set();
        await Task.WhenAll(firing, disposing).WaitAsync(TimeSpan.FromSeconds(10));

        attempts.ShouldBe(2, "what failed to be saved is saved by dispose's final save");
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

        // No new request is needed: the failed save is tried again by itself, after twice the interval.
        Should.NotThrow(() => time.Advance(Interval + Interval));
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
