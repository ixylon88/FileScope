using System.Windows.Controls;
using FileScope.App;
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
            var last = checks.PauseLastRow();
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

            checks.Run("FS", grid, rows, () => vm.IsFiltering, query => vm.SearchText = query,
                inspect => WpfTestHost.InspectOwnedDialogs(window, inspect, () => window.OptionsCommand.Execute(null)), Verify);
            Assert.IsFalse(last.ReadOnDispatcher);
            Assert.AreEqual(fileCount, analysis.Calls);
            Assert.IsFalse(vm.HasError);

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
