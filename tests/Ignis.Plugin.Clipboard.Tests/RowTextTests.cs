using Shouldly;

namespace Ignis.Plugin.Clipboard.Tests;

public sealed class RowTextTests
{
    private static readonly DateTimeOffset Now = new(
        new DateTime(2026, 12, 15, 14, 30, 0), TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 15, 14, 30, 0)));

    private static ClipboardItem Item(string text, DateTimeOffset at) => new("id", text, at);

    [Fact]
    public void Title_is_the_first_non_empty_line_trimmed() =>
        RowText.Title("\r\n  \n   hello world  \nsecond").ShouldBe("hello world");

    [Fact]
    public void Title_is_cut_to_80_characters_with_an_ellipsis()
    {
        RowText.Title(new string('a', 80)).ShouldBe(new string('a', 80));
        RowText.Title(new string('a', 81)).ShouldBe(new string('a', 80) + "…");
    }

    [Fact]
    public void Under_a_minute_is_just_now() =>
        RowText.Subtitle(Item("x", Now.AddSeconds(-59)), Now).ShouldBe("just now");

    [Fact]
    public void Under_an_hour_counts_minutes() =>
        RowText.Subtitle(Item("x", Now.AddMinutes(-5)), Now).ShouldBe("5 minutes ago");

    [Fact]
    public void Today_shows_the_time() =>
        RowText.Subtitle(Item("x", Now.AddHours(-3)), Now).ShouldBe("11:30");

    [Fact]
    public void Yesterday_shows_yesterday_and_the_time() =>
        RowText.Subtitle(Item("x", Now.AddDays(-1).AddHours(-2)), Now).ShouldBe("yesterday 12:30");

    [Fact]
    public void Older_shows_the_date_and_the_time() =>
        RowText.Subtitle(Item("x", Now.AddDays(-5)), Now).ShouldBe("10 Dec 14:30");

    [Fact]
    public void Several_lines_are_counted() =>
        RowText.Subtitle(Item("a\nb\nc", Now.AddSeconds(-5)), Now).ShouldBe("just now · 3 lines");

    [Fact]
    public void A_long_single_line_is_counted_in_characters() =>
        RowText.Subtitle(Item(new string('a', 81), Now.AddSeconds(-5)), Now).ShouldBe("just now · 81 characters");

    [Fact]
    public void A_short_single_line_has_no_count() =>
        RowText.Subtitle(Item(new string('a', 80), Now.AddSeconds(-5)), Now).ShouldBe("just now");
}
