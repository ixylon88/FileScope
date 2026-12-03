using System.Collections;
using System.Collections.Specialized;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;
using FileScope.Core.Models;
using FileScope.Ui.Tests;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    [DataRow(false, DisplayName = "A later edit supersedes a running text filter")]
    [DataRow(true, DisplayName = "A running text filter cannot restore a recycled row")]
    public Task TypingFiltersOnceInTheBackgroundAndOnlyPublishesTheLatestResults(bool removeMatch) => WpfTestHost.RunAsync((app, _) =>
    {
        var model = new ResultsViewModel();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var dispatcher = Dispatcher.CurrentDispatcher;
        var hashes = new PausedResultHashes(dispatcher, entered, release);
        var first = FileAt("keep-first.bin", 1);
        first.Hashes = hashes;
        model.Replace([first, FileAt("show-second.bin", 1)]);
        model.Rows[1].Marked = true;
        var window = ShowResults(model, new ThemeService(app));
        var editor = (TextBox)window.FindName("FilterBox");
        var updates = new List<string>();
        ((INotifyCollectionChanged)model.View).CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset) updates.Add(model.SearchText);
        };

        try
        {
            editor.Text = "s";
            editor.Text = "sh";
            editor.Text = "show";
            Assert.IsTrue(model.IsFiltering);
            Assert.IsFalse(window.CleanCommand.CanExecute(null));
            Assert.IsEmpty(updates);
            WpfTestHost.PumpUntil(() => entered.IsSet);
            Assert.IsFalse(hashes.ReadOnDispatcher);
            if (removeMatch) model.RemoveMoved([new(model.Rows[1].File, true, null)]);
            else editor.Text = "show-second";
            Assert.AreEqual(removeMatch ? 1 : 2, model.VisibleCount);
        }
        finally { release.Set(); }

        WpfTestHost.PumpUntil(() => !model.IsFiltering);
        Assert.AreEqual(removeMatch ? "show" : "show-second", updates.Single());
        Assert.AreEqual(removeMatch ? 0 : 1, model.VisibleCount);
        if (!removeMatch) Assert.AreSame(model.Rows[1], model.View.GetItemAt(0));
        Assert.AreEqual(removeMatch ? 0 : 1, model.MarkedCount);
        Assert.IsTrue(window.CleanCommand.CanExecute(null));
    });

    [TestMethod]
    [DataRow(false, DisplayName = "Publish a large table with the latest filter")]
    [DataRow(true, DisplayName = "Cancel before publishing and preserve the previous table")]
    public Task LargeResultTableIsPreparedWhileTheWindowAcceptsInput(bool cancel) => WpfTestHost.RunAsync((app, _) =>
    {
        var model = new ResultsViewModel();
        model.Replace([FileAt(@"C:\original.bin", 1)]);
        model.SearchText = "original";
        var previous = model.Rows.Single();
        previous.Marked = true;
        var previousView = model.View;
        var scanner = new FinishingScanner();
        var window = ShowResults(model, new ThemeService(app), new Preferences { Roots = [previous.File.Root] }, scanner: scanner);
        var grid = (DataGrid)window.FindName("Files");
        grid.SelectedItem = previous;

        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var root = new SearchRoot(@"C:\scan", 1);
        var singles = Enumerable.Range(0, 12_000).Reverse().Select(i => new FoundFile($@"C:\scan\{i:D5}.bin", root)).ToArray();
        var lower = FileAt(@"C:\copy.bin", 1);
        var keeper = FileAt(@"C:\keeper.bin", 10);
        var hashes = new PausedResultHashes(window.Dispatcher, entered, release);
        lower.Hashes = hashes;
        var files = new TrackedResultFiles([.. singles, lower, keeper], window.Dispatcher);
        window.ScanCommand.Execute(null);
        scanner.Finished.SetResult(new(files, []));
        try
        {
            WpfTestHost.PumpUntil(() => entered.IsSet);
            Assert.IsFalse(hashes.ReadOnDispatcher);
            Assert.AreSame(previousView, model.View);
            Assert.AreEqual(1, model.MarkedCount);

            var respond = window.Dispatcher.InvokeAsync(() =>
            {
                if (cancel) window.CancelCommand.Execute(null);
                else model.SearchText = "";
            }, DispatcherPriority.Input);
            WpfTestHost.PumpUntil(() => respond.Task.IsCompleted);
        }
        finally
        {
            release.Set();
            WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null));
        }

        Assert.IsFalse(files.ReadOnDispatcher);
        if (cancel)
        {
            Assert.AreSame(previousView, model.View);
            Assert.AreSame(previous, model.Rows.Single());
            Assert.AreSame(previous, grid.SelectedItem);
            Assert.AreEqual(1, model.MarkedCount);
            return;
        }

        Assert.AreEqual(singles.Length + 2, model.VisibleCount);
        Assert.AreSame(singles[0], model.Rows[0].File);
        var groups = grid.Items.Groups.Cast<CollectionViewGroup>().ToArray();
        Assert.AreEqual(2, groups.Length);
        Assert.AreSame(keeper, ((ResultRow)groups[0].Items[0]).File);
        Assert.AreSame(lower, ((ResultRow)grid.Items[1]).File);
        Assert.AreEqual(singles.Length, groups[1].ItemCount);
        Assert.AreSame(singles[^1], ((ResultRow)grid.Items[2]).File);
        Assert.AreSame(groups[1].Items[^1], grid.Items[^1]);

        model.SelectedKind = ResultKind.Duplicates;
        Assert.AreEqual(2, grid.Items.Count);
        Assert.AreEqual(1, grid.Items.Groups.Count);
        previous.Marked = false;
        Assert.AreEqual(0, model.MarkedCount);
        ((ResultRow)grid.Items[0]).Marked = true;
        Assert.AreEqual(1, model.MarkedCount);
    });

    private sealed class TrackedResultFiles(FoundFile[] files, Dispatcher dispatcher) : IReadOnlyList<FoundFile>
    {
        internal bool ReadOnDispatcher { get; private set; }
        public int Count { get { Observe(); return files.Length; } }
        public FoundFile this[int index] { get { Observe(); return files[index]; } }
        public IEnumerator<FoundFile> GetEnumerator() { Observe(); return ((IEnumerable<FoundFile>)files).GetEnumerator(); }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private void Observe() { if (dispatcher.CheckAccess()) ReadOnDispatcher = true; }
    }

    private sealed class PausedResultHashes(Dispatcher dispatcher, ManualResetEventSlim entered, ManualResetEventSlim release)
        : Dictionary<ChecksumAlgorithm, string>, IReadOnlyDictionary<ChecksumAlgorithm, string>
    {
        internal bool ReadOnDispatcher { get; private set; }
        int IReadOnlyCollection<KeyValuePair<ChecksumAlgorithm, string>>.Count
        {
            get
            {
                if (!entered.IsSet)
                {
                    ReadOnDispatcher = dispatcher.CheckAccess();
                    entered.Set();
                    if (!ReadOnDispatcher && !release.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException();
                }
                return Count;
            }
        }
    }
}
