using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
    public Task ClosingDuplicateFinderKeepsTheDarkResultsVisibleAndSavesWindowSize() => WpfTestHost.RunAsync((app, _) =>
    {
        var theme = new ThemeService(app);
        theme.Apply(AppTheme.Dark);
        var model = new ResultsViewModel();
        model.Replace([FileAt("result.bin", 10)]);
        var window = ShowResults(model, theme, new Preferences { Theme = AppTheme.Dark });
        SettingsWriteChecks.CloseWhileLocked(window, ExpandResults(window), Path.Combine(_settingsFolder, "settings.json"),
            () => window.WindowState = WindowState.Maximized);
        Assert.IsTrue(Store.Load().MainWindow?.Maximized);
    });

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task SavingOptionsKeepsTheDarkFolderTableVisible(bool fromExplorer) => WpfTestHost.RunAsync((app, _) =>
    {
        var theme = new ThemeService(app);
        theme.Apply(AppTheme.Dark);
        var preferences = new Preferences { Theme = AppTheme.Dark, Roots = [new SearchRoot(_settingsFolder, 4)] };
        Store.Save(preferences);
        var scanner = new FinishingScanner();
        var window = ShowResults(new ResultsViewModel(), theme, preferences, scanner: scanner);
        if (fromExplorer)
        {
            var scan = window.ScanExplorerSelectionAsync([Path.Combine(_settingsFolder, "selected.bin")]);
            scanner.Finished.SetResult(new([], []));
            WpfTestHost.PumpUntil(() => scan.IsCompleted);
            scan.GetAwaiter().GetResult();
        }

        InOptions(window, dialog =>
        {
            var grid = (DataGrid)dialog.FindName(fromExplorer ? "StartupItemsGrid" : "RootsGrid");
            ((TextBox)dialog.FindName("MinimumSize")).Text = "1";
            SettingsWriteChecks.SaveOptionsWhileLocked(dialog, grid, Path.Combine(_settingsFolder, "settings.json"));
        });
        var saved = Store.Load();
        Assert.AreEqual(1L, saved.SizeRange.MinimumBytes);
        CollectionAssert.AreEqual(preferences.Roots, saved.Roots);
    });

    [TestMethod]
    public Task ExplorerOptionsSaveCancelAndResetOnlyDuplicateFindersVerb() => WpfTestHost.RunAsync((_, _) =>
    {
        ExplorerMenuChecks.Check("DuplicateFinder", registration =>
            new OptionsWindow(Store.Load(), (_, _) => null, registration));
    });

    [TestMethod]
    public Task SavingTheFolderEditorAdoptsConcurrentAdditionsAndCancelKeepsPriorities() => WpfTestHost.RunAsync((app, _) =>
    {
        var archive = new SearchRoot(_settingsFolder, 2);
        var drive = new SearchRoot(Path.Combine(_settingsFolder, "external drive"), 7);
        Store.Save(new Preferences { Roots = [archive] });
        var original = Store.Load();
        var window = ShowResults(new ResultsViewModel(), new ThemeService(app), original);

        InOptions(window, dialog =>
        {
            var grid = (DataGrid)dialog.FindName("RootsGrid");
            grid.Items.OfType<OptionsWindow.RootEditor>().Single().Priority = "8";
            Store.SaveChanges(original, original with { Roots = [archive, drive] });
            dialog.SaveCommand.Execute(null);
        });
        InOptions(window, dialog =>
        {
            var grid = (DataGrid)dialog.FindName("RootsGrid");
            var rows = grid.Items.OfType<OptionsWindow.RootEditor>().ToArray();
            CollectionAssert.AreEqual(new[] { archive.Path, drive.Path }, rows.Select(row => row.Path).ToArray());
            rows[0].Priority = "99";
            dialog.CloseCommand.Execute(null);
        });
        window.Close();
        WpfTestHost.PumpUntil(() => !window.IsVisible);
        CollectionAssert.AreEqual(new[] { archive with { Priority = 8 }, drive }, Store.Load().Roots);
    });

    [TestMethod]
    public Task OlderDuplicateFinderWindowKeepsOtherInstancesChangesAndResetWhenClosing() => WpfTestHost.RunAsync((app, strings) =>
    {
        var original = new Preferences
        {
            Language = "en", Roots = [new SearchRoot(_settingsFolder, 5)], FileScopePath = Path.Combine(_settingsFolder, "FileScope.App.exe"),
            MainWindow = new WindowPreferences(880, 650, false)
        };
        Store.Save(original);
        var editing = ShowResults(new ResultsViewModel(), new ThemeService(app), Store.Load());
        var older = ShowResults(new ResultsViewModel(), new ThemeService(app), Store.Load());
        InOptions(editing, dialog =>
        {
            var header = (OptionsHeader)dialog.FindName("DisplayOptions");
            header.HashFormatSelector.SelectedValue = HashFormat.Base64;
            dialog.SaveCommand.Execute(null);
        });
        InOptions(older, dialog =>
        {
            dialog.ColumnEditor.PathAutoWidthCheckBox.IsChecked = false;
            dialog.SaveCommand.Execute(null);
        });
        var saved = Store.Load();
        Assert.AreEqual((HashFormat.Base64, false, original.FileScopePath), (saved.HashFormat, saved.PathAutoWidth, saved.FileScopePath));

        var beforeReset = ShowResults(new ResultsViewModel(), new ThemeService(app), Store.Load());
        older.Close();
        WpfTestHost.PumpUntil(() => !older.IsVisible);
        Assert.AreEqual(HashFormat.Base64, Store.Load().HashFormat);
        InOptions(editing, dialog => new OptionsFooterChecks(dialog).RequestReset(confirm: true));
        beforeReset.Width = 975;
        DrainLayout();
        beforeReset.Close();
        WpfTestHost.PumpUntil(() => !beforeReset.IsVisible);
        saved = Store.Load();
        Assert.IsNotNull(saved.MainWindow);
        Assert.AreEqual(975, saved.MainWindow.Width, 1);
        Assert.AreEqual(JsonSerializer.Serialize(new Preferences { Language = strings.DefaultLanguage }),
            JsonSerializer.Serialize(saved with { MainWindow = null }));
        Assert.IsEmpty(saved.Roots);
        editing.Close();
        WpfTestHost.PumpUntil(() => !editing.IsVisible);
        Assert.AreEqual(saved.MainWindow, Store.Load().MainWindow, "Closing the window that performed the reset keeps the newer dimensions.");
    });

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task SearchFolderListKeepsHorizontalScrollBarVisible(bool longPath) => WpfTestHost.RunAsync((app, _) =>
    {
        var path = longPath
            ? Path.Combine(_settingsFolder, string.Join(Path.DirectorySeparatorChar, Enumerable.Repeat("Long folder name", 16)))
            : @"C:\short";
        var window = ShowResults(new ResultsViewModel(), new ThemeService(app), new Preferences { Roots = [new SearchRoot(path, 1)] });
        InOptions(window, dialog =>
        {
            var grid = (DataGrid)dialog.FindName("RootsGrid");
            var viewer = (ScrollViewer)grid.Template.FindName("DG_ScrollViewer", grid);
            var bar = (ScrollBar)viewer.Template.FindName("PART_HorizontalScrollBar", viewer);
            Assert.IsTrue(bar.IsVisible);
            Assert.AreEqual(longPath, viewer.ScrollableWidth > 0);
            viewer.ScrollToRightEnd();
            DrainLayout();
            Assert.AreEqual(viewer.ScrollableWidth, viewer.HorizontalOffset, 1);
        });
        window.Close();
        WpfTestHost.PumpUntil(() => !window.IsVisible);
    });

    [TestMethod]
    public Task FileScopePickerStagesTheFullPathUntilOptionsAreSaved() => WpfTestHost.RunAsync((app, _) =>
    {
        Directory.CreateDirectory(_settingsFolder);
        var executable = Path.Combine(_settingsFolder, "FileScope.App.exe");
        File.WriteAllBytes(executable, []);
        var oldFolder = Directory.CreateDirectory(Path.Combine(_settingsFolder, "older"));
        var oldExecutable = Path.Combine(oldFolder.FullName, "FileScope.App.exe");
        File.WriteAllBytes(oldExecutable, []);
        var original = new Preferences { FileScopePath = oldExecutable };
        Store.Save(original);

        ChooseAndClose(save: false);
        var older = ShowResults(new ResultsViewModel(), new ThemeService(app), Store.Load());
        ChooseAndClose(save: true);
        older.Close();
        WpfTestHost.PumpUntil(() => !older.IsVisible);
        Assert.AreEqual(executable, FileScopeExecutable.Resolve(Store.Load().FileScopePath));
        var reopened = new OptionsWindow(Store.Load());
        Assert.AreEqual(executable, ((TextBlock)reopened.FindName("FileScopePathText")).Text);
        reopened.Close();

        void ChooseAndClose(bool save)
        {
            string? selection = null;
            var opened = Store.Load();
            var dialog = new OptionsWindow(opened, (_, _) => selection);
            dialog.PrepareSave += (next, _) => () => Store.SaveChanges(opened, next);
            var inspect = dialog.Dispatcher.InvokeAsync(() =>
            {
                try
                {
                    var button = (Button)dialog.FindName("ChooseFileScopeButton");
                    var display = (TextBlock)dialog.FindName("FileScopePathText");
                    var tabs = (TabControl)((TabItem)dialog.FindName("SearchTab")).Parent;
                    tabs.SelectedIndex = 1;
                    dialog.UpdateLayout();
                    var heading = (TextBlock)dialog.FindName("FileScopeContextHeading");
                    var elements = ((StackPanel)heading.Parent).Children;
                    Assert.AreEqual(LocalizationService.Instance["FileScopeContextHeading"], heading.Text);
                    Assert.AreSame(heading.FindResource("GroupHeading"), heading.Style);
                    Assert.IsInstanceOfType<Separator>(elements[elements.IndexOf(heading) - 1]);
                    Assert.AreSame(button, elements[elements.IndexOf(heading) + 1]);
                    Assert.IsTrue(heading.IsVisible && button.IsVisible && display.IsVisible);
                    button.Command.Execute(null);
                    Assert.AreEqual(original.FileScopePath, display.Text);
                    selection = executable;
                    button.Command.Execute(null);
                    Assert.AreEqual(executable, display.Text);
                    Assert.AreEqual(original.FileScopePath, Store.Load().FileScopePath);
                    if (save) dialog.SaveCommand.Execute(null);
                    else dialog.CloseCommand.Execute(null);
                }
                finally { if (dialog.IsVisible) dialog.Close(); }
            }, DispatcherPriority.ApplicationIdle);
            dialog.ShowDialog();
            inspect.Task.GetAwaiter().GetResult();
            Assert.AreEqual(save ? executable : original.FileScopePath, Store.Load().FileScopePath);
        }
    });

    [TestMethod]
    public Task FactoryResetClearsSearchPathsAndWindowSettingsAndSurvivesRestart() => WpfTestHost.RunAsync((app, strings) =>
    {
        var size = new WindowPreferences(900, 650, true);
        var original = new Preferences
        {
            Roots = [new SearchRoot(_settingsFolder, 5)], FileScopePath = Path.Combine(_settingsFolder, "FileScope.App.exe"),
            Hashes = [ChecksumAlgorithm.MD5], Embedded = false, Catalogs = false, Online = true,
            SizeRange = new FileSizeRange(2, 100), PathAutoWidth = false, Theme = AppTheme.Dark,
            MenuSpacing = FileMenuSpacing.ExtraLarge,
            CleanupRule = CleanupRule.MainStreamOnly,
            MainWindow = size, OptionsWindow = size, AboutWindow = size, ShortcutsWindow = size
        };
        Store.Save(original);
        var theme = new ThemeService(app);
        var window = ShowResults(new ResultsViewModel(), theme, original);
        InOptions(window, dialog =>
        {
            // Invalid unfinished input must survive a declined reset and must not block a confirmed one.
            var maximum = (TextBox)dialog.FindName("MaximumSize");
            maximum.Text = "invalid";
            var footer = new OptionsFooterChecks(dialog);
            footer.RequestReset(confirm: false);
            Assert.IsTrue(dialog.IsVisible);
            Assert.AreEqual("invalid", maximum.Text);
            Assert.AreEqual(original.FileScopePath, Store.Load().FileScopePath);
            foreach (var path in new[] { Path.Combine(_settingsFolder, "settings.json"), Path.Combine(_settingsFolder, "search-roots.json") })
            {
                using var locked = File.OpenRead(path);
                footer.RequestReset(confirm: true);
                Assert.IsTrue(dialog.IsVisible && footer.Error.IsVisible);
                var afterError = Store.Load();
                Assert.AreEqual(original.FileScopePath, afterError.FileScopePath);
                CollectionAssert.AreEqual(original.Roots, afterError.Roots);
            }
            footer.RequestReset(confirm: true);
            Assert.IsFalse(dialog.IsVisible);
        });
        var defaults = new Preferences { Language = strings.DefaultLanguage };
        Assert.IsTrue(((RadioButton)window.FindName("AllStreams")).IsChecked);
        Assert.AreEqual(JsonSerializer.Serialize(defaults), JsonSerializer.Serialize(Store.Load()));
        Assert.AreEqual(FileMenuSpacing.Standard, ((FileRowContextMenu)window.Resources["FileMenu"]).ItemSpacing);
        Assert.IsEmpty(Store.Load().Roots);
        Assert.AreEqual(WindowState.Normal, window.WindowState);
        Assert.AreEqual(defaults.Theme, theme.CurrentTheme);
        Assert.IsFalse(window.ScanCommand.CanExecute(null));
        window.Close();
        WpfTestHost.PumpUntil(() => !window.IsVisible);
        Assert.AreEqual(JsonSerializer.Serialize(defaults), JsonSerializer.Serialize(Store.Load()),
            "Closing the unchanged main window keeps the factory window settings.");
    });
}
