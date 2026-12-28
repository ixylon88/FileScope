using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.ViewModels;
using FileScope.Presentation.Tests;
using FileScope.Ui.Tests;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    [DataRow(10_000, true)]
    [DataRow(100_000, true)]
    [DataRow(10_000, false)]
    [DataRow(100_000, false)]
    public Task LargeAppearancePreviewSupersedesSearchAndCancelRestoresResults(int fileCount, bool language) =>
        WpfTestHost.RunAsync((app, strings) =>
        {
            const string hex = DigestSearchChecks.Hex;
            using var checks = new LargeAppearanceChecks(language, hex);
            var files = ExpansionFiles(fileCount);
            var hashes = new Dictionary<ChecksumAlgorithm, string> { [ChecksumAlgorithm.SHA256] = hex };
            var signature = new SignatureResult(SignatureStatus.NoEmbeddedSignature, RevocationMode.OfflineCache);
            for (var i = 0; i < fileCount - 2; i += 2)
            {
                files[i] = Copy($@"C:\Archive\{checks.Query}-{i:D6}.bin", files[i].Group, 10);
            }
            foreach (var file in files)
            {
                file.Hashes = hashes;
                file.Embedded = signature;
            }
            var last = checks.LastRow;
            // Groups are displayed in descending order, with the original first.
            files[1].Hashes = last;
            var model = LoadFilterTable(files);
            var rows = model.Rows.ToArray();
            rows[0].Marked = rows[1].Marked = rows[^1].Marked = true;
            model.SelectedKind = ResultKind.Duplicates;
            WaitForFilter(model);
            var window = ShowResults(model, new ThemeService(app), new Preferences { ShowWholeGroups = false });
            var grid = window.Files;
            var pairs = grid.Items.Cast<ResultRow>().ToArray();
            Assert.HasCount(fileCount - 2, pairs);
            var names = pairs.Where(row => row.File.Root.Priority == 10).ToArray();
            Assert.HasCount(fileCount / 2 - 1, names);
            var selected = names[0];
            Assert.AreSame(rows[1], pairs[^1]);
            var group = selected.Group!;
            group.IsExpanded = true;
            var details = new SelectedFileDetailsChecks(window);
            details.Expander.IsExpanded = true;
            grid.SelectedItem = selected;
            DrainLayout();

            // This original always matches by name. Neither it nor its
            // virtualized header needs a notification when the preview changes.
            var middle = rows[fileCount / 2];
            var offscreenChanges = 0;
            middle.PropertyChanged += (_, _) => offscreenChanges++;
            middle.Group!.PropertyChanged += (_, _) => offscreenChanges++;
            checks.Run("DF", grid, rows, () => model.IsFiltering, query => model.SearchText = query,
                inspect => InOptions(window, dialog => inspect(dialog)), Verify, requireBoundedUpdates: true);
            Assert.AreEqual(0, offscreenChanges);
            Assert.IsFalse(last.ReadOnDispatcher);
            Assert.IsTrue(window.CleanCommand.CanExecute(null));
            // Leave room for both the details panel and live cells. Keep
            // the original selection at the top and edit the preview at the bottom.
            window.MenuExpander.IsExpanded = false;
            var live = rows[0];
            live.Group!.IsExpanded = true;
            var column = grid.Columns.Single(c => ColumnLayoutBehavior.GetId(c) == (language ? "Streams" : "SHA256"));
            DrainLayout();
            var scroll = new ResultGridScrollChecks(grid);
            scroll.ScrollToBottom();
            grid.ScrollIntoView(live, column);
            DrainLayout();
            CheckCell(live, false);

            var recycled = names[1];
            var oldDetails = recycled.Details;
            var recycledChanges = 0;
            recycled.PropertyChanged += (_, _) => recycledChanges++;
            recycled.Group!.PropertyChanged += (_, _) => recycledChanges++;
            InOptions(window, dialog =>
            {
                var header = OptionsHeaderChecks.From(dialog);
                if (language) header.LanguageSelector.SelectedValue = "de";
                else header.HashFormatSelector.SelectedValue = HashFormat.Base64Url;
                DrainLayout();
                Assert.AreEqual(0, recycledChanges);
                Assert.IsFalse(model.IsFiltering);
                Assert.AreSame(selected, grid.SelectedItem);
                Assert.AreEqual(selected.Details, details.Editor.Text);
                CheckCell(live, true);

                recycled.Group!.IsExpanded = true;
                scroll.CheckScrollBarReturnsToTop();
                grid.ScrollIntoView(recycled, column);
                DrainLayout();
                CheckCell(recycled, true);
                Assert.AreNotEqual(oldDetails, recycled.Details);
                Assert.Contains(checks.ExpectedHash(true), recycled.Details);
                Assert.Contains(strings["Signature_NoEmbeddedSignature"], recycled.Details);
            });
            WpfTestHost.PumpUntil(() => window.PendingSettingsWrites.IsCompleted);
            CheckCell(recycled, false);
            Assert.AreEqual(oldDetails, recycled.Details);

            void CheckCell(ResultRow row, bool preview)
            {
                var cell = Assert.IsInstanceOfType<TextBlock>(column.GetCellContent(row));
                Assert.AreEqual(language ? strings["Streams_Identical"] : checks.ExpectedHash(preview), cell.Text);
                var expander = VisualTreeQueries.VisualChildren<Expander>(grid)
                    .Single(item => item.DataContext is CollectionViewGroup groupView && groupView.Name == row.Group);
                Assert.AreEqual(strings.Format("GroupNumber", row.CurrentGroup), AutomationProperties.GetName(expander));
            }

            void Verify(bool preview, bool text)
            {
                var hash = checks.ExpectedHash(preview);
                Assert.AreEqual(text ? checks.Query : "", window.FilterField.Editor.Text);
                Assert.AreEqual(ResultKind.Duplicates, window.KindBox.SelectedValue);
                Assert.IsFalse(model.ShowWholeGroups);
                Assert.AreSame(group, selected.Group);
                Assert.IsTrue(group.IsExpanded);
                Assert.AreEqual(strings.Format("GroupNumber", selected.File.Group), group.Title);
                Assert.AreEqual(selected.Details, details.Editor.Text);
                Assert.Contains(hash, details.Editor.Text);
                Assert.Contains(strings["Signature_NoEmbeddedSignature"], details.Editor.Text);
                Assert.IsTrue(grid.Items.Cast<ResultRow>().SequenceEqual(text && !preview ? names : pairs));
                Assert.AreEqual(3, model.MarkedCount);
                Assert.IsTrue(rows[0].Marked && rows[1].Marked && rows[^1].Marked);
                Assert.AreEqual(text && !preview ? 2 : 1, model.HiddenMarks);
                Assert.AreEqual(0, model.ComparisonCount);
                Assert.IsTrue(model.Rows.SequenceEqual(rows));
                Assert.IsTrue(rows.Select(row => row.File).SequenceEqual(files));
                Assert.IsTrue(rows.All(row => row.CurrentGroup == row.File.Group
                    && row.File.Hashes[ChecksumAlgorithm.SHA256] == hex && row.Sha256 == hash));
                var matches = rows.Where(row => row.MatchHint != null);
                Assert.IsTrue(matches.SequenceEqual(text && preview
                    ? rows.Where(row => row.CurrentGroup > 0 && row.File.Root.Priority == 1) : []));
                Assert.IsTrue(matches.All(row => row.MatchHint?.Source == checks.Source));
            }
        });

    [TestMethod]
    [DataRow(10_000)]
    [DataRow(100_000)]
    public Task ReplacementUsesTheLatestFormatForTheWholeGroupAndItsNextSearch(int fileCount) =>
        WpfTestHost.RunAsync((_, _) =>
        {
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var hashes = new PausedResultHashes(Dispatcher.CurrentDispatcher, entered, release)
            {
                [ChecksumAlgorithm.SHA256] = DigestSearchChecks.Hex
            };
            var files = ExpansionFiles(fileCount);
            files[1].Hashes = hashes;
            var model = new ResultsViewModel { ShowWholeGroups = true };
            model.Filter("-pBQUDe", ResultKind.Duplicates, SignatureFilter.All);
            var load = model.ReplaceAsync(files, CancellationToken.None);
            try
            {
                WpfTestHost.PumpUntil(() => entered.IsSet || load.IsCompleted, timeoutSeconds: 60);
                Assert.IsTrue(entered.IsSet);
                Assert.IsFalse(hashes.ReadOnDispatcher);
                WpfTestHost.CheckAtInputPriority(() =>
                {
                    Assert.IsFalse(load.IsCompleted);
                    Assert.IsEmpty(model.Rows);
                    model.SetHashFormat(HashFormat.Base64Url);
                });
            }
            finally { release.Set(); }

            WpfTestHost.PumpUntil(() => load.IsCompleted, timeoutSeconds: 60);
            load.GetAwaiter().GetResult();
            Assert.HasCount(fileCount, model.Rows);
            Assert.AreEqual(2, model.VisibleCount);
            var original = model.Rows[0];
            var copy = model.Rows[1];
            Assert.AreSame(original, model.View.GetItemAt(0));
            Assert.AreSame(copy, model.View.GetItemAt(1));
            Assert.IsTrue(original.IsComparisonCopy);
            Assert.AreEqual(SearchSource.Checksum, copy.MatchHint?.Source);
            Assert.Contains("-pBQUDe", copy.Sha256);
            copy.Marked = true;
            model.SetHashFormat(HashFormat.HexUpper);
            WaitForFilter(model);
            Assert.AreEqual(0, model.VisibleCount);
            Assert.AreEqual(1, model.HiddenMarks);
            Assert.IsNull(original.MatchHint);
            Assert.IsNull(copy.MatchHint);
            Assert.AreEqual(DigestSearchChecks.Hex, copy.Sha256);
        });
}
