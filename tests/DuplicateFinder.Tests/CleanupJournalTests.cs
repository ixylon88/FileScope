using DuplicateFinder.Core.Models;
using DuplicateFinder.Core.Services;
using FileScope.Core.Files;

namespace DuplicateFinder.Tests;

public sealed partial class DuplicateTests
{
    [TestMethod]
    public async Task ChangingTheSelectionDuringCleanupCannotSubstituteAManualRemovalOfTheKeeper()
    {
        var keeper = Put("9", "keep", "same");
        var first = Put("1", "a", "same");
        var second = Put("1", "b", "same");
        var files = (await ScanAsync()).Files;
        var selection = CleanupPlan.Create(files).Items.ToArray();
        var manualRemoval = new CleanupItem(files.Single(file => file.Path == keeper), null);
        var progress = new Stages(update =>
        {
            if (update.Path == first) selection[1] = manualRemoval;
        });

        var trash = Directory.CreateDirectory(Path.Combine(_dir, "trash")).FullName;
        var bin = new DirectoryRecycleBin(trash, File.Move);
        using (var journal = new FileOperationJournal(_dir))
        {
            var results = new CleanupService(bin, _facts).Execute(selection, journal, progress, CancellationToken.None);
            Assert.AreSame(manualRemoval, selection[1]);
            CollectionAssert.AreEqual(new[] { first, second }, results.Select(result => result.File.Path).ToArray());
            Assert.IsTrue(results.All(result => result.Moved));
        }

        Assert.AreEqual("same", File.ReadAllText(keeper));
        Assert.IsFalse(File.Exists(Path.Combine(trash, "keep")));
        Assert.AreEqual("same", File.ReadAllText(Path.Combine(trash, "a")));
        Assert.AreEqual("same", File.ReadAllText(Path.Combine(trash, "b")));

        using var reader = FileOperationJournal.OpenPending(FileOperationJournal.PendingFiles(_dir).Single());
        Assert.IsNotNull(reader);
        JournalEntry[] expected = [new(first, JournalState.Moved), new(second, JournalState.Moved)];
        CollectionAssert.AreEqual(expected, reader.ReadReport().Entries.ToArray());
    }

    [TestMethod]
    public async Task JournalDistinguishesRefusedValidationFromAnUnconfirmedShellHandoff()
    {
        var keeper = Put("9", "keep", "same");
        var missing = Put("1", "a", "same");
        var ambiguous = Put("1", "b", "same");
        var moved = Put("1", "c", "same");
        var plan = CleanupPlan.Create((await ScanAsync()).Files);
        _facts.Missing.Add(missing);

        var calls = 0;
        var bin = new Bin(beforeReturn: () =>
        {
            if (++calls == 1) throw new IOException("The shell did not confirm the operation.");
        });
        var directory = Path.Combine(_dir, "journal");
        using (var journal = new FileOperationJournal(directory))
        {
            var results = new CleanupService(bin, _facts).Execute(plan.Items, journal, null, CancellationToken.None);
            Assert.HasCount(3, results);
            Assert.IsFalse(results[0].Unconfirmed);
            Assert.IsTrue(results[1].Unconfirmed);
            Assert.IsTrue(results[2].Moved);
        }

        using var stream = FileOperationJournal.OpenPending(FileOperationJournal.PendingFiles(directory).Single());
        Assert.IsNotNull(stream);
        var entries = stream.ReadReport().Entries;
        CollectionAssert.AreEqual(new[] { missing, ambiguous, moved }, entries.Select(entry => entry.Source).ToArray());
        CollectionAssert.AreEqual(new[] { JournalState.Skipped, JournalState.Unconfirmed, JournalState.Moved },
            entries.Select(entry => entry.State).ToArray());
        Assert.AreEqual("same", File.ReadAllText(keeper));
        Assert.AreEqual(2, calls);
    }

    [TestMethod]
    public async Task CancellingAtTheFinalRecycleCheckLeavesTheNextFilePending()
    {
        var keeper = Put("9", "keep", "same");
        var first = Put("1", "a", "same");
        var cancelled = Put("1", "b", "same");
        var pending = Put("1", "c", "same");
        var plan = CleanupPlan.Create((await ScanAsync()).Files);

        using var stop = new CancellationTokenSource();
        var attempts = 0;
        var bin = new Bin(beforeValidate: () =>
        {
            if (++attempts == 2) stop.Cancel();
        });

        var directory = Path.Combine(_dir, "journal");
        using (var journal = new FileOperationJournal(directory))
        {
            var results = new CleanupService(bin, _facts).Execute(plan.Items, journal, null, stop.Token);
            var completed = results.Single();
            Assert.AreEqual(first, completed.File.Path);
            Assert.IsTrue(completed.Moved);
        }

        Assert.AreEqual(2, attempts);
        CollectionAssert.AreEqual(new[] { first }, bin.Paths);
        Assert.AreEqual("same", File.ReadAllText(keeper));
        Assert.AreEqual("same", File.ReadAllText(cancelled));
        Assert.AreEqual("same", File.ReadAllText(pending));

        using var reader = FileOperationJournal.OpenPending(FileOperationJournal.PendingFiles(directory).Single());
        Assert.IsNotNull(reader);
        var entries = reader.ReadReport().Entries;
        CollectionAssert.AreEqual(new[] { first, cancelled, pending }, entries.Select(entry => entry.Source).ToArray());
        CollectionAssert.AreEqual(new[] { JournalState.Moved, JournalState.Skipped, JournalState.Pending },
            entries.Select(entry => entry.State).ToArray());
    }

    [TestMethod]
    public async Task AnUnavailableJournalStopsCleanupBeforeAnyShellCall()
    {
        Put("9", "keep", "identical");
        var candidate = Put("1", "candidate", "identical");
        var plan = CleanupPlan.Create((await ScanAsync()).Files);
        using var journal = new FileOperationJournal(candidate); // A regular file cannot hold the journal.
        var bin = new Bin();
        Assert.Throws<IOException>(() => new CleanupService(bin, _facts).Execute(plan.Items, journal, null, CancellationToken.None));
        Assert.IsEmpty(bin.Paths);
        Assert.AreEqual("identical", File.ReadAllText(candidate));
    }
}
