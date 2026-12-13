using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Windows.Controls;
using System.Windows.Threading;
using FileScope.App;
using FileScope.App.ViewModels;
using FileScope.Core.Models;

namespace FileScope.Ui.Tests;

public sealed partial class UiTests
{
    [TestMethod]
    public Task QuickGuideSearchFindsTheFolderAsWellAsTheFileName() => WpfTestHost.RunAsync((_, strings) =>
    {
        using var options = CreateOptions(strings);
        using var vm = CreateMainViewModel(new ImmediateAnalysis(), new EmptyPicker(), strings, options);
        var byName = new FileRowViewModel(@"C:\Downloads\test.txt", strings);
        var byFolder = new FileRowViewModel(@"C:\Downloads\test2\asdf.txt", strings);
        vm.Rows.Add(byName);
        vm.Rows.Add(byFolder);
        vm.Rows.Add(new FileRowViewModel(@"C:\Downloads\other\asdf.txt", strings));
        var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            var grid = (DataGrid)window.FindName("ResultsGrid");
            FilterByText(vm, "TEST");
            CollectionAssert.AreEquivalent(new[] { byName, byFolder }, vm.RowsView.Cast<FileRowViewModel>().ToArray());
            grid.UpdateLayout();
            var folder = VisualTreeQueries.VisualChildren<SearchIndicator>(grid).Single(icon => icon.IsVisible);
            Assert.AreSame(byFolder, folder.DataContext);
            ResultFilterChecks.CheckIndicator(folder, strings, "test");
            Assert.IsNull(byName.MatchHint);
            var name = grid.Columns.Single(column => column.SortMemberPath == "FileName");
            Assert.AreEqual(byFolder.FileName, name.OnCopyingCellClipboardContent(byFolder));
            FilterByText(vm, "test.txt");
            Assert.AreSame(byName, vm.RowsView.Cast<FileRowViewModel>().Single());
            Assert.IsNull(byFolder.MatchHint);
            Assert.IsFalse(VisualTreeQueries.VisualChildren<SearchIndicator>(grid).Any(icon => icon.IsVisible));
            FilterByText(vm, @"test2\AS");
            Assert.AreSame(byFolder, vm.RowsView.Cast<FileRowViewModel>().Single());
            vm.ResetFiltersCommand.Execute(null);
            Assert.IsTrue(vm.Rows.All(row => row.MatchHint == null));
        }
        finally { window.Close(); }
    });

    [TestMethod]
    public Task SearchKeepsTypedSpacesWithoutRefilteringTheSameQuery() => WpfTestHost.RunAsync((_, strings) =>
    {
        using var options = CreateOptions(strings);
        using var vm = CreateMainViewModel(new ImmediateAnalysis(), new EmptyPicker(), strings, options);
        var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            var match = Path.Combine(Path.GetTempPath(), "filter-needle.bin");
            vm.DropFilesCommand.Execute(new[] { match, Path.Combine(Path.GetTempPath(), "other.bin") });
            PumpUntil(() => !vm.IsBusy && vm.Rows.Count == 2);

            var panel = (Grid)window.FindName("FiltersPanel");
            var editor = VisualTreeQueries.VisualChildren<TextBox>(panel).Single(box =>
                box.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path.Path == nameof(vm.SearchText));
            ResultFilterChecks.Check(window, false);
            var width = editor.ActualWidth;
            var resets = 0;
            ((INotifyCollectionChanged)vm.RowsView).CollectionChanged += (_, e) =>
            {
                if (e.Action == NotifyCollectionChangedAction.Reset) resets++;
            };
            editor.Text = "fi";
            editor.Text = "filter";
            editor.Text = "  filter-needle  ";
            Assert.AreEqual("  filter-needle  ", vm.SearchText);
            ResultFilterChecks.Check(window, true);
            Assert.AreEqual(0, resets);
            PumpUntil(() => !vm.IsFiltering);
            Assert.AreEqual(1, resets);
            Assert.AreEqual(1, vm.RowsView.Count);
            Assert.AreEqual(match, ((FileRowViewModel)vm.RowsView.GetItemAt(0)).FullPath);
            ResultFilterChecks.Check(window, true);
            Assert.AreEqual(width, editor.ActualWidth, 1d);

            editor.Text = "filter-needle";
            PumpUntil(() => vm.SearchText == "filter-needle");
            Assert.IsFalse(vm.IsFiltering);
            Assert.AreEqual(1, resets);

            editor.Text = "  ";
            ResultFilterChecks.Check(window, false);
            PumpUntil(() => vm.SearchText == "  " && vm.RowsView.Count == 2);
            Assert.AreEqual(2, resets);
            editor.Text = "filter-needle";
            PumpUntil(() => vm.RowsView.Count == 1);
            vm.ResetFiltersCommand.Execute(null);
            PumpUntil(() => editor.Text.Length == 0 && vm.RowsView.Count == 2);
            ResultFilterChecks.Check(window, false);
            editor.Text = "no-such-result";
            PumpUntil(() => !vm.IsFiltering && vm.ShowNoMatches);
            ResultFilterChecks.Check(window, true);
        }
        finally { window.Close(); }
    });

    [TestMethod]
    public Task TypingDuringAFilterOverFiftyThousandRowsPublishesOnlyTheLastQuery() => WpfTestHost.RunAsync((_, strings) =>
    {
        using var vm = CreateMainViewModel(new ImmediateAnalysis(), new EmptyPicker(), strings, CreateOptions(strings));
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var dispatcher = Dispatcher.CurrentDispatcher;
        var gated = new PausedResultHashes(dispatcher, entered, release);
        var sample = Result(@"C:\filter-test\sample.bin", new AnalysisOptions([ChecksumAlgorithm.SHA256], false));
        const int count = 50_000;
        for (var i = 0; i < count; i++)
        {
            var row = new FileRowViewModel($@"C:\filter-test\row-{i:D5}.bin", strings);
            row.Complete(sample with { FullPath = row.FullPath, Checksums = i == 0 ? gated : sample.Checksums });
            vm.Rows.Add(row);
        }
        var updates = new List<int>();
        ((INotifyCollectionChanged)vm.RowsView).CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset) updates.Add(vm.RowsView.Count);
        };
        var watch = new Stopwatch();
        vm.SearchText = "row-49999";
        try
        {
            PumpUntil(() => entered.IsSet);
            Assert.IsFalse(gated.ReadOnDispatcher);
            var input = dispatcher.InvokeAsync(() =>
            {
                watch.Start();
                vm.SearchText = "absent-from-all-results";
            }, DispatcherPriority.Input);
            PumpUntil(() => input.Task.IsCompleted);
            Assert.AreEqual("absent-from-all-results", vm.SearchText);
            Assert.IsTrue(vm.IsFiltering);
            Assert.IsEmpty(updates);
        }
        finally { release.Set(); }

        PumpUntil(() => !vm.IsFiltering);
        Console.WriteLine($"FileScope filter: {count} rows, no matches, {watch.ElapsedMilliseconds} ms after the last edit (includes debounce).");
        Assert.AreEqual(0, updates.Single());
        Assert.IsTrue(vm.ShowNoMatches);
        FilterByText(vm, "row-49999");
        Assert.AreSame(vm.Rows[^1], vm.RowsView.GetItemAt(0));
    });

    private static void FilterByText(MainViewModel vm, string query)
    {
        vm.SearchText = query;
        PumpUntil(() => !vm.IsFiltering);
    }
}
