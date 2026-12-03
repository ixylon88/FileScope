using FileScope.Core.Files;
using DuplicateFinder.Core.Abstractions;
using DuplicateFinder.Core.Files;
using DuplicateFinder.Core.Models;

namespace DuplicateFinder.Core.Services;

public sealed class CleanupService
{
    private readonly IRecycleBin _bin;
    private readonly IFileFacts _facts;

    public CleanupService(IRecycleBin bin) : this(bin, new WindowsFileFacts()) { }
    internal CleanupService(IRecycleBin bin, IFileFacts facts) { _bin = bin; _facts = facts; }

    public IReadOnlyList<RecycleResult> Execute(IEnumerable<CleanupItem> selection,
        IProgress<ScanProgress>? progress = null, CancellationToken token = default) =>
        Execute(selection, null, progress, token);

    public IReadOnlyList<RecycleResult> Execute(IEnumerable<CleanupItem> selection, FileOperationJournal? journal,
        IProgress<ScanProgress>? progress, CancellationToken token)
    {
        if (journal != null)
        {
            // Keep both candidates and their keepers fixed for the journal and the subsequent shell calls.
            var items = selection.ToArray();
            journal.Prepare(items.Select(item => item.File.Path).ToArray());
            selection = items;
        }

        var results = new List<RecycleResult>();
        foreach (var item in selection)
        {
            if (token.IsCancellationRequested) break;
            var index = results.Count;
            try
            {
                progress?.Report(new(ScanStage.Recycle, item.File.Path, index, 0));
                var result = RecycleOne(item, journal, index, token);
                results.Add(result);
                journal?.Finish(index, result.Moved, result.Reason);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (IOException) when (journal?.WriteError != null) { break; }
        }

        return results;
    }

    private RecycleResult RecycleOne(CleanupItem item, FileOperationJournal? journal, int index, CancellationToken token)
    {
        try
        {
            Recycle(item, journal, index, token);
            return new(item.File, true, null);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        // The shell can translate failures to several managed exception types. A failed journal stops the batch.
        catch (Exception ex) when (journal?.WriteError == null && ex is not OutOfMemoryException)
        {
            // The missing path may be a keeper or a named stream, rather than the candidate.
            return new(item.File, false, ex.Message, journal?.IsUnconfirmed(index) == true) { NotFound = MissingPath.From(ex) };
        }
    }

    private void Recycle(CleanupItem item, FileOperationJournal? journal, int index, CancellationToken token)
    {
        var candidate = item.File;
        using var source = FileAccessChecks.OpenVerified(candidate, _facts, movable: true);
        using var keeper = OpenKeeper(item, out var keeperFile, token);
        List<FileStream>? heldStreams = null;
        try
        {
            if (keeper != null && keeperFile != null)
            {
                if (candidate.IsHardLink || candidate.Root.Priority >= keeperFile.Root.Priority
                    || candidate.Variant <= 0 || candidate.Variant != keeperFile.Variant
                    || candidate.Stamp!.Key == keeperFile.Stamp!.Key || candidate.Manifest == null
                    || !candidate.Manifest.SequenceEqual(_facts.Streams(source))
                    || !candidate.Manifest.SequenceEqual(_facts.Streams(keeper))
                    || !BinaryComparison.Equal(new(candidate, source), new(keeperFile, keeper), token))
                {
                    throw new IOException("The verified copy has changed.");
                }

                // Sharing modes apply per stream. Deny writers on both files and
                // hold the keeper against deletion for the entire shell operation.
                foreach (var stream in candidate.Manifest)
                {
                    var a = FileAccessChecks.Open(candidate.Path + stream.Suffix, movable: true);
                    (heldStreams ??= []).Add(a);
                    var b = FileAccessChecks.Open(keeperFile.Path + stream.Suffix);
                    heldStreams.Add(b);
                    if (!BinaryComparison.Equal(new(candidate, a), new(keeperFile, b), token))
                        throw new IOException("A named stream has changed.");
                }
            }

            void Validate()
            {
                token.ThrowIfCancellationRequested();
                // The shell resolves a path. Check that it still names the same
                // scanned file, and that neither side acquired a new stream.
                using var current = FileAccessChecks.OpenVerified(candidate, _facts, movable: true);
                if (keeper == null || keeperFile == null) return;
                using var reference = FileAccessChecks.OpenVerified(keeperFile, _facts);
                if (!candidate.Manifest!.SequenceEqual(_facts.Streams(current)) ||
                    !candidate.Manifest!.SequenceEqual(_facts.Streams(reference)))
                {
                    throw new IOException("The stream list has changed.");
                }
            }

            Validate();
            _bin.Recycle(candidate.Path, () =>
            {
                if (journal == null) Validate();
                else journal.Starting(index, Validate);
            });
        }
        finally
        {
            if (heldStreams != null)
            {
                foreach (var stream in heldStreams) stream.Dispose();
            }
        }
    }

    private FileStream? OpenKeeper(CleanupItem item, out FoundFile? keeper, CancellationToken token)
    {
        keeper = item.Keeper;
        if (keeper is null) return null; // Explicit manual selection.

        // Select the reference before comparing or invoking the shell. A failed handoff must never be retried.
        foreach (var alternate in item.AlternateKeepers.Span)
        {
            token.ThrowIfCancellationRequested();
            try { return FileAccessChecks.OpenVerified(keeper, _facts); }
            catch (Exception ex) when (FileAccessChecks.Expected(ex)) { keeper = alternate; }
        }

        token.ThrowIfCancellationRequested();
        return FileAccessChecks.OpenVerified(keeper, _facts);
    }
}
