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
    [DataRow(10_000)]
    [DataRow(100_000)]
    public Task LargeBulkMarksKeepTheReviewConsistentAndYieldToInput(int fileCount) =>
        WpfTestHost.RunAsync((app, _) =>
        {
            var root = new SearchRoot(@"D:\Photos", 3);
            var files = new FoundFile[fileCount];
            for (var group = 1; group < fileCount / 2; group++)
            {
                files[2 * group - 2] = Photo(root, $@"Archive\{group}.jpg", group);
                files[2 * group - 1] = Photo(root, $@"Copies\{group}.jpg", group);
            }
            files[^2] = Photo(root, @"Copies\single.jpg", 0);
            files[^1] = Photo(root, @"Archive\single.jpg", 0);
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var hashes = new PausedResultHashes(Dispatcher.CurrentDispatcher, entered, release);
            files[4].Hashes = hashes;
            var model = new ResultsViewModel { ShowWholeGroups = true };
            model.Replace(files);
            var selected = model.Rows[^3];
            selected.Marked = true;
            selected.Group!.IsExpanded = true;
            model.Filter("Copies", ResultKind.MarkedGroups, SignatureFilter.All);
            WaitForFilter(model);
            var bin = new RecordingRecycleBin();
            var window = ShowResults(model, new ThemeService(app),
                new Preferences { Roots = [root], ShowWholeGroups = true }, recycleBin: bin);
            var grid = (DataGrid)window.FindName("Files");
            grid.SelectedItem = selected;
            var check = ((Button)window.FindName("MarkAllButton")).Command;
            var clear = ((Button)window.FindName("ClearMarksButton")).Command;
            var resets = 0;
            var countChanges = 0;
            ((INotifyCollectionChanged)model.View).CollectionChanged += (_, e) =>
            {
                if (e.Action == NotifyCollectionChangedAction.Reset) resets++;
            };
            model.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ResultsViewModel.MarkedCount)) countChanges++;
            };

            var lastNotifications = 0;
            var betweenBatches = new List<(int Count, bool Last, int Notifications, bool CanCancel)>();
            model.Rows[^1].PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ResultRow.Marked)) lastNotifications++;
            };
            model.Rows[0].PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(ResultRow.Marked)) return;
                window.Dispatcher.InvokeAsync(() => betweenBatches.Add((model.MarkedCount, model.Rows[^1].Marked,
                    lastNotifications, window.CancelCommand.CanExecute(null))), DispatcherPriority.Input);
            };

            var clock = Stopwatch.StartNew();
            check.Execute(null);
            try
            {
                WpfTestHost.PumpUntil(() => entered.IsSet || !model.IsBusy, drainLayout: false, timeoutSeconds: 60);
                Assert.IsTrue(entered.IsSet);
                Assert.IsFalse(hashes.ReadOnDispatcher);
                WpfTestHost.CheckAtInputPriority(() =>
                {
                    Assert.IsTrue(window.CancelCommand.CanExecute(null));
                    Assert.IsFalse(check.CanExecute(null) || clear.CanExecute(null) || window.RecycleCommand.CanExecute(null));
                    Assert.AreEqual(1, model.MarkedCount);
                    Assert.AreEqual(2, model.VisibleCount);
                    Assert.AreSame(selected, grid.SelectedItem);
                    Assert.AreEqual(0, resets);
                });
            }
            finally { release.Set(); }
            WpfTestHost.PumpUntil(() => !model.IsBusy, timeoutSeconds: 60);
            Console.WriteLine($"Mark all {fileCount} files took {clock.ElapsedMilliseconds} ms including the input probe.");
            Assert.AreEqual((fileCount, true, 0, false), betweenBatches.Single());
            Assert.AreEqual(1, resets);
            Assert.AreEqual(1, countChanges);
            Assert.AreEqual(fileCount, model.MarkedCount);
            Assert.IsTrue(model.Rows.All(row => row.Marked));
            Assert.AreEqual(2, model.HiddenMarks);
            Assert.AreEqual(fileCount - 2, model.VisibleCount);
            Assert.AreEqual(fileCount / 2 - 1, model.ComparisonCount);
            Assert.AreSame(selected, grid.SelectedItem);
            Assert.IsTrue(selected.Group.IsExpanded);
            Assert.AreEqual(2, selected.Group.MarkedCount);
            Assert.IsTrue(clear.CanExecute(null));
            Assert.IsFalse(check.CanExecute(null));

            // Interrupt capture before it can touch a single live mark.
            clear.Execute(null);
            WpfTestHost.CheckAtInputPriority(() =>
            {
                Assert.IsTrue(model.IsBusy && window.CancelCommand.CanExecute(null));
                window.CancelCommand.Execute(null);
            });
            WpfTestHost.PumpUntil(() => !model.IsBusy, timeoutSeconds: 60);
            Assert.AreEqual(1, resets);
            Assert.AreEqual(1, countChanges);
            Assert.AreEqual(fileCount, model.MarkedCount);
            Assert.IsTrue(model.Rows.All(row => row.Marked));

            clock.Restart();
            clear.Execute(null);
            WpfTestHost.PumpUntil(() => !model.IsBusy, timeoutSeconds: 60);
            Console.WriteLine($"Clear all {fileCount} files took {clock.ElapsedMilliseconds} ms.");
            Assert.HasCount(2, betweenBatches);
            Assert.AreEqual((0, false, 1, false), betweenBatches[1]);
            Assert.AreEqual(2, lastNotifications);
            Assert.AreEqual(2, resets);
            Assert.AreEqual(2, countChanges);
            Assert.AreEqual(0, model.MarkedCount);
            Assert.AreEqual(0, model.HiddenMarks);
            Assert.AreEqual(0, model.VisibleCount);
            Assert.IsTrue(model.Rows.All(row => !row.Marked && row.MatchHint == null));
            Assert.IsTrue(check.CanExecute(null));
            Assert.IsFalse(clear.CanExecute(null) || window.RecycleCommand.CanExecute(null));

            // Individual edits must still update group membership and the count after the swaps.
            selected.Marked = true;
            Assert.AreEqual(2, model.VisibleCount);
            Assert.AreEqual(1, selected.Group.MarkedCount);
            selected.Marked = false;
            Assert.AreEqual(0, model.VisibleCount);
            Assert.IsEmpty(bin.Paths);
        });

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task InterruptedBulkMarksNeverReachAClosedOrReplacedSession(bool close) =>
        WpfTestHost.RunAsync((app, _) =>
        {
            var model = new ResultsViewModel();
            model.Replace(Enumerable.Range(1, 10_000).Select(i => Copy($@"D:\Photos\{i}.bin", 1, 1)));
            var first = model.Rows[0];
            var last = model.Rows[^1];
            first.Marked = true;
            var window = ShowResults(model, new ThemeService(app));
            window.MarkAllCommand.Execute(null);
            WpfTestHost.CheckAtInputPriority(() =>
            {
                Assert.IsTrue(model.IsBusy);
                if (close) window.Close();
                else model.Replace([Copy(@"D:\Other\new.bin", 0, 1)]);
            });
            WpfTestHost.PumpUntil(() => !model.IsBusy && (!close || !window.IsVisible));
            Assert.IsTrue(first.Marked);
            Assert.IsFalse(last.Marked);
            Assert.AreEqual(close ? 1 : 0, model.MarkedCount);
            if (!close) Assert.IsFalse(model.Rows.Single().Marked);
        });
}