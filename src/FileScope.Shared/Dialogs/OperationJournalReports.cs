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
#pragma warning disable FSARCH001 // #85 – Move pending journal discovery to the application.
        try { paths = await Task.Run(() => FileOperationJournal.PendingFiles(directory)).ConfigureAwait(true); }
#pragma warning restore FSARCH001
        catch (Exception ex) when (IsFileError(ex)) { ShowError(owner, directory, ex); return; }

        if (paths.Length == 1)
        {
            await ShowReportAsync(owner, paths[0]).ConfigureAwait(true);
            return;
        }

        var available = new List<JournalSummary>();
        foreach (var path in paths)
        {
            if (!owner.IsVisible) return;
            try
            {
                var summary = await Task.Run(() =>
                {
#pragma warning disable FSARCH001 // #85 – Supply journal summaries to the inbox.
                    using var journal = FileOperationJournal.OpenPending(path);
                    return journal?.ReadSummary();
#pragma warning restore FSARCH001
                }).ConfigureAwait(true);
                if (summary != null) available.Add(summary);
            }
            catch (Exception ex) when (IsFileError(ex)) { ShowError(owner, path, ex); }
        }

        if (available.Count == 1)
        {
            await ShowReportAsync(owner, available[0].FileName).ConfigureAwait(true);
            return;
        }

        while (available.Count > 0 && owner.IsVisible)
        {
            var inbox = ReportDialog.ChooseLine("JournalInbox", strings => strings.Format("JournalInboxHint", available.Count),
                strings => available.Select(job => strings.Format("JournalInboxEntry", job.StartedAt.ToLocalTime(),
                    job.FileCount, job.FirstSource)).ToArray(), "JournalOpen");
            inbox.Owner = owner;
            if (inbox.ShowDialog() != true) return;

            var selected = available[inbox.SelectedLine];
            if (await ShowReportAsync(owner, selected.FileName).ConfigureAwait(true)) available.Remove(selected);
        }
    }

    // A deferred report stays in the inbox. Another instance may already have opened or acknowledged the selected job.
    private static async Task<bool> ShowReportAsync(Window owner, string path)
    {
        if (!owner.IsVisible) return true;
        try
        {
#pragma warning disable FSARCH001 // #85 – The application should own the journal while the report is open.
            using var journal = await Task.Run(() => FileOperationJournal.OpenPending(path)).ConfigureAwait(true);
#pragma warning restore FSARCH001
            if (journal == null) return true;

#pragma warning disable FSARCH001 // #85 – Supply the report to the dialog.
            var report = await Task.Run(journal.ReadReport).ConfigureAwait(true);
#pragma warning restore FSARCH001
            if (!owner.IsVisible) return true;
            var dialog = CreateDialog(report);
            dialog.Owner = owner;
            if (dialog.ShowDialog() != true) return false;
#pragma warning disable FSARCH001 // #85 – Let the application acknowledge a confirmed recovery report.
            await Task.Run(journal.Acknowledge).ConfigureAwait(true);
#pragma warning restore FSARCH001
        }
        catch (Exception ex) when (IsFileError(ex)) { ShowError(owner, path, ex); }

        return true;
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
                var destination = entry.DestinationPath;
                // Older receipts and interrupted handoffs only identify the planned folder.
                // For a skipped file that plan says nothing about its actual destination.
                if (destination == null && entry.Outcome == null && report.DestinationFolder != null
                    && entry.State is JournalState.Moved or JournalState.Unconfirmed)
                {
                    destination = Path.Combine(Path.GetDirectoryName(entry.Source) ?? "", report.DestinationFolder, Path.GetFileName(entry.Source));
                }
                var label = entry.Outcome.HasValue && entry.State != JournalState.Unconfirmed
                    ? strings["MoveOutcome_" + entry.Outcome] : strings["Journal" + entry.State];
                var detail = string.IsNullOrEmpty(entry.Detail) ? "" : " · " + entry.Detail;
                var target = destination == null ? "" : " → " + destination;
                return $"{label} · {entry.Source}{target}{detail}";
            }).ToArray(), confirmationKey: "JournalAcknowledge", dismissKey: "JournalLater");
    }

    public static async Task AfterReportAsync(FileOperationJournal journal, Window? owner)
    {
#pragma warning disable FSARCH001 // #85 – Move acknowledgement after the initial report to the application.
        try { await Task.Run(journal.Acknowledge).ConfigureAwait(true); }
#pragma warning restore FSARCH001
        catch (Exception ex) when (IsFileError(ex)) { ShowError(owner, journal.FileName, ex); }
    }

    private static bool IsFileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException;

    private static void ShowError(Window? owner, string path, Exception error)
    {
        if (owner is not { IsVisible: true }) return;
        var strings = LocalizationService.Instance;
        MessageBox.Show(owner, strings.Format("JournalError", path, error.GetBaseException().Message), strings["JournalTitle"],
            MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
