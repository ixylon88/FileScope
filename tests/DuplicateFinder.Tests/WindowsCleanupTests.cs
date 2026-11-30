using DuplicateFinder.Core.Files;
using DuplicateFinder.Core.Models;
using DuplicateFinder.Core.Services;
using FileScope.Core.Files;

namespace DuplicateFinder.Tests;

public sealed partial class DuplicateTests
{
    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    [DataRow(false, DisplayName = "Automatic cleanup rejects a replacement at the confirmed path")]
    [DataRow(true, DisplayName = "Manual recycling rejects a replacement at the selected path")]
    public async Task ReplacingAFileAtTheFinalCheckKeepsBothFiles(bool manual)
    {
        var item = await ScanWindowsPairAsync();
        var path = item.File.Path;
        var original = item.File.Stamp!;
        var spare = Put("spare", "replacement.bin", File.ReadAllText(path));
        File.SetLastWriteTimeUtc(spare, original.ModifiedUtc);

        var replacement = ReadStamp(spare);
        Assert.AreEqual(original.Length, replacement.Length);
        Assert.AreEqual(original.ModifiedUtc, replacement.ModifiedUtc);
        Assert.AreNotEqual(original.Key, replacement.Key);

        // The candidate's handle still points to the original. The shell will resolve the path again.
        var saved = Path.Combine(_dir, "original.bin");
        var bin = new Bin(beforeValidate: () =>
        {
            File.Move(path, saved);
            File.Move(spare, path);
        });
        var selection = manual ? new CleanupItem(item.File, null) : item;
        var result = RunWithJournal(selection, bin, out var journal);

        Assert.AreEqual(original.Key, ReadStamp(saved).Key);
        Assert.AreEqual(replacement.Key, ReadStamp(path).Key);
        CollectionAssert.AreEqual(File.ReadAllBytes(saved), File.ReadAllBytes(path));
        Assert.IsTrue(File.Exists(item.Keeper!.Path));
        Assert.IsEmpty(bin.Paths);
        Assert.IsFalse(result.Moved);
        Assert.AreEqual(JournalState.Skipped, ReadOutcome(journal, path));
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public async Task AnOverlappingManualMoveCannotRemoveTheKeeperDuringAutomaticCleanup()
    {
        var item = await ScanWindowsPairAsync(withNamedStream: true);
        var keeper = item.Keeper!;
        var manualTarget = Path.Combine(_dir, "manual.bin");
        var automaticTarget = Path.Combine(_dir, "automatic.bin");

        // Both handoffs use a real same-volume rename inside the fixture.
        var manualBin = new Bin(beforeReturn: () => File.Move(keeper.Path, manualTarget));
        RecycleResult? manualResult = null;
        string? manualJournal = null;
        var automaticBin = new Bin(beforeReturn: () =>
        {
            manualResult = RunWithJournal(new(keeper, null), manualBin, out manualJournal);
            File.Move(item.File.Path, automaticTarget);
        });
        var automaticResult = RunWithJournal(item, automaticBin, out var automaticJournal);

        Assert.IsTrue(automaticResult.Moved, automaticResult.Reason);
        Assert.IsNotNull(manualResult);
        Assert.IsFalse(manualResult.Moved);
        Assert.IsTrue(manualResult.Unconfirmed, manualResult.Reason);
        Assert.IsNotNull(manualJournal);
        Assert.AreEqual(JournalState.Unconfirmed, ReadOutcome(manualJournal, keeper.Path));
        Assert.AreEqual(JournalState.Moved, ReadOutcome(automaticJournal, item.File.Path));

        Assert.IsFalse(File.Exists(manualTarget));
        Assert.IsFalse(File.Exists(item.File.Path));
        foreach (var path in new[] { keeper.Path, automaticTarget })
        {
            Assert.AreEqual("same content", File.ReadAllText(path));
            Assert.AreEqual("same note", File.ReadAllText(path + ":note"));
        }
    }

    private async Task<CleanupItem> ScanWindowsPairAsync(bool withNamedStream = false)
    {
        var keeper = Put("9", "archive.bin", "same content");
        var candidate = Put("1", "copy.bin", "same content");
        if (withNamedStream)
        {
            File.WriteAllText(keeper + ":note", "same note");
            File.WriteAllText(candidate + ":note", "same note");
        }

        var scan = await new DuplicateScanner().ScanAsync(
            [new(Path.GetDirectoryName(keeper)!, 9), new(Path.GetDirectoryName(candidate)!, 1)], Options);
        Assert.IsEmpty(scan.Issues, string.Join(Environment.NewLine, scan.Issues));
        var item = CleanupPlan.Create(scan.Files).Items.Single();
        Assert.AreEqual(candidate, item.File.Path);
        Assert.AreEqual(keeper, item.Keeper?.Path);
        return item;
    }

    private RecycleResult RunWithJournal(CleanupItem item, Bin bin, out string journalPath)
    {
        using var journal = new FileOperationJournal(Path.Combine(_dir, "journal"));
        journalPath = journal.FileName;
        return new CleanupService(bin).Execute([item], journal, null, CancellationToken.None).Single();
    }

    private static FileStamp ReadStamp(string path)
    {
        using var file = File.OpenRead(path);
        return new WindowsFileFacts().Read(file);
    }

    private static JournalState ReadOutcome(string path, string expectedSource)
    {
        using var journal = FileOperationJournal.OpenPending(path);
        Assert.IsNotNull(journal);
        var entry = journal.ReadReport().Entries.Single();
        Assert.AreEqual(expectedSource, entry.Source);
        return entry.State;
    }
}
