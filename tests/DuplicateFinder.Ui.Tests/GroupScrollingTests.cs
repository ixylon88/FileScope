using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;
using FileScope.Ui.Tests;

using static FileScope.Ui.Tests.VisualTreeQueries;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    public Task ScrollingBackThroughPartlyExpandedGroupsKeepsRowsVirtualized() => WpfTestHost.RunAsync((app, strings) =>
    {
        const int groups = 120;
        const int largeGroupSize = 600;
        var model = new ResultsViewModel();
        model.Replace(Enumerable.Range(1, groups).SelectMany(group =>
            Enumerable.Range(1, group == 1 ? largeGroupSize : 2 + group % 5).Select(copy =>
                new FoundFile($@"C:\copies\{group}\{copy:D3}.bin", new("copies", 1)) { Group = group, Variant = group })));

        var window = ShowResults(model, new ThemeService(app));
        window.Height = 560;
        window.UpdateLayout();
        var grid = (DataGrid)window.FindName("Files");
        var viewer = (ScrollViewer)grid.Template.FindName("DG_ScrollViewer", grid);
        Expander Group(int number) => VisualChildren<Expander>(grid)
            .Single(g => AutomationProperties.GetName(g) == strings.Format("GroupNumber", number));

        var first = Group(groups);
        ToggleGroupHeader(grid, first);
        var items = (ItemsPresenter)first.Content;
        Assert.IsTrue(items.IsVisible);
        ToggleGroupHeader(grid, first);
        Assert.IsFalse(items.IsVisible, "Collapsing a group must remove its rows from layout immediately.");

        ToggleGroupHeader(grid, first);
        Group(groups - 2).IsExpanded = true;
        window.UpdateLayout();
        Wheel(viewer, -120);
        Assert.IsTrue(viewer.VerticalOffset > 0);
        var belowTop = viewer.VerticalOffset;
        Wheel(viewer, 120);
        Assert.IsTrue(viewer.VerticalOffset < belowTop, "The mouse wheel must scroll back toward the first group.");

        viewer.ScrollToBottom();
        DrainLayout();
        Group(1).IsExpanded = true;
        window.UpdateLayout();
        viewer.ScrollToBottom();
        DrainLayout();

        var realized = VisualChildren<DataGridRow>(grid).Count(row => row.IsVisible);
        Assert.IsTrue(realized > 0 && realized < largeGroupSize / 2, $"Realized {realized} of {largeGroupSize} rows.");
        Assert.IsTrue(VisualChildren<GroupItem>(grid).Count() < groups / 2, "Off-screen groups must be virtualized.");
        var bottom = viewer.VerticalOffset;
        Wheel(viewer, 120);
        Assert.IsTrue(viewer.VerticalOffset < bottom, "The large open group must scroll up.");

        viewer.ScrollToTop();
        DrainLayout();
        Assert.AreEqual(0d, viewer.VerticalOffset);
        Assert.IsTrue(Group(groups).IsExpanded);
        Assert.IsFalse(Group(groups - 1).IsExpanded);
        Assert.IsTrue(Group(groups - 2).IsExpanded);
    }).WaitAsync(TimeSpan.FromSeconds(45));

    private static void Wheel(ScrollViewer viewer, int delta)
    {
        var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
        {
            RoutedEvent = UIElement.MouseWheelEvent
        };
        viewer.RaiseEvent(wheel);
        DrainLayout();
        Assert.IsTrue(wheel.Handled);
    }
}
