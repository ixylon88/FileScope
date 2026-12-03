using DuplicateFinder.Core.Abstractions;
using DuplicateFinder.Core.Files;
using DuplicateFinder.Core.Models;
using DuplicateFinder.Core.Services;
using FileScope.Core.Abstractions;
using FileScope.Core.Checksums;
using FileScope.Core.Models;
using FileScope.Core.Signatures;

namespace DuplicateFinder.Tests;

public sealed partial class DuplicateTests
{
    [TestMethod]
    public async Task ActualChecksumReadsMatchExactByteLengthsAcrossSearchRoots()
    {
        var first = Directory.CreateDirectory(Path.Combine(_dir, "first")).FullName;
        var second = Directory.CreateDirectory(Path.Combine(_dir, "second")).FullName;
        var expectedReads = new Dictionary<string, long>();
        var duplicates = new List<string>();
        for (var i = 0; i < 1_000; i++)
            File.WriteAllBytes(Path.Combine(first, $"single-{i}"), new byte[1_024 + i]);

        // Identical lengths can yield many candidates and zero groups.
        var block = new byte[4_096];
        for (var i = 0; i < 160; i++)
        {
            var path = Path.Combine(second, $"different-{i}");
            block[0] = (byte)i;
            File.WriteAllBytes(path, block);
            expectedReads.Add(path, block.Length);
        }
        for (var i = 0; i < 64; i++)
        {
            var data = new byte[8_192 + i];
            foreach (var root in new[] { first, second })
            {
                var path = Path.Combine(root, $"pair-{i}");
                File.WriteAllBytes(path, data);
                expectedReads.Add(path, data.Length);
                duplicates.Add(path);
            }
        }

        var checksums = new CountingChecksums();
        var progress = new Stages();
        IFileFacts facts = OperatingSystem.IsWindows() ? new WindowsFileFacts() : _facts;
        var scanner = new DuplicateScanner(facts, checksums, new WindowsAuthenticodeInspector());
        var scan = await scanner.ScanAsync([new(first, 2), new(second, 1)], Options with { Embedded = true }, progress);

        Assert.HasCount(1_288, scan.Files);
        Assert.IsEmpty(scan.Issues);
        Assert.IsTrue(scan.Files.All(file => file.Diagnostic == null));
        CollectionAssert.AreEquivalent(expectedReads.Keys.ToArray(), checksums.Bytes.Keys.ToArray());
        Assert.IsTrue(expectedReads.All(entry => checksums.Bytes[entry.Key] == entry.Value));
        Assert.AreEqual(1_707_968L, checksums.Bytes.Values.Sum());
        var hashUpdates = progress.Updates.Where(update => update.Stage == "Hash").ToLookup(update => update.Path);
        CollectionAssert.AreEquivalent(expectedReads.Keys.ToArray(), hashUpdates.Select(group => group.Key).ToArray());
        Assert.IsTrue(hashUpdates.All(group => group.First().FileFraction == 0 && group.Last().FileFraction == 1
            && group.All(update => update.Total == expectedReads.Count)));
        Assert.IsTrue(hashUpdates.All(group => group.All(update => update.SizeInBytes == expectedReads[group.Key]
            && update.FilesOfSize == (update.SizeInBytes == 4_096 ? 160 : 2))));
        CollectionAssert.AreEquivalent(duplicates, scan.Files.Where(f => f.Group > 0).Select(f => f.Path).ToArray());
        Assert.HasCount(64, scan.Files.Where(f => f.Group > 0).Select(f => f.Group).Distinct());
        var signatures = progress.Updates.Where(update => update.Stage == "Signature").ToArray();
        CollectionAssert.AreEquivalent(duplicates, signatures.Select(update => update.Path).Distinct().ToArray());
        Assert.IsTrue(signatures.All(update => update.Total == duplicates.Count));
        CollectionAssert.AreEqual(Enumerable.Range(0, duplicates.Count).SelectMany(i => new[] { i, i + 1 }).ToArray(),
            signatures.Select(update => update.Completed).ToArray());
        CollectionAssert.AreEquivalent(expectedReads.Keys.ToArray(), progress.Paths("Metadata"));
    }

    [TestMethod]
    public async Task CandidateTotalSpansManyExactSizesWhileFewFilesMatchByContent()
    {
        var root = Directory.CreateDirectory(Path.Combine(_dir, "candidates")).FullName;
        for (var size = 1; size <= 1_204; size++)
        {
            var data = new byte[size];
            File.WriteAllBytes(Path.Combine(root, $"{size}-a"), data);
            if (size > 150) data[0] = 1;
            File.WriteAllBytes(Path.Combine(root, $"{size}-b"), data);
            if (size == 1_204)
            {
                data[0] = 2;
                File.WriteAllBytes(Path.Combine(root, $"{size}-c"), data);
            }
        }

        var singleton = Path.Combine(root, "empty");
        File.WriteAllBytes(singleton, []);
        var progress = new Stages();
        var checksums = new CountingChecksums();
        IFileFacts facts = OperatingSystem.IsWindows() ? new WindowsFileFacts() : _facts;
        var scanner = new DuplicateScanner(facts, checksums, new WindowsAuthenticodeInspector());
        var scan = await scanner.ScanAsync([new(root, 1)], Options, progress);

        Assert.IsEmpty(scan.Issues);
        Assert.HasCount(2_409, checksums.Bytes);
        Assert.IsFalse(checksums.Bytes.ContainsKey(singleton));
        var hashes = progress.Updates.Where(update => update.Stage == "Hash" && update.FileFraction == 1).ToArray();
        CollectionAssert.AreEqual(Enumerable.Range(0, 2_409).ToArray(), hashes.Select(update => update.Completed).ToArray());
        Assert.IsTrue(hashes.All(update => update.Total == 2_409 && update.SizeInBytes == checksums.Bytes[update.Path]
            && update.FilesOfSize == (update.SizeInBytes == 1_204 ? 3 : 2)));
        Assert.AreSame(progress.Groups, scan.CandidateGroups);
        var grouping = progress.Updates.Where(update => update.Stage == ScanStage.GroupHashes).ToArray();
        Assert.IsTrue(grouping.All(update => update.Total == 2_409));
        Assert.AreEqual(0, grouping[0].Completed);
        Assert.IsTrue(grouping.Any(update => update.Completed is > 0 and < 2_409));
        Assert.AreEqual(2_409, grouping[^1].Completed);
        Assert.HasCount(1_204, scan.CandidateGroups);
        CollectionAssert.AreEquivalent(checksums.Bytes.Keys.ToArray(), scan.CandidateGroups.SelectMany(group => group.Paths).ToArray());
        Assert.IsTrue(scan.CandidateGroups.All(group => group.Paths.Count >= 2 && group.Paths.All(path => checksums.Bytes[path] == group.SizeInBytes)));
        Assert.HasCount(1_204, hashes.Select(update => update.SizeInBytes).Distinct());
        Assert.HasCount(150, scan.Files.Where(file => file.Group > 0).Select(file => file.Group).Distinct());
    }

    [TestMethod]
    [DataRow(true, DisplayName = "The first file changes length before hashing")]
    [DataRow(false, DisplayName = "The second file changes length before hashing")]
    public async Task AChangedSizePeerCannotTriggerAFullHashOfTheRemainingFile(bool changeFirst)
    {
        var first = Put("9", "first", "abcd");
        var second = Put("1", "second", "abcd");
        var changed = changeFirst ? first : second;
        var other = changeFirst ? second : first;
        _facts.AfterMetadata = path =>
        {
            if (path == second) File.AppendAllText(changed, "!");
        };
        var checksums = new CountingChecksums();
        var progress = new Stages();
        var scan = await ScanAsync(checksums, Options with { Embedded = true }, progress);

        Assert.IsNotNull(scan.Files.Single(f => f.Path == changed).Diagnostic);
        Assert.IsNull(scan.Files.Single(f => f.Path == other).Diagnostic);
        Assert.IsEmpty(checksums.Bytes, "Both files have unique byte lengths before the first content read.");
        Assert.IsEmpty(progress.Paths("Hash"));
        Assert.IsEmpty(progress.Paths("Signature"));
        Assert.IsEmpty(progress.Paths("Compare"));
    }

    [TestMethod]
    public async Task TwoStableFilesAreStillHashedWhenAThirdSizePeerDisappears()
    {
        var first = Put("9", "keep", "same");
        var missing = Put("5", "missing", "same");
        var last = Put("1", "copy", "same");
        var progress = new Stages(update =>
        {
            if (update.Stage == "OpenHashCandidate" && update.Path == missing) File.Delete(missing);
        });
        var checksums = new CountingChecksums();
        var scan = await ScanAsync(checksums, progress: progress);

        CollectionAssert.AreEquivalent(new[] { first, last }, checksums.Bytes.Keys.ToArray());
        CollectionAssert.AreEqual(new[] { first, missing, last }, progress.Paths("OpenHashCandidate"));
        var positions = progress.Updates.Where(update => update.Stage is "OpenHashCandidate" or "Hash")
            .Select(update => update.Completed + update.FileFraction.GetValueOrDefault()).ToArray();
        CollectionAssert.AreEqual(new double[] { 0, 0, 1, 1, 2, 2, 3 }, positions);
        Assert.AreEqual(missing, scan.Files.Single(file => file.Diagnostic != null).Path);
        Assert.AreEqual(last, CleanupPlan.Create(scan.Files).Items.Single().File.Path);
    }

    [TestMethod]
    public async Task EveryChecksumHasAnOpenSizePeerEvenWhenEarlierFilesDisappear()
    {
        var paths = new[] { Put("4", "first", "aaaa"), Put("3", "second", "bbbb"),
            Put("2", "third", "cccc"), Put("1", "last", "dddd") };
        var checksums = new CountingChecksums();
        var progress = new Stages(update =>
        {
            if (update.Stage != "Hash" || update.FileFraction != 0) return;
            var open = _facts.Reads.Where(input => input.CanRead).ToArray();
            // Remove previously seen paths as soon as the scanner releases them.
            foreach (var input in _facts.Reads.Where(input => !input.CanRead))
                File.Delete(input.Name);
            Assert.HasCount(2, open, $"A distinct same-size file must remain available while hashing {update.Path}.");
            Assert.IsTrue(open.Any(input => input.Name == update.Path));
            Assert.IsTrue(open.Any(input => input.Name != update.Path && input.Length == 4));
        });

        var scan = await ScanAsync(checksums, progress: progress);

        CollectionAssert.AreEquivalent(paths, checksums.Bytes.Keys.ToArray());
        Assert.IsTrue(scan.Files.All(file => file.Group == 0));
        Assert.IsEmpty(_facts.Reads.Where(input => input.CanRead));
    }

    private sealed class CountingChecksums : IChecksumService
    {
        private readonly StreamChecksumService _inner = new(new ChecksumStrategyFactory());
        internal Dictionary<string, long> Bytes { get; } = [];

        public async Task<IReadOnlyDictionary<ChecksumAlgorithm, string>> ComputeAsync(Stream stream,
            IReadOnlyCollection<ChecksumAlgorithm> algorithms, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
        {
            Assert.IsFalse(stream.CanWrite, "DuplicateFinder must open checksum candidates read-only.");
            var start = stream.Position;
            var result = await _inner.ComputeAsync(stream, algorithms, progress, cancellationToken);
            Bytes.Add(((FileStream)stream).Name, stream.Position - start);
            return result;
        }
    }
}
