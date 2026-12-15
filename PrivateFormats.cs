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
    /// The decision from what was gathered: skipped when the enumeration failed (formats may have been missed), when a
    /// <c>CanIncludeInClipboardHistory</c> format is present but its value cannot be read, or when the names say so.
    /// <paramref name="readCanInclude"/> is called, with the name as this clipboard spelled it, only when that format is
    /// present (names are case-insensitive); it returns null when the value cannot be read.
    /// </summary>
    public static bool ShouldSkip(IReadOnlyCollection<string> formatNames, Func<string, uint?> readCanInclude, bool enumerationFailed)
    {
        if (enumerationFailed)
            return true;

        uint? canInclude = null;
        foreach (var name in formatNames)
            if (string.Equals(name, CanIncludeInClipboardHistory, StringComparison.OrdinalIgnoreCase))
            {
                canInclude = readCanInclude(name);
                if (canInclude is null)
                    return true; // present but unreadable: when in doubt, the copy is not kept
                break;
            }

        return ShouldSkip(formatNames, canInclude);
    }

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
