using System.Globalization;
using FileScope.Shared.Localization;

namespace FileScope.Shared.Presentation;

public enum SearchSource { FileName, Path, Checksum, Signature, Property, Diagnostic, Comparison }

/// <summary>A search result keeps the matching value and range from the same snapshot as the row.</summary>
public sealed record SearchHit(SearchSource Source, string Field, string Value, int Start, int Length)
{
    // A matching file name or an empty query needs no indicator. A null result means the row failed the filter.
    public static SearchHit Direct { get; } = new(SearchSource.FileName, "", "", 0, 0);
    public static SearchHit Comparison { get; } = new(SearchSource.Comparison, "ComparisonCopy", "", 0, 0);

    public static SearchHit? InPath(string path, string query, StringComparison comparison)
    {
        if (query.Length == 0) return Direct;
        var (start, length) = Locate(path, query, comparison);
        if (start < 0) return null;

        // A query can span a separator or appear in both the folder and the leaf name.
        var leaf = path.AsSpan().LastIndexOfAny('/', '\\') + 1;
        if (start >= leaf || path.AsSpan(leaf).Contains(query, comparison)) return Direct;
        return new(SearchSource.Path, "SearchFilePath", path, start, length);
    }

    public static SearchHit? In(SearchSource source, string field, string? value, string query,
        StringComparison comparison = StringComparison.CurrentCultureIgnoreCase)
    {
        if (string.IsNullOrEmpty(value)) return null;
        var (start, length) = Locate(value, query, comparison);
        return start < 0 ? null : new(source, field, value, start, length);
    }

    private static (int Start, int Length) Locate(string value, string query, StringComparison comparison)
    {
        // Linguistic comparisons may match a different number of UTF-16 characters (e.g. composed accents).
        var length = query.Length;
        var start = comparison == StringComparison.CurrentCultureIgnoreCase
            ? CultureInfo.CurrentCulture.CompareInfo.IndexOf(value.AsSpan(), query.AsSpan(), CompareOptions.IgnoreCase, out length)
            : value.IndexOf(query, comparison);
        return (start, length);
    }

    public string Title(LocalizationService strings)
    {
        if (Source == SearchSource.FileName) return "";
        if (Source == SearchSource.Comparison) return strings[Field];
        return strings.Format("SearchMatchIn", Source == SearchSource.Checksum ? Field : strings[Field]);
    }
}
