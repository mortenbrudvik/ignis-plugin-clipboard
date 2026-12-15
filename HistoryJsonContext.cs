using System.Text.Json.Serialization;

namespace Ignis.Plugin.Clipboard;

/// <summary>What is saved: a version, so a later layout can tell the old one apart, and the items.</summary>
internal sealed record HistoryFile(int Version, List<ClipboardItem> Items);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(HistoryFile))]
internal sealed partial class HistoryJsonContext : JsonSerializerContext;
