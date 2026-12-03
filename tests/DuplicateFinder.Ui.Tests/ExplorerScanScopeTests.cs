using System.IO;
using System.Windows.Controls;
using DuplicateFinder.App;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;
using FileScope.Ui.Tests;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    public Task ReturningToSavedFoldersRetriesReadErrorsAndUsesTheLatestPriorities() => WpfTestHost.RunAsync((app, strings) =>
    {
        var original = new Preferences { Roots = [new SearchRoot(Path.Combine(_settingsFolder, "old"), 1)] };
        var archive = new SearchRoot(Path.Combine(_settingsFolder, "archive"), 5);
        var backup = new SearchRoot(Path.Combine(_settingsFolder, "backup"), 2);
        var fromExplorer = Path.Combine(_settingsFolder, "selected.bin");
        Store.Save(original);
        var scanner = new FinishingScanner();
        var model = new ResultsViewModel();
        var window = ShowResults(model, new ThemeService(app), original, scanner: scanner);
        var run = window.ScanExplorerSelectionAsync([fromExplorer]);
        scanner.Finished.SetResult(new([FileAt(fromExplorer, 0)], [new ScanIssue(fromExplorer, "test")]));
        WpfTestHost.PumpUntil(() => run.IsCompleted);
        run.GetAwaiter().GetResult();
        Assert.HasCount(1, model.Rows);
        Assert.IsTrue(window.IssuesCommand.CanExecute(null));

        scanner.NextRun();
        var shown = original with { Roots = [archive] };
        Store.SaveChanges(original, shown);
        var latest = shown with { Roots = [archive with { Priority = 9 }, backup] };
        var rootsFile = Path.Combine(_settingsFolder, "search-roots.json");
        InOptions(window, dialog =>
        {
            var footer = new OptionsFooterChecks(dialog);
            using (File.Open(rootsFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                dialog.UseSavedFoldersCommand.Execute(null);
                WpfTestHost.PumpUntil(() => dialog.SaveCommand.CanExecute(null));
                Assert.StartsWith(strings["SavedFoldersReadError"], footer.Error.Text);
                Assert.IsTrue(dialog.UseSavedFoldersCommand.CanExecute(null));
            }
            dialog.UseSavedFoldersCommand.Execute(null);
            WpfTestHost.PumpUntil(() => dialog.SaveCommand.CanExecute(null));
            Assert.IsEmpty(footer.Error.Text);
            var roots = (DataGrid)dialog.FindName("RootsGrid");
            var entry = roots.Items.Cast<OptionsWindow.RootEditor>().Single();
            Assert.AreEqual((archive.Path, "5"), (entry.Path, entry.Priority));
            Store.SaveChanges(shown, latest);
            using (File.Open(rootsFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                footer.SaveAndWait();
                Assert.IsTrue(dialog.IsVisible);
                Assert.StartsWith(strings["SettingsSaveError"], footer.Error.Text);
            }
            footer.SaveAndWait();
        });

        Assert.IsFalse(scanner.Started.Task.IsCompleted, "Switching the scope waits for the next scan command.");
        Assert.IsEmpty(model.Rows);
        Assert.IsFalse(window.IssuesCommand.CanExecute(null));
        Assert.AreEqual(strings["Scan"], ((Button)window.FindName("ScanButton")).Content);
        CollectionAssert.AreEqual(latest.Roots, Store.Load().Roots);
        try
        {
            window.ScanCommand.Execute(null);
            WpfTestHost.PumpUntil(() => scanner.Started.Task.IsCompleted);
            CollectionAssert.AreEqual(latest.Roots, scanner.Roots.ToArray());
        }
        finally
        {
            scanner.Finished.TrySetResult(new([], []));
            WpfTestHost.PumpUntil(() => !model.IsBusy);
        }
    });

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task LeavingAnExplorerSelectionWithNoSavedFoldersDisablesScanning(bool factoryReset) => WpfTestHost.RunAsync((app, strings) =>
    {
        var preferences = new Preferences { Online = true };
        if (factoryReset) preferences = preferences with { Roots = [new SearchRoot(_settingsFolder, 4)] };
        Store.Save(preferences);
        var scanner = new FinishingScanner();
        var window = ShowResults(new ResultsViewModel(), new ThemeService(app), preferences, scanner: scanner);
        var run = window.ScanExplorerSelectionAsync([Path.Combine(_settingsFolder, "selected.bin")]);
        scanner.Finished.SetResult(new([], []));
        WpfTestHost.PumpUntil(() => run.IsCompleted);
        run.GetAwaiter().GetResult();

        InOptions(window, dialog =>
        {
            if (factoryReset)
                new OptionsFooterChecks(dialog).RequestReset(confirm: true);
            else
            {
                dialog.UseSavedFoldersCommand.Execute(null);
                WpfTestHost.PumpUntil(() => dialog.SaveCommand.CanExecute(null));
                Assert.IsEmpty(((DataGrid)dialog.FindName("RootsGrid")).Items);
                dialog.SaveCommand.Execute(null);
            }
        });
        Assert.AreEqual(strings["Scan"], ((Button)window.FindName("ScanButton")).Content);
        Assert.IsFalse(window.ScanCommand.CanExecute(null));
        Assert.IsEmpty(Store.Load().Roots);
        Assert.AreEqual(!factoryReset, Store.Load().Online);
        InOptions(window, dialog =>
        {
            Assert.IsTrue(((DataGrid)dialog.FindName("RootsGrid")).IsVisible);
            Assert.IsFalse(dialog.UseSavedFoldersCommand.CanExecute(null));
            dialog.CloseCommand.Execute(null);
        });
    });
}
