using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Data;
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
            var model = new ResultsViewModel();
            if (filtered) model.Filter("subset", ResultKind.AllFiles, SignatureFilter.All);
            var load = model.ReplaceAsync(ExpansionFiles(fileCount), CancellationToken.None);
            WpfTestHost.PumpUntil(() => load.IsCompleted, timeoutSeconds: 60);
            load.GetAwaiter().GetResult();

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
            var groups = grid.Items.Groups.Cast<CollectionViewGroup>().ToArray();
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
                var clock = new Stopwatch();
                TimeSpan? lastLayout = null;
                void OnLayout(object? sender, EventArgs args) => lastLayout = clock.Elapsed;

                grid.LayoutUpdated += OnLayout;
                try
                {
                    // Measure the bound command directly. Button automation also drains layout.
                    var input = grid.Dispatcher.InvokeAsync(() => (clock.Elapsed, Changes: headerChanges),
                        DispatcherPriority.Input);
                    clock.Start();
                    button.Command.Execute(button.CommandParameter);
                    var returned = clock.Elapsed;
                    WpfTestHost.PumpUntil(() => !model.IsBusy, timeoutSeconds: 60);
                    clock.Stop();
                    Assert.IsTrue(input.Task.IsCompletedSuccessfully);
                    Assert.IsNotNull(lastLayout, "A visible group must take part in WPF layout.");
                    Console.WriteLine($"DF {(expanded ? "expand" : "collapse")} {fileCount} files, filtered {filtered}, " +
                        $"{duplicates.Length} groups, command return {returned.TotalMilliseconds:F1} ms, " +
                        $"first input {input.Result.Elapsed.TotalMilliseconds:F1} ms after {input.Result.Changes} changes, " +
                        $"last layout {lastLayout.Value.TotalMilliseconds:F1} ms, through idle {clock.Elapsed.TotalMilliseconds:F1} ms, " +
                        $"header changes {headerChanges}, grid changes {gridChanges}.");
                }
                finally { grid.LayoutUpdated -= OnLayout; }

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
