using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;
using FileScope.Ui.Tests;

using static FileScope.Ui.Tests.FileMenuChecks;
using static FileScope.Ui.Tests.VisualTreeQueries;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    public Task SessionMenuRemovesOnlySelectedRowsAcrossGroupsWithoutTouchingFiles() =>
        WpfTestHost.RunAsync((app, strings) =>
        {
            var folder = Directory.CreateDirectory(Path.Combine(_settingsFolder, "input")).FullName;
            var first = Copy(Path.Combine(folder, "first.txt"), 2, 10);
            var marked = Copy(Path.Combine(folder, "second.txt"), 2, 1);
            var third = Copy(Path.Combine(folder, "third.txt"), 1, 10);
            var fourth = Copy(Path.Combine(folder, "fourth.txt"), 1, 1);
            FoundFile[] files = [first, marked, third, fourth];
            foreach (var file in files) File.WriteAllText(file.Path, file.Group.ToString(strings.Culture));
            var timestamps = files.Select(file => File.GetLastWriteTimeUtc(file.Path)).ToArray();
            var model = new ResultsViewModel();
            model.Replace(files);
            var bin = new RecordingRecycleBin();
            var shell = new RecordingFileShell();
            var scanner = new FinishingScanner();
            var window = ShowResults(model, new ThemeService(app), new Preferences { Roots = [first.Root] },
                shell: shell, recycleBin: bin, scanner: scanner);
            var grid = ExpandResults(window);
            var rows = model.Rows.ToArray();
            rows[1].Marked = true;
            rows[2].Marked = true;
            grid.SelectedItem = rows[0];
            grid.SelectedItems.Add(rows[2]);
            var cell = VisualChildren<DataGridCell>(grid).Single(c => c.DataContext == rows[0] && c.Column == grid.Columns[1]);
            var menu = DataGridRow.GetRowContainingElement(cell).ContextMenu;
            try
            {
                RightClick(window, cell);
                Assert.IsTrue(menu.IsOpen);
                Assert.HasCount(2, grid.SelectedItems);
                var remove = MenuFor(menu, window.RemoveFromSessionCommand);
                Assert.AreEqual(strings["RemoveFromSession"], remove.Header);
                Assert.AreEqual(strings["RemoveFromSessionHint"], remove.ToolTip);
                Assert.IsTrue(remove.IsEnabled);
                InvokeMenuItem(remove);
                DrainLayout();
            }
            finally { menu.IsOpen = false; }

            CollectionAssert.AreEqual(new[] { marked, fourth }, model.Rows.Select(row => row.File).ToArray());
            Assert.IsTrue(model.Rows.All(row => row.CurrentGroup == 0));
            Assert.AreEqual((2, 1, 1), (model.VisibleCount, model.MarkedCount, model.LastCopiesSelected()));
            Assert.AreSame(marked, model.Manual().Single().File);
            Assert.IsTrue(window.RecycleCommand.CanExecute(null));
            Assert.IsFalse(window.RemoveFromSessionCommand.CanExecute(null));
            Assert.AreEqual(ExpectedStatus("Summary", strings.Format("Summary", 2, 2, 1, 0) + " · " +
                strings.Format("SessionExclusions", 2)), window.Status.Text);
            Assert.IsEmpty(bin.Paths);
            Assert.IsEmpty(shell.Requests);
            Assert.IsFalse(scanner.Started.Task.IsCompleted);
            CollectionAssert.AreEqual(timestamps, files.Select(file => File.GetLastWriteTimeUtc(file.Path)).ToArray());
            foreach (var file in files) Assert.AreEqual(file.Group.ToString(strings.Culture), File.ReadAllText(file.Path));
            Assert.IsEmpty(Directory.GetFiles(_settingsFolder), "No settings or transfer journal should be written.");
        });

    [TestMethod]
    public Task MenuKeyAndEnterRemoveTheFocusedFileWithoutARecycleMark() => WpfTestHost.RunAsync((app, _) =>
    {
        var model = new ResultsViewModel();
        model.Replace([FileAt("first.txt", 5), FileAt("second.txt", 1)]);
        var window = ShowResults(model, new ThemeService(app));
        var grid = ExpandResults(window);
        var first = model.Rows[0];
        var cell = VisualChildren<DataGridCell>(grid).Single(c => c.DataContext == first && c.Column == grid.Columns[1]);
        var menu = DataGridRow.GetRowContainingElement(cell).ContextMenu;
        try
        {
            Assert.IsTrue(cell.Focus());
            InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(cell)!,
                Environment.TickCount, Key.Apps) { RoutedEvent = Keyboard.KeyUpEvent, Source = cell });
            DrainLayout();
            Assert.IsTrue(menu.IsOpen);
            Assert.IsFalse(MenuFor(menu, window.RecycleCommand).IsEnabled);
            var remove = MenuFor(menu, window.RemoveFromSessionCommand);
            Assert.IsTrue(remove.Focus());
            PressKey(Key.Enter);
            DrainLayout();
            Assert.IsFalse(menu.IsOpen);
            Assert.AreEqual("second.txt", model.Rows.Single().File.Path);
            Assert.IsTrue(model.ExcludedPaths.Contains(first.File.Path));
        }
        finally { menu.IsOpen = false; }
    });

    [TestMethod]
    public Task OverlapRetainsExclusionsUntilANewComparisonCompletes() => WpfTestHost.RunAsync((app, strings) =>
    {
        var parent = new SearchRoot(@"C:\archive", 3);
        var nested = new SearchRoot(@"C:\archive\photos", 10);
        const string path = @"C:\archive\photos\image.jpg";
        var original = new FoundFile(path, parent) { Group = 1, Variant = 1 };
        var sibling = new FoundFile(@"C:\archive\other\image.jpg", parent) { Group = 1, Variant = 1 };
        var model = new ResultsViewModel();
        model.Replace([original, sibling]);
        var scanner = new FinishingScanner();
        var window = ShowResults(model, new ThemeService(app), new Preferences { Roots = [parent, nested] }, scanner: scanner);
        var grid = ExpandResults(window);
        var removed = model.Rows[0];
        grid.SelectedItem = removed;
        window.RemoveFromSessionCommand.Execute(null);
        Assert.AreSame(sibling, model.Rows.Single().File);
        Assert.AreEqual(0, model.Rows[0].CurrentGroup);
        model.Rows[0].Marked = true;
        model.ResetFiltersCommand.Execute(null);

        // Exercise the session boundary directly. Adding a folder through Explorer belongs to #65.
        var repeated = new FoundFile(path, nested) { Group = 1, Variant = 1 };
        var distinctCase = new FoundFile(@"C:\archive\photos\Image.jpg", nested);
        var prepared = ResultTable.FromFiles([sibling, repeated, distinctCase], HashFormat.HexUpper,
            strings.Culture, CancellationToken.None, model.ExcludedPaths);
        CollectionAssert.AreEqual(new[] { sibling, distinctCase }, prepared.Rows.Select(row => row.File).ToArray());
        Assert.AreEqual(0, prepared.Rows[0].CurrentGroup);
        Assert.IsTrue(prepared.ExcludedPaths.Contains(path));

        window.ScanCommand.Execute(null);
        WpfTestHost.PumpUntil(() => scanner.Started.Task.IsCompleted);
        scanner.Finished.SetResult(new([repeated, sibling], []));
        window.CancelCommand.Execute(null);
        WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
        Assert.IsTrue(model.ExcludedPaths.Contains(path));
        Assert.IsTrue(model.Rows.Single().Marked);
        Assert.IsTrue(window.Status.Text.Contains(strings.Format("SessionExclusions", 1), StringComparison.Ordinal));

        window.ScanCommand.Execute(null);
        WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
        Assert.IsEmpty(model.ExcludedPaths);
        Assert.AreSame(repeated, model.Rows[0].File);
        Assert.AreEqual((2, 0), (model.VisibleCount, model.MarkedCount));
        Assert.IsTrue(model.Rows.All(row => row.CurrentGroup == 1));
        model.RemoveFromSession([removed]);
        Assert.IsEmpty(model.ExcludedPaths, "A stale selection cannot affect a later scan.");
    });

    [TestMethod]
    public Task SessionRemovalWaitsForTheCurrentFilterAndCanEmptyTheComparison() => WpfTestHost.RunAsync((app, _) =>
    {
        var model = new ResultsViewModel();
        model.Replace([FileAt("original.txt", 7), FileAt("copy.txt", 1)]);
        var window = ShowResults(model, new ThemeService(app));
        var grid = ExpandResults(window);
        grid.SelectedItem = model.Rows[0];
        Assert.IsTrue(window.RemoveFromSessionCommand.CanExecute(null));
        window.FilterField.Editor.Text = "copy";
        Assert.IsTrue(model.IsFiltering);
        Assert.IsFalse(window.RemoveFromSessionCommand.CanExecute(null));
        window.RemoveFromSessionCommand.Execute(null);
        WpfTestHost.PumpUntil(() => !model.IsFiltering);
        Assert.AreEqual((2, 1, 0), (model.Rows.Count, model.VisibleCount, model.ExcludedPaths.Count));
        model.ResetFiltersCommand.Execute(null);
        grid.SelectAll();
        window.RemoveFromSessionCommand.Execute(null);
        Assert.IsEmpty(model.Rows);
        Assert.IsEmpty(grid.Items);
        Assert.IsEmpty(grid.Items.Groups);
        Assert.IsFalse(window.RemoveFromSessionCommand.CanExecute(null));
        Assert.IsFalse(window.CleanCommand.CanExecute(null));
        Assert.IsFalse(window.RecycleCommand.CanExecute(null));
        Assert.AreEqual(2, model.ExcludedPaths.Count);
    });

    [TestMethod]
    [DataRow(CleanupRule.AllStreams)]
    [DataRow(CleanupRule.MainStreamOnly)]
    public Task RemovingKeepersReplansBothCleanupScopesAndPreservesOtherGroups(CleanupRule rule) =>
        WpfTestHost.RunAsync((_, _) =>
        {
            var first = Copy(@"C:\A\original.bin", 2, 10);
            var next = Copy(@"C:\B\original.bin", 2, 5);
            var last = Copy(@"C:\C\match.bin", 2, 1);
            var model = new ResultsViewModel();
            model.Replace([first, next, last, Copy(@"C:\A\extra.bin", 1, 2), Copy(@"C:\B\extra.bin", 1, 1)]);
            var rows = model.Rows.ToArray();
            var other = rows[3].Group!;
            other.IsExpanded = true;
            rows[4].Marked = true;
            var originalView = model.View;
            Assert.AreSame(first, model.CreateCleanupPlans(rule).All.Items.Single(item => item.File == last).Keeper);
            model.RemoveFromSession([rows[0]]);
            model.Filter("match", ResultKind.MixedPriorities, SignatureFilter.All);
            var (filtered, all) = model.CreateCleanupPlans(rule);
            Assert.AreSame(next, filtered.Items.Single().Keeper);
            Assert.AreSame(next, all.Items.Single(item => item.File == last).Keeper);
            Assert.AreEqual(1, model.HiddenMarks);
            model.ResetFiltersCommand.Execute(null);
            model.RemoveFromSession([rows[1]]);
            Assert.AreEqual(0, rows[2].CurrentGroup);
            Assert.AreSame(originalView, model.View);
            Assert.AreSame(other, rows[3].Group);
            Assert.IsTrue(other.IsExpanded && rows[4].Marked);
            Assert.AreSame(rows[4].File, model.CreateCleanupPlans(rule).All.Items.Single().File);
            model.Filter("", ResultKind.Singles, SignatureFilter.All);
            Assert.AreSame(rows[2], model.View.Cast<ResultRow>().Single());
            Assert.IsEmpty(model.CreateCleanupPlans(rule).Filtered.Items);
        });

    [TestMethod]
    [DataRow(ResultKind.MixedPriorities)]
    [DataRow(ResultKind.MarkedGroups)]
    [DataRow(ResultKind.AllFiles)]
    public Task RemovingTheQualifyingRowRefreshesGroupFiltersAndSearchHints(ResultKind kind) =>
        WpfTestHost.RunAsync((_, _) =>
        {
            var model = new ResultsViewModel { ShowWholeGroups = true };
            model.Replace([FileAt("a.bin", 5), FileAt("b.bin", 5), FileAt("target.bin", 1)]);
            var target = model.Rows[2];
            target.Marked = true;
            model.Filter(kind == ResultKind.AllFiles ? "target" : "", kind, SignatureFilter.All);
            Assert.AreEqual(3, model.VisibleCount);
            Assert.AreEqual(kind == ResultKind.AllFiles ? 2 : 0, model.ComparisonCount);
            model.RemoveFromSession([target]);
            Assert.AreEqual((0, 0, 0), (model.VisibleCount, model.ComparisonCount, model.MarkedCount));
            Assert.IsTrue(model.Rows.All(row => row.CurrentGroup == 1 && row.MatchHint == null));
            model.ResetFiltersCommand.Execute(null);
            Assert.AreEqual(2, model.VisibleCount);
            model.Filter("target", ResultKind.AllFiles, SignatureFilter.All);
            Assert.AreEqual(0, model.VisibleCount, "The next search cannot reintroduce an excluded row.");
        });
}
