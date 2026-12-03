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
    public void InvalidSettingsKeepTheExecutableSearchFoldersAndIndependentEditsAfterRestart()
    {
        var roots = new[] { Root("photos", 3) };
        var store = Store;
        store.Save(new Preferences { Roots = roots, Language = "de", Theme = AppTheme.Dark, Online = true,
            FileScopePath = "FileScope-test.exe", Catalogs = true });
        var rootsBytes = File.ReadAllBytes(RootsPath);
        var fields = JsonNode.Parse(File.ReadAllText(SettingsPath))!.AsObject();
        fields["PathAutoWidth"] = "invalid";
        fields["HashFormat"] = 12345;
        fields["SizeRange"] = new JsonObject { ["MinimumBytes"] = 20, ["MaximumBytes"] = 10 };
        fields["FutureOption"] = new JsonObject { ["Version"] = 42 };
        var original = fields.ToJsonString();
        File.WriteAllText(SettingsPath, original);

        var opened = store.Load();
        Assert.IsTrue(opened.PathAutoWidth && opened.Online);
        Assert.AreEqual(new Preferences().HashFormat, opened.HashFormat);
        Assert.AreEqual(default, opened.SizeRange);
        Assert.AreEqual(("de", AppTheme.Dark, "FileScope-test.exe"), (opened.Language, opened.Theme, opened.FileScopePath));
        CollectionAssert.AreEqual(roots, opened.Roots);
        Assert.AreEqual(original, File.ReadAllText(SettingsPath));

        Store.SaveChanges(opened, opened with { Catalogs = false });
        var placement = new WindowPreferences(1080, 720, false);
        store.SaveChanges(opened, opened with { MainWindow = placement });
        var restarted = Store.Load();
        Assert.IsTrue(restarted.Online && restarted.PathAutoWidth);
        Assert.IsFalse(restarted.Catalogs);
        Assert.AreEqual(("de", AppTheme.Dark, "FileScope-test.exe", placement),
            (restarted.Language, restarted.Theme, restarted.FileScopePath, restarted.MainWindow));
        CollectionAssert.AreEqual(rootsBytes, File.ReadAllBytes(RootsPath));
        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!.AsObject();
        Assert.IsFalse(saved.ContainsKey("PathAutoWidth") || saved.ContainsKey("SizeRange") || saved.ContainsKey("HashFormat"));
        Assert.AreEqual(42, saved["FutureOption"]!["Version"]!.GetValue<int>());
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
    [DataRow("{")]
    [DataRow("null")]
    [DataRow("{\"Roots\":null}")]
    public void DamagedUndoPreservesTheReadablePairAndAllowsEditsAndFactoryReset(string damaged)
    {
        var store = Store;
        var original = new Preferences { Roots = [Root("archive", 8)], Theme = AppTheme.Dark };
        store.Save(original);
        var undo = SettingsPath + ".undo";
        File.WriteAllText(undo, damaged);
        var bytes = File.ReadAllBytes(undo);

        var loaded = store.Load();
        Assert.AreEqual(original.Theme, loaded.Theme);
        CollectionAssert.AreEqual(original.Roots, loaded.Roots);
        Assert.IsNotNull(store.DamagedBackupPath);
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(store.DamagedBackupPath));
        Assert.IsFalse(File.Exists(undo));

        var edited = loaded with { Roots = [Root("photos", 3)], Online = true };
        store.SaveChanges(loaded, edited);
        Assert.IsTrue(Store.Load().Online);
        CollectionAssert.AreEqual(edited.Roots, Store.Load().Roots);
        store.Save(new Preferences());
        Assert.IsFalse(Store.Load().Online);
        Assert.IsEmpty(Store.Load().Roots);
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(store.DamagedBackupPath));
        var restarted = Store;
        Assert.IsEmpty(restarted.Load().Roots);
        Assert.IsNull(restarted.DamagedBackupPath);
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public void LockedDamagedUndoAllowsReadingAndDefersMigrationUntilItCanBePreserved()
    {
        var store = Store;
        var roots = new[] { Root("legacy", 4) };
        var legacy = JsonSerializer.Serialize(new { Theme = AppTheme.Dark, Roots = roots });
        File.WriteAllText(SettingsPath, legacy);
        var undo = SettingsPath + ".undo";
        File.WriteAllText(undo, "{");

        using (File.Open(undo, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var loaded = store.Load();
            CollectionAssert.AreEqual(roots, loaded.Roots);
            Assert.AreEqual(AppTheme.Dark, loaded.Theme);
            Assert.AreEqual(undo, store.DamagedBackupPath);
            Assert.AreEqual(legacy, File.ReadAllText(SettingsPath));
            Assert.IsFalse(File.Exists(RootsPath));
            Assert.Throws<IOException>(() => store.Save(new Preferences()));
        }

        CollectionAssert.AreEqual(roots, store.Load().Roots);
        Assert.IsTrue(File.Exists(RootsPath));
        Assert.IsNotNull(store.DamagedBackupPath);
        Assert.AreEqual("{", File.ReadAllText(store.DamagedBackupPath));
        Assert.IsFalse(File.Exists(undo));
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public void ValidUndoStillSuppliesTheOriginalPairWhileRollbackIsBlocked()
    {
        var store = Store;
        var original = new Preferences { Roots = [Root("previous", 7)], Online = true };
        store.Save(original);
        var undo = SettingsPath + ".undo";
        var backup = new SettingsFileTransaction.Backup(File.ReadAllBytes(SettingsPath), File.ReadAllBytes(RootsPath));
        File.WriteAllText(undo, JsonSerializer.Serialize(backup));
        File.WriteAllText(SettingsPath, "{}");
        File.WriteAllText(RootsPath, "[]");

        using (File.Open(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var loaded = store.Load();
            Assert.IsTrue(loaded.Online);
            CollectionAssert.AreEqual(original.Roots, loaded.Roots);
            Assert.IsNull(store.DamagedBackupPath);
            Assert.IsTrue(File.Exists(undo));
            Assert.AreEqual("[]", File.ReadAllText(RootsPath));
        }

        Assert.IsTrue(store.Load().Online);
        Assert.IsFalse(File.Exists(undo));
        CollectionAssert.AreEqual(original.Roots, Store.Load().Roots);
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
