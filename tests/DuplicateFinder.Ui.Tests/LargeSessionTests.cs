using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using DuplicateFinder.App;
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
    public Task LargeSessionPublishesFilteredPairsAndReopensCleanup(int fileCount) => WpfTestHost.RunAsync((app, strings) =>
    {
        var archive = new SearchRoot(@"C:\Archive", 10);
        var copies = new SearchRoot(@"D:\Copies", 1);
        var model = new ResultsViewModel();
        model.Replace([FileAt("subset-old.bin", 1)]);
        var scanner = new FinishingScanner();
        var bin = new RecordingRecycleBin();
        var window = ShowResults(model, new ThemeService(app),
            new Preferences { Roots = [archive, copies], ShowWholeGroups = false, CleanupRule = CleanupRule.AllStreams },
            recycleBin: bin, scanner: scanner);
        var grid = (DataGrid)window.FindName("Files");
        model.Filter("subset", ResultKind.AllFiles, SignatureFilter.All);
        var previous = model.View;

        // Only the lower-priority copies in even groups match. Their keepers must survive the filter.
        var pairs = new FoundFile[fileCount];
        for (int i = 0; i < fileCount; i += 2)
        {
            int group = i / 2 + 1;
            var folder = group % 2 == 0 ? "subset" : "other";
            var relative = $@"2025\Photos\{group % 100:D2}\{group:D6}.jpg";
            pairs[i] = new($@"{archive.Path}\{relative}", archive)
            { Group = group, Variant = group, Streams = StreamComparison.Identical };
            pairs[i + 1] = new($@"{copies.Path}\{folder}\{relative}", copies)
            { Group = group, Variant = group, Streams = StreamComparison.Identical };
        }

        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var hashes = new PausedResultHashes(window.Dispatcher, entered, release);
        pairs[fileCount / 2].Hashes = hashes;
        var files = new TrackedResultFiles(pairs, window.Dispatcher);
        window.ScanCommand.Execute(null);
        var clock = Stopwatch.StartNew();
        scanner.Finished.SetResult(new(files, []));
        try
        {
            WpfTestHost.PumpUntil(() => entered.IsSet || window.ScanCommand.CanExecute(null), timeoutSeconds: 60);
            Assert.IsTrue(entered.IsSet, "The filter should reach the worker checkpoint.");
            Assert.IsFalse(hashes.ReadOnDispatcher);
            WpfTestHost.CheckAtInputPriority(() =>
            {
                Assert.IsTrue(window.CancelCommand.CanExecute(null));
                Assert.IsFalse(window.CleanCommand.CanExecute(null));
                Assert.AreSame(previous, model.View);
                Assert.AreEqual(1, grid.Items.Count);
            });
        }
        finally
        {
            release.Set();
            WpfTestHost.PumpUntil(() => window.ScanCommand.CanExecute(null), timeoutSeconds: 60);
        }

        Console.WriteLine($"DuplicateFinder {fileCount} files, results through publication: {clock.ElapsedMilliseconds} ms.");
        Assert.IsFalse(files.ReadOnDispatcher);
        Assert.AreEqual(fileCount, model.Rows.Count);
        Assert.AreEqual(fileCount / 4, grid.Items.Count);
        Assert.IsTrue(window.CleanCommand.CanExecute(null));

        for (int attempt = 1; attempt <= 3; attempt++)
        {
            InspectLargePreview<ScopeWindow>(window, window.CleanCommand, $"Preview {attempt}", scope =>
            {
                Assert.IsTrue(scope.IsLoaded && scope.IsVisible);
                Assert.AreEqual(strings.Format("Counts", fileCount / 4, fileCount / 4), ((TextBlock)scope.FindName("VisibleCount")).Text);
                Assert.AreEqual(strings.Format("Counts", fileCount / 2, fileCount / 2), ((TextBlock)scope.FindName("AllCount")).Text);
                Assert.IsTrue(((Button)scope.FindName("Confirm")).IsVisible);
            });
        }

        Assert.IsEmpty(bin.Paths);
        var (filtered, all) = model.CreateCleanupPlans(CleanupRule.AllStreams);
        Assert.AreEqual(fileCount / 2, all.Items.Count);
        Assert.AreEqual(fileCount / 4, filtered.Items.Count);
        Assert.IsTrue(all.Items.All(item => item.File.Root == copies && item.Keeper is { } keeper &&
            keeper.Root == archive && keeper.Group == item.File.Group));
        Assert.IsTrue(filtered.Items.All(item => item.File.Group % 2 == 0));
    });

    private static void InspectLargePreview<TDialog>(MainWindow window, AsyncRelayCommand command, string label,
        Action<TDialog> inspect) where TDialog : Window
    {
        var clock = new Stopwatch();
        TimeSpan? opened = null, rendered = null, input = null;
        void ObserveOpening(object? sender, EventArgs args)
        {
            var dialog = window.OwnedWindows.OfType<TDialog>().SingleOrDefault();
            if (dialog == null) return;
            opened = clock.Elapsed;
            dialog.ContentRendered += (_, _) =>
            {
                rendered ??= clock.Elapsed;
                dialog.Dispatcher.InvokeAsync(() => { input ??= clock.Elapsed; }, DispatcherPriority.Input);
            };
        }

        ComponentDispatcher.EnterThreadModal += ObserveOpening;
        try
        {
            clock.Restart();
            WpfTestHost.InspectOwnedDialogs(window, dialog => inspect(Assert.IsInstanceOfType<TDialog>(dialog)), () =>
            {
                command.Execute(null);
                WpfTestHost.CheckAtInputPriority(() =>
                {
                    Assert.IsTrue(((ResultsViewModel)window.DataContext).IsBusy && window.CancelCommand.CanExecute(null));
                    Assert.IsFalse(window.CleanCommand.CanExecute(null));
                    Assert.IsFalse(window.PrioritiesCommand.CanExecute(null));
                    Assert.IsFalse(window.ScanCommand.CanExecute(null));
                    Assert.IsNull(opened, "Input must run before the preview opens.");
                });
                WpfTestHost.PumpUntil(() => command.CanExecute(null), timeoutSeconds: 60);
            });
        }
        finally { ComponentDispatcher.EnterThreadModal -= ObserveOpening; }

        Assert.IsNotNull(opened);
        Assert.IsNotNull(rendered);
        Assert.IsNotNull(input);
        Console.WriteLine($"{label}, command to modal: {opened.Value.TotalMilliseconds:F1} ms, " +
            $"modal to ContentRendered: {(rendered.Value - opened.Value).TotalMilliseconds:F1} ms, " +
            $"then input: {(input.Value - rendered.Value).TotalMilliseconds:F1} ms.");
    }
}
