using System.Collections.Specialized;
using System.IO;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;
using DuplicateFinder.Core.Services;
using FileScope.Ui.Tests;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    public Task LastCopyWarningUsesConfirmedMissingPathsAcrossFiltersAndRetries() => WpfTestHost.RunAsync((_, _) =>
    {
        Directory.CreateDirectory(_settingsFolder);
        var a = FileAt(Path.Combine(_settingsFolder, "a.bin"), 1);
        var b = FileAt(Path.Combine(_settingsFolder, "b.bin"), 1);
        File.WriteAllText(a.Path, "copy");
        File.Copy(a.Path, b.Path);
        var model = new ResultsViewModel();
        model.Replace([a, b]);
        var first = model.Rows[0];
        var second = model.Rows[1];
        second.Marked = true;
        File.Delete(b.Path);
        var failed = new CleanupService(new RecordingRecycleBin()).Execute(model.Manual());
        Assert.AreEqual(b.Path, failed.Single().NotFound?.Path);
        model.RemoveMoved(failed);
        Assert.AreEqual(0, model.LastCopiesSelected(), "Only the missing file is marked.");

        second.Marked = false;
        first.Marked = true;
        model.SearchText = "a.bin";
        Assert.AreEqual(1, model.LastCopiesSelected());
        model.RemoveMoved([new(b, false, "Access denied on retry")]);
        Assert.AreEqual(1, model.LastCopiesSelected());

        File.Copy(a.Path, b.Path);
        model.Replace([a, b]);
        model.Rows[0].Marked = true;
        Assert.AreEqual(0, model.LastCopiesSelected(), "A new scan starts with its own file evidence.");
    });

    [TestMethod]
    public Task MissingKeeperAndMissingStreamAffectOnlyTheDiagnosedFilePath() => WpfTestHost.RunAsync((_, _) =>
    {
        var a = FileAt("A.bin", 1);
        var b = FileAt("B.bin", 9);
        var model = new ResultsViewModel();
        model.Replace([a, b]);
        model.Rows[0].Marked = true;
        model.RemoveMoved([new(a, false, "missing stream") { NotFound = new(b.Path + ":notes", false) }]);
        Assert.AreEqual(0, model.LastCopiesSelected());
        model.RemoveMoved([new(a, false, "unidentified missing path") { NotFound = new(null, false) }]);
        Assert.AreEqual(0, model.LastCopiesSelected());
        model.RemoveMoved([new(a, false, "missing keeper") { NotFound = new(b.Path, false) }]);
        Assert.AreEqual(1, model.LastCopiesSelected());
        model.Rows[0].Marked = false;
        model.Rows[1].Marked = true;
        Assert.AreEqual(0, model.LastCopiesSelected());
    });

    [TestMethod]
    public Task LargeRecycleResultAcceptsInputBetweenBatches() => WpfTestHost.RunAsync((app, _) =>
    {
        var model = new ResultsViewModel();
        var files = Enumerable.Range(0, 1_000).Select(i => new FoundFile($"file-{i:D4}.bin", new("search", 1))).ToArray();
        model.Replace(files);
        var window = ShowResults(model, new ThemeService(app));
        var countAtInput = -1;
        var input = window.Dispatcher.InvokeAsync(() => countAtInput = model.VisibleCount, DispatcherPriority.Input);
        var apply = window.ApplyRecycleResultsAsync(files.Select(file => new RecycleResult(file, true, null)).ToArray());
        WpfTestHost.PumpUntil(() => input.Task.IsCompleted && apply.IsCompleted);
        apply.GetAwaiter().GetResult();
        Assert.IsTrue(countAtInput > 0 && countAtInput < files.Length);
        Assert.AreEqual(0, model.VisibleCount);
        Assert.IsEmpty(model.Rows);
    });

    [TestMethod]
    public Task RecyclingOneFileUpdatesItsGroupInPlaceAndKeepsTheUnrelatedSelection() => WpfTestHost.RunAsync((app, _) =>
    {
        var model = new ResultsViewModel();
        var moved = FileAt("move.bin", 1);
        var survivor = FileAt("middle.bin", 1);
        var keep = FileAt("keep.bin", 1);
        var peer = FileAt("peer.bin", 1);
        keep.Group = peer.Group = keep.Variant = peer.Variant = 2;
        var singles = Enumerable.Range(0, 12_000).Select(i => new FoundFile($"original-{i:D5}.bin", moved.Root));
        model.Replace([moved, keep, survivor, peer, .. singles]);
        var window = ShowResults(model, new ThemeService(app));
        var grid = (DataGrid)window.FindName("Files");
        var view = model.View;
        var group = view.Groups.Cast<CollectionViewGroup>().First();
        ((ResultGroup)group.Name).IsExpanded = true;
        var selected = model.Rows[1];
        grid.SelectedItem = selected;
        selected.Marked = model.Rows[0].Marked = true;
        var resets = 0;
        ((INotifyCollectionChanged)view).CollectionChanged += (_, args) =>
        {
            if (args.Action == NotifyCollectionChangedAction.Reset) resets++;
        };

        model.RemoveMoved([new(moved, true, null)]);
        Assert.AreSame(view, model.View);
        Assert.AreEqual(0, resets);
        Assert.AreSame(group, view.Groups[0]);
        Assert.IsTrue(((ResultGroup)group.Name).IsExpanded);
        Assert.AreSame(selected, grid.SelectedItem);
        Assert.AreEqual(1, model.MarkedCount);
        Assert.AreEqual(12_003, model.VisibleCount);
        var singleGroup = (CollectionViewGroup)view.Groups[1];
        Assert.AreSame(survivor, ((ResultRow)singleGroup.Items[0]).File);

        model.SelectedKind = ResultKind.Duplicates;
        CollectionAssert.AreEqual(new[] { keep, peer }, view.Cast<ResultRow>().Select(row => row.File).ToArray());
        model.SelectedKind = ResultKind.Singles;
        Assert.AreEqual(12_001, model.VisibleCount);
        Assert.AreSame(survivor, ((ResultRow)view.GetItemAt(0)).File);
    });
}
