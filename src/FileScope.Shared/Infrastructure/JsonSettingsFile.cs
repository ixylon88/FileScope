using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FileScope.Shared.Infrastructure;

public static class JsonSettingsFile
{
    public static FileStream OpenRead(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);

    public static void Save<T>(string path, T settings, JsonSerializerOptions? options = null) =>
        WithWriter(path, destination => Write(destination, settings, options));

    /// <summary>Applies only local changes to the current file. Lists, ranges and window placements are each one setting.</summary>
    public static void SaveChanges<T>(string path, T previous, T next, JsonSerializerOptions? options = null,
        string? independentMembersOf = null, Predicate<T>? valid = null)
    {
        WithWriter(path, destination =>
        {
            JsonObject? current;
            try
            {
                using var reader = new StreamReader(OpenRead(destination));
                current = JsonNode.Parse(reader.ReadToEnd()) as JsonObject;
                if (current != null && (current.Deserialize<T>(options) is not { } value || valid?.Invoke(value) == false))
                    current = null;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or JsonException or ArgumentException)
            {
                current = null;
            }

            if (current == null)
            {
                Write(destination, next, options);
                return;
            }

            var before = JsonSerializer.SerializeToNode(previous, options)!.AsObject();
            var after = JsonSerializer.SerializeToNode(next, options)!.AsObject();
            if (ApplyChanges(current, before, after, independentMembersOf)) Write(destination, current, options);
        });
    }

    private static bool ApplyChanges(JsonObject current, JsonObject before, JsonObject after, string? independentMembersOf = null)
    {
        var changed = false;
        foreach (var (key, value) in after)
        {
            if (JsonNode.DeepEquals(before[key], value)) continue;
            if (key == independentMembersOf && before[key] is JsonObject oldGroup && value is JsonObject newGroup)
            {
                if (current[key] is not JsonObject group) current[key] = group = new JsonObject();
                ApplyChanges(group, oldGroup, newGroup);
            }
            else
            {
                current[key] = value?.DeepClone();
            }
            changed = true;
        }
        return changed;
    }

    // All instances lock the same path across the entire read/merge/replace, including a factory reset.
    private static void WithWriter(string path, Action<string> write)
    {
        var destination = Path.GetFullPath(path);
        var key = OperatingSystem.IsWindows() ? destination.ToUpperInvariant() : destination;
        var name = "FileScope.Settings." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        using var mutex = new Mutex(false, name, new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = false });
        try
        {
            if (!mutex.WaitOne(TimeSpan.FromSeconds(3))) throw new IOException("The settings file is busy.");
        }
        catch (AbandonedMutexException) { /* The previous process exited. We own the mutex and the last complete file is readable. */ }
        try { write(destination); }
        finally { mutex.ReleaseMutex(); }
    }

    /// <summary>Replaces the settings file only after the complete JSON has been written and closed.</summary>
    private static void Write<T>(string destination, T settings, JsonSerializerOptions? options)
    {
        var directory = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(directory);

        var temporary = Path.Combine(directory, $".settings-{Guid.NewGuid():N}.tmp");
        var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (output)
            {
                JsonSerializer.Serialize(output, settings, options);
            }

            File.Move(temporary, destination, overwrite: true);
        }
        catch
        {
            // A cleanup failure must not hide the original save error.
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            throw;
        }
    }
}
