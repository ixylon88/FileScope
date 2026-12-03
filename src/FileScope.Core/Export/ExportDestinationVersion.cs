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
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (WindowsFileInformation.TryRead(file.SafeFileHandle) is { } version)
                return new() { FileVersion = version };

            // Providers without a change stamp may give two equal-length edits the same timestamp.
            var digest = await SHA256.HashDataAsync(file, token).ConfigureAwait(false);
            return new() { Digest = Convert.ToHexString(digest), LastWriteUtc = File.GetLastWriteTimeUtc(file.SafeFileHandle) };
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }
}
