using System.Security.Cryptography;
using FileScope.Core.Files;

namespace FileScope.Core.Export;

/// <summary>The version of the existing report that was approved for replacement.</summary>
public sealed record ExportDestinationVersion
{
    internal WindowsFileInformation? FileVersion { get; private init; }
    internal string? Digest { get; private init; }
    internal DateTime LastWriteUtc { get; private init; }
    private ExportDestinationVersion() { }

    public static async Task<ExportDestinationVersion?> CaptureAsync(string path, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            // Exclude an active writer while reading its version. Release the report during serialization.
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var version = WindowsFileInformation.TryRead(file.SafeFileHandle);
            // Fast, equal-length edits can share even the NTFS change time. Only an existing export target is read here.
            var digest = await SHA256.HashDataAsync(file, token).ConfigureAwait(false);
            return new()
            {
                FileVersion = version,
                Digest = Convert.ToHexString(digest),
                LastWriteUtc = version?.ModifiedUtc ?? File.GetLastWriteTimeUtc(file.SafeFileHandle)
            };
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }
}
