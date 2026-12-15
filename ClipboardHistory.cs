using System.Security.Cryptography;
using System.Text;

namespace Ignis.Plugin.Clipboard;

/// <summary>
/// The text the user copied, newest first. Thread-safe (one lock). Keeps at most
/// <c>maxItems</c> items no older than <c>maxAgeDays</c>; text in it is never put in an exception.
/// </summary>
public sealed class ClipboardHistory
{
    /// <summary>The longest text that is kept, in characters.</summary>
    public const int MaxTextLength = 100_000;

    private readonly object _gate = new();
    private List<ClipboardItem> _items = []; // newest first
    private int _maxItems;
    private int _maxAgeDays;

    public ClipboardHistory(int maxItems, int maxAgeDays)
    {
        _maxItems = maxItems;
        _maxAgeDays = maxAgeDays;
    }

    /// <summary>Raised, outside the lock, after a call that changed the list.</summary>
    public event Action? Changed;

    /// <summary>The id of a text: the first 16 characters of the lowercase hex SHA-256 of its UTF-16 bytes.</summary>
    public static string IdOf(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.Unicode.GetBytes(text)))[..16];

    public bool Add(string text, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxTextLength)
            return false;

        var id = IdOf(text);
        lock (_gate)
        {
            _items.RemoveAll(i => i.Id == id);
            _items.Add(new ClipboardItem(id, text, now));
            Normalize(now);
        }

        RaiseChanged();
        return true;
    }

    public bool Remove(string id)
    {
        bool removed;
        lock (_gate)
            removed = _items.RemoveAll(i => i.Id == id) > 0;

        if (removed)
            RaiseChanged();
        return removed;
    }

    public void Clear()
    {
        bool had;
        lock (_gate)
        {
            had = _items.Count > 0;
            _items.Clear();
        }

        if (had)
            RaiseChanged();
    }

    /// <summary>The items holding every word of the query, newest first; an empty query matches all.</summary>
    public IReadOnlyList<ClipboardItem> Search(string query, DateTimeOffset now)
    {
        var words = (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        List<ClipboardItem> found;
        bool pruned;
        lock (_gate)
        {
            pruned = Normalize(now);
            found = _items
                .Where(i => words.All(w => i.Text.Contains(w, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        if (pruned)
            RaiseChanged();
        return found;
    }

    public ClipboardItem? Find(string id)
    {
        lock (_gate)
            return _items.FirstOrDefault(i => i.Id == id);
    }

    public void SetLimits(int maxItems, int maxAgeDays, DateTimeOffset now)
    {
        bool pruned;
        lock (_gate)
        {
            _maxItems = maxItems;
            _maxAgeDays = maxAgeDays;
            pruned = Normalize(now);
        }

        if (pruned)
            RaiseChanged();
    }

    public IReadOnlyList<ClipboardItem> Snapshot()
    {
        lock (_gate)
            return _items.ToList();
    }

    /// <summary>Replaces the list with the given items (newest first, one per text), then prunes.</summary>
    public void Load(IEnumerable<ClipboardItem> items, DateTimeOffset now)
    {
        lock (_gate)
        {
            _items = items.ToList();
            Normalize(now);
        }

        RaiseChanged();
    }

    /// <summary>
    /// Adds the given items to what the list holds now (one per text: the newer copy of a text wins), then prunes. Done
    /// under the list's lock, so a copy added while the file was being read is kept.
    /// </summary>
    public void Merge(IEnumerable<ClipboardItem> items, DateTimeOffset now)
    {
        lock (_gate)
        {
            _items = _items.Concat(items).ToList();
            Normalize(now);
        }

        RaiseChanged();
    }

    /// <summary>Sorts newest first, drops what is too old or over the cap. True when something was dropped. Call under the lock.</summary>
    private bool Normalize(DateTimeOffset now)
    {
        var before = _items.Count;
        var cutoff = now - TimeSpan.FromDays(_maxAgeDays);
        _items = _items
            .Where(i => i.CopiedAt >= cutoff)
            .GroupBy(i => i.Id)
            .Select(g => g.OrderByDescending(i => i.CopiedAt).First())
            .OrderByDescending(i => i.CopiedAt)
            .Take(Math.Max(_maxItems, 0))
            .ToList();
        return _items.Count != before;
    }

    private void RaiseChanged() => Changed?.Invoke();
}
