using FileScope.App.ViewModels;
using FileScope.Core.Export;

namespace FileScope.App.Presentation;

public static class ResultExportProjection
{
    public static ResultExportTable Capture(IEnumerable<FileRowViewModel> rows, IEnumerable<ColumnOption> columns)
        => Prepare(rows, columns)(CancellationToken.None);

    public static Func<CancellationToken, ResultExportTable> Prepare(IEnumerable<FileRowViewModel> rows, IEnumerable<ColumnOption> columns)
    {
        var selected = columns.Where(column => column.IsExportSelected).ToArray();
        if (selected.Length == 0) throw new InvalidOperationException("Select at least one export column.");
        var fields = Array.AsReadOnly(selected.Select(column => new ResultExportColumn(column.Id, column.Label)).ToArray());
        var language = LocalizationService.Instance.Snapshot();
        var states = rows.Select(row => row.CaptureDisplayState()).ToArray();
        return token =>
        {
            var values = new IReadOnlyList<string>[states.Length];
            for (var i = 0; i < states.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var row = states[i].ForDisplay(language);
                values[i] = Array.AsReadOnly(selected.Select(column => column.GetExportValue(row)).ToArray());
            }
            return new ResultExportTable(fields, Array.AsReadOnly(values));
        };
    }
}
