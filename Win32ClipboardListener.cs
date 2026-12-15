using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ignis.Plugins.Sdk;
using static Ignis.Plugin.Clipboard.ClipboardInterop;

namespace Ignis.Plugin.Clipboard;

/// <summary>
/// Watches the Windows clipboard with a message-only window on a thread of its own. On each change it skips what
/// <see cref="PrivateFormats"/> marks private (before the text is read), reads <c>CF_UNICODETEXT</c> and raises
/// <see cref="TextCopied"/> after the clipboard is closed again. Clipboard text is never logged and never put in an
/// exception message.
/// </summary>
/// <remarks>
/// The window procedure is an <c>[UnmanagedCallersOnly]</c> static method (no delegate to marshal, so Native AOT is
/// content). It finds its listener through a <see cref="GCHandle"/> passed as the window's creation parameter and kept
/// in the window's <c>GWLP_USERDATA</c>. The thread is a plain background thread: the Win32 clipboard API needs no STA.
/// </remarks>
public sealed unsafe class Win32ClipboardListener : IClipboardListener
{
    private const string WindowClassName = "Ignis.Plugin.Clipboard.Listener";
    private const int MaxTextLength = 100_000;
    private const int OpenAttempts = 5;
    private static readonly TimeSpan OpenRetryDelay = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan StopWait = TimeSpan.FromSeconds(2);

    private static readonly object ClassLock = new();
    private static bool s_classRegistered;

    private readonly IPluginLogger _logger;
    private readonly SuppressionGate _gate;
    private readonly object _lifecycle = new();
    private Thread? _thread;
    private nint _hwnd;
    private bool _disposed;

    public Win32ClipboardListener(IPluginLogger logger, TimeProvider time)
    {
        _logger = logger;
        _gate = new SuppressionGate(time);
    }

    public event Action<string>? TextCopied;

    public IDisposable Suppress() => _gate.Suppress();

    public void Start()
    {
        using var ready = new ManualResetEventSlim();
        Exception? failure = null;
        Thread thread;

        lock (_lifecycle)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_thread is not null)
                return;
            thread = new Thread(() => Run(ready, ref failure)) { IsBackground = true, Name = "ClipboardListener" };
            _thread = thread;
        }

        thread.Start();
        ready.Wait();
        if (failure is not null)
        {
            lock (_lifecycle)
                _thread = null;
            throw failure;
        }
    }

    private void Run(ManualResetEventSlim ready, ref Exception? failure)
    {
        var self = GCHandle.Alloc(this);
        try
        {
            try
            {
                EnsureClassRegistered();
                var hwnd = CreateWindowEx(0, WindowClassName, null, 0, 0, 0, 0, 0, HWND_MESSAGE, 0,
                    GetModuleHandle(null), GCHandle.ToIntPtr(self));
                if (hwnd == 0)
                    throw new Win32Exception(Marshal.GetLastPInvokeError());
                if (!AddClipboardFormatListener(hwnd))
                {
                    var error = Marshal.GetLastPInvokeError();
                    DestroyWindow(hwnd);
                    throw new Win32Exception(error);
                }
                _hwnd = hwnd;
            }
            catch (Exception e)
            {
                failure = new InvalidOperationException("The clipboard listener window could not be made: " + e.Message, e);
                return;
            }
            finally
            {
                ready.Set();
            }

            // Ends when WM_DESTROY posts WM_QUIT (0), or on an error (-1).
            while (GetMessage(out var message, 0, 0, 0) > 0)
                DispatchMessage(ref message);
        }
        finally
        {
            self.Free();
        }
    }

    private static void EnsureClassRegistered()
    {
        lock (ClassLock)
        {
            if (s_classRegistered)
                return;
            fixed (char* className = WindowClassName)
            {
                var windowClass = new WNDCLASSEXW
                {
                    cbSize = (uint)sizeof(WNDCLASSEXW),
                    lpfnWndProc = (nint)(delegate* unmanaged<nint, uint, nuint, nint, nint>)&WndProc,
                    hInstance = GetModuleHandle(null),
                    lpszClassName = className,
                };
                if (RegisterClassEx(ref windowClass) == 0 && Marshal.GetLastPInvokeError() != ERROR_CLASS_ALREADY_EXISTS)
                    throw new Win32Exception(Marshal.GetLastPInvokeError());
            }
            s_classRegistered = true;
        }
    }

    [UnmanagedCallersOnly]
    private static nint WndProc(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        try
        {
            if (message == WM_NCCREATE)
            {
                var creation = ((CreateStructHead*)lParam)->lpCreateParams;
                SetWindowLongPtr(hwnd, GWLP_USERDATA, creation);
            }
            else if (message == WM_CLIPBOARDUPDATE)
            {
                var stored = GetWindowLongPtr(hwnd, GWLP_USERDATA);
                if (stored != 0 && GCHandle.FromIntPtr(stored).Target is Win32ClipboardListener listener)
                    listener.OnClipboardChanged(hwnd);
                return 0;
            }
            else if (message == WM_CLOSE)
            {
                DestroyWindow(hwnd);
                return 0;
            }
            else if (message == WM_DESTROY)
            {
                RemoveClipboardFormatListener(hwnd);
                PostQuitMessage(0);
                return 0;
            }
        }
        catch
        {
            // An exception must not leave an unmanaged callback; OnClipboardChanged already logs its own failures.
        }
        return DefWindowProc(hwnd, message, wParam, lParam);
    }

    private void OnClipboardChanged(nint hwnd)
    {
        string? text;
        try
        {
            if (_gate.IsSuppressed)
                return;
            text = ReadText(hwnd);
        }
        catch (Exception e)
        {
            // The message names the failure, never the clipboard's content.
            _logger.Warn("Reading the clipboard failed.", e);
            return;
        }

        if (text is null)
            return;

        try
        {
            TextCopied?.Invoke(text);
        }
        catch (Exception e)
        {
            _logger.Warn("A clipboard text handler failed.", e);
        }
    }

    /// <summary>Opens the clipboard, decides on the formats, reads the text, and closes it again before returning.</summary>
    private string? ReadText(nint hwnd)
    {
        if (!TryOpen(hwnd))
        {
            _logger.Debug("The clipboard stayed busy; this change is skipped.");
            return null;
        }

        try
        {
            if (!IsClipboardFormatAvailable(CF_UNICODETEXT))
                return null;
            if (IsPrivate(out var enumerationFailed))
            {
                _logger.Debug(enumerationFailed
                    ? "The clipboard formats could not be listed; this change is skipped."
                    : "A clipboard change marked private is skipped.");
                return null;
            }
            return ReadUnicodeText();
        }
        finally
        {
            CloseClipboard();
        }
    }

    private bool TryOpen(nint hwnd)
    {
        for (var attempt = 1; attempt <= OpenAttempts; attempt++)
        {
            if (OpenClipboard(hwnd))
                return true;
            if (attempt < OpenAttempts)
                Thread.Sleep(OpenRetryDelay);
        }
        return false;
    }

    private static bool IsPrivate(out bool enumerationFailed)
    {
        var names = new List<string>();
        var ids = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        Span<char> buffer = stackalloc char[256];

        // EnumClipboardFormats ends with 0 both at the end and on an error; only the last error tells them apart.
        Marshal.SetLastPInvokeError(0);
        for (var format = EnumClipboardFormats(0); format != 0; format = EnumClipboardFormats(format))
        {
            if (format < FirstRegisteredFormat)
                continue;
            int length;
            fixed (char* chars = buffer)
                length = GetClipboardFormatNameW(format, chars, buffer.Length);
            if (length <= 0)
                continue;

            var name = new string(buffer[..length]);
            names.Add(name);
            ids[name] = format;
        }
        enumerationFailed = Marshal.GetLastPInvokeError() != 0;

        return PrivateFormats.ShouldSkip(names, name => ids.TryGetValue(name, out var id) ? ReadDword(id) : null, enumerationFailed);
    }

    private static uint? ReadDword(uint format)
    {
        var handle = GetClipboardData(format);
        if (handle == 0)
            return null;
        var pointer = GlobalLock(handle);
        if (pointer == 0)
            return null;
        try
        {
            return GlobalSize(handle) >= sizeof(uint) ? Unsafe.ReadUnaligned<uint>((void*)pointer) : null;
        }
        finally
        {
            GlobalUnlock(handle);
        }
    }

    /// <summary>The text as a null-terminated UTF-16 string bounded by the block's size; null when it is over the limit.</summary>
    private string? ReadUnicodeText()
    {
        var handle = GetClipboardData(CF_UNICODETEXT);
        if (handle == 0)
            return null;
        var pointer = GlobalLock(handle);
        if (pointer == 0)
            return null;
        try
        {
            var capacity = (int)Math.Min(GlobalSize(handle) / sizeof(char), int.MaxValue);
            // Look at most one past the limit: a longer text is dropped without copying it.
            var span = new ReadOnlySpan<char>((void*)pointer, Math.Min(capacity, MaxTextLength + 1));
            var end = span.IndexOf('\0');
            if (end < 0)
            {
                if (capacity > MaxTextLength)
                {
                    _logger.Debug("A clipboard text over the length limit is skipped.");
                    return null;
                }
                end = span.Length;
            }
            return end > MaxTextLength ? null : new string(span[..end]);
        }
        finally
        {
            GlobalUnlock(handle);
        }
    }

    public void Dispose()
    {
        Thread? thread;
        nint hwnd;
        lock (_lifecycle)
        {
            if (_disposed)
                return;
            _disposed = true;
            thread = _thread;
            hwnd = _hwnd;
        }

        if (thread is null)
            return;
        // WM_CLOSE makes the window destroy itself on its own thread, which removes the listener and ends the loop.
        if (hwnd != 0)
            PostMessage(hwnd, WM_CLOSE, 0, 0);
        if (!thread.Join(StopWait))
            _logger.Warn("The clipboard listener thread did not stop within 2 s.");
    }
}
