using System.Diagnostics;
using FileScope.Core.Files;

namespace FileScope.TestSupport;

/// <summary>Stops a child test between a real move in a private fixture and the production service's receipt.</summary>
internal static class JournalCrashCheck
{
    private const string FixtureVariable = "FILESCOPE_JOURNAL_CRASH_FIXTURE";
    private static readonly string[] Names = ["1-first", "2-zweite 中文", "3-last"];

    internal static string[] SourcePaths(string directory) => Names.Select(name => Path.Combine(directory, name)).ToArray();

    internal static async Task RunAsync(Type fixture, string testMethod, string? destinationFolder,
        Func<string, string[], Action<string, string>, Task> runBatch)
    {
        if (Environment.GetEnvironmentVariable(FixtureVariable) is { } name)
        {
            Assert.AreEqual(Path.GetFileName(name), name);
            Assert.StartsWith("FileScope-crash-", name);
            var childRoot = Path.Combine(Path.GetTempPath(), name);
            var candidates = SourcePaths(Path.Combine(childRoot, "input"));
            await runBatch(childRoot, candidates, (source, target) =>
            {
                File.Move(source, target, overwrite: false);
                if (source != candidates[1]) return;

                File.WriteAllText(Path.Combine(childRoot, "ready"), "moved");
                using var input = Console.OpenStandardInput();
                input.ReadByte();
                throw new InvalidOperationException("The parent disconnected without terminating the test process.");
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

            await KillAfterSecondMoveAsync(fixture, testMethod, root);

            using var recovered = FileOperationJournal.OpenPending(FileOperationJournal.PendingFiles(root).Single());
            Assert.IsNotNull(recovered);
            var report = recovered.ReadReport();
            Assert.AreEqual(destinationFolder, report.DestinationFolder);
            CollectionAssert.AreEqual(sources, report.Entries.Select(entry => entry.Source).ToArray());
            CollectionAssert.AreEqual(new[] { JournalState.Moved, JournalState.Unconfirmed, JournalState.Pending },
                report.Entries.Select(entry => entry.State).ToArray());

            foreach (var path in sources.Take(2))
            {
                Assert.IsFalse(File.Exists(path));
                Assert.AreEqual(Path.GetFileName(path), File.ReadAllText(Path.Combine(input, "moved", Path.GetFileName(path))));
            }
            Assert.AreEqual(Path.GetFileName(sources[2]), File.ReadAllText(sources[2]));
            if (destinationFolder == null)
            {
                foreach (var keeper in SourcePaths(Path.Combine(root, "keepers")))
                    Assert.AreEqual(Path.GetFileName(keeper), File.ReadAllText(keeper));
            }
        }
        finally { await TestDirectory.DeleteAsync(root); }
    }

    private static async Task KillAfterSecondMoveAsync(Type fixture, string testMethod, string root)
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
    }
}
