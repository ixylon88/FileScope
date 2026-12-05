using System.Text.Json;
using System.Text.Json.Serialization;

namespace FileScope.Core.Files;

[JsonConverter(typeof(JsonStringEnumConverter<JournalState>))]
public enum JournalState { Pending, Unconfirmed, Moved, Skipped }

public sealed record JournalEntry(string Source, JournalState State, string? Detail = null,
    FileMoveOutcome? Outcome = null, string? DestinationPath = null);
public sealed record JournalSummary(string FileName, DateTimeOffset StartedAt, int FileCount, string FirstSource);
public sealed record JournalReport(DateTimeOffset StartedAt, string? DestinationFolder, IReadOnlyList<JournalEntry> Entries);

/// <summary>A write-ahead journal for one batch. The exclusive handle also identifies a live batch to other instances.</summary>
public sealed partial class FileOperationJournal : IDisposable
{
    private sealed record Plan(int Version, DateTimeOffset StartedAt, IReadOnlyList<string> Sources, string? DestinationFolder);
    private sealed record Change(int Index, JournalState State, string? Detail,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FileMoveOutcome? Outcome = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DestinationPath = null);

    private readonly Action<FileStream> _flush;
    private FileStream? _stream;
    private int _activeIndex = -1;

    public string FileName { get; }
    public IOException? WriteError { get; private set; }

    public FileOperationJournal(string directory) : this(directory, FlushToDisk) { }

    internal FileOperationJournal(string directory, Action<FileStream> flush)
    {
        FileName = Path.Combine(directory, $"{Guid.CreateVersion7():N}.jsonl");
        _flush = flush;
    }

    private FileOperationJournal(string fileName, FileStream stream)
    {
        FileName = fileName;
        _stream = stream;
        _flush = FlushToDisk;
    }

    private static void FlushToDisk(FileStream stream) => stream.Flush(flushToDisk: true);

    public static string DirectoryFor(string application) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), application, "Operations");

    // Windows can unlink the acknowledged journal while its read/write access is still exclusive.
    private static FileShare Sharing => OperatingSystem.IsWindows() ? FileShare.Delete : FileShare.None;

    public void Prepare(IReadOnlyList<string> sources, string? destinationFolder = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
        _stream = new FileStream(FileName, FileMode.CreateNew, FileAccess.Write, Sharing);
        Append(new Plan(1, DateTimeOffset.UtcNow, sources, destinationFolder));
    }

    public void Starting(int index)
    {
        Append(new Change(index, JournalState.Unconfirmed, null));
        _activeIndex = index;
    }

    /// <summary>Revalidates the path and cancellation after the journal flush, immediately before the OS call.</summary>
    public void Starting(int index, Action validate)
    {
        Starting(index);
        try { validate(); }
        catch (Exception ex)
        {
            // A failed guard has not handed this item to the OS.
            _activeIndex = -1;
            // Cancellation can exit the batch immediately. Other failures get their normal per-file receipt.
            if (ex is OperationCanceledException) Finish(index, false, ex.Message);
            throw;
        }
    }

    public bool IsUnconfirmed(int index) => index == _activeIndex;

    public void Finish(int index, bool moved, string? detail = null) => Finish(index, moved, detail, null, null);

    internal void Finish(int index, FileMoveResult result) =>
        Finish(index, result.Outcome == FileMoveOutcome.Moved, result.Detail, result.Outcome, result.DestinationPath);

    private void Finish(int index, bool moved, string? detail, FileMoveOutcome? outcome, string? destination)
    {
        var state = moved ? JournalState.Moved : IsUnconfirmed(index) ? JournalState.Unconfirmed : JournalState.Skipped;
        Append(new Change(index, state, detail, outcome, destination));
        _activeIndex = -1;
    }

    private void Append<T>(T record)
    {
        var stream = _stream ?? throw new InvalidOperationException("The operation plan must be written first.");
        if (WriteError != null) throw WriteError;

        try
        {
            JsonSerializer.Serialize(stream, record);
            stream.WriteByte((byte)'\n');
            _flush(stream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            WriteError = new IOException($"{FileName}{Environment.NewLine}{ex.Message}", ex);
            throw WriteError;
        }
    }

    /// <summary>Called only after the user has seen the report. Disposal alone preserves it for the next launch.</summary>
    public void Acknowledge()
    {
        if (WriteError != null) throw WriteError;
        if (_stream != null) File.Delete(FileName);
    }

    public void Dispose() => _stream?.Dispose();
}
