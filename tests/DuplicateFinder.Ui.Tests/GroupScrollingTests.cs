using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using ChevronPath = System.Windows.Shapes.Path;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;
using FileScope.Ui.Tests;

using static FileScope.Ui.Tests.VisualTreeQueries;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    public Task GroupChevronStaysCenteredInTheVisibleColumns() => WpfTestHost.RunAsync((app, _) =>
    {
        var folders = string.Join('\\', Enumerable.Repeat("long-archive-folder-name", 24));
        var model = new ResultsViewModel();
        model.Replace([FileAt($@"C:\{folders}\keep.bin", 10), FileAt(@"D:\copy.bin", 1)]);

        var window = ShowResults(model, new ThemeService(app));
        window.Width = 760;
        var grid = ExpandResults(window);
        var group = VisualChildren<Expander>(grid).Single();
        var viewer = (ScrollViewer)grid.Template.FindName("DG_ScrollViewer", grid);
        var viewport = (ScrollContentPresenter)viewer.Template.FindName("PART_ScrollContentPresenter", viewer);

        // Bring the automatic path column into view so WPF measures the long path.
        grid.ScrollIntoView(model.Rows[0], grid.Columns[^1]);
        DrainLayout();
        Assert.IsTrue(grid.Columns[^1].ActualWidth > viewport.ActualWidth);

        foreach (var offset in new[] { 0d, viewer.ScrollableWidth / 2, viewer.ScrollableWidth })
        {
            viewer.ScrollToHorizontalOffset(offset);
            DrainLayout();
            Assert.AreEqual(offset, viewer.HorizontalOffset, 1.0);
            CheckGroupChevron(group, viewport);
        }

        window.Width = 970;
        DrainLayout();
        CheckGroupChevron(group, viewport);

        ToggleGroupHeader(grid, group);
        Assert.IsFalse(group.IsExpanded);
        CheckGroupChevron(group, viewport);
        Assert.AreEqual(0, model.MarkedCount);
    });

    private static (ToggleButton Header, ChevronPath Chevron) GroupChevron(Expander group)
    {
        var toggle = (ToggleButton)group.Template.FindName("HeaderSite", group);
        return (toggle, (ChevronPath)toggle.Template.FindName("GroupChevron", toggle));
    }

    private static void CheckGroupChevron(Expander group, ScrollContentPresenter viewport)
    {
        var (toggle, glyph) = GroupChevron(group);
        Assert.IsFalse(glyph.RenderedGeometry.IsEmpty());
        var center = glyph.TranslatePoint(new Point(glyph.ActualWidth / 2, glyph.ActualHeight / 2), viewport);
        var headerMiddle = toggle.TranslatePoint(new Point(0, toggle.ActualHeight / 2), viewport);

        Assert.AreEqual(viewport.ActualWidth / 2, center.X, 2.0, "Center the arrow in the visible columns.");
        Assert.AreEqual(headerMiddle.Y, center.Y, 1.0, "Center the arrow vertically in the header.");
        foreach (var x in new[] { 16d, center.X, viewport.ActualWidth - 16 })
        {
            var hit = viewport.InputHitTest(new Point(x, center.Y)) as Visual;
            Assert.IsTrue(hit == toggle || (hit != null && toggle.IsAncestorOf(hit)), "The whole visible header toggles the group.");
        }
    }

    private static void CheckGroupState(Expander group, bool expanded)
    {
        Assert.AreEqual(expanded, group.IsExpanded);
        Assert.AreEqual(expanded, ((ItemsPresenter)group.Content).IsVisible);

        // Keyboard input can arrive between layout passes. Inspect the shape in header coordinates.
        group.UpdateLayout();
        var (header, chevron) = GroupChevron(group);
        var geometry = chevron.RenderedGeometry;
        var transform = chevron.TransformToAncestor(header);
        var bounds = transform.TransformBounds(geometry.Bounds);
        var inverse = transform.Inverse!;
        var middle = bounds.Left + bounds.Width / 2;
        var pen = new Pen(chevron.Stroke, chevron.StrokeThickness);
        Assert.AreEqual(expanded, geometry.StrokeContains(pen, inverse.Transform(new Point(middle, bounds.Top))), AutomationProperties.GetName(group));
        Assert.AreEqual(!expanded, geometry.StrokeContains(pen, inverse.Transform(new Point(middle, bounds.Bottom))), AutomationProperties.GetName(group));
    }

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

        // The expanded first group can push the third header outside the realized viewport.
        Expander Group(int number)
        {
            var group = grid.Items.Groups.Cast<CollectionViewGroup>()
                .Single(g => g.Name is ResultGroup result && result.Number == number);
            var header = ShowGroupHeader(grid, group);
            Assert.AreEqual(strings.Format("GroupNumber", number), AutomationProperties.GetName(header));
            return header;
        }

        var first = Group(groups);
        ToggleGroupHeader(grid, first);
        CheckGroupState(first, expanded: true);
        ToggleGroupHeader(grid, first);
        CheckGroupState(first, expanded: false);

        ToggleGroupHeader(grid, first);
        Group(groups - 2).IsExpanded = true;
        scroll.CheckScrollBarReturnsToTop();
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
        CheckGroupState(Group(groups), expanded: true);
        CheckGroupState(Group(groups - 1), expanded: false);
        CheckGroupState(Group(groups - 2), expanded: true);
    }).WaitAsync(TimeSpan.FromSeconds(45));
}
