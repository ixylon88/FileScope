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
    public Task CleanupRuleIsVisibleSavedAndAppliedToBothScopesWithoutRescanning() => WpfTestHost.RunAsync((app, strings) =>
    {
        var model = new ResultsViewModel();
        var a = FileAt("archive.pdf", 10);
        var b = FileAt("backup.pdf", 5);
        var c = FileAt("download.pdf", 1);
        c.Variant = 0;
        c.Streams = StreamComparison.Unknown;
        c.Diagnostic = "Stream list unavailable";
        model.Replace([a, b, c]);
        var initial = model.Rows[2];
        var theme = new ThemeService(app);
        var window = ShowResults(model, theme);
        var frame = (Border)window.FindName("CleanupGroup");
        var main = (RadioButton)window.FindName("MainStreamOnly");
        var all = (RadioButton)window.FindName("AllStreams");
        var clean = (Button)window.FindName("CleanButton");
        var priorities = (Button)window.FindName("PrioritiesButton");
        var actions = (StackPanel)window.FindName("CleanupActions");
        var recycle = (Button)window.FindName("RecycleButton");
        var subheading = (TextBlock)window.FindName("CleanupHeading");
        var heading = (TextBlock)window.FindName("FileActionsHeading");
        Assert.IsTrue(frame.IsAncestorOf(main) && frame.IsAncestorOf(all) && frame.IsAncestorOf(clean));
        Assert.IsFalse(frame.IsAncestorOf(recycle));
        Assert.IsTrue(frame.CornerRadius.TopLeft > 0);
        Assert.AreSame(window.FindResource("SubgroupHeading"), subheading.Style);
        Assert.IsTrue(subheading.FontSize < heading.FontSize);
        Assert.IsTrue(subheading.FontWeight.ToOpenTypeWeight() < heading.FontWeight.ToOpenTypeWeight());
        Assert.IsTrue(all.IsChecked == true && main.IsChecked == false);
        string[] groups = ["FileActions", "TableActions", "Dialogs"];
        foreach (var language in strings.Languages)
        {
            strings.SetCulture(language.CultureName);
            DrainLayout();
            Assert.AreEqual(strings["CleanupRule"], subheading.Text);
            Assert.IsTrue(clean.TranslatePoint(new(), main).X >= main.ActualWidth);
            var offset = recycle.TranslatePoint(new(), frame);
            Assert.IsTrue(offset.X >= frame.ActualWidth);
            Assert.AreEqual(frame.ActualHeight / 2, offset.Y + recycle.ActualHeight / 2, 1d);
            Assert.AreEqual(actions.ActualHeight / 2, recycle.TranslatePoint(new(0, recycle.ActualHeight / 2), actions).Y, 1d);
            Assert.IsTrue(priorities.TranslatePoint(new(0, priorities.ActualHeight), clean).Y < 0);
            Assert.AreEqual(clean.ActualWidth, priorities.ActualWidth, 1d);
            foreach (var group in groups)
            {
                var title = (TextBlock)window.FindName(group + "Heading");
                Assert.IsTrue(title.IsVisible);
                Assert.AreSame(window.FindResource("GroupHeading"), title.Style);
                Assert.AreEqual(strings["Group_" + group], title.Text);
            }
            Assert.AreEqual(strings["MainStreamOnly"], main.Content);
            Assert.AreEqual(strings["AllStreams"], all.Content);
            foreach (var kind in model.ResultKinds)
                Assert.AreEqual(strings[kind.Value.ToString()], kind.Label);
        }

        model.Filter("download", ResultKind.MixedPriorities, SignatureFilter.All);
        CheckPreview(CleanupRule.AllStreams, 0, 1);
        main.IsChecked = true;
        Assert.IsFalse(all.IsChecked);
        CheckPreview(CleanupRule.MainStreamOnly, 1, 2);
        model.ShowWholeGroups = true;
        WpfTestHost.PumpUntil(() => !model.IsFiltering);
        Assert.AreEqual(2, model.ComparisonCount);
        CheckPreview(CleanupRule.MainStreamOnly, 2, 2);
        all.IsChecked = true;
        CheckPreview(CleanupRule.AllStreams, 1, 1);
        main.IsChecked = true;
        Assert.AreSame(initial, model.Rows[2]);
        WpfTestHost.PumpUntil(() => window.PendingSettingsWrites.IsCompleted);
        Assert.AreEqual(CleanupRule.MainStreamOnly, Store.Load().CleanupRule);
        window.Close();
        WpfTestHost.PumpUntil(() => !window.IsVisible);
        var reopened = ShowResults(new ResultsViewModel(), theme, Store.Load());
        Assert.IsTrue(((RadioButton)reopened.FindName("MainStreamOnly")).IsChecked);
        ShortcutDialogChecks.CheckF1(reopened);

        void CheckPreview(CleanupRule rule, int filtered, int total)
        {
            var seen = false;
            WpfTestHost.InspectOwnedDialogs(window, dialog =>
            {
                var scope = Assert.IsInstanceOfType<ScopeWindow>(dialog);
                seen = true;
                Assert.Contains(strings[rule.ToString()], ((TextBlock)scope.FindName("SelectedRule")).Text);
                Assert.AreEqual(rule == CleanupRule.MainStreamOnly, ((TextBlock)scope.FindName("StreamWarning")).IsVisible);
                Assert.AreEqual(strings.Format("Counts", filtered, filtered == 0 ? 0 : 1), ((TextBlock)scope.FindName("VisibleCount")).Text);
                Assert.AreEqual(strings.Format("Counts", total, 1), ((TextBlock)scope.FindName("AllCount")).Text);
                var comparison = (TextBlock)scope.FindName("ComparisonHint");
                Assert.AreEqual(model.ShowWholeGroups, comparison.IsVisible);
                if (model.ShowWholeGroups) Assert.AreEqual(strings.Format("ComparisonCopiesHint", 2), comparison.Text);
            }, () =>
            {
                clean.Command.Execute(null);
                WpfTestHost.PumpUntil(() => clean.IsEnabled);
            });
            Assert.IsTrue(seen);
        }
    });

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
            ReadOnlySpan<string> stages = ["Search", "Metadata", "Compare", "CompareStreams", "Signature", "CatalogIndex", "Catalog", "Recycle"];
            foreach (var language in languages)
            {
                strings.SetCulture(language);
                foreach (var stage in stages)
                {
                    const string path = @"C:\scan\sample";
                    var counted = stage is "Signature" or "Catalog" or "CatalogIndex";
                    var total = stage == "Search" ? 0 : stage == "CatalogIndex" ? 1 : 123;
                    var fraction = stage is "Compare" or "CompareStreams" ? 0.5 : 0;
                    scanner.Progress!.Report(new(stage, path, 1, total) { FileFraction = fraction });
                    var text = counted ? strings.Format(total == 1 ? "StageOneFile" : "StageFiles", strings["Stage_" + stage], total) :
                        stage == "Search" ? strings.Format("Stage_Search", 1) : strings["Stage_" + stage];
                    if (!counted) text += " · " + path;
                    WpfTestHost.PumpUntil(() => status.Text == ExpectedStatus(stage, text));
                    var meter = (ProgressBar)window.FindName("Meter");
                    Assert.AreEqual(total == 0, meter.IsIndeterminate);
                    if (total > 0)
                    {
                        Assert.AreEqual(total, meter.Maximum);
                        Assert.AreEqual(1 + fraction, meter.Value);
                        Assert.AreEqual((1 + fraction) / total, window.TaskbarItemInfo.ProgressValue, 1e-12);
                    }
                    if (language == "de" && counted)
                        Assert.EndsWith(total == 1 ? " (1 Datei)" : " (123 Dateien)", status.Text);
                    if (stage is ScanStage.Signature or ScanStage.Catalog)
                    {
                        scanner.Progress.Report(new(stage, path, 1, total) { OnlineRevocation = true });
                        WpfTestHost.PumpUntil(() => status.Text == ExpectedStatus(stage, strings.Format("StageOnlineRevocation", text)));
                        Assert.AreEqual(1d, meter.Value);
                        Assert.IsFalse(meter.IsIndeterminate);
                    }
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

    [TestMethod]
    public Task RepeatingAnExplorerScanUsesTheSelectionAndPreservesSavedFolders() => WpfTestHost.RunAsync((app, strings) =>
    {
        var saved = new SearchRoot(@"C:\saved", 8);
        var paths = new[] { Path.Combine(_settingsFolder, "Grüße.bin"), Path.Combine(_settingsFolder, "another folder") };
        Store.Save(new Preferences { Roots = [saved] });
        var scanner = new FinishingScanner();
        var model = new ResultsViewModel();
        var window = ShowResults(model, new ThemeService(app), Store.Load(), scanner: scanner);
        var caption = (Button)window.FindName("ScanButton");
        try
        {
            var first = window.ScanExplorerSelectionAsync(paths);
            WpfTestHost.PumpUntil(() => scanner.Started.Task.IsCompleted);
            CollectionAssert.AreEqual(Array.ConvertAll(paths, SearchRoot.FromExplorer), scanner.Roots.ToArray());
            scanner.Finished.SetResult(new([FileAt(paths[0], 0)], []));
            WpfTestHost.PumpUntil(() => first.IsCompleted);
            first.GetAwaiter().GetResult();
            var row = model.Rows.Single();
            Assert.AreEqual(strings["ScanStartupItems"], caption.Content);
            InOptions(window, dialog =>
            {
                var items = (DataGrid)dialog.FindName("StartupItemsGrid");
                Assert.AreEqual(strings["StartupItems"], ((TabItem)dialog.FindName("SearchTab")).Header);
                Assert.IsTrue(items.IsVisible && items.IsReadOnly && !items.CanUserAddRows && !items.CanUserDeleteRows);
                Assert.AreEqual(ScrollBarVisibility.Visible, items.HorizontalScrollBarVisibility);
                CollectionAssert.AreEqual(paths, items.Items.Cast<SearchRoot>().Select(root => root.Path).ToArray());
                Assert.IsFalse(((DataGrid)dialog.FindName("RootsGrid")).IsVisible);
                Assert.IsFalse(dialog.AddFoldersCommand.CanExecute(null) || dialog.RemoveFoldersCommand.CanExecute(null));
                Assert.IsTrue(((TextBox)dialog.FindName("MinimumSize")).IsVisible);
                var autoWidth = dialog.ColumnEditor.PathAutoWidthCheckBox;
                autoWidth.IsChecked = !autoWidth.IsChecked;
                dialog.SaveCommand.Execute(null);
            });
            InOptions(window, dialog =>
            {
                var useSaved = (Button)dialog.FindName("UseSavedFoldersButton");
                Assert.IsTrue(useSaved.IsVisible && useSaved.IsEnabled);
                useSaved.Command.Execute(null);
                WpfTestHost.PumpUntil(() => !dialog.UsesStartupItems);
                dialog.UpdateLayout();
                var roots = (DataGrid)dialog.FindName("RootsGrid");
                Assert.AreEqual(strings["SearchFolders"], ((TabItem)dialog.FindName("SearchTab")).Header);
                Assert.IsTrue(roots.IsVisible && dialog.AddFoldersCommand.CanExecute(null));
                Assert.IsFalse(((DataGrid)dialog.FindName("StartupItemsGrid")).IsVisible);
                var entry = roots.Items.Cast<OptionsWindow.RootEditor>().Single();
                Assert.AreEqual((saved.Path, "8"), (entry.Path, entry.Priority));
                entry.Priority = "99";
                dialog.CloseCommand.Execute(null);
            });
            Assert.AreSame(row, model.Rows.Single());
            Assert.AreEqual(strings["ScanStartupItems"], caption.Content);
            scanner.NextRun();
            window.ScanCommand.Execute(null);
            WpfTestHost.PumpUntil(() => scanner.Started.Task.IsCompleted);
            CollectionAssert.AreEqual(paths, scanner.Roots.Select(r => r.Path).ToArray());
        }
        finally
        {
            scanner.Finished.TrySetResult(new([], []));
            WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
            window.Close();
            WpfTestHost.PumpUntil(() => !window.IsVisible);
        }
        CollectionAssert.AreEqual(new[] { saved }, Store.Load().Roots);
    });

    private sealed class FinishingScanner : IDuplicateScanner
    {
        internal TaskCompletionSource Started { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<ScanResult> Finished { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal IProgress<ScanProgress>? Progress { get; private set; }
        internal IReadOnlyList<SearchRoot> Roots { get; private set; } = [];

        internal void NextRun()
        {
            Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public Task<ScanResult> ScanAsync(IReadOnlyList<SearchRoot> roots, SearchOptions options,
            IProgress<ScanProgress>? progress = null, CancellationToken token = default)
        {
            Roots = roots;
            Progress = progress;
            Started.TrySetResult();
            return Finished.Task;
        }
    }

    [TestMethod]
    public Task HashMeterTracksCandidatesAndCurrentFileWhileStatusShowsThePhaseTotal() => WpfTestHost.RunAsync((app, strings) =>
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
            Assert.AreEqual(Dock.Left, DockPanel.GetDock(meter));
            Check(hash with { FileFraction = .25 });
            Check(hash with { FileFraction = .75 });
            // A small file can start and finish between two dispatcher ticks.
            scanner.Progress!.Report(hash with { FileFraction = 0 });
            Check(hash with { FileFraction = 1 });
            Check(hash with { Stage = "OpenHashCandidate", Completed = 1524, Path = @"C:\scan\next.bin" });
            Check(hash with { Completed = 2408, FileFraction = .999 });
            Check(hash with { Completed = 2408, FileFraction = 1 });
            scanner.Progress!.Report(new("GroupHashes", "", 1204, 2409));
            WpfTestHost.PumpUntil(() => status.Text == ExpectedStatus("GroupHashes", strings["Stage_GroupHashes"]));
            Assert.IsFalse(meter.IsIndeterminate);
            Assert.AreEqual(1204d, meter.Value);
        }
        finally
        {
            scanner.Finished.TrySetResult(new([], []));
            WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
        }
        Assert.AreEqual(ExpectedStatus("DisplayResults", strings["Stage_DisplayResults"]), statusAtReplace);
        Assert.AreEqual(ExpectedStatus("Summary", strings.Format("Summary", 0, 0, 0, 0)), status.Text);

        void Check(ScanProgress update)
        {
            scanner.Progress!.Report(update);
            var line = ExpectedStatus(update.Stage, strings.Format("StageFiles", strings["Stage_" + update.Stage], update.Total));
            var value = update.Completed + update.FileFraction.GetValueOrDefault();
            WpfTestHost.PumpUntil(() => status.Text == line && meter.Value == value);
            Assert.AreEqual(update.Path, tip.Content);
            Assert.AreEqual(2409d, meter.Maximum);
            Assert.IsFalse(meter.IsIndeterminate);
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
