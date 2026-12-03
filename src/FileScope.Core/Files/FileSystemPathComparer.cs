namespace FileScope.Core.Files;

/// <summary>Compares path spellings during one scan, including case-sensitive NTFS directories.</summary>
public sealed class FileSystemPathComparer : IEqualityComparer<string>
{
    private readonly Func<string, WindowsFileIdentity?> _readKey;
    private Dictionary<string, WindowsFileIdentity?>? _keys;

    internal FileSystemPathComparer(Func<string, WindowsFileIdentity?> readKey) => _readKey = readKey;

    public static IEqualityComparer<string> ForScan() => OperatingSystem.IsWindows()
        ? new FileSystemPathComparer(path => WindowsFileIdentity.TryReadPath(path, followLinks: false)) : StringComparer.Ordinal;

    public bool Equals(string? first, string? second)
    {
        if (StringComparer.Ordinal.Equals(first, second)) return true;
        if (first is null || second is null || !StringComparer.OrdinalIgnoreCase.Equals(first, second)) return false;

        // Only a case-only match needs handles. If identity is unavailable, visit both paths.
        return Key(first) is { } key && Key(second) == key;
    }

    public int GetHashCode(string path) => StringComparer.OrdinalIgnoreCase.GetHashCode(path);

    private WindowsFileIdentity? Key(string path)
    {
        _keys ??= new(StringComparer.Ordinal);
        if (_keys.TryGetValue(path, out var key)) return key;

        key = _readKey(path);
        _keys.Add(path, key);
        return key;
    }
}
