using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Data;
using System.Windows.Threading;
using DuplicateFinder.App.Presentation;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;
using FileScope.Ui.Tests;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    [DataRow(10_000)]
    [DataRow(100_000)]
    public Task LargeFilterChangesPreserveRowsMarksAndComparisonHints(int fileCount) =>
        WpfTestHost.RunAsync((app, strings) =>
        {
            var files = ExpansionFiles(fileCount);
            // Each pair has an offline original and an online copy. Only odd
            // pairs have a copy in the subset folder. The two singles stay independent.
            for (var i = 0; i < fileCount - 2; i += 2)
            {
                files[i].Embedded = new(SignatureStatus.Valid, RevocationMode.OfflineCache);
                files[i + 1].Embedded = new(SignatureStatus.Valid, RevocationMode.Online);
            }

            var model = LoadFilterTable(files);
            var original = model.Rows[0];
            var selected = model.Rows[1];
            var otherCopy = model.Rows[3];
            var single = model.Rows[^2];
            original.Marked = otherCopy.Marked = single.Marked = true;
            var window = ShowResults(model, new ThemeService(app),
                new Preferences { Roots = [original.File.Root, selected.File.Root], ShowWholeGroups = false });
            var grid = window.Files;
            var picker = (FilterModePicker)window.FilterField.Options;
            var online = SignatureFilter.Exact(SignatureGroup.From(SignatureStatus.Valid, RevocationMode.Online)!.Value);
            grid.SelectedItem = selected;
            DrainLayout();

            var all = grid.Items.Cast<ResultRow>().ToArray();
            Assert.HasCount(fileCount, all);
            var pairs = all[..^2];
            var copies = pairs.Where(row => row.File.Root.Priority == 1).ToArray();
            var odd = pairs.Where(row => row.CurrentGroup % 2 == 1).ToArray();
            var subset = copies.Where(row => row.CurrentGroup % 2 == 1).ToArray();
            Assert.HasCount(fileCount / 2 - 1, copies);
            Assert.HasCount(fileCount / 4, subset);

            var changes = new List<NotifyCollectionChangedAction>();
            ((INotifyCollectionChanged)grid.Items).CollectionChanged += (_, e) => changes.Add(e.Action);
            var counts = 0;
            model.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ResultsViewModel.VisibleCount)) counts++;
            };

            Change("marked groups", () => window.KindBox.SelectedValue = ResultKind.MarkedGroups,
                pairs.Where(row => row.CurrentGroup <= 2).ToArray(), hidden: 1);
            Change("duplicates", () => window.KindBox.SelectedValue = ResultKind.Duplicates, pairs, hidden: 1);
            Change("online signature", () => window.SignatureBox.SelectedValue = online, copies, hidden: 2);
            // The first and last originals gain comparison hints in separate
            // batches. All new values must already be readable between them.
            var lastNotified = false;
            var betweenBatches = false;
            pairs[^2].PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ResultRow.MatchHint)) lastNotified = true;
            };
            pairs[0].PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(ResultRow.MatchHint) || lastNotified) return;
                grid.Dispatcher.InvokeAsync(() =>
                {
                    betweenBatches = model.IsFiltering && !lastNotified && pairs[^2].IsComparisonCopy
                        && grid.Items.Count == pairs.Length && model.HiddenMarks == 1;
                }, DispatcherPriority.Input);
            };
            Change("whole groups", () => picker.WholeGroups.IsChecked = true, pairs, hidden: 1, peers: true);
            Assert.IsTrue(betweenBatches);
            Assert.IsTrue(lastNotified);
            Change("matches only", () => picker.MatchesOnly.IsChecked = true, copies, hidden: 2);
            Change("folder search", () => window.FilterField.Editor.Text = "subset", subset, hidden: 3, text: true);
            Change("whole groups with text", () => picker.WholeGroups.IsChecked = true, odd, hidden: 2, peers: true, text: true);

            Assert.AreEqual(ResultKind.Duplicates, model.SelectedKind);
            Assert.AreEqual(online, model.SelectedSignature);
            Assert.IsTrue(picker.WholeGroups.IsChecked);
            Assert.AreSame(model.ResetFiltersCommand, window.ResetFiltersButton.Command);
            Change("reset", () => window.ResetFiltersButton.Command.Execute(null), all, hidden: 0);
            Assert.AreEqual(ResultKind.AllFiles, window.KindBox.SelectedValue);
            Assert.AreEqual(SignatureFilter.All, window.SignatureBox.SelectedValue);
            Assert.AreEqual("", window.FilterField.Editor.Text);
            Assert.IsTrue(picker.WholeGroups.IsChecked);
            Assert.IsTrue(model.ShowWholeGroups);

            void Change(string operation, Action apply, ResultRow[] expected, int hidden, bool peers = false, bool text = false)
            {
                changes.Clear();
                counts = 0;
                var clock = new Stopwatch();
                TimeSpan? layout = null;
                void OnLayout(object? sender, EventArgs e) => layout = clock.Elapsed;

                grid.LayoutUpdated += OnLayout;
                try
                {
                    var input = grid.Dispatcher.InvokeAsync(() => (clock.Elapsed, changes.Count, model.IsFiltering),
                        DispatcherPriority.Input);
                    clock.Start();
                    apply();
                    var returned = clock.Elapsed;
                    WaitForFilter(model);
                    clock.Stop();
                    Assert.IsTrue(input.Task.IsCompletedSuccessfully);
                    Assert.IsNotNull(layout);
                    var (elapsed, changesAtInput, filtering) = input.Result;
                    Assert.AreEqual(0, changesAtInput, operation);
                    Assert.IsTrue(filtering, operation);
                    Console.WriteLine($"DF filter {fileCount} files, {operation}, return {returned.TotalMilliseconds:F1} ms, " +
                        $"input {elapsed.TotalMilliseconds:F1} ms after {changesAtInput} changes, filtering {filtering}, " +
                        $"last layout {layout.Value.TotalMilliseconds:F1} ms, idle {clock.Elapsed.TotalMilliseconds:F1} ms, " +
                        $"visible {grid.Items.Count}, hidden marks {model.HiddenMarks}, comparison copies {model.ComparisonCount}.");
                }
                finally { grid.LayoutUpdated -= OnLayout; }

                Assert.AreEqual(NotifyCollectionChangedAction.Reset, changes.Single(), operation);
                Assert.AreEqual(1, counts, operation);
                Assert.AreEqual(expected.Length, model.VisibleCount, operation);
                Assert.IsTrue(grid.Items.Cast<ResultRow>().SequenceEqual(expected), operation);
                var headers = ((ResultListView)grid.ItemsSource).FileGroups.Cast<CollectionViewGroup>();
                Assert.IsTrue(headers.SelectMany(group => group.Items).SequenceEqual(expected), operation);
                Assert.AreSame(selected, grid.SelectedItem, operation);
                Assert.HasCount(1, grid.SelectedItems, operation);
                Assert.AreEqual(3, model.MarkedCount, operation);
                Assert.IsTrue(original.Marked && otherCopy.Marked && single.Marked && !selected.Marked, operation);
                Assert.AreEqual(hidden, model.HiddenMarks, operation);
                Assert.Contains(strings.Format("Summary", expected.Length, fileCount, 3, 0), window.Status.Text);
                if (hidden > 0) Assert.Contains(strings.Format("HiddenMarks", hidden), window.Status.Text);

                // Check the entire session so a hidden row cannot retain a stale hint.
                var comparisons = peers ? expected.Where(row => row.File.Root.Priority == 10).ToArray() : [];
                Assert.AreEqual(comparisons.Length, model.ComparisonCount, operation);
                Assert.IsTrue(all.Where(row => row.IsComparisonCopy).SequenceEqual(comparisons), operation);
                var paths = all.Where(row => row.MatchHint?.Source == SearchSource.Path);
                Assert.IsTrue(paths.SequenceEqual(text ? subset : []), operation);
                Assert.AreEqual(comparisons.Length + (text ? subset.Length : 0), all.Count(row => row.MatchHint != null), operation);
                Assert.AreEqual(text ? "subset" : "", model.SearchText, operation);
                Assert.IsTrue(window.CleanCommand.CanExecute(null));
                WpfTestHost.PumpUntil(() => window.PendingSettingsWrites.IsCompleted);
            }
        });

    [TestMethod]
    [DataRow(10_000, false)]
    [DataRow(100_000, false)]
    [DataRow(10_000, true)]
    [DataRow(100_000, true)]
    public Task LateSearchCannotReplaceANewerFilterOrReset(int fileCount, bool reset) =>
        WpfTestHost.RunAsync((app, _) =>
        {
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var hashes = new PausedResultHashes(Dispatcher.CurrentDispatcher, entered, release);
            var files = ExpansionFiles(fileCount);
            // The final row in display order misses "Archive". The earlier
            // search has prepared its matches by the time it reads this row.
            files[^2].Hashes = hashes;
            var model = LoadFilterTable(files);
            var selected = model.Rows[^1];
            selected.Marked = model.Rows[0].Marked = true;
            var window = ShowResults(model, new ThemeService(app), new Preferences { ShowWholeGroups = false });
            var grid = window.Files;
            grid.SelectedItem = selected;
            DrainLayout();
            var original = grid.Items.Cast<ResultRow>().ToArray();
            var changes = new List<NotifyCollectionChangedAction>();
            ((INotifyCollectionChanged)grid.Items).CollectionChanged += (_, e) => changes.Add(e.Action);

            var search = new SearchCallbacks(new DispatcherSynchronizationContext(grid.Dispatcher), release);
            try
            {
                search.Run(() => window.FilterField.Editor.Text = "Archive");
                WpfTestHost.PumpUntil(() => entered.IsSet, timeoutSeconds: 60);
                Assert.IsFalse(hashes.ReadOnDispatcher);
                WpfTestHost.CheckAtInputPriority(() =>
                {
                    Assert.IsTrue(model.IsFiltering);
                    Assert.IsFalse(window.CleanCommand.CanExecute(null));
                    Assert.IsFalse(window.RemoveFromSessionCommand.CanExecute(null));
                    Assert.AreEqual(fileCount, grid.Items.Count);
                    Assert.IsEmpty(changes);
                    Assert.IsTrue(original.All(row => row.MatchHint == null));
                    if (reset) window.ResetFiltersButton.Command.Execute(null);
                    else window.KindBox.SelectedValue = ResultKind.Singles;
                });
            }
            finally { release.Set(); }

            WpfTestHost.PumpUntil(() => search.Returned && !model.IsFiltering, timeoutSeconds: 60);
            Assert.AreSame(selected, grid.SelectedItem);
            Assert.IsTrue(window.CleanCommand.CanExecute(null));
            Assert.IsTrue(window.RemoveFromSessionCommand.CanExecute(null));
            Assert.AreEqual(2, model.MarkedCount);
            Assert.IsTrue(selected.Marked && model.Rows[0].Marked);
            Assert.AreEqual(0, model.ComparisonCount);
            if (reset)
            {
                // Reset returns to the already displayed view. No publication is needed.
                Assert.IsEmpty(changes);
                Assert.AreEqual("", window.FilterField.Editor.Text);
                Assert.AreEqual(ResultKind.AllFiles, model.SelectedKind);
                Assert.IsTrue(grid.Items.Cast<ResultRow>().SequenceEqual(original));
                Assert.IsTrue(original.All(row => row.MatchHint == null));
                Assert.AreEqual(0, model.HiddenMarks);
            }
            else
            {
                Assert.AreEqual(NotifyCollectionChangedAction.Reset, changes.Single());
                Assert.AreEqual("Archive", window.FilterField.Editor.Text);
                Assert.AreEqual(ResultKind.Singles, model.SelectedKind);
                Assert.AreSame(selected, grid.Items.Cast<ResultRow>().Single());
                Assert.AreSame(selected, original.Single(row => row.MatchHint != null));
                Assert.AreEqual(SearchSource.Path, selected.MatchHint?.Source);
                Assert.AreEqual(1, model.HiddenMarks);
            }
        });

    [TestMethod]
    [DataRow(10_000, false)]
    [DataRow(100_000, false)]
    [DataRow(10_000, true)]
    [DataRow(100_000, true)]
    public Task DirectKindChangeAccountsForNewMarksOrWindowClose(int fileCount, bool close) =>
        WpfTestHost.RunAsync((app, _) =>
        {
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var hashes = new PausedResultHashes(Dispatcher.CurrentDispatcher, entered, release);
            var files = ExpansionFiles(fileCount);
            // Only the direct switch to all files evaluates this single.
            files[^2].Hashes = hashes;
            var model = LoadFilterTable(files);
            model.Filter("Archive", ResultKind.Duplicates, SignatureFilter.All);
            WaitForFilter(model);
            var window = ShowResults(model, new ThemeService(app), new Preferences { ShowWholeGroups = false });
            var selected = model.Rows[0];
            var single = model.Rows[^1];
            model.Rows[1].Marked = true;
            window.Files.SelectedItem = selected;
            DrainLayout();
            Assert.IsFalse(entered.IsSet);
            var changes = new List<NotifyCollectionChangedAction>();
            ((INotifyCollectionChanged)model.View).CollectionChanged += (_, e) => changes.Add(e.Action);

            var request = new SearchCallbacks(new DispatcherSynchronizationContext(window.Dispatcher), release);
            try
            {
                request.Run(() => window.KindBox.SelectedValue = ResultKind.AllFiles);
                WpfTestHost.PumpUntil(() => entered.IsSet || !model.IsFiltering, timeoutSeconds: 60);
                Assert.IsTrue(entered.IsSet);
                Assert.IsFalse(hashes.ReadOnDispatcher);
                WpfTestHost.CheckAtInputPriority(() =>
                {
                    Assert.IsTrue(model.IsFiltering);
                    Assert.IsFalse(window.CleanCommand.CanExecute(null));
                    Assert.IsFalse(window.RemoveFromSessionCommand.CanExecute(null));
                    Assert.AreEqual(fileCount / 2 - 1, model.VisibleCount);
                    Assert.IsNull(single.MatchHint);
                    Assert.IsEmpty(changes);
                    if (close)
                    {
                        window.Close();
                        Assert.IsFalse(model.IsFiltering);
                    }
                    else
                    {
                        static void KeepOpen(object? sender, CancelEventArgs e) => e.Cancel = true;
                        window.Closing += KeepOpen;
                        window.Close();
                        window.Closing -= KeepOpen;
                        Assert.IsTrue(window.IsVisible);
                        Assert.IsTrue(model.IsFiltering);
                        selected.Marked = true;
                    }
                });
            }
            finally { release.Set(); }

            WpfTestHost.PumpUntil(() => request.Returned && !model.IsFiltering && (!close || !window.IsVisible),
                timeoutSeconds: 60);
            Assert.AreEqual(1, model.HiddenMarks);
            if (close)
            {
                Assert.IsFalse(window.IsVisible);
                Assert.IsEmpty(changes);
                Assert.IsNull(single.MatchHint);
                Assert.AreEqual(fileCount / 2 - 1, model.VisibleCount);
                return;
            }

            Assert.AreEqual(NotifyCollectionChangedAction.Reset, changes.Single());
            Assert.AreEqual(fileCount / 2, model.VisibleCount);
            Assert.AreEqual(2, model.MarkedCount);
            Assert.IsTrue(selected.Marked);
            Assert.AreSame(selected, window.Files.SelectedItem);
            Assert.AreSame(single, model.View.GetItemAt(model.VisibleCount - 1));
            Assert.AreEqual(SearchSource.Path, single.MatchHint?.Source);
            Assert.IsTrue(window.CleanCommand.CanExecute(null));
            Assert.IsTrue(window.RemoveFromSessionCommand.CanExecute(null));
        });

    private static void WaitForFilter(ResultsViewModel model) =>
        WpfTestHost.PumpUntil(() => !model.IsFiltering, timeoutSeconds: 60);

    private static ResultsViewModel LoadFilterTable(FoundFile[] files)
    {
        var model = new ResultsViewModel();
        var load = model.ReplaceAsync(files, CancellationToken.None);
        WpfTestHost.PumpUntil(() => load.IsCompleted, timeoutSeconds: 60);
        load.GetAwaiter().GetResult();
        return model;
    }

    // IsFiltering describes only the latest request. Forward the old search's
    // callbacks to the real dispatcher and observe its return after release.
    private sealed class SearchCallbacks(SynchronizationContext dispatcher, ManualResetEventSlim release) : SynchronizationContext
    {
        internal bool Returned { get; private set; }

        internal void Run(Action action)
        {
            var previous = Current;
            try
            {
                SetSynchronizationContext(this);
                action();
            }
            finally { SetSynchronizationContext(previous); }
        }

        public override void Post(SendOrPostCallback d, object? state) => dispatcher.Post(_ =>
        {
            Run(() => d(state));
            if (release.IsSet) Returned = true;
        }, null);
    }
}
