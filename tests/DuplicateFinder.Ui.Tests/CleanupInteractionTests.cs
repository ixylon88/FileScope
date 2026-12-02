using FileScope.Core.Files;
using System.IO;
using System.Windows.Controls;
using DuplicateFinder.App;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Abstractions;
using DuplicateFinder.Core.Models;
using DuplicateFinder.Core.Services;
using FileScope.Ui.Tests;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    public Task CancellingBeforeScanResultsReachTheGridPreservesRowsMarksAndIssues() => WpfTestHost.RunAsync((app, strings) =>
    {
        var previous = FileAt(@"C:\old\marked.bin", 1);
        var next = FileAt(@"C:\new\found.bin", 2);
        var model = new ResultsViewModel();
        model.Replace([previous]);
        var row = model.Rows.Single();
        row.Marked = true;
        var scanner = new FinishingScanner();
        var window = ShowResults(model, new ThemeService(app), new Preferences { Roots = [next.Root] }, scanner: scanner);

        window.ScanCommand.Execute(null);
        WpfTestHost.PumpUntil(() => scanner.Started.Task.IsCompleted);
        // Finish the worker and click Cancel in the same dispatcher turn, before the queued result can reach the grid.
        scanner.Finished.SetResult(new([next], [new ScanIssue(next.Path, "test issue")]));
        window.CancelCommand.Execute(null);
        WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
        Assert.AreSame(row, model.Rows.Single());
        Assert.IsTrue(row.Marked);
        Assert.IsFalse(window.IssuesCommand.CanExecute(null));
        Assert.StartsWith(strings["Row_Cancelled"], ((TextBlock)window.FindName("Status")).Text);

        window.ScanCommand.Execute(null);
        WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
        Assert.AreSame(next, model.Rows.Single().File);
        Assert.IsTrue(window.IssuesCommand.CanExecute(null));
    });

    private sealed class FinishingScanner : IDuplicateScanner
    {
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<ScanResult> Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal IProgress<ScanProgress>? Progress { get; private set; }

        public Task<ScanResult> ScanAsync(IReadOnlyList<SearchRoot> roots, SearchOptions options,
            IProgress<ScanProgress>? progress = null, CancellationToken token = default)
        {
            Progress = progress;
            Started.TrySetResult();
            return Finished.Task;
        }
    }

    [TestMethod]
    public Task HashStatusShowsTheSizeCandidateCountAndProgressWithinTheSameFile() => WpfTestHost.RunAsync((app, strings) =>
    {
        var scanner = new FinishingScanner();
        var preferences = new Preferences { Roots = [new SearchRoot(@"C:\scan", 1)] };
        var window = ShowResults(new ResultsViewModel(), new ThemeService(app), preferences, scanner: scanner);
        var status = (TextBlock)window.FindName("Status");
        var meter = (ProgressBar)window.FindName("Meter");
        const string path = @"C:\scan\large.bin";
        window.ScanCommand.Execute(null);
        WpfTestHost.PumpUntil(() => scanner.Started.Task.IsCompleted);
        try
        {
            ReadOnlySpan<double> fractions = [0.25, 0.75];
            foreach (var fraction in fractions)
            {
                scanner.Progress!.Report(new("Hash", path, 1, 7) { FileFraction = fraction });
                var expected = strings.Format("Stage_Hash", 2, 7, fraction) + " · " + path;
                WpfTestHost.PumpUntil(() => status.Text == expected);
                Assert.AreEqual(7d, meter.Maximum);
                Assert.AreEqual(1 + fraction, meter.Value);
            }
        }
        finally
        {
            scanner.Finished.TrySetResult(new([], []));
            WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
        }
        Assert.AreEqual(strings.Format("Summary", 0, 0, 0, 0), status.Text);
    });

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
