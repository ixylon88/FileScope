using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using DuplicateFinder.App.Presentation;
using DuplicateFinder.Core.Models;
using FileScope.Core.Models;

namespace DuplicateFinder.App.Services;

public sealed record Preferences
{
    [JsonIgnore]
    public SearchRoot[] Roots { get; init; } = [];
    public string Language { get; init; } = LocalizationService.Instance.Culture.Name;
    public AppTheme Theme { get; init; }
    public HashFormat HashFormat { get; init; } = HashFormat.HexUpper;
    public bool PathAutoWidth { get; init; } = true;
    public bool CloseCandidateOverviewAfterScan { get; init; } = true;
    public string? FileScopePath { get; init; }
    public WindowPreferences? MainWindow { get; init; }
    public WindowPreferences? OptionsWindow { get; init; }
    public WindowPreferences? AboutWindow { get; init; }
    public WindowPreferences? ShortcutsWindow { get; init; }
    [JsonConverter(typeof(HashSelectionConverter))]
    public ChecksumAlgorithm[] Hashes { get; init; } = [ChecksumAlgorithm.SHA256];
    public bool Embedded { get; init; } = true;
    public bool Catalogs { get; init; } = true;
    public bool Online { get; init; }
    public FileSizeRange SizeRange { get; init; }
    public FileSizeUnit MinimumSizeUnit { get; init; } = FileSizeUnit.Bytes;
    public FileSizeUnit MaximumSizeUnit { get; init; } = FileSizeUnit.Bytes;

    [JsonIgnore]
    public SearchOptions Search => new(Hashes, Embedded, Catalogs, Online ? RevocationMode.Online : RevocationMode.OfflineCache)
    {
        SizeRange = SizeRange
    };
}

internal sealed class HashSelectionConverter : JsonConverter<ChecksumAlgorithm[]>
{
    public override bool HandleNull => true;

    public override ChecksumAlgorithm[] Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var selected = new HashSet<ChecksumAlgorithm>();
        if (document.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var id))
                    selected.Add((ChecksumAlgorithm)id);
            }
        }
        return SearchOptions.ComparisonHashes(selected);
    }

    public override void Write(Utf8JsonWriter writer, ChecksumAlgorithm[] value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value, options);
}

public sealed class SettingsStore
{
    private readonly string _path;
    private readonly SearchRootStore _roots;
    private readonly SettingsFileTransaction _transaction;

    public SettingsStore() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DuplicateFinder", "settings.json"))
    { }

    internal SettingsStore(string path)
    {
        _path = Path.GetFullPath(path);
        var rootsPath = Path.Combine(Path.GetDirectoryName(_path)!, "search-roots.json");
        _roots = new SearchRootStore(rootsPath);
        _transaction = new SettingsFileTransaction(_path, rootsPath);
    }

    internal string? DamagedBackupPath => _transaction.DamagedBackupPath;

    public Preferences Load()
    {
        try { return JsonSettingsFile.WithWriter(_path, LoadLocked); }
        catch (Exception ex) when (IsReadError(ex)) { return new(); }
    }

    private Preferences LoadLocked(string path)
    {
        if (_transaction.Pending(reading: true) is { } backup)
        {
            try { _transaction.Restore(backup); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A locked destination can delay rollback. Readers still see the complete old pair.
                var old = ParseBackup(backup.Settings) as JsonObject;
                var entries = backup.Roots == null ? old?[nameof(Preferences.Roots)] : ParseBackup(backup.Roots);
                return ReadPreferences(old) with { Roots = SearchRootStore.ReadEntries(entries) };
            }
        }

        JsonObject? document = null;
        try { document = JsonSettingsFile.ReadObject(path); }
        catch (Exception ex) when (IsReadError(ex)) { /* The separate search roots can still be loaded. */ }

        var settings = ReadPreferences(document);
        var legacy = document?.ContainsKey(nameof(Preferences.Roots)) == true;
        var roots = legacy ? SearchRootStore.ReadEntries(document![nameof(Preferences.Roots)]) : [];
        try
        {
            var stored = _roots.Load();
            roots = stored ?? roots;
            if (legacy && !_transaction.HasUnarchivedDamage) FinishMigration(document!, roots, stored != null);
        }
        catch (Exception ex) when (IsReadError(ex)) { /* Keep the last readable list and retry migration on a later access. */ }
        return settings with { Roots = roots };
    }

    private static JsonNode? ParseBackup(byte[]? bytes)
    {
        if (bytes == null) return null;
        try
        {
            using var input = new MemoryStream(bytes);
            return JsonNode.Parse(input);
        }
        catch (JsonException) { return null; }
    }

    private static Preferences ReadPreferences(JsonObject? document)
    {
        try
        {
            var settings = document?.Deserialize<Preferences>();
            if (settings == null || !IsUsable(settings)) return new();
            return Enum.IsDefined(settings.HashFormat) ? settings : settings with { HashFormat = HashFormat.HexUpper };
        }
        catch (Exception ex) when (IsReadError(ex)) { return new(); }
    }

    private void FinishMigration(JsonObject document, SearchRoot[] roots, bool alreadyStored)
    {
        if (!alreadyStored) _roots.Save(roots);
        document.Remove(nameof(Preferences.Roots));
        JsonSettingsFile.Save(_path, document);
    }

    public void Save(Preferences settings) => JsonSettingsFile.WithWriter(_path, path =>
    {
        RecoverInterruptedSave();
        _transaction.Save(() =>
        {
            _roots.Save(settings.Roots);
            JsonSettingsFile.Save(path, settings);
        });
        return settings;
    });

    internal SearchRoot[] LoadSearchRoots() => JsonSettingsFile.WithWriter(_path, path =>
    {
        RecoverInterruptedSave();
        return ReadSearchRoots(path);
    });

    public Preferences SaveChanges(Preferences previous, Preferences next) => SaveChanges(previous, next, refreshUnchangedRoots: false);

    internal Preferences SaveChanges(Preferences previous, Preferences next, bool refreshUnchangedRoots) => JsonSettingsFile.WithWriter(_path, path =>
    {
        RecoverInterruptedSave();
        if (previous.Roots.SequenceEqual(next.Roots))
        {
            // An Explorer window can return to folders edited by another instance while this dialog was open.
            var result = refreshUnchangedRoots ? next with { Roots = ReadSearchRoots(path) } : next;
            if (EditedPreferences(path, previous, next) is { } general) JsonSettingsFile.Save(path, general);
            return result;
        }

        var current = ReadSearchRoots(path, allowRepair: true);
        Preferences SaveFolders() => next with { Roots = _roots.SaveChanges(previous.Roots, next.Roots, current) };
        if (JsonNode.DeepEquals(JsonSerializer.SerializeToNode(previous), JsonSerializer.SerializeToNode(next))) return SaveFolders();

        var changes = EditedPreferences(path, previous, next)!;
        var saved = next;
        _transaction.Save(() =>
        {
            saved = SaveFolders();
            changes.Remove(nameof(Preferences.Roots));
            JsonSettingsFile.Save(path, changes);
        });
        return saved;
    });

    private SearchRoot[] ReadSearchRoots(string path, bool allowRepair = false)
    {
        try { if (_roots.Load() is { } stored) return stored; }
        catch (JsonException) when (allowRepair) { /* A confirmed edit can repair an unreadable list. */ }

        var document = JsonSettingsFile.ReadObject(path);
        if (document?.TryGetPropertyValue(nameof(Preferences.Roots), out var entries) != true) return [];
        var roots = SearchRootStore.ReadEntries(entries);
        FinishMigration(document, roots, false);
        return roots;
    }

    private static JsonObject? EditedPreferences(string path, Preferences previous, Preferences next)
    {
        var document = JsonSettingsFile.ReadObject(path);
        var general = JsonSettingsFile.MergeChanges(document, previous, next, valid: IsUsable);
        // Repairing an unrelated invalid preference must also preserve an unfinished migration.
        if (general != null && general != document && document?.TryGetPropertyValue(nameof(Preferences.Roots), out var legacy) == true)
            general[nameof(Preferences.Roots)] = legacy?.DeepClone();
        return general;
    }

    private void RecoverInterruptedSave()
    {
        if (_transaction.Pending() is { } pending) _transaction.Restore(pending);
    }

    private static bool IsReadError(Exception ex) => ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException;

    private static bool IsUsable(Preferences settings) => settings.Hashes != null
        && LocalizationService.Instance.Languages.Any(l => l.CultureName == settings.Language) && Enum.IsDefined(settings.Theme)
        && Enum.IsDefined(settings.MinimumSizeUnit) && Enum.IsDefined(settings.MaximumSizeUnit);
}
