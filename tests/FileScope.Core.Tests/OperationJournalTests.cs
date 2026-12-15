using System.Text.Json;
using FileScope.Core.Files;
using FileScope.TestSupport;

namespace FileScope.Core.Tests;

[TestClass]
public sealed class OperationJournalTests
{
    [TestMethod]
    public Task KillingTheMoverLeavesOneConfirmedOneUnclearAndOneUntouchedFile() =>
        JournalRecoveryCheck.RunWithProcessKillAsync(typeof(OperationJournalTests), "moved", stopBeforeSecondMove: false, MoveFiles);

    [TestMethod]
    public Task KillingTheMoverBeforeTheSecondMoveLeavesTheUnconfirmedFileAtItsSource() =>
        JournalRecoveryCheck.RunWithProcessKillAsync(typeof(OperationJournalTests), "moved", stopBeforeSecondMove: true, MoveFiles);

    [TestMethod]
    public Task ACompletedMoveWithALostConfirmationLeavesTheReplacementUntouchedAndContinues() =>
        JournalRecoveryCheck.RunWithLostConfirmationAsync("moved", MoveFiles);

    private static Task MoveFiles(string root, string[] paths, Action<string, string> move)
    {
        using var journal = new FileOperationJournal(root);
        new FileMoveService(move).MoveToSubfolder(paths, "moved", new HashSet<string>(), journal);
        return Task.CompletedTask;
    }

    [TestMethod]
    public async Task VersionOneJournalsKeepTheirStateAndOutcomeNames()
    {
        var root = Directory.CreateTempSubdirectory("FileScope-journal-").FullName;
        try
        {
            var path = Path.Combine(root, $"{Guid.NewGuid():N}.jsonl");
            File.WriteAllLines(path,
            [
                """{"Version":1,"StartedAt":"2026-01-01T00:00:00Z","Sources":["a","b"],"DestinationFolder":null}""",
                """{"Index":0,"State":"Skipped","Detail":"legacy"}""",
                """{"Index":1,"State":"Skipped","Detail":null,"Outcome":"TargetExists","DestinationPath":"moved/b"}"""
            ]);
            using var reader = FileOperationJournal.OpenPending(path);
            Assert.IsNotNull(reader);
            var report = reader.ReadReport();
            JournalEntry[] expected = [new("a", JournalState.Skipped, "legacy"),
                new("b", JournalState.Skipped, Outcome: FileMoveOutcome.TargetExists, DestinationPath: "moved/b")];
            CollectionAssert.AreEqual(expected, report.Entries.ToArray());

            string written;
            using (var writer = new FileOperationJournal(root))
            {
                writer.Prepare(["b"]);
                writer.Finish(0, new FileMoveResult("b", "moved/b", FileMoveOutcome.TargetExists));
                written = writer.FileName;
            }
            using var receipt = JsonDocument.Parse(File.ReadLines(written).Last());
            Assert.AreEqual("Skipped", receipt.RootElement.GetProperty("State").GetString());
            Assert.AreEqual("TargetExists", receipt.RootElement.GetProperty("Outcome").GetString());
        }
        finally { await TestDirectory.DeleteAsync(root); }
    }

    [TestMethod]
    public async Task ChangingTheSelectionAfterThePlanIsWrittenCannotRedirectAMove()
    {
        var root = Directory.CreateTempSubdirectory("FileScope-move-").FullName;
        try
        {
            var first = Path.Combine(root, "first");
            var second = Path.Combine(root, "second");
            var unselected = Path.Combine(root, "unselected");
            foreach (var path in new[] { first, second, unselected }) File.WriteAllText(path, Path.GetFileName(path));

            string[] selection = [first, second];
            using (var journal = new FileOperationJournal(root, stream =>
            {
                stream.Flush(flushToDisk: true);
                selection[1] = unselected;
            }))
            {
                var results = new FileMoveService().MoveToSubfolder(selection, "moved", new HashSet<string>(), journal);
                Assert.AreEqual(unselected, selection[1]);
                CollectionAssert.AreEqual(new[] { first, second }, results.Select(result => result.SourcePath).ToArray());
                Assert.IsTrue(results.All(result => result.Outcome == FileMoveOutcome.Moved));
            }

            var folder = Path.Combine(root, "moved");
            Assert.AreEqual("unselected", File.ReadAllText(unselected));
            Assert.IsFalse(File.Exists(Path.Combine(folder, "unselected")));
            Assert.AreEqual("first", File.ReadAllText(Path.Combine(folder, "first")));
            Assert.AreEqual("second", File.ReadAllText(Path.Combine(folder, "second")));

            using var reader = FileOperationJournal.OpenPending(FileOperationJournal.PendingFiles(root).Single());
            Assert.IsNotNull(reader);
            JournalEntry[] expected = [new(first, JournalState.Moved, Outcome: FileMoveOutcome.Moved, DestinationPath: Path.Combine(folder, "first")),
                new(second, JournalState.Moved, Outcome: FileMoveOutcome.Moved, DestinationPath: Path.Combine(folder, "second"))];
            CollectionAssert.AreEqual(expected, reader.ReadReport().Entries.ToArray());
        }
        finally { await TestDirectory.DeleteAsync(root); }
    }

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
    [DataRow(1, JournalState.Moved, DisplayName = "A move receipt without a handoff is rejected")]
    [DataRow(0, JournalState.Skipped, DisplayName = "A confirmed move cannot be changed to skipped")]
    [DataRow(2, JournalState.Unconfirmed, DisplayName = "A receipt cannot introduce an unplanned file")]
    public async Task InvalidReceiptsLeaveTheOriginalJournalAvailable(int index, JournalState state)
    {
        var directory = Directory.CreateTempSubdirectory("FileScope-journal-").FullName;
        try
        {
            string path;
            using (var writer = new FileOperationJournal(directory))
            {
                writer.Prepare(["first", "second"]);
                writer.Starting(0);
                writer.Finish(0, true);
                path = writer.FileName;
            }

            var receipt = JsonSerializer.Serialize(new { Index = index, State = state, Detail = (string?)null });
            File.AppendAllText(path, receipt + "\n");
            var original = File.ReadAllBytes(path);

            using (var reader = FileOperationJournal.OpenPending(path))
            {
                Assert.IsNotNull(reader);
                Assert.AreEqual(2, reader.ReadSummary().FileCount, "the intact plan remains visible in the inbox");
                Assert.Throws<InvalidDataException>(reader.ReadReport);
            }

            Assert.AreEqual(path, FileOperationJournal.PendingFiles(directory).Single());
            CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
        }
        finally { await TestDirectory.DeleteAsync(directory); }
    }

    [TestMethod]
    public async Task ATargetCreatedAfterTheExistenceCheckSurvivesTheMove()
    {
        var root = Directory.CreateTempSubdirectory("FileScope-move-").FullName;
        try
        {
            var source = Path.Combine(root, "first.bin");
            var next = Path.Combine(root, "second.bin");
            File.WriteAllText(source, "original source");
            File.WriteAllText(next, "next file");

            var folder = Path.Combine(root, "moved");
            var target = Path.Combine(folder, Path.GetFileName(source));
            var journalDirectory = Path.Combine(root, "journal");
            var targetCreated = false;
            using (var journal = new FileOperationJournal(journalDirectory, stream =>
            {
                stream.Flush(flushToDisk: true);
                // The plan precedes folder creation. The first handoff is flushed after the target check.
                if (targetCreated || !Directory.Exists(folder)) return;

                File.WriteAllText(target, "created by someone else");
                targetCreated = true;
            }))
            {
                var results = new FileMoveService().MoveToSubfolder([source, next], "moved", new HashSet<string>(), journal);
                Assert.IsTrue(targetCreated);
                Assert.IsTrue(results[0].Unconfirmed);
                Assert.AreEqual(FileMoveOutcome.Moved, results[1].Outcome);
            }

            Assert.AreEqual("original source", File.ReadAllText(source));
            Assert.AreEqual("created by someone else", File.ReadAllText(target));
            Assert.IsFalse(File.Exists(next));
            Assert.AreEqual("next file", File.ReadAllText(Path.Combine(folder, Path.GetFileName(next))));

            using var reader = FileOperationJournal.OpenPending(FileOperationJournal.PendingFiles(journalDirectory).Single());
            Assert.IsNotNull(reader);
            var states = reader.ReadReport().Entries.Select(entry => entry.State).ToArray();
            CollectionAssert.AreEqual(new[] { JournalState.Unconfirmed, JournalState.Moved }, states);
        }
        finally { await TestDirectory.DeleteAsync(root); }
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
            var paths = JournalRecoveryCheck.SourcePaths(root);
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
