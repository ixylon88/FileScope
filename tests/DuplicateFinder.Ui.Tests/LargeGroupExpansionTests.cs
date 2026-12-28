using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;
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
    public Task LargeGroupExpansionAndCollapseRespectTheCurrentView(int fileCount, bool filtered) =>
        WpfTestHost.RunAsync((app, _) =>
        {
            var model = ExpansionTable(fileCount, filtered);

            // Odd groups have one matching copy. Leave excluded groups in both
            // states so that a command applied to the entire session would fail.
            var headers = model.Rows.Select(row => row.Group!).Distinct().ToArray();
            var singles = headers.Single(header => header.Number == 0);
            var hidden = headers.Where(header => filtered && header.Number > 0 && header.Number % 2 == 0).ToArray();
            foreach (var header in hidden) header.IsExpanded = header.Number % 4 == 0;
            var marked = model.Rows[1];
            var original = model.Rows[2];
            var single = model.Rows[^2];
            marked.Marked = original.Marked = single.Marked = true;

            var window = ShowResults(model, new ThemeService(app), new Preferences { ShowWholeGroups = false });
            window.Height = 570;
            var grid = (DataGrid)window.FindName("Files");
            var selected = model.Rows[^3];
            grid.SelectedItem = selected;
            DrainLayout();

            var rows = grid.Items.Cast<ResultRow>().ToArray();
            var groups = CheckGroupIndex(grid);
            var duplicates = groups.Where(group => ((ResultGroup)group.Name).Number > 0).ToArray();
            Assert.AreEqual(fileCount, model.Rows.Count);
            Assert.AreSame(selected, grid.SelectedItem);
            Assert.AreEqual(filtered ? fileCount / 4 + 1 : fileCount, rows.Length);
            Assert.AreEqual(filtered ? fileCount / 4 : fileCount / 2 - 1, duplicates.Length);
            Assert.IsTrue(duplicates.All(group => group.ItemCount == (filtered ? 1 : 2)));
            Assert.AreSame(singles, groups[^1].Name);
            Assert.AreSame(marked.Group, duplicates[^1].Name);
            Assert.IsFalse(duplicates.Any(group => ((ResultGroup)group.Name).IsExpanded));

            var gridChanges = 0;
            ((INotifyCollectionChanged)grid.Items).CollectionChanged += (_, _) => gridChanges++;
            var headerChanges = 0;
            PropertyChangedEventHandler countChanges = (_, e) =>
            {
                if (e.PropertyName == nameof(ResultGroup.IsExpanded)) headerChanges++;
            };
            foreach (var header in headers) header.PropertyChanged += countChanges;

            CheckCommand((Button)window.FindName("ExpandAllGroupsButton"), expanded: true);
            CheckCommand((Button)window.FindName("CollapseAllGroupsButton"), expanded: false);

            void CheckCommand(Button button, bool expanded)
            {
                // Set singles to the opposite state before each measurement.
                singles.IsExpanded = !expanded;
                DrainLayout();
                Assert.IsTrue(button.IsEnabled);
                Assert.IsFalse(VisualChildren<Expander>(grid).Any(e => e.DataContext == duplicates[^1]));
                headerChanges = 0;
                var timing = MeasureGroupGridAction(model, grid, () => button.Command.Execute(button.CommandParameter),
                    () => headerChanges, requireLayout: true);
                Console.WriteLine($"DF {(expanded ? "expand" : "collapse")} {fileCount} files, filtered {filtered}, " +
                    $"{duplicates.Length} groups, {timing}, header changes {headerChanges}, grid changes {gridChanges}.");

                Assert.AreEqual(duplicates.Length, headerChanges);
                Assert.AreEqual(0, gridChanges);
                Assert.IsTrue(duplicates.All(group => ((ResultGroup)group.Name).IsExpanded == expanded));
                Assert.IsTrue(hidden.All(header => header.IsExpanded == (header.Number % 4 == 0)));
                Assert.AreEqual(!expanded, singles.IsExpanded);
                Assert.IsTrue(grid.Items.Cast<ResultRow>().SequenceEqual(rows));
                Assert.AreSame(selected, grid.SelectedItem);
                Assert.HasCount(1, grid.SelectedItems);
                Assert.IsTrue(marked.Marked && original.Marked && single.Marked && !selected.Marked);
                Assert.AreEqual(3, model.MarkedCount);
                Assert.AreEqual(filtered ? 1 : 0, model.HiddenMarks);

                var first = ShowGroupHeader(grid, duplicates[0]);
                CheckGroupState(first, expanded);
                if (expanded) CheckGroupRows(first, duplicates[0]);
                Assert.IsTrue(VisualChildren<GroupItem>(grid).Count() < duplicates.Length / 2);
                Assert.IsTrue(VisualChildren<DataGridRow>(grid).Count() < rows.Length / 2);
            }
        });

    private static CollectionViewGroup[] CheckGroupIndex(DataGrid grid)
    {
        var blocks = grid.Items.Groups.Cast<CollectionViewGroup>().ToArray();
        Assert.IsTrue(blocks.Length is > 1 and <= 512);
        foreach (var block in blocks)
        {
            Assert.IsFalse(block.IsBottomLevel);
            Assert.IsTrue(block.Items.Count is > 0 and <= 512);
            Assert.AreEqual(block.Items.Cast<CollectionViewGroup>().Sum(group => group.ItemCount), block.ItemCount);
        }
        var groups = blocks.SelectMany(block => block.Items.Cast<CollectionViewGroup>()).ToArray();
        Assert.IsTrue(groups.All(group => group.IsBottomLevel && group.ItemCount == group.Items.Count));
        Assert.IsTrue(groups.SelectMany(group => group.Items).SequenceEqual(grid.Items.Cast<object>()));
        Assert.IsTrue(groups.SequenceEqual(((ResultListView)grid.ItemsSource).FileGroups));
        return groups;
    }

    [TestMethod]
    [DataRow(10_000)]
    [DataRow(100_000)]
    public Task FilteringPublishesGroupBlocksOnlyAfterPreparation(int fileCount) =>
        WpfTestHost.RunAsync((app, _) =>
        {
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var hashes = new PausedResultHashes(Dispatcher.CurrentDispatcher, entered, release);
            var files = ExpansionFiles(fileCount);
            // The archive row halfway through display order misses the path
            // match, so the worker pauses after preparing several blocks.
            files[fileCount / 2].Hashes = hashes;
            var model = new ResultsViewModel();
            var load = model.ReplaceAsync(files, CancellationToken.None);
            WpfTestHost.PumpUntil(() => load.IsCompleted, timeoutSeconds: 60);
            load.GetAwaiter().GetResult();
            var window = ShowResults(model, new ThemeService(app), new Preferences { ShowWholeGroups = false });
            var grid = (DataGrid)window.FindName("Files");
            var roots = grid.Items.Groups;
            var selected = model.Rows[1];
            selected.Marked = true;
            grid.SelectedItem = selected;
            DrainLayout();

            try
            {
                model.SearchText = "subset";
                WpfTestHost.PumpUntil(() => entered.IsSet);
                Assert.IsFalse(hashes.ReadOnDispatcher);
                WpfTestHost.CheckAtInputPriority(() =>
                {
                    Assert.IsTrue(model.IsFiltering);
                    Assert.AreSame(roots, grid.Items.Groups);
                    Assert.AreEqual(fileCount, grid.Items.Count);
                    Assert.AreSame(selected, grid.SelectedItem);
                    Assert.IsTrue(selected.Marked);
                });
            }
            finally { release.Set(); }

            WpfTestHost.PumpUntil(() => !model.IsFiltering, timeoutSeconds: 60);
            Assert.AreEqual(fileCount / 4 + 1, grid.Items.Count);
            Assert.AreSame(selected, grid.SelectedItem);
            Assert.IsTrue(selected.Marked);
            CheckGroupIndex(grid);
        });

    [TestMethod]
    public Task KeyboardAndSessionRemovalCrossGroupBlocks() => WpfTestHost.RunAsync((app, _) =>
    {
        // Group 512 is the last header in the first block, just above 511.
        var model = ExpansionTable(1_028, filtered: false);
        var window = ShowResults(model, new ThemeService(app));
        window.Height = 570;
        var grid = (DataGrid)window.FindName("Files");
        DrainLayout();
        var groups = CheckGroupIndex(grid);
        var boundary = ((CollectionViewGroup)grid.Items.Groups[0]).Items.Count;
        var previous = groups[boundary - 1];
        var next = groups[boundary];
        new ResultGridScrollChecks(grid).CheckWheelRoundTripFromTop();
        var header = ShowGroupHeader(grid, previous);
        Assert.IsTrue(GroupChevron(header).Header.Focus());
        PressKey(Key.Down);
        Assert.AreSame(next, Assert.IsInstanceOfType<FrameworkElement>(Keyboard.FocusedElement).DataContext);
        PressKey(Key.Up);
        Assert.AreSame(previous, Assert.IsInstanceOfType<FrameworkElement>(Keyboard.FocusedElement).DataContext);

        var survivor = (ResultRow)previous.Items[0];
        model.RemoveFromSession([(ResultRow)previous.Items[1]]);
        DrainLayout();
        var remaining = CheckGroupIndex(grid);
        Assert.AreSame(next, remaining[boundary - 1]);
        Assert.AreEqual(0, survivor.CurrentGroup);
        Assert.IsTrue(remaining[^1].Items.Contains(survivor));
        Assert.IsFalse(remaining.Contains(previous));
    });

    [TestMethod]
    public Task MarkedGroupIndexRestoresAnEmptyBlockAndPreservesTheNextSelection() => WpfTestHost.RunAsync((app, _) =>
    {
        // Only group 1024 occupies the first block. The following block is full.
        var model = ExpansionTable(2_050, filtered: false);
        for (var index = 0; index < model.Rows.Count - 2; index += 2) model.Rows[index].Marked = true;
        var window = ShowResults(model, new ThemeService(app));
        var grid = (DataGrid)window.FindName("Files");
        model.SelectedKind = ResultKind.MarkedGroups;
        WaitForFilter(model);
        var groups = CheckGroupIndex(grid);
        var original = (ResultRow)groups[0].Items[0];
        var selected = groups[1].Items[0];
        grid.SelectedItem = selected;
        Assert.AreEqual(1_024, original.CurrentGroup);
        Assert.HasCount(3, grid.Items.Groups);

        original.Marked = false;
        DrainLayout();
        Assert.HasCount(2, grid.Items.Groups);
        Assert.AreSame(groups[1], CheckGroupIndex(grid)[0]);
        Assert.AreSame(selected, grid.SelectedItem);

        original.Marked = true;
        DrainLayout();
        Assert.HasCount(3, grid.Items.Groups);
        var restored = CheckGroupIndex(grid);
        Assert.AreSame(original, restored[0].Items[0]);
        Assert.AreSame(groups[1], restored[1]);
        Assert.AreSame(selected, grid.SelectedItem);
        Assert.AreEqual(1_024, model.MarkedCount);
    });

    private enum GroupPosition { Top, Middle, Bottom }

    [TestMethod]
    [DataRow(10_000)]
    [DataRow(100_000)]
    public Task LargeGroupCommandsPreserveSelectionAcrossScrollPositions(int fileCount) =>
        WpfTestHost.RunAsync((app, _) =>
        {
            var model = ExpansionTable(fileCount, filtered: false);
            var window = ShowResults(model, new ThemeService(app), new Preferences { ShowWholeGroups = false });
            window.Height = 570;
            var grid = (DataGrid)window.FindName("Files");
            var expand = (Button)window.FindName("ExpandAllGroupsButton");
            var collapse = (Button)window.FindName("CollapseAllGroupsButton");
            DrainLayout();
            var viewer = (ScrollViewer)grid.Template.FindName("DG_ScrollViewer", grid);
            var viewport = (ScrollContentPresenter)viewer.Template.FindName("PART_ScrollContentPresenter", viewer);
            var rows = grid.Items.Cast<ResultRow>().ToArray();
            var groups = rows.Select(row => row.Group!).Distinct().Where(group => group.Number > 0).ToArray();
            Assert.AreEqual(fileCount, rows.Length);
            Assert.AreEqual(fileCount / 2 - 1, groups.Length);
            var singles = rows[^1].Group!;
            Assert.AreEqual(0, singles.Number);
            rows[1].Marked = rows[^4].Marked = rows[^1].Marked = true;
            var gridChanges = 0;
            ((INotifyCollectionChanged)grid.Items).CollectionChanged += (_, _) => gridChanges++;
            var headerChanges = 0;
            PropertyChangedEventHandler countChanges = (_, e) =>
            {
                if (e.PropertyName == nameof(ResultGroup.IsExpanded)) headerChanges++;
            };
            foreach (var group in groups) group.PropertyChanged += countChanges;

            var selection = new HashSet<ResultRow> { rows[0] };
            grid.SelectedItem = rows[0];
            CheckPositions();

            // Bound the individual additions. A long loop over distant rows can
            // dominate a run before the first expansion command is measured.
            MoveTo(GroupPosition.Top);
            InvokeButton(expand);
            Assert.IsTrue(VisualChildren<DataGridRow>(grid).Any(row => row.Item == rows[1] && row.IsVisible));
            Assert.IsFalse(VisualChildren<DataGridRow>(grid).Any(row => row.Item == rows[^3]));
            MeasureSelection("add-near", () => grid.SelectedItems.Add(rows[1]));
            selection.Add(rows[1]);
            CheckSelection();
            MeasureSelection("add-far", () => grid.SelectedItems.Add(rows[^3]));
            selection.Add(rows[^3]);
            CheckSelection();
            InvokeButton(collapse);
            CheckPositions();

            // Guard against restoring a flat list of tens of thousands of
            // headers before exercising full selection on both data sets.
            CheckGroupIndex(grid);
            grid.UnselectAll();
            MoveTo(GroupPosition.Top);
            MeasureSelection("all-collapsed", grid.SelectAll);
            selection.UnionWith(rows);
            CheckSelection();
            CheckPositions();

            // Repeat the same selection with the groups already open. Keep
            // selection and scroll setup outside the command measurements.
            grid.UnselectAll();
            MoveTo(GroupPosition.Top);
            InvokeButton(expand);
            MeasureSelection("all-expanded", grid.SelectAll);
            CheckSelection();
            CheckCommand(GroupPosition.Top, expanded: false);

            void CheckPositions()
            {
                foreach (var position in Enum.GetValues<GroupPosition>())
                {
                    CheckCommand(position, expanded: true);
                    CheckCommand(position, expanded: false);
                }
            }

            void MoveTo(GroupPosition position)
            {
                if (position == GroupPosition.Top) viewer.ScrollToTop();
                else if (position == GroupPosition.Bottom) viewer.ScrollToBottom();
                else viewer.ScrollToVerticalOffset(viewer.ScrollableHeight / 2);
                DrainLayout();
                Assert.IsTrue(viewer.ScrollableHeight > 0);
                if (position == GroupPosition.Top) Assert.AreEqual(0d, viewer.VerticalOffset);
                else if (position == GroupPosition.Bottom) Assert.IsTrue(viewer.VerticalOffset > viewer.ScrollableHeight / 2);
                else Assert.IsTrue(viewer.VerticalOffset > 0 && viewer.VerticalOffset < viewer.ScrollableHeight);
            }

            void MeasureSelection(string operation, Action select)
            {
                var before = grid.SelectedItems.Count;
                var timing = MeasureGroupGridAction(model, grid, select, () => grid.SelectedItems.Count - before,
                    requireLayout: false);
                Console.WriteLine($"DF selection {fileCount} files, {operation}, {timing}, selected {grid.SelectedItems.Count}.");
            }

            void CheckSelection()
            {
                Assert.HasCount(selection.Count, grid.SelectedItems);
                Assert.IsTrue(selection.SetEquals(grid.SelectedItems.Cast<ResultRow>()));
                Assert.AreEqual(3, model.MarkedCount);
                Assert.IsTrue(rows[1].Marked && rows[^4].Marked && rows[^1].Marked);
                Assert.AreEqual(0, model.HiddenMarks);
                Assert.IsFalse(singles.IsExpanded);
                Assert.AreEqual(0, gridChanges);
            }

            void CheckCommand(GroupPosition position, bool expanded)
            {
                var scroll = Stopwatch.StartNew();
                MoveTo(position);
                scroll.Stop();
                CheckSelection();
                var button = expanded ? expand : collapse;
                Assert.IsTrue(button.IsEnabled);
                var before = VisibleGroup();
                CheckGroupState(before, !expanded);
                var number = ((ResultGroup)((CollectionViewGroup)before.DataContext).Name).Number;
                headerChanges = 0;
                var timing = MeasureGroupGridAction(model, grid, () => button.Command.Execute(button.CommandParameter),
                    () => headerChanges, requireLayout: true);
                Console.WriteLine($"DF {(expanded ? "expand" : "collapse")} {fileCount} files, selected {selection.Count}, " +
                    $"{position} group {number}, {timing}, header changes {headerChanges}, grid changes {gridChanges}. " +
                    $"Scroll setup {scroll.Elapsed.TotalMilliseconds:F1} ms.");

                Assert.AreEqual(groups.Length, headerChanges);
                Assert.IsTrue(groups.All(group => group.IsExpanded == expanded));
                CheckSelection();
                CheckGroupState(VisibleGroup(), expanded);
                foreach (var row in VisualChildren<DataGridRow>(grid).Where(row => row.IsVisible))
                {
                    Assert.AreEqual(selection.Contains((ResultRow)row.Item), row.IsSelected);
                    Assert.AreSame(row, grid.ItemContainerGenerator.ContainerFromIndex(grid.Items.IndexOf(row.Item)));
                }
                Assert.IsTrue(VisualChildren<GroupItem>(grid).Count() < groups.Length / 2);
                Assert.IsTrue(VisualChildren<DataGridRow>(grid).Count() < rows.Length / 2);
            }

            Expander VisibleGroup() => VisualChildren<Expander>(grid).First(item =>
            {
                if (!item.IsVisible || item.DataContext is not CollectionViewGroup { Name: ResultGroup { Number: > 0 } })
                    return false;
                var bounds = item.TransformToAncestor(viewport).TransformBounds(new Rect(item.RenderSize));
                return bounds.Bottom > 0 && bounds.Top < viewport.ActualHeight;
            });
        });

    private static string MeasureGroupGridAction(ResultsViewModel model, DataGrid grid, Action execute,
        Func<int> changes, bool requireLayout)
    {
        var clock = new Stopwatch();
        TimeSpan? lastLayout = null;
        void OnLayout(object? sender, EventArgs args) => lastLayout = clock.Elapsed;

        grid.LayoutUpdated += OnLayout;
        try
        {
            // Call the bound command directly. Button automation also drains layout.
            var input = grid.Dispatcher.InvokeAsync(() => (clock.Elapsed, Changes: changes()), DispatcherPriority.Input);
            clock.Start();
            execute();
            var returned = clock.Elapsed;
            WpfTestHost.PumpUntil(() => !model.IsBusy, timeoutSeconds: 60);
            clock.Stop();
            Assert.IsTrue(input.Task.IsCompletedSuccessfully);
            if (requireLayout) Assert.IsNotNull(lastLayout, "A visible group must take part in WPF layout.");
            var layout = lastLayout is { } time ? $"{time.TotalMilliseconds:F1} ms" : "none";
            return $"command return {returned.TotalMilliseconds:F1} ms, " +
                $"first input {input.Result.Elapsed.TotalMilliseconds:F1} ms after {input.Result.Changes} changes, " +
                $"last layout {layout}, through idle {clock.Elapsed.TotalMilliseconds:F1} ms";
        }
        finally { grid.LayoutUpdated -= OnLayout; }
    }

    private static ResultsViewModel ExpansionTable(int fileCount, bool filtered)
    {
        var model = new ResultsViewModel();
        if (filtered) model.Filter("subset", ResultKind.AllFiles, SignatureFilter.All);
        var load = model.ReplaceAsync(ExpansionFiles(fileCount), CancellationToken.None);
        WpfTestHost.PumpUntil(() => load.IsCompleted, timeoutSeconds: 60);
        load.GetAwaiter().GetResult();
        return model;
    }

    private static FoundFile[] ExpansionFiles(int fileCount)
    {
        var files = new FoundFile[fileCount];
        for (var i = 0; i < fileCount - 2; i += 2)
        {
            var number = i / 2 + 1;
            var folder = number % 2 == 1 ? "subset" : "other";
            files[i] = Copy($@"C:\Archive\{number:D6}.bin", number, 10);
            files[i + 1] = Copy($@"D:\Copies\{folder}\{number:D6}.bin", number, 1);
        }
        files[^2] = Copy(@"D:\Copies\subset\single.bin", 0, 1);
        files[^1] = Copy(@"C:\Archive\other.bin", 0, 10);
        return files;
    }
}
