using System.Text.Json;
using System.Text.Json.Nodes;
using DuplicateFinder.Core.Models;

namespace DuplicateFinder.App.Services;

internal sealed class SearchRootStore(string path)
{
    internal SearchRoot[]? Load()
    {
        try
        {
            using var stream = JsonSettingsFile.OpenRead(path);
            var entries = JsonNode.Parse(stream) as JsonArray ?? throw new JsonException("Expected a search folder list.");
            return ReadEntries(entries);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    internal static SearchRoot[] ReadEntries(JsonNode? json)
    {
        if (json is not JsonArray entries) return [];

        var roots = new List<SearchRoot>();
        foreach (var entry in entries)
        {
            try
            {
                if (entry?.Deserialize<SearchRoot>() is { } root && IsValid(root)) roots.Add(root);
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException) { /* Skip this entry. */ }
        }
        return DistinctRoots(roots);
    }

    private static bool IsValid(SearchRoot? root) => root != null && !string.IsNullOrWhiteSpace(root.Path)
        && root.Path.IndexOfAny(Path.GetInvalidPathChars()) < 0 && Path.IsPathFullyQualified(root.Path);

    // Match the picker and the scanner's support for case-sensitive Windows directories.
    // Exact duplicate paths keep their first position and their effective retention priority.
    private static SearchRoot[] DistinctRoots(IEnumerable<SearchRoot> roots) =>
        roots.GroupBy(root => root.Path, StringComparer.Ordinal).Select(group => group.MaxBy(root => root.Priority)!).ToArray();

    internal void Save(SearchRoot[] roots) => JsonSettingsFile.Save(path, DistinctRoots(roots.Where(IsValid)));

    // Called under the settings lock, from reading the latest list through replacing it.
    internal SearchRoot[] SaveChanges(SearchRoot[] previous, SearchRoot[] next, SearchRoot[] current)
    {
        var before = DistinctRoots(previous.Where(IsValid));
        var after = DistinctRoots(next.Where(IsValid));
        var merged = current.SequenceEqual(before) ? after : Merge(current, before, after);
        if (!current.SequenceEqual(merged)) Save(merged);
        return merged;
    }

    private static SearchRoot[] Merge(SearchRoot[] current, SearchRoot[] before, SearchRoot[] after)
    {
        var original = before.ToDictionary(root => root.Path, StringComparer.Ordinal);
        var edited = after.ToDictionary(root => root.Path, StringComparer.Ordinal);
        var result = new List<SearchRoot>();
        foreach (var root in current)
        {
            var known = original.TryGetValue(root.Path, out var old);
            if (edited.TryGetValue(root.Path, out var local)) result.Add(local != old ? local : root);
            else if (!known) result.Add(root);
        }

        var present = result.Select(root => root.Path).ToHashSet(StringComparer.Ordinal);
        result.AddRange(after.Where(root => !original.ContainsKey(root.Path) && !present.Contains(root.Path)));
        var previousOrder = before.Where(root => edited.ContainsKey(root.Path)).Select(root => root.Path);
        var nextOrder = after.Where(root => original.ContainsKey(root.Path)).Select(root => root.Path);
        if (!previousOrder.SequenceEqual(nextOrder))
        {
            // Reorder local entries in their slots. Other instances' additions retain their relative positions.
            var byPath = result.ToDictionary(root => root.Path, StringComparer.Ordinal);
            var reordered = new Queue<SearchRoot>(after.Where(root => byPath.ContainsKey(root.Path)).Select(root => byPath[root.Path]));
            for (var i = 0; i < result.Count; i++)
            {
                if (edited.ContainsKey(result[i].Path)) result[i] = reordered.Dequeue();
            }
        }
        return result.ToArray();
    }
}
