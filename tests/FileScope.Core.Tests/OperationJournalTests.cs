using FileScope.Core.Files;
using FileScope.TestSupport;

namespace FileScope.Core.Tests;

[TestClass]
public sealed class OperationJournalTests
{
    [TestMethod]
    public Task KillingTheMoverLeavesOneConfirmedOneUnclearAndOneUntouchedFile() =>
        JournalCrashCheck.RunAsync(typeof(OperationJournalTests), nameof(KillingTheMoverLeavesOneConfirmedOneUnclearAndOneUntouchedFile),
            "moved", (root, paths, move) =>
            {
                using var journal = new FileOperationJournal(root);
                new FileMoveService(move).MoveToSubfolder(paths, "moved", new HashSet<string>(), journal);
                return Task.CompletedTask;
            });

    [TestMethod]
    public async Task AnIncompleteLastRecordPreservesTheDurablePrefixAndActiveInstancesAreSkipped()
    {
        var directory = Directory.CreateTempSubdirectory("FileScope-journal-").FullName;
        try
        {
            string path;
            using (var journal = new FileOperationJournal(directory))
            {
                journal.Prepare(["a", "b", "c"]);
                journal.Starting(0);
                journal.Finish(0, true);
                journal.Starting(1);
                path = journal.FileName;
                Assert.IsNull(FileOperationJournal.OpenPending(path));
            }

            // Even complete JSON lacks its commit marker if the final newline is missing.
            File.AppendAllText(path, """{"Index":1,"State":"Moved","Detail":null}""");
            using var reader = FileOperationJournal.OpenPending(path);
            Assert.IsNotNull(reader);
            var states = reader.ReadReport().Entries.Select(entry => entry.State).ToArray();
            CollectionAssert.AreEqual(new[] { JournalState.Moved, JournalState.Unconfirmed, JournalState.Pending }, states);
        }
        finally { await TestDirectory.DeleteAsync(directory); }
    }

    [TestMethod]
    [DataRow(1, 0)]
    [DataRow(2, 0)]
    [DataRow(3, 1)]
    public async Task AJournalWriteFailureStopsBeforeTheNextFile(int failOnFlush, int moved)
    {
        var root = Directory.CreateTempSubdirectory("FileScope-journal-").FullName;
        try
        {
            var paths = JournalCrashCheck.SourcePaths(root);
            foreach (var path in paths) File.WriteAllText(path, "test data");

            var writes = 0;
            using var journal = new FileOperationJournal(root, stream =>
            {
                if (++writes == failOnFlush) throw new IOException("Injected storage failure.");
                stream.Flush(true);
            });
            var mover = new FileMoveService();
            if (failOnFlush == 1)
                Assert.Throws<IOException>(() => mover.MoveToSubfolder(paths, "moved", new HashSet<string>(), journal));
            else
            {
                var results = mover.MoveToSubfolder(paths, "moved", new HashSet<string>(), journal);
                Assert.HasCount(paths.Length, results);
                Assert.AreEqual(moved, results.Count(result => result.Outcome == FileMoveOutcome.Moved));
                Assert.AreEqual(paths.Length - moved, results.Count(result => result.Outcome == FileMoveOutcome.Cancelled));
            }

            Assert.IsNotNull(journal.WriteError);
            Assert.Throws<IOException>(journal.Acknowledge);
            CollectionAssert.AreEqual(paths.Skip(moved).ToArray(), paths.Where(File.Exists).ToArray());
            Assert.AreEqual(moved, paths.Count(path => File.Exists(Path.Combine(root, "moved", Path.GetFileName(path)))));
        }
        finally { await TestDirectory.DeleteAsync(root); }
    }
}
