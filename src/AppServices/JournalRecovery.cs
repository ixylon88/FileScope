using System.Text.Json;
using System.Windows;
using FileScope.Core.Files;

namespace FileScope.AppServices;

/// <summary>Holds the journal claim until the user defers or acknowledges the report.</summary>
internal static class JournalRecovery
{
    internal static Task OnFirstRenderAsync(Window owner, string directory)
    {
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        owner.ContentRendered += ShowReports;
        return completed.Task;

#pragma warning disable VSTHRD100 // WPF requires a void ContentRendered handler. ShowPendingAsync handles journal errors.
        async void ShowReports(object? sender, EventArgs args)
#pragma warning restore VSTHRD100
        {
            owner.ContentRendered -= ShowReports;
            await ShowPendingAsync(owner, directory).ConfigureAwait(true);
            completed.SetResult();
        }
    }

    internal static async Task ShowPendingAsync(Window owner, string directory)
    {
        string[] paths;
        try { paths = await Task.Run(() => FileOperationJournal.PendingFiles(directory)).ConfigureAwait(true); }
        catch (Exception ex) when (IsFileError(ex)) { OperationJournalReports.ShowError(owner, directory, ex); return; }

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
                    using var journal = FileOperationJournal.OpenPending(path);
                    return journal?.ReadSummary();
                }).ConfigureAwait(true);
                if (summary != null) available.Add(summary);
            }
            catch (Exception ex) when (IsFileError(ex)) { OperationJournalReports.ShowError(owner, path, ex); }
        }

        if (available.Count == 1)
        {
            await ShowReportAsync(owner, available[0].FileName).ConfigureAwait(true);
            return;
        }

        while (available.Count > 0 && owner.IsVisible)
        {
            var inbox = OperationJournalReports.CreateInbox(available);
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
            using var journal = await Task.Run(() => FileOperationJournal.OpenPending(path)).ConfigureAwait(true);
            if (journal == null) return true;

            var report = await Task.Run(journal.ReadReport).ConfigureAwait(true);
            if (!owner.IsVisible) return true;
            var dialog = OperationJournalReports.CreateDialog(report);
            dialog.Owner = owner;
            if (dialog.ShowDialog() != true) return false;
            await Task.Run(journal.Acknowledge).ConfigureAwait(true);
        }
        catch (Exception ex) when (IsFileError(ex)) { OperationJournalReports.ShowError(owner, path, ex); }

        return true;
    }

    internal static async Task AfterReportAsync(FileOperationJournal journal, Window? owner)
    {
        try { await Task.Run(journal.Acknowledge).ConfigureAwait(true); }
        catch (Exception ex) when (IsFileError(ex)) { OperationJournalReports.ShowError(owner, journal.FileName, ex); }
    }

    private static bool IsFileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException;
}
