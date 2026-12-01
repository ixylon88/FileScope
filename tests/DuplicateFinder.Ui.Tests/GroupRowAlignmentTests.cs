using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;
using FileScope.Ui.Tests;

using static FileScope.Ui.Tests.VisualTreeQueries;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    public Task DuplicateOnlyRescanKeepsRecycledFileRowsAligned() => WpfTestHost.RunAsync((app, _) =>
    {
        var theme = new ThemeService(app);
        theme.Apply(AppTheme.Dark);
        var model = new ResultsViewModel();
        model.Replace(GroupedFiles());
        var window = ShowResults(model, theme);
        var grid = (DataGrid)window.FindName("Files");
        var filter = (ComboBox)window.FindName("KindBox");
        var expand = (Button)window.FindName("ExpandAllGroupsButton");
        filter.SelectedValue = ResultKind.Duplicates;
        InvokeButton(expand);

        var scroll = new ResultGridScrollChecks(grid);
        scroll.ScrollToBottom();
        scroll.CheckScrollBarReturnsToTop();
        Assert.AreEqual(DuplicateGroups * 2, grid.Items.Count);

        // Remove one member from each of three pairs. The filter hides their surviving copies.
        const int pairsRemoved = 3;
        var remainingGroups = DuplicateGroups - pairsRemoved;
        foreach (var row in model.Rows.Where(row => row.File.Group > remainingGroups && row.File.Name == "second.bin"))
            row.Marked = true;

        var moved = model.Manual().Select(item => new RecycleResult(item.File, true, null)).ToArray();
        Assert.HasCount(pairsRemoved, moved);
        grid.SelectedItem = model.Rows.First(row => row.Marked);
        model.RemoveMoved(moved);
        DrainLayout();
        Assert.AreEqual(remainingGroups * 2, grid.Items.Count);
        CheckVisibleFileAlignment(grid);

        // A fresh scan supplies new file and group instances to the same open window.
        var removedPaths = moved.Select(result => result.File.Path).ToHashSet();
        var rescanned = GroupedFiles().Where(file => !removedPaths.Contains(file.Path)).ToArray();
        foreach (var survivor in rescanned.Where(file => file.Group > remainingGroups))
        {
            survivor.Group = 0;
            survivor.Variant = 0;
        }
        model.Replace(rescanned);
        DrainLayout();
        Assert.AreEqual(ResultKind.Duplicates, filter.SelectedValue);
        Assert.AreEqual(remainingGroups * 2, grid.Items.Count);
        Assert.AreEqual(SingleFiles + pairsRemoved, model.Rows.Count(row => row.CurrentGroup == 0));

        InvokeButton(expand);
        CheckVisibleFileAlignment(grid);
        scroll.ScrollToBottom();
        CheckVisibleFileAlignment(grid);
        scroll.CheckScrollBarReturnsToTop();
        CheckVisibleFileAlignment(grid);

        // Fluent hides each row header through an ancestor binding. Exercise its fallback on one
        // visible row independently of when the dispatcher reconnects a recycled container.
        var firstRow = VisualChildren<DataGridRow>(grid).Single(row => row.Item == grid.Items[0]);
        if (VisualChildren<DataGridRowHeader>(firstRow).SingleOrDefault() is { } nativeHeader)
        {
            BindingOperations.ClearBinding(nativeHeader, UIElement.VisibilityProperty);
            grid.UpdateLayout();
            CheckVisibleFileAlignment(grid);
        }
    });

    private static void CheckVisibleFileAlignment(DataGrid grid)
    {
        var viewer = (ScrollViewer)grid.Template.FindName("DG_ScrollViewer", grid);
        var viewport = (ScrollContentPresenter)viewer.Template.FindName("PART_ScrollContentPresenter", viewer);
        var rows = VisualChildren<DataGridRow>(viewport).Where(row =>
        {
            var center = row.TranslatePoint(new Point(0, row.ActualHeight / 2), viewport);
            return row.IsVisible && center.Y >= 0 && center.Y < viewport.ActualHeight;
        }).ToArray();
        Assert.IsTrue(rows.GroupBy(row => ((ResultRow)row.Item).Group).Any(group => group.Count() == 2),
            "The viewport must contain both members of at least one duplicate pair.");

        double Left(FrameworkElement element) => element.TranslatePoint(new Point(), viewport).X;
        var positions = rows.Select(row =>
        {
            var cells = VisualChildren<DataGridCell>(row).ToArray();
            var name = cells.Single(cell => cell.Column == grid.Columns[0]);
            var mark = VisualChildren<CheckBox>(name).Single();
            var priority = cells.Single(cell => cell.Column == grid.Columns[1]);
            Assert.AreEqual(Left(row), Left(name), 1d, $"Unexpected gutter before {((ResultRow)row.Item).File.Path}.");
            return (File: ((ResultRow)row.Item).File.Path, Name: Left(name), Mark: Left(mark), Priority: Left(priority));
        }).ToArray();

        var (firstFile, firstName, firstMark, firstPriority) = positions[0];
        foreach (var (file, name, mark, priority) in positions.Skip(1))
        {
            Assert.AreEqual(firstMark, mark, 1d, $"Recycle checkboxes for {firstFile} and {file}.");
            Assert.AreEqual(firstName, name, 1d, $"Name cells for {firstFile} and {file}.");
            Assert.AreEqual(firstPriority, priority, 1d, $"Priority cells for {firstFile} and {file}.");
        }
    }
}
