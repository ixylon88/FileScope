using System.ComponentModel;

namespace FileScope.Core.Files;

public static class MissingPathExtensions
{
    // Only Core interprets exceptions. Presentation receives the resulting data.
    extension(MissingPath)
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
}
