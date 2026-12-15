namespace FileScope.Contracts;

/// <summary>Preserves a missing-file or missing-path diagnosis independently of the OS message language.</summary>
public sealed record MissingPath(string? Path, bool IsDirectory);
