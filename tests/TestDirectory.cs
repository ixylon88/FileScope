using System.Diagnostics;
using FileScope.Core.Files;

namespace FileScope.TestSupport;

internal static class TestDirectory
{
    internal static async Task<IDisposable> CreateDirectoryAliasAsync(string path, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            System.IO.Directory.CreateSymbolicLink(path, target);
            return new DirectoryAlias(path);
        }

        // A directory junction works on Windows without the symbolic link privilege.
        var command = new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            Arguments = "/d /v:off /c mklink /j \"%FILESCOPE_TEST_ALIAS%\" \"%FILESCOPE_TEST_TARGET%\"",
            UseShellExecute = false, CreateNoWindow = true
        };
        command.Environment["FILESCOPE_TEST_ALIAS"] = path;
        command.Environment["FILESCOPE_TEST_TARGET"] = target;
        using var process = Process.Start(command)!;
        await process.WaitForExitAsync().ConfigureAwait(false);
        if (process.ExitCode != 0) throw new System.IO.IOException("Could not create the test directory junction.");
        return new DirectoryAlias(path);
    }

    // Remove the junction itself while its target still exists, before recursively cleaning the fixture.
    private sealed class DirectoryAlias(string path) : IDisposable
    {
        public void Dispose() => System.IO.Directory.Delete(path, recursive: false);
    }

    internal static Task DeleteAsync(string path) =>
        RetrySharingViolationAsync(() => System.IO.Directory.Delete(path, recursive: true));

    // Windows can signal process exit just before it releases the writer's exclusive journal handle.
    internal static async Task<FileOperationJournal> ClaimJournalAfterExitAsync(string path)
    {
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            var journal = FileOperationJournal.OpenPending(path);
            if (journal != null) return journal;

            Assert.IsTrue(System.IO.File.Exists(path), $"The journal disappeared after the writer exited: {path}");
            if (elapsed.Elapsed >= TimeSpan.FromSeconds(5))
                throw new TimeoutException($"The journal stayed locked after the writer exited: {path}");

            await Task.Delay(25).ConfigureAwait(false);
        }
    }

    // A temporary reader can deny writes or deletion on Windows. A lasting lock still fails the test.
    internal static async Task RetrySharingViolationAsync(Action changeFixture)
    {
        const int sharingViolation = unchecked((int)0x80070020);
        const int lockViolation = unchecked((int)0x80070021);

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                changeFixture();
                return;
            }
            catch (System.IO.IOException ex) when (OperatingSystem.IsWindows() && attempt < 5
                && ex.HResult is sharingViolation or lockViolation)
            {
                await Task.Delay(50 << attempt).ConfigureAwait(false);
            }
        }
    }
}
