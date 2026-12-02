using System.Text.Json;
using System.Text.Json.Nodes;
using DuplicateFinder.App.Services;
using DuplicateFinder.Core.Models;
using FileScope.TestSupport;

namespace DuplicateFinder.Tests;

[TestClass]
public sealed class SearchRootSettingsTests
{
    private readonly string _folder = Directory.CreateTempSubdirectory("DuplicateFinder-settings-").FullName;
    private string SettingsPath => Path.Combine(_folder, "settings.json");
    private string RootsPath => Path.Combine(_folder, "search-roots.json");
    private SettingsStore Store => new(SettingsPath);
    private SearchRoot Root(string name, int priority = 0) => new(Path.Combine(_folder, name), priority);

    [TestCleanup]
    public Task Cleanup() => TestDirectory.DeleteAsync(_folder);

    [TestMethod]
    public void MigrationRetainsGeneralOptionsUnknownFieldsAndValidOrderedRoots()
    {
        var archive = Root("Archive", 6);
        var offline = new SearchRoot(OperatingSystem.IsWindows() ? @"\\offline-server\archive" : Root("offline").Path, -3);
        var exe = Path.Combine(_folder, "FileScope.App.exe");
        var entries = new JsonArray(null, JsonValue.Create("bad"), new JsonObject { ["Path"] = "relative" },
            JsonSerializer.SerializeToNode(archive), new JsonObject { ["Path"] = archive.Path, ["Priority"] = "bad" },
            JsonSerializer.SerializeToNode(offline), JsonSerializer.SerializeToNode(archive with { Priority = 1 }));
        var old = new JsonObject { ["Roots"] = entries, ["Language"] = "de", ["FileScopePath"] = exe, ["PathAutoWidth"] = false, ["Future"] = 42 };
        File.WriteAllText(SettingsPath, old.ToJsonString());

        var settings = Store.Load();
        CollectionAssert.AreEqual(new[] { archive, offline }, settings.Roots);
        Assert.AreEqual(("de", exe, false), (settings.Language, settings.FileScopePath, settings.PathAutoWidth));
        old.Remove("Roots");
        Assert.IsTrue(JsonNode.DeepEquals(old, JsonNode.Parse(File.ReadAllText(SettingsPath))));
        CollectionAssert.AreEqual(settings.Roots, JsonSerializer.Deserialize<SearchRoot[]>(File.ReadAllText(RootsPath)));
        CollectionAssert.AreEqual(settings.Roots, Store.Load().Roots);
    }

    [TestMethod]
    public void FailedMigrationKeepsLegacyRootsAndExistingSeparateListWinsOnRetry()
    {
        var original = new[] { Root("kept", 2) };
        var legacy = JsonSerializer.Serialize(new { Roots = original, Theme = AppTheme.Dark });
        File.WriteAllText(SettingsPath, legacy);
        Directory.CreateDirectory(RootsPath);
        CollectionAssert.AreEqual(original, Store.Load().Roots);
        Assert.AreEqual(legacy, File.ReadAllText(SettingsPath));

        Directory.Delete(RootsPath);
        File.WriteAllText(RootsPath, "[]");
        Assert.IsEmpty(Store.Load().Roots);
        Assert.IsFalse(JsonNode.Parse(File.ReadAllText(SettingsPath))!.AsObject().ContainsKey("Roots"));
        Assert.AreEqual(AppTheme.Dark, Store.Load().Theme);
    }

    [TestMethod]
    public void IndependentFilesSurviveDamagedJsonAndUnrelatedEdits()
    {
        var root = Root("unmounted", 4);
        Store.Save(new Preferences { Roots = [root], FileScopePath = "saved executable" });
        File.WriteAllText(RootsPath, "[broken");
        var opened = Store.Load();
        Assert.AreEqual("saved executable", opened.FileScopePath);
        Assert.IsEmpty(opened.Roots);
        Store.SaveChanges(opened, opened with { PathAutoWidth = false });
        Assert.AreEqual("[broken", File.ReadAllText(RootsPath));
        Assert.IsFalse(Store.Load().PathAutoWidth);

        File.WriteAllText(SettingsPath, "{broken");
        File.WriteAllText(RootsPath, JsonSerializer.Serialize(new[] { root }));
        var onlyFolders = Store.Load();
        CollectionAssert.AreEqual(new[] { root }, onlyFolders.Roots);
        Store.SaveChanges(onlyFolders, onlyFolders with { Roots = [root with { Priority = 9 }] });
        Assert.AreEqual("{broken", File.ReadAllText(SettingsPath));
        Assert.AreEqual(9, Store.Load().Roots.Single().Priority);
    }

    [TestMethod]
    public void ConcurrentFolderEditsMergeAdditionsRemovalsAndPriorities()
    {
        var a = Root("A", 1);
        var b = Root("B", 2);
        var c = Root("C", 3);
        var d = Root("D", 4);
        var e = Root("E", 5);
        Store.Save(new Preferences { Roots = [a, b, c] });
        var first = Store.Load();
        var second = Store.Load();
        Store.SaveChanges(first, first with { Roots = [b, c with { Priority = 13 }, d], Theme = AppTheme.Dark });
        var result = Store.SaveChanges(second, second with { Roots = [a with { Priority = 99 }, b with { Priority = 12 }, c, e] });
        var expected = new[] { b with { Priority = 12 }, c with { Priority = 13 }, d, e };
        CollectionAssert.AreEqual(expected, result.Roots);
        CollectionAssert.AreEqual(expected, Store.Load().Roots);
        Assert.AreEqual(AppTheme.Dark, Store.Load().Theme);

        var beforeReorder = Store.Load();
        var extra = Root("new");
        Store.SaveChanges(beforeReorder, beforeReorder with { Roots = [.. expected, extra] });
        var reversed = expected.Reverse().ToArray();
        var reordered = Store.SaveChanges(beforeReorder, beforeReorder with { Roots = reversed });
        CollectionAssert.AreEqual(reversed.Append(extra).ToArray(), reordered.Roots);

        Store.Save(new Preferences());
        Store.SaveChanges(second, second with { PathAutoWidth = false });
        Assert.IsEmpty(Store.Load().Roots);
    }

    [TestMethod]
    public async Task SimultaneousFirstRunFolderAdditionsAllSurviveAsync()
    {
        var additions = Enumerable.Range(0, 8).Select(i => Root("folder-" + i)).ToArray();
        var original = Store.Load();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writers = additions.Select(async root =>
        {
            await gate.Task;
            Store.SaveChanges(original, original with { Roots = [root] });
        }).ToArray();
        gate.SetResult();
        await Task.WhenAll(writers);
        CollectionAssert.AreEquivalent(additions, Store.Load().Roots);
    }

    [TestMethod]
    public void RestartRestoresBothFilesAfterAnInterruptedSave()
    {
        var original = new Preferences { Roots = [Root("original", 8)], Theme = AppTheme.Dark };
        Store.Save(original);
        var settings = File.ReadAllBytes(SettingsPath);
        var roots = File.ReadAllBytes(RootsPath);
        var transaction = new SettingsFileTransaction(SettingsPath, RootsPath);
        Assert.Throws<IOException>(() => transaction.Save(() =>
        {
            File.WriteAllText(RootsPath, "[]");
            throw new IOException("Second destination is unavailable.");
        }));
        CollectionAssert.AreEqual(roots, File.ReadAllBytes(RootsPath));

        File.WriteAllText(SettingsPath + ".undo", JsonSerializer.Serialize(new SettingsFileTransaction.Backup(settings, roots)));
        File.WriteAllText(RootsPath, "[]");
        File.WriteAllText(SettingsPath, "{}");

        var restored = Store.Load();
        Assert.AreEqual(original.Theme, restored.Theme);
        CollectionAssert.AreEqual(original.Roots, restored.Roots);
        CollectionAssert.AreEqual(settings, File.ReadAllBytes(SettingsPath));
        CollectionAssert.AreEqual(roots, File.ReadAllBytes(RootsPath));
        Assert.IsFalse(File.Exists(SettingsPath + ".undo"));
    }
}
