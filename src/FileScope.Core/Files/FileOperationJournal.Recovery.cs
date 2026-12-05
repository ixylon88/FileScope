using System.Text;
using System.Text.Json;

namespace FileScope.Core.Files;

public sealed partial class FileOperationJournal
{
    private static readonly JsonSerializerOptions ReaderOptions = new() { RespectRequiredConstructorParameters = true };

    public static string[] PendingFiles(string directory)
    {
        try
        {
            foreach (var draft in Directory.EnumerateFiles(directory, "*.draft").Where(IsJournalName))
            {
                // Drafts predate every file operation. Failure to clean one must not hide other reports.
                try
                {
                    using var abandoned = TryOpen(draft);
                    if (abandoned != null) File.Delete(draft);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }

            return Directory.EnumerateFiles(directory, "*.jsonl").Where(IsJournalName)
                .Order(StringComparer.Ordinal).ToArray();
        }
        catch (DirectoryNotFoundException) { return []; }
    }

    private static bool IsJournalName(string path) => Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out _);

    /// <summary>Claims an abandoned report until acknowledgement or disposal. Live jobs and reports are skipped.</summary>
    public static FileOperationJournal? OpenPending(string path)
    {
        if (!IsJournalName(path) || Path.GetExtension(path) != ".jsonl") return null;
        return TryOpen(path) is { } stream ? new FileOperationJournal(path, stream) : null;
    }

    private static FileStream? TryOpen(string path)
    {
        try { return new FileStream(path, FileMode.Open, FileAccess.Read, Sharing); }
        catch (FileNotFoundException) { return null; }
        catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33 || (!OperatingSystem.IsWindows() && (ex.HResult & 0xffff) == 11))
        { return null; }
    }

    /// <summary>The inbox reads only the plan header. Detailed receipts are read when a report is opened.</summary>
    public JournalSummary ReadSummary()
    {
        using var reader = OpenReader(out var completeTail);
        var plan = ReadPlan(reader, completeTail);
        return new(FileName, plan.StartedAt, plan.Sources.Count, plan.Sources.Count == 0 ? "" : plan.Sources[0]);
    }

    private StreamReader OpenReader(out bool completeTail)
    {
        var stream = _stream ?? throw new InvalidOperationException("Open the pending journal first.");
        // A killed writer may leave even valid JSON without its terminating newline.
        if (stream.Length == 0) throw new InvalidDataException("Empty journal.");
        stream.Seek(-1, SeekOrigin.End);
        completeTail = stream.ReadByte() == '\n';
        stream.Position = 0;
        return new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
    }

    private static Plan ReadPlan(StreamReader reader, bool completeTail)
    {
        var header = reader.ReadLine();
        if (header == null || (reader.EndOfStream && !completeTail)) throw new InvalidDataException("Incomplete journal plan.");
        var plan = JsonSerializer.Deserialize<Plan>(header, ReaderOptions);
        if (plan is not { Version: 1, Sources: not null } || plan.Sources.Any(string.IsNullOrEmpty))
            throw new InvalidDataException("Unrecognized journal plan.");

        return plan;
    }

    public JournalReport ReadReport()
    {
        using var reader = OpenReader(out var completeTail);
        var plan = ReadPlan(reader, completeTail);
        var entries = plan.Sources.Select(source => new JournalEntry(source, JournalState.Pending)).ToArray();
        while (reader.ReadLine() is { } line)
        {
            if (reader.EndOfStream && !completeTail) break;

            var change = JsonSerializer.Deserialize<Change>(line, ReaderOptions);
            if (change == null || (uint)change.Index >= (uint)entries.Length ||
                change.State is not (JournalState.Unconfirmed or JournalState.Moved or JournalState.Skipped))
            {
                throw new InvalidDataException("Unrecognized journal entry.");
            }

            var entry = entries[change.Index];
            if (entry.State is JournalState.Moved or JournalState.Skipped ||
                (change.State == JournalState.Moved && entry.State != JournalState.Unconfirmed))
            {
                throw new InvalidDataException("Journal entries are out of order.");
            }
            entries[change.Index] = new(entry.Source, change.State, change.Detail, change.Outcome, change.DestinationPath);
        }

        return new JournalReport(plan.StartedAt, plan.DestinationFolder, entries);
    }
}
