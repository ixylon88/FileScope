using System.ComponentModel;

namespace FileScope.Core.Files;

/// <summary>Preserves a missing-file or missing-path diagnosis independently of the OS message language.</summary>
public sealed record MissingPath(string? Path, bool IsDirectory)
{
    public static MissingPath? From(Exception error, string? path = null)
    {
        return error.GetBaseException() switch
        {
            FileNotFoundException file => new(file.FileName ?? path, false),
            DirectoryNotFoundException => new(path, true),
            Win32Exception { NativeErrorCode: 2 } or { HResult: unchecked((int)0x80070002) } => new(path, false),
            Win32Exception { NativeErrorCode: 3 } or { HResult: unchecked((int)0x80070003) } => new(path, true),
            _ => null
        };
    }
}
