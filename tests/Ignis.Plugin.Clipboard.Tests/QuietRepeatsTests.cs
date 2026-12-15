using Microsoft.Extensions.Time.Testing;
using Shouldly;
using Ignis.Plugins.Sdk;

namespace Ignis.Plugin.Clipboard.Tests;

public sealed class QuietRepeatsTests
{
    private sealed class Capture : IPluginLogger
    {
        public List<(string Message, Exception? Exception)> Warnings { get; } = [];
        public void Debug(string message) { }
        public void Info(string message) => Warnings.Add(("INFO " + message, null));
        public void Warn(string message, Exception? exception = null) => Warnings.Add((message, exception));
        public void Error(string message, Exception? exception = null) => Warnings.Add(("ERROR " + message, exception));
    }

    [Fact]
    public void The_first_save_failure_is_logged_with_its_exception_and_a_repeat_is_not()
    {
        var log = new Capture();
        var time = new FakeTimeProvider();
        var failures = new SaveFailureLog(log, time);
        var first = new IOException("disk full");

        failures.Failed(first);
        for (var i = 0; i < 100; i++)
        {
            time.Advance(TimeSpan.FromSeconds(30)); // 100 attempts in under an hour
            failures.Failed(new IOException("disk full"));
        }

        log.Warnings.Count.ShouldBe(1);
        log.Warnings[0].Exception.ShouldBeSameAs(first);
    }

    [Fact]
    public void A_failure_that_goes_on_is_reminded_of_once_an_hour_with_the_number_of_attempts()
    {
        var log = new Capture();
        var time = new FakeTimeProvider();
        var failures = new SaveFailureLog(log, time);

        failures.Failed(new IOException("x"));
        for (var i = 0; i < 4; i++)
            failures.Failed(new IOException("x")); // 5 attempts so far
        time.Advance(TimeSpan.FromMinutes(61));
        failures.Failed(new IOException("x")); // the 6th

        log.Warnings.Count.ShouldBe(2);
        log.Warnings[1].Message.ShouldContain("6");
        log.Warnings[1].Message.ShouldContain("IOException");

        failures.Failed(new IOException("x"));
        log.Warnings.Count.ShouldBe(2, "the next reminder is an hour after the last");
    }

    [Fact]
    public void A_save_that_works_again_is_logged_once_and_only_after_a_failure()
    {
        var log = new Capture();
        var failures = new SaveFailureLog(log, new FakeTimeProvider());

        failures.Succeeded();
        log.Warnings.ShouldBeEmpty();

        failures.Failed(new IOException("x"));
        failures.Failed(new IOException("x"));
        failures.Succeeded();
        failures.Succeeded();

        log.Warnings.Count.ShouldBe(2);
        log.Warnings[1].Message.ShouldStartWith("INFO");
        log.Warnings[1].Message.ShouldContain("2");
    }

    [Fact]
    public void A_different_kind_of_failure_is_logged_at_once_and_a_new_run_logs_in_full_again()
    {
        var log = new Capture();
        var failures = new SaveFailureLog(log, new FakeTimeProvider());

        failures.Failed(new IOException("x"));
        failures.Failed(new UnauthorizedAccessException("y"));
        failures.Failed(new UnauthorizedAccessException("y"));
        log.Warnings.Count.ShouldBe(2);

        failures.Succeeded();
        failures.Failed(new UnauthorizedAccessException("y"));
        log.Warnings.Count.ShouldBe(4, "recovery line, then a fresh first failure");
        log.Warnings[3].Exception.ShouldNotBeNull();
    }

    [Fact]
    public void A_warning_that_repeats_is_passed_on_once_an_hour_with_its_count()
    {
        var log = new Capture();
        var time = new FakeTimeProvider();
        var quiet = new QuietRepeatsLogger(log, time);

        quiet.Warn("could not be read");
        quiet.Warn("could not be read");
        quiet.Warn("something else");
        quiet.Warn("could not be read");
        log.Warnings.Select(w => w.Message).ShouldBe(["could not be read", "something else"]);

        time.Advance(TimeSpan.FromMinutes(61));
        quiet.Warn("could not be read");
        log.Warnings.Count.ShouldBe(3);
        log.Warnings[2].Message.ShouldContain("could not be read");
        log.Warnings[2].Message.ShouldContain("4");
    }
}
