using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Ignis.Plugin.Clipboard;

/// <summary>Windows DPAPI for the current user (crypt32), with a fixed entropy so a stray blob from another program is not ours.</summary>
internal static partial class DpapiInterop
{
    private const uint CryptProtectUiForbidden = 0x1;

    private static readonly byte[] Entropy = "Ignis.Plugin.Clipboard.history.v1"u8.ToArray();

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public uint Size;
        public nint Data;
    }

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(ref DataBlob dataIn, nint description, ref DataBlob entropy, nint reserved, nint prompt, uint flags, out DataBlob dataOut);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(ref DataBlob dataIn, nint description, ref DataBlob entropy, nint reserved, nint prompt, uint flags, out DataBlob dataOut);

    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint memory);

    public static byte[] Protect(byte[] plain) => Run(plain, protect: true);

    /// <summary>Throws <see cref="CryptographicException"/> when the data is not a blob of this user and this plugin.</summary>
    public static byte[] Unprotect(byte[] protectedData) => Run(protectedData, protect: false);

    private static unsafe byte[] Run(byte[] input, bool protect)
    {
        // An empty array has no address to pin, so a one-byte buffer stands in with length 0.
        var source = input.Length == 0 ? new byte[1] : input;
        fixed (byte* inputPointer = source)
        fixed (byte* entropyPointer = Entropy)
        {
            var dataIn = new DataBlob { Size = (uint)input.Length, Data = (nint)inputPointer };
            var entropy = new DataBlob { Size = (uint)Entropy.Length, Data = (nint)entropyPointer };

            var ok = protect
                ? CryptProtectData(ref dataIn, 0, ref entropy, 0, 0, CryptProtectUiForbidden, out var output)
                : CryptUnprotectData(ref dataIn, 0, ref entropy, 0, 0, CryptProtectUiForbidden, out output);
            if (!ok)
                throw new CryptographicException(new Win32Exception(Marshal.GetLastPInvokeError()).Message);

            try
            {
                return new ReadOnlySpan<byte>((void*)output.Data, (int)output.Size).ToArray();
            }
            finally
            {
                LocalFree(output.Data);
            }
        }
    }
}

/// <summary>The data could not be protected or unprotected.</summary>
internal sealed class CryptographicException(string message) : Exception(message);
