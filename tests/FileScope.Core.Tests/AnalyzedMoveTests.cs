using FileScope.Core.Checksums;
using FileScope.Core.Files;
using FileScope.Core.Models;
using FileScope.Core.Services;

namespace FileScope.Core.Tests;

public sealed partial class CoreTests
{
    [TestMethod]
    [DataRow(false, DisplayName = "Changed contents with the original size and modification time")]
    [DataRow(true, DisplayName = "Different file with the original size and modification time")]
    public async Task AnalyzedMoveSkipsChangedSourceAndContinuesTheBatch(bool replace)
    {
        if (!OperatingSystem.IsWindows()) Assert.Inconclusive("Windows file identity and change time are required.");
        var source = CreatePlainFile();
        var next = Path.Combine(_directory, "next.bin");
        File.Copy(source, next);
        var timestamp = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(source, timestamp);
        var analyzer = new FileAnalysisService(new StreamChecksumService(new ChecksumStrategyFactory()), new StubSignatures());
        var options = new AnalysisOptions([ChecksumAlgorithm.SHA256], true);
        var first = await analyzer.AnalyzeAsync(source, options);
        var second = await analyzer.AnalyzeAsync(next, options);
        Assert.IsNotNull(first.FileVersion);
        Assert.IsNotNull(second.FileVersion);

        var updated = replace ? Path.Combine(_directory, "replacement.bin") : source;
        File.WriteAllText(updated, "xyz");
        File.SetLastWriteTimeUtc(updated, timestamp);
        if (replace) File.Move(updated, source, overwrite: true);
        var versions = new Dictionary<string, WindowsFileInformation?> { [source] = first.FileVersion, [next] = second.FileVersion };
        var mover = new FileMoveService();
        var listed = new HashSet<string> { source, next };
        using var journal = new FileOperationJournal(Path.Combine(_directory, "journal"));
        var results = mover.MoveToSubfolder([source, next], "unsigned", listed, new(versions, new HashSet<string> { "unsigned" }), journal);

        CollectionAssert.AreEqual(new[] { FileMoveOutcome.SourceChanged, FileMoveOutcome.Moved }, results.Select(r => r.Outcome).ToArray());
        Assert.IsFalse(results[0].Unconfirmed);
        Assert.AreEqual("xyz", File.ReadAllText(source));
        Assert.IsFalse(File.Exists(results[0].DestinationPath));
        var moved = results[1].DestinationPath!;
        Assert.AreEqual("abc", File.ReadAllText(moved));
        Assert.AreEqual(second.FileVersion.Identity, results[1].DestinationVersion?.Identity);

        // A row can subsequently select another signer. Its version must include the completed rename.
        versions[moved] = results[1].DestinationVersion;
        var again = mover.MoveToSubfolder([moved], "expired", listed, new(versions, new HashSet<string> { "expired" }), null).Single();
        Assert.AreEqual(FileMoveOutcome.Moved, again.Outcome, again.Detail);
        Assert.AreEqual("abc", File.ReadAllText(again.DestinationPath!));
    }

    [TestMethod]
    public async Task ReplacementDuringTheJournalFlushCannotChangeWhichFileMoves()
    {
        if (!OperatingSystem.IsWindows()) Assert.Inconclusive("Windows sharing and rename by handle are required.");
        var source = CreatePlainFile();
        var other = Path.Combine(_directory, "other.bin");
        File.WriteAllText(other, "xyz");
        var analyzer = new FileAnalysisService(new StreamChecksumService(new ChecksumStrategyFactory()), new StubSignatures());
        var original = await analyzer.AnalyzeAsync(source, new AnalysisOptions([], true));
        var versions = new Dictionary<string, WindowsFileInformation?> { [source] = original.FileVersion };
        var flushes = 0;
        var replacementBlocked = false;
        using var journal = new FileOperationJournal(Path.Combine(_directory, "journal"), stream =>
        {
            stream.Flush();
            if (++flushes != 2) return;
            try { File.Move(other, source, overwrite: true); }
            catch (Exception ex) when (ex.HResult is unchecked((int)0x80070005) or unchecked((int)0x80070020))
            {
                // Windows can deny replacing an open target with access denied or a sharing violation.
                replacementBlocked = true;
            }
        });
        var result = new FileMoveService().MoveToSubfolder([source], "unsigned", new HashSet<string>(),
            new(versions, new HashSet<string> { "unsigned" }), journal).Single();
        Assert.AreEqual(FileMoveOutcome.Moved, result.Outcome, result.Detail);
        Assert.AreEqual(3, flushes);
        Assert.IsTrue(replacementBlocked);
        Assert.AreEqual("abc", File.ReadAllText(result.DestinationPath!));
        Assert.AreEqual("xyz", File.ReadAllText(other));
    }

    [TestMethod]
    public void MissingAnalysisVersionDoesNotMoveAFileOrCreateItsStatusFolder()
    {
        var source = CreatePlainFile();
        var missing = new Dictionary<string, WindowsFileInformation?> { [source] = null };
        var result = new FileMoveService().MoveToSubfolder([source], "unsigned", new HashSet<string>(),
            new(missing, new HashSet<string> { "unsigned" }), null).Single();
        Assert.AreEqual(FileMoveOutcome.SourceUnverified, result.Outcome);
        Assert.IsTrue(File.Exists(source));
        Assert.IsFalse(Directory.Exists(Path.Combine(_directory, "unsigned")));
    }
}
