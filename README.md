# Clipboard History

An [Ignis](https://brudvik.com/ignis) plugin (`ignis.clipboard`) that keeps the text you copy and lets you search and paste it again. It needs Ignis 2.2.0 or later.

## Using it

Type `cb` in Ignis. The list shows what you copied, newest first, as many rows as Ignis's Max results setting shows. Add words after `cb` to find older ones: an item is shown only if it contains every word (case does not matter). With nothing copied yet, the list says "Nothing copied yet".

| Key | Action |
| --- | --- |
| Enter | Paste the item into the window that was in front before Ignis opened |
| Alt+C | Copy the item to the clipboard without pasting |
| Ctrl+Shift+Delete | Remove the item from the history |
| Tab (actions menu) | Clear history: removes every item, after you confirm "Clear clipboard history?" |

Pasting also leaves the item on the clipboard. If Ignis cannot paste (for example there is no window to paste into), the item is copied instead. Either way the item moves to the top of the list.

## What is kept

- Text only. Images, files and other formats are ignored.
- Text up to 100,000 characters. Empty text, text of only white space and longer text are not kept.
- Copying the same text again moves it to the top; it is not listed twice.
- By default the last 200 items, each for up to 30 days. Change this in Ignis Settings under this plugin: "Items to keep" (10 to 1000) and "Forget items after (days)" (1 to 365). A lower limit applies at once.

## Where and how it is stored

The history is in `history.dat` in the plugin's data folder, normally `%LOCALAPPDATA%\Ignis\PluginData\ignis.clipboard\`. (The Microsoft Store build of Ignis keeps it under the package's `LocalCache` folder instead.)

The file is encrypted with Windows DPAPI for the current Windows user, so it can be read only by that user on this PC. It is written through a temporary file and at most once every 2 seconds, and once more when the plugin shuts down. Clipboard text is never written to the logs.

If `history.dat` cannot be read (it is damaged or was encrypted for another user), it is not deleted: it is renamed `history.unreadable-<date>-<time>.dat` and the history starts empty.

When a save fails (another program, such as an antivirus scanner, briefly has `history.dat` open), it is tried again by itself: after 4 seconds, then 8, 16 and so on, at most a minute apart, until it works. A file that could not be read when Ignis started is never saved over; once it can be read, what you copied meanwhile is merged into it.

## What is never kept

Programs such as password managers mark what they copy as private. Text is skipped, without being read, when the clipboard carries the `ExcludeClipboardContentFromMonitorProcessing` or `Clipboard Viewer Ignore` format, or a `CanIncludeInClipboardHistory` format with the value 0. It is also skipped when the clipboard's formats cannot be listed, or when that `CanIncludeInClipboardHistory` value cannot be read.

## What it cannot see

Only copies made while Ignis is running and this plugin is running are recorded. Anything copied while Ignis is closed, or after the plugin has stopped or crashed, is not in the history.

## Permissions

- `clipboard`: to watch the clipboard for copied text and to put an item back on it (Alt+C and after a paste).
- `paste`: to paste the chosen item into the window that was in front.

## Removing it

"Clear history" deletes `history.dat`, `history.dat.tmp` and every `history.unreadable-*.dat`. Uninstalling the plugin does not delete the data folder, so `history.dat` stays on the PC: clear the history first if you want it gone.

## Building and releasing

The plugin is built with the Ignis Plugin SDK (`Ignis.Plugins.Sdk` 1.1.0) as a Native AOT executable.

```
dotnet build
dotnet test
dotnet publish -c Release
```

`dotnet publish -c Release` writes the plugin's ZIP to `bin/Release`. To release, set `version` in `plugin.json` and push a tag that is `v` plus that version, for example `v1.0.0`. The Release workflow checks the tag against `plugin.json`, publishes, attests the ZIP's origin and creates a GitHub release with the ZIP.

## Licence

MIT, copyright Morten Brudvik.
