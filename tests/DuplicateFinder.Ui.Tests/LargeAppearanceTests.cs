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
            var last = checks.PauseLastRow();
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

            checks.Run("DF", grid, rows, () => model.IsFiltering, query => model.SearchText = query,
                inspect => InOptions(window, dialog => inspect(dialog)), Verify);
            Assert.IsFalse(last.ReadOnDispatcher);
            Assert.IsTrue(window.CleanCommand.CanExecute(null));
            WpfTestHost.PumpUntil(() => window.PendingSettingsWrites.IsCompleted);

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
}
