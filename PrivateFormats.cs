namespace Ignis.Plugin.Clipboard;

/// <summary>What password managers and other programs put on the clipboard to say "do not keep this".</summary>
public static class PrivateFormats
{
    public const string CanIncludeInClipboardHistory = "CanIncludeInClipboardHistory";

    private static readonly string[] Markers =
    [
        "ExcludeClipboardContentFromMonitorProcessing",
        "Clipboard Viewer Ignore",
    ];

    /// <summary>
    /// True when one of the marker formats is present, or <c>CanIncludeInClipboardHistory</c> is present with the value
    /// 0. <paramref name="canIncludeInClipboardHistory"/> is that format's DWORD, or null when it is absent or unreadable.
    /// </summary>
    public static bool ShouldSkip(IReadOnlyCollection<string> formatNames, uint? canIncludeInClipboardHistory)
    {
        if (canIncludeInClipboardHistory == 0)
            return true;

        foreach (var name in formatNames)
            foreach (var marker in Markers)
                if (string.Equals(name, marker, StringComparison.OrdinalIgnoreCase))
                    return true;

        return false;
    }
}
