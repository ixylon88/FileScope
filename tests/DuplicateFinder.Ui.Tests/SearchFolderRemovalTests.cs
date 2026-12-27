using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Threading;
using DuplicateFinder.App;
using DuplicateFinder.App.Services;
using DuplicateFinder.Core.Models;
using FileScope.Ui.Tests;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    [DataRow(10_000)]
    [DataRow(100_000)]
    public Task RemovingAllSearchFoldersClearsSelectionAndCancelKeepsOriginals(int folderCount) =>
        WpfTestHost.RunAsync((_, _) =>
        {
            var settings = FolderRemovalSettings(folderCount);
            var original = settings.Roots.ToArray();
            var dialog = new OptionsWindow(settings);
            dialog.Show();
            DrainLayout();
            var grid = (DataGrid)dialog.FindName("RootsGrid");
            Assert.AreEqual(folderCount, grid.Items.Count);
            Assert.IsFalse(dialog.RemoveFoldersCommand.CanExecute(null));

            // Keep selection and its layout outside the Remove measurement.
            var clock = Stopwatch.StartNew();
            grid.SelectAll();
            DrainLayout();
            var selected = clock.ElapsedMilliseconds;
            Assert.AreEqual(folderCount, grid.SelectedItems.Count);
            Assert.IsTrue(dialog.RemoveFoldersCommand.CanExecute(null));

            var changes = 0;
            ((INotifyCollectionChanged)grid.Items).CollectionChanged += (_, _) => changes++;
            clock.Restart();
            var input = dialog.Dispatcher.InvokeAsync(() => (clock.Elapsed, grid.Items.Count), DispatcherPriority.Input);
            dialog.RemoveFoldersCommand.Execute(null);
            WpfTestHost.PumpUntil(() => input.Task.IsCompleted && dialog.SaveCommand.CanExecute(null), timeoutSeconds: 60);
            Console.WriteLine($"DF remove {folderCount} folders, select all {selected} ms, " +
                $"remove through layout {clock.ElapsedMilliseconds} ms, grid changes {changes}, " +
                $"first input at {input.Result.Elapsed.TotalMilliseconds:F1} ms with {input.Result.Count} rows.");

            // Record the baseline without requiring the dispatcher to keep blocking.
            Assert.IsTrue(changes > 0 && changes <= folderCount, $"Observed {changes} grid changes.");
            Assert.IsEmpty(grid.Items);
            Assert.IsEmpty(grid.SelectedItems);
            Assert.IsFalse(dialog.RemoveFoldersCommand.CanExecute(null));
            Assert.IsTrue(dialog.AddFoldersCommand.CanExecute(null));
            Assert.IsTrue(dialog.SaveCommand.CanExecute(null));
            dialog.CloseCommand.Execute(null);
            Assert.IsFalse(dialog.IsVisible);
            Assert.AreSame(settings, dialog.Result);
            CollectionAssert.AreEqual(original, dialog.Result.Roots);
        });

    [TestMethod]
    [DataRow(10_000)]
    [DataRow(100_000)]
    public Task RemovingSelectedSearchFoldersInSortedViewSavesSurvivorsInOriginalOrder(int folderCount) =>
        WpfTestHost.RunAsync((_, _) =>
        {
            var settings = FolderRemovalSettings(folderCount);
            var middle = folderCount / 2;
            var expected = settings.Roots[1..^1].Where(root => root != settings.Roots[middle]).ToArray();
            expected[0] = expected[0] with { Priority = 23 };
            var dialog = new OptionsWindow(settings);
            var inspect = dialog.Dispatcher.InvokeAsync(() =>
            {
                try
                {
                    var grid = (DataGrid)dialog.FindName("RootsGrid");
                    var rows = grid.Items.Cast<OptionsWindow.RootEditor>().ToArray();
                    rows[1].Priority = "23";
                    grid.Items.SortDescriptions.Add(new SortDescription(nameof(OptionsWindow.RootEditor.Path),
                        ListSortDirection.Descending));
                    Assert.AreSame(rows[^1], grid.Items[0]);
                    grid.SelectedItem = rows[middle];
                    grid.SelectedItems.Add(rows[^1]);
                    grid.SelectedItems.Add(rows[0]);
                    Assert.AreEqual(3, grid.SelectedItems.Count);

                    dialog.RemoveFoldersCommand.Execute(null);
                    WpfTestHost.PumpUntil(() => dialog.SaveCommand.CanExecute(null));
                    Assert.AreEqual(folderCount - 3, grid.Items.Count);
                    Assert.IsEmpty(grid.SelectedItems);
                    Assert.IsFalse(dialog.RemoveFoldersCommand.CanExecute(null));
                    Assert.AreSame(rows[1], grid.Items[^1]);
                    Assert.AreEqual("23", rows[1].Priority);
                    dialog.SaveCommand.Execute(null);
                }
                finally { if (dialog.IsVisible) dialog.Close(); }
            }, DispatcherPriority.ApplicationIdle);
            dialog.ShowDialog();
            inspect.Task.GetAwaiter().GetResult();

            Assert.AreEqual(true, dialog.DialogResult);
            CollectionAssert.AreEqual(expected, dialog.Result.Roots);
            var reopened = new OptionsWindow(dialog.Result);
            var restored = (DataGrid)reopened.FindName("RootsGrid");
            Assert.IsTrue(restored.Items.Cast<OptionsWindow.RootEditor>().Select(row => row.Path)
                .SequenceEqual(expected.Select(root => root.Path)));
            Assert.AreEqual("23", ((OptionsWindow.RootEditor)restored.Items[0]).Priority);
            reopened.Close();
        });

    private static Preferences FolderRemovalSettings(int count) => new()
    {
        Roots = Enumerable.Range(0, count).Select(i => new SearchRoot($@"D:\Archive\{i:D6}", i % 11)).ToArray()
    };
}
