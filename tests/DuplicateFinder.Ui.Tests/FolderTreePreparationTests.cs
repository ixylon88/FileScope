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
    public Task LargePriorityTreeIncludesHiddenBranchesAndPreservesTheSession(int fileCount) =>
        WpfTestHost.RunAsync((app, strings) =>
        {
            var root = new SearchRoot(@"D:\Photos", 3);
            var priorities = new FolderPriorities([new(@"D:\Photos\Library", 9),
                new(@"D:\Photos\Library\01", 9), new(@"E:\Offline", 11)]);
            var groups = fileCount / 2 - 1;
            var files = new FoundFile[fileCount];
            for (var group = 1; group <= groups; group++)
            {
                var branch = $@"{group % 100:D2}\{group:D6}\image.jpg";
                files[2 * group - 2] = Photo(root, $@"Library\{branch}", group);
                files[2 * group - 1] = Photo(root, $@"Copies\{branch}", group);
            }
            files[^2] = Photo(root, @"Singles\a.jpg", 0);
            files[^1] = Photo(root, @"Singles\b.jpg", 0);

            var model = new ResultsViewModel();
            var load = model.ReplaceAsync(files, CancellationToken.None, priorities);
            WpfTestHost.PumpUntil(() => load.IsCompleted, timeoutSeconds: 60);
            load.GetAwaiter().GetResult();
            model.Filter("Library", ResultKind.Duplicates, SignatureFilter.All);
            WaitForFilter(model);
            var window = ShowResults(model, new ThemeService(app), new Preferences { Roots = [root] });
            var grid = (DataGrid)window.FindName("Files");
            var selected = model.Rows[0];
            selected.Group!.IsExpanded = true;
            grid.SelectedItem = selected;
            model.Rows[1].Marked = true;
            Assert.AreEqual(groups, model.VisibleCount);
            Assert.AreEqual(1, model.HiddenMarks);

            InspectLargePreview<FolderPriorityWindow>(window, window.PrioritiesCommand, $"Folders {fileCount}", dialog =>
            {
                var editor = dialog.Editor;
                var parent = editor.Roots.Single();
                Assert.AreEqual(2 * groups, parent.DuplicateCount);
                Assert.HasCount(2 * groups, editor.Copies);
                Assert.HasCount(2, parent.Children);
                Assert.AreEqual("Copies", parent.Children[0].Name);
                var library = parent.Children[1];
                Assert.AreEqual("Library", library.Name);
                Assert.AreEqual(groups, library.DuplicateCount);
                Assert.HasCount(100, library.Children);
                var explicitFolder = library.Children[1];
                Assert.AreEqual("01", explicitFolder.Name);
                Assert.IsTrue(explicitFolder.IsExplicit);
                Assert.AreEqual(explicitFolder.Source, explicitFolder.Children[0].Source);
                Assert.AreEqual(library.Source, library.Children[0].Children[0].Source);
                Assert.AreEqual(@"E:\Offline", editor.Inactive.Single());
                WpfTestHost.PumpUntil(() => dialog.ApplyCommand.CanExecute(null), timeoutSeconds: 60);
                Assert.Contains(strings.Format("Counts", groups, groups), dialog.Before.Text);
                Assert.AreEqual(dialog.Before.Text, dialog.After.Text);
                dialog.CloseCommand.Execute(null);
            });

            Assert.AreSame(priorities, model.Priorities);
            Assert.AreSame(selected, grid.SelectedItem);
            Assert.IsTrue(selected.Group!.IsExpanded);
            Assert.IsTrue(model.Rows[1].Marked);
            Assert.AreEqual(1, model.HiddenMarks);
            Assert.AreEqual(groups, model.VisibleCount);
        });

    [TestMethod]
    public Task FolderTreeUsesRemainingGroupsAfterRemovingACopy() => WpfTestHost.RunAsync((_, _) =>
    {
        var root = new SearchRoot(@"D:\Photos", 5);
        var model = new ResultsViewModel();
        model.Replace([Photo(root, @"Last\a"), Photo(root, @"Removed\b"),
            Photo(root, @"Keep\c", 2), Photo(root, @"Keep\d", 2)]);
        model.RemoveFromSession([model.Rows[1]]);
        Assert.AreEqual(0, model.Rows[0].CurrentGroup);
        var editor = PrepareEditor(model);
        var parent = editor.Roots.Single();
        Assert.AreEqual(2, parent.DuplicateCount);
        Assert.AreEqual("Keep", parent.Children.Single().Name);
        Assert.IsTrue(editor.Copies.All(file => file.Group == 2));
        Assert.HasCount(2, editor.Copies);
        editor.DuplicatesOnly = false;
        Assert.HasCount(2, parent.Children);
        Assert.AreEqual(0, parent.Children.Single(node => node.Name == "Last").DuplicateCount);
    });

    [TestMethod]
    public Task ReplacedSessionCannotSaveOrApplyAnOpenPriorityDraft() => WpfTestHost.RunAsync((app, _) =>
    {
        var root = new SearchRoot(@"D:\Photos", 3);
        var model = new ResultsViewModel();
        model.Replace([Photo(root, @"Keep\a"), Photo(root, @"Other\b")]);
        var window = ShowResults(model, new ThemeService(app), new Preferences { Roots = [root] });
        var inspected = false;
        WpfTestHost.InspectOwnedDialogs(window, child =>
        {
            var dialog = Assert.IsInstanceOfType<FolderPriorityWindow>(child);
            dialog.Editor.Selected = dialog.Editor.Roots.Single().Children[0];
            dialog.Editor.PriorityText = "9";
            dialog.Remember.IsChecked = true;
            WpfTestHost.PumpUntil(() => dialog.ApplyCommand.CanExecute(null));
            model.Replace([Photo(root, @"New\c"), Photo(root, @"New\d")]);
            WpfTestHost.DrainLayout();
            Assert.IsFalse(dialog.ApplyButton.IsEnabled);
            Assert.IsFalse(dialog.ApplyCommand.CanExecute(null));
            dialog.ApplyCommand.Execute(null);
            inspected = true;
        }, () =>
        {
            window.PrioritiesCommand.Execute(null);
            WpfTestHost.PumpUntil(() => window.PrioritiesCommand.CanExecute(null));
        });
        Assert.IsTrue(inspected);
        Assert.IsEmpty(model.Priorities.Overrides);
        Assert.IsFalse(Store.FolderProfiles.ReadAutomatic().Remember);
    });

    [TestMethod]
    public Task FolderTreeBuildCanBeCancelledOnTheDispatcherWhileTheWorkerReadsFiles() =>
        WpfTestHost.RunAsync((_, _) =>
        {
            var root = new SearchRoot(@"D:\Photos", 5);
            var dispatcher = Dispatcher.CurrentDispatcher;
            using var gate = new JobGate();
            using var stop = new CancellationTokenSource();
            IEnumerable<(FoundFile File, bool IsDuplicate)> Files()
            {
                yield return (Photo(root, @"One\a"), true);
                if (!dispatcher.CheckAccess()) gate.Hold();
                yield return (Photo(root, @"Two\b"), true);
            }

            var build = FolderPriorityEditor.PrepareAsync(Files(), FolderPriorities.Default, stop.Token);
            try
            {
                WpfTestHost.PumpUntil(() => gate.Entered || build.IsCompleted);
                Assert.IsTrue(gate.Entered, "The tree must be built off the dispatcher.");
                WpfTestHost.CheckAtInputPriority(stop.Cancel);
            }
            finally
            {
                gate.Release();
                WpfTestHost.PumpUntil(() => build.IsCompleted);
            }
            Assert.IsTrue(build.IsCanceled);
        });
}
