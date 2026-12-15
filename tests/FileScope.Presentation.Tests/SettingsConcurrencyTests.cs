using System.Text.Json.Nodes;
using FileScope.App.Services;
using FileScope.App.ViewModels;

namespace FileScope.Presentation.Tests;

public sealed partial class PresentationTests
{
    [TestMethod]
    public async Task ColumnVisibilitySurvivesRestartAndAnUnrelatedOrderChangeInAnotherWindow()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "settings.json");
            var store = new PreferencesStore(path);
            File.WriteAllText(path, """
                {"HiddenColumns":["Name","Unknown","Size","MD5","Size"],"ExportColumns":["SHA256","Size"]}
                """);
            using var older = Open();
            using var editor = Open();
            foreach (var column in editor.Columns)
            {
                Assert.AreEqual(column.Id != "Name", column.CanHide);
                Assert.AreEqual(column.Id is not ("MD5" or "Size"), column.IsShown);
            }
            editor.BeginEdit();
            editor.Columns.Single(column => column.Id == "SHA256").IsShown = false;
            editor.Columns.Single(column => column.Id == "Name").IsShown = false;
            Assert.IsTrue(await editor.TryCommitEditAsync(new WindowPreferences(730, 740, false)));

            older.SelectedColumn = older.Columns.Single(column => column.Id == "MD5");
            older.MoveFirstCommand.Execute(null);
            await older.PendingWrites;
            using var reopened = Open();
            Assert.AreEqual("MD5", reopened.Columns[0].Id);
            Assert.IsTrue(reopened.AnalysisPreferences.SHA256);
            Assert.IsTrue(reopened.Columns.Single(column => column.Id == "Name").IsShown);
            string[] hidden = ["MD5", "Size", "SHA256"];
            string[] exported = ["SHA256", "Size"];
            CollectionAssert.AreEquivalent(hidden, reopened.Columns.Where(c => !c.IsShown).Select(c => c.Id).ToArray());
            CollectionAssert.AreEquivalent(exported, reopened.Columns.Where(c => c.IsExportSelected).Select(c => c.Id).ToArray());

            OptionsViewModel Open() => new(LocalizationService.Instance, store, new RecordingThemeService());
        }
        finally { folder.Delete(true); }
    }

    [TestMethod]
    public async Task InvalidFieldsKeepIndependentAnalysisOptionsAndOtherInstancesEditsAfterRestart()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "settings.json");
            const string original = """
                {"HashFormat":"HexUpper","HashFormat":"Base64","PathAutoWidth":"invalid","ExportColumns":["Name"],"FutureOption":[1,2],
                 "Analysis":{"MD5":false,"MD5":true,"SHA1":"invalid","SHA256":false,"FutureCheck":{"Enabled":true}}}
                """;
            File.WriteAllText(path, original);
            var store = new PreferencesStore(path);
            using var older = Open();
            using var newer = Open();
            Assert.IsTrue(older.PathAutoWidth);
            Assert.IsTrue(older.AnalysisPreferences is { MD5: true, SHA1: false, SHA256: false, ClearBeforeOpeningFolder: false });
            Assert.AreEqual(HashFormat.Base64, older.SelectedHashFormat.Value);
            Assert.AreEqual("Name", older.Columns.Single(column => column.IsExportSelected).Id);
            Assert.AreEqual(original, File.ReadAllText(path), "Loading alone leaves the file untouched.");

            newer.SaveAnalysisPreferences(newer.AnalysisPreferences with { SHA512 = true, ClearBeforeOpeningFolder = true });
            var placement = new WindowPreferences(1080, 720, false);
            older.SaveWindowPreferences(placement);
            await Task.WhenAll(newer.PendingWrites, older.PendingWrites);
            using var restarted = Open();
            Assert.AreEqual(placement, restarted.WindowPreferences);
            Assert.AreEqual(HashFormat.Base64, restarted.SelectedHashFormat.Value);
            Assert.IsTrue(restarted.PathAutoWidth);
            Assert.IsTrue(restarted.AnalysisPreferences is
                { MD5: true, SHA1: false, SHA256: false, SHA512: true, ClearBeforeOpeningFolder: true });
            var stored = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            Assert.IsFalse(stored.ContainsKey("PathAutoWidth"));
            Assert.IsFalse(stored["Analysis"]!.AsObject().ContainsKey("SHA1"));
            Assert.IsTrue(stored["Analysis"]!["FutureCheck"]!["Enabled"]!.GetValue<bool>());
            Assert.IsTrue(JsonNode.DeepEquals(JsonNode.Parse("[1,2]"), stored["FutureOption"]));

            OptionsViewModel Open() => new(LocalizationService.Instance, store, new RecordingThemeService());
        }
        finally { folder.Delete(true); }
    }

    [TestMethod]
    public async Task OlderFileScopeInstanceKeepsNewerOptionsAndFactoryReset()
    {
        var folder = Directory.CreateTempSubdirectory();
        var path = Path.Combine(folder.FullName, "settings.json");
        try
        {
            File.WriteAllText(path, """{"Language":"en","Theme":"Light","HashFormat":"HexUpper","FutureOption":42}""");
            var store = new PreferencesStore(path);
            using var first = Open();
            using var older = Open();
            var dialog = new WindowPreferences(730, 740, false);
            var main = new WindowPreferences(1000, 700, false);

            first.BeginEdit();
            first.SelectedTheme = first.Themes.Single(item => item.Value == AppTheme.Dark);
            first.SelectedHashFormat = first.HashFormats.Single(item => item.Value == HashFormat.Base64);
            Assert.IsTrue(await first.TryCommitEditAsync(dialog));
            older.SaveWindowPreferences(main);
            await older.PendingWrites;
            var saved = store.Load();
            Assert.AreEqual(("Dark", "Base64", main, dialog), (saved.Theme, saved.HashFormat, saved.Window, saved.OptionsWindow));

            older.BeginEdit();
            older.PathAutoWidth = false;
            Assert.IsTrue(await older.TryCommitEditAsync(dialog));
            first.SaveAnalysisPreferences(first.AnalysisPreferences with { MD5 = true });
            older.SaveAnalysisPreferences(older.AnalysisPreferences with { SHA384 = true });
            await Task.WhenAll(first.PendingWrites, older.PendingWrites);
            saved = store.Load();
            Assert.AreEqual(("Dark", "Base64", false), (saved.Theme, saved.HashFormat, saved.PathAutoWidth));
            Assert.AreEqual(new AnalysisPreferences { MD5 = true, SHA384 = true }, saved.Analysis);
            Assert.AreEqual(42, JsonNode.Parse(File.ReadAllText(path))!["FutureOption"]!.GetValue<int>());

            using var beforeReset = Open();
            first.BeginEdit();
            Assert.IsTrue(await first.TryRestoreDefaultsAsync());
            beforeReset.SaveWindowPreferences(main with { Width = 1200 });
            await beforeReset.PendingWrites;
            Assert.AreEqual(new UserPreferences { Window = main with { Width = 1200 } }, store.Load());
            Assert.DoesNotContain("FutureOption", File.ReadAllText(path));
        }
        finally { folder.Delete(true); }

        OptionsViewModel Open() => new(LocalizationService.Instance, new PreferencesStore(path), new RecordingThemeService());
    }

    [TestMethod]
    public async Task UnchangedFileScopeWindowsKeepSizesSavedByAnotherInstance()
    {
        var folder = Directory.CreateTempSubdirectory();
        var path = Path.Combine(folder.FullName, "settings.json");
        try
        {
            var store = new PreferencesStore(path);
            using var older = new OptionsViewModel(LocalizationService.Instance, store, new RecordingThemeService());
            var opened = new WindowPreferences(730, 740, false);
            var resized = new WindowPreferences(930, 800, true);
            store.Save(new UserPreferences { Window = resized, OptionsWindow = resized });

            older.BeginEdit();
            older.CancelEdit(opened, opened);
            older.BeginEdit();
            older.PathAutoWidth = false;
            Assert.IsTrue(await older.TryCommitEditAsync(opened, opened));
            older.SaveWindowPreferences(opened, opened);
            await older.PendingWrites;
            Assert.AreEqual(new UserPreferences { Window = resized, OptionsWindow = resized, PathAutoWidth = false }, store.Load());
        }
        finally { folder.Delete(true); }
    }

    [TestMethod, TestCategory("Shared")]
    public async Task SimultaneousSettingsWritersKeepAllChangedFields()
    {
        var folder = Directory.CreateTempSubdirectory();
        var path = Path.Combine(folder.FullName, "settings.json");
        try
        {
            var initial = Enumerable.Range(0, 8).ToDictionary(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture), _ => 0);
            JsonSettingsFile.Save(path, initial);
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var writers = initial.Keys.Select(async key =>
            {
                var next = new Dictionary<string, int>(initial) { [key] = 1 };
                await start.Task;
                JsonSettingsFile.SaveChanges(path, initial, next);
            }).ToArray();
            start.SetResult();
            await Task.WhenAll(writers);
            var saved = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            Assert.IsTrue(initial.Keys.All(key => saved[key]!.GetValue<int>() == 1));
        }
        finally { folder.Delete(true); }
    }
}
