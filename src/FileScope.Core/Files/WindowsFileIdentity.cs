using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace FileScope.Core.Files;

/// <summary>A Windows volume and file ID, read from an existing handle or a metadata-only path lookup.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly partial record struct WindowsFileIdentity(ulong Volume, Guid Id)
{
    public static unsafe WindowsFileIdentity Read(SafeFileHandle handle)
    {
        if (GetFileId(handle, 18, out var id, (uint)sizeof(WindowsFileIdentity))) return id;
        var error = Marshal.GetLastPInvokeError();
        if (error is not (1 or 50 or 87)) throw new Win32Exception(error);

        // Older filesystem providers may expose only the 64-bit file index.
        if (!GetFileInformationByHandle(handle, out var legacy)) throw new Win32Exception();
        Span<byte> bytes = stackalloc byte[16];
        bytes.Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, legacy.IndexLow);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes[4..], legacy.IndexHigh);
        return new(legacy.Volume, new Guid(bytes));
    }

    public static SafeFileHandle OpenForAttributes(string path, bool followLinks) => Open(path, 0x0080, followLinks);

    public static SafeFileHandle OpenDirectoryForListing(string path) => Open(path, 0x0081, followLinks: false);

    // DELETE | FILE_READ_ATTRIBUTES lets the worker rename the verified object on this handle.
    internal static SafeFileHandle OpenForRename(string path) => Open(path, 0x10080, followLinks: false, FileShare.Read);

    private static SafeFileHandle Open(string path, uint access, bool followLinks, FileShare share = FileShare.ReadWrite | FileShare.Delete)
    {
        const uint backupSemantics = 0x02000000, openReparsePoint = 0x00200000;
        var flags = followLinks ? backupSemantics : backupSemantics | openReparsePoint;
        var handle = CreateFileW(path, access, share, 0, FileMode.Open, flags, 0);
        if (!handle.IsInvalid) return handle;
        var error = Marshal.GetLastPInvokeError();
        handle.Dispose();
        throw new Win32Exception(error);
    }

    public static WindowsFileIdentity? TryReadPath(string path, bool followLinks = true)
    {
        try
        {
            using var handle = OpenForAttributes(path, followLinks);
            var id = Read(handle);
            return id.Id == Guid.Empty ? null : id;
        }
        catch (Win32Exception) { return null; }
    }

    internal static bool? TryReadDirectoryCaseSensitivity(string directory)
    {
        try
        {
            using var handle = OpenForAttributes(directory, followLinks: true);
            return GetCaseSensitiveInfo(handle, 23, out var flags, sizeof(uint)) ? (flags & 1u) != 0 : null;
        }
        catch (Win32Exception) { return null; }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCaseSensitiveInfo(SafeFileHandle handle, int kind, out uint flags, uint size);

    [StructLayout(LayoutKind.Sequential)]
    private struct LegacyInfo
    {
        internal uint Attributes, CreatedLow, CreatedHigh, AccessedLow, AccessedHigh, WrittenLow, WrittenHigh;
        internal uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileId(SafeFileHandle file, int kind, out WindowsFileIdentity id, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandle(SafeFileHandle file, out LegacyInfo information);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial SafeFileHandle CreateFileW(string path, uint access, FileShare share, nint security,
        FileMode disposition, uint flags, nint template);
}
