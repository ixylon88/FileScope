using DuplicateFinder.Core.Abstractions;
using DuplicateFinder.Core.Models;

namespace DuplicateFinder.Core.Files;

internal sealed class ChangedScanFileException(string path) : IOException($"File changed since the scan: {path}");

internal static class FileAccessChecks
{
    internal static bool Expected(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
            or System.Security.SecurityException or NotSupportedException or ArgumentException;

    internal static bool IsRecycleDirectory(string path) =>
        string.Equals(System.IO.Path.GetFileName(path), "$Recycle.Bin", StringComparison.OrdinalIgnoreCase);

    internal static FileAttributes CheckPath(string path)
    {
        var attributes = CheckEntry(path);
        for (var parent = Path.GetDirectoryName(path); parent != null; parent = Path.GetDirectoryName(parent))
            CheckEntry(parent);
        return attributes;

        static FileAttributes CheckEntry(string current)
        {
            if (IsRecycleDirectory(current)) throw new IOException("The recycle bin is excluded from the scan.");
            var attributes = File.GetAttributes(current);
            if ((attributes & FileAttributes.ReparsePoint) != 0) throw new IOException($"Reparse point: {current}");
            return attributes;
        }
    }

    internal static FileStream Open(string path, bool movable = false) =>
        new(path, FileMode.Open, FileAccess.Read, movable ? FileShare.Read | FileShare.Delete : FileShare.Read,
            64 * 1024, FileOptions.SequentialScan);

    internal static FileStream OpenVerified(FoundFile entry, IFileFacts facts, bool movable = false)
    {
        if (entry.Stamp is { } listed && listed.Key.Id == Guid.Empty)
            throw new IOException($"The file system did not provide a file ID in the directory listing: {entry.Path}");
        CheckPath(entry.Path);
        var file = Open(entry.Path, movable);
        try
        {
            if (entry.Stamp == null || !entry.Stamp.Matches(facts.Read(file)))
            {
                throw new ChangedScanFileException(entry.Path);
            }

            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }
}
