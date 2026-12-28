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
            ((INotifyCollectionChanged)grid.Items).CollectionChanged += (_, _) => changes++;
            clock.Restart();
            var input = window.Dispatcher.InvokeAsync(() => (clock.Elapsed, grid.Items.Count), DispatcherPriority.Input);
            window.RemoveFromSessionCommand.Execute(null);
            WpfTestHost.PumpUntil(() => input.Task.IsCompleted && !model.IsBusy, timeoutSeconds: 300);
            Console.WriteLine($"DF session {fileCount} files, selected {expected.Length} in {selectTime} ms, " +
                $"remove through layout {clock.ElapsedMilliseconds} ms, grid changes {changes}, " +
                $"first input at {input.Result.Elapsed.TotalMilliseconds:F1} ms with {input.Result.Count} visible rows.");

            // Keep the baseline independent of whether the command yields before publication.
            Assert.IsTrue(changes > 0);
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
            ((INotifyCollectionChanged)grid.Items).CollectionChanged += (_, _) => changes++;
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
            Assert.IsTrue(input.Result.Count > grid.Items.Count && input.Result.Count < fileCount,
                "The grid must accept input between result batches.");
            Assert.IsTrue(changes > 0);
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
            Assert.AreEqual(2, grid.Items.Count);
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
