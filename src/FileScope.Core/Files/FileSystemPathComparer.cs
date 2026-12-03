namespace FileScope.Core.Files;

/// <summary>Compares path spellings during one scan, including case-sensitive NTFS directories.</summary>
public sealed class FileSystemPathComparer : IEqualityComparer<string>
{
    private readonly Func<string, WindowsFileIdentity?> _readKey;
    private readonly Func<string, bool?>? _caseSensitive;
    private Dictionary<string, WindowsFileIdentity?>? _keys;
    private Dictionary<string, bool?>? _directories;

    internal FileSystemPathComparer(Func<string, WindowsFileIdentity?> readKey, Func<string, bool?>? caseSensitive = null)
        => (_readKey, _caseSensitive) = (readKey, caseSensitive);

    public static IEqualityComparer<string> ForScan() => OperatingSystem.IsWindows()
        ? new FileSystemPathComparer(path => WindowsFileIdentity.TryReadPath(path, followLinks: false),
            WindowsFileIdentity.TryReadDirectoryCaseSensitivity) : StringComparer.Ordinal;

    public bool Equals(string? first, string? second)
    {
        if (StringComparer.Ordinal.Equals(first, second)) return true;
        if (first is null || second is null || !StringComparer.OrdinalIgnoreCase.Equals(first, second)) return false;

        // Each component obeys its parent's rules. Two distinct names may even be hard links to the same file.
        var left = first;
        var right = second;
        while (_caseSensitive != null)
        {
            var parent = Path.GetDirectoryName(left);
            var otherParent = Path.GetDirectoryName(right);
            if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(otherParent)) break;
            if (!StringComparer.Ordinal.Equals(Path.GetFileName(left), Path.GetFileName(right)))
            {
                _directories ??= new(StringComparer.Ordinal);
                if (!_directories.TryGetValue(parent, out var sensitive))
                    _directories[parent] = sensitive = _caseSensitive(parent);
                if (sensitive == true) return false;
                if (sensitive == null) break;
            }
            if (StringComparer.Ordinal.Equals(parent, otherParent)) return true;
            left = parent;
            right = otherParent;
        }

        // Providers without directory case information can still confirm a match by file ID.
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
