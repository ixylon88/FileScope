using FileScope.Core.Files;
using System.IO;
using System.Windows.Controls;
using DuplicateFinder.App;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Abstractions;
using DuplicateFinder.Core.Models;
using FileScope.Ui.Tests;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    public Task CancellingCleanupAfterOneCopyKeepsTheGridAndReportInSync() => WpfTestHost.RunAsync((app, strings) =>
    {
        var archive = CreateCopy("archive", 9);
        var backup = CreateCopy("backup", 2);
        var download = CreateCopy("download", 1);

        var bin = new RecordingRecycleBin();
        var model = new ResultsViewModel();
        var preferences = new Preferences { Roots = [archive.Root, backup.Root, download.Root], Embedded = false, Catalogs = false };
        var window = ShowResults(model, new ThemeService(app), preferences, recycleBin: bin);
        var grid = (DataGrid)window.FindName("Files");
        var scan = (Button)window.FindName("ScanButton");
        var clean = (Button)window.FindName("CleanButton");
        var cancel = (Button)window.FindName("CancelButton");
        scan.Command.Execute(null);
        WpfTestHost.PumpUntil(() => scan.IsEnabled);
        Assert.HasCount(3, grid.Items);

        // The worker waits for the real Cancel command after the first simulated shell handoff.
        // This fixes the cancellation point independently of disk speed or dispatcher timing.
        var cancelEnabled = false;
        var activeJournalLocked = false;
        bin.AfterRecycle = () => window.Dispatcher.Invoke(() =>
        {
            var journal = FileOperationJournal.PendingFiles(_settingsFolder).Single();
            using var claim = FileOperationJournal.OpenPending(journal);
            activeJournalLocked = claim == null;
            cancelEnabled = cancel.IsEnabled;
            cancel.Command.Execute(null);
        });

        string? scopeCount = null, summary = null;
        string[]? lines = null;
        WpfTestHost.InspectOwnedDialogs(window, dialog =>
        {
            if (dialog is ScopeWindow scope)
            {
                scopeCount = ((TextBlock)scope.FindName("VisibleCount")).Text;
                var confirm = (Button)scope.FindName("Confirm");
                Assert.IsTrue(confirm.IsEnabled);
                confirm.Command.Execute(null);
                return;
            }

            var report = Assert.IsInstanceOfType<ReportDialog>(dialog);
            summary = ((TextBlock)report.FindName("SummaryText")).Text;
            lines = ((ListBox)report.FindName("Lines")).Items.Cast<string>().Select(line => line.TrimEnd()).ToArray();
        }, () =>
        {
            clean.Command.Execute(null);
            WpfTestHost.PumpUntil(() => clean.IsEnabled);
        });

        Assert.AreEqual(strings.Format("Counts", 2, 1), scopeCount);
        Assert.IsTrue(cancelEnabled && activeJournalLocked);
        Assert.IsEmpty(FileOperationJournal.PendingFiles(_settingsFolder), "the completed report was shown and acknowledged");
        CollectionAssert.AreEqual(new[] { download.Path }, bin.Paths);
        Assert.AreEqual(strings.Format("RecycledCount", 1, 2), summary);
        CollectionAssert.AreEqual(new[] { $"{strings["Moved"]} · {download.Path}", strings.Format("Unprocessed", 1) }, lines);
        CollectionAssert.AreEquivalent(new[] { archive.Path, backup.Path }, grid.Items.Cast<ResultRow>().Select(row => row.File.Path).ToArray());
        Assert.IsFalse(cancel.IsEnabled);

        (SearchRoot Root, string Path) CreateCopy(string folder, int priority)
        {
            var directory = Directory.CreateDirectory(Path.Combine(_settingsFolder, folder));
            var path = Path.Combine(directory.FullName, "copy.bin");
            File.WriteAllText(path, "identical content");
            return (new SearchRoot(directory.FullName, priority), path);
        }
    });

    private sealed class RecordingRecycleBin : IRecycleBin
    {
        public List<string> Paths { get; } = [];
        public Action? AfterRecycle { get; set; }

        public void Recycle(string path, Action validate)
        {
            validate();
            Paths.Add(path);
            AfterRecycle?.Invoke();
        }
    }
}
