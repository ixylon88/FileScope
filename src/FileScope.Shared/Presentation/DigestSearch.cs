namespace FileScope.Shared.Presentation;

public static class DigestSearch
{
    public static bool MatchesAny(IEnumerable<string> hex, IEnumerable<string> displayed, HashFormat format, string query)
    {
        if (Contains(hex, query, StringComparison.OrdinalIgnoreCase)) return true;

        return DisplayComparison(format) is { } comparison
            && Contains(displayed, query, comparison);
    }

    internal static bool Contains(IEnumerable<string> values, string query, StringComparison comparison)
    {
        foreach (var value in values)
        {
            if (value.Contains(query, comparison)) return true;
        }

        return false;
    }

    public static bool Matches(string? hex, string displayed, HashFormat format, string query) =>
        FindThumbprint("", hex, displayed, format, query) != null;

    public static SearchHit? FindThumbprint(string field, string? hex, string displayed, HashFormat format, string query)
    {
        var hit = SearchHit.In(SearchSource.Signature, field, hex, query, StringComparison.OrdinalIgnoreCase);
        if (hit != null) return hit;
        return DisplayComparison(format) is { } comparison
            ? SearchHit.In(SearchSource.Signature, field, displayed, query, comparison) : null;
    }

    // Plain hex in either letter case is already covered by the canonical value.
    internal static StringComparison? DisplayComparison(HashFormat format) => format switch
    {
        HashFormat.HexUpper or HashFormat.HexLower => null,
        HashFormat.HexColon => StringComparison.OrdinalIgnoreCase,
        HashFormat.Base64 or HashFormat.Base64Url => StringComparison.Ordinal,
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };
}
