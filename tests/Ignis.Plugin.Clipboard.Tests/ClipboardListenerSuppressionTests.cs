using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace Ignis.Plugin.Clipboard.Tests;

public sealed class ClipboardListenerSuppressionTests
{
    private static readonly TimeSpan Tail = TimeSpan.FromSeconds(1);

    [Fact]
    public void Nothing_is_suppressed_at_first() =>
        new SuppressionGate(new FakeTimeProvider()).IsSuppressed.ShouldBeFalse();

    [Fact]
    public void A_change_while_a_handle_is_open_is_suppressed()
    {
        var time = new FakeTimeProvider();
        var gate = new SuppressionGate(time);
        using var handle = gate.Suppress();

        time.Advance(TimeSpan.FromMinutes(5));

        gate.IsSuppressed.ShouldBeTrue();
    }

    [Fact]
    public void A_change_within_one_second_after_the_handle_is_disposed_is_suppressed()
    {
        var time = new FakeTimeProvider();
        var gate = new SuppressionGate(time);
        gate.Suppress().Dispose();

        time.Advance(Tail - TimeSpan.FromMilliseconds(1));

        gate.IsSuppressed.ShouldBeTrue();
    }

    [Fact]
    public void A_change_one_second_after_the_handle_is_disposed_is_not_suppressed()
    {
        var time = new FakeTimeProvider();
        var gate = new SuppressionGate(time);
        gate.Suppress().Dispose();

        time.Advance(Tail);

        gate.IsSuppressed.ShouldBeFalse();
    }

    [Fact]
    public void Two_overlapping_suppressions_hold_until_both_are_disposed_plus_one_second()
    {
        var time = new FakeTimeProvider();
        var gate = new SuppressionGate(time);
        var first = gate.Suppress();
        var second = gate.Suppress();

        first.Dispose();
        time.Advance(TimeSpan.FromSeconds(10));
        gate.IsSuppressed.ShouldBeTrue();

        second.Dispose();
        time.Advance(Tail - TimeSpan.FromMilliseconds(1));
        gate.IsSuppressed.ShouldBeTrue();

        time.Advance(TimeSpan.FromMilliseconds(1));
        gate.IsSuppressed.ShouldBeFalse();
    }

    [Fact]
    public void Disposing_a_handle_twice_releases_it_once()
    {
        var time = new FakeTimeProvider();
        var gate = new SuppressionGate(time);
        var first = gate.Suppress();
        using var second = gate.Suppress();

        first.Dispose();
        first.Dispose();
        time.Advance(TimeSpan.FromSeconds(10));

        gate.IsSuppressed.ShouldBeTrue();
    }
}
