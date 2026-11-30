using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using FileScope.Core.Files;

namespace FileScope.TestSupport;

/// <summary>Stops a child at the second file, before or after the real move, while its handoff is unconfirmed.</summary>
internal static class JournalCrashCheck
{
    private const string FixtureVariable = "FILESCOPE_JOURNAL_CRASH_FIXTURE";
    private static readonly string[] Names = ["1-first", "2-zweite 中文", "3-last"];

    internal static string[] SourcePaths(string directory) => Names.Select(name => Path.Combine(directory, name)).ToArray();

    internal static async Task RunAsync(Type fixture, string? destinationFolder, bool stopBeforeSecondMove,
        Func<string, string[], Action<string, string>, Task> runBatch, [CallerMemberName] string testMethod = "")
    {
        if (Environment.GetEnvironmentVariable(FixtureVariable) is { } name)
        {
            Assert.AreEqual(Path.GetFileName(name), name);
            Assert.StartsWith("FileScope-crash-", name);
            var childRoot = Path.Combine(Path.GetTempPath(), name);
            var candidates = SourcePaths(Path.Combine(childRoot, "input"));
            await runBatch(childRoot, candidates, (source, target) =>
            {
                if (source == candidates[1] && stopBeforeSecondMove) WaitForTermination(childRoot);
                File.Move(source, target, overwrite: false);
                if (source == candidates[1]) WaitForTermination(childRoot);
            });
            Assert.Fail("The child returned from the blocked move.");
        }

        var root = Directory.CreateTempSubdirectory("FileScope-crash-").FullName;
        try
        {
            var input = Directory.CreateDirectory(Path.Combine(root, "input")).FullName;
            var sources = SourcePaths(input);
            foreach (var path in sources) File.WriteAllText(path, Path.GetFileName(path));
            if (destinationFolder == null)
            {
                var keepers = Directory.CreateDirectory(Path.Combine(root, "keepers"));
                foreach (var path in sources) File.Copy(path, Path.Combine(keepers.FullName, Path.GetFileName(path)));
            }

            var journalPath = await KillAtSecondMoveAsync(fixture, testMethod, root);
            Assert.AreEqual(journalPath, FileOperationJournal.PendingFiles(root).Single());
            using var recovered = await ClaimAfterExitAsync(journalPath);
            var report = recovered.ReadReport();
            Assert.AreEqual(destinationFolder, report.DestinationFolder);
            CollectionAssert.AreEqual(sources, report.Entries.Select(entry => entry.Source).ToArray());
            CollectionAssert.AreEqual(new[] { JournalState.Moved, JournalState.Unconfirmed, JournalState.Pending },
                report.Entries.Select(entry => entry.State).ToArray());

            for (var i = 0; i < sources.Length; i++)
            {
                var fileName = Path.GetFileName(sources[i]);
                var target = Path.Combine(input, "moved", fileName);
                var moved = i == 0 || (i == 1 && !stopBeforeSecondMove);
                Assert.AreEqual(!moved, File.Exists(sources[i]), sources[i]);
                Assert.AreEqual(moved, File.Exists(target), target);
                Assert.AreEqual(fileName, File.ReadAllText(moved ? target : sources[i]));
            }

            if (destinationFolder == null)
            {
                foreach (var keeper in SourcePaths(Path.Combine(root, "keepers")))
                    Assert.AreEqual(Path.GetFileName(keeper), File.ReadAllText(keeper));
            }
        }
        finally { await TestDirectory.DeleteAsync(root); }
    }

    private static void WaitForTermination(string root)
    {
        // Publish the actual journal owner's PID only once the marker can be read in full.
        var draft = Path.Combine(root, "writer.tmp");
        File.WriteAllText(draft, Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        File.Move(draft, Path.Combine(root, "ready"));

        using var input = Console.OpenStandardInput();
        input.ReadByte();
        throw new InvalidOperationException("The parent disconnected without terminating the test process.");
    }

    private static async Task<string> KillAtSecondMoveAsync(Type fixture, string testMethod, string root)
    {
        var assembly = fixture.Assembly.Location;
        // The apphost matches the test RID even when an x64 machine runs the x86 suite.
        var appHost = Path.ChangeExtension(assembly, OperatingSystem.IsWindows() ? ".exe" : null);
        var useAppHost = File.Exists(appHost);
        var start = new ProcessStartInfo(useAppHost ? appHost : "dotnet")
        {
            UseShellExecute = false, WorkingDirectory = root, RedirectStandardInput = true, CreateNoWindow = true
        };
        if (!useAppHost) start.ArgumentList.Add(assembly);
        start.ArgumentList.Add("--filter");
        start.ArgumentList.Add($"FullyQualifiedName={fixture.FullName}.{testMethod}");
        start.Environment[FixtureVariable] = Path.GetFileName(root);

        using var process = Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try
        {
            var marker = Path.Combine(root, "ready");
            while (!File.Exists(marker))
            {
                if (process.HasExited) Assert.Fail($"The child exited before the second move (exit {process.ExitCode}).");
                await Task.Delay(25, timeout.Token);
            }

            var journalPath = FileOperationJournal.PendingFiles(root).Single();
            using (var active = FileOperationJournal.OpenPending(journalPath))
                Assert.IsNull(active, "The paused writer must still own the journal.");

            // Waiting for the launcher alone does not wait for any descendant executing the test.
            using var writer = Process.GetProcessById(int.Parse(File.ReadAllText(marker), CultureInfo.InvariantCulture));
            var writerExited = writer.WaitForExitAsync(timeout.Token);
            process.Kill(entireProcessTree: true);
            await Task.WhenAll(writerExited, process.WaitForExitAsync(timeout.Token));
            return journalPath;
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    private static async Task<FileOperationJournal> ClaimAfterExitAsync(string path)
    {
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            var journal = FileOperationJournal.OpenPending(path);
            if (journal != null) return journal;

            Assert.IsTrue(File.Exists(path), $"The journal disappeared after the writer exited: {path}");
            if (elapsed.Elapsed >= TimeSpan.FromSeconds(5))
                throw new TimeoutException($"The journal stayed locked after the writer exited: {path}");

            await Task.Delay(25);
        }
    }
}
