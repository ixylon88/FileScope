#:property PublishAot=false
// Run with the pinned SDK so Windows PowerShell and pwsh use the same ZIP writer.
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

if (args is ["pack", var root, var product, var runtime, var mode])
{
    var (publish, objects, zipPath) = Locations(root, product, runtime, mode);
    var files = PublishedFiles(publish, product, mode);
    var inputs = BuildInputs(objects, product);
    Directory.CreateDirectory(Path.GetDirectoryName(zipPath)!);
    var digest = WriteArchive(publish, files, zipPath);
    WriteRecord(zipPath + ".files.sha256", files.Select(entry => $"{entry.Value}  {entry.Key}"));
    WriteRecord(zipPath + ".inputs.txt", inputs);
    WriteRecord(zipPath + ".sha256", [$"{digest}  {Path.GetFileName(zipPath)}"]);
    Console.WriteLine($"Packaged {files.Count} files | {digest}  {zipPath}");
}
else if (args is ["compare", var first, var second, var rid])
{
    foreach (var app in new[] { "FileScope", "DuplicateFinder" })
    {
        foreach (var variant in new[] { "framework-dependent", "self-contained" })
        {
            var (firstPublish, _, firstZip) = Locations(first, app, rid, variant);
            var (secondPublish, _, secondZip) = Locations(second, app, rid, variant);
            var name = Path.GetFileName(firstZip);
            CompareRecords(name, firstZip + ".inputs.txt", secondZip + ".inputs.txt");
            var left = PublishedFiles(firstPublish, app, variant);
            var right = PublishedFiles(secondPublish, app, variant);
            CompareFiles(name, left, right);
            CompareRecords(name, firstZip + ".files.sha256", secondZip + ".files.sha256");
            var digest = Digest(firstZip);
            var other = Digest(secondZip);
            if (digest != other) throw new InvalidDataException($"{name} differs: {digest} / {other}");
            foreach (var zip in new[] { firstZip, secondZip })
            {
                if (File.ReadAllText(zip + ".sha256") != $"{digest}  {name}\n")
                    throw new InvalidDataException($"Invalid checksum for {zip}");
            }
            Console.WriteLine($"Identical | {left.Count} files | {digest}  {name}");
        }
    }
}
else if (args is ["test"])
{
    TestArchive();
}
else
{
    throw new ArgumentException("Expected pack <root> <app> <rid> <mode>, compare <first> <second> <rid> or test.");
}

static (string Publish, string Objects, string Zip) Locations(string root, string app, string rid, string mode)
{
    var variant = mode == "self-contained" ? rid + "_self-contained" : rid;
    var output = Path.Combine(root, "artifacts");
    return (Path.Combine(output, "publish", app, variant), Path.Combine(output, "restore", app, variant, "obj"),
        Path.Combine(output, "packages", $"{app}-{rid}-{mode}.zip"));
}

static void WriteRecord(string path, IEnumerable<string> lines) =>
    File.WriteAllText(path, string.Join('\n', lines) + "\n", new UTF8Encoding(false));

static string Digest(string path)
{
    using var file = File.OpenRead(path);
    return Convert.ToHexStringLower(SHA256.HashData(file));
}

static SortedDictionary<string, string> Inventory(string folder)
{
    var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
    foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
    {
        var relative = Path.GetRelativePath(folder, file).Replace('\\', '/');
        files.Add(relative, Digest(file));
    }
    return files;
}

static SortedDictionary<string, string> PublishedFiles(string folder, string app, string mode)
{
    var files = Inventory(folder);
    // Two incomplete builds must not pass merely because they omitted the same files.
    string[] required = ["LICENSE", $"{app}.App.exe", $"{app}.App.dll", $"{app}.App.deps.json",
        $"{app}.App.runtimeconfig.json", $"{app}.Core.dll", "FileScope.Core.dll", "FileScope.Contracts.dll",
        "FileScope.Presentation.dll", "FileScope.UI.dll", $"de/{app}.App.resources.dll", $"zh-Hans/{app}.App.resources.dll",
        "de/FileScope.UI.resources.dll", "zh-Hans/FileScope.UI.resources.dll"];
    foreach (var file in required)
    {
        if (!files.ContainsKey(file) || new FileInfo(Path.Combine(folder, file)).Length == 0)
            throw new InvalidDataException($"Missing or empty {file} in {folder}");
    }
    if (files.ContainsKey("coreclr.dll") != (mode == "self-contained"))
        throw new InvalidDataException($"Unexpected runtime contents in {folder}");
    return files;
}

static SortedSet<string> BuildInputs(string objects, string app)
{
    // Keep path-dependent NuGet JSON, host details and verification records out of the product.
    var records = new SortedSet<string>(StringComparer.Ordinal);
    foreach (var path in Directory.EnumerateFiles(objects, "project.assets.json", SearchOption.AllDirectories))
    {
        using var assets = JsonDocument.Parse(File.ReadAllBytes(path));
        foreach (var library in assets.RootElement.GetProperty("libraries").EnumerateObject())
        {
            if (library.Value.TryGetProperty("sha512", out var hash))
                records.Add($"NuGet {library.Name} {hash.GetString()}");
        }
    }
    if (records.Count == 0) throw new InvalidDataException($"Missing NuGet input hashes in {objects}");
    // The pinned SDK can still run the ZIP writer on a later installed runtime patch.
    var writer = typeof(ZipArchive).Assembly.Location;
    var native = Path.Combine(Path.GetDirectoryName(writer)!, "System.IO.Compression.Native.dll");
    records.Add($"Writer .NET {Environment.Version} {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}");
    records.Add($"Writer {Path.GetFileName(writer)} {Digest(writer)}");
    if (File.Exists(native)) records.Add($"Writer {Path.GetFileName(native)} {Digest(native)}");
    foreach (var assembly in new[] { "FileScope.UI", $"{app}.App" })
    {
        var resource = assembly + ".g.resources";
        var file = Directory.EnumerateFiles(objects, resource, SearchOption.AllDirectories).Single();
        if (new FileInfo(file).Length == 0) throw new InvalidDataException($"Empty {file}");
        records.Add($"WPF {resource} {Digest(file)}");
    }
    return records;
}

static string WriteArchive(string folder, SortedDictionary<string, string> files, string path)
{
    var temporary = path + ".tmp";
    try
    {
        using (var stream = File.Create(temporary))
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, false, Encoding.UTF8))
        {
            foreach (var name in files.Keys)
            {
                var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
                entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                entry.ExternalAttributes = 0;
                using var input = File.OpenRead(Path.Combine(folder, name));
                using var destination = entry.Open();
                input.CopyTo(destination);
            }
        }

        // Re-read the actual compressed output before replacing an older archive.
        using (var archive = ZipFile.OpenRead(temporary))
        {
            if (!archive.Entries.Select(e => e.FullName).SequenceEqual(files.Keys, StringComparer.Ordinal))
                throw new InvalidDataException($"Unexpected ZIP entries in {temporary}");
            foreach (var entry in archive.Entries)
            {
                using var stream = entry.Open();
                if (Convert.ToHexStringLower(SHA256.HashData(stream)) != files[entry.FullName])
                    throw new InvalidDataException($"ZIP entry differs from its source: {entry.FullName}");
            }
        }
        var digest = Digest(temporary);
        File.Move(temporary, path, overwrite: true);
        return digest;
    }
    finally { File.Delete(temporary); }
}

static void CompareRecords(string name, string first, string second)
{
    var a = File.ReadAllLines(first);
    var b = File.ReadAllLines(second);
    if (a.SequenceEqual(b, StringComparer.Ordinal)) return;
    var changes = a.Except(b, StringComparer.Ordinal).Concat(b.Except(a, StringComparer.Ordinal));
    throw new InvalidDataException($"{name} | {Path.GetFileName(first)} differs:\n{string.Join('\n', changes.Take(16))}");
}

static void CompareFiles(string name, SortedDictionary<string, string> first, SortedDictionary<string, string> second)
{
    var differences = new List<string>();
    foreach (var file in first.Keys.Union(second.Keys, StringComparer.Ordinal))
    {
        var a = first.GetValueOrDefault(file, "missing");
        var b = second.GetValueOrDefault(file, "missing");
        if (a != b) differences.Add($"{file}: {a} / {b}");
    }
    if (differences.Count > 0) throw new InvalidDataException($"{name} differs:\n{string.Join('\n', differences)}");
}

static void TestArchive()
{
    var temp = Directory.CreateTempSubdirectory();
    try
    {
        var a = temp.CreateSubdirectory("a").FullName;
        var b = temp.CreateSubdirectory("second checkout").FullName;
        string[] paths = ["z.txt", "A/file with spaces.txt", "de/\u00e4.txt", "empty"];
        foreach (var folder in new[] { a, b })
        {
            foreach (var relative in folder == a ? paths : paths.Reverse())
            {
                var path = Path.Combine(folder, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, relative == "empty" ? "" : relative);
                File.SetLastWriteTimeUtc(path, DateTime.UnixEpoch.AddYears(folder == a ? 30 : 50));
            }
        }
        var left = Inventory(a);
        var right = Inventory(b);
        CompareFiles("fixture", left, right);
        var first = WriteArchive(a, left, Path.Combine(temp.FullName, "a.zip"));
        var second = WriteArchive(b, right, Path.Combine(temp.FullName, "b.zip"));
        if (first != second) throw new InvalidDataException("Archive depends on source order, path or time.");
        File.AppendAllText(Path.Combine(b, paths[0]), "!");
        ExpectDifference(() => CompareFiles("fixture", left, Inventory(b)));
        File.Delete(Path.Combine(b, paths[0]));
        ExpectDifference(() => CompareFiles("fixture", left, Inventory(b)));
        ExpectDifference(() => CompareFiles("fixture", Inventory(b), left));
        ExpectDifference(() => PublishedFiles(a, "FileScope", "framework-dependent"));
        Console.WriteLine("Package checks passed: order, paths, timestamps, Unicode, empty files, changes, omissions and extras.");
    }
    finally { temp.Delete(true); }

    static void ExpectDifference(Action check)
    {
        try { check(); }
        catch (InvalidDataException) { return; }
        throw new InvalidDataException("A mismatched fixture passed verification.");
    }
}
