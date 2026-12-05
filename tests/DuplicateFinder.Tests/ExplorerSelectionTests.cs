using DuplicateFinder.Core.Models;
using DuplicateFinder.Core.Services;
using FileScope.Core.Models;

namespace DuplicateFinder.Tests;

public sealed partial class DuplicateTests
{
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ExplorerFolderAndFileShareOneDirectoryStampRegardlessOfSelectionOrder(bool fileFirst)
    {
        var path = Put("archive/photos", "only.bin", "unique");
        var folder = SearchRoot.FromExplorer(Path.Combine(_dir, "archive"));
        var file = SearchRoot.FromExplorer(path);
        var progress = new Stages();
        var checksums = new CountingChecksums();
        var scan = await ScanAsync(checksums, roots: fileFirst ? [file, folder, file] : [folder, file, file], progress: progress);

        Assert.IsEmpty(scan.Issues);
        var row = scan.Files.Single();
        Assert.AreEqual(path, row.Path);
        Assert.AreEqual(folder.Path, row.Root.Path);
        Assert.AreEqual(_facts.Keys[path], row.Stamp!.Key);
        Assert.AreEqual(1, progress.Updates.Last(update => update.Stage == ScanStage.Search).Completed);
        CollectionAssert.AreEquivalent(new[] { folder.Path, Path.GetDirectoryName(path)! }, _facts.ListedDirectories);
        Assert.IsEmpty(checksums.Bytes);
        Assert.AreEqual(0, _facts.ReadCount(path));

        var bin = new Bin();
        Assert.IsTrue(new CleanupService(bin, _facts).Execute([new(row, null)]).Single().Moved);
        CollectionAssert.AreEqual(new[] { path }, bin.Paths);
    }

    [TestMethod]
    public async Task LooseExplorerFilesShareOneParentListingWithoutSearchingSiblings()
    {
        var one = Put("selected", "one", "short");
        var two = Put("selected", "two", "different size");
        Put("selected", "unselected", "short");
        Put("selected/nested", "unselected", "short");
        var checksums = new CountingChecksums();
        var progress = new Stages();
        var scan = await ScanAsync(checksums, progress: progress,
            roots: Array.ConvertAll(new[] { one, two, one }, SearchRoot.FromExplorer));

        Assert.IsEmpty(scan.Issues);
        CollectionAssert.AreEquivalent(new[] { one, two }, scan.Files.Select(file => file.Path).ToArray());
        CollectionAssert.AreEqual(new[] { Path.GetDirectoryName(one)! }, _facts.ListedDirectories);
        Assert.AreEqual(2, progress.Updates.Last(update => update.Stage == ScanStage.Search).Completed);
        Assert.IsTrue(scan.Files.All(file => file.Stamp!.Key == _facts.Keys[file.Path] && _facts.ReadCount(file.Path) == 0));
        Assert.IsEmpty(checksums.Bytes);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task AnExplorerFileWithoutADirectoryIdentityRemainsAvailableForDisplay(bool listingDenied)
    {
        var path = Put("selected", "single", "safe");
        _facts.ListIds = false;
        if (listingDenied) _facts.Unlistable.Add(Path.GetDirectoryName(path)!);
        var scan = await ScanAsync(roots: [SearchRoot.FromExplorer(path)]);
        var row = scan.Files.Single();

        Assert.IsEmpty(scan.Issues);
        Assert.AreEqual(4L, row.Size);
        Assert.AreEqual(Guid.Empty, row.Stamp!.Key.Id);
        Assert.IsEmpty(row.Hashes);
        var bin = new Bin();
        Assert.IsFalse(new CleanupService(bin, _facts).Execute([new(row, null)]).Single().Moved);
        Assert.IsEmpty(bin.Paths);
        Assert.AreEqual(0, _facts.ReadCount(path));
    }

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
