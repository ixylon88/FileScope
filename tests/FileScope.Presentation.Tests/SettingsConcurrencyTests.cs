using System.Text.Json.Nodes;
using FileScope.App.Services;
using FileScope.App.ViewModels;

namespace FileScope.Presentation.Tests;

public sealed partial class PresentationTests
{
    [TestMethod]
    public void OlderFileScopeInstanceKeepsNewerOptionsAndFactoryReset()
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
            Assert.IsTrue(first.TryCommitEdit(dialog));
            older.SaveWindowPreferences(main);
            var saved = store.Load();
            Assert.AreEqual(("Dark", "Base64", main, dialog), (saved.Theme, saved.HashFormat, saved.Window, saved.OptionsWindow));

            older.BeginEdit();
            older.PathAutoWidth = false;
            Assert.IsTrue(older.TryCommitEdit(dialog));
            first.SaveAnalysisPreferences(first.AnalysisPreferences with { MD5 = true });
            older.SaveAnalysisPreferences(older.AnalysisPreferences with { SHA384 = true });
            saved = store.Load();
            Assert.AreEqual(("Dark", "Base64", false), (saved.Theme, saved.HashFormat, saved.PathAutoWidth));
            Assert.AreEqual(new AnalysisPreferences { MD5 = true, SHA384 = true }, saved.Analysis);
            Assert.AreEqual(42, JsonNode.Parse(File.ReadAllText(path))!["FutureOption"]!.GetValue<int>());

            using var beforeReset = Open();
            first.BeginEdit();
            Assert.IsTrue(first.TryRestoreDefaults());
            beforeReset.SaveWindowPreferences(main with { Width = 1200 });
            Assert.AreEqual(new UserPreferences { Window = main with { Width = 1200 } }, store.Load());
            Assert.DoesNotContain("FutureOption", File.ReadAllText(path));
        }
        finally { folder.Delete(true); }

        OptionsViewModel Open() => new(LocalizationService.Instance, new PreferencesStore(path), new RecordingThemeService());
    }

    [TestMethod]
    public void UnchangedFileScopeWindowsKeepSizesSavedByAnotherInstance()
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
            Assert.IsTrue(older.TryCommitEdit(opened, opened));
            older.SaveWindowPreferences(opened, opened);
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
