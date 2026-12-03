using System.IO;
using System.Windows.Controls;
using DuplicateFinder.App.ViewModels;
using FileScope.Core.Files;
using FileScope.Ui.Tests;

namespace DuplicateFinder.Ui.Tests;

public sealed partial class WindowTests
{
    [TestMethod]
    public Task MissingFileDiagnosticsFollowTheAppLanguageAndKeepTheAffectedPath() => WpfTestHost.RunAsync((_, strings) =>
    {
        var file = FileAt(@"C:\copies\candidate.bin", 1);
        var keeper = @"D:\archive\original.bin";
        file.RecordError(new FileNotFoundException("Could not find file.", file.Path));
        var model = new ResultsViewModel();
        model.Replace([file]);
        var row = model.Rows.Single();

        foreach (var (culture, label) in new[] { ("de", "Datei nicht gefunden"), ("zh-Hans", "找不到文件"), ("en", "File not found") })
        {
            strings.SetCulture(culture);
            model.Relocalize();
            Assert.AreEqual($"{label} · {file.Path}", row.Diagnostic);
            Assert.Contains(label, row.Details);
            Assert.DoesNotContain("Could not find file", row.Details);
        }

        strings.SetCulture("de");
        model.Relocalize();
        var error = new FileNotFoundException("Could not find file.", keeper);
        model.RemoveMoved([new(file, false, error.Message) { NotFound = MissingPath.From(error) }]);
        Assert.AreEqual($"Datei nicht gefunden · {keeper}", row.Diagnostic);
        Assert.Contains(keeper, row.Details);

        const string providerMessage = "Unrecognized provider error 123.";
        model.RemoveMoved([new(file, false, providerMessage)]);
        Assert.AreEqual(providerMessage, row.Diagnostic);
    });

    [TestMethod]
    public Task DiagnosticsIncludeIncompleteCatalogsAndExcludeCleanMisses() => WpfTestHost.RunAsync((_, strings) =>
    {
        var incomplete = FileAt("incomplete.bin", 1);
        incomplete.Catalogs = new([], [], false);
        var member = FileAt("member.bin", 1);
        member.Catalogs = CatalogBadgeChecks.MixedLookup();
        member.Diagnostic = "scan warning";
        var cleanMiss = FileAt("no-match.bin", 1);
        cleanMiss.Catalogs = new([], [], true);

        var model = new ResultsViewModel();
        model.Replace([incomplete, member, cleanMiss, FileAt("unchecked.bin", 0)]);
        model.SelectedKind = ResultKind.Diagnostics;

        foreach (var language in strings.Languages)
        {
            strings.SetCulture(language.CultureName);
            model.Relocalize();
            model.SearchText = strings["Incomplete"];
            WpfTestHost.PumpUntil(() => !model.IsFiltering);
            CollectionAssert.AreEquivalent(new[] { incomplete, member }, model.View.Cast<ResultRow>().Select(row => row.File).ToArray());
            Assert.AreEqual(strings["Incomplete"], model.Rows[0].Diagnostic);
            Assert.Contains("scan warning", model.Rows[1].Diagnostic!);
            Assert.IsNull(model.Rows[2].Diagnostic);
            Assert.IsNull(model.Rows[3].Diagnostic);

            model.SearchText = "";
            WpfTestHost.PumpUntil(() => !model.IsFiltering);
            Assert.AreEqual(2, model.VisibleCount);
        }
    });

    [TestMethod]
    public Task CatalogFiltersAndBadgesFollowTheLanguageAndKeepRecycleMarks() => WpfTestHost.RunAsync((app, strings) =>
    {
        var member = FileAt("member.bin", 1);
        member.Catalogs = CatalogBadgeChecks.MixedLookup();
        var model = new ResultsViewModel();
        model.Replace([member, FileAt("unsearched.bin", 0)]);
        var row = model.Rows[0];
        model.Rows[1].Marked = true;

        var window = ShowResults(model, new ThemeService(app));
        var box = (ComboBox)window.FindName("SignatureBox");
        foreach (var code in new byte[] { 0x11, 0x17, 0x1D })
        {
            CatalogBadgeChecks.Select(box, code);
            Assert.AreSame(row, model.View.Cast<ResultRow>().Single());
        }

        var kind = (ComboBox)window.FindName("KindBox");
        kind.SelectedValue = ResultKind.Duplicates;
        var selectedKind = (FilterOption<ResultKind>)kind.SelectedItem;
        var selectedSignature = (FilterOption<SignatureFilter>)box.SelectedItem;

        var grid = ExpandResults(window);
        var column = grid.Columns.Single(c => Equals(c.Header, strings["Column_Catalog"]));
        CatalogBadgeChecks.CheckMixedRow(grid, column, row, strings);

        InOptions(window, dialog =>
        {
            var header = OptionsHeaderChecks.From(dialog);
            header.LanguageSelector.SelectedValue = "de";
            header.ThemeSelector.SelectedValue = AppTheme.Dark;
            new OptionsFooterChecks(dialog).Save.Command.Execute(null);
        });
        Assert.AreSame(selectedKind, kind.SelectedItem);
        Assert.AreSame(selectedSignature, box.SelectedItem);
        Assert.AreEqual(strings["Duplicates"], selectedKind.Label);
        Assert.AreEqual((byte)0x1D, ((SignatureFilter)box.SelectedValue).Group!.Value.Code);
        CatalogBadgeChecks.CheckMixedRow(ExpandResults(window), column, row, strings);

        CatalogBadgeChecks.Select(box, 0x10);
        Assert.AreSame(model.Rows[1], model.View.Cast<ResultRow>().Single());
        model.ResetFiltersCommand.Execute(null);
        Assert.AreEqual(2, model.View.Count);
        Assert.IsTrue(model.Rows[1].Marked);
    });
}
