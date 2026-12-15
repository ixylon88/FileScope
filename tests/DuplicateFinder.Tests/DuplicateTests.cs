using System.Buffers.Binary;
using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json.Nodes;
using DuplicateFinder.App.Services;
using DuplicateFinder.Core.Abstractions;
using DuplicateFinder.Core.Files;
using DuplicateFinder.Core.Models;
using DuplicateFinder.Core.Services;
using FileScope.Core.Abstractions;
using FileScope.Core.Checksums;
using FileScope.Core.Signatures;
using FileScope.TestSupport;

namespace DuplicateFinder.Tests;

[TestClass]
public sealed partial class DuplicateTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("DuplicateFinder-tests-").FullName;
    private readonly Facts _facts = new();
    private static readonly SearchOptions Options = new([ChecksumAlgorithm.MD5, ChecksumAlgorithm.SHA512], false, false, RevocationMode.OfflineCache);

    [TestCleanup]
    public Task Cleanup() => TestDirectory.DeleteAsync(_dir);

    private string Put(string root, string name, string bytes)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_dir, root)).FullName;
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, bytes);
        return path;
    }

    private Task<ScanResult> ScanAsync(IChecksumService? service = null, SearchOptions? options = null,
        IProgress<ScanProgress>? progress = null, IReadOnlyList<SearchRoot>? roots = null, CancellationToken token = default)
    {
        roots ??= Directory.GetDirectories(_dir).Select(d => new SearchRoot(d, int.Parse(Path.GetFileName(d),
            System.Globalization.CultureInfo.InvariantCulture))).ToArray();
        var scanner = new DuplicateScanner(_facts, service ?? new StreamChecksumService(new ChecksumStrategyFactory()),
            new WindowsAuthenticodeInspector());
        return scanner.ScanAsync(roots, options ?? Options, progress, token);
    }

    [TestMethod]
    public void SavedHashIdsRoundTripAsTheSameAlgorithms()
    {
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, """{"Hashes":[0,1,2,3,4]}""");
        var store = new SettingsStore(path);
        var settings = store.Load();
        ChecksumAlgorithm[] expected =
            [ChecksumAlgorithm.MD5, ChecksumAlgorithm.SHA1, ChecksumAlgorithm.SHA256, ChecksumAlgorithm.SHA384, ChecksumAlgorithm.SHA512];
        CollectionAssert.AreEqual(expected, settings.Hashes);

        store.Save(settings with { Hashes = [ChecksumAlgorithm.SHA1, ChecksumAlgorithm.SHA256, ChecksumAlgorithm.SHA384] });
        var saved = JsonNode.Parse(File.ReadAllText(path))!["Hashes"]!.AsArray();
        int[] expectedIds = [1, 2, 3];
        CollectionAssert.AreEqual(expectedIds, saved.Select(node => node!.GetValue<int>()).ToArray());
    }

    [TestMethod]
    [DataRow("[0,999,4,0]", true)]
    [DataRow("[0,{\"future\":[1]},null,\"unknown\",4]", true)]
    [DataRow("[999]", false)]
    [DataRow("null", false)]
    [DataRow("{}", false)]
    public async Task DamagedHashSelectionStillFindsRealDuplicates(string hashes, bool hasOptionalHashes)
    {
        var original = Put("9", "original.bin", "same bytes");
        var copy = Put("1", "copy.bin", "same bytes");
        Put("1", "other.bin", "diff bytes");
        var path = Path.Combine(_dir, "settings.json");
        var store = new SettingsStore(path);
        store.Save(new Preferences
        {
            Roots = [new(Path.Combine(_dir, "9"), 9), new(Path.Combine(_dir, "1"), 1)],
            Language = "de", FileScopePath = "saved executable", Embedded = false, Catalogs = false
        });
        var document = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        document["Hashes"] = JsonNode.Parse(hashes);
        document["FutureOption"] = 42;
        File.WriteAllText(path, document.ToJsonString());

        var settings = store.Load();
        var scan = await ScanAsync(options: settings.Search, roots: settings.Roots);
        var group = scan.Files.Where(file => file.Group > 0).ToArray();
        CollectionAssert.AreEquivalent(new[] { original, copy }, group.Select(file => file.Path).ToArray());
        Assert.AreEqual(group[0].Group, group[1].Group);
        Assert.IsTrue(scan.Files.All(file => file.Diagnostic == null));
        var expected = hasOptionalHashes ? new[] { ChecksumAlgorithm.MD5, ChecksumAlgorithm.SHA256, ChecksumAlgorithm.SHA512 }
            : [ChecksumAlgorithm.SHA256];
        CollectionAssert.AreEquivalent(expected, group[0].Hashes.Keys.ToArray());
        Assert.AreEqual(("de", "saved executable", false, false), (settings.Language, settings.FileScopePath, settings.Embedded, settings.Catalogs));
        store.SaveChanges(settings, settings with { PathAutoWidth = false });
        Assert.AreEqual(42, JsonNode.Parse(File.ReadAllText(path))!["FutureOption"]!.GetValue<int>());
        Assert.AreEqual(settings.FileScopePath, store.Load().FileScopePath);
    }

    [TestMethod]
    public async Task DistinctSizesNeedOnlyDiscoveryEvenWithAllInspectionsEnabled()
    {
        var paths = new[] { Put("1", "empty", ""), Put("2", "one", "x"), Put("3", "single.cat", "catalog") };
        var progress = new Stages();
        var unused = new UnexpectedInspections();
        var scanner = new DuplicateScanner(_facts, unused, unused);
        var scan = await scanner.ScanAsync([new(_dir, 1)], Options with { Embedded = true, Catalogs = true }, progress);

        CollectionAssert.AreEquivalent(paths, scan.Files.Select(file => file.Path).ToArray());
        Assert.IsEmpty(scan.Issues);
        Assert.IsEmpty(_facts.Reads, "Intake of distinct sizes must not need a content reader.");
        Assert.IsEmpty(_facts.StreamReads);
        Assert.IsTrue(progress.Updates.All(update => update.Stage == "Search"));
        Assert.IsEmpty(CleanupPlan.Create(scan.Files).Items);

        foreach (var file in scan.Files)
        {
            Assert.AreEqual(0, _facts.ReadCount(file.Path));
            Assert.AreEqual(new FileInfo(file.Path).Length, file.Size);
            var name = file.Name;
            Assert.AreEqual(Path.GetFileName(file.Path), name);
            Assert.AreSame(name, file.Name);
            Assert.AreSame(ReadOnlyDictionary<ChecksumAlgorithm, string>.Empty, file.Hashes);
            Assert.AreEqual(SignatureResult.NotChecked, file.Embedded);
            Assert.IsNull(file.Catalogs);
            Assert.AreEqual(StreamComparison.Unmatched, file.Streams);
            Assert.IsNull(file.Diagnostic);
        }
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    [DataRow(false, DisplayName = "A locked file of unique size needs only its directory entry")]
    [DataRow(true, DisplayName = "A locked size peer rules out the remaining file before hashing")]
    public async Task NativeMetadataIntakeDoesNotRequireContentAccess(bool sameSizePeer)
    {
        var lockedPath = Put("1", "locked.bin", "abcd");
        if (sameSizePeer) Put("2", "peer.bin", "wxyz");
        using var held = File.Open(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var progress = new Stages();
        var scan = await new DuplicateScanner().ScanAsync([new(_dir, 1)],
            Options with { SizeRange = new(4, 4), Embedded = true, Catalogs = true }, progress);

        var locked = scan.Files.Single(file => file.Path == lockedPath);
        Assert.IsEmpty(scan.Issues);
        Assert.AreEqual(4L, locked.Size);
        Assert.IsNotNull(locked.ModifiedUtc);
        Assert.AreEqual(sameSizePeer, progress.Paths("Metadata").Contains(lockedPath));
        Assert.IsEmpty(progress.Paths("Hash"));
        Assert.IsTrue(scan.Files.All(file => file.Hashes.Count == 0));
        Assert.AreEqual(sameSizePeer, locked.Diagnostic != null);
        Assert.IsEmpty(locked.Hashes);
        Assert.IsEmpty(progress.Paths("Signature"));
        Assert.IsEmpty(progress.Paths("Catalog"));
        Assert.AreEqual(0, locked.Group);
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public async Task ManualRemovalOfASingleChecksTheDirectoryEntry(bool fromExplorer, bool replaced)
    {
        var path = Put("1", "one.bin", "abcd");
        var root = fromExplorer ? SearchRoot.FromExplorer(path) : new(_dir, 1);
        var entry = (await new DuplicateScanner().ScanAsync([root], Options)).Files.Single();
        if (replaced)
        {
            File.Move(path, path + ".old");
            File.WriteAllText(path, "wxyz");
            File.SetLastWriteTimeUtc(path, entry.ModifiedUtc!.Value);
        }

        var bin = new Bin();
        var result = new CleanupService(bin).Execute([new(entry, null)]).Single();
        Assert.AreEqual(!replaced, result.Moved, result.Reason);
        Assert.AreEqual(!replaced, bin.Paths.Contains(path));
        Assert.AreEqual(replaced ? "wxyz" : "abcd", File.ReadAllText(path));
    }

    [TestMethod]
    public async Task AProviderWithoutDirectoryIdsCanComparePeersAndPreservesAnUnverifiedSingle()
    {
        var single = Put("1", "single", "abc");
        Put("1", "copy", "abcd");
        Put("2", "keep", "abcd");
        _facts.ListIds = false;

        var scan = await ScanAsync();
        Assert.IsEmpty(scan.Issues);
        Assert.HasCount(1, CleanupPlan.Create(scan.Files).Items);
        var row = scan.Files.Single(file => file.Path == single);
        Assert.AreEqual(3L, row.Size);
        var bin = new Bin();
        Assert.IsFalse(new CleanupService(bin, _facts).Execute([new(row, null)]).Single().Moved);
        Assert.IsEmpty(bin.Paths);
        Assert.AreEqual(0, _facts.ReadCount(single));
    }

    [TestMethod]
    public async Task ASingleFilesExternalHardLinkIsCheckedOnlyWhenReadingItsDetails()
    {
        var path = Put("1", "single", "data");
        _facts.Links[path] = 2;
        var entry = (await ScanAsync()).Files.Single();
        Assert.AreEqual(0, _facts.ReadCount(path));
        Assert.IsTrue(entry.CheckHardLinkForDetails());
        Assert.IsTrue(entry.CheckHardLinkForDetails());
        Assert.AreEqual(1, _facts.ReadCount(path));
        Assert.IsEmpty(_facts.Reads);
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    public async Task ATemporaryHardLinkReadFailureCanBeRetriedAndEitherSuccessfulAnswerIsCached(int links)
    {
        var path = Put("9", "single", "data");
        _facts.Links[path] = (uint)links;
        var file = (await ScanAsync()).Files.Single();
        _facts.UnreadableSize.Add(path);
        Assert.IsFalse(file.CheckHardLinkForDetails());
        Assert.IsTrue(file.NeedsHardLinkCheck);
        Assert.AreEqual(1, _facts.ReadCount(path));

        _facts.UnreadableSize.Remove(path);
        Assert.AreEqual(links > 1, file.CheckHardLinkForDetails());
        Assert.IsFalse(file.NeedsHardLinkCheck);
        Assert.AreEqual(links > 1, file.CheckHardLinkForDetails());
        Assert.AreEqual(2, _facts.ReadCount(path));
        Assert.IsEmpty(_facts.Reads, "Only metadata was requested.");
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task NativeDirectoryListingReadsAllBatchesWithoutOpeningSingles()
    {
        var root = Directory.CreateDirectory(Path.Combine(_dir, "one"));
        Directory.CreateDirectory(Path.Combine(root.FullName, "empty"));
        var expected = new Dictionary<string, long>();
        for (var i = 0; i < 460; i++)
        {
            var path = Path.Combine(root.FullName, $"Größe-测试-different-directory-entries-{i:D3}.dat");
            using var file = File.Create(path);
            file.SetLength(i);
            expected.Add(path, i);
        }
        var progress = new Stages();
        var scan = await new DuplicateScanner().ScanAsync([new(root.FullName, 1)], Options, progress);
        Assert.IsEmpty(scan.Issues);
        Assert.HasCount(expected.Count, scan.Files);
        Assert.IsTrue(scan.Files.All(file => expected.Remove(file.Path, out var size) && file.Size == size));
        Assert.IsTrue(progress.Updates.All(update => update.Stage == "Search"));
    }

    [TestMethod]
    public async Task HashProgressOnlyReportsFilesWithAnotherCandidateOfTheSameSize()
    {
        var first = Put("1", "first", "ABC");
        var second = Put("2", "second", "XYZ");
        // Even a loose catalog (deliberately invalid here) is never indexed for an all-single scan.
        var single = Put("1", "single.cat", "longer");
        var progress = new Stages();
        var scanner = new DuplicateScanner(_facts, new StreamChecksumService(new ChecksumStrategyFactory()), new WindowsAuthenticodeInspector());
        var scan = await scanner.ScanAsync([new(Path.GetDirectoryName(first)!, 2), new(Path.GetDirectoryName(second)!, 1)], Options with { Embedded = true, Catalogs = true }, progress);

        Assert.IsEmpty(scan.Issues);
        CollectionAssert.AreEquivalent(new[] { first, second }, progress.Paths("Hash").Distinct().ToArray());
        Assert.IsTrue(progress.Updates.Where(p => p.Stage == "Hash").All(p => p.Total == 2));
        Assert.IsEmpty(progress.Paths("Compare"));
        Assert.IsEmpty(_facts.StreamReads);
        Assert.AreEqual(2, _facts.ReadCount(first));
        Assert.AreEqual(2, _facts.ReadCount(second));
        Assert.IsEmpty(progress.Paths("Signature"));
        Assert.IsEmpty(progress.Paths("Catalog"));
        Assert.IsEmpty(progress.Paths("CatalogIndex"));
        Assert.IsTrue(scan.Files.All(file => file.Embedded == SignatureResult.NotChecked && file.Catalogs == null));
        Assert.IsEmpty(scan.Files.Single(file => file.Path == single).Hashes);
        Assert.IsFalse(_facts.Reads.Any(file => file.Name == single));
        Assert.AreEqual(0, _facts.ReadCount(single), "A unique size needs only its directory entry.");
        CollectionAssert.AreEquivalent(new[] { first, second }, progress.Paths("Metadata"));
        Assert.IsLessThan(progress.Updates.FindIndex(update => update.Stage == "Metadata"),
            progress.Updates.FindLastIndex(update => update.Stage == "Search"), "Finish listing every root before opening candidates.");
        Assert.IsTrue(scan.Files.Where(file => file.Path != single).All(file => file.Hashes.Count == 3));
        Assert.IsTrue(scan.Files.All(file => file.Group == 0));
    }

    [TestMethod]
    public async Task SizeLimitsExcludeFilesBeforeAnalysisAndCleanup()
    {
        var admitted = new List<string>();
        var excluded = new List<string>();
        foreach (var size in Enumerable.Range(1, 5))
        {
            var contents = new string('x', size);
            var paths = size is >= 2 and <= 4 ? admitted : excluded;
            paths.Add(Put("9", "keep-" + contents, contents));
            paths.Add(Put("1", "copy-" + contents, contents));
        }

        // Directory metadata remains available while an unrelated file is held exclusively.
        using var locked = File.Open(excluded[0], FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var options = Options with { SizeRange = new(2, 4), Embedded = true };
        var scan = await ScanAsync(options: options);
        Assert.IsEmpty(scan.Issues);
        CollectionAssert.AreEquivalent(admitted, scan.Files.Select(f => f.Path).ToArray());
        Assert.IsTrue(scan.Files.All(f => f.Hashes.ContainsKey(ChecksumAlgorithm.SHA256) && f.Embedded != SignatureResult.NotChecked));
        Assert.IsTrue(excluded.All(path => _facts.ReadCount(path) == 0), "Out-of-range files should need no read handle.");

        var plan = CleanupPlan.Create(scan.Files);
        CollectionAssert.AreEquivalent(admitted.Where(path => Path.GetFileName(path).StartsWith("copy-", StringComparison.Ordinal)).ToArray(),
            plan.Items.Select(item => item.File.Path).ToArray());
    }

    [TestMethod]
    public async Task DiscoveryReportsSubfoldersAndRechecksCandidateSizeAtOpen()
    {
        var changed = Put("1/nested", "changed", "abc");
        var kept = Put("1/nested", "kept", "123");
        var excluded = Put("1/nested", "small", "x");
        var resized = false;

        var progress = new Stages(update =>
        {
            // The file qualified in the directory listing, but grows before its handle is opened.
            if (!resized && update.Stage == "Metadata" && update.Path == changed)
            {
                File.WriteAllText(changed, "larger");
                resized = true;
            }
        });

        var scanner = new DuplicateScanner(_facts, new StreamChecksumService(new ChecksumStrategyFactory()), new WindowsAuthenticodeInspector());
        var scan = await scanner.ScanAsync([new(_dir, 1)], Options with { SizeRange = new(3, 3) }, progress);

        Assert.IsTrue(resized);
        Assert.IsEmpty(scan.Issues);
        Assert.AreEqual(kept, scan.Files.Single().Path);
        Assert.AreEqual(1, _facts.ReadCount(changed));
        Assert.AreEqual(0, _facts.ReadCount(excluded));

        CollectionAssert.Contains(progress.Paths("Search"), Path.GetDirectoryName(changed)!);
        Assert.AreEqual(3, progress.Updates.Last(update => update.Stage == "Search").Completed);
        CollectionAssert.DoesNotContain(progress.Paths("Metadata"), excluded);
    }

    [TestMethod]
    public async Task EmptyFileAndOpenSizeLimitsWorkDuringDiscovery()
    {
        Put("1", "empty", "");
        Put("1", "one", "x");
        Put("1", "two", "xx");

        await Check(default, "empty", "one", "two");
        await Check(new(null, 0), "empty");
        await Check(new(1, null), "one", "two");
        await Check(new(1, 1), "one");
        await Check(new(3, null));

        async Task Check(FileSizeRange range, params string[] expected)
        {
            var scan = await ScanAsync(options: Options with { SizeRange = range });
            CollectionAssert.AreEquivalent(expected, scan.Files.Select(f => f.Name).ToArray());
        }
    }

    [TestMethod]
    public async Task UnknownSizeWithActiveRangeIsReportedOutsideResults()
    {
        var unknown = Put("1", "unknown", "file");
        _facts.UnreadableListingSize.Add(unknown);
        var unrestricted = await ScanAsync();
        Assert.IsNotNull(unrestricted.Files.Single().Diagnostic);

        var filtered = await ScanAsync(options: Options with { SizeRange = new(0, null) });
        Assert.IsEmpty(filtered.Files);
        Assert.AreEqual(unknown, filtered.Issues.Single().Path);
    }

    [TestMethod]
    public async Task AllHighestTiesSurviveEvenWhenFilteredOut()
    {
        Put("30", "master-a", "same");
        Put("30", "master-b", "same");
        var backup = Put("20", "backup", "same");
        var download = Put("10", "download", "same");
        var unique = Put("10", "only", "unique");
        var scan = await ScanAsync();

        var all = CleanupPlan.Create(scan.Files);
        var filtered = CleanupPlan.Create(scan.Files, f => f.Path == download);
        CollectionAssert.AreEqual(new[] { download, backup }, all.Items.Select(i => i.File.Path).ToArray());
        Assert.AreEqual(1, filtered.Groups);
        Assert.AreEqual(download, filtered.Items.Single().File.Path);
        Assert.AreEqual(30, filtered.Items.Single().Keeper!.Root.Priority);
        Assert.AreEqual(3, scan.Files.Single(f => f.Path == backup).Hashes.Count);
        Assert.IsEmpty(scan.Files.Single(f => f.Name == "only").Hashes);
        Assert.AreEqual(0, _facts.ReadCount(unique));
    }

    [TestMethod]
    public async Task PriorityIsLocalToEachGroupAndOverlappingRootsCountOnce()
    {
        var high = Put("40", "unrelated", "unique");
        var parent = Put("2", "a", "copy");
        var nested = Put("2/nested", "b", "copy");
        var scan = await ScanAsync(roots: [new(_dir, 1), new(Path.GetDirectoryName(parent)!, 2),
            new(Path.GetDirectoryName(nested)!, 5), new(Path.GetDirectoryName(high)!, 40)]);

        Assert.HasCount(3, scan.Files);
        var item = CleanupPlan.Create(scan.Files).Items.Single();
        Assert.AreEqual(parent, item.File.Path);
        Assert.AreEqual(nested, item.Keeper!.Path);
    }

    [TestMethod]
    public async Task HashCollisionsSplitIntoAllBinaryClasses()
    {
        Put("1", "a", "aaaa");
        Put("2", "b", "bbbb");
        Put("3", "c", "aaaa");
        Put("4", "d", "bbbb");
        Put("5", "e", "cccc");

        var scan = await ScanAsync(new Collision(), Options with { Embedded = true });
        Assert.IsTrue(scan.Files.Where(f => f.Group != 0).All(f => f.Embedded != SignatureResult.NotChecked));
        var single = scan.Files.Single(f => f.Name == "e");
        Assert.AreEqual(SignatureResult.NotChecked, single.Embedded);
        Assert.IsNull(single.Manifest);
        CollectionAssert.AreEquivalent(scan.Files.Where(f => f.Group != 0).Select(f => f.Path).ToArray(), _facts.StreamReads);
        var groups = scan.Files.ToDictionary(f => f.Name, f => f.Group);
        Assert.AreEqual(groups["a"], groups["c"]);
        Assert.AreEqual(groups["b"], groups["d"]);
        Assert.AreNotEqual(groups["a"], groups["b"]);
        Assert.AreEqual(0, groups["e"]);
        Assert.AreEqual(2, CleanupPlan.Create(scan.Files).Groups);
    }

    [TestMethod]
    public async Task AlternateStreamContentsAndOneSidedStreamsHaveIndependentKeepers()
    {
        var a = Put("30", "a", "same");
        var b = Put("20", "b", "same");
        var c = Put("10", "c", "same");
        var d = Put("5", "d", "same");
        WriteStream(a, "111");
        WriteStream(b, "222");
        WriteStream(c, "222");
        var scan = await ScanAsync();
        var named = scan.Files.Where(f => new[] { a, b, c, d }.Contains(f.Path)).ToArray();
        Assert.IsTrue(named.All(f => f.Streams == StreamComparison.Different));
        var plan = CleanupPlan.Create(named);
        Assert.AreEqual(c, plan.Items.Single().File.Path);
        Assert.AreEqual(b, plan.Items.Single().Keeper!.Path);
    }

    private void WriteStream(string path, string value, string suffix = ":example:$DATA")
    {
        File.WriteAllText(path + suffix, value);
        _facts.Manifests[path] = [new(suffix, Encoding.UTF8.GetByteCount(value))];
    }

    [TestMethod]
    public async Task AnUnreadableStreamListIsNeverEligible()
    {
        var a = Put("10", "first", "same");
        var b = Put("1", "second", "same");
        _facts.Unreadable.Add(b);
        var scan = await ScanAsync();
        Assert.AreEqual(StreamComparison.Unknown, scan.Files.Single(f => f.Path == b).Streams);
        Assert.IsEmpty(CleanupPlan.Create(scan.Files).Items);
        Assert.IsTrue(File.Exists(a));
    }

    [TestMethod]
    public async Task HardLinksCountOnceAndAreNeverAutomaticCandidates()
    {
        var a = Put("1", "a", "copy");
        var b = Put("2", "b", "copy");
        Put("8", "reference", "copy");
        var same = new FileKey(7, Guid.NewGuid());
        _facts.Keys[a] = _facts.Keys[b] = same;
        _facts.Links[a] = _facts.Links[b] = 2;
        var scan = await ScanAsync();
        Assert.HasCount(2, scan.Files);
        Assert.IsTrue(scan.Files.Single(f => f.IsHardLink).Path == b);
        Assert.IsEmpty(CleanupPlan.Create(scan.Files).Items);
    }

    [TestMethod]
    public async Task RecycleDirectoryIsExcludedEvenWithReadableFiles()
    {
        Put("1", "base", "same");
        Put("1/$Recycle.Bin", "trashed", "same");
        var scan = await ScanAsync();
        Assert.AreEqual("base", scan.Files.Single().Name);
    }

    [TestMethod]
    public async Task ChangedCandidateAndDisappearedKeeperNeverReachTheBin()
    {
        var keeper = Put("9", "keep", "same");
        var candidate = Put("1", "low", "same");
        var plan = CleanupPlan.Create((await ScanAsync()).Files);
        var bin = new Bin();
        var cleanup = new CleanupService(bin, _facts);
        await TestDirectory.RetrySharingViolationAsync(() => File.WriteAllText(candidate, "different length"));
        Assert.IsFalse(cleanup.Execute(plan.Items).Single().Moved);

        await TestDirectory.RetrySharingViolationAsync(() => File.WriteAllText(candidate, "same"));
        var fresh = CleanupPlan.Create((await ScanAsync()).Files);
        await TestDirectory.RetrySharingViolationAsync(() => File.Move(keeper, keeper + ".moved"));
        Assert.IsFalse(cleanup.Execute(fresh.Items).Single().Moved);
        Assert.IsEmpty(bin.Paths);
        Assert.IsTrue(File.Exists(candidate));
    }

    [TestMethod]
    public async Task BinaryRecheckRejectsContentEvenWhenTheScanStampLooksIdentical()
    {
        var keeper = Put("9", "keep", "aaaa");
        var candidate = Put("1", "candidate", "aaaa");
        var plan = CleanupPlan.Create((await ScanAsync()).Files);
        Assert.AreEqual(candidate, plan.Items.Single().File.Path);
        Assert.IsTrue(_facts.Reads.All(file => !file.CanRead), "The scan must release its own readers before the fixture is changed.");

        // Facts keeps the identity and timestamps stable. Only the four content bytes change.
        await TestDirectory.RetrySharingViolationAsync(() => File.WriteAllText(candidate, "bbbb"));

        var bin = new Bin();
        var result = new CleanupService(bin, _facts).Execute(plan.Items).Single();
        Assert.IsFalse(result.Moved);
        Assert.AreEqual("The verified copy has changed.", result.Reason);
        Assert.IsEmpty(bin.Paths);
        Assert.IsTrue(File.Exists(keeper) && File.Exists(candidate));
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task FixtureRewriteWaitsForAWindowsReader()
    {
        var candidate = Put("1", "candidate", "aaaa");
        Task rewrite;

        using (File.OpenRead(candidate))
        {
            rewrite = TestDirectory.RetrySharingViolationAsync(() => File.WriteAllText(candidate, "bbbb"));
            Assert.IsFalse(rewrite.IsCompleted, "The fixture cannot be rewritten while this reader denies writes.");
        }

        await rewrite;
        Assert.AreEqual("bbbb", File.ReadAllText(candidate));
    }

    [TestMethod]
    public async Task RechecksNamedStreamBytesBeforeRecycling()
    {
        var a = Put("5", "a", "same");
        var b = Put("1", "b", "same");
        WriteStream(a, "111");
        WriteStream(b, "111");
        var files = (await ScanAsync()).Files.Where(f => f.Path == a || f.Path == b);
        var plan = CleanupPlan.Create(files);
        await TestDirectory.RetrySharingViolationAsync(() => WriteStream(b, "222"));

        var bin = new Bin();
        Assert.IsFalse(new CleanupService(bin, _facts).Execute(plan.Items).Single().Moved);
        Assert.IsEmpty(bin.Paths);
    }

    [TestMethod]
    [DataRow(false, DisplayName = "A new stream on the candidate stops the shell handoff")]
    [DataRow(true, DisplayName = "A new stream on the keeper stops the shell handoff")]
    public async Task LastRecycleCheckRejectsAStreamAddedAfterTheInitialCheck(bool onKeeper)
    {
        var keeper = Put("9", "keep", "same");
        var candidate = Put("1", "copy", "same");
        var plan = CleanupPlan.Create((await ScanAsync()).Files);

        var changed = onKeeper ? keeper : candidate;
        var bin = new Bin(beforeValidate: () => _facts.Manifests[changed] = [new(":late:$DATA", 1)]);
        var result = new CleanupService(bin, _facts).Execute(plan.Items).Single();

        Assert.IsFalse(result.Moved);
        Assert.AreEqual("The stream list has changed.", result.Reason);
        Assert.IsEmpty(bin.Paths);
        Assert.IsTrue(File.Exists(candidate) && File.Exists(keeper));
    }

    [TestMethod]
    public async Task ExplicitManualSelectionCanRecycleASingleAndBinFailureKeepsIt()
    {
        var path = Put("5", "only", "data");
        var entry = (await ScanAsync()).Files.Single();
        var denied = new CleanupService(new Bin(() => throw new IOException("No recycle bin.")), _facts);
        var result = denied.Execute([new(entry, null)]).Single();
        Assert.IsFalse(result.Moved);
        Assert.IsTrue(File.Exists(path));

        var bin = new Bin();
        Assert.IsTrue(new CleanupService(bin, _facts).Execute([new(entry, null)]).Single().Moved);
        Assert.AreEqual(path, bin.Paths.Single());
    }

    [TestMethod]
    public async Task CancellationReportsItemsAlreadyCompleted()
    {
        Put("9", "keep", "same");
        Put("1", "low", "same");
        Put("2", "middle", "same");
        var plan = CleanupPlan.Create((await ScanAsync()).Files);
        using var stop = new CancellationTokenSource();
        var bin = new Bin(stop.Cancel);
        var results = new CleanupService(bin, _facts).Execute(plan.Items, token: stop.Token);
        Assert.HasCount(1, results);
        Assert.IsTrue(results[0].Moved);
        Assert.AreEqual(1, results[0].File.Root.Priority);
    }

    [TestMethod]
    public async Task CancelledScanDoesNotPublishPartialGroups()
    {
        Put("1", "a", "a");
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => ScanAsync(token: stop.Token));
    }

    [TestMethod]
    public void StreamManifestOmitsTheDefaultStreamAndSortsNamedStreams()
    {
        Assert.IsEmpty(WindowsFileFacts.ParseStreams(Entry("::$DATA", 12)));

        byte[] buffer =
        [
            .. Entry(":z:$DATA", 8, hasNext: true),
            .. Entry("::$DATA", 12, hasNext: true),
            .. Entry(":a:$DATA", 0)
        ];
        var streams = WindowsFileFacts.ParseStreams(buffer);
        CollectionAssert.AreEqual(new NamedStream[] { new(":a:$DATA", 0), new(":z:$DATA", 8) }, streams.ToArray());

        var truncated = Entry("::$DATA", 12, hasNext: true);
        Assert.Throws<IOException>(() => WindowsFileFacts.ParseStreams(truncated));

        static byte[] Entry(string name, long length, bool hasNext = false)
        {
            var nameBytes = Encoding.Unicode.GetBytes(name);
            const int headerSize = 24;
            var entry = new byte[(headerSize + nameBytes.Length + 7) / 8 * 8];
            if (hasNext) BinaryPrimitives.WriteInt32LittleEndian(entry, entry.Length);
            BinaryPrimitives.WriteInt32LittleEndian(entry.AsSpan(4), nameBytes.Length);
            BinaryPrimitives.WriteInt64LittleEndian(entry.AsSpan(8), length);
            nameBytes.CopyTo(entry, headerSize);
            return entry;
        }
    }

    [TestMethod]
    public void MalformedStreamBufferFailsClosed()
    {
        var buffer = new byte[40];
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(4), 128);
        Assert.Throws<IOException>(() => WindowsFileFacts.ParseStreams(buffer));
    }

    private sealed class Bin(Action? beforeReturn = null, Action? beforeValidate = null) : IRecycleBin
    {
        public List<string> Paths { get; } = [];
        public void Recycle(string path, Action validate)
        {
            beforeValidate?.Invoke();
            validate();
            beforeReturn?.Invoke();
            Paths.Add(path);
        }
    }

    private sealed class Stages(Action<ScanProgress>? onReport = null) : IScanCandidateProgress
    {
        internal List<ScanProgress> Updates { get; } = [];

        internal IReadOnlyList<SizeCandidateGroup>? Groups { get; private set; }
        public void CandidatesReady(IReadOnlyList<SizeCandidateGroup> groups)
        {
            Assert.IsNull(Groups);
            Assert.IsFalse(Updates.Any(update => update.Stage is ScanStage.Hash or ScanStage.OpenHashCandidate));
            Groups = groups;
        }

        public void Report(ScanProgress value)
        {
            Updates.Add(value);
            onReport?.Invoke(value);
        }

        internal string[] Paths(string stage) => Updates.Where(update => update.Stage == stage).Select(update => update.Path).ToArray();
    }

    internal sealed class Facts : IFileFacts
    {
        internal Dictionary<string, FileKey> Keys { get; } = [];
        internal Dictionary<string, uint> Links { get; } = [];
        internal Dictionary<string, IReadOnlyList<NamedStream>> Manifests { get; } = [];
        internal HashSet<string> Unreadable { get; } = [];
        internal HashSet<string> UnreadableSize { get; } = [];
        internal HashSet<string> UnreadableListingSize { get; } = [];
        internal bool ListIds { get; set; } = true;
        internal Action<string>? AfterMetadata { get; set; }
        internal HashSet<string> Missing { get; } = [];
        internal List<FileStream> Reads { get; } = [];
        private readonly List<string> _metadataReads = [];
        internal List<string> StreamReads { get; } = [];
        internal int ReadCount(string path) => _metadataReads.Count(name => name == path) + Reads.Count(file => file.Name == path);

        internal List<string> ListedDirectories { get; } = [];
        internal HashSet<string> Unlistable { get; } = [];

        public IEnumerable<ListedEntry> ListDirectory(string directory)
        {
            ListedDirectories.Add(directory);
            if (Unlistable.Contains(directory)) throw new UnauthorizedAccessException("Directory listing unavailable.");
            foreach (var entry in WindowsFileFacts.ListWithoutIds(directory))
            {
                if (entry.Stamp == null) yield return entry;
                else if (UnreadableListingSize.Contains(entry.Path))
                    yield return entry with { Stamp = null, Error = new IOException("Size unavailable.") };
                else yield return entry with { Stamp = new(ListIds ? KeyFor(entry.Path) : default, entry.Stamp.Length, DateTime.UnixEpoch, 1, null) };
            }
        }

        public FileStamp ReadMetadata(string path)
        {
            _metadataReads.Add(path);
            var stamp = Stamp(path, new FileInfo(path).Length);
            AfterMetadata?.Invoke(path);
            return stamp;
        }

        public FileStamp Read(FileStream file)
        {
            Reads.Add(file);
            return Stamp(file.Name, file.Length);
        }

        private FileStamp Stamp(string path, long length)
        {
            if (Missing.Contains(path)) throw new FileNotFoundException("File no longer available.", path);
            if (UnreadableSize.Contains(path)) throw new IOException("Size unavailable.");
            return new(KeyFor(path), length, DateTime.UnixEpoch, 1, Links.GetValueOrDefault(path, 1u));
        }
        private FileKey KeyFor(string path)
        {
            if (!Keys.TryGetValue(path, out var key)) Keys.Add(path, key = new(1, Guid.NewGuid()));
            return key;
        }
        public IReadOnlyList<NamedStream> Streams(FileStream file)
        {
            StreamReads.Add(file.Name);
            return Unreadable.Contains(file.Name)
                ? throw new IOException("Stream list unavailable.") : Manifests.GetValueOrDefault(file.Name) ?? [];
        }
    }

    private sealed class UnexpectedInspections : IChecksumService, ISignatureInspector
    {
        public Task<IReadOnlyDictionary<ChecksumAlgorithm, string>> ComputeAsync(Stream stream,
            IReadOnlyCollection<ChecksumAlgorithm> algorithms, IProgress<long>? progress = null, CancellationToken cancellationToken = default) =>
            throw new AssertFailedException("A file with a unique size reached the checksum service.");

        public SignatureResult Inspect(FileStream file, string fullPath, RevocationMode revocationMode, CancellationToken cancellationToken = default) =>
            throw new AssertFailedException("A file with a unique size reached the signature inspector.");
    }

    private sealed class Collision : IChecksumService
    {
        public Task<IReadOnlyDictionary<ChecksumAlgorithm, string>> ComputeAsync(Stream stream,
            IReadOnlyCollection<ChecksumAlgorithm> algorithms, IProgress<long>? progress = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<ChecksumAlgorithm, string>>(new Dictionary<ChecksumAlgorithm, string> { [ChecksumAlgorithm.SHA256] = "collision" });
    }
}
