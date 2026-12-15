using Shouldly;

namespace Ignis.Plugin.Clipboard.Tests;

public sealed class PrivateFormatsTests
{
    [Theory]
    [InlineData("ExcludeClipboardContentFromMonitorProcessing")]
    [InlineData("Clipboard Viewer Ignore")]
    public void A_marker_format_is_skipped(string marker) =>
        PrivateFormats.ShouldSkip(["Text", marker, "OEM Text"], null).ShouldBeTrue();

    [Fact]
    public void Can_include_in_clipboard_history_zero_is_skipped() =>
        PrivateFormats.ShouldSkip(["CanIncludeInClipboardHistory"], 0).ShouldBeTrue();

    [Fact]
    public void Can_include_in_clipboard_history_one_is_kept() =>
        PrivateFormats.ShouldSkip(["CanIncludeInClipboardHistory"], 1).ShouldBeFalse();

    [Fact]
    public void Ordinary_formats_are_kept() =>
        PrivateFormats.ShouldSkip(["HTML Format", "Rich Text Format"], null).ShouldBeFalse();

    [Fact]
    public void No_formats_are_kept() =>
        PrivateFormats.ShouldSkip([], null).ShouldBeFalse();

    [Fact]
    public void Format_names_are_compared_ignoring_case() =>
        PrivateFormats.ShouldSkip(["clipboard viewer ignore"], null).ShouldBeTrue();

    [Fact]
    public void A_differently_cased_can_include_name_has_its_zero_read_and_skipped() =>
        PrivateFormats.ShouldSkip(["canincludeinclipboardhistory"], name => name == "canincludeinclipboardhistory" ? 0u : null, enumerationFailed: false).ShouldBeTrue();

    [Fact]
    public void A_differently_cased_can_include_name_with_one_is_kept() =>
        PrivateFormats.ShouldSkip(["CANINCLUDEINCLIPBOARDHISTORY"], _ => 1u, enumerationFailed: false).ShouldBeFalse();

    [Fact]
    public void The_dword_is_read_only_when_the_format_is_present()
    {
        var reads = 0;
        PrivateFormats.ShouldSkip(["HTML Format"], _ => { reads++; return 0u; }, enumerationFailed: false).ShouldBeFalse();
        reads.ShouldBe(0);
    }

    [Fact]
    public void A_failed_enumeration_is_skipped_even_without_a_marker() =>
        PrivateFormats.ShouldSkip(["HTML Format"], _ => null, enumerationFailed: true).ShouldBeTrue();

    [Fact]
    public void An_unreadable_can_include_value_is_skipped() =>
        PrivateFormats.ShouldSkip(["Text", "CanIncludeInClipboardHistory"], _ => null, enumerationFailed: false).ShouldBeTrue();

    [Fact]
    public void A_marker_is_still_skipped_when_enumeration_worked() =>
        PrivateFormats.ShouldSkip(["Clipboard Viewer Ignore"], _ => null, enumerationFailed: false).ShouldBeTrue();
}
