using System.Text.Json.Serialization;

namespace FileScope.Contracts;

// Journal version 1 persists these enum names as strings.
[JsonConverter(typeof(JsonStringEnumConverter<FileMoveOutcome>))]
public enum FileMoveOutcome
{
    Moved, TargetExists, AlreadyInFolder, SourceMissing, SourceLink, TargetLink, TargetListed, Cancelled, Failed,
    SourceChanged, SourceUnverified
}

[JsonConverter(typeof(JsonStringEnumConverter<JournalState>))]
public enum JournalState { Pending, Unconfirmed, Moved, Skipped }

public sealed record JournalEntry(string Source, JournalState State, string? Detail = null,
    FileMoveOutcome? Outcome = null, string? DestinationPath = null);

public sealed record JournalSummary(string FileName, DateTimeOffset StartedAt, int FileCount, string FirstSource);

public sealed record JournalReport(DateTimeOffset StartedAt, string? DestinationFolder, IReadOnlyList<JournalEntry> Entries);
