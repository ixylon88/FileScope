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
    private static FoundFile Photo(SearchRoot root, string relative, int group = 1) =>
        new(Path.Combine(root.Path, relative), root)
        {
            Group = group,
            Variant = group,
            Streams = group == 0 ? StreamComparison.Unmatched : StreamComparison.Identical,
            Stamp = new(new(1, Guid.NewGuid()), 100, DateTime.UnixEpoch, 1, 1)
        };

    [TestMethod]
    public Task FolderTreeCountsAllCopiesSkipsSinglesAndPreservesExplicitEqualValues() => WpfTestHost.RunAsync((_, _) =>
    {
        var root = new SearchRoot(@"C:\Pictures", 5);
        var model = new ResultsViewModel();
        model.Replace([Photo(root, @"Family\Trip\Rome\a"), Photo(root, @"Family\Other\b"), Photo(root, @"Single\c", 0)]);
        model.Filter("no matches", ResultKind.Singles, SignatureFilter.All);
        var editor = new FolderPriorityEditor(model);
        var parent = editor.Roots.Single();
        Assert.AreEqual(2, parent.DuplicateCount);
        var family = parent.Children.Single();
        var trip = family.Children.Single(folder => folder.Name == "Trip");
        var rome = trip.Children.Single();
        editor.Selected = trip;
        editor.PriorityText = "5";
        Assert.IsTrue(trip.IsExplicit);
        editor.Selected = family;
        editor.PriorityText = "12";
        Assert.AreEqual(12, family.Children.Single(node => node.Name == "Other").Source.Priority);
        Assert.AreEqual(5, rome.Source.Priority);
        Assert.AreEqual(trip.Path, rome.Source.Path);
        editor.Selected = trip;
        editor.PriorityText = "";
        Assert.AreEqual(family.Path, rome.Source.Path);
        editor.PriorityText = "0";
        Assert.AreEqual(0, rome.Source.Priority);
        editor.DuplicatesOnly = false;
        Assert.HasCount(2, parent.Children);
        Assert.AreEqual(0, parent.Children.Single(node => node.Name == "Single").DuplicateCount);
        Assert.IsEmpty(model.Priorities.Overrides);
    });

    [TestMethod]
    public Task ApplyingPrioritiesUpdatesFilteredGroupsWithoutLosingMarksOrRemovedRows() => WpfTestHost.RunAsync((_, _) =>
    {
        var root = new SearchRoot(@"D:\Pictures", 5);
        var preferred = Photo(root, @"Keep\2024\photo.jpg");
        var candidate = Photo(root, @"Other\photo.jpg");
        var model = new ResultsViewModel();
        model.Replace([preferred, candidate, Photo(root, @"Removed\another.jpg")]);
        var first = model.Rows[0];
        var oldDetails = first.Details;
        first.Marked = true;
        first.Group!.IsExpanded = true;
        model.RemoveFromSession([model.Rows[2]]);
        model.Filter("Other", ResultKind.MixedPriorities, SignatureFilter.All);
        Assert.AreEqual(0, model.VisibleCount);
        var draft = new FolderPriorities([new(@"D:\Pictures\Keep", 10)]);
        model.ApplyPriorities(draft);
        Assert.AreSame(candidate, model.View.Cast<ResultRow>().Single().File);
        var plan = model.CreateCleanupPlans().Filtered.Items.Single();
        Assert.AreSame(preferred, plan.Keeper);
        Assert.AreSame(candidate, plan.File);
        Assert.AreEqual(1, model.HiddenMarks);
        Assert.AreSame(preferred, model.Manual().Single().File);
        Assert.IsNull(model.Manual().Single().Keeper);
        Assert.AreNotEqual(oldDetails, first.Details);
        Assert.Contains(@"D:\Pictures\Keep (10)", first.Details);
        Assert.IsTrue(first.Group.IsExpanded);
        Assert.HasCount(1, model.ExcludedPaths);
        model.Filter("", ResultKind.MixedPriorities, SignatureFilter.All);
        Assert.AreSame(first, model.View.GetItemAt(0));
        model.ApplyPriorities(FolderPriorities.Default);
        Assert.AreEqual(0, model.VisibleCount);
        Assert.IsEmpty(model.CreateCleanupPlans().All.Items);
        model.ApplyPriorities(draft);
        model.RemoveFromSession([first]);
        Assert.AreEqual(0, model.Rows.Single().CurrentGroup);
        Assert.AreEqual(0, model.VisibleCount);
    });

    [TestMethod]
    public Task ChangingOnlyTheBasePriorityRetainsTheComparisonAndExplicitDescendants() => WpfTestHost.RunAsync((app, _) =>
    {
        var root = new SearchRoot(_settingsFolder, 5);
        Store.Save(new Preferences { Roots = [root] });
        var model = new ResultsViewModel();
        model.Replace([Photo(root, @"Family\a"), Photo(root, @"Family\Trip\2025\b")]);
        model.ApplyPriorities(new([new(Path.Combine(root.Path, @"Family\Trip"), 5)]));
        var row = model.Rows[0];
        var scanner = new FinishingScanner();
        var window = ShowResults(model, new ThemeService(app), Store.Load(), scanner: scanner);
        InOptions(window, dialog =>
        {
            var grid = (DataGrid)dialog.FindName("RootsGrid");
            grid.Items.OfType<OptionsWindow.RootEditor>().Single().Priority = "8";
            dialog.SaveCommand.Execute(null);
        });
        Assert.IsFalse(scanner.Started.Task.IsCompleted);
        Assert.AreSame(row, model.Rows[0]);
        Assert.AreEqual(8, row.PrioritySource.Priority);
        Assert.AreEqual(5, model.Rows[1].PrioritySource.Priority);
        Assert.AreSame(row.File, model.CreateCleanupPlans().All.Items.Single().Keeper);
        Assert.AreEqual(8, new FolderPriorityEditor(model).Roots.Single().Source.Priority);
    });

    [TestMethod]
    public Task PriorityDialogStagesEditsShowsTheCompletePlanAndAppliesOnlyOnConfirmation() =>
        WpfTestHost.RunWithBindingChecksAsync((app, strings) =>
        {
            strings.SetCulture("de");
            var root = new SearchRoot(_settingsFolder, 5);
            var model = new ResultsViewModel();
            var bin = new RecordingRecycleBin();
            model.Replace([Photo(root, @"Trip\a"), Photo(root, @"Copies\b")]);
            model.Filter("Trip", ResultKind.AllFiles, SignatureFilter.All);
            var window = ShowResults(model, new ThemeService(app), new Preferences { Roots = [root] }, recycleBin: bin);
            var open = (Button)window.FindName("PrioritiesButton");
            Assert.IsTrue(open.IsEnabled);
            CheckDraft(apply: false);
            CheckDraft(apply: true);

            void CheckDraft(bool apply)
            {
                WpfTestHost.InspectOwnedDialogs(window, child =>
                {
                    var dialog = Assert.IsInstanceOfType<FolderPriorityWindow>(child);
                    var tree = (TreeView)dialog.FindName("Folders");
                    dialog.UpdateLayout();
                    var parent = (TreeViewItem)tree.ItemContainerGenerator.ContainerFromIndex(0);
                    parent.IsExpanded = true;
                    WpfTestHost.DrainLayout();
                    var trip = dialog.Editor.Roots.Single().Children.Single(folder => folder.Name == "Trip");
                    var item = (TreeViewItem)parent.ItemContainerGenerator.ContainerFromItem(trip);
                    item.IsSelected = true;
                    WpfTestHost.DrainLayout();
                    var input = (TextBox)dialog.FindName("PriorityInput");
                    Assert.IsTrue(input.IsEnabled);
                    input.Text = "bad";
                    Assert.IsFalse(dialog.ApplyCommand.CanExecute(null));
                    input.Text = "6";
                    input.Text = "10";
                    WpfTestHost.PumpUntil(() => dialog.ApplyCommand.CanExecute(null));
                    Assert.Contains(strings.Format("Counts", 0, 0), ((TextBlock)dialog.FindName("Before")).Text);
                    var after = ((TextBlock)dialog.FindName("After")).Text;
                    Assert.Contains(strings.Format("Counts", 1, 1), after);
                    Assert.Contains(strings.Format("GroupExactBytes", 100), after);
                    Assert.IsEmpty(model.CreateCleanupPlans().All.Items);
                    ((CheckBox)dialog.FindName("Remember")).IsChecked = true;
                    if (apply)
                    {
                        dialog.ApplyCommand.Execute(null);
                        WpfTestHost.PumpUntil(() => !dialog.IsVisible);
                    }
                    else dialog.CloseCommand.Execute(null);
                }, () => window.PrioritiesCommand.Execute(null));
                Assert.AreEqual(apply, Store.FolderProfiles.ReadAutomatic().Remember);
                Assert.HasCount(apply ? 1 : 0, model.CreateCleanupPlans().All.Items);
                Assert.IsEmpty(model.CreateCleanupPlans().Filtered.Items);
                Assert.IsEmpty(bin.Paths);
            }
        });

    [TestMethod]
    public Task OnlySavedPrioritiesReturnOnTheNextScanAndMissingFoldersRemainAvailable() => WpfTestHost.RunAsync((app, _) =>
    {
        var root = new SearchRoot(@"D:\Photos", 1);
        var model = new ResultsViewModel();
        var scanner = new FinishingScanner();
        var changes = new FolderPriorities([new(@"D:\Photos\Trip", 6), new(@"E:\Camera", 20)]);
        var saved = Store.FolderProfiles.SaveAutomatic(FolderProfile.Empty, changes, true);
        var window = ShowResults(model, new ThemeService(app), new Preferences { Roots = [root] }, scanner: scanner);
        void Scan()
        {
            window.ScanCommand.Execute(null);
            WpfTestHost.PumpUntil(() => scanner.Started.Task.IsCompleted);
            Assert.IsFalse(window.PrioritiesCommand.CanExecute(null));
            scanner.Finished.SetResult(new([Photo(root, @"Trip\a"), Photo(root, @"Other\b")], []));
            WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
        }

        Scan();
        Assert.AreEqual(6, model.Rows[0].PrioritySource.Priority);
        var editor = new FolderPriorityEditor(model);
        Assert.AreEqual(@"E:\Camera", editor.Inactive.Single());
        editor.Selected = editor.Roots.Single().Children.Single(node => node.Name == "Trip");
        editor.PriorityText = "11";
        Assert.AreEqual(20, editor.Draft.Overrides[@"E:\Camera"].Priority);
        model.ApplyPriorities(editor.Draft);
        Store.FolderProfiles.SaveAutomatic(saved, editor.Draft, false);
        scanner.NextRun();
        Scan();
        Assert.AreEqual(1, model.Rows[0].PrioritySource.Priority);
        Assert.IsEmpty(model.Priorities.Overrides);
    });

    [TestMethod]
    public Task OneBranchEditReweightsTenThousandFilesWithoutEnumeratingFileLeaves() => WpfTestHost.RunAsync((_, _) =>
    {
        var root = new SearchRoot(@"D:\Photos", 0);
        var files = new List<FoundFile>();
        for (var group = 1; group <= 5_000; group++)
        {
            files.Add(Photo(root, $@"Family\{group % 100}\Trip\{group}.jpg", group));
            files.Add(Photo(root, $@"Copies\{group % 100}\{group}.jpg", group));
        }
        var model = new ResultsViewModel();
        model.Replace(files);
        var editor = new FolderPriorityEditor(model);
        Assert.AreEqual(10_000, editor.Roots.Single().DuplicateCount);
        var family = editor.Roots.Single().Children.Single(node => node.Name == "Family");
        Assert.HasCount(100, family.Children);
        Assert.IsEmpty(family.Children[0].Children.Single().Children);
        editor.Selected = family;
        editor.PriorityText = "10";
        model.ApplyPriorities(editor.Draft);
        var plan = model.CreateCleanupPlans().All;
        Assert.HasCount(5_000, plan.Items);
        Assert.AreEqual(5_000, plan.Groups);
        Assert.IsTrue(plan.Items.All(item => item.Keeper!.Path.StartsWith(@"D:\Photos\Family\", StringComparison.Ordinal)));
    });
}
