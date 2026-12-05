using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FileScope.Shared.Infrastructure;

public static class JsonSettingsFile
{
    public static FileStream OpenRead(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);

    public static void Save<T>(string path, T settings, JsonSerializerOptions? options = null) =>
        WithWriter(path, destination => Write(destination, output => JsonSerializer.Serialize(output, settings, options)));

    public static void SaveBytes(string path, byte[] contents) =>
        WithWriter(path, destination => Write(destination, output => output.Write(contents)));

    /// <summary>Applies only local changes to the current file. Lists, ranges and window placements are each one setting.</summary>
    public static void SaveChanges<T>(string path, T previous, T next, JsonSerializerOptions? options = null,
        string? independentMembersOf = null, Predicate<T>? valid = null)
    {
        WithWriter(path, destination =>
        {
            var merged = MergeChanges(ReadObject(destination), previous, next, options, independentMembersOf, valid);
            if (merged != null) Write(destination, output => JsonSerializer.Serialize(output, merged, options));
        });
    }

    public static JsonObject? ReadObject(string path, bool ignoreInvalidDocument = true)
    {
        try
        {
            using var input = OpenRead(path);
            var root = ReadDocument(input);
            if (root == null) return null;
            return root as JsonObject ?? throw new JsonException("Expected a settings object.");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (JsonException) when (ignoreInvalidDocument) { return null; }
    }

    public static JsonNode? ReadDocument(Stream input)
    {
        using var reader = new StreamReader(input, leaveOpen: true);
        return ToNode(JsonElement.Parse(reader.ReadToEnd()));

        // Match the serializer's last-value-wins rule before the settings are edited as a JsonObject.
        static JsonNode? ToNode(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Array)
                return new JsonArray(element.EnumerateArray().Select(ToNode).ToArray());
            if (element.ValueKind != JsonValueKind.Object) return JsonValue.Create(element);
            var fields = new JsonObject();
            foreach (var property in element.EnumerateObject()) fields[property.Name] = ToNode(property.Value);
            return fields;
        }
    }

    public static T ReadSettings<T>(JsonObject document, string? independentMembersOf = null, Predicate<T>? valid = null)
    {
        ReadableSettings(document, null, independentMembersOf, valid, out var settings);
        return settings;
    }

    /// <summary>Returns the updated document or null when the current document needs no write.</summary>
    public static JsonObject? MergeChanges<T>(JsonObject? current, T previous, T next, JsonSerializerOptions? options = null,
        string? independentMembersOf = null, Predicate<T>? valid = null)
    {
        var after = JsonSerializer.SerializeToNode(next, options)!.AsObject();
        if (current == null) return after;

        var readable = ReadableSettings(current, options, independentMembersOf, valid, out _);
        var before = JsonSerializer.SerializeToNode(previous, options)!.AsObject();
        return ApplyChanges(readable, before, after, independentMembersOf) || readable != current ? readable : null;
    }

    private static JsonObject ReadableSettings<T>(JsonObject document, JsonSerializerOptions? options,
        string? independentMembersOf, Predicate<T>? valid, out T settings)
    {
        if (TryRead(document, out var parsed))
        {
            settings = parsed;
            return document;
        }

        // On a damaged field, use the same converters and defaults as a normal load. Unknown keys survive.
        var recovered = new JsonObject();
        foreach (var (name, value) in document)
        {
            if (name == independentMembersOf && value is JsonObject members)
            {
                var group = new JsonObject();
                recovered[name] = group;
                foreach (var member in members) KeepIfReadable(group, member.Key, member.Value);
            }
            else
            {
                KeepIfReadable(recovered, name, value);
            }
        }

        settings = recovered.Deserialize<T>(options)!;
        return recovered;

        void KeepIfReadable(JsonObject group, string name, JsonNode? value)
        {
            group[name] = value?.DeepClone();
            if (!TryRead(recovered, out _)) group.Remove(name);
        }

        bool TryRead(JsonObject fields, [NotNullWhen(true)] out T? result)
        {
            try
            {
                result = fields.Deserialize<T>(options);
                return result != null && (valid == null || valid(result));
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException)
            {
                result = default;
                return false;
            }
        }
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
    private static void WithWriter(string path, Action<string> write) =>
        WithWriter(path, destination => { write(destination); return true; });

    public static T WithWriter<T>(string path, Func<string, T> write)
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
        try { return write(destination); }
        finally { mutex.ReleaseMutex(); }
    }

    /// <summary>Replaces the settings file only after the complete JSON has been written and closed.</summary>
    private static void Write(string destination, Action<Stream> write)
    {
        var directory = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(directory);

        var temporary = Path.Combine(directory, $".settings-{Guid.NewGuid():N}.tmp");
        var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (output)
            {
                write(output);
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
