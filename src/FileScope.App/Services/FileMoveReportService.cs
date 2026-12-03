using System.Windows;
using FileScope.App.Presentation;
using FileScope.Core.Files;

namespace FileScope.App.Services;

public interface IFileMoveReportService
{
    Task ShowAsync(IReadOnlyList<FileMoveResult> results, FileOperationJournal? journal = null);
}

public sealed class FileMoveReportService : IFileMoveReportService
{
    public static ReportDialog CreateDialog(IReadOnlyList<FileMoveResult> results)
    {
        var snapshot = results.ToArray();
        return ReportDialog.ForText("MoveReportTitle",
            strings => FileMoveReport.Summary(snapshot, strings),
            strings => FileMoveReport.Format(snapshot, strings),
            new WindowSize(960, 640, 480, 320));
    }

    public async Task ShowAsync(IReadOnlyList<FileMoveResult> results, FileOperationJournal? journal = null)
    {
        var window = CreateDialog(results);
        if (Application.Current.MainWindow is { IsVisible: true } owner) window.Owner = owner;
        window.ShowDialog();
        if (journal != null) await OperationJournalReports.AfterReportAsync(journal, window.Owner).ConfigureAwait(true);
    }
}
