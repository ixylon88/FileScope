using System.Collections;
using System.Windows.Controls;
using System.Windows.Data;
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
    [DataRow(true, DisplayName = "Candidates arrive before the scan finishes")]
    [DataRow(false, DisplayName = "Candidates arrive with the final result")]
    public Task LargeCandidateOverviewIsPreparedOnceWhileTheDispatcherRemainsResponsive(bool announced) =>
        WpfTestHost.RunAsync((app, strings) =>
        {
            var scanner = new FinishingScanner();
            var first = FileAt(@"C:\scan\first", 1);
            var last = FileAt(@"C:\scan\last", 1);
            var window = ShowResults(new(), new ThemeService(app),
                new Preferences { Roots = [first.Root], CloseCandidateOverviewAfterScan = false }, scanner: scanner);
            var names = Enumerable.Range(0, 12_000).Select(i => $@"C:\large\{i}.bin").ToArray();
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var paused = new PausedCandidatePaths(names, window.Dispatcher, entered, release);
            SizeCandidateGroup[] groups = [new(20, [@"C:\scan\middle", last.Path]), new(5, paused), new(10, [first.Path, @"C:\scan\other"])];
            var result = new ScanResult([first, last], []) { CandidateGroups = groups };

            window.ScanCommand.Execute(null);
            WpfTestHost.PumpUntil(() => scanner.Started.Task.IsCompleted);
            if (announced) ((IScanCandidateProgress)scanner.Progress!).CandidatesReady(groups);
            else scanner.Finished.SetResult(result);
            try
            {
                WpfTestHost.PumpUntil(() => entered.IsSet);
                Assert.IsFalse(paused.ReadOnDispatcher);
                window.CandidateOverviewCommand.Execute(null);
                var waiting = window.OwnedWindows.OfType<CandidateOverviewWindow>().Single();
                window.CandidateOverviewCommand.Execute(null);
                Assert.AreSame(waiting, window.OwnedWindows.OfType<CandidateOverviewWindow>().Single());
                Assert.AreEqual(strings["CandidateWaiting"], ((CandidateOverviewViewModel)waiting.DataContext).Summary);
                Assert.IsFalse(waiting.ExpandAll.IsEnabled);
                Assert.IsEmpty(waiting.Candidates.Items);
                scanner.Finished.TrySetResult(result);
                var status = (TextBlock)window.FindName("Status");
                WpfTestHost.PumpUntil(() => status.Text == ExpectedStatus(ScanStage.DisplayResults, strings["Stage_DisplayResults"]));
                Assert.IsTrue(window.CancelCommand.CanExecute(null));
            }
            finally
            {
                release.Set();
                scanner.Finished.TrySetResult(result);
                WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
            }

            var report = window.OwnedWindows.OfType<CandidateOverviewWindow>().Single();
            var overview = (CandidateOverviewViewModel)report.DataContext;
            Assert.AreEqual(1, paused.Enumerations);
            Assert.AreEqual(strings.Format("CandidateFinishedSummary", names.Length + 4, 3, 1), overview.Summary);
            var displayed = report.Candidates.Items.Groups.Cast<CollectionViewGroup>().ToArray();
            Assert.AreEqual(names.Length, displayed[0].ItemCount);
            Assert.AreEqual(first.Path, ((CandidateRow)displayed[1].Items[0]).Path);
            var lastRow = (CandidateRow)displayed[2].Items[^1];
            Assert.AreSame(lastRow, report.Candidates.Items[^1]);
            Assert.AreEqual(last.Path, lastRow.Path);
            Assert.AreEqual(1, lastRow.ConfirmedGroup);
            InvokeButton(report.ExpandAll);
            var column = report.Candidates.Columns[1];
            report.Candidates.SelectedItem = lastRow;
            report.Candidates.ScrollIntoView(lastRow, column);
            WpfTestHost.PumpUntil(() => column.GetCellContent(lastRow) is TextBlock { Text: "1" });
            InvokeButton(report.CollapseAll);
            Assert.IsTrue(displayed.All(group => !((FileGroupHeader)group.Name).IsExpanded));
        });

    [TestMethod]
    public Task CancellingDuringCandidatePreparationRestoresTheFinishedReportAndDiscardsLateCandidates() =>
        WpfTestHost.RunAsync((app, strings) =>
        {
            var scanner = new FinishingScanner();
            var first = FileAt(@"C:\scan\first", 1);
            var second = FileAt(@"C:\scan\second", 1);
            var model = new ResultsViewModel();
            var window = ShowResults(model, new ThemeService(app),
                new Preferences { Roots = [first.Root], CloseCandidateOverviewAfterScan = false }, scanner: scanner);
            var complete = new ScanResult([first, second], []) { CandidateGroups = [new(4, [first.Path, second.Path])] };
            window.ScanCommand.Execute(null);
            scanner.Finished.SetResult(complete);
            WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
            var report = window.OwnedWindows.OfType<CandidateOverviewWindow>().Single();
            var previousReport = report.DataContext;
            var previousRow = model.Rows[0];
            scanner.NextRun();
            window.ScanCommand.Execute(null);
            WpfTestHost.PumpUntil(() => scanner.Started.Task.IsCompleted);

            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var paused = new PausedCandidatePaths(["first", "second", "third", "fourth"], window.Dispatcher, entered, release);
            var active = (IScanCandidateProgress)scanner.Progress!;
            active.CandidatesReady([new(8, paused)]);
            try
            {
                WpfTestHost.PumpUntil(() => entered.IsSet);
                Assert.IsFalse(paused.ReadOnDispatcher);
                Assert.AreEqual(strings["CandidateWaiting"], ((CandidateOverviewViewModel)report.DataContext).Summary);
                window.CancelCommand.Execute(null);
            }
            finally
            {
                release.Set();
                scanner.Finished.TrySetResult(new([], []));
                WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
            }
            Assert.IsTrue(paused.ReadPaths < 4, "Cancel must stop iterating the partially read group.");
            Assert.AreSame(previousReport, report.DataContext);
            Assert.AreSame(previousRow, model.Rows[0]);
            Assert.AreEqual(first.Path, ((CandidateRow)report.Candidates.Items[0]).Path);

            scanner.NextRun();
            window.ScanCommand.Execute(null);
            WpfTestHost.PumpUntil(() => scanner.Started.Task.IsCompleted);
            active.CandidatesReady([new(9, ["late-a", "late-b"])]);
            scanner.Finished.SetResult(new([], []));
            WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
            Assert.IsEmpty(report.Candidates.Items);
            Assert.AreEqual(strings.Format("CandidateFinishedSummary", 0, 0, 0), ((CandidateOverviewViewModel)report.DataContext).Summary);
        });

    private sealed class PausedCandidatePaths(string[] paths, Dispatcher dispatcher, ManualResetEventSlim entered,
        ManualResetEventSlim release) : IReadOnlyList<string>
    {
        internal bool ReadOnDispatcher { get; private set; }
        internal int Enumerations { get; private set; }
        internal int ReadPaths { get; private set; }
        public int Count { get { ObserveThread(); return paths.Length; } }
        public string this[int index] { get { ObserveThread(); return paths[index]; } }

        public IEnumerator<string> GetEnumerator()
        {
            Enumerations++;
            for (var i = 0; i < paths.Length; i++)
            {
                ObserveThread();
                if (i == 1)
                {
                    entered.Set();
                    // A regression must fail the assertion without blocking the test's own dispatcher.
                    if (!ReadOnDispatcher && !release.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException();
                }
                ReadPaths++;
                yield return paths[i];
            }
        }

        private void ObserveThread()
        {
            if (dispatcher.CheckAccess()) ReadOnDispatcher = true;
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
