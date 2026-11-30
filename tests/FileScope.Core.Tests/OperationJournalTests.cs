using System.Diagnostics;
using FileScope.Core.Files;
using FileScope.TestSupport;

namespace FileScope.Core.Tests;

[TestClass]
public sealed class OperationJournalTests
{
    [TestMethod]
    public async Task KillingTheMoverLeavesOneConfirmedOneUnclearAndOneUntouchedFile()
    {
        const string fixtureVariable = "FILESCOPE_JOURNAL_CRASH_FIXTURE";
        if (Environment.GetEnvironmentVariable(fixtureVariable) is { } childRoot)
        {
            MoveUntilKilled(childRoot);
            Assert.Fail("The child process returned from the blocked move.");
        }

        var root = Directory.CreateTempSubdirectory("FileScope-crash-").FullName;
        var sources = SourcePaths(root);
        foreach (var path in sources) File.WriteAllText(path, Path.GetFileName(path));

        try
        {
            var assembly = typeof(OperationJournalTests).Assembly.Location;
            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, WorkingDirectory = root, RedirectStandardInput = true, CreateNoWindow = true };
            start.ArgumentList.Add(assembly);
            start.ArgumentList.Add("--filter");
            start.ArgumentList.Add($"FullyQualifiedName={typeof(OperationJournalTests).FullName}.{nameof(KillingTheMoverLeavesOneConfirmedOneUnclearAndOneUntouchedFile)}");
            start.Environment[fixtureVariable] = root;

            using var process = Process.Start(start)!;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            try
            {
                while (!File.Exists(Path.Combine(root, "ready")))
                {
                    if (process.HasExited) Assert.Fail($"The child exited before the second move (exit {process.ExitCode}).");
                    await Task.Delay(25, timeout.Token);
                }
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(timeout.Token);
            }
            finally
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            }

            using var input = FileOperationJournal.OpenPending(FileOperationJournal.PendingFiles(root).Single());
            Assert.IsNotNull(input);
            var report = input.ReadReport();
            CollectionAssert.AreEqual(sources, report.Entries.Select(entry => entry.Source).ToArray());
            CollectionAssert.AreEqual(new[] { JournalState.Moved, JournalState.Unconfirmed, JournalState.Pending },
                report.Entries.Select(entry => entry.State).ToArray());
            Assert.AreEqual("moved", report.DestinationFolder);

            foreach (var path in sources.Take(2))
            {
                Assert.IsFalse(File.Exists(path));
                Assert.AreEqual(Path.GetFileName(path), File.ReadAllText(Path.Combine(root, "moved", Path.GetFileName(path))));
            }
            Assert.AreEqual(Path.GetFileName(sources[2]), File.ReadAllText(sources[2]));
        }
        finally { await TestDirectory.DeleteAsync(root); }
    }

    private static readonly string[] Names = ["first", "zweite 中文", "last"];
    private static string[] SourcePaths(string root) => Names.Select(name => Path.Combine(root, name)).ToArray();

    private static void MoveUntilKilled(string root)
    {
        var sources = SourcePaths(root);
        using var journal = new FileOperationJournal(root);
        var mover = new FileMoveService((source, destination) =>
        {
            File.Move(source, destination, overwrite: false);
            if (source != sources[1]) return;

            // The filesystem has moved this file. The service has not returned to record the outcome.
            File.WriteAllText(Path.Combine(root, "ready"), "moved");
            using var input = Console.OpenStandardInput();
            input.ReadByte();
            throw new InvalidOperationException("The parent disconnected without terminating the test process.");
        });
        mover.MoveToSubfolder(sources, "moved", new HashSet<string>(), journal);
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
    [DataRow(1, 0)]
    [DataRow(2, 0)]
    [DataRow(3, 1)]
    public async Task AJournalWriteFailureStopsBeforeTheNextFile(int failOnFlush, int moved)
    {
        var root = Directory.CreateTempSubdirectory("FileScope-journal-").FullName;
        try
        {
            var paths = SourcePaths(root);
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
