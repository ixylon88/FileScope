using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace FileScope.Core.Files;

/// <summary>Identity and change information for the ordinary file named by an open handle.</summary>
public sealed partial record WindowsFileInformation(WindowsFileIdentity Identity, long Length, DateTime ModifiedUtc,
    long ChangeTime, uint Links)
{
    public static unsafe WindowsFileInformation Read(SafeFileHandle handle)
    {
        var id = WindowsFileIdentity.Read(handle);
        BasicInfo basic = default;
        StandardInfo standard = default;
        if (!GetFileInformationByHandleEx(handle, 0, &basic, (uint)sizeof(BasicInfo))
            || !GetFileInformationByHandleEx(handle, 1, &standard, (uint)sizeof(StandardInfo)))
        {
            throw new Win32Exception();
        }

        if (id.Id == Guid.Empty || standard.Links == 0 || standard.DeletePending != 0
            || (basic.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
        {
            throw new IOException("An ordinary file with a stable identity is required.");
        }

        return new(id, standard.EndOfFile, DateTime.FromFileTimeUtc(basic.Written), basic.Changed, standard.Links);
    }

    internal static WindowsFileInformation? TryRead(SafeFileHandle handle)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try { return Read(handle) is { ChangeTime: > 0 } version ? version : null; }
        catch (Exception ex) when (ex is Win32Exception or IOException) { return null; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInfo { internal long Created, Accessed, Written, Changed; internal FileAttributes Attributes; }

    [StructLayout(LayoutKind.Sequential)]
    private struct StandardInfo
    {
        internal long Allocation, EndOfFile;
        internal uint Links;
        internal byte DeletePending, Directory;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetFileInformationByHandleEx(SafeFileHandle handle, int kind, void* info, uint size);
}
