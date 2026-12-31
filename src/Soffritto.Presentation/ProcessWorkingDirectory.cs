using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Soffritto.Presentation;

/// <summary>
/// The current directory of another process, read from its memory: WMI does not expose it, and
/// Windows refuses to delete a folder that is the current directory of a process, even if empty.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class ProcessWorkingDirectory
{
    private const uint QueryInformation = 0x0400;
    private const uint ReadMemory = 0x0010;
    private const int BasicInformation = 0;
    private const int Wow64Information = 26;

    /// <summary>The directory, or empty if it cannot be read (exited, elevated or system process).</summary>
    public static string Of(int processId)
    {
        // The offsets below are those of a 64-bit reader.
        if (!Environment.Is64BitProcess)
        {
            return string.Empty;
        }

        var process = OpenProcess(QueryInformation | ReadMemory, false, processId);
        if (process == IntPtr.Zero)
        {
            return string.Empty;
        }

        try
        {
            // A 32-bit process keeps its current directory in a PEB of its own, with 4-byte pointers.
            var wow64 = new byte[8];
            if (NtQueryInformationProcess(process, Wow64Information, wow64, wow64.Length, out _) == 0
                && BitConverter.ToInt64(wow64) is var peb32 and not 0)
            {
                return Read(process, peb32 + 0x10, 4) is { } parameters32
                    && Read(process, BitConverter.ToUInt32(parameters32) + 0x24L, 8) is { } path32
                        ? Text(process, BitConverter.ToUInt32(path32, 4), BitConverter.ToUInt16(path32))
                        : string.Empty;
            }

            var basic = new byte[48];
            return NtQueryInformationProcess(process, BasicInformation, basic, basic.Length, out _) == 0
                && Read(process, BitConverter.ToInt64(basic, 8) + 0x20, 8) is { } parameters
                && Read(process, BitConverter.ToInt64(parameters) + 0x38, 16) is { } path
                    ? Text(process, BitConverter.ToInt64(path, 8), BitConverter.ToUInt16(path))
                    : string.Empty;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private static string Text(IntPtr process, long address, int bytes)
        => bytes > 0 && Read(process, address, bytes) is { } text ? Encoding.Unicode.GetString(text) : string.Empty;

    private static byte[]? Read(IntPtr process, long address, int bytes)
    {
        var buffer = new byte[bytes];
        return ReadProcessMemory(process, new IntPtr(address), buffer, bytes, out var read) && read == bytes ? buffer : null;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, nint size, out nint read);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(IntPtr process, int informationClass, byte[] information, int length, out int returned);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
