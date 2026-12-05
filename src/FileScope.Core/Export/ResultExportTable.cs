namespace FileScope.Core.Export;

public enum CsvDelimiter { Semicolon, Comma }
public enum ResultExportFormat { Csv, Json }

public sealed record ResultExportOptions(
    ResultExportFormat Format = ResultExportFormat.Csv, CsvDelimiter CsvDelimiter = CsvDelimiter.Semicolon)
{
    public IReadOnlyCollection<string> SourcePaths { get; init; } = [];
    public bool AllowOverwrite { get; init; } = true;
    public ExportDestinationVersion? ApprovedVersion { get; init; }
}

public sealed class ExportSourceConflictException(string path)
    : IOException($"The export destination is a loaded source file: {path}");

public sealed class ExportDestinationChangedException(string path, Exception? inner = null)
    : IOException($"The export destination has changed: {path}", inner);

public sealed record ResultExportColumn(string Id, string Header);

// A presentation snapshot: stable IDs for JSON, localized headers for CSV.
public sealed record ResultExportTable(
    IReadOnlyList<ResultExportColumn> Columns, IReadOnlyList<IReadOnlyList<string>> Rows);

public interface IResultExporter
{
    Task ExportAsync(string path, ResultExportTable table, ResultExportOptions? options = null,
        CancellationToken cancellationToken = default);
}

// Strategies only serialize. The export service owns files, replacement and cleanup.
public interface IResultExportStrategy
{
    ResultExportFormat Format { get; }
    Task WriteAsync(Stream destination, ResultExportTable table, ResultExportOptions options,
        CancellationToken cancellationToken);
}
