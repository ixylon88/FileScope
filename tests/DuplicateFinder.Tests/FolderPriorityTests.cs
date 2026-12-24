using System.Text.Json;
using DuplicateFinder.App.Services;
using DuplicateFinder.Core.Models;
using DuplicateFinder.Core.Services;

namespace DuplicateFinder.Tests;

public sealed partial class DuplicateTests
{
    [TestMethod]
    public void TheNearestExplicitFolderWinsUntilTheNextSearchRoot()
    {
        var root = new SearchRoot(_dir, 5);
        var family = new SearchRoot(Path.Combine(_dir, "family"), 9);
        var nested = new SearchRoot(Path.Combine(family.Path, "nested"), 2);
        var fixedValue = new SearchRoot(Path.Combine(family.Path, "cameras"), 5);
        var rules = new FolderPriorities([root with { Priority = 99 }, family, fixedValue], [root with { Priority = 8 }]);

        Assert.AreEqual(8, rules.Resolve(new(Path.Combine(_dir, "direct"), root)).Priority);
        Assert.AreEqual(8, rules.Resolve(new(Path.Combine(_dir, "family-old", "copy"), root)).Priority);
        Assert.AreEqual(8, rules.Resolve(new(Path.Combine(_dir, "Family", "copy"), root)).Priority);
        Assert.AreEqual(family, rules.Resolve(new(Path.Combine(family.Path, "trip", "copy"), root)));
        Assert.AreEqual(fixedValue, rules.Resolve(new(Path.Combine(fixedValue.Path, "year", "copy"), root)));
        Assert.AreEqual(nested, rules.Resolve(new(Path.Combine(nested.Path, "trip", "copy"), nested)));
        Assert.AreEqual(5, root.Priority);
    }

    [TestMethod]
    [DataRow(CleanupRule.AllStreams)]
    [DataRow(CleanupRule.MainStreamOnly)]
    public async Task ReweightingReversesThePlanAndTheFinalGuardHonorsTheSurvivingTiedKeeper(CleanupRule rule)
    {
        var old = Put("old", "copy", "same");
        var first = Put("pictures/a", "copy", "same");
        var second = Put("pictures/b", "copy", "same");
        var scan = await ScanAsync(roots: [new(_dir, 1), new(Path.GetDirectoryName(old)!, 9)]);
        var directoryReads = _facts.ListedDirectories.Count;
        var fileReads = _facts.Reads.Count;
        Assert.HasCount(2, CleanupPlan.Create(scan.Files, rule: rule).Items);

        var changes = new[] { new SearchRoot(Path.Combine(_dir, "pictures"), 10) };
        var rules = new FolderPriorities(changes);
        var item = CleanupPlan.Create(scan.Files, rule: rule, priorities: rules).Items.Single();
        Assert.AreEqual(old, item.File.Path);
        Assert.AreEqual(9, item.File.Root.Priority);
        Assert.AreEqual(1, item.Keeper!.Root.Priority);
        Assert.HasCount(directoryReads, _facts.ListedDirectories);
        Assert.HasCount(fileReads, _facts.Reads);

        // A later edit to the source array cannot change an approved plan.
        changes[0] = changes[0] with { Priority = -100 };
        _facts.Missing.Add(item.Keeper.Path);
        var bin = new Bin();
        var result = new CleanupService(bin, _facts).Execute([item]).Single();
        Assert.IsTrue(result.Moved, result.Reason);
        Assert.AreEqual(old, bin.Paths.Single());
        Assert.AreEqual(item.Keeper.Path, result.MissingCopies.Single());
        Assert.IsTrue(File.Exists(first) && File.Exists(second));
    }

    [TestMethod]
    public async Task AReplacementUnderTheNewTopFolderStillFailsVerification()
    {
        var first = Put("a", "keep", "same");
        Put("b", "copy", "same");
        var scan = await ScanAsync(roots: [new(_dir, 1)]);
        var rules = new FolderPriorities([new(Path.GetDirectoryName(first)!, 2)]);
        var item = CleanupPlan.Create(scan.Files, priorities: rules).Items.Single();
        Assert.AreEqual(first, item.Keeper!.Path);
        _facts.Keys[first] = new(1, Guid.NewGuid());
        var bin = new Bin();
        var result = new CleanupService(bin, _facts).Execute([item]).Single();
        Assert.IsFalse(result.Moved);
        Assert.IsEmpty(bin.Paths);
    }

    [TestMethod]
    [DataRow(CleanupRule.AllStreams)]
    [DataRow(CleanupRule.MainStreamOnly)]
    public async Task ReweightingKeepsTiesAndRespectsEachStreamVariantOutsideTheFilter(CleanupRule rule)
    {
        var first = Put("masters/a", "first", "same");
        var second = Put("masters/b", "second", "same");
        var alternate = Put("archive", "alternate", "same");
        var download = Put("downloads", "download", "same");
        WriteStream(first, "one");
        WriteStream(second, "one");
        WriteStream(alternate, "two");
        WriteStream(download, "two");
        var scan = await ScanAsync(roots: [new(_dir, 0)], options: Options with { SizeRange = new(4, 4) });
        var weights = new FolderPriorities([new(Path.Combine(_dir, "masters"), 10), new(Path.Combine(_dir, "archive"), 7)]);

        var all = CleanupPlan.Create(scan.Files, rule: rule, priorities: weights);
        var visible = CleanupPlan.Create(scan.Files, file => file.Path == download, rule, weights);
        var item = visible.Items.Single();
        Assert.AreEqual(download, item.File.Path);
        Assert.AreSame(all.Items[0].Keeper, item.Keeper);
        if (rule == CleanupRule.AllStreams)
        {
            Assert.HasCount(1, all.Items);
            Assert.AreEqual(alternate, item.Keeper!.Path);
        }
        else
        {
            CollectionAssert.AreEqual(new[] { download, alternate }, all.Items.Select(entry => entry.File.Path).ToArray());
            CollectionAssert.AreEquivalent(new[] { first, second },
                new[] { item.Keeper!.Path, item.AlternateKeepers.Span[0].Path });
        }
    }

    [TestMethod]
    public async Task ReplacingTheNewKeeperAtTheLastHandoffPreventsRecycling()
    {
        var keeper = Put("keep", "photo", "same");
        var candidate = Put("other", "copy", "same");
        var scan = await ScanAsync(roots: [new(_dir, 0)]);
        var weights = new FolderPriorities([new(Path.GetDirectoryName(keeper)!, 1)]);
        var item = CleanupPlan.Create(scan.Files, priorities: weights).Items.Single();
        Assert.AreEqual(candidate, item.File.Path);
        var reachedHandoff = false;
        var bin = new Bin(beforeValidate: () =>
        {
            reachedHandoff = true;
            _facts.Keys[keeper] = new(1, Guid.NewGuid());
        });

        var result = new CleanupService(bin, _facts).Execute([item]).Single();
        Assert.IsTrue(reachedHandoff);
        Assert.IsFalse(result.Moved);
        Assert.AreEqual(keeper, result.ChangedCopies.Single());
        Assert.IsEmpty(bin.Paths);
    }

    [TestMethod]
    public void ProfileExportCannotReplaceSettingsSearchRootsOrTheAutomaticProfile()
    {
        var settings = Path.Combine(_dir, "settings.json");
        var store = new SettingsStore(settings);
        store.Save(new Preferences { Roots = [new(_dir, 3)] });
        var profiles = store.FolderProfiles;
        var rules = new FolderPriorities([new(Path.Combine(_dir, "Photos"), 9)]);
        profiles.SaveAutomatic(FolderProfile.Empty, rules, true);

        foreach (var path in new[] { settings, Path.Combine(_dir, "search-roots.json"), profiles.AutomaticPath })
        {
            var before = File.ReadAllBytes(path);
            Assert.ThrowsExactly<IOException>(() => profiles.Export(path, FolderPriorities.Default));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(path));
        }
    }

    [TestMethod]
    public void ManualAndAutomaticProfilesKeepOnlyOverridesIncludingInactivePaths()
    {
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        var root = new SearchRoot(Path.Combine(_dir, "Pictures"), 5);
        store.Save(new Preferences { Roots = [root] });
        var profiles = store.FolderProfiles;
        var manual = Path.Combine(_dir, "trip.json");
        var child = new SearchRoot(Path.Combine(root.Path, "Trip"), 5);
        var missing = new SearchRoot(Path.Combine(_dir, "Removed", "Other"), 0);
        var priorities = new FolderPriorities([child, missing], [root]);
        profiles.Export(manual, priorities);
        CollectionAssert.AreEquivalent(new[] { child, missing }, FolderProfileStore.Read(manual).Folders);
        Assert.IsFalse(File.Exists(profiles.AutomaticPath));

        var saved = profiles.SaveAutomatic(FolderProfile.Empty, priorities, true);
        var file = new FoundFile(Path.Combine(child.Path, "photo.jpg"), root with { Priority = 8 });
        Assert.AreEqual(child, profiles.ReadAutomatic().ForScan().Resolve(file));
        Assert.AreEqual(root, store.Load().Roots.Single());
        profiles.SaveAutomatic(saved, priorities, false);
        Assert.AreEqual(8, profiles.ReadAutomatic().ForScan().Resolve(file).Priority);
        CollectionAssert.AreEquivalent(new[] { child, missing }, profiles.ReadAutomatic().Folders);
        Assert.ThrowsExactly<IOException>(() => profiles.Export(profiles.AutomaticPath, priorities));
    }

    [TestMethod]
    public void StaleEditorsCannotOverwriteAProfileChangedByAnotherWindow()
    {
        var store = new FolderProfileStore(_dir);
        var previous = store.ReadAutomatic();
        var first = new FolderPriorities([new(Path.Combine(_dir, "A"), -1)]);
        var second = new FolderPriorities([new(Path.Combine(_dir, "B"), 2)]);
        store.SaveAutomatic(previous, first, true);
        Assert.ThrowsExactly<IOException>(() => store.SaveAutomatic(previous, second, true));
        Assert.AreEqual(-1, store.ReadAutomatic().Folders.Single().Priority);
    }

    [TestMethod]
    public void InvalidProfilesAreRejectedAsAWhole()
    {
        var manual = Path.Combine(_dir, "bad.json");
        var good = new SearchRoot(Path.Combine(_dir, "A"), -10);
        File.WriteAllText(manual, JsonSerializer.Serialize(new FolderProfile(1, [good, new("relative", 10)])));
        Assert.ThrowsExactly<JsonException>(() => FolderProfileStore.Read(manual));
        File.WriteAllText(manual, JsonSerializer.Serialize(new FolderProfile(1, [good, good])));
        Assert.ThrowsExactly<JsonException>(() => FolderProfileStore.Read(manual));
        File.WriteAllText(manual, JsonSerializer.Serialize(new FolderProfile(2, [good])));
        Assert.ThrowsExactly<JsonException>(() => FolderProfileStore.Read(manual));
        File.WriteAllText(manual, JsonSerializer.Serialize(new { Version = 1, Folders = new[] { new { good.Path } } }));
        Assert.Throws<JsonException>(() => FolderProfileStore.Read(manual));
    }
}
