namespace FileScope.Contracts;

public enum SearchSource { FileName, Path, Checksum, Signature, Property, Diagnostic, Comparison }

/// <summary>The indicator displays an existing match and can refresh its title without repeating the search.</summary>
public interface ISearchHit
{
    SearchSource Source { get; }
    string Value { get; }
    int Start { get; }
    int Length { get; }
    string Title(ILocalizedStrings strings);
}
