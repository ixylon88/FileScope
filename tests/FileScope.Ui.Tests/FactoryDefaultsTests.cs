using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FileScope.App;
using FileScope.App.Services;
using FileScope.App.ViewModels;

namespace FileScope.Ui.Tests;

public sealed partial class UiTests
{
    [TestMethod]
    public Task FileMenuSpacingSurvivesSavingAndRespectsCancel() => WpfTestHost.RunWithBindingChecksAsync((app, strings) =>
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var store = new PreferencesStore(Path.Combine(folder.FullName, "settings.json"));
            using var options = new OptionsViewModel(strings, store, new ThemeService(app));
            using var vm = CreateMainViewModel(new ImmediateAnalysis(), new EmptyPicker(), strings, options);
            var window = new MainWindow(vm);
            window.Show();
            vm.BrowseCommand.Execute(new[] { Path.Combine(folder.FullName, "result.bin") });
            PumpUntil(() => vm.IsIdle && vm.Rows.Count == 1);
            var grid = (DataGrid)window.FindName("ResultsGrid");
            grid.SelectedItem = vm.Rows[0];
            FileMenuChecks.CheckSpacing(grid,
                inspect => WpfTestHost.InspectOwnedDialogs(window, inspect, () => window.OptionsCommand.Execute(null)),
                () => store.Load().MenuSpacing);
            window.Close();
            PumpUntil(() => !window.IsVisible);
        }
        finally { folder.Delete(true); }
    });

    [TestMethod]
    public Task ClosingFileScopeKeepsTheDarkResultsVisibleAndSavesQueuedChanges() => WpfTestHost.RunAsync((app, strings) =>
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "settings.json");
            var store = new PreferencesStore(path);
            store.Save(new UserPreferences { Theme = nameof(AppTheme.Dark) });
            using var options = new OptionsViewModel(strings, store, new ThemeService(app));
            using var vm = CreateMainViewModel(new ImmediateAnalysis(), new EmptyPicker(), strings, options);
            var window = new MainWindow(vm);
            window.Show();
            vm.BrowseCommand.Execute(new[] { Path.Combine(folder.FullName, "result.bin") });
            PumpUntil(() => vm.IsIdle && vm.Rows.Count == 1);
            var grid = (DataGrid)window.FindName("ResultsGrid");
            SettingsWriteChecks.CloseWhileLocked(window, grid, path, () =>
            {
                window.WindowState = WindowState.Maximized;
                vm.InspectCatalogs = true;
                vm.InspectPeHeader = true;
                vm.InspectCatalogs = false;
            });
            var saved = store.Load();
            Assert.IsTrue(saved.Analysis is { InspectCatalogs: false, InspectPeHeader: true });
            Assert.IsTrue(saved.Window?.Maximized);
        }
        finally { folder.Delete(true); }
    });

    [TestMethod]
    public Task SavingOptionsKeepsTheDarkColumnListVisible() => WpfTestHost.RunAsync((app, strings) =>
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "settings.json");
            var store = new PreferencesStore(path);
            store.Save(new UserPreferences { Theme = nameof(AppTheme.Dark) });
            using var options = new OptionsViewModel(strings, store, new ThemeService(app));
            using var vm = CreateMainViewModel(new ImmediateAnalysis(), new EmptyPicker(), strings, options);
            var window = new MainWindow(vm);
            window.Show();
            WpfTestHost.InspectOwnedDialogs(window, dialog =>
            {
                options.PathAutoWidth = false;
                SettingsWriteChecks.SaveOptionsWhileLocked(dialog, ((OptionsWindow)dialog).ColumnEditor.ColumnList, path);
            }, () => window.OptionsCommand.Execute(null));
            Assert.IsFalse(store.Load().PathAutoWidth);
            window.Close();
            WpfTestHost.PumpUntil(() => !window.IsVisible);
        }
        finally { folder.Delete(true); }
    });

    [TestMethod]
    public Task ResetRestoresFirstRunSettingsAndClosesOptionsOnlyAfterSuccess() => WpfTestHost.RunAsync((app, strings) =>
    {
        var placement = new WindowPreferences(1100, 700, true);
        var previous = new UserPreferences
        {
            Theme = "Dark", Language = "de", HashFormat = "Base64", CsvDelimiter = "Comma", PathAutoWidth = false,
            MenuSpacing = FileMenuSpacing.ExtraLarge,
            ColumnOrder = ["Path", "Name"], HiddenColumns = ["Size", "SHA256"], ExportColumns = [],
            Analysis = new() { MD5 = true, SHA256 = false, ClearBeforeOpeningFolder = true },
            Window = placement, OptionsWindow = placement, AboutWindow = placement, ShortcutsWindow = placement
        };
        var store = new MemoryPreferences();
        store.Save(previous);
        var options = new OptionsViewModel(strings, store, new ThemeService(app));
        using var vm = CreateMainViewModel(new ImmediateAnalysis(), new EmptyPicker(), strings, options);
        var window = new MainWindow(vm);
        window.Show();
        var clearBeforeOpening = (CheckBox)window.FindName("ClearBeforeOpeningFolderBox");
        Assert.IsTrue(clearBeforeOpening.IsChecked == true);
        var inspect = window.Dispatcher.InvokeAsync(() =>
        {
            var dialog = window.OwnedWindows.OfType<OptionsWindow>().Single();
            try
            {
                var footer = new OptionsFooterChecks(dialog);
                options.PathAutoWidth = true;
                footer.RequestReset(confirm: false);
                Assert.IsTrue(dialog.IsVisible && options.PathAutoWidth);
                Assert.AreSame(previous, store.Saved);
                store.FailSave = true;
                footer.RequestReset(confirm: true);
                Assert.IsTrue(dialog.IsVisible && footer.Error.IsVisible);
                Assert.AreSame(previous, store.Saved);
                Assert.IsTrue(clearBeforeOpening.IsChecked == true);
                store.FailSave = false;
                footer.RequestReset(confirm: true);
                Assert.IsFalse(dialog.IsVisible);
            }
            finally { if (dialog.IsVisible) dialog.Close(); }
        }, DispatcherPriority.ApplicationIdle);
        window.OptionsCommand.Execute(null);
        inspect.Task.GetAwaiter().GetResult();
        Assert.AreEqual(new UserPreferences(), store.Saved);
        Assert.AreEqual(WindowState.Normal, window.WindowState);
        Assert.AreEqual(strings.DefaultLanguage, options.SelectedLanguage.CultureName);
        Assert.AreEqual(AppTheme.Light, options.SelectedTheme.Value);
        Assert.IsTrue(options.PathAutoWidth && options.Columns.All(c => c.IsShown && c.IsExportSelected));
        Assert.AreEqual(FileMenuSpacing.Standard, options.MenuSpacing);
        Assert.AreEqual("Name", options.Columns[0].Id);
        CollectionAssert.AreEqual(new[] { ChecksumAlgorithm.SHA256 }, vm.ChecksumOptions.Where(c => c.IsSelected).Select(c => c.Algorithm).ToArray());
        Assert.IsTrue(vm.InspectCertificates && !vm.InspectCatalogs && !vm.OnlineRevocation);
        Assert.IsFalse(vm.ClearBeforeOpeningFolder);
        Assert.IsTrue(clearBeforeOpening.IsChecked == false);
        window.Close();
        WpfTestHost.PumpUntil(() => !window.IsVisible);
        Assert.IsFalse(store.Saved.Window!.Maximized);
        Assert.IsNull(store.Saved.OptionsWindow);
        Assert.AreEqual(new AnalysisPreferences(), store.Saved.Analysis);
    });

    [TestMethod]
    public Task UnavailableShellIconLeavesTheMenuActionUsable() => WpfTestHost.RunAsync((_, _) =>
    {
        var item = new MenuItem { Header = "Action", Icon = new ShellMenuIconExtension((StockIconId)(-1)).ProvideValue(null!) };
        Assert.IsNull(item.Icon);
        Assert.IsTrue(item.IsEnabled);
    });
}
