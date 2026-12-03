using System.Diagnostics;
using DuplicateFinder.Core.Abstractions;
using DuplicateFinder.Core.Files;
using DuplicateFinder.Core.Models;
using FileScope.Core.Abstractions;
using FileScope.Core.Checksums;
using FileScope.Core.Files;
using FileScope.Core.Models;
using FileScope.Core.Signatures;

namespace DuplicateFinder.Core.Services;

public interface IDuplicateScanner
{
    Task<ScanResult> ScanAsync(IReadOnlyList<SearchRoot> roots, SearchOptions options,
        IProgress<ScanProgress>? progress = null, CancellationToken token = default);
}

public sealed class DuplicateScanner : IDuplicateScanner
{
    private readonly IFileFacts _facts;
    private readonly IChecksumService _checksums;
    private readonly ISignatureInspector _signatures;

    public DuplicateScanner() : this(new WindowsFileFacts(),
        new StreamChecksumService(new ChecksumStrategyFactory()), new WindowsAuthenticodeInspector())
    { }

    internal DuplicateScanner(IFileFacts facts, IChecksumService checksums, ISignatureInspector signatures)
    {
        _facts = facts;
        _checksums = checksums;
        _signatures = signatures;
    }

    /// <summary>Run on a worker. Publishes a complete snapshot only on successful completion.</summary>
    public async Task<ScanResult> ScanAsync(IReadOnlyList<SearchRoot> roots, SearchOptions options,
        IProgress<ScanProgress>? progress = null, CancellationToken token = default)
    {
        var issues = new List<ScanIssue>();
        var catalogs = options.Catalogs && OperatingSystem.IsWindows() ? new ScanCatalogs(_facts, issues, progress) : null;
        var files = Discover(roots, options.SizeRange, catalogs, issues, progress, token);
        var candidates = VerifySizePeers(files, options.SizeRange, issues, progress, token);

        // Metadata checks can remove hard links or leave a file with a unique size.
        var groups = candidates.GroupBy(file => file.Stamp!.Length).Where(group => group.Count() > 1).ToArray();
        var overview = Array.AsReadOnly(groups.Select(group => new SizeCandidateGroup(group.Key,
            Array.AsReadOnly(group.Select(file => file.Path).ToArray()))).ToArray());
        if (progress is IScanCandidateProgress observer) observer.CandidatesReady(overview);

        if (groups.Length > 0)
        {
            await HashCandidatesAsync(groups, options.Hashes, progress, token).ConfigureAwait(false);
            var hashGroups = GroupHashes(candidates, progress, token);
            if (hashGroups.Length > 0) Classify(hashGroups, options, catalogs, progress, token);
        }

        token.ThrowIfCancellationRequested();
        return new(files.AsReadOnly(), issues.AsReadOnly()) { CandidateGroups = overview };
    }

    private List<FoundFile> Discover(IReadOnlyList<SearchRoot> roots, FileSizeRange sizes, ScanCatalogs? catalogs,
        List<ScanIssue> issues, IProgress<ScanProgress>? progress, CancellationToken token)
    {
        var paths = new HashSet<string>(StringComparer.Ordinal);
        var identities = new HashSet<FileKey>();
        var files = new List<FoundFile>();
        var seen = 0;
        var updateClock = Stopwatch.StartNew();

        void ReportSearch(string path)
        {
            progress?.Report(new(ScanStage.Search, path, seen, 0));
            updateClock.Restart();
        }

        var selectedFiles = new Dictionary<string, SearchRoot>(FileSystemPathComparer.ForScan());
        var orderedRoots = OrderRoots(roots, selectedFiles, ReportSearch, issues, token);
        var completedDirectories = FolderScanner.TrackOverlappingRoots(orderedRoots.Select(root => root.Path).ToArray());
        // Leave an explicitly selected subtree for its own turn, preserving priority order even for hard-link aliases.
        var pendingRoots = completedDirectories == null ? null
            : orderedRoots.Select(root => root.Path).ToHashSet(completedDirectories.Comparer);
        Dictionary<string, SearchRoot>? incompleteRoots = null;
        var scanner = new FolderScanner(path => FileAccessChecks.IsRecycleDirectory(path) || pendingRoots?.Contains(path) == true);
        foreach (var root in orderedRoots)
        {
            pendingRoots?.Remove(root.Path);
            token.ThrowIfCancellationRequested();
            try
            {
                ReportSearch(root.Path);
                FileAccessChecks.CheckPath(root.Path);
                if (completedDirectories?.Contains(root.Path) == true) continue;

                var (directoryIssues, _) = scanner.WalkDirectories(root.Path, ReadDirectory, ReportSearch, completedDirectories, token);
                ReportSearch(root.Path);
                if (directoryIssues.Count > 0) RememberIncomplete(root);
                issues.AddRange(directoryIssues.Select(i => new ScanIssue(i.Path, i.Message) { NotFound = i.NotFound }));

                void ReadDirectory(string directory, Action<string, FileAttributes> subdirectory)
                {
                    var owner = OwnerOf(directory, root);
                    foreach (var entry in _facts.ListDirectory(directory))
                    {
                        token.ThrowIfCancellationRequested();
                        if ((entry.Attributes & FileAttributes.Directory) != 0)
                        {
                            subdirectory(entry.Path, entry.Attributes);
                            continue;
                        }

                        if (selectedFiles.Count > 0) selectedFiles.Remove(entry.Path);
                        IncludeFile(entry, owner);
                    }
                }
            }
            catch (Exception ex) when (FileAccessChecks.Expected(ex))
            {
                issues.Add(new(root.Path, ex));
                RememberIncomplete(root);
            }
        }

        ReadSelectedFiles(selectedFiles, IncludeFile, ReportSearch, issues, token);
        return files;

        void IncludeFile(ListedEntry entry, SearchRoot folder)
        {
            seen++;
            if (progress != null && updateClock.ElapsedMilliseconds >= 150) ReportSearch(entry.Path);
            if (entry.Stamp is not { } listed)
            {
                if (!paths.Add(entry.Path)) return;
                var file = new FoundFile(entry.Path, folder);
                RecordIntakeError(file, entry.Error ?? new IOException($"Reparse point: {entry.Path}"), sizes, issues);
                if (sizes == default) files.Add(file);
                return;
            }

            // A loose catalog's own size is independent of the files it describes.
            var inRange = sizes.Includes(listed.Length);
            if (catalogs != null && CatalogSearch.IsCatalogPath(entry.Path))
                catalogs.Remember(entry.Path, inRange && listed.Key.Id != Guid.Empty ? listed.Key : null);
            if (!inRange || !paths.Add(entry.Path)) return;
            if (listed.Key.Id != Guid.Empty && !identities.Add(listed.Key)) return;
            files.Add(new FoundFile(entry.Path, folder, _facts) { Stamp = listed });
        }

        void RememberIncomplete(SearchRoot root)
        {
            if (completedDirectories != null)
                (incompleteRoots ??= new(completedDirectories.Comparer)).TryAdd(root.Path, root);
        }

        SearchRoot OwnerOf(string directory, SearchRoot root)
        {
            // Only an interrupted subtree can be reached again through another selected folder.
            if (incompleteRoots != null)
            {
                for (string? path = directory; path != null; path = Path.GetDirectoryName(path))
                {
                    if (incompleteRoots.TryGetValue(path, out var owner)) return owner;
                    if (path == root.Path) break;
                }
            }
            return root;
        }
    }

    private List<FoundFile> VerifySizePeers(List<FoundFile> files, FileSizeRange sizes, List<ScanIssue> issues,
        IProgress<ScanProgress>? progress, CancellationToken token)
    {
        var peers = FilesWithSizePeers(files, token);
        if (peers.Length == 0) return [];

        var verified = new List<FoundFile>(peers.Length);
        var identities = new HashSet<FileKey>();
        HashSet<FoundFile>? omitted = null;
        for (var index = 0; index < peers.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var file = peers[index];
            progress?.Report(new(ScanStage.Metadata, file.Path, index, peers.Length));
            try
            {
                FileAccessChecks.CheckPath(file.Path);
                var stamp = _facts.ReadMetadata(file.Path);
                if (!sizes.Includes(stamp.Length) || !identities.Add(stamp.Key))
                {
                    (omitted ??= []).Add(file);
                    continue;
                }
                file.Stamp = stamp;
                verified.Add(file);
            }
            catch (Exception ex) when (FileAccessChecks.Expected(ex))
            {
                RecordIntakeError(file, ex, sizes, issues);
                if (sizes != default) (omitted ??= []).Add(file);
            }
        }
        if (omitted != null) files.RemoveAll(omitted.Contains);
        return verified;
    }

    private static void RecordIntakeError(FoundFile file, Exception error, FileSizeRange sizes, List<ScanIssue> issues)
    {
        file.Stamp = null;
        if (sizes == default) file.RecordError(error);
        else issues.Add(new(file.Path, error));
    }

    private static List<SearchRoot> OrderRoots(IReadOnlyList<SearchRoot> roots, Dictionary<string, SearchRoot> selectedFiles,
        Action<string> report, List<ScanIssue> issues, CancellationToken token)
    {
        var ordered = new List<SearchRoot>(roots.Count);
        HashSet<string>? explorerPaths = null;
        foreach (var root in roots.OrderByDescending(root => root.Priority))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root.Path));
                if (root.AcceptFile)
                {
                    explorerPaths ??= new(selectedFiles.Comparer);
                    if (!explorerPaths.Add(path)) continue;
                    report(path);
                    if ((FileAccessChecks.CheckPath(path) & FileAttributes.Directory) == 0)
                    {
                        selectedFiles.Add(path, new(Path.GetDirectoryName(path)!, root.Priority));
                        continue;
                    }
                }
                ordered.Add(root with { Path = path });
            }
            catch (Exception ex) when (FileAccessChecks.Expected(ex)) { issues.Add(new(root.Path, ex)); }
        }

        return ordered;
    }

    private void ReadSelectedFiles(Dictionary<string, SearchRoot> selectedFiles, Action<ListedEntry, SearchRoot> include,
        Action<string> report, List<ScanIssue> issues, CancellationToken token)
    {
        // Directory scans already consumed overlapping selections. For loose files, share one parent listing
        // and stop as soon as every selected name has its directory stamp. Never recurse into siblings.
        foreach (var group in selectedFiles.GroupBy(pair => pair.Value.Path, selectedFiles.Comparer))
        {
            token.ThrowIfCancellationRequested();
            var remaining = group.ToDictionary(pair => pair.Key, pair => pair.Value, selectedFiles.Comparer);
            report(group.Key);
            try
            {
                FileAccessChecks.CheckPath(group.Key);
                foreach (var entry in _facts.ListDirectory(group.Key))
                {
                    token.ThrowIfCancellationRequested();
                    if (!remaining.Remove(entry.Path, out var root)) continue;
                    if ((entry.Attributes & FileAttributes.Directory) != 0)
                        issues.Add(new(entry.Path, "The selected file is now a directory."));
                    else include(entry, root);
                    if (remaining.Count == 0) break;
                }
            }
            catch (Exception ex) when (FileAccessChecks.Expected(ex))
            { /* A provider may allow access to a selected file without permitting a parent listing. */ }

            foreach (var (path, root) in remaining)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var attributes = FileAccessChecks.CheckPath(path);
                    var info = new FileInfo(path);
                    include(new(path, attributes, new(default, info.Length, info.LastWriteTimeUtc, 0, null)), root);
                }
                catch (Exception ex) when (FileAccessChecks.Expected(ex)) { issues.Add(new(path, ex)); }
            }
            report(group.Key);
        }
    }

    // Keep discovery order and allocate comparison groups only for files that actually have a peer.
    private static FoundFile[] FilesWithSizePeers(List<FoundFile> files, CancellationToken token)
    {
        if (files.Count < 2) return [];

        var seen = new HashSet<long>();
        HashSet<long>? repeated = null;
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            if (file.Size is { } key && !seen.Add(key))
            {
                (repeated ??= []).Add(key);
            }
        }

        if (repeated is null) return [];
        return files.Where(file => file.Size is { } key && repeated.Contains(key)).ToArray();
    }

    private async Task HashCandidatesAsync(IGrouping<long, FoundFile>[] groups, IReadOnlyList<ChecksumAlgorithm> selected,
        IProgress<ScanProgress>? progress, CancellationToken token)
    {
        var total = groups.Sum(group => group.Count());
        var algorithms = SearchOptions.ComparisonHashes(selected);
        var completed = 0;

        foreach (var group in groups)
        {
            using var files = group.GetEnumerator();
            var filesOfSize = group.Count();
            if (OpenNext(files, filesOfSize) is not { } peer) continue;
            var firstPair = true;
            try
            {
                while (OpenNext(files, filesOfSize) is { } next)
                {
                    // Keep a verified peer open during each read. The newest file takes over
                    // for the next candidate so the earlier handle can close.
                    var previous = peer;
                    peer = next;
                    using (previous.Input)
                    {
                        if (firstPair)
                        {
                            await HashAsync(previous).ConfigureAwait(false);
                            firstPair = false;
                        }
                        await HashAsync(next).ConfigureAwait(false);
                    }
                }
            }
            finally { peer.Input.Dispose(); }
            if (firstPair) completed++; // The only remaining file had no readable peer.
        }

        (FoundFile File, FileStream Input, int FilesOfSize)? OpenNext(IEnumerator<FoundFile> files, int filesOfSize)
        {
            while (files.MoveNext())
            {
                token.ThrowIfCancellationRequested();
                var file = files.Current;
                progress?.Report(Status(ScanStage.OpenHashCandidate, file, filesOfSize));
                try { return (file, FileAccessChecks.OpenVerified(file, _facts), filesOfSize); }
                catch (Exception ex) when (FileAccessChecks.Expected(ex))
                {
                    file.RecordError(ex);
                    completed++;
                }
            }
            return null;
        }

        ScanProgress Status(string stage, FoundFile file, int filesOfSize) =>
            new(stage, file.Path, completed, total) { FilesOfSize = filesOfSize, SizeInBytes = file.Stamp!.Length };

        async Task HashAsync((FoundFile File, FileStream Input, int FilesOfSize) entry)
        {
            token.ThrowIfCancellationRequested();
            var file = entry.File;
            var bytes = progress == null ? null : new HashProgress(progress, Status(ScanStage.Hash, file, entry.FilesOfSize));
            bytes?.ReportFraction(0);
            try
            {
                file.Hashes = await _checksums.ComputeAsync(entry.Input, algorithms, bytes, token).ConfigureAwait(false);
                bytes?.ReportFraction(1);
            }
            catch (Exception ex) when (FileAccessChecks.Expected(ex)) { file.RecordError(ex); }
            completed++;
        }
    }

    private sealed class HashProgress(IProgress<ScanProgress> target, ScanProgress file) : IProgress<long>
    {
        public void ReportFraction(double fraction) => target.Report(file with { FileFraction = fraction });

        public void Report(long bytes)
        {
            // Completion is reported after the checksum service returns, including for empty files.
            if (bytes > 0 && bytes < file.SizeInBytes)
                ReportFraction(Math.Min((double)bytes / file.SizeInBytes, Math.BitDecrement(1d)));
        }
    }

    private static (long Size, string Hash)? ContentKey(FoundFile file) =>
        file.Diagnostic is null && file.Size is long size && file.Hashes.TryGetValue(ChecksumAlgorithm.SHA256, out var hash)
            ? (size, hash) : null;

    private static List<FoundFile>[] GroupHashes(List<FoundFile> files, IProgress<ScanProgress>? progress, CancellationToken token)
    {
        var firstByHash = new Dictionary<(long Size, string Hash), int>();
        List<FoundFile>?[]? groupsByFirst = null;
        for (var index = 0; index < files.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            if (index % 256 == 0) progress?.Report(new(ScanStage.GroupHashes, "", index, files.Count));
            var file = files[index];
            if (ContentKey(file) is not { } key || firstByHash.TryAdd(key, index)) continue;

            // Allocate members only for repeated hashes and retain the discovery order of their first files.
            groupsByFirst ??= new List<FoundFile>?[files.Count];
            var first = firstByHash[key];
            (groupsByFirst[first] ??= [files[first]]).Add(file);
        }

        var groups = groupsByFirst?.OfType<List<FoundFile>>().ToArray() ?? [];
        progress?.Report(new(ScanStage.GroupHashes, "", files.Count, files.Count));
        return groups;
    }

    private void Classify(List<FoundFile>[] buckets, SearchOptions options, ScanCatalogs? catalogs,
        IProgress<ScanProgress>? progress, CancellationToken token)
    {
        var confirmed = new List<List<FoundFile>>();
        // The first file in each bucket is the reference. Each remaining file needs a classification.
        var mainProgress = progress == null ? null : new ComparisonProgress(progress, ScanStage.Compare, buckets.Sum(bucket => bucket.Count - 1));
        foreach (var bucket in buckets)
        {
            token.ThrowIfCancellationRequested();
            // A hash collision can yield several bytewise classes in the same bucket.
            var classes = Partition(bucket, namedStreams: false, mainProgress, token);
            confirmed.AddRange(classes.Where(group => group.Count > 1));
        }

        var total = confirmed.Sum(group => group.Count);
        var completed = 0;
        var nextGroup = 0;
        foreach (var group in confirmed)
        {
            var id = ++nextGroup;
            foreach (var file in group)
            {
                token.ThrowIfCancellationRequested();
                file.Group = id;
                file.Streams = StreamComparison.Unknown;
                InspectConfirmedFile(file, completed, total, options, catalogs, progress, token);
                completed++;
            }
        }

        var streamProgress = progress == null ? null : new ComparisonProgress(progress, ScanStage.CompareStreams,
            confirmed.Sum(group => Math.Max(0, group.Count(file => file.Manifest != null) - 1)));
        var nextVariant = 0;
        foreach (var group in confirmed)
        {
            var variants = Partition(group.Where(f => f.Manifest != null), namedStreams: true, streamProgress, token);
            foreach (var peers in variants)
            {
                var variant = ++nextVariant;
                foreach (var file in peers)
                {
                    file.Variant = variant;
                    // Two verified peers still match when another file's streams were unreadable.
                    file.Streams = variants.Count > 1 ? StreamComparison.Different :
                        peers.Count > 1 ? StreamComparison.Identical : StreamComparison.Unknown;
                }
            }
        }
    }

    private void InspectConfirmedFile(FoundFile file, int completed, int total, SearchOptions options,
        ScanCatalogs? catalogs, IProgress<ScanProgress>? progress, CancellationToken token)
    {
        void Report(string stage, int count) => progress?.Report(new(stage, file.Path, count, total));

        if (options.Embedded) Report(ScanStage.Signature, completed);
        else if (catalogs != null) Report(ScanStage.Catalog, completed);

        FileStream input;
        try { input = FileAccessChecks.OpenVerified(file, _facts); }
        catch (Exception ex) when (FileAccessChecks.Expected(ex))
        {
            file.RecordError(ex);
            if (options.Embedded) Report(ScanStage.Signature, completed + 1);
            if (catalogs != null) Report(ScanStage.Catalog, completed + 1);
            return;
        }

        // Signatures, catalog membership and the stream list use the same verified handle.
        using (input)
        {
            if (options.Embedded)
            {
                if (options.Revocation == RevocationMode.Online)
                    progress?.Report(new(ScanStage.Signature, file.Path, completed, total) { OnlineRevocation = true });
                try { file.Embedded = _signatures.Inspect(input, file.Path, options.Revocation, token); }
                catch (Exception ex) when (FileAccessChecks.Expected(ex)) { file.RecordError(ex); }
                Report(ScanStage.Signature, completed + 1);
            }

            if (catalogs != null && OperatingSystem.IsWindows())
            {
                try { file.Catalogs = catalogs.Inspect(input, options.Revocation, completed, total, token); }
                catch (Exception ex) when (FileAccessChecks.Expected(ex)) { file.RecordError(ex); }
                Report(ScanStage.Catalog, completed + 1);
            }

            try { file.Manifest = _facts.Streams(input); }
            catch (Exception ex) when (FileAccessChecks.Expected(ex)) { file.RecordError(ex); }
        }
    }

    private List<List<FoundFile>> Partition(IEnumerable<FoundFile> candidates, bool namedStreams,
        ComparisonProgress? progress, CancellationToken token)
    {
        var classes = new List<List<FoundFile>>();
        foreach (var file in candidates)
        {
            token.ThrowIfCancellationRequested();
            if (classes.Count == 0)
            {
                classes.Add([file]);
                continue;
            }

            progress?.BeginFile(file, namedStreams, classes.Count);
            AddToClass(file);
            progress?.FinishFile();
        }

        return classes;

        void AddToClass(FoundFile candidate)
        {
            for (var index = 0; index < classes.Count;)
            {
                token.ThrowIfCancellationRequested();
                var peers = classes[index];
                try
                {
                    progress?.BeginAttempt(classes.Count - index);
                    if (BinaryComparison.CompareFiles(peers[0], candidate, _facts, namedStreams, token, progress))
                    {
                        peers.Add(candidate);
                        return;
                    }

                    index++;
                }
                catch (ComparisonReadException ex)
                {
                    ex.File.RecordError(ex);
                    if (ReferenceEquals(ex.File, candidate)) return;

                    // Retry the same candidate against the next confirmed peer or the next class.
                    peers.RemoveAt(0);
                    if (peers.Count == 0) classes.RemoveAt(index);
                }
            }

            classes.Add([candidate]);
        }
    }
}
