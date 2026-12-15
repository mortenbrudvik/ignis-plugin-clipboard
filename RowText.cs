using System.Globalization;

namespace Ignis.Plugin.Clipboard;

/// <summary>The texts of a result row.</summary>
public static class RowText
{
    private const int TitleLength = 80;

    /// <summary>The first line that is not empty, trimmed, cut to 80 characters with an ellipsis.</summary>
    public static string Title(string text)
    {
        var line = "";
        foreach (var candidate in text.Split('\n'))
        {
            var trimmed = candidate.Trim();
            if (trimmed.Length > 0)
            {
                line = trimmed;
                break;
            }
        }

        return line.Length <= TitleLength ? line : line[..TitleLength] + "…";
    }

    /// <summary>When it was copied, then how long it is when it has several lines or is long.</summary>
    public static string Subtitle(ClipboardItem item, DateTimeOffset now)
    {
        var culture = CultureInfo.InvariantCulture;
        var age = now - item.CopiedAt;
        var copied = item.CopiedAt.ToLocalTime();
        var today = now.ToLocalTime().Date;

        string when;
        if (age < TimeSpan.FromMinutes(1))
            when = "just now";
        else if (age < TimeSpan.FromHours(1))
            when = ((int)age.TotalMinutes).ToString(culture) + (age < TimeSpan.FromMinutes(2) ? " minute ago" : " minutes ago");
        else if (copied.Date == today)
            when = copied.ToString("HH:mm", culture);
        else if (copied.Date == today.AddDays(-1))
            when = "yesterday " + copied.ToString("HH:mm", culture);
        else
            when = copied.ToString("d MMM HH:mm", culture);

        var lines = item.Text.Split('\n').Length;
        if (lines > 1)
            return when + " · " + lines.ToString(culture) + " lines";
        if (item.Text.Length > TitleLength)
            return when + " · " + item.Text.Length.ToString(culture) + " characters";
        return when;
    }
}
