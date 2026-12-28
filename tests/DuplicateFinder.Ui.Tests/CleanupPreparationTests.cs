using System.Windows.Threading;
using DuplicateFinder.App;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;
using FileScope.Core.Files;
using FileScope.Ui.Tests;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    public Task CleanupPlannerReadsTheSnapshotOffThreadAndHonorsCancellation() => WpfTestHost.RunAsync((_, _) =>
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        using var gate = new JobGate();
        using var stop = new CancellationTokenSource();

        IEnumerable<FoundFile> Copies()
        {
            yield return FileAt("original", 10);
            if (!dispatcher.CheckAccess()) gate.Hold();
            yield return FileAt("copy", 1);
        }

        var task = CleanupPreview.PrepareAsync(Copies(), null, FolderPriorities.Default,
            CleanupRule.AllStreams, 0, stop.Token);
        try
        {
            WpfTestHost.PumpUntil(() => gate.Entered || task.IsCompleted);
            Assert.IsTrue(gate.Entered, "Cleanup planning must enumerate the snapshot on a worker.");
            WpfTestHost.CheckAtInputPriority(stop.Cancel);
        }
        finally
        {
            gate.Release();
            WpfTestHost.PumpUntil(() => task.IsCompleted);
        }
        Assert.IsTrue(task.IsCanceled);
    });

    [TestMethod]
    [DataRow("cancel")]
    [DataRow("filter")]
    [DataRow("rule")]
    [DataRow("replace")]
    [DataRow("close")]
    public Task InterruptedCleanupDoesNotOpenAPreviewOrStartATransfer(string action) =>
        InterruptPreviewAsync(action, priorities: false);

    [TestMethod]
    [DataRow("cancel")]
    [DataRow("filter")]
    [DataRow("rule")]
    [DataRow("replace")]
    [DataRow("close")]
    public Task InterruptedPriorityTreeDoesNotOpenOrApply(string action) =>
        InterruptPreviewAsync(action, priorities: true);

    private Task InterruptPreviewAsync(string action, bool priorities) => WpfTestHost.RunAsync((app, _) =>
    {
        var model = new ResultsViewModel();
        model.Replace(Enumerable.Range(0, 10_000).Select(i =>
            FileAt((i % 2 == 0 ? "west-" : "east-") + i, i < 2 ? 10 : 1)));
        var bin = new RecordingRecycleBin();
        var window = ShowResults(model, new ThemeService(app),
            new Preferences { CleanupRule = CleanupRule.AllStreams }, recycleBin: bin);
        model.Filter("west", ResultKind.AllFiles, SignatureFilter.All);
        WaitForFilter(model);
        Assert.AreEqual(5_000, model.VisibleCount);

        var command = priorities ? window.PrioritiesCommand : window.CleanCommand;
        Assert.IsTrue(command.CanExecute(null));
        var dialogs = 0;
        WpfTestHost.InspectOwnedDialogs(window, _ => dialogs++, () =>
        {
            command.Execute(null);
            WpfTestHost.CheckAtInputPriority(() =>
            {
                Assert.IsTrue(model.IsBusy && window.CancelCommand.CanExecute(null));
                Assert.IsFalse(window.PrioritiesCommand.CanExecute(null));
                Assert.IsFalse(window.CleanCommand.CanExecute(null));
                switch (action)
                {
                    case "cancel": JobFixture.PressEscape(window); break;
                    case "filter": model.Filter("east", ResultKind.AllFiles, SignatureFilter.All); break;
                    case "rule": window.MainStreamOnly.IsChecked = true; break;
                    case "replace": model.Replace([FileAt("west-new", 3)]); break;
                    case "close": window.Close(); break;
                    default: Assert.Fail("Unexpected interruption."); break;
                }
            });
            WpfTestHost.PumpUntil(() => !model.IsBusy && !model.IsFiltering && (action != "close" || !window.IsVisible));
        });

        Assert.AreEqual(0, dialogs);
        Assert.IsEmpty(bin.Paths);
        Assert.IsEmpty(FileOperationJournal.PendingFiles(_settingsFolder));
        Assert.IsEmpty(model.Priorities.Overrides);
        Assert.IsFalse(Store.FolderProfiles.ReadAutomatic().Remember);
        if (action == "close") return;
        Assert.IsTrue(command.CanExecute(null));
        Assert.AreEqual(action == "replace" ? 1 : 5_000, model.VisibleCount);
        if (action == "filter") Assert.AreEqual("east", model.SearchText);
    });

    [TestMethod]
    public Task ConfirmationCannotRecycleAPlanInvalidatedInsideTheDialog() => WpfTestHost.RunAsync((app, _) =>
    {
        var model = new ResultsViewModel();
        model.Replace([FileAt("original", 10), FileAt("copy", 1)]);
        var bin = new RecordingRecycleBin();
        var window = ShowResults(model, new ThemeService(app), recycleBin: bin);
        var confirmed = false;
        WpfTestHost.InspectOwnedDialogs(window, child =>
        {
            var dialog = Assert.IsInstanceOfType<ScopeWindow>(child);
            Assert.IsTrue(dialog.ConfirmCommand.CanExecute(null));
            model.Filter("original", ResultKind.AllFiles, SignatureFilter.All);
            dialog.ConfirmCommand.Execute(null);
            confirmed = true;
        }, () =>
        {
            window.CleanCommand.Execute(null);
            WpfTestHost.PumpUntil(() => window.CleanCommand.CanExecute(null));
        });
        Assert.IsTrue(confirmed);
        Assert.IsEmpty(bin.Paths);
        Assert.IsEmpty(FileOperationJournal.PendingFiles(_settingsFolder));
        Assert.HasCount(2, model.Rows);
    });
}

// Keep the existing plan assertions on the same asynchronous path as the window.
internal static class CleanupPreviewChecks
{
    internal static CleanupPreview CreateCleanupPlans(this ResultsViewModel model, CleanupRule rule = CleanupRule.AllStreams)
    {
        var task = model.PrepareCleanupAsync(rule, CancellationToken.None);
        WpfTestHost.PumpUntil(() => task.IsCompleted, drainLayout: false);
        return task.GetAwaiter().GetResult();
    }
}
