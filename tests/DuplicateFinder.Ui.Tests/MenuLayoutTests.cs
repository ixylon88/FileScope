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
            FindButton("CleanButton"), FindButton("RecycleButton")];
        Button[] tableActions = [FindButton("ExpandAllGroupsButton"), FindButton("CollapseAllGroupsButton"), FindButton("ClearMarksButton")];
        Button[] dialogs = [FindButton("OptionsButton"), FindButton("ShortcutsButton"), FindButton("AboutButton")];
        var buttons = fileActions.Concat(tableActions).Concat(dialogs).ToArray();
        Rect Bounds(Button button) => button.TransformToAncestor(viewport).TransformBounds(new Rect(button.RenderSize));

        foreach (var width in new[] { window.MinWidth, 1160d })
        {
            // Exercise both menu widths even on a desktop smaller than the normal window.
            frame.Width = width - chromeWidth;
            window.UpdateLayout();
            DrainLayout();
            Assert.AreEqual(width - chromeWidth, frame.ActualWidth, 1d);
            Assert.IsTrue(buttons.All(button => menu.IsAncestorOf(button) && button.IsVisible));

            var left = tableActions.Min(button => Bounds(button).Left);
            var right = tableActions.Max(button => Bounds(button).Right);
            Assert.IsTrue(fileActions.Max(button => Bounds(button).Right) + 12 <= left);
            Assert.IsTrue(right + 12 <= dialogs.Min(button => Bounds(button).Left));

            if (width == window.MinWidth)
            {
                dialogs[^1].BringIntoView();
                DrainLayout();
                var about = Bounds(dialogs[^1]);
                Assert.IsTrue(about.Left >= -1 && about.Right <= viewport.ActualWidth + 1);
            }
            else
            {
                var layout = $"Window {window.ActualWidth}, viewport {viewport.ActualWidth}, band {band.ActualWidth}, " +
                    $"offset {scroller.HorizontalOffset}, columns {string.Join(", ", band.ColumnDefinitions.Select(column => column.ActualWidth))}.";
                Assert.AreEqual(0d, scroller.ScrollableWidth, 1d, layout);
                Assert.AreEqual(viewport.ActualWidth / 2, (left + right) / 2, 8d, layout);
                foreach (var dialog in dialogs)
                    Assert.AreEqual(viewport.ActualWidth, Bounds(dialog).Right + dialog.Margin.Right, 2d, dialog.Name);
            }
        }

        menu.IsExpanded = false;
        DrainLayout();
        Assert.IsFalse(buttons.Any(button => button.IsVisible));
        Assert.IsTrue(((DataGrid)window.FindName("Files")).IsVisible);
    });
}
