using System.Collections.ObjectModel;
using DuplicateFinder.Core.Abstractions;
using DuplicateFinder.Core.Files;
using FileScope.Core.Files;
using FileScope.Core.Models;
using FileScope.Core.Signatures;

namespace DuplicateFinder.Core.Models;

public sealed record SearchRoot(string Path, int Priority)
{
    // Saved search roots are directories. An Explorer selection can also name an individual file.
    internal bool AcceptFile { get; private init; }
    public static SearchRoot FromExplorer(string path) => new(path, 0) { AcceptFile = true };
}
public sealed record ScanIssue(string Path, string Reason)
{
    public MissingPath? NotFound { get; init; }

    internal ScanIssue(string path, Exception error) : this(path, error.Message) => NotFound = MissingPath.From(error, path);
}
public sealed record ScanProgress(string Stage, string Path, int Completed, int Total)
{
    public bool OnlineRevocation { get; init; }
    public double? FileFraction { get; init; }
    public int FilesOfSize { get; init; }
    public long SizeInBytes { get; init; }
}
public enum StreamComparison { Unmatched, Identical, Different, Unknown }
public sealed record SearchOptions(IReadOnlyList<ChecksumAlgorithm> Hashes, bool Embedded, bool Catalogs, RevocationMode Revocation)
{
    public FileSizeRange SizeRange { get; init; }

    // Use the same selection in the options dialog and the scan. SHA-256 is the key for duplicate candidates.
    public static ChecksumAlgorithm[] ComparisonHashes(IReadOnlyCollection<ChecksumAlgorithm> selected) =>
        Enum.GetValues<ChecksumAlgorithm>().Where(hash => hash == ChecksumAlgorithm.SHA256 || selected.Contains(hash)).ToArray();
}

public sealed class FoundFile
{
    private IFileFacts? _detailFacts;

    internal FoundFile(string path, SearchRoot root, IFileFacts? detailFacts = null)
    {
        Path = path;
        Root = root;
        _detailFacts = detailFacts;
    }

    public string Path { get; }
    public SearchRoot Root { get; }
    public string Name => field ??= System.IO.Path.GetFileName(Path);
    public long? Size => Stamp?.Length;
    public DateTime? ModifiedUtc => Stamp?.ModifiedUtc;
    public bool IsHardLink => Stamp?.Links > 1;
    public bool NeedsHardLinkCheck => _detailFacts != null && Stamp is { Links: null } listed && listed.Key.Id != Guid.Empty;
    public bool CheckHardLinkForDetails()
    {
        if (Stamp is { Links: null } listed && listed.Key.Id != Guid.Empty && _detailFacts is { } facts)
        {
            try
            {
                FileAccessChecks.CheckPath(Path);
                var current = facts.ReadMetadata(Path);
                // A failed read can be retried at the next expansion. Never adopt a different file's metadata.
                if (listed.Matches(current)) Stamp = current;
                _detailFacts = null;
            }
            catch (Exception ex) when (FileAccessChecks.Expected(ex)) { }
        }
        return IsHardLink;
    }
    public int Group { get; internal set; }
    public int Variant { get; internal set; }
    public StreamComparison Streams { get; internal set; }
    public string? Diagnostic { get; internal set; }
    public MissingPath? NotFound { get; private set; }

    internal void RecordError(Exception error)
    {
        Diagnostic = error.Message;
        NotFound = MissingPath.From(error, Path);
    }
    public IReadOnlyDictionary<ChecksumAlgorithm, string> Hashes { get; internal set; } = ReadOnlyDictionary<ChecksumAlgorithm, string>.Empty;
    public SignatureResult Embedded { get; internal set; } = SignatureResult.NotChecked;
    public CatalogLookup? Catalogs { get; internal set; }

    internal FileStamp? Stamp { get; set; }
    internal IReadOnlyList<NamedStream>? Manifest { get; set; }
}

public sealed record SizeCandidateGroup(long SizeInBytes, IReadOnlyList<string> Paths);

/// <summary>The fixed size groups are delivered once, independently of sampled status updates.</summary>
public interface IScanCandidateProgress : IProgress<ScanProgress>
{
    void CandidatesReady(IReadOnlyList<SizeCandidateGroup> groups);
}

public sealed record ScanResult(IReadOnlyList<FoundFile> Files, IReadOnlyList<ScanIssue> Issues)
{
    public IReadOnlyList<SizeCandidateGroup> CandidateGroups { get; init; } = [];
}
internal readonly record struct FileKey(ulong Volume, Guid Id);
internal sealed record FileStamp(FileKey Key, long Length, DateTime ModifiedUtc, long ChangeTime, uint? Links)
{
    // Directory records include identity and change time, but no link count.
    internal bool Matches(FileStamp current) =>
        Key.Id != Guid.Empty && Key == current.Key && Length == current.Length && ModifiedUtc == current.ModifiedUtc
        && ChangeTime == current.ChangeTime && (Links == null || Links == current.Links);
}
internal readonly record struct ListedEntry(string Path, FileAttributes Attributes, FileStamp? Stamp, Exception? Error = null);
internal sealed record NamedStream(string Suffix, long Length);
