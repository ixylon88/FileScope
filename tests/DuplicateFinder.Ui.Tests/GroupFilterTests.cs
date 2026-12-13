using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;
using FileScope.Core.Models;
using FileScope.Ui.Tests;

using static FileScope.Ui.Tests.VisualTreeQueries;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    private static FoundFile Copy(string path, int group, int priority) =>
        new(path, new(System.IO.Path.GetDirectoryName(path)!, priority))
        {
            Group = group, Variant = group, Streams = group == 0 ? StreamComparison.Unmatched : StreamComparison.Identical
        };

    [TestMethod]
    public Task MixedPrioritiesUsesWholeCurrentGroupsBeforeRowFilters() => WpfTestHost.RunAsync((_, _) =>
    {
        var model = new ResultsViewModel();
        var low = Copy(@"C:\archive\downloads\one.pdf", 1, 1);
        low.Embedded = new(SignatureStatus.Valid, RevocationMode.Online);
        low.Streams = StreamComparison.Different;
        low.Variant = 7;
        model.Replace([
            Copy(@"C:\archive\one.pdf", 1, 10), Copy(@"C:\backup\one.pdf", 1, 10), low,
            Copy(@"C:\archive\two.pdf", 2, 10), Copy(@"C:\backup\two.pdf", 2, 10),
            Copy(@"C:\a\a.bin", 3, 3), Copy(@"C:\a\b.bin", 3, 3), Copy(@"C:\a\c.bin", 3, 3),
            Copy(@"C:\other\four.pdf", 4, 5), Copy(@"C:\downloads\four.pdf", 4, 1),
            Copy(@"C:\archive\single", 0, 10), Copy(@"C:\downloads\other", 0, 1)
        ]);
        var archive = model.Rows[0];
        var group = archive.Group!;
        group.IsExpanded = true;
        archive.Marked = true;
        model.SelectedKind = ResultKind.MixedPriorities;
        Assert.IsTrue(model.View.Cast<ResultRow>().Select(row => row.CurrentGroup).SequenceEqual([4, 4, 1, 1, 1]));
        model.Filter("one.pdf", ResultKind.MixedPriorities,
            SignatureFilter.Exact(SignatureGroup.From(SignatureStatus.Valid, RevocationMode.Online)!.Value));
        Assert.AreSame(low, model.View.Cast<ResultRow>().Single().File);
        Assert.IsEmpty(model.CreateCleanupPlans().Filtered.Items);
        var (filtered, all) = model.CreateCleanupPlans(CleanupRule.MainStreamOnly);
        Assert.AreSame(low, filtered.Items.Single().File);
        Assert.AreEqual(10, filtered.Items.Single().Keeper!.Root.Priority);
        Assert.HasCount(2, all.Items);
        model.Filter("", ResultKind.MixedPriorities, SignatureFilter.All);
        model.RemoveMoved([new(low, true, null)]);
        Assert.AreEqual(2, model.VisibleCount);
        Assert.IsTrue(model.View.Cast<ResultRow>().All(row => row.CurrentGroup == 4));
        model.SelectedKind = ResultKind.Duplicates;
        Assert.AreEqual(2, model.View.Cast<ResultRow>().Count(row => row.Group == group));
        Assert.IsTrue(archive.Marked && group.IsExpanded);
        model.ResetFiltersCommand.Execute(null);
        Assert.AreEqual(11, model.VisibleCount);
        Assert.AreSame(archive, model.Rows[0]);
    });

    [TestMethod]
    public Task CheckedGroupsKeepComparisonCopiesAndExposeHiddenMarks() => WpfTestHost.RunAsync((app, strings) =>
    {
        var model = new ResultsViewModel();
        var archive = Copy(@"C:\archive\one.pdf", 1, 10);
        archive.Embedded = new(SignatureStatus.Valid, RevocationMode.Online);
        model.Replace([archive, Copy(@"C:\backup\one.pdf", 1, 10), Copy(@"C:\downloads\one.pdf", 1, 1),
            Copy(@"C:\a\two.pdf", 2, 3), Copy(@"C:\b\two.pdf", 2, 3), Copy(@"C:\a\single.txt", 0, 3)]);
        var window = ShowResults(model, new ThemeService(app), new Preferences { Roots = [archive.Root] });
        ((DataGrid)window.FindName("Files")).SelectedItem = model.Rows[0];
        model.SelectedKind = ResultKind.MarkedGroups;
        Assert.AreEqual(0, model.VisibleCount);
        var download = model.Rows[2];
        download.Marked = true;
        model.Rows[3].Marked = true;
        model.Rows[5].Marked = true;
        model.CollapseAllGroupsCommand.Execute(null);
        Assert.AreEqual(5, model.VisibleCount);
        Assert.AreEqual(1, model.HiddenMarks);
        model.Filter("archive", ResultKind.MarkedGroups,
            SignatureFilter.Exact(SignatureGroup.From(SignatureStatus.Valid, RevocationMode.Online)!.Value));
        Assert.AreEqual(3, model.VisibleCount);
        Assert.IsTrue(model.View.Cast<ResultRow>().Contains(download));
        Assert.AreEqual(2, model.HiddenMarks);
        Assert.Contains(strings.Format("HiddenMarks", 2), ((TextBlock)window.FindName("Status")).Text);
        Assert.HasCount(3, model.Manual());
        Assert.AreEqual(1, model.LastCopiesSelected());
        model.Rows[0].Marked = model.Rows[1].Marked = true;
        Assert.AreEqual(2, model.LastCopiesSelected());
        Assert.AreEqual(3, model.VisibleCount);
        model.RemoveMoved([new(download.File, true, null)]);
        Assert.AreEqual(2, model.VisibleCount);
        model.Rows[0].Marked = false;
        Assert.AreEqual(2, model.VisibleCount);
        model.Rows[1].Marked = false;
        Assert.AreEqual(0, model.VisibleCount);
        model.ResetFiltersCommand.Execute(null);
        Assert.AreEqual(2, model.MarkedCount);
        model.SelectedKind = ResultKind.MarkedGroups;
        model.RemoveMoved([new(model.Rows[3].File, true, null)]);
        Assert.AreEqual(0, model.VisibleCount);
        Assert.AreEqual(2, model.HiddenMarks);
        model.ClearMarksCommand.Execute(null);
        Assert.IsEmpty(model.Manual());
        Assert.AreEqual(0, model.HiddenMarks);
    });

    [TestMethod]
    public Task SpaceAndCheckboxRemoveTheLastMarkDuringReview() => WpfTestHost.RunAsync((app, _) =>
    {
        var model = new ResultsViewModel();
        model.Replace([FileAt("archive", 10), FileAt("download", 1)]);
        var marked = model.Rows[1];
        marked.Marked = true;
        model.SelectedKind = ResultKind.MarkedGroups;
        var window = ShowResults(model, new ThemeService(app));
        var grid = ExpandResults(window);
        var cell = VisualChildren<DataGridCell>(grid).Single(c => c.Column == grid.Columns[1] && c.DataContext == marked);
        Assert.IsTrue(cell.Focus());
        PressKey(Key.Space);
        DrainLayout();
        Assert.AreEqual(0, grid.Items.Count);
        Assert.IsFalse(marked.Marked);
        Assert.AreSame(window.FindName("KindBox"), Keyboard.FocusedElement);
        marked.Marked = true;
        ExpandResults(window);
        var box = VisualChildren<CheckBox>(grid).Single(control => control.DataContext == marked);
        var peer = new CheckBoxAutomationPeer(box);
        ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)!).Toggle();
        DrainLayout();
        Assert.AreEqual(0, grid.Items.Count);
        Assert.AreEqual(0, model.MarkedCount);
    });

    [TestMethod]
    public Task SpaceMovesFocusToANeighborOnlyWhenTheCheckedGroupDisappears() => WpfTestHost.RunAsync((app, _) =>
    {
        var model = new ResultsViewModel();
        model.Replace(Enumerable.Range(1, 3).SelectMany(i => new[]
        {
            Copy($@"C:\a\{i}.bin", i, 10), Copy($@"C:\b\{i}.bin", i, 1)
        }));
        foreach (var row in model.Rows) row.Marked = row.File.Root.Priority == 1;
        model.Rows[4].Marked = true;
        model.SelectedKind = ResultKind.MarkedGroups;
        var grid = ExpandResults(ShowResults(model, new ThemeService(app)));
        var middle = grid.Items.Groups[1];

        // Groups are displayed in descending order. Group 3 initially has both copies checked.
        var cell = Uncheck(model.Rows[4]);
        Assert.AreSame(cell, Keyboard.FocusedElement);
        Assert.HasCount(3, grid.Items.Groups);
        Uncheck(model.Rows[5]);
        Assert.AreSame(middle, Assert.IsInstanceOfType<ToggleButton>(Keyboard.FocusedElement).DataContext);
        Uncheck(model.Rows[1]);
        Assert.AreSame(middle, Assert.IsInstanceOfType<ToggleButton>(Keyboard.FocusedElement).DataContext);
        Assert.AreSame(middle, grid.Items.Groups.Single());
        Assert.AreSame(model.Rows[3].File, model.Manual().Single().File);

        DataGridCell Uncheck(ResultRow row)
        {
            var target = VisualChildren<DataGridCell>(grid).Single(c => c.Column == grid.Columns[1] && c.DataContext == row);
            Assert.IsTrue(target.Focus());
            PressKey(Key.Space);
            DrainLayout();
            Assert.IsFalse(row.Marked);
            return target;
        }
    });

    [TestMethod]
    public Task PendingSearchCannotRestoreUncheckedOrRecycledGroups() => WpfTestHost.RunAsync((_, _) =>
    {
        var model = new ResultsViewModel();
        model.Replace(Enumerable.Range(1, 2500).SelectMany(i => new[]
        {
            Copy($@"C:\a\{i}.bin", i, 10), Copy($@"C:\b\{i}.bin", i, 1)
        }));
        model.Rows[0].Marked = model.Rows[^1].Marked = true;
        model.SelectedKind = ResultKind.MixedPriorities;
        Assert.AreEqual(5000, model.VisibleCount);
        model.SearchText = "2500";
        model.SelectedKind = ResultKind.MarkedGroups;
        Assert.AreEqual(2, model.VisibleCount);
        model.SearchText = ".bin";
        model.Rows[0].Marked = false;
        model.RemoveMoved([new(model.Rows[^1].File, true, null)]);
        WpfTestHost.PumpUntil(() => !model.IsFiltering);
        Assert.AreEqual(0, model.VisibleCount);
        model.Rows[0].Marked = true;
        Assert.AreEqual(2, model.VisibleCount);
        model.ClearMarksCommand.Execute(null);
        Assert.AreEqual(0, model.VisibleCount);
    });
}
