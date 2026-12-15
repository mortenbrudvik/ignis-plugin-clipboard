namespace Ignis.Plugin.Clipboard;

/// <summary>One piece of copied text. <c>Id</c> is stable for the same text.</summary>
public sealed record ClipboardItem(string Id, string Text, DateTimeOffset CopiedAt);
