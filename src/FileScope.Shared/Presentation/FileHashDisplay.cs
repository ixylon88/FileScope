using System.Collections.ObjectModel;
using FileScope.Core.Models;

namespace FileScope.Shared.Presentation;

/// <summary>Formats a row's checksum snapshot on first use. Replace the value when its source or format changes.</summary>
public readonly struct FileHashDisplay
{
    private readonly IReadOnlyDictionary<ChecksumAlgorithm, string>? _hashes;
    private readonly Lazy<IReadOnlyDictionary<ChecksumAlgorithm, string>>? _formatted;

    public FileHashDisplay(IReadOnlyDictionary<ChecksumAlgorithm, string>? hashes, HashFormat format)
    {
        Format = Enum.IsDefined(format) ? format : throw new ArgumentOutOfRangeException(nameof(format));
        if (hashes == null || ReferenceEquals(hashes, ReadOnlyDictionary<ChecksumAlgorithm, string>.Empty)) return;

        // A search snapshot and its live row share one thread-safe conversion for this format.
        _hashes = hashes;
        _formatted = CreateCache(hashes, format);
    }

    public HashFormat Format { get; }
    public IReadOnlyDictionary<ChecksumAlgorithm, string> Formatted => _formatted?.Value ?? ReadOnlyDictionary<ChecksumAlgorithm, string>.Empty;

    private static Lazy<IReadOnlyDictionary<ChecksumAlgorithm, string>> CreateCache(
        IReadOnlyDictionary<ChecksumAlgorithm, string> hashes, HashFormat format) =>
        new(() => DigestFormatter.FormatAll(hashes, format));

    public bool Matches(string query)
    {
        if (_hashes is not { Count: > 0 }) return false;
        if (DigestSearch.Contains(_hashes.Values, query, StringComparison.OrdinalIgnoreCase)) return true;

        return DigestSearch.DisplayComparison(Format) is { } comparison
            && DigestSearch.Contains(Formatted.Values, query, comparison);
    }
}
