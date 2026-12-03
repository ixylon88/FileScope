using System.Text.Json;
using System.Text.Json.Serialization;

namespace DuplicateFinder.App.Services;

// Both destinations are independently replaceable. While this undo file exists, the old pair is authoritative.
// All calls run under the settings.json writer lock, including startup recovery.
internal sealed class SettingsFileTransaction(string settingsPath, string rootsPath)
{
    private readonly string _undoPath = settingsPath + ".undo";
    internal sealed record Backup([property: JsonRequired] byte[]? Settings, [property: JsonRequired] byte[]? Roots);

    internal string? DamagedBackupPath { get; private set; }
    internal bool HasUnarchivedDamage { get; private set; }

    internal Backup? Pending(bool reading = false)
    {
        HasUnarchivedDamage = false;
        try
        {
            using var input = JsonSettingsFile.OpenRead(_undoPath);
            return JsonSerializer.Deserialize<Backup>(input) ?? throw new JsonException("Invalid settings recovery file.");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (JsonException)
        {
            // No valid rollback is possible. Preserve the original bytes before allowing any write.
            var archive = _undoPath + ".damaged-" + Guid.NewGuid().ToString("N") + ".bak";
            DamagedBackupPath = _undoPath;
            try
            {
                File.Move(_undoPath, archive);
                DamagedBackupPath = archive;
            }
            catch (Exception ex) when (reading && ex is IOException or UnauthorizedAccessException)
            {
                HasUnarchivedDamage = true;
            }
            return null;
        }
    }

    internal void Save(Action writeBoth)
    {
        var backup = new Backup(ReadBytes(settingsPath), ReadBytes(rootsPath));
        JsonSettingsFile.Save(_undoPath, backup);
        try
        {
            writeBoth();
            File.Delete(_undoPath);
        }
        catch
        {
            try { Restore(backup); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Retry on the next access. */ }
            throw;
        }
    }

    internal void Restore(Backup backup)
    {
        RestoreFile(settingsPath, backup.Settings);
        RestoreFile(rootsPath, backup.Roots);
        File.Delete(_undoPath);
    }

    private static byte[]? ReadBytes(string path)
    {
        try { return File.ReadAllBytes(path); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    private static void RestoreFile(string path, byte[]? original)
    {
        var current = ReadBytes(path);
        if (original == null)
        {
            if (current != null) File.Delete(path);
        }
        else if (current == null || !original.AsSpan().SequenceEqual(current))
        {
            JsonSettingsFile.SaveBytes(path, original);
        }
    }
}
