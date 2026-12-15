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
}
