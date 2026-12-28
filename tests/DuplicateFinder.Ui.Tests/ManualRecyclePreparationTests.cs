using System.Windows.Controls;
using System.Windows.Threading;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using FileScope.Core.Files;
using FileScope.Ui.Tests;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    [DataRow(10_000)]
    [DataRow(100_000)]
    public Task ManualPreviewWorkerAcceptsCancellationMidway(int fileCount) => WpfTestHost.RunAsync((_, _) =>
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        using var gate = new JobGate();
        using var stop = new CancellationTokenSource();
        var files = ExpansionFiles(fileCount);

        IEnumerable<ManualRecyclePreview.Entry> Snapshot()
        {
            for (var i = 0; i < files.Length; i++)
            {
                if (i == fileCount / 2 && !dispatcher.CheckAccess()) gate.Hold();
                yield return new(files[i], files[i].Variant, true, false, false);
            }
        }

        var task = ManualRecyclePreview.PrepareAsync(Snapshot(), fileCount, stop.Token);
        try
        {
            WpfTestHost.PumpUntil(() => gate.Entered || task.IsCompleted);
            Assert.IsTrue(gate.Entered, "The worker must read the snapshot off the dispatcher.");
            WpfTestHost.CheckAtInputPriority(stop.Cancel);
        }
        finally
        {
            gate.Release();
            WpfTestHost.PumpUntil(() => task.IsCompleted);
        }
        Assert.IsTrue(gate.Returned && task.IsCanceled);
    });

    [TestMethod]
    public Task RemovingTheLastPendingRowDiscardsTheManualSnapshot() => WpfTestHost.RunAsync((_, _) =>
    {
        var model = new ResultsViewModel();
        // One full capture batch and exactly one remaining row. Change the
        // live list directly to exercise the model even with commands locked.
        model.Replace(Enumerable.Range(0, 2_049).Select(i => FileAt($"file-{i}.bin", 1)));
        model.Rows[0].Marked = true;
        var pending = model.PrepareManualAsync(CancellationToken.None);
        WpfTestHost.CheckAtInputPriority(() =>
        {
            Assert.IsFalse(pending.IsCompleted);
            model.RemoveFromSession([model.Rows[^1]]);
        });
        WpfTestHost.PumpUntil(() => pending.IsCompleted);
        Assert.IsNull(pending.GetAwaiter().GetResult());
        Assert.HasCount(2_048, model.Rows);
        Assert.AreEqual(1, model.MarkedCount);
    });

    [TestMethod]
    [DataRow(10_000, "cancel")]
    [DataRow(100_000, "cancel")]
    [DataRow(10_000, "close")]
    [DataRow(100_000, "close")]
    [DataRow(10_000, "replace")]
    [DataRow(100_000, "replace")]
    [DataRow(10_000, "swap")]
    [DataRow(100_000, "swap")]
    public Task InterruptedManualCaptureNeverOpensAConfirmation(int fileCount, string action) =>
        WpfTestHost.RunAsync((app, _) =>
        {
            var files = ExpansionFiles(fileCount);
            var model = LoadFilterTable(files);
            model.Rows[0].Marked = true;
            var bin = new RecordingRecycleBin();
            var scanner = new FinishingScanner();
            var window = ShowResults(model, new ThemeService(app),
                new Preferences { Roots = [files[0].Root] }, recycleBin: bin, scanner: scanner);
            var dialogs = 0;
            WpfTestHost.InspectOwnedDialogs(window, _ => dialogs++, () =>
            {
                window.RecycleCommand.Execute(null);
                WpfTestHost.CheckAtInputPriority(() =>
                {
                    Assert.IsTrue(model.IsBusy && window.CancelCommand.CanExecute(null));
                    Assert.IsFalse(model.CanMark || window.ScanCommand.CanExecute(null) || window.CleanCommand.CanExecute(null));
                    Assert.IsFalse(window.RecycleCommand.CanExecute(null) || window.ClearMarksCommand.CanExecute(null));
                    Assert.AreEqual(0, dialogs);
                    switch (action)
                    {
                        case "cancel": JobFixture.PressEscape(window); break;
                        case "close": window.Close(); break;
                        case "replace":
                            model.Replace([files[^1]]);
                            model.Rows[0].Marked = true;
                            break;
                        case "swap":
                            // Keep the count unchanged across a capture batch boundary.
                            model.Rows[0].Marked = false;
                            model.Rows[^1].Marked = true;
                            break;
                        default: Assert.Fail("Unexpected interruption."); break;
                    }
                });
                WpfTestHost.PumpUntil(() => !model.IsBusy && (action != "close" || !window.IsVisible), timeoutSeconds: 60);
            });

            Assert.AreEqual(0, dialogs);
            Assert.IsEmpty(bin.Paths);
            Assert.IsEmpty(FileOperationJournal.PendingFiles(_settingsFolder));
            Assert.IsFalse(scanner.Started.Task.IsCompleted);
            Assert.AreSame(action is "replace" or "swap" ? files[^1] : files[0], model.Manual().Single().File);
            Assert.AreEqual(action == "replace" ? 1 : fileCount, model.Rows.Count);
            if (action != "close") Assert.IsTrue(window.RecycleCommand.CanExecute(null));
        });

    [TestMethod]
    [DataRow("cancel")]
    [DataRow("swap")]
    [DataRow("evidence")]
    public Task StaleManualConfirmationCannotStartATransfer(string action) => WpfTestHost.RunAsync((app, _) =>
    {
        var first = FileAt("original.bin", 10);
        var other = FileAt("copy.bin", 1);
        var model = new ResultsViewModel();
        model.Replace([first, other]);
        model.Rows[0].Marked = true;
        var bin = new RecordingRecycleBin();
        var window = ShowResults(model, new ThemeService(app), recycleBin: bin);
        var dialogs = 0;
        WpfTestHost.InspectOwnedDialogs(window, child =>
        {
            var dialog = Assert.IsInstanceOfType<ReportDialog>(child);
            Assert.AreEqual(1, ++dialogs, "An invalidated confirmation must not produce a transfer report.");
            Assert.IsTrue(model.IsBusy && !model.CanMark);
            switch (action)
            {
                case "cancel": window.CancelCommand.Execute(null); break;
                case "swap":
                    model.Rows[0].Marked = false;
                    model.Rows[1].Marked = true;
                    break;
                case "evidence":
                    // The same path is checked, but the original warning no longer applies.
                    model.RemoveMoved([new(other, false, "Lost confirmation", Unconfirmed: true)]);
                    Assert.AreEqual(1, model.LastCopiesSelected());
                    break;
                default: Assert.Fail("Unexpected invalidation."); break;
            }
            dialog.ConfirmCommand.Execute(null);
        }, () =>
        {
            window.RecycleCommand.Execute(null);
            WpfTestHost.PumpUntil(() => window.RecycleCommand.CanExecute(null));
        });
        Assert.AreEqual(1, dialogs);
        Assert.IsEmpty(bin.Paths);
        Assert.IsEmpty(FileOperationJournal.PendingFiles(_settingsFolder));
        Assert.IsNull(model.Rows[0].RecycleFailure);
        Assert.AreSame(action == "swap" ? other : first, model.Manual().Single().File);
    });

    [TestMethod]
    [DataRow(10_000)]
    [DataRow(100_000)]
    public Task ManualCaptureKeepsItsMarksAcrossAViewChange(int fileCount) => WpfTestHost.RunAsync((app, _) =>
    {
        var files = ExpansionFiles(fileCount);
        var model = LoadFilterTable(files);
        model.Rows[0].Marked = model.Rows[^1].Marked = true;
        var bin = new RecordingRecycleBin();
        var window = ShowResults(model, new ThemeService(app), recycleBin: bin);
        var dialogs = 0;
        WpfTestHost.InspectOwnedDialogs(window, child =>
        {
            var dialog = Assert.IsInstanceOfType<ReportDialog>(child);
            dialogs++;
            var lines = ((ListBox)dialog.FindName("Lines")).Items.Cast<string>().ToArray();
            CollectionAssert.AreEqual(new[] { files[0].Path, files[^1].Path }, lines);
        }, () =>
        {
            window.RecycleCommand.Execute(null);
            WpfTestHost.CheckAtInputPriority(() =>
            {
                Assert.IsTrue(model.IsBusy);
                window.KindBox.SelectedValue = ResultKind.Singles;
            });
            WpfTestHost.PumpUntil(() => window.RecycleCommand.CanExecute(null) && !model.IsFiltering, timeoutSeconds: 60);
        });
        Assert.AreEqual(1, dialogs);
        Assert.AreEqual(2, model.VisibleCount);
        Assert.AreEqual(2, model.MarkedCount);
        Assert.AreEqual(1, model.HiddenMarks);
        Assert.IsEmpty(bin.Paths);
    });
}
