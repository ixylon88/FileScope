using DuplicateFinder.Core.Models;
using FileScope.Core.Models;

namespace DuplicateFinder.Tests;

public sealed partial class DuplicateTests
{
    [TestMethod]
    public async Task ExplorerSelectionRecursesOnlyIntoSelectedFoldersAndHashesOnlySizePeers()
    {
        var selected = Put("1", "a & b Ω.bin", "match");
        var sibling = Put("1", "unselected.bin", "match");
        var copy = Put(Path.Combine("2", "sub"), "copy.bin", "match");
        var unique = Put("3", "unique.bin", "unique size");
        var missing = Path.Combine(_dir, "missing");
        var paths = new[] { selected, unique, copy, Path.Combine(_dir, "2"), selected, missing };
        var scan = await ScanAsync(roots: Array.ConvertAll(paths, SearchRoot.FromExplorer));
        CollectionAssert.AreEquivalent(new[] { selected, copy, unique }, scan.Files.Select(file => file.Path).ToArray());
        CollectionAssert.AreEquivalent(new[] { selected, copy }, scan.CandidateGroups.Single().Paths.ToArray());
        Assert.IsTrue(scan.Files.Where(f => f.Path != unique).All(f => f.Group > 0 && f.Root.Priority == 0));
        Assert.AreEqual(Path.GetDirectoryName(selected), scan.Files.Single(f => f.Path == selected).Root.Path);
        Assert.AreEqual(0, _facts.ReadCount(unique));
        Assert.AreEqual(0, _facts.ReadCount(sibling));
        Assert.AreEqual(missing, scan.Issues.Single().Path);
    }

    [TestMethod]
    [DataRow(RevocationMode.OfflineCache)]
    [DataRow(RevocationMode.Online)]
    public async Task OnlineStatusBelongsOnlyToTheRunningTrustCheck(RevocationMode mode)
    {
        const string member = "DuplicateFinder catalog membership regression fixture.";
        var first = Put("1", "a.txt", member);
        var second = Put("2", "b.txt", member);
        var unmatched = Put("3", "other.bin", "unrelated data");
        Put("4", "other-copy.bin", "unrelated data");
        WindowsTests.WriteLooseCatalog(Path.Combine(_dir, "2", "local.cat"));
        var progress = new Stages();
        var scan = await ScanAsync(options: Options with { Embedded = true, Catalogs = true, Revocation = mode }, progress: progress);
        var confirmed = scan.Files.Where(f => f.Group > 0).ToArray();
        Assert.HasCount(4, confirmed);
        foreach (var stage in new[] { ScanStage.Signature, ScanStage.Catalog })
        {
            if (stage == ScanStage.Catalog && !OperatingSystem.IsWindows()) continue;
            var updates = progress.Updates.Where(p => p.Stage == stage).ToArray();
            Assert.IsNotEmpty(updates);
            var checkedPaths = stage == ScanStage.Signature ? confirmed.Select(f => f.Path).ToArray()
                : confirmed.SelectMany(f => f.Catalogs!.Matches.Select(_ => f.Path)).ToArray();
            if (stage == ScanStage.Catalog)
            {
                CollectionAssert.AreEquivalent(new[] { first, second }, checkedPaths.Distinct().ToArray());
                Assert.IsFalse(updates.Any(p => p.Path == unmatched && p.OnlineRevocation));
            }
            var reported = updates.Where(p => p.OnlineRevocation).Select(p => p.Path).ToArray();
            CollectionAssert.AreEquivalent(mode == RevocationMode.Online ? checkedPaths : [], reported);
            Assert.IsFalse(updates[^1].OnlineRevocation);
        }
        Assert.IsFalse(progress.Updates.Any(p => p.OnlineRevocation && p.Stage is not (ScanStage.Signature or ScanStage.Catalog)));
    }
}
