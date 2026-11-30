using System.Text.Json;
using System.Windows;
using FileScope.Core.Files;
using FileScope.Shared.Localization;

namespace FileScope.Shared.Dialogs;

/// <summary>Shows interrupted file operations. Reading or dismissing a report never executes its plan.</summary>
public static class OperationJournalReports
{
    public static void OnFirstRender(Window owner, string directory)
    {
        owner.ContentRendered += ShowReports;

#pragma warning disable VSTHRD100 // WPF requires a void ContentRendered handler. ShowPendingAsync handles journal errors.
        async void ShowReports(object? sender, EventArgs args)
#pragma warning restore VSTHRD100
        {
            owner.ContentRendered -= ShowReports;
            await ShowPendingAsync(owner, directory).ConfigureAwait(true);
        }
    }

    public static async Task ShowPendingAsync(Window owner, string directory)
    {
        string[] paths;
        try { paths = await Task.Run(() => FileOperationJournal.PendingFiles(directory)).ConfigureAwait(true); }
        catch (Exception ex) when (IsFileError(ex)) { ShowError(owner, directory, ex); return; }

        foreach (var path in paths)
        {
            if (!owner.IsVisible) return;
            try
            {
                using var journal = FileOperationJournal.OpenPending(path);
                if (journal == null) continue;

                var report = await Task.Run(journal.ReadReport).ConfigureAwait(true);
                if (!owner.IsVisible) return;
                var dialog = CreateDialog(report);
                dialog.Owner = owner;
                if (dialog.ShowDialog() == true) journal.Acknowledge();
            }
            catch (Exception ex) when (IsFileError(ex)) { ShowError(owner, path, ex); }
        }
    }

    public static ReportDialog CreateDialog(JournalReport report)
    {
        var counts = report.Entries.CountBy(entry => entry.State).ToDictionary();
        return ReportDialog.ForLines("JournalTitle", strings =>
            strings.Format("JournalSummary", report.StartedAt.ToLocalTime(), counts.GetValueOrDefault(JournalState.Moved),
                counts.GetValueOrDefault(JournalState.Unconfirmed), counts.GetValueOrDefault(JournalState.Pending),
                counts.GetValueOrDefault(JournalState.Skipped)),
            strings => report.Entries.Select(entry =>
            {
                var destination = report.DestinationFolder == null ? "" :
                    " → " + Path.Combine(Path.GetDirectoryName(entry.Source) ?? "", report.DestinationFolder, Path.GetFileName(entry.Source));
                var detail = string.IsNullOrEmpty(entry.Detail) ? "" : " · " + entry.Detail;
                return $"{strings["Journal" + entry.State]} · {entry.Source}{destination}{detail}";
            }).ToArray(), confirmationKey: "JournalAcknowledge", dismissKey: "JournalLater");
    }

    public static void AfterReport(FileOperationJournal journal, Window? owner)
    {
        try { journal.Acknowledge(); }
        catch (Exception ex) when (IsFileError(ex)) { ShowError(owner, journal.FileName, ex); }
    }

    private static bool IsFileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException;

    private static void ShowError(Window? owner, string path, Exception error)
    {
        if (owner is not { IsVisible: true }) return;
        var strings = LocalizationService.Instance;
        MessageBox.Show(owner, strings.Format("JournalError", path, error.Message), strings["JournalTitle"],
            MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
