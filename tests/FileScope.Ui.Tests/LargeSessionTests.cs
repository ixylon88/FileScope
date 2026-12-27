using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Threading;
using FileScope.App;
using FileScope.App.ViewModels;
using FileScope.Core.Abstractions;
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
            return Task.FromResult(new FileAnalysisResult(path, 1, null,
                ReadOnlyDictionary<ChecksumAlgorithm, string>.Empty, SignatureResult.NotChecked));
        }
    }
}
