namespace DuplicateFinder.Core.Models;

/// <summary>Stable status identifiers. Search for ScanStage.Hash, for example, to find its producer.</summary>
public static class ScanStage
{
    public const string Search = nameof(Search);
    public const string Metadata = nameof(Metadata);
    public const string OpenHashCandidate = nameof(OpenHashCandidate);
    public const string Hash = nameof(Hash);
    public const string GroupHashes = nameof(GroupHashes);
    public const string Compare = nameof(Compare);
    public const string CompareStreams = nameof(CompareStreams);
    public const string Signature = nameof(Signature);
    public const string CatalogIndex = nameof(CatalogIndex);
    public const string Catalog = nameof(Catalog);
    public const string Recycle = nameof(Recycle);
    public const string DisplayResults = nameof(DisplayResults);
    public const string StartHint = nameof(StartHint);
    public const string Summary = nameof(Summary);
    public const string Cancelled = nameof(Cancelled);
}
