using DuplicateFinder.Core.Models;
using DuplicateFinder.Core.Services;

namespace DuplicateFinder.Tests;

public sealed partial class DuplicateTests
{
    [TestMethod]
    public async Task VariantsAreNumberedAcrossTheScanByContentsRegardlessOfFileNames()
    {
        var first = Put("1", "test.exe", "ABC");
        var renamed = Put("2", "test (2).exe", "ABC");
        var text = Put("3", "blabla.txt", "ABC");
        var other = Put("2", "lala.txt", "DEF");
        var sameName = Put("3", "test.exe", "DEF");
        var single = Put("1", "single.txt", "unique");

        var files = (await ScanAsync()).Files.ToDictionary(file => file.Path);
        var a = files[first].Variant;
        var b = files[other].Variant;
        Assert.AreEqual(1, Math.Min(a, b));
        Assert.AreEqual(2, Math.Max(a, b));
        Assert.AreEqual(a, files[renamed].Variant);
        Assert.AreEqual(a, files[text].Variant);
        Assert.AreEqual(b, files[sameName].Variant);
        Assert.AreEqual(0, files[single].Variant);
    }

    [TestMethod]
    public async Task DifferentStreamNamesOrLengthsNeedNoPairwiseFileOpensAfterTheMainBytesMatch()
    {
        const int lengths = 4;
        const int fileCount = 2 * lengths;
        var main = new string('x', 64);
        for (var length = 1; length <= lengths; length++)
        {
            var content = new string('s', length);
            WriteStream(Put("1", $"notes-{length}", main), content, ":notes:$DATA");
            WriteStream(Put("1", $"origin-{length}", main), content, ":origin:$DATA");
        }

        int? readsBeforeStreamComparison = null;
        var progress = new Stages(update =>
        {
            if (update.Stage == ScanStage.CompareStreams && _facts.StreamReads.Count == fileCount)
                readsBeforeStreamComparison ??= _facts.Reads.Count;
        });
        var scan = await ScanAsync(options: Options with { SizeRange = new(main.Length, main.Length) }, progress: progress);

        Assert.HasCount(fileCount, scan.Files);
        Assert.AreEqual(1, scan.Files.Select(file => file.Group).Distinct().Count());
        Assert.IsTrue(scan.Files.All(file => file.Group > 0 && file.Streams == StreamComparison.Different));
        Assert.AreEqual(fileCount, scan.Files.Select(file => file.Variant).Distinct().Count());
        Assert.AreEqual(_facts.Reads.Count, readsBeforeStreamComparison);
        Assert.IsEmpty(CleanupPlan.Create(scan.Files).Items);
    }

    [TestMethod]
    public async Task AHashCollisionCannotHideADifferentLastByteOfTheMainStream()
    {
        var prefix = new string('x', 128 * 1024);
        var original = Put("9", "original", prefix + "A");
        var copy = Put("5", "copy", prefix + "A");
        var different = Put("1", "different", prefix + "B");
        WriteStream(original, "one");
        WriteStream(copy, "longer");
        WriteStream(different, "one");

        var length = prefix.Length + 1;
        var scan = await ScanAsync(new Collision(), Options with { SizeRange = new(length, length) });
        var files = scan.Files.ToDictionary(file => file.Path);

        Assert.IsGreaterThan(0, files[original].Group);
        Assert.AreEqual(files[original].Group, files[copy].Group);
        Assert.AreNotEqual(files[original].Variant, files[copy].Variant);
        Assert.AreEqual(0, files[different].Group);
        Assert.IsEmpty(CleanupPlan.Create(scan.Files).Items);
        Assert.AreEqual(copy, CleanupPlan.Create(scan.Files, rule: CleanupRule.MainStreamOnly).Items.Single().File.Path);
    }

    [TestMethod]
    [DataRow(CleanupRule.AllStreams)]
    [DataRow(CleanupRule.MainStreamOnly)]
    public async Task CleanupExecutesTheConfirmedRuleIncludingTiesAndIncompleteStreams(CleanupRule rule)
    {
        const string bytes = "same primary content";
        var archive = Put("10", "archive.pdf", bytes);
        var copy = Put("5", "copy.pdf", bytes);
        var download = Put("1", "download.pdf", bytes);
        WriteStream(archive, "abc");
        WriteStream(copy, "abc");
        WriteStream(download, "xyz");
        var noStream = Put("1", "plain.pdf", bytes);
        var unreadable = Put("1", "locked.pdf", bytes);
        _facts.Unreadable.Add(unreadable);
        var scan = await ScanAsync(options: Options with { SizeRange = new(bytes.Length, bytes.Length) });
        var files = scan.Files;
        var plan = CleanupPlan.Create(files, rule: rule);
        string[] expected = rule == CleanupRule.AllStreams ? [copy] : [copy, download, noStream, unreadable];
        Assert.AreEqual(rule, plan.Rule);
        CollectionAssert.AreEquivalent(expected, plan.Items.Select(i => i.File.Path).ToArray());
        Assert.IsTrue(plan.Items.All(i => i.Keeper!.Path == archive && i.Rule == rule));
        var bin = new Bin();
        _facts.StreamReads.Clear();
        var results = new CleanupService(bin, _facts).Execute(plan.Items);
        Assert.IsTrue(results.All(result => result.Moved));
        CollectionAssert.AreEquivalent(expected, bin.Paths);
        Assert.AreEqual(rule == CleanupRule.AllStreams, _facts.StreamReads.Count > 0);

        var tied = Put("10", "backup.pdf", bytes);
        var second = await ScanAsync(options: Options with { SizeRange = new(bytes.Length, bytes.Length) });
        var scoped = CleanupPlan.Create(second.Files, f => f.Path != archive, rule);
        Assert.IsFalse(scoped.Items.Any(i => i.File.Path == tied));
        Assert.IsTrue(scoped.Items.All(i => i.Keeper!.Root.Priority == 10));
    }

    [TestMethod]
    [DataRow(CleanupRule.AllStreams)]
    [DataRow(CleanupRule.MainStreamOnly)]
    public async Task BothRulesRecheckMainBytesAndRejectAReplacedKeeperAtTheShell(CleanupRule rule)
    {
        var keeper = Put("10", "archive", "same");
        var candidate = Put("1", "download", "same");
        var plan = CleanupPlan.Create((await ScanAsync()).Files, rule: rule);
        Assert.HasCount(1, plan.Items);
        var bin = new Bin();
        File.WriteAllText(candidate, "diff");
        Assert.IsFalse(new CleanupService(bin, _facts).Execute(plan.Items).Single().Moved);
        Assert.IsEmpty(bin.Paths);

        File.WriteAllText(candidate, "same");
        bin = new Bin(beforeValidate: () => _facts.Keys[keeper] = new(1, Guid.NewGuid()));
        var rejected = new CleanupService(bin, _facts).Execute(plan.Items).Single();
        Assert.IsFalse(rejected.Moved);
        Assert.AreEqual(keeper, rejected.ChangedCopies.Single());
        Assert.IsEmpty(bin.Paths);
    }
}
