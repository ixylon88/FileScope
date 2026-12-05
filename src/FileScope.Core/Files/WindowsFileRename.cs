using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace FileScope.Core.Files;

internal static partial class WindowsFileRename
{
    // FILE_RENAME_INFO contains a variable-length UTF-16 name after a pointer-aligned header.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RenameInfo
    {
        internal uint ReplaceIfExists;
        internal nint RootDirectory;
        internal uint FileNameLength;
        internal char FirstCharacter;
    }

    internal static unsafe void Move(SafeFileHandle source, string destination)
    {
        var nameBytes = checked(destination.Length * sizeof(char));
        var offset = Marshal.OffsetOf<RenameInfo>(nameof(RenameInfo.FirstCharacter)).ToInt32();
        var buffer = new byte[Math.Max(sizeof(RenameInfo), checked(offset + nameBytes + sizeof(char)))];
        fixed (byte* data = buffer)
        {
            var info = (RenameInfo*)data;
            // The zeroed ReplaceIfExists and RootDirectory select a no-overwrite move to an absolute path.
            info->FileNameLength = (uint)nameBytes;
            destination.AsSpan().CopyTo(new Span<char>(&info->FirstCharacter, destination.Length));
            if (!SetFileInformationByHandle(source, 3, data, (uint)buffer.Length)) throw new Win32Exception();
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetFileInformationByHandle(SafeFileHandle source, int kind, void* info, uint size);
}
