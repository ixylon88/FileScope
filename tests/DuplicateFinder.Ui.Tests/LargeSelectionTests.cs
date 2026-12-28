using System.Collections.Specialized;
using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using FileScope.Ui.Tests;

using static FileScope.Ui.Tests.VisualTreeQueries;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    [DataRow(10_000, false)]
    [DataRow(100_000, false)]
    [DataRow(10_000, true)]
    [DataRow(100_000, true)]
    public Task LargeSelectionShortcutsAndClicksRespectTheCurrentView(int fileCount, bool copiesOnly) =>
        WpfTestHost.RunAsync((app, _) =>
        {
            var model = RemovalTable(RemovalPairs(fileCount), copiesOnly);
            var window = ShowResults(model, new ThemeService(app), new Preferences { ShowWholeGroups = false });
            window.MenuExpander.IsExpanded = false;
            var grid = window.Files;
            DrainLayout();
            var groups = CheckGroupIndex(grid);
            var rows = grid.Items.Cast<ResultRow>().ToArray();
            Assert.HasCount(fileCount / 2, groups);
            Assert.HasCount(copiesOnly ? fileCount / 2 : fileCount, rows);
            Assert.IsTrue(rows.All(row => !copiesOnly || row.File.Root.Priority == 1));
            var original = model.Rows[0];
            var copy = model.Rows[1];
            var last = model.Rows[^1];
            original.Marked = copy.Marked = last.Marked = true;
            var changes = 0;
            ((INotifyCollectionChanged)grid.Items).CollectionChanged += (_, _) => changes++;

            // The shortcut must reach the grid from a collapsed header as well as a file cell.
            Assert.IsTrue(GroupChevron(ShowGroupHeader(grid, groups[0])).Header.Focus());
            DrainLayout();
            Measure("ctrl-a-collapsed", () => PressKey(Key.A, ModifierKeys.Control));
            Check(rows);
            Assert.IsTrue(rows.All(row => !row.Group!.IsExpanded));
            Measure("clear", grid.UnselectAll);
            Check([]);

            InvokeButton((Button)window.FindName("ExpandAllGroupsButton"));
            var scroll = new ResultGridScrollChecks(grid);
            Assert.IsTrue(Cell(rows[0]).Focus());
            DrainLayout();
            if (!copiesOnly)
            {
                PressKey(Key.Down);
                Check([rows[1]]);
                Measure("shift-up", () => PressKey(Key.Up, ModifierKeys.Shift));
                Check([rows[0], rows[1]]);
            }

            // Start both views with one selected file. Ctrl-click a visible
            // neighbour and a distant file after its container has been realized.
            grid.UnselectAll();
            grid.SelectedItem = rows[0];
            DrainLayout();
            Check([rows[0]]);
            ControlClick("ctrl-click-top", rows[1]);
            Check([rows[0], rows[1]]);
            scroll.ScrollToBottom();
            ControlClick("ctrl-click-bottom", rows[^1]);
            Check([rows[0], rows[1], rows[^1]]);
            ControlClick("ctrl-click-remove", rows[^1]);
            Check([rows[0], rows[1]]);
            scroll.CheckScrollBarReturnsToTop();
            Assert.IsTrue(Cell(rows[0]).Focus());
            DrainLayout();
            Measure("ctrl-a-expanded", () => PressKey(Key.A, ModifierKeys.Control));
            Check(rows);
            Assert.IsTrue(rows.All(row => row.Group!.IsExpanded));
            scroll.ScrollToBottom();
            Check(rows);

            DataGridCell Cell(ResultRow row) => VisualChildren<DataGridCell>(grid)
                .Single(c => c.Column == grid.Columns[1] && c.DataContext == row && c.IsVisible);

            void ControlClick(string operation, ResultRow row)
            {
                var cell = Cell(row);
                Measure(operation, () => WithKeyboardState(ModifierKeys.Control, _ => ClickCell(window, cell, MouseButton.Left)));
            }

            void Measure(string operation, Action execute)
            {
                var before = grid.SelectedItems.Count;
                var timing = MeasureGroupGridAction(model, grid, execute, () => grid.SelectedItems.Count - before,
                    requireLayout: false);
                Console.WriteLine($"DF multiselect {fileCount} files, {(copiesOnly ? "copies" : "all")}, {operation}, " +
                    $"{timing}, selected {grid.SelectedItems.Count}.");
            }

            void Check(ResultRow[] expected)
            {
                Assert.HasCount(expected.Length, grid.SelectedItems);
                var selection = expected.ToHashSet();
                Assert.IsTrue(selection.SetEquals(grid.SelectedItems.Cast<ResultRow>()));
                Assert.AreEqual(0, changes);
                Assert.AreEqual(3, model.MarkedCount);
                Assert.IsTrue(original.Marked && copy.Marked && last.Marked);
                Assert.AreEqual(copiesOnly ? 1 : 0, model.HiddenMarks);
                Assert.AreEqual(expected.Length > 0, window.RemoveFromSessionCommand.CanExecute(null));
                Assert.AreEqual(expected.Length > 0, window.AnalyzeInFileScopeCommand.CanExecute(null));
                foreach (var row in VisualChildren<DataGridRow>(grid).Where(r => r.IsVisible))
                    Assert.AreEqual(selection.Contains((ResultRow)row.Item), row.IsSelected);
            }
        });

    [TestMethod]
    [DataRow(10_000)]
    [DataRow(100_000)]
    public Task LargeSelectionOfDistantCopiesSurvivesBothFilterResets(int fileCount) =>
        WpfTestHost.RunAsync((app, _) =>
        {
            // Reproduce the setup from the cancellation test in #126 without
            // starting a removal. The lowest group numbers are last in the grid.
            const int count = 80;
            var files = RemovalPairs(fileCount);
            foreach (var file in files.Where((_, i) => i % 2 == 1).Take(count)) file.Diagnostic = "Retry";
            var model = RemovalTable(files, false);
            model.SelectedKind = ResultKind.Duplicates;
            WaitForFilter(model);
            var window = ShowResults(model, new ThemeService(app), new Preferences { ShowWholeGroups = false });
            var grid = window.Files;
            DrainLayout();
            CheckGroupIndex(grid);
            var copies = model.Rows.Where(row => row.File.Diagnostic == "Retry").ToArray();
            Assert.HasCount(count, copies);
            Assert.AreSame(copies[0], grid.Items[^1]);
            Assert.IsTrue(copies.All(row => !row.Group!.IsExpanded));
            Assert.IsFalse(VisualChildren<DataGridRow>(grid).Any(row => row.IsVisible));
            var marked = new[] { model.Rows[0], copies[0], model.Rows[^1] };
            foreach (var row in marked) row.Marked = true;
            var changes = new List<NotifyCollectionChangedAction>();
            ((INotifyCollectionChanged)grid.Items).CollectionChanged += (_, args) => changes.Add(args.Action);

            // One uninterrupted sequence of API calls, not 80 simulated clicks.
            Measure("add-80", () =>
            {
                foreach (var row in copies) grid.SelectedItems.Add(row);
            });
            CheckSelection();
            Filter("reset-after-add", Reset, fileCount);
            CheckSelection();

            grid.UnselectAll();
            DrainLayout();
            Filter("diagnostics", () => window.KindBox.SelectedValue = ResultKind.Diagnostics, count);
            Assert.IsEmpty(grid.SelectedItems);
            Assert.IsTrue(grid.Items.Cast<ResultRow>().SequenceEqual(copies.Reverse()));
            Measure("select-80", grid.SelectAll);
            CheckSelection();
            Filter("reset-after-select", Reset, fileCount);
            CheckSelection();

            void CheckSelection()
            {
                Assert.HasCount(count, grid.SelectedItems);
                Assert.IsTrue(copies.ToHashSet().SetEquals(grid.SelectedItems.Cast<ResultRow>()));
                Assert.IsTrue(window.RemoveFromSessionCommand.CanExecute(null));
                Assert.AreEqual(3, model.MarkedCount);
                Assert.IsTrue(marked.All(row => row.Marked));
                Assert.AreEqual(grid.Items.Count == count ? 2 : 0, model.HiddenMarks);
                Assert.IsTrue(copies.All(row => !row.Group!.IsExpanded));
            }

            void Measure(string operation, Action execute)
            {
                changes.Clear();
                var timing = MeasureGroupGridAction(model, grid, execute, () => grid.SelectedItems.Count, requireLayout: false);
                Assert.IsEmpty(changes);
                Console.WriteLine($"DF multiselect {fileCount} files, distant, {operation}, {timing}, selected {grid.SelectedItems.Count}.");
            }

            void Reset() => window.ResetFiltersButton.Command.Execute(null);

            void Filter(string operation, Action apply, int expected)
            {
                changes.Clear();
                var clock = new Stopwatch();
                var input = grid.Dispatcher.InvokeAsync(() => (clock.Elapsed, changes.Count, model.IsFiltering), DispatcherPriority.Input);
                clock.Start();
                apply();
                var returned = clock.Elapsed;
                WaitForFilter(model);
                clock.Stop();
                Assert.IsTrue(input.Task.IsCompletedSuccessfully);
                var (elapsed, resets, filtering) = input.Result;
                Assert.IsTrue(filtering);
                Assert.AreEqual(0, resets);
                Assert.AreEqual(NotifyCollectionChangedAction.Reset, changes.Single());
                Assert.AreEqual(expected, grid.Items.Count);
                Console.WriteLine($"DF multiselect {fileCount} files, distant, {operation}, command return {returned.TotalMilliseconds:F1} ms, " +
                    $"first input {elapsed.TotalMilliseconds:F1} ms after {resets} changes, through idle {clock.Elapsed.TotalMilliseconds:F1} ms, " +
                    $"selected {grid.SelectedItems.Count}.");
            }
        });
}
