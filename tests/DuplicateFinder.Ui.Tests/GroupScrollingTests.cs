using System.Windows.Automation;
using System.Windows.Controls;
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
        var scroll = new ResultGridScrollChecks(grid);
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
        scroll.CheckWheelRoundTripFromTop();

        scroll.ScrollToBottom();
        Group(1).IsExpanded = true;
        window.UpdateLayout();
        scroll.ScrollToBottom();

        var realized = VisualChildren<DataGridRow>(grid).ToArray();
        Assert.IsTrue(realized.Any(row => row.IsVisible));
        Assert.IsTrue(realized.Length < largeGroupSize / 2, $"Realized {realized.Length} of {largeGroupSize} rows.");
        Assert.IsTrue(VisualChildren<GroupItem>(grid).Count() < groups / 2, "Off-screen groups must be virtualized.");
        scroll.CheckWheelUp();

        scroll.CheckScrollBarReturnsToTop();
        Assert.IsTrue(Group(groups).IsExpanded);
        Assert.IsFalse(Group(groups - 1).IsExpanded);
        Assert.IsTrue(Group(groups - 2).IsExpanded);
    }).WaitAsync(TimeSpan.FromSeconds(45));
}
