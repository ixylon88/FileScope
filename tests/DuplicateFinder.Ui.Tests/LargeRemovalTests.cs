using System.Collections.Specialized;
using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Threading;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;
using FileScope.Ui.Tests;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    [DataRow(10_000, false)]
    [DataRow(100_000, false)]
    [DataRow(10_000, true)]
    [DataRow(100_000, true)]
    public Task LargeSessionRemovalExcludesOnlySelectedFiles(int fileCount, bool copiesOnly) =>
        WpfTestHost.RunAsync((app, _) =>
        {
            var files = RemovalPairs(fileCount);
            var expected = copiesOnly ? files.Where((_, i) => i % 2 == 1).ToArray() : files;
            var model = RemovalTable(files, copiesOnly);
            model.Rows[0].Marked = true;
            model.Rows[1].Marked = true;
            var scanner = new FinishingScanner();
            var bin = new RecordingRecycleBin();
            var window = ShowResults(model, new ThemeService(app),
                new Preferences { Roots = [files[0].Root, files[1].Root], ShowWholeGroups = false },
                scanner: scanner, recycleBin: bin);
            var grid = (DataGrid)window.FindName("Files");
            DrainLayout();
            Assert.AreEqual(expected.Length, grid.Items.Count);

            // Record Select All separately. The production command snapshots the selection and clears it.
            var clock = Stopwatch.StartNew();
            grid.SelectAll();
            DrainLayout();
            var selectTime = clock.ElapsedMilliseconds;
            Assert.AreEqual(expected.Length, grid.SelectedItems.Count);
            Assert.IsTrue(window.RemoveFromSessionCommand.CanExecute(null));

            var changes = 0;
            var resets = 0;
            ((INotifyCollectionChanged)grid.Items).CollectionChanged += (_, e) =>
            {
                changes++;
                if (e.Action == NotifyCollectionChangedAction.Reset) resets++;
            };
            clock.Restart();
            var input = window.Dispatcher.InvokeAsync(() => (clock.Elapsed, grid.Items.Count, model.IsBusy),
                DispatcherPriority.Input);
            window.RemoveFromSessionCommand.Execute(null);
            WpfTestHost.PumpUntil(() => input.Task.IsCompleted && !model.IsBusy, timeoutSeconds: 300);
            Console.WriteLine($"DF session {fileCount} files, selected {expected.Length} in {selectTime} ms, " +
                $"remove through layout {clock.ElapsedMilliseconds} ms, grid changes {changes}, " +
                $"first input at {input.Result.Elapsed.TotalMilliseconds:F1} ms with {input.Result.Count} visible rows.");

            Assert.IsTrue(input.Result.IsBusy);
            Assert.AreEqual(expected.Length, input.Result.Count);
            Assert.AreEqual(1, changes);
            Assert.AreEqual(1, resets);
            Assert.IsTrue(model.ExcludedPaths.SetEquals(expected.Select(file => file.Path)));
            Assert.IsEmpty(grid.Items);
            Assert.IsEmpty(grid.Items.Groups);
            Assert.IsEmpty(grid.SelectedItems);
            Assert.IsFalse(window.RemoveFromSessionCommand.CanExecute(null));
            Assert.AreEqual(copiesOnly, window.CleanCommand.CanExecute(null));
            Assert.AreEqual(copiesOnly, window.RecycleCommand.CanExecute(null));
            Assert.AreEqual(copiesOnly ? 1 : 0, model.HiddenMarks);
            Assert.IsEmpty(bin.Paths);
            Assert.IsFalse(scanner.Started.Task.IsCompleted);

            model.ResetFiltersCommand.Execute(null);
            WaitForFilter(model);
            Assert.AreEqual(fileCount - expected.Length, grid.Items.Count);
            Assert.AreEqual(0, model.HiddenMarks);
            if (!copiesOnly)
            {
                Assert.IsEmpty(model.Rows);
                Assert.AreEqual(0, model.MarkedCount);
                return;
            }

            CheckRemainingOriginals(model, files);
            Assert.AreSame(files[0], model.Manual().Single().File);
            Assert.AreEqual(1, model.LastCopiesSelected());
            Assert.IsEmpty(model.CreateCleanupPlans().All.Items);
        });

    [TestMethod]
    [DataRow(10_000, false)]
    [DataRow(100_000, false)]
    [DataRow(10_000, true)]
    [DataRow(100_000, true)]
    public Task LargeRecycleResultsKeepFailuresAndReclassifySurvivors(int fileCount, bool copiesOnly) =>
        WpfTestHost.RunAsync((app, _) =>
        {
            var files = RemovalPairs(fileCount);
            var model = RemovalTable(files, false);
            var outcomes = files.Where((_, i) => !copiesOnly || i % 2 == 1)
                .Select(file => new RecycleResult(file, true, null)).ToArray();
            if (!copiesOnly)
            {
                // Both files in the first pair stay listed. The unconfirmed copy cannot protect the marked one.
                outcomes[0] = new(files[0], false, "Access denied");
                outcomes[1] = new(files[1], false, "No confirmation", Unconfirmed: true);
            }
            model.Rows[0].Marked = true;
            model.Rows[^1].Marked = true;
            var scanner = new FinishingScanner();
            var bin = new RecordingRecycleBin();
            var window = ShowResults(model, new ThemeService(app),
                new Preferences { Roots = [files[0].Root, files[1].Root] }, scanner: scanner, recycleBin: bin);
            var grid = (DataGrid)window.FindName("Files");
            if (!copiesOnly) grid.SelectedItem = model.Rows[0];
            DrainLayout();
            Assert.AreEqual(fileCount, grid.Items.Count);

            // Start at the boundary where the shell has already returned the outcomes.
            var changes = 0;
            var resets = 0;
            ((INotifyCollectionChanged)grid.Items).CollectionChanged += (_, e) =>
            {
                changes++;
                if (e.Action == NotifyCollectionChangedAction.Reset) resets++;
            };
            var clock = Stopwatch.StartNew();
            var input = window.Dispatcher.InvokeAsync(() => (clock.Elapsed, grid.Items.Count, model.IsBusy),
                DispatcherPriority.Input);
            var job = window.RunJobAsync(_ => window.ApplyRecycleResultsAsync(outcomes));
            WpfTestHost.PumpUntil(() => input.Task.IsCompleted && job.IsCompleted, timeoutSeconds: 300);
            job.GetAwaiter().GetResult();
            Console.WriteLine($"DF recycle {fileCount} files, {outcomes.Length} outcomes, " +
                $"apply through layout {clock.ElapsedMilliseconds} ms, grid changes {changes}, " +
                $"first input at {input.Result.Elapsed.TotalMilliseconds:F1} ms with {input.Result.Count} visible rows.");

            Assert.IsTrue(input.Result.IsBusy, "Process input while the result job is active.");
            Assert.AreEqual(fileCount, input.Result.Count);
            Assert.AreEqual(1, changes);
            Assert.AreEqual(1, resets);
            Assert.IsFalse(model.IsBusy);
            Assert.IsEmpty(model.ExcludedPaths);
            Assert.IsEmpty(bin.Paths);
            Assert.IsFalse(scanner.Started.Task.IsCompleted);
            Assert.AreEqual(1, model.MarkedCount);
            Assert.AreEqual(1, model.LastCopiesSelected());
            Assert.AreSame(files[0], model.Manual().Single().File);
            Assert.IsTrue(window.RecycleCommand.CanExecute(null));

            if (copiesOnly)
            {
                CheckRemainingOriginals(model, files);
                Assert.IsEmpty(model.CreateCleanupPlans().All.Items);
                return;
            }

            Assert.AreEqual(2, grid.Items.Count);
            Assert.AreEqual(2, model.Rows.Count);
            Assert.AreSame(model.Rows[0], grid.SelectedItem);
            Assert.AreSame(files[0], model.Rows[0].File);
            Assert.AreSame(files[1], model.Rows[1].File);
            Assert.AreEqual(outcomes[0], model.Rows[0].RecycleFailure);
            Assert.AreEqual(outcomes[1], model.Rows[1].RecycleFailure);
            Assert.IsTrue(model.Rows.All(row => row.CurrentGroup == 1));
            model.Filter("", ResultKind.Diagnostics, SignatureFilter.All);
            WaitForFilter(model);
            Assert.AreEqual(2, grid.Items.Count);
        });

    [TestMethod]
    [DataRow(10_000, false)]
    [DataRow(100_000, false)]
    [DataRow(10_000, true)]
    [DataRow(100_000, true)]
    public Task RemovalCancellationRespectsCompletedTransfersAndTheLatestFilter(int fileCount, bool recycled) =>
        WpfTestHost.RunAsync((app, _) =>
        {
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var hashes = new PausedResultHashes(Dispatcher.CurrentDispatcher, entered, release);
            var files = RemovalPairs(fileCount);
            files[0].Hashes = hashes;
            // Keep the full comparison, but select the same 80 copies with one
            // grid command. Adding off-screen rows one by one dominates this test.
            var copies = files.Where((_, i) => i % 2 == 1).Take(80).ToArray();
            foreach (var copy in copies) copy.Diagnostic = "Retry";
            var model = RemovalTable(files, false);
            model.Filter("", ResultKind.Diagnostics, SignatureFilter.All);
            WaitForFilter(model);
            var window = ShowResults(model, new ThemeService(app), new Preferences { ShowWholeGroups = false });
            var grid = (DataGrid)window.FindName("Files");
            var first = model.Rows[0];
            var other = model.Rows[^1];
            other.Group!.IsExpanded = true;
            first.Marked = other.Marked = true;
            var job = Task.CompletedTask;
            Assert.AreEqual(copies.Length, grid.Items.Count);
            if (recycled)
            {
                var completed = copies.Select(file => new RecycleResult(file, true, null)).ToArray();
                job = window.RunJobAsync(_ =>
                {
                    window.CancelCommand.Execute(null);
                    return window.ApplyRecycleResultsAsync(completed);
                });
            }
            else
            {
                grid.SelectAll();
                Assert.AreEqual(copies.Length, grid.SelectedItems.Count);
                window.RemoveFromSessionCommand.Execute(null);
            }

            try
            {
                // There are no singles in the live comparison. Only the worker
                // can search the first survivor while preparing its new group.
                WpfTestHost.CheckAtInputPriority(() => model.Filter("Copies", ResultKind.Singles, SignatureFilter.All));
                WpfTestHost.PumpUntil(() => entered.IsSet || !model.IsBusy, drainLayout: false, timeoutSeconds: 60);
                Assert.IsTrue(entered.IsSet);
                Assert.IsFalse(hashes.ReadOnDispatcher);
                WpfTestHost.CheckAtInputPriority(() =>
                {
                    Assert.IsTrue(model.IsBusy);
                    Assert.IsFalse(window.CleanCommand.CanExecute(null) || window.RemoveFromSessionCommand.CanExecute(null));
                    Assert.AreEqual(fileCount, model.Rows.Count);
                    Assert.AreEqual(1, first.CurrentGroup);
                    Assert.IsEmpty(model.ExcludedPaths);
                    Assert.AreEqual(!recycled, window.CancelCommand.CanExecute(null));
                    if (recycled) model.Filter("Archive", ResultKind.Singles, SignatureFilter.All);
                    else window.CancelCommand.Execute(null);
                });
            }
            finally { release.Set(); }
            WpfTestHost.PumpUntil(() => !model.IsBusy && job.IsCompleted && !model.IsFiltering, timeoutSeconds: 60);
            job.GetAwaiter().GetResult();
            Assert.AreEqual(recycled ? fileCount - copies.Length : fileCount, model.Rows.Count);
            Assert.AreEqual(recycled ? copies.Length : 0, model.VisibleCount);
            Assert.AreEqual(2, model.MarkedCount);
            Assert.AreEqual(recycled ? 1 : 2, model.HiddenMarks);
            Assert.AreSame(first, model.Rows[0]);
            Assert.AreSame(other, model.Rows[^1]);
            Assert.IsTrue(other.Group.IsExpanded);
            Assert.AreEqual(recycled ? 0 : 1, first.CurrentGroup);
            Assert.IsEmpty(model.ExcludedPaths);
            if (recycled)
            {
                Assert.AreSame(first, grid.Items[0]);
                Assert.IsNotNull(first.MatchHint);
                model.SelectedKind = ResultKind.MarkedGroups;
                WaitForFilter(model);
                Assert.AreEqual(1, model.VisibleCount);
                other.Marked = false;
                Assert.AreEqual(0, model.VisibleCount);
            }
        });

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task InterruptedSessionRemovalKeepsTheSelectionOrLeavesANewScanAlone(bool replace) =>
        WpfTestHost.RunAsync((app, _) =>
        {
            var files = RemovalPairs(10_000);
            var model = RemovalTable(files, true);
            var window = ShowResults(model, new ThemeService(app), new Preferences { ShowWholeGroups = false });
            var grid = (DataGrid)window.FindName("Files");
            var selected = model.Rows[1];
            selected.Marked = true;
            grid.SelectAll();
            window.RemoveFromSessionCommand.Execute(null);
            WpfTestHost.CheckAtInputPriority(() =>
            {
                Assert.IsTrue(model.IsBusy);
                if (replace) model.Replace([files[1]]);
                else window.CancelCommand.Execute(null);
            });
            WpfTestHost.PumpUntil(() => !model.IsBusy);
            Assert.IsEmpty(model.ExcludedPaths);
            Assert.AreEqual(replace ? 1 : files.Length, model.Rows.Count);
            Assert.AreEqual(replace ? 0 : 1, model.MarkedCount);
            if (replace) Assert.AreNotSame(selected, model.Rows.Single());
            else Assert.AreEqual(files.Length / 2, grid.SelectedItems.Count);
        });

    [TestMethod]
    public Task BulkRecycleRetainsSessionExclusionsAndLastCopyEvidenceAcrossRetries() =>
        WpfTestHost.RunAsync((app, _) =>
        {
            var files = RemovalPairs(200);
            var model = RemovalTable(files, false);
            var rows = model.Rows.ToArray();
            model.RemoveFromSession([rows[0]]);
            for (var i = 2; i <= 8; i += 2) rows[i].Marked = true;
            var changed = new RecycleResult(files[5], false, "Changed") { ChangedCopies = [files[5].Path] };
            model.RemoveMoved([new(files[3], false, "Unconfirmed", Unconfirmed: true), changed]);
            Assert.AreEqual(2, model.LastCopiesSelected());

            var window = ShowResults(model, new ThemeService(app));
            model.Filter("", ResultKind.MarkedGroups, SignatureFilter.All);
            var retry = new RecycleResult(files[3], false, "Access denied on retry");
            RecycleResult[] results =
            [
                retry,
                new(files[7], false, "Missing") { MissingCopies = [files[7].Path] },
                new(files[9], false, "Missing") { NotFound = new(files[9].Path, false) },
                .. files.Skip(10).Select(file => new RecycleResult(file, true, null))
            ];
            var job = window.RunJobAsync(_ => window.ApplyRecycleResultsAsync(results));
            WpfTestHost.PumpUntil(() => job.IsCompleted);
            job.GetAwaiter().GetResult();

            Assert.AreEqual(files[0].Path, model.ExcludedPaths.Single());
            Assert.IsTrue(model.Rows.SequenceEqual(rows.Skip(1).Take(9)));
            Assert.AreSame(retry, rows[3].RecycleFailure);
            Assert.AreSame(changed, rows[5].RecycleFailure);
            Assert.AreEqual(4, model.LastCopiesSelected());
            Assert.AreEqual(8, model.VisibleCount);
            Assert.AreEqual(0, model.HiddenMarks);

            // The incremental path must still use the published group and mark indexes.
            model.RemoveFromSession([rows[9]]);
            Assert.AreEqual(0, rows[8].CurrentGroup);
            Assert.AreEqual(6, model.VisibleCount);
            Assert.AreEqual(1, model.HiddenMarks);
            Assert.AreEqual(4, model.LastCopiesSelected());
        });

    private static FoundFile[] RemovalPairs(int fileCount)
    {
        var files = new FoundFile[fileCount];
        for (var i = 0; i < fileCount; i += 2)
        {
            var group = i / 2 + 1;
            files[i] = Copy($@"C:\Archive\{group:D6}.bin", group, 10);
            files[i + 1] = Copy($@"D:\Copies\{group:D6}.bin", group, 1);
        }
        return files;
    }

    private static ResultsViewModel RemovalTable(FoundFile[] files, bool copiesOnly)
    {
        var model = new ResultsViewModel();
        if (copiesOnly) model.Filter("Copies", ResultKind.AllFiles, SignatureFilter.All);
        var load = model.ReplaceAsync(files, CancellationToken.None);
        WpfTestHost.PumpUntil(() => load.IsCompleted, timeoutSeconds: 60);
        load.GetAwaiter().GetResult();
        return model;
    }

    private static void CheckRemainingOriginals(ResultsViewModel model, FoundFile[] files)
    {
        var originals = files.Where((_, i) => i % 2 == 0).ToArray();
        Assert.IsTrue(model.Rows.Select(row => row.File).SequenceEqual(originals));
        Assert.IsTrue(model.Rows.All(row => row.CurrentGroup == 0));
        Assert.AreEqual(originals.Length, model.VisibleCount);
        Assert.IsTrue(model.View.Cast<ResultRow>().Select(row => row.File).SequenceEqual(originals));
        Assert.AreEqual(1, model.View.Groups.Count);
    }
}
