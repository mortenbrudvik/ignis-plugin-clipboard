using System.Globalization;
using System.Text.Json;
using Ignis.Plugins.Sdk;

namespace Ignis.Plugin.Clipboard;

/// <summary>How the last <see cref="HistoryStore.Load"/> ended.</summary>
public enum LoadStatus
{
    /// <summary>No load yet.</summary>
    None,
    Loaded,
    Missing,
    /// <summary>The file was not ours or damaged; it was kept under another name.</summary>
    SetAside,
    /// <summary>The file exists but could not be read (or set aside) now. It is kept and never overwritten until a read succeeds.</summary>
    NotReadNow,
}

/// <summary>
/// Keeps the history in <c>history.dat</c>, encrypted with DPAPI for the current Windows user.
/// <see cref="Load"/>, <see cref="Save"/> and <see cref="Delete"/> are serialized by one lock inside the store, so two
/// file operations never run at once; the plugin may call them from any thread. The lock does not cover the caller's
/// snapshot: a save may already hold the old list when a Clear runs. So Clear empties the memory, calls
/// <see cref="Delete"/> and still requests a save (an empty one), so a save that took the old snapshot is followed by one
/// that removes the file again.
/// </summary>
public sealed class HistoryStore(string dataDirectory, IPluginLogger logger, TimeSpan? retryDelay = null)
{
    private const string FileName = "history.dat";
    private const string TempName = "history.dat.tmp";
    private const int Version = 1;
    private const int ReadAttempts = 3;

    private readonly Lock _gate = new();
    private readonly TimeSpan _retryDelay = retryDelay ?? TimeSpan.FromMilliseconds(150);
    private bool _blocked;

    private string FilePath => Path.Combine(dataDirectory, FileName);

    public LoadStatus LastLoadStatus { get; private set; }

    /// <summary>
    /// True while the last <see cref="Load"/> could not read the existing file (or set it aside): the file holds history
    /// the caller has not received. Only a <see cref="Load"/> that succeeds (or finds no file), or <see cref="Delete"/>,
    /// ends this. <see cref="Save"/> throws meanwhile and writes nothing. The caller's save step is: if this is true,
    /// call <see cref="Load"/>; when that succeeded, merge the loaded items into the in-memory history and then save;
    /// when it did not, fail this save (throw), so the saver tries again later.
    /// </summary>
    public bool NeedsLoad { get { lock (_gate) return _blocked; } }

    /// <summary>
    /// The saved items; empty when there is no file, or when it cannot be read. A file that is not ours is set aside,
    /// never deleted. A file that cannot be read now (after a few tries) is left alone, <see cref="LastLoadStatus"/> is
    /// <see cref="LoadStatus.NotReadNow"/>, and <see cref="Save"/> refuses to replace it.
    /// </summary>
    public IReadOnlyList<ClipboardItem> Load()
    {
        lock (_gate)
            return LoadLocked();
    }

    /// <summary>
    /// Writes the items through a temporary file; an empty list removes the file. Throws <see cref="IOException"/> and
    /// writes nothing while <see cref="NeedsLoad"/> is true, so a history the caller never received is not overwritten.
    /// </summary>
    public void Save(IReadOnlyList<ClipboardItem> items)
    {
        lock (_gate)
        {
            // Only a Load whose items the caller received may lift the block; reading here would discard them.
            if (_blocked)
                throw new IOException("history.dat could not be read, so it is not replaced. Call Load first.");

            if (items.Count == 0)
            {
                DeleteMain();
                return;
            }

            Directory.CreateDirectory(dataDirectory);
            var temp = Path.Combine(dataDirectory, TempName);
            try
            {
                var json = JsonSerializer.SerializeToUtf8Bytes(new HistoryFile(Version, [.. items]), HistoryJsonContext.Default.HistoryFile);
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(DpapiInterop.Protect(json));
                    // On disk before the rename: a power cut must not leave the new name on unwritten data.
                    stream.Flush(flushToDisk: true);
                }

                File.Move(temp, FilePath, overwrite: true);
            }
            catch
            {
                try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                throw;
            }
        }
    }

    /// <summary>
    /// Removes every copy of the history in the folder: <c>history.dat</c>, a left-over <c>history.dat.tmp</c> and every
    /// <c>history.unreadable-*.dat</c>. Throws when a file cannot be removed (the caller reports it). It also lifts the
    /// block after an unreadable file: what could not be read is gone.
    /// </summary>
    public void Delete()
    {
        lock (_gate)
        {
            if (!Directory.Exists(dataDirectory))
            {
                _blocked = false;
                return;
            }

            DeleteMain();
            File.Delete(Path.Combine(dataDirectory, TempName));
            foreach (var file in Directory.GetFiles(dataDirectory, "history.unreadable-*.dat"))
                File.Delete(file);
        }
    }

    private void DeleteMain()
    {
        File.Delete(FilePath);
        _blocked = false;
    }

    private IReadOnlyList<ClipboardItem> LoadLocked()
    {
        byte[]? bytes = null;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (!File.Exists(FilePath))
                {
                    _blocked = false;
                    LastLoadStatus = LoadStatus.Missing;
                    return [];
                }

                bytes = File.ReadAllBytes(FilePath);
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt < ReadAttempts)
                {
                    Thread.Sleep(_retryDelay);
                    continue;
                }

                logger.Warn("The clipboard history could not be read now and is left as it is: " + ex.GetType().Name);
                return NotReadNow();
            }
        }

        try
        {
            var json = DpapiInterop.Unprotect(bytes);
            var file = JsonSerializer.Deserialize(json, HistoryJsonContext.Default.HistoryFile);
            if (file?.Items is null || file.Version != Version)
                throw new JsonException("Unknown layout.");
            _blocked = false;
            LastLoadStatus = LoadStatus.Loaded;
            return file.Items;
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or ArgumentException or NotSupportedException)
        {
            if (!SetAside())
                return NotReadNow();
            _blocked = false;
            LastLoadStatus = LoadStatus.SetAside;
            return [];
        }
    }

    private IReadOnlyList<ClipboardItem> NotReadNow()
    {
        _blocked = true;
        LastLoadStatus = LoadStatus.NotReadNow;
        return [];
    }

    private bool SetAside()
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var target = Path.Combine(dataDirectory, $"history.unreadable-{stamp}.dat");
        for (var n = 1; File.Exists(target); n++)
            target = Path.Combine(dataDirectory, $"history.unreadable-{stamp}-{n}.dat");

        try
        {
            File.Move(FilePath, target);
            logger.Warn($"The saved clipboard history could not be read; it was kept as {Path.GetFileName(target)} and the history starts empty.");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.Warn("The saved clipboard history could not be read and could not be set aside, so it is left as it is: " + ex.GetType().Name);
            return false;
        }
    }
}
