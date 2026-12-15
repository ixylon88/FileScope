namespace FileScope.Contracts;

/// <summary>The read-only part of a language or a language snapshot used to format results.</summary>
public interface ILocalizedStrings
{
    string this[string key] { get; }
    string Format(string key, params object?[] arguments);
}
