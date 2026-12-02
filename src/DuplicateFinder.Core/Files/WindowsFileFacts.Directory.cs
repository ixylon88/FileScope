using System.Buffers;
using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using DuplicateFinder.Core.Models;
using FileScope.Core.Files;
using Microsoft.Win32.SafeHandles;

namespace DuplicateFinder.Core.Files;

internal sealed partial class WindowsFileFacts
{
    public IEnumerable<ListedEntry> ListDirectory(string directory)
    {
        using var handle = WindowsFileIdentity.OpenDirectoryForListing(directory);
        ulong? volume;
        try { volume = WindowsFileIdentity.Read(handle).Volume; }
        catch (Win32Exception) { volume = null; }

        // FILE_ID_EXTD_DIR_INFO supplies 128-bit IDs. Some providers only return FILE_ID_BOTH_DIR_INFO.
        const int extended = 19, legacy = 10;
        var kind = extended;
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            var error = ReadDirectoryBuffer(handle, kind, buffer);
            if (Unsupported(error))
            {
                kind = legacy;
                error = ReadDirectoryBuffer(handle, kind + 1, buffer); // Restart in the supported format.
            }
            if (Unsupported(error))
            {
                foreach (var entry in ListWithoutIds(directory)) yield return entry;
                yield break;
            }

            while (error == 0)
            {
                var offset = 0;
                int next;
                do
                {
                    var entry = ParseEntry(directory, buffer.AsSpan(offset), kind == extended, volume, out next);
                    if (entry.HasValue) yield return entry.Value;
                    offset += next;
                } while (next != 0);
                error = ReadDirectoryBuffer(handle, kind, buffer);
            }
            if (error is not (18 or 38)) throw new Win32Exception(error); // NO_MORE_FILES or HANDLE_EOF
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static bool Unsupported(int error) => error is 1 or 50 or 87 or 124;

    private static unsafe int ReadDirectoryBuffer(SafeFileHandle directory, int kind, byte[] buffer)
    {
        fixed (byte* data = buffer)
            return GetFileInformationByHandleEx(directory, kind, data, (uint)buffer.Length) ? 0 : Marshal.GetLastPInvokeError();
    }

    private static ListedEntry? ParseEntry(string directory, ReadOnlySpan<byte> data, bool extended, ulong? volume, out int next)
    {
        // Both layouts share their timestamps, EOF, attributes and name length.
        // The 128-bit ID precedes the name at 88; the older short-name layout has a 64-bit ID at 96.
        var nameOffset = extended ? 88 : 104;
        if (data.Length < nameOffset) throw new IOException("Incomplete directory entry.");
        next = BinaryPrimitives.ReadInt32LittleEndian(data);
        var nameLength = BinaryPrimitives.ReadInt32LittleEndian(data[60..]);
        var recordLength = next == 0 ? data.Length : next;
        if (recordLength > data.Length || recordLength < nameOffset || (next & 7) != 0
            || nameLength < 2 || (nameLength & 1) != 0 || nameLength > recordLength - nameOffset)
        {
            throw new IOException("Invalid directory entry length.");
        }
        var name = Encoding.Unicode.GetString(data.Slice(nameOffset, nameLength));
        if (name is "." or "..") return null;
        var path = Path.Combine(directory, name);
        var attributes = (FileAttributes)BinaryPrimitives.ReadUInt32LittleEndian(data[56..]);
        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0) return new(path, attributes, null);

        Span<byte> id = stackalloc byte[16];
        id.Clear();
        if (extended) data.Slice(72, 16).CopyTo(id);
        else data.Slice(96, 8).CopyTo(id);
        var key = volume is ulong serial ? new FileKey(serial, new Guid(id)) : default;
        return new(path, attributes, new(key, BinaryPrimitives.ReadInt64LittleEndian(data[40..]),
            DateTime.FromFileTimeUtc(BinaryPrimitives.ReadInt64LittleEndian(data[24..])),
            BinaryPrimitives.ReadInt64LittleEndian(data[32..]), null));
    }

    internal static IEnumerable<ListedEntry> ListWithoutIds(string directory)
    {
        var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false };
        foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos("*", options))
        {
            var attributes = entry.Attributes;
            FileStamp? stamp = null;
            Exception? error = null;
            try
            {
                if (entry is FileInfo file && (attributes & FileAttributes.ReparsePoint) == 0)
                    stamp = new(default, file.Length, file.LastWriteTimeUtc, 0, null);
            }
            catch (Exception ex) when (FileAccessChecks.Expected(ex)) { error = ex; }
            yield return new(entry.FullName, attributes, stamp, error);
        }
    }
}
