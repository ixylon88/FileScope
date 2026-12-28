using System.Collections.Specialized;
using System.IO;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;
using DuplicateFinder.Core.Files;
using FileScope.Core.Files;
using DuplicateFinder.Core.Services;
using FileScope.Ui.Tests;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    [DataRow(false, DisplayName = "The other copy was replaced with different bytes of the same length")]
    [DataRow(true, DisplayName = "The other copy was moved but the shell confirmation was lost")]
    public Task LastCopyWarningSurvivesAChangedFileOrAnUnconfirmedTransfer(bool lostConfirmation) => WpfTestHost.RunAsync((_, _) =>
    {
        Directory.CreateDirectory(_settingsFolder);
        var a = FileAt(Path.Combine(_settingsFolder, "a.bin"), 1);
        var b = FileAt(Path.Combine(_settingsFolder, "b.bin"), 1);
        var facts = new WindowsFileFacts();
        foreach (var file in new[] { a, b })
        {
            File.WriteAllText(file.Path, "same");
            file.Stamp = facts.ReadMetadata(file.Path);
        }
        var model = new ResultsViewModel();
        model.Replace([a, b]);
        model.Rows[1].Marked = true;
        var bin = new RecordingRecycleBin();
        if (lostConfirmation)
        {
            bin.AfterRecycle = () => { File.Move(b.Path, b.Path + ".bin"); throw new IOException("No confirmation"); };
        }
        else
        {
            var replacement = b.Path + ".new";
            File.WriteAllText(replacement, "edit");
            File.Move(replacement, b.Path, overwrite: true);
        }

        using var journal = new FileOperationJournal(Path.Combine(_settingsFolder, "journal"));
        var failed = new CleanupService(bin).Execute(model.Manual(), journal, null, CancellationToken.None).Single();
        Assert.IsFalse(failed.Moved);
        Assert.AreEqual(lostConfirmation, failed.Unconfirmed);
        if (!lostConfirmation) Assert.Contains(b.Path, failed.ChangedCopies);
        model.RemoveMoved([failed]);
        model.RemoveMoved([new(b, false, "Later attempt was refused")]);
        model.Rows[1].Marked = false;
        model.Rows[0].Marked = true;
        model.Filter("a.bin", ResultKind.AllFiles, SignatureFilter.All);
        Assert.AreEqual(1, model.LastCopiesSelected());
        Assert.HasCount(1, model.Manual());
        Assert.AreEqual("same", File.ReadAllText(a.Path));

        if (lostConfirmation)
        {
            model.Rows[1].Marked = true;
            model.Rows[0].Marked = false;
            model.RemoveMoved([new(a, false, "missing") { NotFound = new(a.Path, false) }]);
            Assert.AreEqual(1, model.LastCopiesSelected(), "The unconfirmed copy might itself still be selectable.");
        }
    });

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
    public Task LargeRecycleResultAcceptsInputBeforePublishingOnce() => WpfTestHost.RunAsync((app, _) =>
    {
        var model = new ResultsViewModel();
        var files = Enumerable.Range(0, 1_000).Select(i => new FoundFile($"file-{i:D4}.bin", new("search", 1))).ToArray();
        model.Replace(files);
        var window = ShowResults(model, new ThemeService(app));
        var changes = new List<NotifyCollectionChangedAction>();
        ((INotifyCollectionChanged)model.View).CollectionChanged += (_, args) => changes.Add(args.Action);
        var countAtInput = -1;
        var input = window.Dispatcher.InvokeAsync(() => countAtInput = model.VisibleCount, DispatcherPriority.Input);
        var apply = window.ApplyRecycleResultsAsync(files.Select(file => new RecycleResult(file, true, null)).ToArray());
        WpfTestHost.PumpUntil(() => input.Task.IsCompleted && apply.IsCompleted);
        apply.GetAwaiter().GetResult();
        Assert.AreEqual(files.Length, countAtInput);
        Assert.AreEqual(NotifyCollectionChangedAction.Reset, changes.Single());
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
        WaitForFilter(model);
        CollectionAssert.AreEqual(new[] { keep, peer }, view.Cast<ResultRow>().Select(row => row.File).ToArray());
        model.SelectedKind = ResultKind.Singles;
        WaitForFilter(model);
        Assert.AreEqual(12_001, model.VisibleCount);
        Assert.AreSame(survivor, ((ResultRow)view.GetItemAt(0)).File);
    });
}
