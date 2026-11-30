using System.Security;

namespace FileScope.Core.Files;

public enum FileMoveOutcome
{
    Moved, TargetExists, AlreadyInFolder, SourceMissing, SourceLink, TargetLink, TargetListed, Cancelled, Failed
}

public sealed record FileMoveResult(string SourcePath, string? DestinationPath, FileMoveOutcome Outcome, string? Detail = null)
{
    public bool Unconfirmed { get; init; }
}

public interface IFileMoveService
{
    IReadOnlyList<FileMoveResult> MoveToSubfolder(IReadOnlyList<string> sources, string folderName,
        IReadOnlySet<string> listedPaths, CancellationToken cancellationToken = default) =>
        MoveToSubfolder(sources, folderName, listedPaths, null, cancellationToken);

    IReadOnlyList<FileMoveResult> MoveToSubfolder(IReadOnlyList<string> sources, string folderName,
        IReadOnlySet<string> listedPaths, FileOperationJournal? journal, CancellationToken cancellationToken = default);
}

/// <summary>Moves each file into its own parent's subfolder, never replacing an existing path.</summary>
public sealed class FileMoveService : IFileMoveService
{
    private readonly Action<string, string> _move;

    public FileMoveService() : this((source, destination) => File.Move(source, destination, overwrite: false)) { }
    internal FileMoveService(Action<string, string> move) => _move = move;

    public IReadOnlyList<FileMoveResult> MoveToSubfolder(IReadOnlyList<string> sources, string folderName,
        IReadOnlySet<string> listedPaths, CancellationToken cancellationToken = default) =>
        MoveToSubfolder(sources, folderName, listedPaths, null, cancellationToken);

    public IReadOnlyList<FileMoveResult> MoveToSubfolder(IReadOnlyList<string> sources, string folderName,
        IReadOnlySet<string> listedPaths, FileOperationJournal? journal, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(listedPaths);
        if (!IsValidFolderName(folderName)) throw new ArgumentException("Expected a simple folder name with at most eight characters.", nameof(folderName));

        if (journal != null)
        {
            // A caller can still edit the list behind IReadOnlyList after the plan is written.
            sources = sources.ToArray();
            journal.Prepare(sources, folderName);
        }

        var results = new List<FileMoveResult>(sources.Count);
        foreach (var source in sources)
        {
            var index = results.Count;
            if (cancellationToken.IsCancellationRequested)
            {
                results.Add(new(source, null, FileMoveOutcome.Cancelled));
                continue;
            }

            try
            {
                var result = MoveOne(source, folderName, listedPaths, journal, index, cancellationToken);
                if (result.Outcome != FileMoveOutcome.Moved && journal?.IsUnconfirmed(index) == true)
                    result = result with { Unconfirmed = true };
                results.Add(result);
                if (result.Outcome != FileMoveOutcome.Cancelled)
                    journal?.Finish(index, result.Outcome == FileMoveOutcome.Moved, result.Detail);
            }
            catch (IOException) when (journal?.WriteError != null)
            {
                // Include each untouched source in the live report. A completed move already has its result.
                for (var pending = results.Count; pending < sources.Count; pending++)
                    results.Add(new(sources[pending], null, FileMoveOutcome.Cancelled));

                break;
            }
        }

        return results.AsReadOnly();
    }

    public static bool IsValidFolderName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 8 || name is "." or ".."
            || name.EndsWith('.') || name.EndsWith(' ') || name.Any(c => c < 32 || "<>:\"/\\|?*".Contains(c)))
        {
            return false;
        }
        var stem = name.Split('.')[0].ToUpperInvariant();
        return stem is not ("CON" or "PRN" or "AUX" or "NUL")
            && !(stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal))
                && stem[3] is >= '1' and <= '9');
    }

    private FileMoveResult MoveOne(string source, string folderName, IReadOnlySet<string> listedPaths,
        FileOperationJournal? journal, int index, CancellationToken cancellationToken)
    {
        string? destination = null;
        try
        {
            source = Path.GetFullPath(source);
            var parent = Path.GetDirectoryName(source) ?? throw new ArgumentException("The source has no parent directory.", nameof(source));
            var directory = Path.Combine(parent, folderName);
            destination = Path.Combine(directory, Path.GetFileName(source));
            var attributes = File.GetAttributes(source);
            // Moving a relative symbolic link into a child folder can break its target.
            // Ordinary hardlink paths are regular files and can be renamed safely.
            if ((attributes & FileAttributes.ReparsePoint) != 0) return Result(FileMoveOutcome.SourceLink);
            if ((attributes & FileAttributes.Directory) != 0) return Result(FileMoveOutcome.Failed, "The source is a directory.");
            if (string.Equals(Path.GetFileName(parent), folderName, StringComparison.OrdinalIgnoreCase))
                return new FileMoveResult(source, source, FileMoveOutcome.AlreadyInFolder);
            if (listedPaths.Contains(destination)) return Result(FileMoveOutcome.TargetListed);
            Directory.CreateDirectory(directory);
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) return Result(FileMoveOutcome.TargetLink);
            if (Path.Exists(destination)) return Result(FileMoveOutcome.TargetExists);
            // The native no-overwrite operation remains decisive if a target appears
            // after the preceding existence check. No copy/delete fallback is added here.
            if (cancellationToken.IsCancellationRequested) return Result(FileMoveOutcome.Cancelled);
            journal?.Starting(index, cancellationToken.ThrowIfCancellationRequested);
            _move(source, destination);
            return Result(FileMoveOutcome.Moved);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return Result(FileMoveOutcome.Cancelled); }
        catch (FileNotFoundException ex) { return Result(FileMoveOutcome.SourceMissing, ex.Message); }
        catch (DirectoryNotFoundException ex) { return Result(FileMoveOutcome.SourceMissing, ex.Message); }
        catch (Exception ex) when (journal?.WriteError == null && ex is IOException or UnauthorizedAccessException or SecurityException or ArgumentException or NotSupportedException)
        {
            return Result(FileMoveOutcome.Failed, ex.Message);
        }

        FileMoveResult Result(FileMoveOutcome outcome, string? detail = null) => new(source, destination, outcome, detail);
    }
}
