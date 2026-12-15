using System.Windows;
using FileScope.Contracts;
using FileScope.Shared.Localization;

namespace FileScope.Shared.Dialogs;

/// <summary>Builds localized views from journal summaries and receipts supplied by the application.</summary>
public static class OperationJournalReports
{
    public static ReportDialog CreateInbox(IReadOnlyList<JournalSummary> available) =>
        ReportDialog.ChooseLine("JournalInbox", strings => strings.Format("JournalInboxHint", available.Count),
            strings => available.Select(job => strings.Format("JournalInboxEntry", job.StartedAt.ToLocalTime(),
                job.FileCount, job.FirstSource)).ToArray(), "JournalOpen");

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

    public static void ShowError(Window? owner, string path, Exception error)
    {
        if (owner is not { IsVisible: true }) return;
        var strings = LocalizationService.Instance;
        MessageBox.Show(owner, strings.Format("JournalError", path, error.GetBaseException().Message), strings["JournalTitle"],
            MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
