using System.Windows;
using System.Windows.Controls;
using DuplicateFinder.App.ViewModels;
using FileScope.Ui.Tests;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    public Task CollapsibleMenuSeparatesFileActionsTableActionsAndDialogs() => WpfTestHost.RunAsync((app, strings) =>
    {
        strings.SetCulture("de");
        var window = ShowResults(new ResultsViewModel(), new ThemeService(app));
        window.UpdateLayout();
        var frame = (Border)window.FindName("MenuFrame");
        var chromeWidth = window.ActualWidth - frame.ActualWidth;
        var menu = (Expander)window.FindName("MenuExpander");
        var scroller = (ScrollViewer)menu.Content;
        var band = (Grid)scroller.Content;
        var viewport = (ScrollContentPresenter)scroller.Template.FindName("PART_ScrollContentPresenter", scroller);

        Button FindButton(string name) => (Button)window.FindName(name);
        Button[] fileActions = [FindButton("ScanButton"), FindButton("CancelButton"), FindButton("IssuesButton"),
            FindButton("PrioritiesButton"), FindButton("CleanButton"), FindButton("RecycleButton")];
        var markAll = FindButton("MarkAllButton");
        var clear = FindButton("ClearMarksButton");
        Button[] tableActions = [FindButton("ExpandAllGroupsButton"), FindButton("CollapseAllGroupsButton"),
            markAll, clear, FindButton("CandidateOverviewButton")];
        Button[] dialogs = [FindButton("OptionsButton"), FindButton("ShortcutsButton"), FindButton("AboutButton")];
        var buttons = fileActions.Concat(tableActions).Concat(dialogs).ToArray();
        Rect Bounds(Button button) => button.TransformToAncestor(viewport).TransformBounds(new Rect(button.RenderSize));

        const double wideWindow = 1920;
        foreach (var width in new[] { window.MinWidth, 1160d, 1600d, wideWindow })
        {
            // Size the real menu independently of the test desktop's maximum window size.
            frame.Width = width - chromeWidth;
            window.UpdateLayout();
            DrainLayout();
            Assert.AreEqual(width - chromeWidth, frame.ActualWidth, 1d);
            Assert.IsTrue(buttons.All(button => menu.IsAncestorOf(button) && button.IsVisible));
            Assert.AreEqual(Bounds(markAll).Top, Bounds(clear).Top, 1d);
            Assert.IsTrue(Bounds(markAll).Right < Bounds(clear).Left);

            var left = tableActions.Min(button => Bounds(button).Left);
            var right = tableActions.Max(button => Bounds(button).Right);
            Assert.IsTrue(fileActions.Max(button => Bounds(button).Right) + 12 <= left);
            Assert.IsTrue(right + 12 <= dialogs.Min(button => Bounds(button).Left));

            if (width < 1600d)
            {
                var lastDialog = dialogs.MaxBy(button => Bounds(button).Right)!;
                lastDialog.BringIntoView();
                DrainLayout();
                Assert.IsTrue(dialogs.All(button => Bounds(button).Left >= -1 && Bounds(button).Right <= viewport.ActualWidth + 1));
            }
            else
            {
                var layout = $"Window {window.ActualWidth}, viewport {viewport.ActualWidth}, band {band.ActualWidth}, " +
                    $"offset {scroller.HorizontalOffset}, columns {string.Join(", ", band.ColumnDefinitions.Select(column => column.ActualWidth))}.";
                Assert.AreEqual(0d, scroller.ScrollableWidth, 1d, layout);
                // At 1600 the cleanup rules may push the table buttons right of center.
                if (width == wideWindow) Assert.AreEqual(viewport.ActualWidth / 2, (left + right) / 2, 8d, layout);
                // Options sits beside the other dialog buttons. The group's right edge meets the viewport.
                Assert.AreEqual(viewport.ActualWidth, dialogs.Max(button => Bounds(button).Right + button.Margin.Right), 2d, layout);
            }
        }

        menu.IsExpanded = false;
        DrainLayout();
        Assert.IsFalse(buttons.Any(button => button.IsVisible));
        Assert.IsTrue(((DataGrid)window.FindName("Files")).IsVisible);
    });
}
