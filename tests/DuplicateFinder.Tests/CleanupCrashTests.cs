using DuplicateFinder.Core.Abstractions;
using DuplicateFinder.Core.Models;
using DuplicateFinder.Core.Services;
using FileScope.Core.Checksums;
using FileScope.Core.Files;
using FileScope.Core.Models;
using FileScope.Core.Signatures;
using FileScope.TestSupport;

namespace DuplicateFinder.Tests;

[TestClass]
public sealed class CleanupCrashTests
{
    [TestMethod]
    public Task KillingCleanupAfterTheSecondTransferPreservesAllHighestPriorityCopies() =>
        JournalCrashCheck.RunAsync(typeof(CleanupCrashTests), null, stopBeforeSecondMove: false, CleanFilesAsync);

    [TestMethod]
    public Task KillingCleanupBeforeTheSecondTransferPreservesTheUnconfirmedCopyAndItsKeeper() =>
        JournalCrashCheck.RunAsync(typeof(CleanupCrashTests), null, stopBeforeSecondMove: true, CleanFilesAsync);

    private static async Task CleanFilesAsync(string root, string[] paths, Action<string, string> move)
    {
        var input = Path.GetDirectoryName(paths[0])!;
        var facts = new DuplicateTests.Facts();
        var scanner = new DuplicateScanner(facts, new StreamChecksumService(new ChecksumStrategyFactory()),
            new WindowsAuthenticodeInspector());
        var scan = await scanner.ScanAsync([new(input, 1), new(Path.Combine(root, "keepers"), 9)],
            new([ChecksumAlgorithm.SHA256], false, false, RevocationMode.OfflineCache));
        var plan = CleanupPlan.Create(scan.Files);
        CollectionAssert.AreEqual(paths, plan.Items.Select(item => item.File.Path).ToArray());

        var bin = Directory.CreateDirectory(Path.Combine(input, "moved")).FullName;
        using var journal = new FileOperationJournal(root);
        new CleanupService(new FixtureBin(bin, move), facts).Execute(plan.Items, journal, null, CancellationToken.None);
    }

    private sealed class FixtureBin(string directory, Action<string, string> move) : IRecycleBin
    {
        public void Recycle(string path, Action validate)
        {
            validate();
            move(path, Path.Combine(directory, Path.GetFileName(path)));
        }
    }
}
