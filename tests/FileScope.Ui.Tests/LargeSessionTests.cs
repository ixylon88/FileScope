using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Threading;
using FileScope.App;
using FileScope.App.ViewModels;
using FileScope.Core.Abstractions;
using FileScope.Core.Files;
using FileScope.Core.Models;

namespace FileScope.Ui.Tests;

public sealed partial class UiTests
{
    [TestMethod]
    [DataRow(10_000)]
    [DataRow(100_000)]
    public Task LargeSessionAcceptsInputDuringIntakeAndAnalysis(int fileCount) => WpfTestHost.RunAsync((_, strings) =>
    {
        var paths = Enumerable.Range(0, fileCount).Select(i => $@"C:\Photos\2025\{i % 100:D2}\{i:D6}.bin").ToArray();
        var half = fileCount / 2;
        using var gate = new JobGate();
        var analysis = new LargeSessionAnalysis(Dispatcher.CurrentDispatcher, half + 1, gate);
        using var options = CreateOptions(strings);
        using var vm = CreateMainViewModel(analysis, new EmptyPicker(), strings, options);
        var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        var grid = (DataGrid)window.FindName("ResultsGrid");
        var progress = (ProgressBar)window.FindName("OperationProgress");

        // Input queued at each quarter must run before the next quarter, regardless of batch size.
        var quarter = fileCount / 4;
        var observed = new List<int>();
        vm.Rows.CollectionChanged += (_, _) =>
        {
            int count = vm.Rows.Count;
            if (count == 0 || count == fileCount || count % quarter != 0) return;
            window.Dispatcher.InvokeAsync(() =>
            {
                if (vm.IsFileOperation && vm.CancelCommand.CanExecute(null)) observed.Add(vm.Rows.Count);
            }, DispatcherPriority.Input);
        };

        var clock = Stopwatch.StartNew();
        try
        {
            vm.BrowseCommand.Execute(paths);
            WpfTestHost.PumpUntil(() => vm.IsIdle ||
                (gate.Entered && vm.Rows.Count == fileCount && vm.Rows[half].State == RowStatus.Running), timeoutSeconds: 60);
            Assert.IsTrue(gate.Entered, "Analysis should reach the worker checkpoint.");
            Assert.HasCount(3, observed);
            for (int i = 0; i < observed.Count; i++)
            {
                Assert.IsTrue(observed[i] >= (i + 1) * quarter && observed[i] < (i + 2) * quarter,
                    $"Input queued at {(i + 1) * quarter} rows ran at {observed[i]} rows.");
            }

            WpfTestHost.CheckAtInputPriority(() =>
            {
                Assert.IsTrue(vm.CancelCommand.CanExecute(null));
                Assert.AreEqual(fileCount, grid.Items.Count);
                Assert.AreEqual(RowStatus.Completed, vm.Rows[half - 1].State);
                Assert.AreEqual(RowStatus.Running, vm.Rows[half].State);
                Assert.AreEqual(RowStatus.Queued, vm.Rows[^1].State);
                Assert.AreEqual(50d, progress.Value);
            });
        }
        finally
        {
            gate.Release();
            WpfTestHost.PumpUntil(() => vm.IsIdle, timeoutSeconds: 60);
        }

        Console.WriteLine($"FileScope {fileCount} files, intake through completion: {clock.ElapsedMilliseconds} ms.");
        Assert.IsFalse(analysis.ReadOnDispatcher);
        Assert.IsFalse(vm.HasError);
        Assert.AreEqual(fileCount, vm.LastRunSummary!.ProcessedFiles);
        Assert.AreEqual(100d, vm.Progress);
        Assert.IsTrue(vm.Rows.All(row => row.State == RowStatus.Completed));
        Assert.IsTrue(vm.Rows.Select(row => row.Result?.FullPath).SequenceEqual(paths));
    });

    [TestMethod]
    [DataRow(10_000)]
    [DataRow(100_000)]
    public Task LargeReplacementAndReanalysisYieldDuringResetAndPublication(int fileCount) =>
        WpfTestHost.RunAsync((_, strings) =>
        {
            var paths = Enumerable.Range(0, fileCount).Select(i => $@"C:\Incoming\{i:D6}.bin").ToArray();
            var half = fileCount / 2;
            using var gate = new JobGate();
            // The first file seeds the old list. The next full run replaces it.
            // Pause halfway through the following reanalysis.
            var analysis = new LargeSessionAnalysis(Dispatcher.CurrentDispatcher, 1 + fileCount + half + 1, gate);
            var scanner = new SyntheticFolder(paths);
            using var options = CreateOptions(strings);
            using var vm = CreateMainViewModel(analysis, new TestPicker { Folder = @"C:\Incoming" }, strings, options, scanner);
            var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };
            window.Show();
            var grid = (DataGrid)window.FindName("ResultsGrid");
            string[] previous = [@"C:\Previous\old.bin"];
            vm.BrowseCommand.Execute(previous);
            WpfTestHost.PumpUntil(() => vm.IsIdle);
            var old = vm.Rows.Single();
            grid.SelectedItem = old;
            vm.ClearBeforeOpeningFolder = true;
            var changes = new List<NotifyCollectionChangedAction>();
            bool queued = false, inputDuringIntake = false, inputDuringDelivery = false;
            vm.PropertyChanged += (_, e) =>
            {
                if (queued || !vm.IsFileOperation || e.PropertyName != nameof(vm.Statistics)) return;
                queued = true;
                window.Dispatcher.InvokeAsync(() =>
                {
                    inputDuringIntake = vm.IsFileOperation && vm.Rows.Count == 1 && grid.SelectedItem == old;
                }, DispatcherPriority.Input);
            };
            vm.Rows.CollectionChanged += (_, e) =>
            {
                changes.Add(e.Action);
                if (vm.Rows.Count != fileCount) return;
                var first = vm.Rows[0];
                first.PropertyChanged += (_, _) =>
                {
                    if (first.State != RowStatus.Completed || inputDuringDelivery) return;
                    window.Dispatcher.InvokeAsync(() =>
                    {
                        inputDuringDelivery = vm.IsBusy && vm.Rows[^1].State == RowStatus.Queued && vm.Progress is > 0 and < 100;
                    }, DispatcherPriority.Input);
                };
            };

            var clock = Stopwatch.StartNew();
            vm.AddFolderCommand.Execute(null);
            WpfTestHost.PumpUntil(() => vm.IsIdle, timeoutSeconds: 60);
            Console.WriteLine($"Replace and analyze {fileCount} files took {clock.ElapsedMilliseconds} ms.");
            Assert.IsFalse(vm.HasError, vm.LastError);
            Assert.IsTrue(inputDuringIntake, "Keep the old grid readable during staging.");
            Assert.IsTrue(inputDuringDelivery, "Input must run before the last completed row is published.");
            Assert.AreEqual(NotifyCollectionChangedAction.Reset, changes.Single());
            Assert.AreEqual(fileCount, grid.Items.Count);
            Assert.IsTrue(vm.Rows.Select(row => row.Result?.FullPath).SequenceEqual(paths));
            Assert.AreEqual(fileCount, vm.LastRunSummary!.ProcessedFiles);
            Assert.AreEqual(fileCount, vm.LastRunSummary.TotalBytes);
            Assert.AreEqual(100d, vm.Progress);
            old.Complete(FileAnalysisResult.Failure(old.FullPath, AnalysisError.ReadFailure, "detached"));
            Assert.AreEqual(0, vm.DiagnosticRowCount);

            var retained = vm.Rows[0];
            grid.SelectedItem = retained;
            clock.Restart();
            vm.ReanalyseCommand.Execute(null);
            try
            {
                WpfTestHost.CheckAtInputPriority(() =>
                {
                    Assert.IsTrue(vm.IsBusy && vm.CancelCommand.CanExecute(null));
                    Assert.AreEqual(RowStatus.Queued, retained.State);
                    Assert.AreEqual(RowStatus.Completed, vm.Rows[^1].State);
                    Assert.IsNull(vm.LastRunSummary);
                });
                WpfTestHost.PumpUntil(() => gate.Entered && vm.Rows[half].State == RowStatus.Running, timeoutSeconds: 60);
                WpfTestHost.CheckAtInputPriority(() =>
                {
                    Assert.AreEqual(50d, vm.Progress);
                    Assert.AreEqual(RowStatus.Completed, vm.Rows[half - 1].State);
                    Assert.AreEqual(RowStatus.Queued, vm.Rows[^1].State);
                    vm.CancelCommand.Execute(null);
                });
            }
            finally
            {
                gate.Release();
                WpfTestHost.PumpUntil(() => vm.IsIdle, timeoutSeconds: 60);
            }

            Console.WriteLine($"Reanalyze {fileCount} files and cancel halfway took {clock.ElapsedMilliseconds} ms.");
            Assert.IsFalse(analysis.ReadOnDispatcher);
            Assert.AreEqual(half, vm.LastRunSummary!.ProcessedFiles);
            Assert.AreEqual(half, vm.LastRunSummary.TotalBytes);
            Assert.IsTrue(vm.Rows.Take(half).Select(row => row.Result?.FullPath).SequenceEqual(paths.Take(half)));
            Assert.IsTrue(vm.Rows.Skip(half).All(row => row.State == RowStatus.Cancelled && row.Result == null));
            Assert.AreSame(retained, grid.SelectedItem);
            Assert.AreEqual(NotifyCollectionChangedAction.Reset, changes.Single());

            // Interrupt a later reset while the tail still contains the prior run.
            vm.ReanalyseCommand.Execute(null);
            WpfTestHost.CheckAtInputPriority(() =>
            {
                Assert.AreEqual(RowStatus.Queued, retained.State);
                Assert.AreEqual(RowStatus.Completed, vm.Rows[half - 1].State);
                vm.CancelCommand.Execute(null);
            });
            WpfTestHost.PumpUntil(() => vm.IsIdle, timeoutSeconds: 60);
            Assert.IsTrue(vm.Rows.All(row => row.State == RowStatus.Cancelled && row.Result == null));
            Assert.AreEqual(0, vm.LastRunSummary!.ProcessedFiles);
            Assert.AreEqual(0m, vm.LastRunSummary.TotalBytes);
        });

    [TestMethod]
    [DataRow(10_000)]
    [DataRow(100_000)]
    public Task LargeSessionClearCanBeCancelledWithoutLosingSubscriptions(int fileCount) =>
        WpfTestHost.RunAsync((_, strings) =>
        {
            using var gate = new JobGate();
            var analysis = new LargeSessionAnalysis(Dispatcher.CurrentDispatcher, int.MaxValue, gate);
            using var options = CreateOptions(strings);
            using var vm = CreateMainViewModel(analysis, new EmptyPicker(), strings, options);
            var paths = Enumerable.Range(0, fileCount).Select(i => $@"C:\Files\{i:D6}.bin").ToArray();
            vm.BrowseCommand.Execute(paths);
            WpfTestHost.PumpUntil(() => vm.IsIdle, timeoutSeconds: 60);
            var first = vm.Rows[0];
            var summary = vm.LastRunSummary;
            vm.ClearCommand.Execute(null);
            WpfTestHost.CheckAtInputPriority(() =>
            {
                Assert.IsTrue(vm.CancelCommand.CanExecute(null));
                Assert.AreEqual(fileCount, vm.Rows.Count);
                vm.CancelCommand.Execute(null);
            });
            WpfTestHost.PumpUntil(() => vm.IsIdle);
            Assert.AreSame(summary, vm.LastRunSummary);
            Assert.AreSame(first, vm.Rows[0]);
            first.Complete(FileAnalysisResult.Failure(first.FullPath, AnalysisError.ReadFailure, "retained"));
            Assert.AreEqual(1, vm.DiagnosticRowCount);
            var clock = Stopwatch.StartNew();
            vm.ClearCommand.Execute(null);
            WpfTestHost.CheckAtInputPriority(() => Assert.AreEqual(fileCount, vm.Rows.Count));
            WpfTestHost.PumpUntil(() => vm.IsIdle, timeoutSeconds: 60);
            Console.WriteLine($"Clear {fileCount} files took {clock.ElapsedMilliseconds} ms.");
            Assert.IsEmpty(vm.Rows);
            Assert.AreEqual(0, vm.RowsView.Count);
            Assert.IsNull(vm.LastRunSummary);
            first.Complete(FileAnalysisResult.Failure(first.FullPath, AnalysisError.ReadFailure, "detached"));
            Assert.AreEqual(0, vm.DiagnosticRowCount);
        });

    private sealed class SyntheticFolder(string[] paths) : IFolderScanner
    {
        public FolderScanResult Scan(string folderPath, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new(paths, [], 0);
        }
    }

    private sealed class LargeSessionAnalysis(Dispatcher dispatcher, int pauseAt, JobGate gate) : IFileAnalysisService
    {
        private int _calls;
        internal bool ReadOnDispatcher { get; private set; }

        public Task<FileAnalysisResult> AnalyzeAsync(string path, AnalysisOptions options,
            IProgress<AnalysisProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadOnDispatcher |= dispatcher.CheckAccess();
            if (++_calls == pauseAt && !ReadOnDispatcher) gate.Hold();
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new FileAnalysisResult(path, 1, null,
                ReadOnlyDictionary<ChecksumAlgorithm, string>.Empty, SignatureResult.NotChecked));
        }
    }
}
