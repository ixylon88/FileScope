using System.Collections.Frozen;

namespace DuplicateFinder.Core.Models;

/// <summary>Immutable retention rules for a result set, independent of discovery and comparison.</summary>
public sealed class FolderPriorities
{
    public static FolderPriorities Default { get; } = new([]);
    private readonly FrozenDictionary<string, SearchRoot> _roots;
    public IReadOnlyDictionary<string, SearchRoot> Overrides { get; }

    public FolderPriorities(IEnumerable<SearchRoot> overrides, IEnumerable<SearchRoot>? roots = null)
    {
        Overrides = overrides.ToFrozenDictionary(folder => folder.Path, StringComparer.Ordinal);
        _roots = (roots ?? []).ToFrozenDictionary(folder => folder.Path, StringComparer.Ordinal);
    }

    public FolderPriorities WithOverrides(IEnumerable<SearchRoot> overrides) => new(overrides, _roots.Values);

    // A configured search root is a boundary, even if it is nested inside a weighted folder.
    public SearchRoot BaseFor(SearchRoot root) => _roots.GetValueOrDefault(root.Path, root);

    public SearchRoot Resolve(FoundFile file)
    {
        if (Overrides.Count > 0)
        {
            foreach (var directory in Subfolders(file))
                if (Overrides.TryGetValue(directory, out var value)) return value;
        }
        return BaseFor(file.Root);
    }

    // Use the owning root from the scan. Visit complete path components without probing the file system.
    public static IEnumerable<string> Subfolders(FoundFile file)
    {
        var root = file.Root.Path;
        if (!file.Path.StartsWith(root, StringComparison.OrdinalIgnoreCase) || file.Path.Length <= root.Length ||
            (!Path.EndsInDirectorySeparator(root) && file.Path[root.Length] != Path.DirectorySeparatorChar &&
                file.Path[root.Length] != Path.AltDirectorySeparatorChar))
        {
            yield break;
        }

        var directory = Path.GetDirectoryName(file.Path);
        while (directory != null && directory.Length > root.Length)
        {
            yield return directory;
            directory = Path.GetDirectoryName(directory);
        }
    }
}
