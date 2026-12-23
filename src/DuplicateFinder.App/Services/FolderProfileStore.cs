using System.Text.Json;
using DuplicateFinder.Core.Models;

namespace DuplicateFinder.App.Services;

// Keep profiles separate from search-roots.json. A profile can never add a scan target.
internal sealed record FolderProfile(int Version, SearchRoot[] Folders, bool Remember = false)
{
    internal static FolderProfile Empty { get; } = new(1, []);
    internal FolderPriorities ForScan() => Remember ? new(Folders) : FolderPriorities.Default;
}

internal sealed class FolderProfileStore(string directory)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false
    };

    internal string AutomaticPath { get; } = Path.Combine(directory, "folder-priorities.json");

    internal FolderProfile ReadAutomatic()
    {
        try { return Read(AutomaticPath); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return FolderProfile.Empty; }
    }

    internal static FolderProfile Read(string path)
    {
        using var stream = JsonSettingsFile.OpenRead(path);
        var profile = JsonSerializer.Deserialize<FolderProfile>(stream, Options);
        if (profile is not { Version: 1, Folders: not null }) throw new JsonException();
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var folder in profile.Folders)
        {
            if (string.IsNullOrWhiteSpace(folder?.Path) || !Path.IsPathFullyQualified(folder.Path) ||
                folder.Path != Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder.Path)) || !paths.Add(folder.Path))
            {
                throw new JsonException();
            }
        }
        return profile;
    }

    internal void Export(string path, FolderPriorities priorities)
    {
        if (string.Equals(Path.GetDirectoryName(path), directory, StringComparison.OrdinalIgnoreCase) &&
            new[] { "settings.json", "search-roots.json", "folder-priorities.json" }.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase))
        {
            throw new IOException(LocalizationService.Instance["ProfileReserved"]);
        }
        JsonSettingsFile.Save(path, Snapshot(priorities, false), Options);
    }

    private static FolderProfile Snapshot(FolderPriorities priorities, bool remember) =>
        new(1, priorities.Overrides.Values.OrderBy(folder => folder.Path, StringComparer.Ordinal).ToArray(), remember);

    // Check under the same writer lock used for atomic replacement. A second window must not
    // silently replace the first one's saved choices. Disabling reuse leaves the old file loadable.
    internal FolderProfile SaveAutomatic(FolderProfile previous, FolderPriorities priorities, bool remember)
    {
        var next = remember ? Snapshot(priorities, true) : previous with { Remember = false };
        if (Same(previous, next)) return previous;
        return JsonSettingsFile.WithWriter(AutomaticPath, path =>
        {
            if (!Same(previous, ReadAutomatic())) throw new IOException(LocalizationService.Instance["ProfileConflict"]);
            JsonSettingsFile.Save(path, next, Options);
            return next;
        });
    }

    private static bool Same(FolderProfile a, FolderProfile b) =>
        a.Remember == b.Remember && a.Folders.SequenceEqual(b.Folders);
}
