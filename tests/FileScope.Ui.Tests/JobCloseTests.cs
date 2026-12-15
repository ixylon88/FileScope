using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using FileScope.App;
using FileScope.App.Services;
using FileScope.App.ViewModels;
using FileScope.Core.Abstractions;
using FileScope.Core.Checksums;
using FileScope.Core.Files;
using FileScope.Core.Models;
using FileScope.Core.Services;

namespace FileScope.Ui.Tests;

public sealed partial class UiTests
{
    private enum Job { Folder, Intake, Hash, Signature, Online, Move }

    [TestMethod]
    public Task ClosingAfterCancellationWaitsForTheJobAndOneSettingsWrite() =>
        WpfTestHost.RunAsync((_, _) =>
        {
            var window = new Window { Width = 640, Height = 480, ShowInTaskbar = false };
            var placement = new WindowPlacement(window, null);
            var saved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var writes = 0;
            var closed = 0;
            window.Closed += (_, _) => closed++;
            using (var job = new WindowJob())
            {
                window.Closing += (_, args) => placement.SaveBeforeClosing(args, job, (_, _) =>
                {
                    writes++;
                    return saved.Task;
                });
                window.Show();
                job.Cancel();
                Assert.IsTrue(job.IsCancellationRequested);
                Assert.IsFalse(job.CloseRequested);

                window.Close();
                window.Close();
                WpfTestHost.DrainLayout();
                Assert.IsTrue(job.CloseRequested);
                Assert.AreEqual(0, writes);
                Assert.AreEqual(0, closed);
            }

            WpfTestHost.PumpUntil(() => writes == 1);
            window.Close();
            Assert.AreEqual(0, closed);
            saved.SetResult();
            WpfTestHost.PumpUntil(() => closed == 1);
            Assert.AreEqual(1, writes);
            Assert.AreEqual(1, closed);
        });

    [TestMethod]
    public Task CloseDuringRecursiveSearch() => CloseDuringAsync(Job.Folder);

    [TestMethod]
    public Task CloseDuringNameIntake() => CloseDuringAsync(Job.Intake);

    [TestMethod]
    public Task CloseDuringHashing() => CloseDuringAsync(Job.Hash);

    [TestMethod]
    public Task CloseDuringSignatureCheck() => CloseDuringAsync(Job.Signature);

    [TestMethod]
    public Task CloseDuringOnlineCheck() => CloseDuringAsync(Job.Online);

    [TestMethod]
    public Task CloseDuringStatusMove() => CloseDuringAsync(Job.Move);

    [TestMethod]
    public Task EscapeDuringHashingKeepsTheWindowOpen() => EscapeDuringAsync(Job.Hash);

    [TestMethod]
    public Task EscapeDuringStatusMoveShowsTheReportAndKeepsTheWindowOpen() => EscapeDuringAsync(Job.Move);

    private static Task EscapeDuringAsync(Job job) => JobFixture.RunAsync(false, files =>
        WpfTestHost.RunAsync((app, strings) =>
        {
            using var gate = new JobGate();
            var analysis = new ClosingAnalysis(job, gate);
            var model = CreateMainViewModel(analysis, new EmptyPicker(), strings, CreateOptions(strings),
                fileMover: StatusMover(files, gate.Hold, false), moveReports: new FileMoveReportService(),
                journalDirectory: files.Journals);
            var window = new MainWindow(model);
            app.MainWindow = window;
            window.Show();
            StartFiles(model, files, job == Job.Move);
            WpfTestHost.PumpUntil(() => gate.Entered);
            JobFixture.PressEscape(window);
            Assert.IsFalse(model.CancelCommand.CanExecute(null));
            if (job == Job.Hash) Assert.IsTrue(analysis.Token.IsCancellationRequested);
            var reports = 0;
            WpfTestHost.InspectOwnedDialogs(window, child =>
            {
                Assert.AreEqual(strings["MoveReportTitle"], Assert.IsInstanceOfType<ReportDialog>(child).Title);
                reports++;
            }, () =>
            {
                gate.Release();
                WpfTestHost.PumpUntil(() => model.IsIdle && FileOperationJournal.PendingFiles(files.Journals).Length == 0);
            });
            Assert.AreEqual(job == Job.Move ? 1 : 0, reports);
            files.CheckFiles(job == Job.Move ? 2 : 0);
            Assert.IsTrue(window.IsVisible && SettingsWriteChecks.AcceptsInput(window));
            Assert.IsTrue(model.ReanalyseCommand.CanExecute(null));
            window.Close();
            WpfTestHost.PumpUntil(() => !window.IsVisible);
        }));

    private static Task CloseDuringAsync(Job job) => JobFixture.RunAsync(false, files =>
        WpfTestHost.RunAsync((app, strings) =>
        {
            using var gate = new JobGate();
            var reports = new RecordingMoveReports();
            var store = new PreferencesStore(files.Settings);
            store.Save(new() { Language = "en", Analysis = new() { OnlineRevocation = job == Job.Online } });
            var options = new OptionsViewModel(strings, store, new RecordingThemeService());
            var search = new RecursiveSearch(files.Input, gate);
            var analysis = new ClosingAnalysis(job, gate);
            var model = CreateMainViewModel(analysis, new TestPicker { Folder = files.Root }, strings, options,
                scanner: search, fileMover: StatusMover(files, gate.Hold, false), moveReports: reports, journalDirectory: files.Journals);
            var window = new MainWindow(model);
            var closed = 0;
            var completed = 0;
            var busyAtClose = false;
            window.Closed += (_, _) => { closed++; busyAtClose |= model.IsBusy; };
            window.Show();
            WpfTestHost.DrainLayout();

            void RequestClose()
            {
                Assert.IsTrue(model.IsBusy);
                model.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(model.IsBusy) && !model.IsBusy) completed++;
                };
                window.Close();
                if (job != Job.Hash) window.Close();
                WpfTestHost.DrainLayout();
                Assert.IsTrue(window.IsVisible && model.IsBusy);
                Assert.IsFalse(SettingsWriteChecks.AcceptsInput(window));
                Assert.AreEqual(0, closed);
            }

            if (job == Job.Intake)
            {
                // The first chunk has reached the UI, but the caller has not resumed the rest of the intake.
                var interrupted = false;
                model.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName != nameof(model.HasRows) || interrupted || model.Rows.Count == 0) return;
                    interrupted = true;
                    RequestClose();
                };
                model.BrowseCommand.Execute(Enumerable.Range(0, 2048).Select(i => Path.Combine(files.Input, $"{i}.bin")).ToArray());
                WpfTestHost.PumpUntil(() => !model.IsBusy);
                Assert.IsTrue(interrupted);
                Assert.IsTrue(model.Rows.Count is > 0 and < 2048);
                Assert.AreEqual(0, analysis.Calls);
            }
            else
            {
                if (job == Job.Folder) model.AddFolderCommand.Execute(null);
                else StartFiles(model, files, job == Job.Move);
                WpfTestHost.PumpUntil(() => gate.Entered);
                RequestClose();
                var progress = model.Progress;
                if (job == Job.Folder) Assert.IsTrue(search.Token.IsCancellationRequested);
                if (job is Job.Hash or Job.Signature or Job.Online) Assert.IsTrue(analysis.Token.IsCancellationRequested);
                gate.Release();
                WpfTestHost.PumpUntil(() => !model.IsBusy);
                Assert.IsTrue(gate.Returned);
                Assert.AreEqual(progress, model.Progress);
                if (job == Job.Folder) Assert.IsEmpty(model.Rows);
                if (job is Job.Hash or Job.Signature or Job.Online)
                {
                    Assert.AreEqual(1, analysis.Calls);
                    Assert.IsTrue(analysis.ReportedLate);
                    Assert.IsFalse(model.Rows.Any(row => row.Result != null));
                    if (job != Job.Hash)
                        Assert.AreEqual(job == Job.Online ? RevocationMode.Online : RevocationMode.OfflineCache, analysis.Inspected);
                }
            }

            WpfTestHost.PumpUntil(() => closed == 1);
            Assert.IsFalse(busyAtClose);
            Assert.IsNull(window.DataContext);
            Assert.AreEqual(1, closed);
            Assert.AreEqual(1, completed);
            Assert.IsFalse(model.HasError, model.LastError);
            Assert.IsNull(reports.Results);
            Assert.AreEqual(0, app.Windows.Count);
            var pending = FileOperationJournal.PendingFiles(files.Journals);
            if (job == Job.Move)
            {
                using var journal = FileOperationJournal.OpenPending(pending.Single());
                Assert.IsNotNull(journal);
                files.CheckJournal(journal, JournalState.Moved);
            }
            else Assert.IsEmpty(pending);
            files.CheckFiles(job == Job.Move ? 2 : 0);
        }));

    private sealed class RecursiveSearch(string nested, JobGate gate) : IFolderScanner
    {
        internal CancellationToken Token { get; private set; }

        public FolderScanResult Scan(string folderPath, CancellationToken cancellationToken = default)
        {
            Token = cancellationToken;
            return new FolderScanner().Scan(folderPath, null, path =>
            {
                if (path == nested) gate.Hold();
            }, cancellationToken);
        }
    }

    private sealed class ClosingAnalysis(Job job, JobGate gate) : IFileAnalysisService
    {
        internal int Calls { get; private set; }
        internal bool ReportedLate { get; private set; }
        internal CancellationToken Token { get; private set; }
        internal RevocationMode? Inspected { get; private set; }

        public async Task<FileAnalysisResult> AnalyzeAsync(string path, AnalysisOptions options,
            IProgress<AnalysisProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            Token = cancellationToken;
            var checksums = new StreamChecksumService(job == Job.Hash ? new JobChecksums(gate.Hold) : new ChecksumStrategyFactory());
            var service = new FileAnalysisService(checksums, new JobSignatures(mode =>
            {
                Inspected = mode;
                if (job is Job.Signature or Job.Online) gate.Hold();
            }));
            try { return await service.AnalyzeAsync(path, options, progress, cancellationToken); }
            finally
            {
                if (cancellationToken.IsCancellationRequested && progress != null)
                {
                    progress.Report(new(AnalysisStage.Reading, 99, 100));
                    ReportedLate = true;
                }
            }
        }
    }

    private static void StartFiles(MainViewModel model, JobFixture files, bool move)
    {
        model.BrowseCommand.Execute(files.Sources);
        if (!move) return;
        WpfTestHost.PumpUntil(() => model.BrowseCommand.CanExecute(null));
        model.SetSelectedRows(model.Rows);
        Assert.IsTrue(model.MoveSelectedCommand.CanExecute(null), model.LastError);
        model.MoveSelectedCommand.Execute(null);
    }

    private static FileMoveService StatusMover(JobFixture files, Action pause, bool after) => new()
    {
        Rename = (handle, target) =>
        {
            var second = target == files.Destination(files.Sources[1]);
            if (second && !after) pause();
            WindowsFileRename.Move(handle, target);
            if (second && after) pause();
        }
    };

    [TestMethod]
    public Task KillHashJobThenRestartWithoutReport() => InterruptAsync(null);

    [TestMethod]
    public Task KillBeforeSecondStatusMoveThenRestart() => InterruptAsync(false);

    [TestMethod]
    public Task KillAfterSecondStatusMoveThenRestart() => InterruptAsync(true);

    private static Task InterruptAsync(bool? after, [CallerMemberName] string method = "") =>
        JobProcess.RunAsync(typeof(UiTests), false, after,
            files => new PreferencesStore(files.Settings).Save(new() { Language = "de", Analysis = new() }),
            (files, pause) => new ApplicationUnderTest
            {
                Settings = new PreferencesStore(files.Settings),
                JournalDirectory = files.Journals,
                Analysis = new FileAnalysisService(new StreamChecksumService(after.HasValue
                    ? new ChecksumStrategyFactory() : new JobChecksums(pause)), new JobSignatures()),
                FileMover = StatusMover(files, pause, after == true)
            },
            (window, files) => StartFiles((MainViewModel)window.DataContext, files, after.HasValue), method);
}
