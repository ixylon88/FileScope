using DuplicateFinder.Core.Models;

namespace DuplicateFinder.Tests;

public sealed partial class DuplicateTests
{
    [TestMethod]
    public async Task ByteProgressSpansHashGroupsAndNamedStreamsUsingTheSameVerifiedFileOpens()
    {
        const int block = 128 * 1024;
        var main = new string('m', 4 * block);
        var other = new string('n', main.Length);
        var paths = new[] { Put("9", "A", main), Put("5", "B", main), Put("1", "C", main),
            Put("9", "D", other), Put("1", "E", other) };
        foreach (var path in paths)
        {
            WriteStream(path, new string('x', block), ":first:$DATA");
            WriteStream(path, new string('y', 3 * block), ":second:$DATA");
            _facts.Manifests[path] = [new(":first:$DATA", block), new(":second:$DATA", 3 * block)];
        }
        var options = Options with { SizeRange = new(main.Length, main.Length) };
        var progress = new Stages();
        var scan = await ScanAsync(options: options, progress: progress);
        Assert.HasCount(5, scan.Files);
        var reads = _facts.Reads.Count;
        var baseline = await ScanAsync(options: options);
        Assert.AreEqual(reads, _facts.Reads.Count - reads);
        CollectionAssert.AreEqual(baseline.Files.Select(f => (f.Group, f.Variant)).ToArray(),
            scan.Files.Select(f => (f.Group, f.Variant)).ToArray());

        foreach (var stage in new[] { ScanStage.Compare, ScanStage.CompareStreams })
        {
            var updates = progress.Updates.Where(update => update.Stage == stage).ToArray();
            Assert.IsTrue(updates.All(update => update.Total == 3));
            var positions = updates.Select(Position).Distinct().ToArray();
            CollectionAssert.AreEqual(Enumerable.Range(0, 13).Select(i => i / 4d).ToArray(), positions);
            CollectionAssert.AreEqual(updates.Select(Position).Order().ToArray(), updates.Select(Position).ToArray());
        }
    }

    [TestMethod]
    public async Task EmptyFilesFinishBothComparisonPasses()
    {
        Put("1", "first", "");
        Put("2", "second", "");
        var progress = new Stages();
        var scan = await ScanAsync(progress: progress);

        Assert.IsTrue(scan.Files.All(file => file.Group == 1));
        foreach (var stage in new[] { ScanStage.Compare, ScanStage.CompareStreams })
        {
            var updates = progress.Updates.Where(update => update.Stage == stage).ToArray();
            Assert.HasCount(2, updates);
            Assert.AreEqual(0d, Position(updates[0]));
            Assert.AreEqual(1d, Position(updates[1]));
            Assert.IsTrue(updates.All(update => update.Total == 1));
        }
    }

    [TestMethod]
    [DataRow(ScanStage.Compare)]
    [DataRow(ScanStage.CompareStreams)]
    public async Task CancellationDuringAByteComparisonNeverReportsTheFileAsComplete(string stage)
    {
        var content = new string('x', 4 * 128 * 1024);
        var first = Put("9", "first", content);
        var second = Put("1", "second", content);
        WriteStream(first, content[..(content.Length / 2)]);
        WriteStream(second, content[..(content.Length / 2)]);
        using var cancellation = new CancellationTokenSource();
        var progress = new Stages(update =>
        {
            if (update.Stage == stage && update.FileFraction is > 0 and < 1) cancellation.Cancel();
        });

        await Assert.ThrowsAsync<OperationCanceledException>(() => ScanAsync(options: Options with
        {
            SizeRange = new(content.Length, content.Length)
        }, progress: progress, token: cancellation.Token));
        var last = progress.Updates.Last(update => update.Stage == stage);
        Assert.IsGreaterThan(0d, Position(last));
        Assert.IsLessThan(last.Total, Position(last));
    }

    private static double Position(ScanProgress update) => update.Completed + update.FileFraction.GetValueOrDefault();
}
