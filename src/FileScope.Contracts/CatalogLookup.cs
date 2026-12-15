namespace FileScope.Contracts;

public sealed record CatalogMatch(string Path, string Member, bool Registered, SignatureResult Trust);

public sealed record CatalogLookup(IReadOnlyList<CatalogMatch> Matches, IReadOnlyList<string> Issues, bool IndexComplete)
{
    public IReadOnlyList<string> IndexIssues { get; init; } = [];
}
