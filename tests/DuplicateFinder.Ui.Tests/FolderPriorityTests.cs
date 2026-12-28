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
    private static FolderPriorityEditor PrepareEditor(ResultsViewModel model)
    {
        var task = model.PreparePriorityEditorAsync(CancellationToken.None);
        WpfTestHost.PumpUntil(() => task.IsCompleted, drainLayout: false);
        return task.GetAwaiter().GetResult();
    }

    private static void ApplyPriorities(ResultsViewModel model, FolderPriorities priorities)
    {
        var prepare = model.PreparePrioritiesAsync(priorities, CancellationToken.None);
        WpfTestHost.PumpUntil(() => prepare.IsCompleted, drainLayout: false);
        var change = prepare.GetAwaiter().GetResult();
        Assert.IsNotNull(change);
        var publish = model.PublishPrioritiesAsync(change);
        WpfTestHost.PumpUntil(() => publish.IsCompleted, drainLayout: false);
        publish.GetAwaiter().GetResult();
    }

    private static FoundFile Photo(SearchRoot root, string relative, int group = 1) =>
        new(Path.Combine(root.Path, relative), root)
        {
            Group = group,
            Variant = group,
            Streams = group == 0 ? StreamComparison.Unmatched : StreamComparison.Identical,
            Stamp = new(new(1, Guid.NewGuid()), 100, DateTime.UnixEpoch, 1, 1)
        };

    [TestMethod]
    [DataRow(AppTheme.Light)]
    [DataRow(AppTheme.Dark)]
    public Task ExpandingAndCollapsingTheFolderTreeSwitchesTheDisplayedFolderIcon(AppTheme theme) =>
        WpfTestHost.RunWithBindingChecksAsync((app, _) =>
        {
            new ThemeService(app).Apply(theme);
            var root = new SearchRoot(@"D:\Pictures", 5);
            var model = new ResultsViewModel();
            model.Replace([Photo(root, @"Family\Trip\a"), Photo(root, @"Family\Trip\b")]);
            var dialog = new FolderPriorityWindow(model, PrepareEditor(model), CleanupRule.AllStreams, Store.FolderProfiles,
                FolderProfile.Empty, null, new FileShellService());
            dialog.Show();
            WpfTestHost.DrainLayout();
            var tree = (TreeView)dialog.FindName("Folders");
            var parent = (TreeViewItem)tree.ItemContainerGenerator.ContainerFromIndex(0);
            var family = dialog.Editor.Roots.Single().Children.Single();
            var branch = (TreeViewItem)parent.ItemContainerGenerator.ContainerFromItem(family);

            // Check the actual template, not just the expansion flag. Segoe MDL2 Assets
            // assigns unrelated glyphs to neighboring code points (E8B8 is Webcam).
            CheckIcon(false, "\uF12B"); // FolderHorizontal
            branch.SetCurrentValue(TreeViewItem.IsExpandedProperty, true);
            CheckIcon(true, "\uED25"); // OpenFolderHorizontal
            branch.SetCurrentValue(TreeViewItem.IsExpandedProperty, false);
            CheckIcon(false, "\uF12B");
            Assert.IsEmpty(dialog.Editor.Draft.Overrides);

            void CheckIcon(bool expanded, string glyph)
            {
                WpfTestHost.DrainLayout();
                Assert.AreEqual(expanded, family.IsExpanded);
                Assert.IsTrue(VisualTreeQueries.VisualChildren<TextBlock>(branch).Any(label =>
                    ReferenceEquals(label.DataContext, family) && label.FontFamily.Source == "Segoe MDL2 Assets" && label.Text == glyph));
            }
        });

    [TestMethod]
    public Task PriorityLabelsFollowEditsBeforeAndAfterExpandingABranch() =>
        WpfTestHost.RunWithBindingChecksAsync((_, _) =>
        {
            var root = new SearchRoot(@"D:\Pictures", 5);
            var model = new ResultsViewModel();
            model.Replace([Photo(root, @"Family\Trip\a"), Photo(root, @"Family\Fixed\b")]);
            var editor = PrepareEditor(model);
            var family = editor.Roots.Single().Children.Single();
            var trip = family.Children.Single(child => child.Name == "Trip");
            var fixedFolder = family.Children.Single(child => child.Name == "Fixed");
            editor.Selected = fixedFolder;
            editor.PriorityText = "5";
            editor.Selected = family;
            var dialog = new FolderPriorityWindow(model, editor, CleanupRule.AllStreams, Store.FolderProfiles,
                FolderProfile.Empty, null, new FileShellService());
            dialog.Show();
            WpfTestHost.PumpUntil(() => dialog.ApplyCommand.CanExecute(null));

            dialog.PriorityInput.Text = "9";
            Assert.IsFalse(family.IsExpanded);
            family.IsExpanded = true;
            DrainLayout();
            Assert.AreEqual("9", Label(trip).Text);
            Assert.AreEqual("5", Label(fixedFolder).Text);
            Assert.AreEqual(System.Windows.FontWeights.Bold, Label(family).FontWeight);

            dialog.PriorityInput.Text = "12";
            DrainLayout();
            Assert.AreEqual("12", Label(trip).Text);
            Assert.AreEqual("5", Label(fixedFolder).Text);
            dialog.InheritCommand.Execute(null);
            DrainLayout();
            Assert.AreEqual("5", Label(trip).Text);
            Assert.AreNotEqual(System.Windows.FontWeights.Bold, Label(family).FontWeight);
            Assert.AreEqual(System.Windows.FontWeights.Bold, Label(fixedFolder).FontWeight);

            TextBlock Label(FolderNode node) => VisualTreeQueries.VisualChildren<TextBlock>(dialog.Folders)
                .Single(text => ReferenceEquals(text.DataContext, node) &&
                    text.GetBindingExpression(TextBlock.TextProperty)?.ParentBinding.Path?.Path == "Source.Priority");
        });

    [TestMethod]
    public Task RestoringInheritanceSupersedesAnUnfinishedPreviewAndClearsInvalidInput() =>
        WpfTestHost.RunAsync((_, strings) =>
        {
            var root = new SearchRoot(@"D:\Pictures", 5);
            var model = new ResultsViewModel();
            model.Replace([Photo(root, @"Keep\a"), Photo(root, "b"), Photo(root, "c")]);
            var dialog = new FolderPriorityWindow(model, PrepareEditor(model), CleanupRule.AllStreams, Store.FolderProfiles,
                FolderProfile.Empty, null, new FileShellService());
            dialog.Show();
            var editor = dialog.Editor;
            editor.Selected = editor.Roots.Single().Children.Single();
            var after = (TextBlock)dialog.FindName("After");
            editor.PriorityText = "9";
            WpfTestHost.PumpUntil(() => dialog.ApplyCommand.CanExecute(null));
            Assert.Contains(strings.Format("Counts", 2, 1), after.Text);

            editor.PriorityText = "2147483648";
            Assert.IsFalse(dialog.ApplyCommand.CanExecute(null));
            Assert.IsFalse(dialog.ExportCommand.CanExecute(null));
            Assert.AreEqual(9, editor.Draft.Overrides.Values.Single().Priority);
            dialog.InheritCommand.Execute(null);
            Assert.IsTrue(editor.Valid);
            Assert.IsEmpty(editor.PriorityText);

            // Two candidates, then one, then none, all in the same dispatcher turn.
            editor.PriorityText = "12";
            editor.PriorityText = "-2";
            dialog.InheritCommand.Execute(null);
            Assert.IsFalse(dialog.ApplyCommand.CanExecute(null));
            WpfTestHost.PumpUntil(() => dialog.ApplyCommand.CanExecute(null));
            Assert.Contains(strings.Format("Counts", 0, 0), after.Text);
            Assert.AreEqual(((TextBlock)dialog.FindName("Before")).Text, after.Text);
            Assert.IsEmpty(editor.Draft.Overrides);
        });

    [TestMethod]
    public Task FolderTreeCountsAllCopiesSkipsSinglesAndPreservesExplicitEqualValues() => WpfTestHost.RunAsync((_, _) =>
    {
        var root = new SearchRoot(@"C:\Pictures", 5);
        var model = new ResultsViewModel();
        model.Replace([Photo(root, @"Family\Trip\Rome\a"), Photo(root, @"Family\Other\b"), Photo(root, @"Single\c", 0)]);
        model.Filter("no matches", ResultKind.Singles, SignatureFilter.All);
        var editor = PrepareEditor(model);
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
        ApplyPriorities(model, draft);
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
        ApplyPriorities(model, FolderPriorities.Default);
        Assert.AreEqual(0, model.VisibleCount);
        Assert.IsEmpty(model.CreateCleanupPlans().All.Items);
        ApplyPriorities(model, draft);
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
        ApplyPriorities(model, new([new(Path.Combine(root.Path, @"Family\Trip"), 5)]));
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
        Assert.AreEqual(8, PrepareEditor(model).Roots.Single().Source.Priority);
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
                }, () =>
                {
                    window.PrioritiesCommand.Execute(null);
                    WpfTestHost.PumpUntil(() => window.PrioritiesCommand.CanExecute(null));
                });
                Assert.AreEqual(apply, Store.FolderProfiles.ReadAutomatic().Remember);
                Assert.HasCount(apply ? 1 : 0, model.CreateCleanupPlans().All.Items);
                Assert.IsEmpty(model.CreateCleanupPlans().Filtered.Items);
                Assert.IsEmpty(bin.Paths);
            }
        });

    [TestMethod]
    public Task LoadingAProfileReplacesTheDraftAndReactivatesOnlyMatchingPaths() => WpfTestHost.RunAsync((_, _) =>
    {
        var pictures = new SearchRoot(@"D:\Fotos", 5);
        var external = new SearchRoot(@"E:\Fotos", 1);
        var network = new SearchRoot(@"\\server\photos", 2);
        var trip = new SearchRoot(@"E:\Fotos\Urlaub\Zürich", 15);
        var backup = new SearchRoot(@"\\server\photos\Urlaub", -2);
        var path = Path.Combine(_settingsFolder, "Urlaub.json");
        var profiles = Store.FolderProfiles;
        profiles.Export(path, new([trip, backup]));

        var model = new ResultsViewModel();
        model.Replace([Photo(pictures, @"Urlaub\Zürich\a"), Photo(network, @"Urlaub\b")]);
        var editor = PrepareEditor(model);
        var localTrip = editor.Roots.Single(node => node.Path == pictures.Path).Children.Single();
        editor.Selected = localTrip;
        editor.PriorityText = "99";
        editor.Load(editor.PrepareProfile(FolderProfileStore.Read(path).Folders));
        Assert.IsEmpty(editor.PriorityText);
        Assert.AreEqual(trip.Path, editor.Inactive.Single());
        Assert.AreEqual(pictures, localTrip.Source);
        Assert.AreEqual(backup, editor.Draft.Resolve(model.Rows[1].File));
        profiles.SaveAutomatic(FolderProfile.Empty, editor.Draft, true);

        // Simulate reconnecting the drive. The matching branch on D: must still inherit.
        var original = Photo(external, @"Urlaub\Zürich\2025\a");
        model.Replace([Photo(pictures, @"Urlaub\Zürich\a"), original, Photo(network, @"Urlaub\b")]);
        ApplyPriorities(model, profiles.ReadAutomatic().ForScan());
        Assert.IsEmpty(PrepareEditor(model).Inactive);
        Assert.AreEqual(pictures, model.Rows[0].PrioritySource);
        Assert.AreEqual(trip, model.Rows[1].PrioritySource);
        Assert.AreEqual(backup, model.Rows[2].PrioritySource);
        var plan = model.CreateCleanupPlans().All;
        Assert.HasCount(2, plan.Items);
        Assert.IsTrue(plan.Items.All(item => item.Keeper == original));
    });

    [TestMethod]
    public Task ExplorerSelectionIgnoresSavedPrioritiesEvenForTheSamePaths() => WpfTestHost.RunAsync((app, _) =>
    {
        var root = SearchRoot.FromExplorer(@"D:\Photos");
        var weights = new FolderPriorities([new(@"D:\Photos\Trip", 10)]);
        Store.FolderProfiles.SaveAutomatic(FolderProfile.Empty, weights, true);
        var model = new ResultsViewModel();
        var scanner = new FinishingScanner();
        var window = ShowResults(model, new ThemeService(app), scanner: scanner);
        var scan = window.ScanExplorerSelectionAsync([root.Path]);
        scanner.Finished.SetResult(new([Photo(root, @"Trip\a"), Photo(root, @"Other\b")], []));
        WpfTestHost.PumpUntil(() => scan.IsCompleted);
        scan.GetAwaiter().GetResult();

        var button = (Button)window.FindName("PrioritiesButton");
        Assert.IsTrue(button.IsVisible);
        Assert.IsFalse(button.IsEnabled);
        Assert.HasCount(2, model.Rows);
        Assert.IsTrue(model.Rows.All(row => row.PrioritySource.Priority == 0));
        Assert.IsEmpty(model.CreateCleanupPlans().All.Items);
        Assert.AreEqual(10, Store.FolderProfiles.ReadAutomatic().Folders.Single().Priority);
    });

    [TestMethod]
    public Task CancellingARescanKeepsSessionWeightsUntilAReplacementSucceeds() => WpfTestHost.RunAsync((app, _) =>
    {
        var root = new SearchRoot(@"D:\Photos", 1);
        var preferred = Photo(root, @"Keep\a");
        var model = new ResultsViewModel();
        model.Replace([preferred, Photo(root, @"Other\b")]);
        ApplyPriorities(model, new([new(@"D:\Photos\Keep", 8)]));
        model.Rows[0].Marked = true;
        var scanner = new FinishingScanner();
        var window = ShowResults(model, new ThemeService(app), new Preferences { Roots = [root] }, scanner: scanner);
        window.ScanCommand.Execute(null);
        WpfTestHost.PumpUntil(() => scanner.Started.Task.IsCompleted);
        scanner.Finished.SetResult(new([Photo(root, @"Keep\a"), Photo(root, @"Other\b")], []));
        window.CancelCommand.Execute(null);
        WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));

        Assert.AreSame(preferred, model.CreateCleanupPlans().All.Items.Single().Keeper);
        Assert.AreEqual(8, model.Rows[0].PrioritySource.Priority);
        Assert.IsTrue(model.Rows[0].Marked);
        window.ScanCommand.Execute(null);
        WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
        Assert.IsEmpty(model.Priorities.Overrides);
        Assert.IsEmpty(model.CreateCleanupPlans().All.Items);
        Assert.AreEqual(0, model.MarkedCount);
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
        var editor = PrepareEditor(model);
        Assert.AreEqual(@"E:\Camera", editor.Inactive.Single());
        editor.Selected = editor.Roots.Single().Children.Single(node => node.Name == "Trip");
        editor.PriorityText = "11";
        Assert.AreEqual(20, editor.Draft.Overrides[@"E:\Camera"].Priority);
        ApplyPriorities(model, editor.Draft);
        Store.FolderProfiles.SaveAutomatic(saved, editor.Draft, false);
        scanner.NextRun();
        Scan();
        Assert.AreEqual(1, model.Rows[0].PrioritySource.Priority);
        Assert.IsEmpty(model.Priorities.Overrides);
    });

    [TestMethod]
    public Task ResettingTheMiddleOfADeepTreePreservesExplicitDescendants() => WpfTestHost.RunAsync((_, _) =>
    {
        var root = new SearchRoot(@"D:\Pictures", 5);
        var chain = string.Join(Path.DirectorySeparatorChar, Enumerable.Repeat("year", 128));
        var deep = Photo(root, Path.Combine(chain, "photo.jpg"));
        var model = new ResultsViewModel();
        model.Replace([deep, Photo(root, "photo.jpg")]);
        var editor = PrepareEditor(model);
        var branch = editor.Roots.Single();
        var levels = new List<FolderNode>();
        while (branch.Children.Count > 0)
        {
            branch = branch.Children.Single();
            levels.Add(branch);
        }
        Assert.HasCount(128, levels);
        Assert.IsTrue(levels.All(node => node.DuplicateCount == 1));
        editor.Selected = levels[0];
        editor.PriorityText = "8";
        editor.Selected = levels[63];
        editor.PriorityText = "12";
        editor.Selected = levels[95];
        editor.PriorityText = "-1";
        editor.Selected = levels[63];
        editor.PriorityText = "";
        Assert.AreEqual(levels[0].Source, levels[94].Source);
        Assert.AreEqual(-1, branch.Source.Priority);
        Assert.AreEqual(levels[95].Path, editor.Draft.Resolve(deep).Path);

        editor.Selected = levels[95];
        editor.PriorityText = "";
        ApplyPriorities(model, editor.Draft);
        Assert.AreEqual(8, branch.Source.Priority);
        Assert.AreEqual(branch.Source, model.Rows[0].PrioritySource);
        Assert.AreSame(deep, model.CreateCleanupPlans().All.Items.Single().Keeper);
    });

    [TestMethod]
    public Task ThousandsOfCopiesInOneGroupProtectHiddenTiedKeepersAndHardLinks() => WpfTestHost.RunAsync((_, _) =>
    {
        var root = new SearchRoot(@"D:\Pictures", 0);
        var first = Photo(root, @"Keep\a.jpg");
        var second = Photo(root, @"Keep\More\b.jpg");
        var link = Photo(root, @"Links\c.jpg");
        link.Stamp = link.Stamp! with { Links = 2 };
        var copies = Enumerable.Range(0, 4_096).Select(i => Photo(root, $@"Copies\{i}.jpg")).ToArray();
        var model = new ResultsViewModel();
        model.Replace([first, second, link, .. copies]);
        SetMarks(model, true);
        model.Filter(@"Copies\", ResultKind.MixedPriorities, SignatureFilter.All);
        WaitForFilter(model);
        Assert.AreEqual(0, model.VisibleCount);
        ApplyPriorities(model, new([new(@"D:\Pictures\Keep", int.MaxValue), new(@"D:\Pictures\Copies", int.MinValue)]));

        Assert.AreEqual(3, model.HiddenMarks);
        Assert.AreEqual(copies.Length, model.VisibleCount);
        var (visible, all) = model.CreateCleanupPlans();
        Assert.AreEqual(1, all.Groups);
        CollectionAssert.AreEquivalent(copies, all.Items.Select(item => item.File).ToArray());
        CollectionAssert.AreEqual(all.Items.ToArray(), visible.Items.ToArray());
        Assert.IsTrue(all.Items.All(item => item.Keeper == first || item.Keeper == second));
        Assert.AreEqual(4_099, model.MarkedCount);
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
        var editor = PrepareEditor(model);
        Assert.AreEqual(10_000, editor.Roots.Single().DuplicateCount);
        var family = editor.Roots.Single().Children.Single(node => node.Name == "Family");
        Assert.HasCount(100, family.Children);
        Assert.IsEmpty(family.Children[0].Children.Single().Children);
        editor.Selected = family;
        editor.PriorityText = "10";
        ApplyPriorities(model, editor.Draft);
        var plan = model.CreateCleanupPlans().All;
        Assert.HasCount(5_000, plan.Items);
        Assert.AreEqual(5_000, plan.Groups);
        Assert.IsTrue(plan.Items.All(item => item.Keeper!.Path.StartsWith(@"D:\Photos\Family\", StringComparison.Ordinal)));
    });
}
