using System.Windows;
using System.Windows.Controls;
using FileScope.App;
using FileScope.App.ViewModels;

namespace FileScope.Ui.Tests;

public sealed partial class UiTests
{
    [TestMethod]
    public Task LongResultsScrollInBothDirectionsWhenMenuAndDetailsChangeHeight() => WpfTestHost.RunAsync((_, strings) =>
    {
        var paths = Enumerable.Range(1, 1500).Select(i => $@"C:\scroll-test\file-{i:D4}.bin").ToArray();
        var analysis = new ImmediateAnalysis();
        using var vm = CreateMainViewModel(analysis, new TestPicker { Files = paths }, strings, CreateOptions(strings));
        vm.BrowseCommand.Execute(null);
        PumpUntil(() => vm.IsIdle && vm.Rows.Count == paths.Length);

        var window = new MainWindow(vm) { Width = 1050, Height = 760, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        window.UpdateLayout();
        var grid = (DataGrid)window.FindName("ResultsGrid");
        var scroll = new ResultGridScrollChecks(grid);
        var menu = (Expander)window.FindName("MenuExpander");
        var details = new SelectedFileDetailsChecks(window);

        var first = vm.Rows[0];
        var last = vm.Rows[^1];
        grid.SelectedItem = first;
        details.Expander.IsExpanded = true;
        window.UpdateLayout();
        Assert.AreEqual(first.FullPath, details.Path.Text);
        scroll.CheckWheelRoundTripFromTop();

        CheckCollapseGivesSpaceToTable(menu, grid);
        scroll.ScrollToBottom();
        CheckFileInViewport(grid, last);
        var realized = VisualTreeQueries.VisualChildren<DataGridRow>(grid).Count();
        Assert.IsTrue(realized < paths.Length / 10, $"Realized {realized} of {paths.Length} file rows.");
        CheckCollapseGivesSpaceToTable(details.Expander, grid);
        scroll.CheckWheelUp();

        details.Expander.IsExpanded = true;
        window.UpdateLayout();
        scroll.CheckScrollBarReturnsToTop();
        CheckFileInViewport(grid, first);
        Assert.AreSame(first, grid.SelectedItem);
        Assert.AreEqual(first.Details, details.Editor.Text);
        Assert.AreEqual(paths.Length, analysis.Calls);
    }).WaitAsync(TimeSpan.FromSeconds(45));

    private static void CheckCollapseGivesSpaceToTable(Expander expander, DataGrid grid)
    {
        var content = (FrameworkElement)expander.Content;
        Assert.IsTrue(content.IsVisible);
        var previousHeight = grid.ActualHeight;

        expander.IsExpanded = false;
        grid.UpdateLayout();
        Assert.IsFalse(content.IsVisible, $"{expander.Name} must release its content on the first layout pass.");
        Assert.IsTrue(grid.ActualHeight > previousHeight, $"{expander.Name} must return its space to the table.");
    }

    private static void CheckFileInViewport(DataGrid grid, FileRowViewModel file)
    {
        var row = Assert.IsInstanceOfType<DataGridRow>(grid.ItemContainerGenerator.ContainerFromItem(file));
        var middle = row.TranslatePoint(new Point(0, row.ActualHeight / 2), grid).Y;
        Assert.IsTrue(row.IsVisible && middle >= 0 && middle < grid.ActualHeight, file.FullPath);
    }
}
