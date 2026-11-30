using DuplicateFinder.Core.Models;
using DuplicateFinder.Core.Services;
using FileScope.Core.Files;

namespace DuplicateFinder.Tests;

public sealed partial class DuplicateTests
{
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
