using System.Collections;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Controls;
using DuplicateFinder.App;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Files;
using DuplicateFinder.Core.Models;
using DuplicateFinder.Core.Services;
using DuplicateFinder.Tests;
using FileScope.Core.Checksums;
using FileScope.Core.Files;
using FileScope.Ui.Tests;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    private enum Job { Search, Overview, Hash, Compare, Signature, Cleanup, Manual }

    [TestMethod]
    public Task CloseDuringDirectorySearch() => CloseDuringAsync(Job.Search);

    [TestMethod]
    public Task CloseDuringCandidateOverview() => CloseDuringAsync(Job.Overview);

    [TestMethod]
    public Task CloseDuringHashing() => CloseDuringAsync(Job.Hash);

    [TestMethod]
    public Task CloseDuringByteComparison() => CloseDuringAsync(Job.Compare);

    [TestMethod]
    public Task CloseDuringSignatureCheck() => CloseDuringAsync(Job.Signature);

    [TestMethod]
    public Task CloseDuringAutomaticCleanup() => CloseDuringAsync(Job.Cleanup);

    [TestMethod]
    public Task CloseDuringManualRecycle() => CloseDuringAsync(Job.Manual);

    [TestMethod]
    public Task EscapeDuringHashingKeepsTheWindowOpen() => CloseDuringAsync(Job.Hash, cancelOnly: true);

    [TestMethod]
    public Task EscapeDuringCleanupShowsTheReportAndKeepsTheWindowOpen() => CloseDuringAsync(Job.Cleanup, cancelOnly: true);

    [TestMethod]
    public Task EscapeDuringManualRecycleShowsTheReportAndKeepsTheWindowOpen() => CloseDuringAsync(Job.Manual, cancelOnly: true);

    private static Preferences JobSettings(JobFixture files, Job job) => new()
    {
        Language = "de", Catalogs = false, Embedded = job == Job.Signature, Online = job == Job.Signature,
        Roots = [new(files.Input, 1), .. files.Keepers.Select(path => new SearchRoot(path, 10))]
    };

    private Task CloseDuringAsync(Job job, bool cancelOnly = false) => JobFixture.RunAsync(true, files =>
        WpfTestHost.RunAsync((app, strings) =>
        {
            using var gate = new JobGate();
            var writes = job is Job.Cleanup or Job.Manual;
            var scanner = new ClosingScanner(job, gate);
            var model = new ResultsViewModel();
            var previous = FileAt(Path.Combine(files.Root, "previous"), 1);
            if (!writes) model.Replace([previous]);
            var window = ShowResults(model, new ThemeService(app), JobSettings(files, job),
                scanner: scanner, recycleBin: TestBin(files, gate.Hold, false));
            var closed = 0;
            var completed = 0;
            var busyAtClose = false;
            window.Closed += (_, _) => { closed++; busyAtClose |= model.IsBusy; };
            StartJob(window, job);
            WpfTestHost.PumpUntil(() => gate.Entered);
            Assert.IsTrue(model.IsBusy);
            model.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(model.IsBusy) && !model.IsBusy) completed++;
            };
            if (cancelOnly) JobFixture.PressEscape(window);
            else
            {
                window.Close();
                if (job != Job.Hash) window.Close();
            }
            WpfTestHost.DrainLayout();
            Assert.AreEqual(cancelOnly, SettingsWriteChecks.AcceptsInput(window));
            Assert.AreEqual(0, closed);
            Assert.IsTrue(window.IsVisible && model.IsBusy);
            Assert.IsFalse(window.ScanCommand.CanExecute(null));
            if (!writes) Assert.IsTrue(scanner.Token.IsCancellationRequested);

            var reports = 0;
            WpfTestHost.InspectOwnedDialogs(window, child =>
            {
                var report = Assert.IsInstanceOfType<ReportDialog>(child);
                var lines = ((ListBox)report.FindName("Lines")).Items.Cast<string>().ToArray();
                Assert.HasCount(3, lines);
                Assert.StartsWith($"{strings["Moved"]} · {files.Sources[0]}", lines[0]);
                Assert.StartsWith($"{strings["Moved"]} · {files.Sources[1]}", lines[1]);
                Assert.AreEqual(strings.Format("Unprocessed", 1), lines[2]);
                reports++;
                report.CloseCommand.Execute(null);
            }, () =>
            {
                gate.Release();
                WpfTestHost.PumpUntil(() => cancelOnly
                    ? window.ScanCommand.CanExecute(null) && FileOperationJournal.PendingFiles(_settingsFolder).Length == 0
                    : closed == 1);
            });

            Assert.IsTrue(gate.Returned);
            Assert.AreEqual(writes && cancelOnly ? 1 : 0, reports);
            Assert.AreEqual(1, completed);
            Assert.IsFalse(model.IsBusy);
            Assert.AreEqual(cancelOnly, window.IsVisible);
            Assert.StartsWith(ExpectedStatus(ScanStage.Cancelled, strings["Row_Cancelled"]), window.Status.Text);
            Assert.AreEqual(0d, window.Meter.Value);
            Assert.IsFalse(window.Meter.IsIndeterminate);
            Assert.AreEqual(cancelOnly ? 1 : 0, app.Windows.Count);
            if (writes)
            {
                Assert.HasCount(7, model.Rows);
                Assert.AreEqual(files.Sources[2], model.Rows.Single(row => row.File.Root.Priority == 1).File.Path);
            }
            else
            {
                Assert.IsTrue(scanner.ReportedLate);
                Assert.AreSame(previous, model.Rows.Single().File);
                Assert.IsFalse(window.CandidateOverviewCommand.CanExecute(null));
                if (job == Job.Signature) Assert.AreEqual(RevocationMode.Online, scanner.Inspected);
            }

            files.CheckFiles(writes ? 2 : 0);
            var pending = FileOperationJournal.PendingFiles(_settingsFolder);
            if (writes && !cancelOnly)
            {
                using var journal = FileOperationJournal.OpenPending(pending.Single());
                Assert.IsNotNull(journal);
                files.CheckJournal(journal, JournalState.Moved);
            }
            else Assert.IsEmpty(pending);

            if (cancelOnly)
            {
                window.ScanCommand.Execute(null);
                WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
                Assert.HasCount(writes ? 7 : 9, model.Rows);
                Assert.AreEqual(2, completed);
                window.Close();
                WpfTestHost.PumpUntil(() => !window.IsVisible);
            }
            Assert.IsFalse(busyAtClose);
            Assert.AreEqual(1, closed);
            Assert.AreEqual(0, app.Windows.Count);
        }));

    private static void StartJob(MainWindow window, Job job)
    {
        Assert.IsTrue(window.ScanCommand.CanExecute(null));
        window.ScanCommand.Execute(null);
        if (job is not (Job.Cleanup or Job.Manual)) return;
        WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
        var model = (ResultsViewModel)window.DataContext;
        Assert.HasCount(9, model.Rows);
        if (job == Job.Manual)
        {
            // Manual recycling follows the row order, which need not match directory enumeration order.
            model.Replace(model.Rows.Select(row => row.File).OrderBy(file => file.Path, StringComparer.Ordinal).ToArray());
            foreach (var row in model.Rows.Where(row => row.File.Root.Priority == 1)) row.Marked = true;
            Assert.AreEqual(3, model.MarkedCount);
        }

        var confirmed = false;
        WpfTestHost.InspectOwnedDialogs(window, child =>
        {
            if (job == Job.Manual) Assert.IsInstanceOfType<ReportDialog>(child).ConfirmCommand.Execute(null);
            else Assert.IsInstanceOfType<ScopeWindow>(child).ConfirmCommand.Execute(null);
            confirmed = true;
        }, () =>
        {
            (job == Job.Manual ? window.RecycleCommand : window.CleanCommand).Execute(null);
            WpfTestHost.PumpUntil(() => confirmed || !model.IsBusy);
        });
        Assert.IsTrue(confirmed);
        Assert.IsTrue(model.IsBusy);
    }

    private sealed class ClosingScanner(Job job, JobGate gate) : IDuplicateScanner
    {
        internal CancellationToken Token { get; private set; }
        internal bool ReportedLate { get; private set; }
        internal RevocationMode? Inspected { get; private set; }

        public async Task<ScanResult> ScanAsync(IReadOnlyList<SearchRoot> roots, SearchOptions options,
            IProgress<ScanProgress>? progress = null, CancellationToken token = default)
        {
            Token = token;
            var checksums = new StreamChecksumService(job == Job.Hash ? new JobChecksums(Pause) : new ChecksumStrategyFactory());
            var scanner = new DuplicateScanner(new WindowsFileFacts(), checksums, new JobSignatures(mode =>
            {
                Inspected = mode;
                if (job == Job.Signature) Pause();
            }));
            var observer = new Observer((IScanCandidateProgress)progress!, job, Pause);
            return await scanner.ScanAsync(roots, options, observer, token);

            void Pause()
            {
                gate.Hold();
                if (!token.IsCancellationRequested) return;
                progress!.Report(new(ScanStage.Hash, "late progress", 99, 100));
                ReportedLate = true;
            }
        }

        private sealed class Observer(IScanCandidateProgress target, Job job, Action pause) : IScanCandidateProgress
        {
            public void Report(ScanProgress value)
            {
                target.Report(value);
                if (job == Job.Search && value.Stage == ScanStage.Search && value.Completed > 0 ||
                    job == Job.Compare && value.Stage == ScanStage.Compare && value.FileFraction > 0)
                    pause();
            }

            public void CandidatesReady(IReadOnlyList<SizeCandidateGroup> groups)
            {
                if (job != Job.Overview) target.CandidatesReady(groups);
                else target.CandidatesReady(groups.Select(group => group with { Paths = new PausedPaths(group.Paths, pause) }).ToArray());
            }
        }

        // Enumeration happens on the candidate view's worker, independently of the scan.
        private sealed class PausedPaths(IReadOnlyList<string> paths, Action pause) : IReadOnlyList<string>
        {
            public int Count => paths.Count;
            public string this[int index] => paths[index];
            public IEnumerator<string> GetEnumerator()
            {
                pause();
                return paths.GetEnumerator();
            }
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }

    private static DirectoryRecycleBin TestBin(JobFixture files, Action pause, bool after) =>
        new(files.Target, (source, target) =>
        {
            var second = source == files.Sources[1];
            if (second && !after) pause();
            File.Move(source, target);
            if (second && after) pause();
        });

    [TestMethod]
    public Task KillHashJobThenRestartWithoutReport() => InterruptAsync(Job.Hash);

    [TestMethod]
    public Task KillBeforeSecondCleanupTransferThenRestart() => InterruptAsync(Job.Cleanup, false);

    [TestMethod]
    public Task KillAfterSecondCleanupTransferThenRestart() => InterruptAsync(Job.Cleanup, true);

    [TestMethod]
    public Task KillBeforeSecondManualTransferThenRestart() => InterruptAsync(Job.Manual, false);

    [TestMethod]
    public Task KillAfterSecondManualTransferThenRestart() => InterruptAsync(Job.Manual, true);

    private static Task InterruptAsync(Job job, bool? after = null, [CallerMemberName] string method = "") =>
        JobProcess.RunAsync(typeof(WindowTests), true, after,
            files => new SettingsStore(files.Settings).Save(JobSettings(files, job)),
            (files, pause) => new ApplicationUnderTest
            {
                Settings = new SettingsStore(files.Settings),
                JournalDirectory = files.Journals,
                Scanner = new DuplicateScanner(new WindowsFileFacts(),
                    new StreamChecksumService(job == Job.Hash ? new JobChecksums(pause) : new ChecksumStrategyFactory()),
                    new JobSignatures()),
                RecycleBin = TestBin(files, pause, after == true)
            },
            (window, _) => StartJob((MainWindow)window, job), method);
}
