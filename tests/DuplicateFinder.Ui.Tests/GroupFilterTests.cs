using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using DuplicateFinder.App.Services;
using DuplicateFinder.App.Presentation;
using DuplicateFinder.App.ViewModels;
using DuplicateFinder.Core.Models;
using FileScope.Ui.Tests;

using static FileScope.Ui.Tests.VisualTreeQueries;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    private static void SetMarks(ResultsViewModel model, bool marked)
    {
        var task = model.SetAllMarksAsync(marked, () => { }, CancellationToken.None);
        WpfTestHost.PumpUntil(() => task.IsCompleted, drainLayout: false);
        task.GetAwaiter().GetResult();
    }

    private static FoundFile Copy(string path, int group, int priority) =>
        new(path, new(System.IO.Path.GetDirectoryName(path)!, priority))
        {
            Group = group, Variant = group, Streams = group == 0 ? StreamComparison.Unmatched : StreamComparison.Identical
        };

    [TestMethod]
    [DataRow(ResultKind.MixedPriorities, "test2", true)]
    [DataRow(ResultKind.MarkedGroups, "test2", true)]
    [DataRow(ResultKind.MixedPriorities, "ablage", false)]
    [DataRow(ResultKind.MarkedGroups, "ablage", false)]
    public Task FolderNameCanMakeTheThirdCopyADirectMatch(ResultKind kind, string folder, bool folderMatches) =>
        WpfTestHost.RunAsync((app, strings) =>
        {
            strings.SetCulture("de");
            var first = Copy(@"E:\Downloads\a\test.txt", 5, 1);
            var second = Copy(@"E:\Downloads\b\test.txt", 5, 1);
            var third = Copy($@"E:\Downloads\{folder}\asdf.txt", 5, 0);
            FoundFile[] group = [first, second, third];
            foreach (var file in group)
            {
                file.Variant = 7;
                file.Stamp = new(default, 9, DateTime.UnixEpoch, 0, 1);
                file.Embedded = new(SignatureStatus.UnsupportedFormat, RevocationMode.OfflineCache);
            }

            var model = new ResultsViewModel();
            model.Replace([.. group, .. Enumerable.Range(1, 9).Select(i => Copy($@"E:\Downloads\other\{i}.bin", 0, 0))]);
            var marked = kind == ResultKind.MarkedGroups;
            model.Rows[2].Marked = marked;
            model.Rows[0].Group!.IsExpanded = true;
            var window = ShowResults(model, new ThemeService(app), new Preferences
            {
                Roots = [first.Root, second.Root, third.Root], CleanupRule = CleanupRule.MainStreamOnly
            });
            window.KindBox.SelectedValue = kind;
            var picker = (FilterModePicker)window.FilterField.Options;

            CheckBothModes("test", folderMatches ? group : [first, second]);
            CheckBothModes("asdf", [third]);
            CheckBothModes("test.txt", [first, second]);
            WpfTestHost.PumpUntil(() => window.PendingSettingsWrites.IsCompleted);

            void CheckBothModes(string query, FoundFile[] hits)
            {
                window.FilterField.Editor.Text = query;
                Check(false, hits, []);
                Check(true, group, group.Except(hits).ToArray());

                void Check(bool whole, FoundFile[] visible, FoundFile[] comparisons)
                {
                    (whole ? picker.WholeGroups : picker.MatchesOnly).IsChecked = true;
                    WpfTestHost.PumpUntil(() => !model.IsFiltering);
                    var message = $"{kind}, {folder}, {query}, whole groups = {whole}";
                    Assert.AreEqual(kind, model.SelectedKind, message);
                    Assert.AreEqual(whole, model.ShowWholeGroups, message);
                    Assert.AreEqual(query, model.SearchText, message);
                    var rows = window.Files.Items.Cast<ResultRow>().ToArray();
                    CollectionAssert.AreEqual(visible, rows.Select(row => row.File).ToArray(), message);
                    CollectionAssert.AreEqual(hits, rows.Where(row => !row.IsComparisonCopy).Select(row => row.File).ToArray(), message);
                    var arrows = VisualChildren<System.Windows.Shapes.Path>(window.Files)
                        .Where(path => path.IsVisible && AutomationProperties.GetName(path) == strings["ComparisonCopy"])
                        .Select(path => ((ResultRow)path.DataContext).File).ToArray();
                    CollectionAssert.AreEquivalent(comparisons, arrows, message);
                    var pathHits = VisualChildren<SearchIndicator>(window.Files)
                        .Where(icon => icon.IsVisible && icon.Hit?.Source == SearchSource.Path).ToArray();
                    if (query == "test" && folderMatches)
                    {
                        var indicator = pathHits.Single();
                        Assert.AreSame(third, ((ResultRow)indicator.DataContext).File);
                        ResultFilterChecks.CheckIndicator(indicator, strings, "test");
                    }
                    else Assert.IsEmpty(pathHits, message);
                    Assert.AreEqual(comparisons.Length, model.ComparisonCount, message);
                    Assert.AreEqual(marked && !visible.Contains(third) ? 1 : 0, model.HiddenMarks, message);
                    Assert.AreEqual(marked ? third : null, model.Manual().SingleOrDefault()?.File, message);
                }
            }
        });

    [TestMethod]
    public Task SearchHintsFollowGroupMembershipAndChangingDiagnostics() => WpfTestHost.RunAsync((_, _) =>
    {
        var model = new ResultsViewModel { ShowWholeGroups = true };
        var first = Copy(@"C:\a\one.bin", 1, 2);
        var second = Copy(@"C:\b\one.bin", 1, 1);
        first.Catalogs = CatalogBadgeChecks.MixedLookup();
        first.Hashes = new Dictionary<ChecksumAlgorithm, string> { [ChecksumAlgorithm.SHA512] = "ABCDEF1234" };
        model.Replace([first, second]);
        var a = model.Rows[0];
        var b = model.Rows[1];
        model.Filter("another.cat", ResultKind.Duplicates, SignatureFilter.All);
        Assert.AreEqual("SearchCatalogPath", a.MatchHint?.Field);
        Assert.IsTrue(b.IsComparisonCopy);
        model.Filter("cdef12", ResultKind.MixedPriorities, SignatureFilter.All);
        Assert.AreEqual("SHA-512", a.MatchHint?.Field);
        Assert.AreEqual(1, model.ComparisonCount);
        model.Filter("locked", ResultKind.AllFiles, SignatureFilter.All);
        Assert.IsNull(a.MatchHint);
        Assert.IsNull(b.MatchHint);
        model.RemoveMoved([new(second, false, "locked on first try")]);
        Assert.IsTrue(a.IsComparisonCopy);
        Assert.AreEqual(SearchSource.Diagnostic, b.MatchHint?.Source);
        model.RemoveMoved([new(second, false, "still locked")]);
        Assert.AreEqual("still locked", b.MatchHint?.Value);
        model.RemoveMoved([new(second, true, null)]);
        Assert.AreEqual(0, model.VisibleCount);
        Assert.IsNull(a.MatchHint);
        Assert.IsNull(b.MatchHint);
        model.ResetFiltersCommand.Execute(null);
        Assert.AreEqual(0, model.ComparisonCount);
    });

    [TestMethod]
    public Task MatchingRowsAndWholeGroupsUseTheSameRulesAcrossResultKinds() => WpfTestHost.RunAsync((_, _) =>
    {
        var model = new ResultsViewModel();
        model.Replace([Copy(@"C:\Archiv\Gruppe.txt", 1, 10), Copy(@"C:\Backup\Gruppe.txt", 1, 10),
            Copy(@"C:\Downloads\Gruppe.txt", 1, 1)]);
        var archive = model.Rows[0];
        var download = model.Rows[2];
        var group = archive.Group!;
        download.Marked = true;
        group.IsExpanded = false;
        ReadOnlySpan<bool> modes = [false, true];
        ReadOnlySpan<ResultKind> kinds = [ResultKind.AllFiles, ResultKind.Duplicates, ResultKind.MixedPriorities, ResultKind.MarkedGroups];
        foreach (var whole in modes)
        {
            model.ShowWholeGroups = whole;
            foreach (var kind in kinds)
            {
                model.Filter(@"Archiv\Gruppe.txt", kind, SignatureFilter.All);
                Assert.AreEqual(whole ? 3 : 1, model.VisibleCount, kind.ToString());
                Assert.AreSame(archive, model.View.Cast<ResultRow>().Single(row => !row.IsComparisonCopy));
                Assert.AreEqual(whole ? 2 : 0, model.ComparisonCount);
                Assert.AreEqual(whole ? 0 : 1, model.HiddenMarks);
                Assert.AreSame(download.File, model.Manual().Single().File);
                Assert.AreSame(group, archive.Group);
                Assert.IsFalse(group.IsExpanded);
            }
        }
        model.ShowWholeGroups = false;
        WpfTestHost.PumpUntil(() => !model.IsFiltering);
        Assert.AreEqual(1, model.HiddenMarks);
        archive.Marked = true;
        Assert.AreEqual(1, model.HiddenMarks);
        model.Rows[1].Marked = true;
        Assert.AreEqual(2, model.HiddenMarks);
        Assert.AreEqual(1, model.LastCopiesSelected());
        model.RemoveMoved([new(archive.File, true, null)]);
        Assert.AreEqual(0, model.VisibleCount);
        Assert.AreEqual(2, model.HiddenMarks);
        SetMarks(model, false);
        Assert.AreEqual(0, model.HiddenMarks);
    });

    [TestMethod]
    public Task OnlyOneCopyCanSupplyTheCombinedMatchAndSinglesStayIndependent() => WpfTestHost.RunAsync((_, _) =>
    {
        var model = new ResultsViewModel { ShowWholeGroups = true };
        var a = Copy(@"C:\archive\one.bin", 1, 10);
        var b = Copy(@"C:\backup\one.bin", 1, 5);
        var c = Copy(@"C:\downloads\one.bin", 1, 1);
        b.Embedded = new(SignatureStatus.Valid, RevocationMode.Online);
        var valid = SignatureFilter.Exact(SignatureGroup.From(SignatureStatus.Valid, RevocationMode.Online)!.Value);
        model.Replace([a, b, c, Copy(@"C:\archive\two.bin", 0, 10), Copy(@"C:\backup\three.bin", 0, 1)]);
        model.Filter("archive", ResultKind.AllFiles, valid);
        Assert.AreEqual(0, model.VisibleCount);
        model.Filter("", ResultKind.AllFiles, valid);
        Assert.AreEqual(3, model.VisibleCount);
        Assert.AreSame(b, model.View.Cast<ResultRow>().Single(row => !row.IsComparisonCopy).File);
        model.Filter("archive", ResultKind.AllFiles, SignatureFilter.All);
        Assert.AreEqual(4, model.VisibleCount);
        Assert.IsTrue(model.Rows[1].IsComparisonCopy);
        model.SelectedKind = ResultKind.Singles;
        Assert.AreSame(model.Rows[3], model.View.GetItemAt(0));
        Assert.AreEqual(1, model.VisibleCount);
        Assert.AreEqual(0, model.ComparisonCount);

        model.Filter("", ResultKind.Diagnostics, SignatureFilter.All);
        model.RemoveMoved([new(b, false, "busy")]);
        Assert.AreEqual(3, model.VisibleCount);
        Assert.AreEqual(2, model.ComparisonCount);
        model.RemoveMoved([new(b, true, null)]);
        Assert.AreEqual(0, model.VisibleCount);
        Assert.AreEqual(0, model.ComparisonCount);
        model.Filter("archive", ResultKind.AllFiles, SignatureFilter.All);
        Assert.IsTrue(model.Rows[1].IsComparisonCopy);
        model.RemoveMoved([new(a, true, null)]);
        Assert.AreEqual(1, model.VisibleCount);
        Assert.AreEqual(0, model.ComparisonCount);
        Assert.IsFalse(model.Rows[0].IsComparisonCopy);
    });

    [TestMethod]
    public Task FilterModeFitsBothLayoutsAndSurvivesResetAndRestart() => WpfTestHost.RunAsync((app, strings) =>
    {
        var theme = new ThemeService(app);
        var model = new ResultsViewModel();
        model.Replace([FileAt("archive", 10), FileAt("downloads", 1)]);
        var window = ShowResults(model, theme);
        var picker = (FilterModePicker)window.FilterField.Options;
        var menu = (MenuItem)picker.CompactFilterModes.Items[0];
        Assert.IsTrue(picker.MatchesOnly.IsChecked);
        foreach (var language in strings.Languages)
        {
            strings.SetCulture(language.CultureName);
            window.FiltersPanel.ClearValue(System.Windows.FrameworkElement.WidthProperty);
            window.Width = window.MinWidth;
            picker.LayoutTransform = new ScaleTransform(1.25, 1.25);
            DrainLayout();
            Assert.IsTrue(menu.IsVisible, $"Narrow layout at {picker.ActualWidth} DIP in {language.CultureName}");
            Assert.IsFalse(picker.FilterModes.IsVisible);
            var width = window.FilterField.Editor.ActualWidth;
            model.Filter("absent", ResultKind.Duplicates, SignatureFilter.All);
            ResultFilterChecks.Check(window, true);
            Assert.AreEqual(0, model.VisibleCount);
            Assert.AreEqual(width, window.FilterField.Editor.ActualWidth, 1d);
            Assert.AreEqual(strings["OnlyMatches"], ((MenuItem)menu.Items[0]).Header);
            Assert.AreEqual(strings["WholeGroups"], ((MenuItem)menu.Items[1]).Header);
            ((MenuItem)menu.Items[0]).Command.Execute(null);
            picker.LayoutTransform = Transform.Identity;
            window.Width = 1160;
            // Windows can cap the native window at the runner's desktop width.
            // Exercise the full filter bar even on a smaller virtual screen.
            window.FiltersPanel.Width = 1100;
            DrainLayout();
            Assert.IsFalse(menu.IsVisible, $"Available width {picker.ActualWidth}, required {picker.FilterModes.DesiredSize.Width}");
            Assert.IsTrue(picker.MatchesOnly.IsVisible);
            Assert.IsTrue(picker.WholeGroups.IsVisible);
            Assert.IsTrue(picker.WholeGroups.TranslatePoint(new(picker.WholeGroups.ActualWidth, 0), picker).X <= picker.ActualWidth + 1);
            Assert.AreEqual(strings["OnlyMatches"], picker.MatchesOnly.Content);
            Assert.AreEqual(strings["WholeGroups"], picker.WholeGroups.Content);
            Assert.IsTrue(picker.MatchesOnly.IsChecked);
            picker.WholeGroups.IsChecked = true;
            model.ResetFiltersCommand.Execute(null);
            Assert.IsTrue(model.ShowWholeGroups);
            Assert.IsTrue(picker.WholeGroups.IsChecked);
            ResultFilterChecks.Check(window, false);
        }
        WpfTestHost.PumpUntil(() => window.PendingSettingsWrites.IsCompleted);
        window.Close();
        WpfTestHost.PumpUntil(() => !window.IsVisible);
        var next = new ResultsViewModel();
        var reopened = ShowResults(next, theme, Store.Load());
        Assert.IsTrue(next.ShowWholeGroups);
        Assert.IsTrue(((FilterModePicker)reopened.FilterField.Options).WholeGroups.IsChecked);
    });

    [TestMethod]
    public Task MixedPrioritiesUsesWholeCurrentGroupsBeforeRowFilters() => WpfTestHost.RunAsync((_, _) =>
    {
        var model = new ResultsViewModel();
        var low = Copy(@"C:\archive\downloads\one.pdf", 1, 1);
        low.Embedded = new(SignatureStatus.Valid, RevocationMode.Online);
        low.Streams = StreamComparison.Different;
        low.Variant = 7;
        model.Replace([
            Copy(@"C:\archive\one.pdf", 1, 10), Copy(@"C:\backup\one.pdf", 1, 10), low,
            Copy(@"C:\archive\two.pdf", 2, 10), Copy(@"C:\backup\two.pdf", 2, 10),
            Copy(@"C:\a\a.bin", 3, 3), Copy(@"C:\a\b.bin", 3, 3), Copy(@"C:\a\c.bin", 3, 3),
            Copy(@"C:\other\four.pdf", 4, 5), Copy(@"C:\downloads\four.pdf", 4, 1),
            Copy(@"C:\archive\single", 0, 10), Copy(@"C:\downloads\other", 0, 1)
        ]);
        var archive = model.Rows[0];
        var group = archive.Group!;
        group.IsExpanded = true;
        archive.Marked = true;
        model.SelectedKind = ResultKind.MixedPriorities;
        Assert.IsTrue(model.View.Cast<ResultRow>().Select(row => row.CurrentGroup).SequenceEqual([4, 4, 1, 1, 1]));
        model.Filter("one.pdf", ResultKind.MixedPriorities,
            SignatureFilter.Exact(SignatureGroup.From(SignatureStatus.Valid, RevocationMode.Online)!.Value));
        Assert.AreSame(low, model.View.Cast<ResultRow>().Single().File);
        Assert.IsEmpty(model.CreateCleanupPlans().Filtered.Items);
        var (filtered, all) = model.CreateCleanupPlans(CleanupRule.MainStreamOnly);
        Assert.AreSame(low, filtered.Items.Single().File);
        Assert.AreEqual(10, filtered.Items.Single().Keeper!.Root.Priority);
        Assert.HasCount(2, all.Items);
        model.Filter("", ResultKind.MixedPriorities, SignatureFilter.All);
        model.RemoveMoved([new(low, true, null)]);
        Assert.AreEqual(2, model.VisibleCount);
        Assert.IsTrue(model.View.Cast<ResultRow>().All(row => row.CurrentGroup == 4));
        model.SelectedKind = ResultKind.Duplicates;
        Assert.AreEqual(2, model.View.Cast<ResultRow>().Count(row => row.Group == group));
        Assert.IsTrue(archive.Marked && group.IsExpanded);
        model.ResetFiltersCommand.Execute(null);
        Assert.AreEqual(11, model.VisibleCount);
        Assert.AreSame(archive, model.Rows[0]);
    });

    [TestMethod]
    public Task CheckedGroupsKeepComparisonCopiesAndExposeHiddenMarks() => WpfTestHost.RunAsync((app, strings) =>
    {
        var model = new ResultsViewModel();
        var archive = Copy(@"C:\archive\one.pdf", 1, 10);
        archive.Embedded = new(SignatureStatus.Valid, RevocationMode.Online);
        model.Replace([archive, Copy(@"C:\backup\one.pdf", 1, 10), Copy(@"C:\downloads\one.pdf", 1, 1),
            Copy(@"C:\a\two.pdf", 2, 3), Copy(@"C:\b\two.pdf", 2, 3), Copy(@"C:\a\single.txt", 0, 3)]);
        var window = ShowResults(model, new ThemeService(app), new Preferences { Roots = [archive.Root] });
        ((DataGrid)window.FindName("Files")).SelectedItem = model.Rows[0];
        model.SelectedKind = ResultKind.MarkedGroups;
        Assert.AreEqual(0, model.VisibleCount);
        var download = model.Rows[2];
        download.Marked = true;
        model.Rows[3].Marked = true;
        model.Rows[5].Marked = true;
        model.CollapseAllGroupsCommand.Execute(null);
        Assert.AreEqual(5, model.VisibleCount);
        Assert.AreEqual(1, model.HiddenMarks);
        model.ShowWholeGroups = true;
        model.Filter("archive", ResultKind.MarkedGroups,
            SignatureFilter.Exact(SignatureGroup.From(SignatureStatus.Valid, RevocationMode.Online)!.Value));
        Assert.AreEqual(3, model.VisibleCount);
        Assert.IsTrue(model.View.Cast<ResultRow>().Contains(download));
        Assert.AreEqual(2, model.HiddenMarks);
        Assert.Contains(strings.Format("HiddenMarks", 2), ((TextBlock)window.FindName("Status")).Text);
        Assert.HasCount(3, model.Manual());
        Assert.AreEqual(1, model.LastCopiesSelected());
        model.Rows[0].Marked = model.Rows[1].Marked = true;
        Assert.AreEqual(2, model.LastCopiesSelected());
        Assert.AreEqual(3, model.VisibleCount);
        model.RemoveMoved([new(download.File, true, null)]);
        Assert.AreEqual(2, model.VisibleCount);
        model.Rows[0].Marked = false;
        Assert.AreEqual(2, model.VisibleCount);
        model.Rows[1].Marked = false;
        Assert.AreEqual(0, model.VisibleCount);
        model.ResetFiltersCommand.Execute(null);
        Assert.AreEqual(2, model.MarkedCount);
        model.SelectedKind = ResultKind.MarkedGroups;
        model.RemoveMoved([new(model.Rows[3].File, true, null)]);
        Assert.AreEqual(0, model.VisibleCount);
        Assert.AreEqual(2, model.HiddenMarks);
        SetMarks(model, false);
        Assert.IsEmpty(model.Manual());
        Assert.AreEqual(0, model.HiddenMarks);
    });

    [TestMethod]
    public Task SpaceAndCheckboxRemoveTheLastMarkDuringReview() => WpfTestHost.RunAsync((app, _) =>
    {
        var model = new ResultsViewModel();
        model.Replace([FileAt("archive", 10), FileAt("download", 1)]);
        var marked = model.Rows[1];
        marked.Marked = true;
        model.SelectedKind = ResultKind.MarkedGroups;
        var window = ShowResults(model, new ThemeService(app));
        var grid = ExpandResults(window);
        var cell = VisualChildren<DataGridCell>(grid).Single(c => c.Column == grid.Columns[1] && c.DataContext == marked);
        Assert.IsTrue(cell.Focus());
        PressKey(Key.Space);
        DrainLayout();
        Assert.AreEqual(0, grid.Items.Count);
        Assert.IsFalse(marked.Marked);
        Assert.AreSame(window.FindName("KindBox"), Keyboard.FocusedElement);
        marked.Marked = true;
        ExpandResults(window);
        var box = VisualChildren<CheckBox>(grid).Single(control => control.DataContext == marked);
        var peer = new CheckBoxAutomationPeer(box);
        ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)!).Toggle();
        DrainLayout();
        Assert.AreEqual(0, grid.Items.Count);
        Assert.AreEqual(0, model.MarkedCount);
    });

    [TestMethod]
    public Task SpaceMovesFocusToANeighborOnlyWhenTheCheckedGroupDisappears() => WpfTestHost.RunAsync((app, _) =>
    {
        var model = new ResultsViewModel();
        model.Replace(Enumerable.Range(1, 3).SelectMany(i => new[]
        {
            Copy($@"C:\a\{i}.bin", i, 10), Copy($@"C:\b\{i}.bin", i, 1)
        }));
        foreach (var row in model.Rows) row.Marked = row.File.Root.Priority == 1;
        model.Rows[4].Marked = true;
        model.SelectedKind = ResultKind.MarkedGroups;
        var grid = ExpandResults(ShowResults(model, new ThemeService(app)));
        var middle = grid.Items.Groups[1];

        // Groups are displayed in descending order. Group 3 initially has both copies checked.
        var cell = Uncheck(model.Rows[4]);
        Assert.AreSame(cell, Keyboard.FocusedElement);
        Assert.HasCount(3, grid.Items.Groups);
        Uncheck(model.Rows[5]);
        Assert.AreSame(middle, Assert.IsInstanceOfType<ToggleButton>(Keyboard.FocusedElement).DataContext);
        Uncheck(model.Rows[1]);
        Assert.AreSame(middle, Assert.IsInstanceOfType<ToggleButton>(Keyboard.FocusedElement).DataContext);
        Assert.AreSame(middle, grid.Items.Groups.Single());
        Assert.AreSame(model.Rows[3].File, model.Manual().Single().File);

        DataGridCell Uncheck(ResultRow row)
        {
            var target = VisualChildren<DataGridCell>(grid).Single(c => c.Column == grid.Columns[1] && c.DataContext == row);
            Assert.IsTrue(target.Focus());
            PressKey(Key.Space);
            DrainLayout();
            Assert.IsFalse(row.Marked);
            return target;
        }
    });

    [TestMethod]
    public Task MarkAllRefreshesMarkedGroupsAndRespectsPendingSearch() => WpfTestHost.RunAsync((app, _) =>
    {
        var model = new ResultsViewModel { ShowWholeGroups = true };
        var window = ShowResults(model, new ThemeService(app), new Preferences { ShowWholeGroups = true });
        Assert.IsFalse(window.MarkAllCommand.CanExecute(null));
        model.Replace([Copy(@"C:\archive\one.bin", 1, 10), Copy(@"C:\backup\one.bin", 1, 1),
            Copy(@"C:\archive\two.bin", 2, 10), Copy(@"C:\backup\two.bin", 2, 1),
            Copy(@"C:\archive\single.bin", 0, 10)]);
        model.Filter("archive", ResultKind.MarkedGroups, SignatureFilter.All);
        Assert.AreEqual(0, model.VisibleCount);

        model.IsBusy = true;
        Assert.IsFalse(window.MarkAllCommand.CanExecute(null));
        window.MarkAllCommand.Execute(null);
        Assert.AreEqual(0, model.MarkedCount);
        model.IsBusy = false;

        model.SearchText = @"archive\two";
        window.MarkAllCommand.Execute(null);
        Assert.AreEqual(5, model.MarkedCount);
        Assert.AreEqual(4, model.VisibleCount);
        Assert.AreEqual(2, model.ComparisonCount);
        WpfTestHost.PumpUntil(() => !model.IsFiltering);
        Assert.AreEqual(2, model.VisibleCount);
        Assert.AreEqual(1, model.ComparisonCount);
        Assert.AreEqual(3, model.HiddenMarks);
        Assert.IsTrue(model.View.Cast<ResultRow>().All(row => row.CurrentGroup == 2));
        window.ClearMarksCommand.Execute(null);
        Assert.AreEqual(0, model.VisibleCount);
        Assert.AreEqual(0, model.HiddenMarks);
        Assert.IsTrue(window.MarkAllCommand.CanExecute(null));
    });

    [TestMethod]
    public Task PendingSearchCannotRestoreUncheckedOrRecycledGroups() => WpfTestHost.RunAsync((_, _) =>
    {
        var model = new ResultsViewModel();
        model.Replace(Enumerable.Range(1, 2500).SelectMany(i => new[]
        {
            Copy($@"C:\a\{i}.bin", i, 10), Copy($@"C:\b\{i}.bin", i, 1)
        }));
        model.Rows[0].Marked = model.Rows[^1].Marked = true;
        model.SelectedKind = ResultKind.MixedPriorities;
        WaitForFilter(model);
        Assert.AreEqual(5000, model.VisibleCount);
        model.SearchText = "2500";
        model.SelectedKind = ResultKind.MarkedGroups;
        WaitForFilter(model);
        Assert.AreEqual(2, model.VisibleCount);
        model.SearchText = ".bin";
        model.ShowWholeGroups = true;
        model.ShowWholeGroups = false;
        model.ShowWholeGroups = true;
        model.Rows[0].Marked = false;
        model.RemoveMoved([new(model.Rows[^1].File, true, null)]);
        WpfTestHost.PumpUntil(() => !model.IsFiltering);
        Assert.AreEqual(0, model.VisibleCount);
        model.Rows[0].Marked = true;
        Assert.AreEqual(2, model.VisibleCount);
        SetMarks(model, false);
        Assert.AreEqual(0, model.VisibleCount);
    });
}
