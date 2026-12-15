using System.Collections.ObjectModel;
using FileScope.Core.Files;
using FileScope.Core.Signatures;

namespace FileScope.Core.Models;

public enum AnalysisStage { Reading, CheckingSignature, ReadingMetadata, OpeningFile, ReadingPeHeader, CheckingCatalogs }
public enum AnalysisError { None, InvalidPath, DirectoryNotSupported, NotFound, AccessDenied, ReadFailure, AnalysisFailure, SourceChanged }

// Copies the selection so subsequent UI changes cannot alter an active batch.
public sealed class AnalysisOptions
{
    public IReadOnlyList<ChecksumAlgorithm> Algorithms { get; }
    public bool InspectSignature { get; }
    public RevocationMode RevocationMode { get; }
    public bool InspectFileProperties { get; }
    public bool InspectPeHeader { get; }
    public CatalogSearch? Catalogs { get; }

    public AnalysisOptions(IEnumerable<ChecksumAlgorithm> algorithms, bool inspectSignature,
        RevocationMode revocationMode = RevocationMode.OfflineCache,
        bool inspectFileProperties = false, bool inspectPeHeader = false, CatalogSearch? catalogs = null)
    {
        ArgumentNullException.ThrowIfNull(algorithms);
        var selected = algorithms.Distinct().ToArray();
        if (selected.Any(a => !Enum.IsDefined(a)))
            throw new ArgumentOutOfRangeException(nameof(algorithms));
        if (!Enum.IsDefined(revocationMode))
            throw new ArgumentOutOfRangeException(nameof(revocationMode));
        Algorithms = Array.AsReadOnly(selected);
        InspectSignature = inspectSignature;
        RevocationMode = revocationMode;
        InspectFileProperties = inspectFileProperties;
        InspectPeHeader = inspectPeHeader;
        Catalogs = catalogs;
    }
}

public sealed record FileAnalysisResult(
    string FullPath, long? Length, DateTimeOffset? LastWriteTime,
    IReadOnlyDictionary<ChecksumAlgorithm, string> Checksums,
    SignatureResult Signature, AnalysisError Error = AnalysisError.None,
    string? Diagnostic = null)
{
    public FilePropertiesResult? Properties { get; init; }
    public WindowsFileInformation? FileVersion { get; init; }
    public PeHeaderResult? PeHeader { get; init; }
    public CatalogLookup? Catalogs { get; init; }
    public bool Succeeded => Error == AnalysisError.None;

    public static FileAnalysisResult Failure(string path, AnalysisError error, string? diagnostic) =>
        new(path, null, null, ReadOnlyDictionary<ChecksumAlgorithm, string>.Empty, SignatureResult.NotChecked, error, diagnostic);
}

public sealed record AnalysisProgress(AnalysisStage Stage, long BytesRead, long TotalBytes);
