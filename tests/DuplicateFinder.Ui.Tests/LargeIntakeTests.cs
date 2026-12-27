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
    [DataRow(10_000, false)]
    [DataRow(100_000, false)]
    [DataRow(10_000, true)]
    [DataRow(100_000, true)]
    public Task LargeCandidateOverviewAcceptsInputWhileConfirmingEveryPair(int fileCount, bool cancel) =>
        WpfTestHost.RunAsync((app, strings) =>
        {
            var root = new SearchRoot(@"C:\Photos", 7);
            var sizes = new SizeCandidateGroup[fileCount / 2];
            var files = new FoundFile[fileCount];
            for (var i = 0; i < sizes.Length; i++)
            {
                // Return pairs in the opposite order to the size overview. Only the paths link them.
                var group = sizes.Length - i;
                var first = $@"{root.Path}\Archive\{i:D6}.jpg";
                var second = $@"{root.Path}\Copies\{i:D6}.jpg";
                sizes[i] = new(1024L + i, [first, second]);
                files[(group - 1) * 2] = new(first, root) { Group = group, Variant = group, Streams = StreamComparison.Identical };
                files[(group - 1) * 2 + 1] = new(second, root) { Group = group, Variant = group, Streams = StreamComparison.Identical };
            }

            var model = new ResultsViewModel();
            model.Replace([FileAt("previous.bin", 1)]);
            var previous = model.Rows.Single();
            previous.Marked = true;
            var scanner = new FinishingScanner();
            var window = ShowResults(model, new ThemeService(app),
                new Preferences { Roots = [root], CloseCandidateOverviewAfterScan = false }, scanner: scanner);
            var tracked = new TrackedResultFiles(files, window.Dispatcher);
            window.ScanCommand.Execute(null);
            try
            {
                WpfTestHost.PumpUntil(() => scanner.Started.Task.IsCompleted);
                var clock = Stopwatch.StartNew();
                ((IScanCandidateProgress)scanner.Progress!).CandidatesReady(sizes);
                WpfTestHost.PumpUntil(() => window.OwnedWindows.OfType<CandidateOverviewWindow>().Any(), timeoutSeconds: 60);
                var opened = clock.ElapsedMilliseconds;
                var report = window.OwnedWindows.OfType<CandidateOverviewWindow>().Single();
                var overview = (CandidateOverviewViewModel)report.DataContext;
                var rows = overview.View!.Rows;
                WpfTestHost.CheckAtInputPriority(() =>
                {
                    Assert.IsTrue(window.CancelCommand.CanExecute(null));
                    Assert.AreEqual(fileCount, report.Candidates.Items.Count);
                    Assert.AreEqual(sizes.Length, report.Candidates.Items.Groups.Count);
                    Assert.IsTrue(rows.All(row => row.ConfirmedGroup == null));
                });

                var inputDuringConfirmation = false;
                rows[fileCount / 2].PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName != nameof(CandidateRow.ConfirmedGroup)) return;
                    window.Dispatcher.InvokeAsync(() =>
                    {
                        inputDuringConfirmation = window.CancelCommand.CanExecute(null) && rows[^1].ConfirmedGroup == null
                            && ReferenceEquals(previous, model.Rows[0]);
                        if (cancel) window.CancelCommand.Execute(null);
                    }, DispatcherPriority.Input);
                };
                rows[^1].PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(CandidateRow.ConfirmedGroup)) clock.Stop();
                };

                clock.Restart();
                scanner.Finished.SetResult(new(tracked, []) { CandidateGroups = sizes });
                WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null), timeoutSeconds: 60);
                Assert.IsTrue(inputDuringConfirmation, "Input must run between the middle and final confirmations.");
                Assert.IsFalse(tracked.ReadOnDispatcher);
                if (cancel)
                {
                    Assert.IsNull(rows[^1].ConfirmedGroup);
                    Assert.AreSame(previous, model.Rows.Single());
                    Assert.IsTrue(previous.Marked);
                    Assert.IsFalse(report.IsVisible);
                    return;
                }

                Assert.IsFalse(clock.IsRunning, "The last candidate must notify the grid.");
                Console.WriteLine($"DF {fileCount} candidates, overview ready in {opened} ms, " +
                    $"scan result to last confirmation in {clock.ElapsedMilliseconds} ms.");
                Assert.AreEqual(strings.Format("CandidateFinishedSummary", fileCount, sizes.Length, sizes.Length), overview.Summary);
                Assert.IsTrue(rows.Select(row => row.Path).SequenceEqual(sizes.SelectMany(size => size.Paths)));
                Assert.IsTrue(rows.Select((row, i) => row.ConfirmedGroup == sizes.Length - i / 2).All(match => match));
                Assert.IsTrue(model.Rows.Select(row => row.File).SequenceEqual(files));
            }
            finally
            {
                scanner.Finished.TrySetResult(new([], []));
                WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null), timeoutSeconds: 60);
            }
        });

    [TestMethod]
    [DataRow(10_000)]
    [DataRow(100_000)]
    public Task LargeExplorerSelectionReachesTheScannerInOrderAndSurvivesCancelledRescan(int fileCount) =>
        WpfTestHost.RunAsync((app, strings) =>
        {
            var saved = new SearchRoot(@"C:\Urlaubsbilder", 10);
            var paths = Enumerable.Range(0, fileCount).Select(i => $@"{saved.Path}\Köln {i % 20}\{i:D6}.jpg").ToArray();
            var scanner = new FinishingScanner();
            var model = new ResultsViewModel();
            var window = ShowResults(model, new ThemeService(app), new Preferences { Roots = [saved] }, scanner: scanner);
            DrainLayout();

            // Keep the expected order independent of the array handed over by the shell.
            string[] selection = [.. paths];
            var clock = Stopwatch.StartNew();
            var input = window.Dispatcher.InvokeAsync(() => clock.Elapsed, DispatcherPriority.Input);
            var run = window.ScanExplorerSelectionAsync(selection);
            var synchronous = clock.Elapsed;
            try
            {
                WpfTestHost.PumpUntil(() => scanner.Started.Task.IsCompleted, timeoutSeconds: 60);
                WpfTestHost.CheckAtInputPriority(() =>
                {
                    Assert.IsTrue(window.CancelCommand.CanExecute(null));
                    Assert.IsFalse(window.ScanCommand.CanExecute(null));
                    Assert.IsFalse(run.IsCompleted);
                    Assert.IsTrue(input.Task.IsCompletedSuccessfully);
                });
                Console.WriteLine($"DF Explorer {fileCount} paths, synchronous call {synchronous.TotalMilliseconds:F1} ms, " +
                    $"first input at {input.Result.TotalMilliseconds:F1} ms.");
                Assert.IsTrue(scanner.Roots.Select(root => root.Path).SequenceEqual(paths));
                Assert.IsTrue(scanner.Roots.All(root => root.AcceptFile && root.Priority == 0));
                var files = scanner.Roots.Select(root => new FoundFile(root.Path, root)).ToArray();
                scanner.Finished.SetResult(new(files, []));
            }
            finally
            {
                scanner.Finished.TrySetResult(new([], []));
                WpfTestHost.PumpUntil(() => run.IsCompleted, timeoutSeconds: 60);
            }
            run.GetAwaiter().GetResult();
            Assert.AreEqual(strings["ScanStartupItems"], ((Button)window.FindName("ScanButton")).Content);
            Assert.IsTrue(model.Rows.Select(row => row.File.Path).SequenceEqual(paths));
            Assert.IsFalse(window.PrioritiesCommand.CanExecute(null));

            var view = model.View;
            model.Rows[^1].Marked = true;
            scanner.NextRun();
            window.ScanCommand.Execute(null);
            try
            {
                WpfTestHost.PumpUntil(() => scanner.Started.Task.IsCompleted, timeoutSeconds: 60);
                Assert.IsTrue(scanner.Roots.Select(root => root.Path).SequenceEqual(paths));
                WpfTestHost.CheckAtInputPriority(() => window.CancelCommand.Execute(null));
            }
            finally
            {
                // A late empty result must not replace the completed Explorer session.
                scanner.Finished.TrySetResult(new([], []));
                WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null), timeoutSeconds: 60);
            }
            Assert.AreSame(view, model.View);
            Assert.AreEqual(fileCount, model.Rows.Count);
            Assert.IsTrue(model.Rows[^1].Marked);
        });

    [TestMethod]
    [DataRow(10_000)]
    [DataRow(100_000)]
    public Task LargeFolderSelectionPreservesEditedPrioritiesAndAddsEachExactPathOnce(int folderCount) =>
        WpfTestHost.RunAsync((_, _) =>
        {
            var saved = new SearchRoot(@"D:\Archive", 8);
            var paths = Enumerable.Range(0, folderCount).Select(i => $@"D:\Incoming\{i:D6}").ToArray();
            paths[0] = @"D:\archive"; // Folder edits distinguish case until the scanner checks the file system.
            string[] selection = [saved.Path, .. paths, paths[0], saved.Path, paths[^1]];
            var dialog = new OptionsWindow(new Preferences { Roots = [saved] }, (_, _) => null, pickFolders: _ => selection);
            var inspect = dialog.Dispatcher.InvokeAsync(() =>
            {
                try
                {
                    var grid = (DataGrid)dialog.FindName("RootsGrid");
                    var original = (OptionsWindow.RootEditor)grid.Items[0];
                    original.Priority = "17";
                    grid.SelectedItem = original;
                    var changes = 0;
                    ((INotifyCollectionChanged)grid.Items).CollectionChanged += (_, _) => changes++;

                    // Record the first input position so a later batching change can be measured.
                    var clock = Stopwatch.StartNew();
                    var input = dialog.Dispatcher.InvokeAsync(() => (clock.Elapsed, grid.Items.Count), DispatcherPriority.Input);
                    dialog.AddFoldersCommand.Execute(null);
                    WpfTestHost.PumpUntil(() => input.Task.IsCompleted && dialog.AddFoldersCommand.CanExecute(null),
                        timeoutSeconds: 60);
                    Console.WriteLine($"DF add {folderCount} folders, {clock.ElapsedMilliseconds} ms through layout, " +
                        $"{changes} grid changes, first input at {input.Result.Elapsed.TotalMilliseconds:F1} ms " +
                        $"with {input.Result.Count} rows.");

                    Assert.AreEqual(folderCount + 1, grid.Items.Count);
                    Assert.AreSame(original, grid.SelectedItem);
                    Assert.IsTrue(changes > 0 && changes <= folderCount, $"Observed {changes} grid changes.");
                    Assert.IsTrue(grid.Items.Cast<OptionsWindow.RootEditor>().Skip(1).Select(row => row.Path).SequenceEqual(paths));
                    dialog.SaveCommand.Execute(null);
                }
                finally { if (dialog.IsVisible) dialog.Close(); }
            }, DispatcherPriority.ApplicationIdle);
            dialog.ShowDialog();
            inspect.Task.GetAwaiter().GetResult();

            Assert.AreEqual(true, dialog.DialogResult);
            var roots = dialog.Result.Roots;
            Assert.AreEqual(saved with { Priority = 17 }, roots[0]);
            Assert.IsTrue(roots.Skip(1).Select(root => root.Path).SequenceEqual(paths));
            Assert.IsTrue(roots.Skip(1).All(root => root.Priority == 0));
        });
}
