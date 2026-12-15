using Ignis.Plugin.Clipboard;
using Shouldly;

namespace Ignis.Plugin.Clipboard.Tests;

public class ClipboardHistoryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Adding_the_same_text_twice_keeps_one_item_at_the_top_with_the_newer_time()
    {
        var history = new ClipboardHistory(200, 30);
        history.Add("same", Now.AddMinutes(-2));
        history.Add("other", Now.AddMinutes(-1));
        history.Add("same", Now);

        var items = history.Snapshot();
        items.Count.ShouldBe(2);
        items[0].Text.ShouldBe("same");
        items[0].CopiedAt.ShouldBe(Now);
        items[1].Text.ShouldBe("other");
    }

    [Fact]
    public void The_item_cap_keeps_the_newest()
    {
        var history = new ClipboardHistory(10, 30);
        for (var i = 0; i < 11; i++)
            history.Add("item " + i, Now.AddMinutes(i));

        var items = history.Search("", Now.AddMinutes(11));
        items.Count.ShouldBe(10);
        items[0].Text.ShouldBe("item 10");
        items.ShouldNotContain(i => i.Text == "item 0");
    }

    [Fact]
    public void An_item_older_than_the_age_limit_is_gone_from_search_and_snapshot()
    {
        var history = new ClipboardHistory(200, 30);
        history.Add("old", Now.AddDays(-31));
        history.Add("new", Now.AddDays(-29));

        history.Search("", Now).Select(i => i.Text).ShouldBe(["new"]);
        history.Snapshot().Select(i => i.Text).ShouldBe(["new"]);
    }

    [Fact]
    public void Search_needs_every_word_in_any_case_newest_first()
    {
        var history = new ClipboardHistory(200, 30);
        history.Add("Foo and BAR", Now.AddMinutes(-3));
        history.Add("only foo", Now.AddMinutes(-2));
        history.Add("bar then FOO", Now.AddMinutes(-1));

        history.Search("foo bar", Now).Select(i => i.Text).ShouldBe(["bar then FOO", "Foo and BAR"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void An_empty_or_white_space_query_returns_every_item(string query)
    {
        var history = new ClipboardHistory(200, 30);
        history.Add("a", Now.AddMinutes(-1));
        history.Add("b", Now);

        history.Search(query, Now).Select(i => i.Text).ShouldBe(["b", "a"]);
    }

    [Fact]
    public void Text_that_is_not_kept_returns_false_and_changes_nothing()
    {
        var history = new ClipboardHistory(200, 30);
        var raised = 0;
        history.Changed += () => raised++;

        history.Add("", Now).ShouldBeFalse();
        history.Add("   ", Now).ShouldBeFalse();
        history.Add(new string('x', 100_001), Now).ShouldBeFalse();

        history.Snapshot().ShouldBeEmpty();
        raised.ShouldBe(0);
    }

    [Fact]
    public void Text_of_exactly_the_maximum_length_is_kept()
    {
        var history = new ClipboardHistory(200, 30);

        history.Add(new string('x', 100_000), Now).ShouldBeTrue();

        history.Snapshot().Count.ShouldBe(1);
    }

    [Fact]
    public void Lowering_the_limits_prunes_at_once_and_raises_Changed_once()
    {
        var history = new ClipboardHistory(200, 30);
        for (var i = 0; i < 15; i++)
            history.Add("item " + i, Now.AddMinutes(i));
        var raised = 0;
        history.Changed += () => raised++;

        history.SetLimits(10, 30, Now.AddMinutes(15));

        history.Snapshot().Count.ShouldBe(10);
        raised.ShouldBe(1);
    }

    [Fact]
    public void Removing_an_unknown_id_returns_false_and_raises_nothing()
    {
        var history = new ClipboardHistory(200, 30);
        history.Add("a", Now);
        var raised = 0;
        history.Changed += () => raised++;

        history.Remove("0000000000000000").ShouldBeFalse();

        raised.ShouldBe(0);
        history.Snapshot().Count.ShouldBe(1);
    }

    [Fact]
    public void Remove_and_Find_work_by_id_and_Clear_empties_the_list()
    {
        var history = new ClipboardHistory(200, 30);
        history.Add("a", Now.AddMinutes(-1));
        history.Add("b", Now);
        var a = history.Snapshot().Single(i => i.Text == "a");

        history.Find(a.Id)!.Text.ShouldBe("a");
        history.Remove(a.Id).ShouldBeTrue();
        history.Find(a.Id).ShouldBeNull();

        var raised = 0;
        history.Changed += () => raised++;
        history.Clear();
        history.Snapshot().ShouldBeEmpty();
        raised.ShouldBe(1);
        history.Clear();
        raised.ShouldBe(1);
    }

    [Fact]
    public void Load_replaces_then_prunes()
    {
        var history = new ClipboardHistory(2, 30);
        history.Add("gone", Now);

        history.Load(
        [
            new ClipboardItem("1", "one", Now.AddMinutes(-3)),
            new ClipboardItem("2", "two", Now.AddMinutes(-2)),
            new ClipboardItem("3", "three", Now.AddMinutes(-1)),
            new ClipboardItem("4", "ancient", Now.AddDays(-40)),
        ], Now);

        history.Snapshot().Select(i => i.Text).ShouldBe(["three", "two"]);
    }

    [Fact]
    public void Merge_keeps_what_is_in_memory_and_adds_the_given_items_one_per_text()
    {
        var history = new ClipboardHistory(10, 30);
        history.Add("copied meanwhile", Now);
        history.Add("both", Now.AddMinutes(-1));
        var changes = 0;
        history.Changed += () => changes++;

        history.Merge(
        [
            new ClipboardItem(ClipboardHistory.IdOf("from the file"), "from the file", Now.AddMinutes(-5)),
            new ClipboardItem(ClipboardHistory.IdOf("both"), "both", Now.AddMinutes(-9)),
        ], Now);

        history.Snapshot().Select(i => i.Text).ShouldBe(["copied meanwhile", "both", "from the file"]);
        history.Snapshot().Single(i => i.Text == "both").CopiedAt.ShouldBe(Now.AddMinutes(-1));
        changes.ShouldBe(1);
    }

    [Fact]
    public void The_id_is_stable_for_the_same_text_and_differs_for_different_text()
    {
        var a = new ClipboardHistory(200, 30);
        var b = new ClipboardHistory(200, 30);
        a.Add("hello", Now);
        b.Add("hello", Now.AddMinutes(1));
        b.Add("world", Now.AddMinutes(2));

        var idA = a.Snapshot()[0].Id;
        idA.ShouldBe(b.Snapshot().Single(i => i.Text == "hello").Id);
        idA.ShouldNotBe(b.Snapshot().Single(i => i.Text == "world").Id);
        idA.Length.ShouldBe(16);
        idA.ShouldBe(idA.ToLowerInvariant());
    }

    [Fact]
    public void A_handler_that_calls_back_in_does_not_deadlock()
    {
        var history = new ClipboardHistory(200, 30);
        var count = -1;
        history.Changed += () => count = history.Snapshot().Count;

        history.Add("a", Now);

        count.ShouldBe(1);
    }
}
