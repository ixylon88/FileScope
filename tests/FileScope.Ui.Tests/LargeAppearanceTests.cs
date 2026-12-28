using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Controls;
using FileScope.App;
using FileScope.App.Presentation;
using FileScope.App.ViewModels;
using FileScope.Core.Abstractions;
using FileScope.Core.Models;

namespace FileScope.Ui.Tests;

public sealed partial class UiTests
{
    [TestMethod]
    [DataRow(10_000, true)]
    [DataRow(100_000, true)]
    [DataRow(10_000, false)]
    [DataRow(100_000, false)]
    public Task LargeAppearancePreviewSupersedesSearchAndCancelRestoresResults(int fileCount, bool language) =>
        WpfTestHost.RunAsync((_, strings) =>
        {
            var sample = Result(@"C:\Preview\sample.bin", new AnalysisOptions([ChecksumAlgorithm.SHA256], true));
            var hex = sample.Checksums[ChecksumAlgorithm.SHA256];
            using var checks = new LargeAppearanceChecks(language, hex);
            var paths = Enumerable.Range(0, fileCount).Select(i =>
                $@"C:\Preview\{(i % 2 == 0 ? checks.Query : "other")}-{i:D6}.bin").ToArray();
            var last = checks.LastRow;
            var analysis = new AppearanceAnalysis(sample, paths[^1], last);
            using var options = CreateOptions(strings);
            using var vm = CreateMainViewModel(analysis, new EmptyPicker(), strings, options);
            var window = new MainWindow(vm) { ShowActivated = false, ShowInTaskbar = false };
            window.Show();
            var grid = (DataGrid)window.FindName("ResultsGrid");
            vm.BrowseCommand.Execute(paths);
            WpfTestHost.PumpUntil(() => vm.IsIdle, timeoutSeconds: 60);
            Assert.HasCount(fileCount, vm.Rows);
            var rows = vm.Rows.ToArray();
            var results = rows.Select(row => row.Result).ToArray();
            var names = rows.Where((_, i) => i % 2 == 0).ToArray();
            var completed = vm.StateFilters.Single(item => item.Value == RowStatus.Completed);
            vm.StateFilter = completed;
            var details = new SelectedFileDetailsChecks(window);
            details.Expander.IsExpanded = true;
            grid.SelectedItem = rows[0];
            WpfTestHost.DrainLayout();

            var offscreen = rows[fileCount / 2];
            var offscreenChanges = 0;
            offscreen.PropertyChanged += (_, _) => offscreenChanges++;
            checks.Run("FS", grid, rows, () => vm.IsFiltering, query => vm.SearchText = query,
                inspect => WpfTestHost.InspectOwnedDialogs(window, inspect, () => window.OptionsCommand.Execute(null)), Verify,
                requireBoundedUpdates: true);
            Assert.AreEqual(0, offscreenChanges);
            Assert.IsFalse(last.ReadOnDispatcher);
            Assert.AreEqual(fileCount, analysis.Calls);
            Assert.IsFalse(vm.HasError);

            // Give the grid room beside the expanded details even on a small
            // desktop. Keep the original layout for the measurements above.
            ((Expander)window.FindName("MenuExpander")).IsExpanded = false;
            window.UpdateLayout();
            var column = grid.Columns.Single(c => ColumnLayoutBehavior.GetId(c) == (language ? "Status" : "SHA256"));
            new ResultGridScrollChecks(grid).ScrollToBottom();
            ShowCell(rows[^1]);
            Assert.IsNotNull(column.GetCellContent(rows[^1]));
            // Change a live cell, then scroll to a row that missed the notification.
            if (language) options.SelectedLanguage = options.Languages.Single(item => item.CultureName == "de");
            else options.SelectedHashFormat = options.HashFormats.Single(item => item.Value == HashFormat.Base64Url);
            WpfTestHost.DrainLayout();
            Assert.AreEqual(0, offscreenChanges);
            Assert.AreSame(rows[0], vm.SingleSelectedRow);
            Assert.AreEqual(rows[0].Details, details.Editor.Text);
            CheckCell(rows[^1]);
            ShowCell(offscreen);
            CheckCell(offscreen);

            void ShowCell(FileRowViewModel row)
            {
                grid.ScrollIntoView(row, column);
                WpfTestHost.DrainLayout();
                grid.UpdateLayout();
                CheckFileInViewport(grid, row);
            }

            void CheckCell(FileRowViewModel row)
            {
                var cell = column.GetCellContent(row);
                Assert.IsNotNull(cell);
                if (language)
                {
                    Assert.AreEqual(strings["Row_Completed"], VisualTreeQueries.VisualChildren<StatusBadge>(cell).Single().Text);
                }
                else Assert.AreEqual(checks.ExpectedHash(true), Assert.IsInstanceOfType<TextBlock>(cell).Text);
            }

            void Verify(bool preview, bool text)
            {
                var hash = checks.ExpectedHash(preview);
                Assert.AreEqual(text ? checks.Query : "", vm.SearchText);
                Assert.AreSame(completed, vm.StateFilter);
                Assert.AreEqual(strings["Row_Completed"], completed.Label);
                Assert.AreSame(rows[0], vm.SingleSelectedRow);
                Assert.AreEqual(rows[0].Details, details.Editor.Text);
                Assert.Contains(hash, details.Editor.Text);
                Assert.Contains(strings["Signature_NoEmbeddedSignature"], details.Editor.Text);
                Assert.IsTrue(grid.Items.Cast<FileRowViewModel>().SequenceEqual(text && !preview ? names : rows));
                Assert.IsTrue(vm.Rows.SequenceEqual(rows));
                Assert.IsTrue(rows.Zip(results).All(pair => ReferenceEquals(pair.First.Result, pair.Second)));
                Assert.IsTrue(rows.All(row => row.Result?.Checksums[ChecksumAlgorithm.SHA256] == hex && row.SHA256 == hash));
                var matches = rows.Where(row => row.MatchHint != null);
                Assert.IsTrue(matches.SequenceEqual(text && preview ? rows.Where((_, i) => i % 2 == 1) : []));
                Assert.IsTrue(matches.All(row => row.MatchHint?.Source == checks.Source));
            }
        });

    [TestMethod]
    [DataRow(10_000)]
    [DataRow(100_000)]
    public Task SortedAppearanceAllowsInputAndKeepsTheCapturedExport(int fileCount) =>
        WpfTestHost.RunAsync((_, strings) =>
        {
            using var options = CreateOptions(strings);
            using var vm = CreateMainViewModel(new ImmediateAnalysis(), new EmptyPicker(), strings, options);
            var sample = Result(@"C:\Preview\sample.bin", new AnalysisOptions([ChecksumAlgorithm.SHA256], true));
            vm.StateFilter = vm.StateFilters.Single(item => item.Value == RowStatus.Completed);
            for (var i = 0; i < fileCount; i++)
            {
                var row = new FileRowViewModel($@"C:\Preview\{i:D6}.bin", strings);
                if (i == 0 || i == fileCount - 1)
                {
                    row.Complete(sample with
                    {
                        FullPath = row.FullPath,
                        Checksums = new Dictionary<ChecksumAlgorithm, string> { [ChecksumAlgorithm.SHA256] = i == 0 ? "00FF" : "D000" }
                    });
                }
                vm.Rows.Add(row);
            }
            // Only two rows pass the status filter. The sort order of their
            // display values reverses from 00FF, D000 to 0AA, AP8.
            Assert.AreEqual(2, vm.RowsView.Count);
            vm.RowsView.SortDescriptions.Add(new SortDescription(nameof(FileRowViewModel.SHA256), ListSortDirection.Ascending));
            var first = vm.Rows[0];
            var last = vm.Rows[^1];
            Assert.AreSame(first, vm.RowsView.GetItemAt(0));
            Assert.Contains("00FF", first.Details);
            var resets = 0;
            ((INotifyCollectionChanged)vm.RowsView).CollectionChanged += (_, args) =>
            {
                if (args.Action == NotifyCollectionChangedAction.Reset) resets++;
            };
            var sha = options.Columns.Single(column => column.Id == "SHA256");
            sha.IsExportSelected = true;
            var original = options.SelectedHashFormat;
            options.SelectedHashFormat = options.HashFormats.Single(item => item.Value == HashFormat.Base64Url);
            var capture = ResultExportProjection.Prepare([first, last], [sha]);
            WpfTestHost.CheckAtInputPriority(() =>
            {
                Assert.IsTrue(vm.IsFiltering);
                Assert.AreEqual(0, resets);
                Assert.Contains("AP8", first.Details);
                // A rollback and another preview supersede both pending sorts.
                options.SelectedHashFormat = original;
                Assert.Contains("00FF", first.Details);
                options.SelectedHashFormat = options.HashFormats.Single(item => item.Value == HashFormat.Base64);
            });
            WpfTestHost.PumpUntil(() => !vm.IsFiltering);
            Assert.AreEqual(1, resets);
            Assert.AreSame(last, vm.RowsView.GetItemAt(0));
            Assert.AreEqual("AP8=", first.SHA256);
            var table = capture(CancellationToken.None);
            Assert.AreEqual("AP8", table.Rows[0].Single());
            Assert.AreEqual("0AA", table.Rows[1].Single());

            options.SelectedHashFormat = original;
            Assert.IsTrue(vm.IsFiltering);
            vm.Dispose();
            WpfTestHost.DrainLayout();
            Assert.IsFalse(vm.IsFiltering);
            Assert.AreEqual(1, resets, "A pending refresh must not reset a disposed view.");
        });

    // Enter through Browse so every row has its normal result and diagnostic subscriptions.
    private sealed class AppearanceAnalysis(FileAnalysisResult sample, string lastPath, PausedResultHashes last) : IFileAnalysisService
    {
        internal int Calls { get; private set; }

        public Task<FileAnalysisResult> AnalyzeAsync(string path, AnalysisOptions options,
            IProgress<AnalysisProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            return Task.FromResult(sample with { FullPath = path, Checksums = path == lastPath ? last : sample.Checksums });
        }
    }
}
