using DuplicateFinder.Core.Abstractions;
using DuplicateFinder.Core.Models;
using DuplicateFinder.Core.Services;
using FileScope.TestSupport;

namespace DuplicateFinder.Tests;

public sealed partial class DuplicateTests
{
    [TestMethod]
    [DataRow(10_000)]
    [DataRow(100_000)]
    public async Task RescanningLargeListingsReadsOnlyFilesThatNowHaveSizePeers(int fileCount)
    {
        var original = Put("archive", "original", "same");
        var copy = Put("incoming", "copy", "same");
        var other = Put("incoming", "other", "else");
        var archive = new SearchRoot(Path.GetDirectoryName(original)!, 10);
        var incoming = new SearchRoot(Path.GetDirectoryName(copy)!, 1);
        var checksums = new CountingChecksums();
        var facts = new ListingWithSingles(_facts, archive.Path, fileCount - 3);
        var scanner = new DuplicateScanner(facts, checksums, new UnexpectedInspections());

        // These are independent full scans on the same instance.
        var first = await scanner.ScanAsync([archive], Options);
        Assert.IsEmpty(first.Issues);
        Assert.HasCount(fileCount - 2, first.Files);
        Assert.IsTrue(first.Files.All(file => file.Diagnostic == null && file.Group == 0 && file.Hashes.Count == 0));
        Assert.IsEmpty(first.CandidateGroups);
        Assert.IsEmpty(checksums.Bytes);
        Assert.IsEmpty(_facts.Reads);
        Assert.AreEqual(0, _facts.ReadCount(original));
        var single = first.Files.Single(file => file.Path == original);

        var progress = new Stages();
        var second = await scanner.ScanAsync([incoming, archive], Options, progress);
        Assert.IsEmpty(second.Issues);
        Assert.HasCount(fileCount, second.Files);
        Assert.IsTrue(second.Files.All(file => file.Diagnostic == null));
        var peers = new[] { original, copy, other };
        CollectionAssert.AreEquivalent(peers, progress.Paths(ScanStage.Metadata));
        Assert.AreSame(progress.Groups, second.CandidateGroups);
        var candidates = second.CandidateGroups.Single();
        Assert.AreEqual(4L, candidates.SizeInBytes);
        CollectionAssert.AreEquivalent(peers, candidates.Paths.ToArray());
        CollectionAssert.AreEquivalent(peers, checksums.Bytes.Keys.ToArray());
        Assert.IsTrue(checksums.Bytes.Values.All(bytes => bytes == 4));
        CollectionAssert.AreEquivalent(new[] { original, copy }, _facts.StreamReads);
        var matches = second.Files.Where(file => file.Group > 0).ToArray();
        CollectionAssert.AreEquivalent(new[] { original, copy }, matches.Select(file => file.Path).ToArray());
        Assert.AreEqual(matches[0].Group, matches[1].Group);
        var item = CleanupPlan.Create(second.Files).Items.Single();
        Assert.AreEqual((original, copy), (item.Keeper!.Path, item.File.Path));

        Assert.AreEqual(0, single.Group);
        Assert.IsEmpty(single.Hashes);
        Assert.IsEmpty(first.CandidateGroups);
    }

    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, false)]
    [DataRow(true, true)]
    [DataRow(false, true)]
    public async Task OverlappingRootsCountHardLinksOnceButKeepTheSameIdOnAnotherVolume(bool listIds, bool separateCopy)
    {
        // The nested root owns the alias even though its parent has the highest priority.
        var alias = Put("archive/photos", "alias", "same");
        var link = Put("backup", "link", "same");
        var parent = new SearchRoot(Path.Combine(_dir, "archive"), 10);
        var nested = new SearchRoot(Path.GetDirectoryName(alias)!, 2);
        var backup = new SearchRoot(Path.GetDirectoryName(link)!, 6);
        var id = Guid.NewGuid();
        _facts.ListIds = listIds;
        _facts.Keys[alias] = _facts.Keys[link] = new(1, id);
        _facts.Links[alias] = _facts.Links[link] = 2;
        var copy = separateCopy ? Put("archive", "copy", "same") : null;
        if (copy != null) _facts.Keys[copy] = new(2, id);

        var checksums = new CountingChecksums();
        var scan = await ScanAsync(checksums, roots: [nested, backup, parent]);
        Assert.IsEmpty(scan.Issues);
        CollectionAssert.AreEquivalent(new[] { parent.Path, nested.Path, backup.Path }, _facts.ListedDirectories);
        Assert.IsTrue(scan.Files.All(file => file.Diagnostic == null));
        var winner = scan.Files.Single(file => file.Path == link);
        Assert.AreEqual(backup, winner.Root);
        Assert.IsEmpty(CleanupPlan.Create(scan.Files).Items);
        if (copy == null)
        {
            Assert.HasCount(1, scan.Files);
            Assert.AreEqual(0, winner.Group);
            Assert.IsEmpty(scan.CandidateGroups);
            Assert.IsEmpty(checksums.Bytes);
            Assert.IsEmpty(_facts.Reads);
            return;
        }

        Assert.HasCount(2, scan.Files);
        Assert.IsTrue(winner.IsHardLink);
        Assert.IsGreaterThan(0, winner.Group);
        Assert.AreEqual(winner.Group, scan.Files.Single(file => file.Path == copy).Group);
        CollectionAssert.AreEquivalent(new[] { link, copy }, scan.CandidateGroups.Single().Paths.ToArray());
        CollectionAssert.AreEquivalent(new[] { link, copy }, checksums.Bytes.Keys.ToArray());
    }

    [TestMethod]
    public async Task ReplacingALowerPriorityCopyWithDifferentBytesKeepsTheTwoArchiveMatches()
    {
        var original = Put("first", "original", "same");
        var backup = Put("second", "backup", "same");
        var download = Put("downloads", "copy", "same");
        SearchRoot[] roots = [new(Path.GetDirectoryName(original)!, 10), new(Path.GetDirectoryName(backup)!, 10),
            new(Path.GetDirectoryName(download)!, 1)];
        var checksums = new CountingChecksums();
        var scanner = new DuplicateScanner(_facts, checksums, new UnexpectedInspections());
        var before = await scanner.ScanAsync(roots, Options);
        Assert.IsEmpty(before.Issues);
        Assert.HasCount(3, before.Files);
        var previous = CleanupPlan.Create(before.Files).Items.Single().File;
        Assert.AreEqual(download, previous.Path);
        Assert.IsTrue(before.Files.All(file => file.Group == previous.Group && file.Group > 0));

        // Model a new file at the same path with unchanged length and timestamp.
        await TestDirectory.RetrySharingViolationAsync(() => File.WriteAllText(download, "else"));
        _facts.Keys[download] = new(1, Guid.NewGuid());
        checksums.Bytes.Clear();
        var after = await scanner.ScanAsync(roots, Options);

        Assert.IsEmpty(after.Issues);
        Assert.HasCount(3, after.Files);
        Assert.IsTrue(after.Files.All(file => file.Diagnostic == null));
        CollectionAssert.AreEquivalent(new[] { original, backup, download }, checksums.Bytes.Keys.ToArray());
        var replacement = after.Files.Single(file => file.Path == download);
        Assert.AreNotEqual(previous.Stamp!.Key, replacement.Stamp!.Key);
        Assert.AreEqual(0, replacement.Group);
        var group = after.Files.Single(file => file.Path == original).Group;
        Assert.IsGreaterThan(0, group);
        Assert.AreEqual(group, after.Files.Single(file => file.Path == backup).Group);
        Assert.IsEmpty(CleanupPlan.Create(after.Files).Items);
        Assert.AreSame(previous, CleanupPlan.Create(before.Files).Items.Single().File);
    }

    [TestMethod]
    [DataRow(ScanStage.Search, 0)]
    [DataRow(ScanStage.Metadata, 0)]
    [DataRow(ScanStage.Hash, 1)]
    [DataRow(ScanStage.GroupHashes, 3)]
    public async Task CancellingAnActiveScanReleasesReadersAndAllowsACleanRetry(string stage, int hashed)
    {
        var first = Put("archive", "original", "same");
        var second = Put("inbox", "copy", "same");
        var third = Put("inbox", "other", "else");
        SearchRoot[] roots = [new(Path.GetDirectoryName(first)!, 10), new(Path.GetDirectoryName(second)!, 1)];
        var checksums = new CountingChecksums();
        var scanner = new DuplicateScanner(_facts, checksums, new UnexpectedInspections());
        using var stop = new CancellationTokenSource();
        var progress = new Stages(update =>
        {
            if (update.Stage != stage) return;
            if ((stage is ScanStage.Search or ScanStage.Metadata) && update.Completed == 0) return;
            if (stage == ScanStage.Hash && update.FileFraction != 1) return;
            stop.Cancel();
        });

        await Assert.ThrowsAsync<OperationCanceledException>(() => scanner.ScanAsync(roots, Options, progress, stop.Token));
        Assert.IsTrue(stop.IsCancellationRequested);
        Assert.HasCount(hashed, checksums.Bytes);
        Assert.IsEmpty(_facts.Reads.Where(input => input.CanRead));
        Assert.IsEmpty(_facts.StreamReads);
        Assert.IsEmpty(progress.Paths(ScanStage.Compare));

        checksums.Bytes.Clear();
        var retry = await scanner.ScanAsync(roots, Options);
        Assert.IsEmpty(retry.Issues);
        Assert.HasCount(3, retry.Files);
        Assert.IsTrue(retry.Files.All(file => file.Diagnostic == null));
        CollectionAssert.AreEquivalent(new[] { first, second, third }, checksums.Bytes.Keys.ToArray());
        Assert.AreEqual(0, retry.Files.Single(file => file.Path == third).Group);
        var item = CleanupPlan.Create(retry.Files).Items.Single();
        Assert.AreEqual((first, second), (item.Keeper!.Path, item.File.Path));
        Assert.IsEmpty(_facts.Reads.Where(input => input.CanRead));
    }

    // Only the three real files can share a length. All other entries exist
    // solely in the directory listing and must never require a file handle.
    private sealed class ListingWithSingles(Facts facts, string archive, int count) : IFileFacts
    {
        public IEnumerable<ListedEntry> ListDirectory(string directory)
        {
            foreach (var entry in facts.ListDirectory(directory)) yield return entry;
            if (directory != archive) yield break;
            for (var i = 0; i < count; i++)
            {
                yield return new(Path.Combine(directory, $"single-{i}"), FileAttributes.Normal,
                    new(default, i + 5L, DateTime.UnixEpoch, 0, null));
            }
        }

        public FileStamp ReadMetadata(string path) => facts.ReadMetadata(path);
        public FileStamp Read(FileStream file) => facts.Read(file);
        public IReadOnlyList<NamedStream> Streams(FileStream file) => facts.Streams(file);
    }
}
