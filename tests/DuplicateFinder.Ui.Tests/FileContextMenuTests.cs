using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using DuplicateFinder.App.ViewModels;
using FileScope.Ui.Tests;
using static FileScope.Ui.Tests.FileMenuChecks;

using static FileScope.Ui.Tests.VisualTreeQueries;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    public Task RecycledRowUsesItsCurrentExplorerPathAndTheOriginalRecycleMark() => WpfTestHost.RunAsync((app, _) =>
    {
        var model = new ResultsViewModel();
        model.Replace(Enumerable.Range(0, 400).Select(index => FileAt($@"C:\copies\{index:D3}\setup.exe", 1)));
        var shell = new RecordingFileShell();
        var bin = new RecordingRecycleBin();
        var window = ShowResults(model, new ThemeService(app), shell: shell, recycleBin: bin);
        window.Height = 560;
        var grid = ExpandResults(window);
        var checkedFile = model.Rows[1];
        var checkbox = VisualChildren<CheckBox>(grid).Single(box => box.DataContext == checkedFile);
        var container = DataGridRow.GetRowContainingElement(checkbox);
        var menu = container.ContextMenu;
        ((IToggleProvider)new CheckBoxAutomationPeer(checkbox).GetPattern(PatternInterface.Toggle)!).Toggle();
        Assert.IsTrue(checkedFile.Marked);

        // WPF chooses which off-screen container to reuse. Follow this particular one to its next file.
        ResultRow? clickedFile = null;
        for (var index = 60; index < model.Rows.Count; index += 30)
        {
            grid.ScrollIntoView(model.Rows[index], grid.Columns[1]);
            DrainLayout();
            if (container.Item is ResultRow row && row != checkedFile && grid.IsAncestorOf(container))
            {
                clickedFile = row;
                break;
            }
        }
        Assert.IsNotNull(clickedFile, "The container of the checked file must have been recycled.");
        Assert.AreEqual(checkedFile.File.Name, clickedFile.File.Name);
        Assert.AreNotEqual(checkedFile.File.Path, clickedFile.File.Path);

        grid.ScrollIntoView(clickedFile, grid.Columns[1]);
        DrainLayout();
        Assert.AreSame(clickedFile, container.Item);
        Assert.IsFalse(VisualChildren<CheckBox>(container).Single().IsChecked);
        var cell = VisualChildren<DataGridCell>(container).Single(item => item.Column == grid.Columns[1]);
        try
        {
            RightClick(window, cell);
            Assert.IsTrue(menu.IsOpen);
            Assert.AreSame(clickedFile, grid.SelectedItem);
            InvokeMenuItem(MenuFor(menu, window.ShowInExplorerCommand));
            DrainLayout();
            CollectionAssert.AreEqual(new[] { ("explorer", clickedFile.File.Path) }, shell.Requests);

            menu.IsOpen = false;
            DrainLayout();
            RightClick(window, cell);
            Assert.IsTrue(menu.IsOpen);
            var paths = ReadRecycleConfirmation(window, MenuFor(menu, window.RecycleCommand));
            CollectionAssert.AreEqual(new[] { checkedFile.File.Path }, paths);
        }
        finally { menu.IsOpen = false; }

        grid.ScrollIntoView(checkedFile, grid.Columns[0]);
        DrainLayout();
        Assert.IsTrue(VisualChildren<CheckBox>(grid).Single(box => box.DataContext == checkedFile).IsChecked);
        Assert.AreEqual(1, model.MarkedCount);
        Assert.IsEmpty(bin.Paths);
    });

    private static void RightClick(Window window, DataGridCell cell)
    {
        var center = new Point(cell.ActualWidth / 2, cell.ActualHeight / 2);
        var position = cell.TranslatePoint(center, window);
        var hit = window.InputHitTest(position) as DependencyObject;
        Assert.IsTrue(hit == cell || (hit != null && cell.IsAncestorOf(hit)), "The clicked cell must be visible.");

        // Send client-coordinate mouse messages only to the test window. Leave the desktop pointer in place.
        const uint mouseMove = 0x0200, rightDown = 0x0204, rightUp = 0x0205;
        var source = (HwndSource)PresentationSource.FromVisual(window)!;
        var pixels = source.CompositionTarget.TransformToDevice.Transform(position);
        var point = (nint)(((int)Math.Round(pixels.Y) << 16) | ((int)Math.Round(pixels.X) & 0xffff));
        Assert.IsTrue(Mouse.Capture(window, CaptureMode.SubTree));
        try
        {
            SendMessage(source.Handle, mouseMove, 0, point);
            SendMessage(source.Handle, rightDown, 2, point);
            SendMessage(source.Handle, rightUp, 0, point);
        }
        finally { if (Mouse.Captured == window) Mouse.Capture(null); }
        DrainLayout();
    }

#pragma warning disable SYSLIB1054 // Keep the WPF test project free of unsafe code.
    [DllImport("user32.dll", EntryPoint = "SendMessageW", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint SendMessage(nint window, uint message, nuint wParam, nint lParam);
#pragma warning restore SYSLIB1054

    private static string[] ReadRecycleConfirmation(Window window, MenuItem recycle)
    {
        string[]? paths = null;
        InspectOwnedDialogs(window, dialog =>
        {
            var report = Assert.IsInstanceOfType<ReportDialog>(dialog);
            Assert.IsTrue(((Button)report.FindName("ConfirmButton")).IsVisible);
            paths = ((ListBox)report.FindName("Lines")).Items.Cast<string>().ToArray();
        }, () => { InvokeMenuItem(recycle); DrainLayout(); });
        Assert.IsNotNull(paths);
        return paths;
    }

    [TestMethod]
    public Task FileMenuUsesSingleSelectionAndConfirmsTheSameRecycleMarksAsTheToolbar() =>
        WpfTestHost.RunAsync((app, strings) =>
    {
        var model = new ResultsViewModel();
        var checkedFile = FileAt(@"C:\archive\keep.dat", 10);
        var clickedFile = FileAt(@"C:\some folder\nested\copy, 中文 & #.dat", 1);
        model.Replace([checkedFile, clickedFile]);
        var shell = new RecordingFileShell();
        var window = ShowResults(model, new ThemeService(app), shell: shell);
        var grid = ExpandResults(window);
        var menu = DataGridRow.GetRowContainingElement(CellFor(model.Rows[1])).ContextMenu;
        var recycleButton = (Button)window.FindName("RecycleButton");
        var errorText = (TextBlock)window.FindName("FileActionErrorText");
        Assert.IsNull(grid.ContextMenu);
        Assert.IsTrue(VisualChildren<GroupItem>(grid).All(group => group.ContextMenu == null));
        Assert.IsFalse(window.ShowFilePropertiesCommand.CanExecute(null) || window.ShowInExplorerCommand.CanExecute(null));

        try
        {
            grid.SelectedItem = model.Rows[0];
            OpenOn(model.Rows[1]);
            Assert.AreSame(model.Rows[1], grid.SelectedItem);
            Assert.AreEqual(0, model.MarkedCount);
            var recycle = MenuFor(menu, window.RecycleCommand);
            var properties = MenuFor(menu, window.ShowFilePropertiesCommand);
            var explorer = MenuFor(menu, window.ShowInExplorerCommand);
            Assert.AreSame(recycleButton.Command, recycle.Command);
            Assert.IsFalse(recycle.IsEnabled);
            Assert.IsTrue(properties.IsEnabled && explorer.IsEnabled);
            InvokeMenuItem(properties);
            DrainLayout();

            OpenOn(model.Rows[1]);
            shell.Succeed = false;
            InvokeMenuItem(explorer);
            DrainLayout();
            Assert.AreEqual(strings.Format("FileExplorerError", clickedFile.Path), errorText.Text);
            CollectionAssert.AreEqual(new[] { ("properties", clickedFile.Path), ("explorer", clickedFile.Path) }, shell.Requests);

            model.Rows[0].Marked = true;
            grid.SelectedItems.Add(model.Rows[0]);
            OpenOn(model.Rows[1]);
            Assert.HasCount(2, grid.SelectedItems);
            Assert.IsFalse(properties.IsEnabled || explorer.IsEnabled);
            Assert.IsTrue(recycle.IsEnabled);
            Assert.AreEqual(1, model.MarkedCount);

            // Keep only the unchecked file visible. The hidden file's mark still belongs to both recycle commands.
            menu.IsOpen = false;
            ((TextBox)window.FindName("FilterBox")).Text = "copy";
            ExpandResults(window);
            OpenOn(model.Rows[1]);
            Assert.AreEqual(1, model.View.Count);

            var anyEnabledDuringJob = true;
            var job = window.RunJobAsync(_ =>
            {
                anyEnabledDuringJob = properties.IsEnabled || explorer.IsEnabled || recycle.IsEnabled;
                return Task.CompletedTask;
            });
            Assert.IsTrue(job.IsCompletedSuccessfully);
            Assert.IsFalse(anyEnabledDuringJob);
            Assert.IsTrue(properties.IsEnabled && explorer.IsEnabled && recycle.IsEnabled);

            // Cancel the real confirmation after recording its proposed paths.
            var proposed = ReadRecycleConfirmation(window, recycle);
            CollectionAssert.AreEqual(new[] { checkedFile.Path }, proposed);
            Assert.HasCount(2, model.Rows);
            Assert.AreEqual(1, model.MarkedCount);
        }
        finally { menu.IsOpen = false; }

        DataGridCell CellFor(ResultRow row) =>
            VisualChildren<DataGridCell>(grid).Single(cell => cell.Column == grid.Columns[1] && cell.DataContext == row);

        void OpenOn(ResultRow row)
        {
            menu.IsOpen = false;
            DrainLayout();
            var cell = CellFor(row);
            // Route the menu key through WPF's input manager to exercise the normal ContextMenuOpening event.
            InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(cell)!,
                Environment.TickCount, Key.Apps) { RoutedEvent = Keyboard.KeyUpEvent, Source = cell });
            DrainLayout();
            Assert.IsTrue(menu.IsOpen);
        }
    });
}
