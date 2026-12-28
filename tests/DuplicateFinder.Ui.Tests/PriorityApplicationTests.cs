using System.Collections.Specialized;
using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Threading;
using DuplicateFinder.App;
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
    public Task LargePriorityApplyPublishesSortedPairsWithoutLosingSelection(int fileCount) =>
        WpfTestHost.RunAsync((app, _) =>
        {
            var root = new SearchRoot(@"D:\Photos", 3);
            var priorities = new FolderPriorities([new(@"D:\Photos\Copies\00", 5), new(@"D:\Photos\Library\01", 3)]);
            var files = new FoundFile[fileCount];
            for (var group = 1; group <= fileCount / 2; group++)
            {
                var name = $@"{group % 100:D2}\{group:D6}.jpg";
                files[2 * group - 2] = Photo(root, $@"Library\{name}", group);
                files[2 * group - 1] = Photo(root, $@"Copies\{name}", group);
            }

            // This pair starts outside the mixed-priority view. Its Library
            // member needs a checksum lookup only when applying the new draft.
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var hashes = new PausedResultHashes(Dispatcher.CurrentDispatcher, entered, release);
            files[^4].Hashes = hashes;
            var model = new ResultsViewModel { ShowWholeGroups = true };
            var load = model.ReplaceAsync(files, CancellationToken.None, priorities);
            WpfTestHost.PumpUntil(() => load.IsCompleted, timeoutSeconds: 60);
            load.GetAwaiter().GetResult();
            model.Filter("Copies", ResultKind.MixedPriorities, SignatureFilter.All);
            WaitForFilter(model);
            var window = ShowResults(model, new ThemeService(app), new Preferences { Roots = [root], ShowWholeGroups = true });
            var grid = (DataGrid)window.FindName("Files");
            var selected = model.Rows[^1];
            var other = model.Rows[^201];
            var promoted = model.Rows[^2];
            var header = selected.Group!;
            header.IsExpanded = true;
            grid.SelectedItem = selected;
            grid.SelectedItems.Add(other);
            model.Rows[0].Marked = true;
            model.Rows[2].Marked = true;
            Assert.AreSame(selected, model.View.GetItemAt(0));
            Assert.AreEqual(fileCount / 100, model.VisibleCount);
            Assert.AreEqual(2, model.HiddenMarks);
            Assert.IsFalse(entered.IsSet);

            var resets = 0;
            ((INotifyCollectionChanged)model.View).CollectionChanged += (_, args) =>
            {
                if (args.Action == NotifyCollectionChangedAction.Reset) resets++;
            };
            var lastNotified = false;
            var inputBeforeLastNotification = false;
            promoted.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ResultRow.PrioritySource)) lastNotified = true;
            };
            model.Rows[2].PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(ResultRow.PrioritySource)) return;
                window.Dispatcher.InvokeAsync(() =>
                {
                    inputBeforeLastNotification = !lastNotified && model.IsBusy && promoted.PrioritySource.Priority == 9;
                }, DispatcherPriority.Input);
            };

            var clock = new Stopwatch();
            WpfTestHost.InspectOwnedDialogs(window, child =>
            {
                var dialog = Assert.IsInstanceOfType<FolderPriorityWindow>(child);
                dialog.Editor.Selected = dialog.Editor.Roots.Single().Children.Single(folder => folder.Name == "Library");
                dialog.Editor.PriorityText = "9";
                WpfTestHost.PumpUntil(() => dialog.ApplyCommand.CanExecute(null), timeoutSeconds: 60);
                clock.Start();
                dialog.ApplyCommand.Execute(null);
                try
                {
                    WpfTestHost.PumpUntil(() => entered.IsSet || !dialog.IsVisible, drainLayout: false, timeoutSeconds: 60);
                    Assert.IsTrue(entered.IsSet);
                    Assert.IsFalse(hashes.ReadOnDispatcher);
                    WpfTestHost.CheckAtInputPriority(() =>
                    {
                        Assert.AreSame(priorities, model.Priorities);
                        Assert.AreSame(selected, model.View.GetItemAt(0));
                        Assert.AreEqual(3, promoted.PrioritySource.Priority);
                        Assert.AreEqual(0, resets);
                        Assert.IsFalse(dialog.ApplyCommand.CanExecute(null));
                        Assert.IsFalse(window.CleanCommand.CanExecute(null));
                    });
                }
                finally { release.Set(); }
                WpfTestHost.PumpUntil(() => !dialog.IsVisible, timeoutSeconds: 60);
            }, () =>
            {
                window.PrioritiesCommand.Execute(null);
                WpfTestHost.PumpUntil(() => window.PrioritiesCommand.CanExecute(null), timeoutSeconds: 60);
            });

            Console.WriteLine($"Apply through publication for {fileCount} files took {clock.ElapsedMilliseconds} ms including the input probe.");
            Assert.IsTrue(inputBeforeLastNotification);
            Assert.IsTrue(lastNotified);
            Assert.AreEqual(1, resets);
            Assert.AreEqual(fileCount - fileCount / 100, model.VisibleCount);
            Assert.AreSame(promoted, model.View.GetItemAt(0));
            Assert.AreSame(selected, model.View.GetItemAt(1));
            Assert.AreSame(header, promoted.Group);
            Assert.IsTrue(header.IsExpanded);
            CollectionAssert.AreEquivalent(new[] { selected, other }, grid.SelectedItems.Cast<ResultRow>().ToArray());
            Assert.AreEqual(3, model.Rows[0].PrioritySource.Priority);
            Assert.AreEqual(9, model.Rows[2].PrioritySource.Priority);
            Assert.AreEqual(2, model.MarkedCount);
            Assert.AreEqual(1, model.HiddenMarks);
            Assert.IsTrue(model.Rows[2].IsComparisonCopy);
            Assert.AreEqual(model.VisibleCount / 2, model.ComparisonCount);
            Assert.IsTrue(model.View.Cast<ResultRow>().Chunk(2).All(pair =>
                pair[0].CurrentGroup == pair[1].CurrentGroup && pair[0].PrioritySource.Priority > pair[1].PrioritySource.Priority));
        });

    [TestMethod]
    public Task PriorityChangeReusesTheOrderWithTheLatestFilterAndSurvivingRows() => WpfTestHost.RunAsync((_, _) =>
    {
        var root = new SearchRoot(@"D:\Photos", 3);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var file = Photo(root, @"Keep\a.jpg");
        file.Hashes = new PausedResultHashes(Dispatcher.CurrentDispatcher, entered, release);
        var model = new ResultsViewModel();
        model.Replace([Photo(root, @"Gone\x"), file, Photo(root, @"Copies\b.jpg"), Photo(root, @"Keep\c", 2),
            Photo(root, @"Gone\y", 2)]);
        model.RemoveFromSession([model.Rows[0], model.Rows[^1]]);
        model.Filter("Copies", ResultKind.MixedPriorities, SignatureFilter.All);
        var prepare = model.PreparePrioritiesAsync(new([new(@"D:\Photos\Keep", 9)]), CancellationToken.None);
        try
        {
            WpfTestHost.PumpUntil(() => entered.IsSet || prepare.IsCompleted);
            Assert.IsTrue(entered.IsSet);
            WpfTestHost.CheckAtInputPriority(() => model.Filter("a.jpg", ResultKind.MixedPriorities, SignatureFilter.All));
        }
        finally { release.Set(); }
        WpfTestHost.PumpUntil(() => prepare.IsCompleted);
        var change = prepare.GetAwaiter().GetResult();
        Assert.IsNotNull(change);
        var publish = model.PublishPrioritiesAsync(change);
        WpfTestHost.PumpUntil(() => publish.IsCompleted);
        publish.GetAwaiter().GetResult();
        Assert.AreSame(file, model.View.Cast<ResultRow>().Single().File);
        Assert.IsTrue(model.Rows.All(row => row.MatchHint == null));
        Assert.AreEqual(0, model.Rows[^1].CurrentGroup);
        Assert.AreEqual(9, model.Rows[^1].PrioritySource.Priority);
        Assert.HasCount(2, model.ExcludedPaths);
        model.RemoveFromSession([model.Rows[0]]);
        Assert.AreEqual(0, model.VisibleCount);
        model.Filter("", ResultKind.Singles, SignatureFilter.All);
        Assert.AreEqual(2, model.VisibleCount);
        Assert.AreSame(model.Rows[^1], model.View.GetItemAt(0));
    });

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task InterruptedPriorityApplyCannotSaveOrPublishTheDraft(bool replaceSession) =>
        WpfTestHost.RunAsync((app, _) =>
        {
            var root = new SearchRoot(@"D:\Photos", 3);
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var file = Photo(root, @"Keep\a.jpg");
            file.Hashes = new PausedResultHashes(Dispatcher.CurrentDispatcher, entered, release);
            var model = new ResultsViewModel();
            model.Replace([file, Photo(root, @"Copies\b.jpg")]);
            model.Filter("Copies", ResultKind.MixedPriorities, SignatureFilter.All);
            var window = ShowResults(model, new ThemeService(app), new Preferences { Roots = [root] });
            var original = model.Rows[0];
            original.Marked = true;
            WpfTestHost.InspectOwnedDialogs(window, child =>
            {
                var dialog = Assert.IsInstanceOfType<FolderPriorityWindow>(child);
                dialog.Editor.Selected = dialog.Editor.Roots.Single().Children.Single(folder => folder.Name == "Keep");
                dialog.Editor.PriorityText = "9";
                dialog.Remember.IsChecked = true;
                WpfTestHost.PumpUntil(() => dialog.ApplyCommand.CanExecute(null));
                dialog.ApplyCommand.Execute(null);
                try
                {
                    WpfTestHost.PumpUntil(() => entered.IsSet);
                    WpfTestHost.CheckAtInputPriority(() =>
                    {
                        if (replaceSession) model.Replace([Photo(root, @"New\c"), Photo(root, @"New\d")]);
                        else dialog.CloseCommand.Execute(null);
                    });
                }
                finally { release.Set(); }
                WpfTestHost.PumpUntil(() => dialog.EditorPanel.IsEnabled);
                Assert.IsNull(dialog.Prepared);
                Assert.AreEqual(replaceSession, dialog.IsVisible);
            }, () =>
            {
                window.PrioritiesCommand.Execute(null);
                WpfTestHost.PumpUntil(() => window.PrioritiesCommand.CanExecute(null));
            });

            Assert.IsFalse(Store.FolderProfiles.ReadAutomatic().Remember);
            Assert.IsEmpty(model.Priorities.Overrides);
            Assert.AreEqual(0, model.VisibleCount);
            Assert.AreEqual(3, original.PrioritySource.Priority);
            if (replaceSession) Assert.AreNotSame(original, model.Rows[0]);
            else Assert.AreSame(original, model.Rows[0]);
            Assert.AreEqual(replaceSession ? 0 : 1, model.MarkedCount);
        });
}