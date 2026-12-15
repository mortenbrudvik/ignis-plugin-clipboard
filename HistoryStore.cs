using System.Globalization;
using System.Text.Json;
using Ignis.Plugins.Sdk;

namespace Ignis.Plugin.Clipboard;

/// <summary>Keeps the history in <c>history.dat</c>, encrypted with DPAPI for the current Windows user.</summary>
public sealed class HistoryStore(string dataDirectory, IPluginLogger logger)
{
    private const string FileName = "history.dat";
    private const string TempName = "history.dat.tmp";
    private const int Version = 1;

    private string FilePath => Path.Combine(dataDirectory, FileName);

    /// <summary>The saved items; empty when there is no file, or when it cannot be read (it is then set aside, never deleted).</summary>
    public IReadOnlyList<ClipboardItem> Load()
    {
        byte[] bytes;
        try
        {
            if (!File.Exists(FilePath))
                return [];
            bytes = File.ReadAllBytes(FilePath);
        }
        catch (IOException ex)
        {
            logger.Warn("The clipboard history could not be read: " + ex.GetType().Name);
            return [];
        }

        try
        {
            var json = DpapiInterop.Unprotect(bytes);
            var file = JsonSerializer.Deserialize(json, HistoryJsonContext.Default.HistoryFile);
            if (file?.Items is null || file.Version != Version)
                throw new JsonException("Unknown layout.");
            return file.Items;
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or ArgumentException or NotSupportedException)
        {
            SetAside();
            return [];
        }
    }

    /// <summary>Writes the items through a temporary file; an empty list removes the file.</summary>
    public void Save(IReadOnlyList<ClipboardItem> items)
    {
        if (items.Count == 0)
        {
            Delete();
            return;
        }

        Directory.CreateDirectory(dataDirectory);
        var temp = Path.Combine(dataDirectory, TempName);
        try
        {
            var json = JsonSerializer.SerializeToUtf8Bytes(new HistoryFile(Version, [.. items]), HistoryJsonContext.Default.HistoryFile);
            File.WriteAllBytes(temp, DpapiInterop.Protect(json));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    public void Delete()
    {
        try
        {
            File.Delete(FilePath);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    private void SetAside()
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var target = Path.Combine(dataDirectory, $"history.unreadable-{stamp}.dat");
        for (var n = 1; File.Exists(target); n++)
            target = Path.Combine(dataDirectory, $"history.unreadable-{stamp}-{n}.dat");

        try
        {
            File.Move(FilePath, target);
            logger.Warn($"The saved clipboard history could not be read; it was kept as {Path.GetFileName(target)} and the history starts empty.");
        }
        catch (IOException ex)
        {
            logger.Warn("The saved clipboard history could not be read and could not be set aside: " + ex.GetType().Name);
        }
    }
}
