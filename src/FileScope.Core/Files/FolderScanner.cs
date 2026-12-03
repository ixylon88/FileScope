namespace FileScope.Core.Files;

public sealed record FolderScanIssue(string Path, string Message)
{
    public MissingPath? NotFound { get; init; }
}

public sealed record FolderScanResult(
    IReadOnlyList<string> Files, IReadOnlyList<FolderScanIssue> Issues, int SkippedDirectoryLinks);

public interface IFolderScanner
{
    FolderScanResult Scan(string folderPath, CancellationToken cancellationToken = default);
    FolderScanResult Scan(string folderPath, ISet<string>? completedDirectories, CancellationToken cancellationToken) =>
        Scan(folderPath, cancellationToken);
}

public sealed class FolderScanner(Func<string, bool>? skipDirectory) : IFolderScanner
{
    public FolderScanner() : this(null) { }

    /// <summary>Track completed subtrees only when multiple normalized roots can reach the same directory.</summary>
    public static HashSet<string>? TrackOverlappingRoots(IReadOnlyCollection<string> roots)
    {
        if (roots.Count < 2) return null;
        var selected = roots.ToHashSet(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        if (selected.Count == roots.Count && !roots.Any(HasSelectedAncestor)) return null;
        return new(OperatingSystem.IsWindows()
            ? new DirectoryPathComparer(path => WindowsFileIdentity.TryReadPath(path, followLinks: false)) : StringComparer.Ordinal);

        bool HasSelectedAncestor(string path)
        {
            for (var parent = Path.GetDirectoryName(path); parent != null; parent = Path.GetDirectoryName(parent))
                if (selected.Contains(parent)) return true;
            return false;
        }
    }

    public FolderScanResult Scan(string folderPath, ISet<string>? completedDirectories, CancellationToken cancellationToken) =>
        Scan(folderPath, includeFile: null, enteringDirectory: null, completedDirectories, cancellationToken);

    // An explicitly selected root may itself be a directory link. Within that root,
    // directory reparse points are never traversed. File links remain individual paths:
    // hard links cannot create directory cycles, and file symlinks are resolved on opening.
    public FolderScanResult Scan(string folderPath, CancellationToken cancellationToken = default) =>
        Scan(folderPath, includeFile: null, enteringDirectory: null, cancellationToken);

    /// <summary>Filters files using the metadata returned by directory enumeration, before collecting their paths.</summary>
    public FolderScanResult Scan(string folderPath, Func<FileInfo, bool>? includeFile,
        Action<string>? enteringDirectory, CancellationToken cancellationToken = default) =>
        Scan(folderPath, includeFile, enteringDirectory, completedDirectories: null, cancellationToken);

    /// <summary>Share completed directories between roots of the same search to skip previously listed subtrees.</summary>
    public FolderScanResult Scan(string folderPath, Func<FileInfo, bool>? includeFile,
        Action<string>? enteringDirectory, ISet<string>? completedDirectories, CancellationToken cancellationToken)
    {
        var files = new List<string>();
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = false,
            AttributesToSkip = 0,
            ReturnSpecialDirectories = false
        };
        var (issues, skippedLinks) = WalkDirectories(folderPath, ReadDirectory, enteringDirectory, completedDirectories, cancellationToken);
        return new(files.AsReadOnly(), issues, skippedLinks);

        void ReadDirectory(string directory, Action<string, FileAttributes> subdirectory)
        {
            foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos("*", options))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (entry is FileInfo file)
                {
                    if (includeFile?.Invoke(file) != false) files.Add(file.FullName);
                }
                else
                {
                    subdirectory(entry.FullName, entry.Attributes);
                }
            }
        }
    }

    /// <summary>Walks directories once while the caller processes the files from each listing.</summary>
    public (IReadOnlyList<FolderScanIssue> Issues, int SkippedDirectoryLinks) WalkDirectories(string folderPath,
        Action<string, Action<string, FileAttributes>> readDirectory, Action<string>? enteringDirectory,
        ISet<string>? completedDirectories, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderPath);
        cancellationToken.ThrowIfCancellationRequested();
        var root = Path.GetFullPath(folderPath);
        if (completedDirectories != null) root = Path.TrimEndingDirectorySeparator(root);
        var pending = new Stack<string>();
        var issues = new List<FolderScanIssue>();
        var skippedLinks = 0;
        List<string>? listed = completedDirectories is null ? null : [];
        pending.Push(root);

        void VisitSubdirectory(string path, FileAttributes attributes)
        {
            if ((attributes & FileAttributes.ReparsePoint) != 0) skippedLinks++;
            else if (skipDirectory?.Invoke(path) != true) pending.Push(path);
        }

        while (pending.TryPop(out var directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (completedDirectories?.Contains(directory) == true) continue;

            try
            {
                enteringDirectory?.Invoke(directory);

                // Also recheck queued directories: a link must not be followed
                // if it appeared after the parent was enumerated.
                if (directory != root && (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                {
                    skippedLinks++;
                    continue;
                }
                readDirectory(directory, VisitSubdirectory);
                listed?.Add(directory);
            }
            catch (Exception ex) when (directory != root && ex is IOException or UnauthorizedAccessException
                or System.Security.SecurityException or System.ComponentModel.Win32Exception)
            {
                // Preserve files already found and continue with sibling folders.
                issues.Add(new FolderScanIssue(directory, ex.Message) { NotFound = MissingPath.From(ex, directory) });
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (completedDirectories != null)
        {
            completedDirectories.UnionWith(listed!);
            foreach (var issue in issues)
            {
                // A later root may retry this branch. Its completed siblings can still be skipped.
                var parent = Path.GetDirectoryName(issue.Path);
                while (parent != null && completedDirectories.Remove(parent))
                    parent = Path.GetDirectoryName(parent);
            }
        }

        return (issues.AsReadOnly(), skippedLinks);
    }
}
