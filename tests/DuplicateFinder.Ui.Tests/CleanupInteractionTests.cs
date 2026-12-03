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
    private static string ExpectedStatus(string code, string text)
    {
#if DEBUG
        return $"[ScanStage.{code}] {text}";
#else
        return text;
#endif
    }

    [TestMethod]
    public Task StatusCodesIdentifyTheSameStagesInEveryLanguage() => WpfTestHost.RunAsync((app, strings) =>
    {
        var scanner = new FinishingScanner();
        var empty = ShowResults(new ResultsViewModel(), new ThemeService(app), new Preferences());
        Assert.AreEqual(ExpectedStatus("StartHint", strings["StartHint"]), ((TextBlock)empty.FindName("Status")).Text);
        empty.Close();
        var window = ShowResults(new ResultsViewModel(), new ThemeService(app),
            new Preferences { Roots = [new SearchRoot(@"C:\scan", 1)] }, scanner: scanner);
        var status = (TextBlock)window.FindName("Status");
        window.ScanCommand.Execute(null);
        WpfTestHost.PumpUntil(() => scanner.Started.Task.IsCompleted);
        try
        {
            ReadOnlySpan<string> languages = ["en", "de", "zh-Hans"];
            ReadOnlySpan<string> stages = ["Search", "Metadata", "Compare", "Signature", "CatalogIndex", "Catalog", "Recycle"];
            foreach (var language in languages)
            {
                strings.SetCulture(language);
                foreach (var stage in stages)
                {
                    const string path = @"C:\scan\sample";
                    scanner.Progress!.Report(new(stage, path, 1, 0));
                    var text = stage == "Search" ? strings.Format("Stage_Search", 1) : strings["Stage_" + stage];
                    WpfTestHost.PumpUntil(() => status.Text == ExpectedStatus(stage, text) + " · " + path);
                }
            }
        }
        finally
        {
            scanner.Finished.TrySetResult(new([], []));
            WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
        }
    });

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
        Assert.StartsWith(ExpectedStatus("Cancelled", strings["Row_Cancelled"]), ((TextBlock)window.FindName("Status")).Text);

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
    public Task HashStatusSeparatesOverallProgressFromTheFileAndChangesBeforeResultsAreDisplayed() => WpfTestHost.RunAsync((app, strings) =>
    {
        var scanner = new FinishingScanner();
        var preferences = new Preferences { Roots = [new SearchRoot(@"C:\scan", 1)] };
        var model = new ResultsViewModel();
        var window = ShowResults(model, new ThemeService(app), preferences, scanner: scanner);
        var status = (TextBlock)window.FindName("Status");
        var tip = (ToolTip)status.ToolTip;
        var meter = (ProgressBar)window.FindName("Meter");
        const string path = @"C:\scan\large.bin";
        var hash = new ScanProgress("Hash", path, 1523, 2409) { FilesOfSize = 2, SizeInBytes = 4096 };
        string? statusAtReplace = null;
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ResultsViewModel.View)) statusAtReplace = status.Text;
        };
        window.ScanCommand.Execute(null);
        WpfTestHost.PumpUntil(() => scanner.Started.Task.IsCompleted);
        try
        {
            Check(hash with { FileFraction = .25 }, .63, 1523, strings.Format("HashCurrentFile", .25));
            Check(hash with { FileFraction = .75 }, .63, 1523, strings.Format("HashCurrentFile", .75));
            // A small file can start and finish between two dispatcher ticks.
            scanner.Progress!.Report(hash with { FileFraction = 0 });
            Check(hash with { FileFraction = 1 }, .63, 1524);
            Check(hash with { Stage = "OpenHashCandidate", Completed = 1524, Path = @"C:\scan\next.bin" }, .63, 1524);
            Check(hash with { Completed = 2408, FileFraction = .999 }, .99, 2408, strings.Format("HashCurrentFile", .99));
            Check(hash with { Completed = 2408, FileFraction = 1 }, 1, 2409);
            scanner.Progress!.Report(new("GroupHashes", "", 0, 0));
            WpfTestHost.PumpUntil(() => status.Text == ExpectedStatus("GroupHashes", strings["Stage_GroupHashes"]));
        }
        finally
        {
            tip.IsOpen = false;
            scanner.Finished.TrySetResult(new([], []));
            WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
        }
        Assert.AreEqual(ExpectedStatus("DisplayResults", strings["Stage_DisplayResults"]), statusAtReplace);
        Assert.AreEqual(ExpectedStatus("Summary", strings.Format("Summary", 0, 0, 0, 0)), status.Text);

        void Check(ScanProgress update, double overall, int done, string? detail = null)
        {
            scanner.Progress!.Report(update);
            var summary = strings.Format("Stage_Hash", overall, done, 2409);
            if (update.Stage == "OpenHashCandidate") summary += " · " + strings["HashOpening"];
            var extended = summary + " · " + strings.Format("HashSize", 2, 4096);
            if (detail != null) extended += " · " + detail;
#if DEBUG
            var line = ExpectedStatus(update.Stage, extended);
#else
            var line = summary;
#endif
            var value = update.Completed + update.FileFraction.GetValueOrDefault();
            WpfTestHost.PumpUntil(() => status.Text == line + " · " + update.Path && meter.Value == value);
            tip.PlacementTarget = status;
            tip.IsOpen = true;
            WpfTestHost.PumpUntil(() => Equals(tip.Content, ExpectedStatus(update.Stage, extended) + " · " + update.Path));
            Assert.AreEqual(2409d, meter.Maximum);
        }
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
