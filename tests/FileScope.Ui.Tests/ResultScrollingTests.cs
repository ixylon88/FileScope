using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using FileScope.App;
using FileScope.App.Behaviors;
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

    [TestMethod]
    public Task ScrollingWithAnOpenSignatureToolTipKeepsTheSelectedSigner() => WpfTestHost.RunAsync((app, strings) =>
    {
        var paths = Enumerable.Range(0, 1500).Select(i => $@"C:\scroll-test\{i:D4}\" +
            ((i % 3) switch { 0 => "multi.exe", 1 => "unsigned.bin", _ => "single.exe" })).ToArray();
        var analysis = new MultipleSignatureAnalysis();
        using var vm = CreateMainViewModel(analysis, new TestPicker { Files = paths }, strings, CreateOptions(strings));
        vm.BrowseCommand.Execute(null);
        PumpUntil(() => vm.IsIdle && vm.Rows.Count == paths.Length);
        var window = new MainWindow(vm) { Width = 1050, Height = 760, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        var grid = (DataGrid)window.FindName("ResultsGrid");
        var first = vm.Rows.First(row => row.HasMultipleSignatures);
        var choice = grid.Columns.Single(column => ColumnLayoutBehavior.GetId(column) == "SignatureChoice");
        var status = grid.Columns.Single(column => ColumnLayoutBehavior.GetId(column) == "Signature");
        T Cell<T>(DataGridColumn column) where T : FrameworkElement
        {
            grid.ScrollIntoView(first, column);
            WpfTestHost.DrainLayout();
            return VisualTreeQueries.VisualChildren<T>(column.GetCellContent(first)).Single();
        }
        var selected = first.Signatures[1];
        Cell<ComboBox>(choice).SelectedItem = selected;
        Assert.AreSame(selected, first.SelectedSignature);
        var badge = Cell<StatusBadge>(status);
        var point = badge.TranslatePoint(new Point(badge.ActualWidth / 2, badge.ActualHeight / 2), grid);
        Assert.AreSame(badge, BadgeAtPoint(), "The stationary point must hit the visible signature badge.");
        var scroll = new ResultGridScrollChecks(grid);
        ToolTipService.SetInitialShowDelay(badge, 0);
        ToolTipService.SetShowDuration(badge, 60_000);
        var source = (HwndSource)PresentationSource.FromVisual(window);
        var client = source.CompositionTarget.TransformToDevice.Transform(grid.TranslatePoint(point, source.RootVisual as UIElement));
        // Feed WPF one native move local to this window, including on unattended CI desktops.
        // Win32 capture lets the input provider accept it without moving the user's physical cursor.
        SetCapture(source.Handle);
        try
        {
            SendMessageW(source.Handle, 0x0200, 0, (int)client.X | ((int)client.Y << 16));
            WpfTestHost.DrainLayout();
            if (CurrentTip() == null)
            {
                // An unattended desktop can discard the native move. Ask WPF's hover service to open the
                // production tooltip on the same hit-tested badge, without requiring a physical cursor.
                var service = typeof(FrameworkElement).GetProperty("PopupControlService", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
                service.GetType().GetMethod("ShowToolTip", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(service, [badge, false]);
            }
            ToolTip? tip = null;
            // Keep the open check and the wheel event in the same dispatcher turn.
            WpfTestHost.PumpUntil(() => (tip = CurrentTip()) != null, drainLayout: false);
            Assert.IsNotNull(tip);
            Assert.AreSame(badge, tip.PlacementTarget);
            Assert.AreEqual(first.SignatureText, tip.Content);
            if (SystemParameters.WheelScrollLines > 0) scroll.Wheel(-120, badge);
            CheckHover();
            scroll.ScrollToBottom();
            CheckFileInViewport(grid, vm.Rows[^1]);
            CheckHover();
            scroll.CheckScrollBarReturnsToTop();
            CheckFileInViewport(grid, first);
            CheckHover();
        }
        finally { _ = ReleaseCapture(); }
        Assert.AreSame(selected, Cell<ComboBox>(choice).SelectedItem);
        Assert.AreEqual("Second publisher", first.Publisher);
        Assert.AreEqual(paths.Length, analysis.Calls);

        static ToolTip? CurrentTip() => PresentationSource.CurrentSources.OfType<HwndSource>()
            .Where(source => source.RootVisual != null)
            .SelectMany(source => VisualTreeQueries.VisualChildren<ToolTip>(source.RootVisual))
            .FirstOrDefault(tip => tip.IsOpen);

        StatusBadge? BadgeAtPoint()
        {
            DependencyObject? element = grid.InputHitTest(point) as DependencyObject;
            while (element is not null and not StatusBadge) element = VisualTreeHelper.GetParent(element);
            return element as StatusBadge;
        }

        void CheckHover()
        {
            if (CurrentTip() is not { } tip) return;
            var owner = BadgeAtPoint();
            Assert.AreSame(owner, tip.PlacementTarget, "An open tooltip must still belong to the badge at the stationary pointer.");
            Assert.IsNotNull(owner);
            var row = Assert.IsInstanceOfType<FileRowViewModel>(owner.DataContext);
            Assert.AreEqual(row.SignatureText, tip.Content);
        }
    }).WaitAsync(TimeSpan.FromSeconds(45));

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint SetCapture(nint window);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int ReleaseCapture();

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint SendMessageW(nint window, uint message, nuint wParam, nint lParam);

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
