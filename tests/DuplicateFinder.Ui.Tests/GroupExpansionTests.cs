using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;
using FileScope.Ui.Tests;

using static FileScope.Ui.Tests.VisualTreeQueries;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    private const int DuplicateGroups = 250;
    private const int SingleFiles = 1_400;

    private static IEnumerable<FoundFile> GroupedFiles()
    {
        var root = new SearchRoot(@"C:\archive", 1);
        for (var number = 1; number <= DuplicateGroups; number++)
        {
            yield return new($@"C:\archive\{number}\first.bin", root) { Group = number, Variant = number };
            yield return new($@"C:\archive\{number}\second.bin", root) { Group = number, Variant = number };
        }

        for (var single = 0; single < SingleFiles; single++)
            yield return new($@"C:\archive\singles\{single}.bin", root);
    }

    [TestMethod]
    public Task OpeningGroupsIndividuallyFromTheBottomKeepsArrowsWithTheirFiles() => WpfTestHost.RunAsync((app, _) =>
    {
        var model = new ResultsViewModel();
        model.Replace(GroupedFiles());
        var window = ShowResults(model, new ThemeService(app));
        window.Height = 570;
        DrainLayout();
        var grid = (DataGrid)window.FindName("Files");
        var scroll = new ResultGridScrollChecks(grid);
        var groups = grid.Items.Groups.Cast<CollectionViewGroup>().Reverse().ToArray();
        Assert.HasCount(DuplicateGroups + 1, groups);
        Assert.HasCount(SingleFiles, groups[0].Items);
        scroll.ScrollToBottom();

        for (var index = 0; index < groups.Length; index++)
        {
            var group = groups[index];
            var header = ShowGroupHeader(grid, group);
            CheckGroupState(header, expanded: false);
            ToggleGroupHeader(grid, header);
            CheckGroupState(header, expanded: true);

            if (index % 50 == 0)
            {
                CheckPaintedChevron(grid, header, expanded: true);
                CheckGroupRows(header, group);
            }

            if (index == 0)
            {
                scroll.ScrollToBottom();
                scroll.CheckWheelUp();
                Assert.IsTrue(VisualChildren<DataGridRow>(grid).Count() < SingleFiles / 2);
                grid.ScrollIntoView(group.Items[0]);
                DrainLayout();
            }
        }

        // Revisit groups after WPF has recycled their original headers in both directions.
        foreach (var group in new[] { groups[1], groups[125], groups[^1] })
        {
            var header = ShowGroupHeader(grid, group);
            CheckGroupState(header, expanded: true);
            CheckPaintedChevron(grid, header, expanded: true);
            CheckGroupRows(header, group);

            ToggleGroupHeader(grid, header);
            CheckGroupState(header, expanded: false);
            CheckPaintedChevron(grid, header, expanded: false);
        }
        Assert.AreEqual(0, model.MarkedCount);
    });

    [TestMethod]
    public Task BulkExpansionSkipsSinglesAndReachesOffscreenDuplicateGroups() => WpfTestHost.RunAsync((app, _) =>
    {
        var model = new ResultsViewModel();
        var window = ShowResults(model, new ThemeService(app));
        var grid = (DataGrid)window.FindName("Files");
        var expand = (Button)window.FindName("ExpandAllGroupsButton");
        var collapse = (Button)window.FindName("CollapseAllGroupsButton");
        Assert.IsFalse(expand.IsEnabled);
        Assert.IsFalse(collapse.IsEnabled);

        model.Replace(GroupedFiles());
        DrainLayout();
        var groups = grid.Items.Groups.Cast<CollectionViewGroup>().ToArray();
        var duplicates = groups.Where(group => ((ResultGroup)group.Name).Number > 0).ToArray();
        var singles = groups.Single(group => ((ResultGroup)group.Name).Number == 0);
        Assert.HasCount(DuplicateGroups, duplicates);
        var selected = model.Rows[0];
        selected.Marked = true;
        grid.SelectedItem = selected;

        InvokeButton(expand);
        Assert.IsTrue(duplicates.All(group => ((ResultGroup)group.Name).IsExpanded));
        Assert.IsTrue(VisualChildren<GroupItem>(grid).Count() < DuplicateGroups / 2);
        Assert.IsTrue(VisualChildren<DataGridRow>(grid).Count() < SingleFiles / 2);
        var singleHeader = ShowGroupHeader(grid, singles);
        CheckGroupState(singleHeader, expanded: false);
        ToggleGroupHeader(grid, singleHeader);
        CheckGroupState(singleHeader, expanded: true);

        InvokeButton(collapse);
        Assert.IsTrue(duplicates.All(group => !((ResultGroup)group.Name).IsExpanded));
        CheckGroupState(ShowGroupHeader(grid, singles), expanded: true);
        CheckGroupState(ShowGroupHeader(grid, duplicates[0]), expanded: false);
        Assert.AreSame(selected, grid.SelectedItem);
        Assert.IsTrue(selected.Marked);
        Assert.AreEqual(1, model.MarkedCount);
    });

    [TestMethod]
    public Task GroupButtonsFollowTheFilterAndANewScanStartsCollapsed() => WpfTestHost.RunAsync((app, strings) =>
    {
        var model = new ResultsViewModel();
        var root = new SearchRoot("root", 1);
        model.Replace([FileAt(@"C:\keep.bin", 9), FileAt(@"D:\copy.bin", 1),
            new(@"C:\other.bin", root) { Group = 2, Variant = 2 }, new(@"D:\other.bin", root) { Group = 2, Variant = 2 },
            new(@"C:\single.bin", root)]);
        var window = ShowResults(model, new ThemeService(app));
        var grid = (DataGrid)window.FindName("Files");
        var expand = (Button)window.FindName("ExpandAllGroupsButton");
        var collapse = (Button)window.FindName("CollapseAllGroupsButton");

        model.SelectedKind = ResultKind.Duplicates;
        model.SearchText = "keep.bin";
        WpfTestHost.PumpUntil(() => !model.IsFiltering);
        Assert.AreEqual(1, model.VisibleCount);
        InvokeButton(expand);
        model.SearchText = "";
        model.SelectedKind = ResultKind.Singles;
        Assert.AreEqual(1, model.VisibleCount);
        Assert.IsFalse(expand.IsEnabled);
        Assert.IsFalse(collapse.IsEnabled);
        strings.SetCulture("de");
        model.ResetFiltersCommand.Execute(null);
        DrainLayout();

        Assert.AreEqual("Alle aufklappen", expand.Content);
        Assert.AreEqual("Alle zuklappen", collapse.Content);
        var groups = grid.Items.Groups.Cast<CollectionViewGroup>().ToArray();
        Assert.HasCount(3, groups);
        foreach (var group in groups)
            CheckGroupState(ShowGroupHeader(grid, group), expanded: ((ResultGroup)group.Name).Number == 1);

        model.SearchText = "no matching file";
        WpfTestHost.PumpUntil(() => !model.IsFiltering);
        Assert.IsFalse(expand.IsEnabled);
        Assert.IsFalse(collapse.IsEnabled);
        model.ResetFiltersCommand.Execute(null);
        model.Replace([FileAt(@"C:\new.bin", 9), FileAt(@"D:\new.bin", 1)]);
        DrainLayout();
        CheckGroupState(ShowGroupHeader(grid, (CollectionViewGroup)grid.Items.Groups[0]), expanded: false);
    });

    private static Expander ShowGroupHeader(DataGrid grid, CollectionViewGroup group)
    {
        var viewer = (ScrollViewer)grid.Template.FindName("DG_ScrollViewer", grid);
        var viewport = (ScrollContentPresenter)viewer.Template.FindName("PART_ScrollContentPresenter", viewer);
        var groups = ((ResultListView)grid.ItemsSource).FileGroups;
        var target = groups.IndexOf(group);

        // An open group has an addressable row, even when its header has been recycled.
        if (group.Name is ResultGroup { IsExpanded: true } && grid.ItemContainerGenerator.ContainerFromItem(group) is null)
        {
            grid.ScrollIntoView(group.Items[0]);
            DrainLayout();
        }

        // A collapsed group has to be reached by scrolling. A tall open group can span several pages.
        for (var page = 0; page <= groups.Count + grid.Items.Count; page++)
        {
            var realized = VisualChildren<Expander>(grid).Where(e => e.DataContext is CollectionViewGroup).ToArray();
            if (realized.FirstOrDefault(e => e.DataContext == group) is { } expander)
            {
                var header = GroupChevron(expander).Header;
                header.BringIntoView(new Rect(0, 0, 1, header.ActualHeight));
                DrainLayout();
                return VisualChildren<Expander>(grid).Single(e => e.DataContext == group);
            }

            var previous = viewer.VerticalOffset;
            if (target == 0) viewer.ScrollToTop();
            else if (target == groups.Count - 1) viewer.ScrollToBottom();
            else
            {
                var firstOnscreen = realized.First(e =>
                {
                    var bounds = e.TransformToAncestor(viewport).TransformBounds(new Rect(e.RenderSize));
                    return bounds.Bottom > 0 && bounds.Top < viewport.ActualHeight;
                });
                if (target < groups.IndexOf(firstOnscreen.DataContext)) viewer.PageUp();
                else viewer.PageDown();
            }
            DrainLayout();
            Assert.AreNotEqual(previous, viewer.VerticalOffset, $"Stopped scrolling towards group {target} at offset {previous}.");
        }
        throw new AssertFailedException($"Group {target} was never displayed.");
    }

    private static void CheckGroupRows(Expander header, CollectionViewGroup group)
    {
        var rows = VisualChildren<DataGridRow>(header).Where(row => row.IsVisible).ToArray();
        Assert.IsNotEmpty(rows);
        foreach (var row in rows)
            Assert.AreSame(group.Name, ((ResultRow)row.Item).Group);
    }

    private static void CheckPaintedChevron(DataGrid grid, Expander group, bool expanded)
    {
        // Capture the arrow where the grid actually paints it, including scroll offsets and transforms.
        var arrow = GroupChevron(group).Chevron;
        var area = arrow.TransformToAncestor(grid).TransformBounds(new Rect(arrow.RenderSize));
        var width = (int)Math.Ceiling(area.Width);
        var height = (int)Math.Ceiling(area.Height);
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            var brush = new VisualBrush(grid) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area };
            drawing.DrawRectangle(brush, null, new Rect(0, 0, width, height));
        }

        var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        var pixels = new byte[height * width * 4];
        image.CopyPixels(pixels, width * 4, 0);

        // The middle of the stroke contains the tip. Sample both halves against the header background.
        var background = height / 2 * width * 4;
        var top = 0;
        var bottom = 0;
        for (var y = 0; y < height; y++)
        {
            for (var x = width / 2 - 2; x <= width / 2 + 1; x++)
            {
                var pixel = (y * width + x) * 4;
                var contrast = Math.Abs(pixels[pixel] - pixels[background])
                    + Math.Abs(pixels[pixel + 1] - pixels[background + 1])
                    + Math.Abs(pixels[pixel + 2] - pixels[background + 2]);
                if (y < height / 2) top += contrast;
                else bottom += contrast;
            }
        }
        Assert.IsTrue(expanded ? top > bottom : bottom > top, $"Expected expanded={expanded}, painted contrast above={top}, below={bottom}.");
    }
}
