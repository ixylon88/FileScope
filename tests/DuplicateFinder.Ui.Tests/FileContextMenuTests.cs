using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using FileScope.Ui.Tests;
using static FileScope.Ui.Tests.FileMenuChecks;

using static FileScope.Ui.Tests.VisualTreeQueries;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    public Task FileMenuSpacingSurvivesSavingAndRespectsCancel() => WpfTestHost.RunWithBindingChecksAsync((app, _) =>
    {
        var model = new ResultsViewModel();
        model.Replace([FileAt(@"C:\copies\one.dat", 1), FileAt(@"C:\copies\two.dat", 2)]);
        var window = ShowResults(model, new ThemeService(app), shell: new RecordingFileShell());
        var grid = ExpandResults(window);
        grid.SelectedItem = model.Rows[0];
        CheckSpacing(grid, inspect => InOptions(window, inspect), () => Store.Load().MenuSpacing);
    });

    [TestMethod]
    public Task FileScopeMenuReusesTheExecutableIconAcrossReopensAndRefreshesWithSettings() => WpfTestHost.RunAsync((app, _) =>
    {
        var folder = Directory.CreateDirectory(Path.Combine(_settingsFolder, "FileScope 中文"));
        var executable = Path.Combine(folder.FullName, "FileScope.App.exe");
        // A different application's icon proves that the menu reads the selected file.
        var fixture = Path.Combine(AppContext.BaseDirectory, "DuplicateFinder.App.exe");
        File.Copy(fixture, executable);
        var model = new ResultsViewModel();
        model.Replace([FileAt(@"C:\copies\one.dat", 1), FileAt(@"C:\copies\two.dat", 2)]);
        var sent = new List<string[]>();
        var window = ShowResults(model, new ThemeService(app), new Preferences { FileScopePath = executable },
            openInFileScope: paths => { sent.Add(paths); return Task.CompletedTask; });
        var grid = ExpandResults(window);
        grid.SelectedItem = model.Rows[0];
        var row = DataGridRow.GetRowContainingElement(VisualChildren<DataGridCell>(grid).First(cell => cell.DataContext == grid.SelectedItem));
        var menu = row.ContextMenu;
        menu.PlacementTarget = row;
        try
        {
            menu.IsOpen = true;
            DrainLayout();
            var analyze = MenuFor(menu, window.AnalyzeInFileScopeCommand);
            WpfTestHost.PumpUntil(() => analyze.Icon is Image);
            CheckExecutableIcon(analyze, executable);
            var firstIcon = analyze.Icon;

            menu.IsOpen = false;
            DrainLayout();
            File.WriteAllBytes(executable, []);
            menu.IsOpen = true;
            DrainLayout();
            Assert.AreSame(firstIcon, analyze.Icon, "Reopening the menu must reuse the image even when the executable has changed.");
            menu.IsOpen = false;
            DrainLayout();
            InOptions(window, dialog => dialog.SaveCommand.Execute(null));
            WpfTestHost.PumpUntil(() => analyze.Icon == null);
            menu.IsOpen = true;
            DrainLayout();
            InvokeMenuItem(analyze);
            WpfTestHost.PumpUntil(() => sent.Count == 1);
            CollectionAssert.AreEqual(new[] { model.Rows[0].File.Path }, sent[0]);

            menu.IsOpen = false;
            DrainLayout();
            File.Copy(fixture, executable, overwrite: true);
            InOptions(window, dialog => dialog.SaveCommand.Execute(null));
            menu.IsOpen = true;
            WpfTestHost.PumpUntil(() => analyze.Icon is Image);
            CheckExecutableIcon(analyze, executable);

            menu.IsOpen = false;
            DrainLayout();
            InOptions(window, dialog => new OptionsFooterChecks(dialog).RequestReset(confirm: true));
            menu.IsOpen = true;
            DrainLayout();
            if (FileScopeExecutable.Resolve(null) is { } sibling)
            {
                WpfTestHost.PumpUntil(() => analyze.Icon is Image);
                CheckExecutableIcon(analyze, sibling);
            }
            else
            {
                Assert.IsNull(analyze.Icon);
            }
        }
        finally { menu.IsOpen = false; window.Close(); }
    });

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
        ClickCell(window, cell, MouseButton.Right);
        DrainLayout();
    }

    private static void ClickCell(Window window, DataGridCell cell, MouseButton button)
    {
        var center = new Point(cell.ActualWidth / 2, cell.ActualHeight / 2);
        var position = cell.TranslatePoint(center, window);
        var hit = window.InputHitTest(position) as DependencyObject;
        Assert.IsTrue(hit == cell || (hit != null && cell.IsAncestorOf(hit)), "The clicked cell must be visible.");

        // Capture the hit cell so the press and release reach the intended
        // target even on unattended Windows desktops.
        Assert.IsTrue(cell.CaptureMouse());
        try
        {
            Mouse.Synchronize();
            Assert.AreSame(cell, Mouse.DirectlyOver);
            Route(Mouse.PreviewMouseDownEvent);
            Route(Mouse.PreviewMouseUpEvent);
        }
        finally
        {
            if (cell.IsMouseCaptured) cell.ReleaseMouseCapture();
        }

        void Route(RoutedEvent routedEvent) => InputManager.Current.ProcessInput(
            new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, button) { RoutedEvent = routedEvent, Source = cell });
    }

    private static string[] ReadRecycleConfirmation(Window window, MenuItem recycle)
    {
        string[]? paths = null;
        WpfTestHost.InspectOwnedDialogs(window, dialog =>
        {
            var report = Assert.IsInstanceOfType<ReportDialog>(dialog);
            Assert.IsTrue(((Button)report.FindName("ConfirmButton")).IsVisible);
            paths = ((ListBox)report.FindName("Lines")).Items.Cast<string>().ToArray();
        }, () =>
        {
            InvokeMenuItem(recycle);
            WpfTestHost.PumpUntil(() => paths != null && !((ResultsViewModel)window.DataContext).IsBusy);
        });
        Assert.IsNotNull(paths);
        return paths;
    }

    [TestMethod]
    public Task FileMenuUsesSingleSelectionAndConfirmsTheSameRecycleMarksAsTheToolbar() =>
        WpfTestHost.RunWithBindingChecksAsync((app, strings) =>
    {
        var model = new ResultsViewModel();
        var checkedFile = FileAt(@"C:\archive\keep.dat", 10);
        var clickedFile = FileAt(@"C:\some folder\nested\copy, 中文 & #.dat", 1);
        model.Replace([checkedFile, clickedFile]);
        var shell = new RecordingFileShell();
        var sent = new List<string[]>();
        var themes = new ThemeService(app);
        var window = ShowResults(model, themes, shell: shell,
            openInFileScope: paths => { sent.Add(paths); return Task.CompletedTask; });
        var grid = ExpandResults(window);
        var menu = DataGridRow.GetRowContainingElement(CellFor(model.Rows[1])).ContextMenu;
        DrainLayout();
        Assert.IsFalse(menu.IsOpen);
        var remove = MenuFor(menu, window.RemoveFromSessionCommand);
        var icon = Assert.IsInstanceOfType<System.Windows.Shapes.Path>(remove.Icon);
        Assert.IsNotNull(icon.Stroke, "The icon must resolve its stroke before the menu is first opened.");
        var recycleButton = (Button)window.FindName("RecycleButton");
        var errorText = (TextBlock)window.FindName("FileActionErrorText");
        Assert.IsNull(grid.ContextMenu);
        Assert.IsTrue(VisualChildren<GroupItem>(grid).All(group => group.ContextMenu == null));
        Assert.IsFalse(window.ShowFilePropertiesCommand.CanExecute(null) || window.ShowInExplorerCommand.CanExecute(null));
        Assert.IsFalse(window.OpenFileCommand.CanExecute(null) || window.OpenWithCommand.CanExecute(null)
            || window.CopyFolderPathCommand.CanExecute(null) || window.CopyFilePathCommand.CanExecute(null));
        Assert.IsFalse(window.AnalyzeInFileScopeCommand.CanExecute(null));
        Assert.IsFalse(window.RemoveFromSessionCommand.CanExecute(null));

        try
        {
            grid.SelectedItem = model.Rows[0];
            OpenOn(model.Rows[1]);
            Assert.AreSame(model.Rows[1], grid.SelectedItem);
            Assert.AreEqual(0, model.MarkedCount);
            var recycle = MenuFor(menu, window.RecycleCommand);
            var properties = MenuFor(menu, window.ShowFilePropertiesCommand);
            var explorer = MenuFor(menu, window.ShowInExplorerCommand);
            var analyze = MenuFor(menu, window.AnalyzeInFileScopeCommand);
            Assert.AreEqual(strings["AnalyzeInFileScope"], analyze.Header);
            Assert.AreSame(recycleButton.Command, recycle.Command);
            Assert.IsFalse(recycle.IsEnabled);
            Assert.IsTrue(properties.IsEnabled && explorer.IsEnabled);
            Assert.IsInstanceOfType<Separator>(menu.Items[menu.Items.IndexOf(recycle) + 1]);
            Assert.AreEqual(menu.Items.IndexOf(recycle) + 2, menu.Items.IndexOf(properties));
            foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
            {
                menu.IsOpen = false;
                themes.Apply(theme);
                OpenOn(model.Rows[1]);
                CheckAppearance(menu, theme);
                Assert.AreSame(remove.Foreground, icon.Stroke, $"The icon should follow the menu text in {theme} mode.");
            }
            model.Rows[0].Marked = true;
            CheckOpenAndCopy(menu, shell, grid, model.Rows[0], clickedFile.Path, checkedFile.Path, errorText);
            Assert.IsTrue(model.Rows[0].Marked && !model.Rows[1].Marked);
            CheckHighlight(analyze, properties);
            InvokeMenuItem(properties);
            DrainLayout();

            OpenOn(model.Rows[1]);
            shell.Succeed = false;
            InvokeMenuItem(explorer);
            DrainLayout();
            Assert.AreEqual(strings.Format("FileExplorerError", clickedFile.Path), errorText.Text);
            CollectionAssert.AreEqual(new[] { ("properties", clickedFile.Path), ("explorer", clickedFile.Path) }, shell.Requests);

            grid.SelectedItems.Add(model.Rows[0]);
            OpenOn(model.Rows[1]);
            Assert.HasCount(2, grid.SelectedItems);
            Assert.IsFalse(properties.IsEnabled || explorer.IsEnabled);
            Assert.IsTrue(recycle.IsEnabled);
            Assert.AreEqual(1, model.MarkedCount);
            InvokeMenuItem(analyze);
            DrainLayout();
            CollectionAssert.AreEquivalent(new[] { checkedFile.Path, clickedFile.Path }, sent.Single());

            // Keep only the unchecked file visible. The hidden file's mark still belongs to both recycle commands.
            menu.IsOpen = false;
            window.FilterField.Editor.Text = "copy";
            WpfTestHost.PumpUntil(() => !model.IsFiltering);
            ExpandResults(window);
            OpenOn(model.Rows[1]);
            Assert.AreEqual(1, model.View.Count);
            InvokeMenuItem(analyze);
            DrainLayout();
            CollectionAssert.AreEqual(new[] { clickedFile.Path }, sent[1]);
            Assert.IsTrue(model.Rows[0].Marked);
            OpenOn(model.Rows[1]);

            var anyEnabledDuringJob = true;
            var job = window.RunJobAsync(_ =>
            {
                anyEnabledDuringJob = menu.Items.OfType<MenuItem>().Any(item => item.IsEnabled);
                return Task.CompletedTask;
            });
            Assert.IsTrue(job.IsCompletedSuccessfully);
            Assert.IsFalse(anyEnabledDuringJob);
            Assert.IsTrue(properties.IsEnabled && explorer.IsEnabled && recycle.IsEnabled && analyze.IsEnabled && remove.IsEnabled);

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
